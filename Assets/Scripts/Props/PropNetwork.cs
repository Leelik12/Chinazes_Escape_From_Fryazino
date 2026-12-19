using System.Collections;
using Unity.Netcode.Transports.UTP;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using RacingProject.Effects;

namespace RacingProject.Props
{
    // Сеть для разрухи: бочки — обычные объекты сцены, у обоих игроков одни и те же,
    // поэтому их можно звать по номеру в иерархии. Попадания засчитывает сервер, взрыв рассылается всем
    public class PropNetwork : NetworkBehaviour
    {
        // Slot is the unfiltered index of a pole in the authored StreetLights array.
        internal struct StreetLampPose : INetworkSerializable, System.IEquatable<StreetLampPose>
        {
            private const byte KnockedMask = 1, SettledMask = 2;
            internal ushort Slot;
            internal Vector3 Position;
            internal Quaternion Rotation;
            internal byte Flags;
            internal bool Knocked => (Flags & KnockedMask) != 0;
            internal bool Settled => (Flags & SettledMask) != 0;

            internal StreetLampPose(ushort slot, Vector3 position, Quaternion rotation, bool knocked, bool settled)
            {
                Slot = slot;
                Position = position;
                Rotation = rotation;
                Flags = (byte)((knocked ? KnockedMask : 0) | (settled ? SettledMask : 0));
            }

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref Slot);
                serializer.SerializeValue(ref Position);
                serializer.SerializeValue(ref Rotation);
                serializer.SerializeValue(ref Flags);
            }

            public bool Equals(StreetLampPose other) => Slot == other.Slot && Flags == other.Flags &&
                Position.Equals(other.Position) && Rotation.Equals(other.Rotation);
        }

        // Sparse persistent latest state; spawned clients receive current poses, not old impacts.
        private NetworkList<StreetLampPose> streetLampPoses;
        internal bool TracksStreetLamps => IsSpawned && NetworkManager != null &&
            NetworkManager.NetworkConfig.NetworkTransport is UnityTransport;
        internal int StreetLampPoseCount => streetLampPoses.Count;
        internal StreetLampPose GetStreetLampPose(int i) => streetLampPoses[i];
        public static PropNetwork Instance { get; private set; }
        // Только сервер: взорвалась бочка или крупная цель (для рации и режиссёра)
        public static event System.Action<ExplosiveBarrel> ServerExploded;

        [Tooltip("Ещё группы со взрывающимися предметами (наполнение карты); номера идут после дочерних бочек")]
        [SerializeField] private Transform[] extraRoots = new Transform[0];

        private ExplosiveBarrel[] barrels;
        private BreakableProp[] breakables;
        private float nextGateVisualSend;
        // Чтобы машина из нескольких коллайдеров получила урон от одного взрыва один раз
        private readonly HashSet<Object> damagedThisBlast = new HashSet<Object>();

        private void Awake()
        {
            Instance = this;
            streetLampPoses = new NetworkList<StreetLampPose>(null,
                NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
            // Порядок обхода иерархии одинаков у обоих игроков, поэтому номера совпадают
            var all = new List<ExplosiveBarrel>(GetComponentsInChildren<ExplosiveBarrel>(true));
            foreach (Transform root in extraRoots)
                if (root != null)
                    all.AddRange(root.GetComponentsInChildren<ExplosiveBarrel>(true));
            barrels = all.ToArray();
            for (int i = 0; i < barrels.Length; i++)
                barrels[i].Index = i;
            breakables = BreakableProp.Ordered().ToArray();
            for (int i = 0; i < breakables.Length; i++)
                breakables[i].Index = i;
        }

        // Тот, кто считает физику машины (хост): постройка проломлена — у всех она разваливается
        public void BreakProp(BreakableProp prop, Vector3 velocity, Vector3 point)
        {
            if (IsSpawned && IsServer)
                BreakRpc(prop.Index, velocity, point);
            else
                prop.Break(velocity, point);
        }

        internal void GateTap(BreakableProp gate, Vector3 point, Vector3 drive, float speed)
        {
            if (!CityGateSwing.Matches(gate) || !((point - gate.transform.position).sqrMagnitude < 35f) ||
                !(speed >= 1.7f && speed <= 9f) || !(drive.sqrMagnitude > .025f && drive.sqrMagnitude < 10000f) ||
                (IsSpawned && !IsServer)) return;
            CityGateSwing.Tap(gate, point, drive, speed);
            if (!IsSpawned || gate.Index < 0 || Time.time < nextGateVisualSend) return;
            nextGateVisualSend = Time.time + .125f;
            GateTapRpc(gate.Index, point, drive.normalized, speed);
        }

        [Rpc(SendTo.NotMe, Delivery = RpcDelivery.Unreliable)]
        private void GateTapRpc(int index, Vector3 point, Vector3 direction, float speed, RpcParams rpc = default)
        {
            if (rpc.Receive.SenderClientId != NetworkManager.ServerClientId || index < 0 || index >= breakables.Length ||
                !(speed >= 1.7f && speed <= 9f) || !(direction.sqrMagnitude >= .9f && direction.sqrMagnitude <= 1.1f)) return;
            var gate = breakables[index];
            if (!CityGateSwing.Matches(gate) || !((point - gate.transform.position).sqrMagnitude < 35f)) return;
            CityGateSwing.Tap(gate, point, direction, speed);
        }

        [Rpc(SendTo.Everyone)]
        private void BreakRpc(int index, Vector3 velocity, Vector3 point)
        {
            if (index >= 0 && index < breakables.Length)
                breakables[index].Break(velocity, point);
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!TracksStreetLamps) return;
            if (IsServer)
            {
                if (streetLampPoses.Count > 0) streetLampPoses.Clear();
                return;
            }
            streetLampPoses.OnListChanged += OnStreetLampPoseChanged;
            StreetLights.InScene(gameObject.scene)?.BindRemote(this);
        }

        public override void OnNetworkDespawn()
        {
            streetLampPoses.OnListChanged -= OnStreetLampPoseChanged;
            StreetLights.InScene(gameObject.scene)?.UnbindRemote(this);
            base.OnNetworkDespawn();
        }

        internal void PublishStreetLampPose(StreetLampPose pose)
        {
            if (!IsServer || !TracksStreetLamps) return;
            for (int i = 0; i < streetLampPoses.Count; i++)
            {
                var old = streetLampPoses[i];
                if (old.Slot != pose.Slot) continue;
                if (!old.Equals(pose)) streetLampPoses[i] = pose;
                return;
            }
            streetLampPoses.Add(pose);
        }

        private void OnStreetLampPoseChanged(NetworkListEvent<StreetLampPose> change)
        {
            if (change.Type != NetworkListEvent<StreetLampPose>.EventType.Add &&
                change.Type != NetworkListEvent<StreetLampPose>.EventType.Value) return;
            var lights = StreetLights.InScene(gameObject.scene);
            if (lights == null) return;
            lights.BindRemote(this);
            lights.ApplyRemote(this, change.Value, false);
        }

        public override void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            base.OnDestroy();
        }

        // Бочка из подгруженной сцены (полигон обучения) получает номер после бочек города.
        // Только для одиночной игры: у напарника такой бочки нет, и номера бы разошлись
        public void Register(ExplosiveBarrel barrel)
        {
            barrel.Index = barrels.Length;
            System.Array.Resize(ref barrels, barrels.Length + 1);
            barrels[barrel.Index] = barrel;
        }

        // Урон одного попадания по бочке с клиента больше этого не бывает
        private const int MaxRequestDamage = 500;

        public void RequestBarrelHit(int index, int damage)
        {
            // Без сети (отладка в редакторе) всё считается на месте
            if (!IsSpawned || IsServer)
                ApplyBarrelHit(index, damage);
            else
                BarrelHitRpc(index, damage);
        }

        // Получено с клиента: урон проверяется, клиенту нельзя доверять
        [Rpc(SendTo.Server)]
        private void BarrelHitRpc(int index, int damage)
        {
            ApplyBarrelHit(index, Mathf.Clamp(damage, 0, MaxRequestDamage));
        }

        private void ApplyBarrelHit(int index, int damage)
        {
            if (index < 0 || index >= barrels.Length) return;
            if (barrels[index].ApplyHit(damage))
                Explode(barrels[index]);
        }

        // Только сервер: соседняя бочка взрывается чуть позже, цепочка видна
        public void ChainExplode(ExplosiveBarrel barrel)
        {
            StartCoroutine(ExplodeLater(barrel, barrel.ChainDelay));
        }

        private IEnumerator ExplodeLater(ExplosiveBarrel barrel, float delay)
        {
            yield return new WaitForSeconds(delay);
            Explode(barrel);
        }

        // Только сервер: true, если цель в этом взрыве ещё не получала урон
        public bool MarkDamaged(Object target)
        {
            return damagedThisBlast.Add(target);
        }

        private void Explode(ExplosiveBarrel barrel)
        {
            if (!barrel.TryDetonate()) return;
            damagedThisBlast.Clear();
            barrel.DealDamage();
            ServerExploded?.Invoke(barrel);
            if (IsSpawned)
                ExplodeRpc(barrel.Index);
            else
                barrel.PlayExplosion();
        }

        [Rpc(SendTo.Everyone)]
        private void ExplodeRpc(int index)
        {
            if (index >= 0 && index < barrels.Length)
                barrels[index].PlayExplosion();
        }

        // Только сервер: граната и другие взрывы поджигают бочки в радиусе
        public void IgniteInRadius(Vector3 point, float radius)
        {
            foreach (Collider collider in Physics.OverlapSphere(point, radius, ~0, QueryTriggerInteraction.Ignore))
            {
                ExplosiveBarrel barrel = collider.GetComponentInParent<ExplosiveBarrel>();
                if (barrel != null && !barrel.Detonated)
                    ChainExplode(barrel);
            }
        }
    }
}
