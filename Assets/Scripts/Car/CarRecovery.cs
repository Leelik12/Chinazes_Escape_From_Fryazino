using RacingProject.Audio;
using LogitechG29.Sample.Input;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using RacingProject.Management;
using RacingProject.Network;
using RacingProject.Props;

namespace RacingProject.Car
{
    // Машина игроков перевернулась или застряла (газ нажат, а она стоит, например уткнулась носом в овраг):
    // через несколько секунд водитель может поставить её на колёса — удерживать R (на руле G29 — Options).
    // Машина ставится на ближайшую дорогу (или другое проходимое место NavMesh) носом туда же, куда смотрела.
    // Считает тот, у кого физика машины и управление (водитель-хост или одиночная игра); подсказку показывают экраны
    public class CarRecovery : MonoBehaviour
    {
        [SerializeField] private InputControllerReader input;
        [Tooltip("Через сколько секунд на боку или крыше можно перевернуть машину")]
        [SerializeField] private float flippedDelay = 2f;
        [Tooltip("Через сколько секунд с нажатым газом и без движения машина считается застрявшей")]
        [SerializeField] private float stuckDelay = 4f;
        [Tooltip("Медленнее этого (км/ч) с нажатым газом — машина не едет")]
        [SerializeField] private float stuckSpeedKmh = 4f;
        [Tooltip("Сколько секунд удерживать кнопку")]
        [SerializeField] private float holdTime = 1.2f;
        [Tooltip("Где искать дорогу и проходимое место, м")]
        [SerializeField] private float searchRadius = 60f;
        [Tooltip("Где искать берег, если машина утонула, м")]
        [SerializeField] private float waterSearchRadius = 450f;
        [Tooltip("Насколько выше точки NavMesh ставится начало машины, м")]
        [SerializeField] private float dropHeight = 2f;

        private const string RoadArea = "Road";
        private const string CarAgentName = "Car";

        private Rigidbody body;
        private float flippedTime;
        private float stuckTime;
        private float hold;
        private WheelCollider[] recoveryWheels;
        private ParticleSystem recoveryDust;
        private float landingCheckUntil;
        private Vector3 expectedLanding;
        private readonly WheelHit[] groundContacts = new WheelHit[4];

        // Можно ставить машину на колёса; доля удержания кнопки 0..1 — для подсказки на экранах
        public bool Available { get; private set; }
        public float HoldProgress => holdTime > 0f ? Mathf.Clamp01(hold / holdTime) : 0f;
        public bool Flipped => transform.up.y < 0.5f;
        public bool InWater => body != null && WaterVolume.UnderwaterTime(body) > 0f;
        // Машину поставили на колёса (для обучения)
        public event System.Action Recovered;
        public event System.Action SupportedAfterRecovery;

        private void Awake()
        {
            body = GetComponent<Rigidbody>();
            recoveryWheels = GetComponentsInChildren<WheelCollider>(true);
        }

        private void OnDisable()
        {
            landingCheckUntil = 0f;
            if (recoveryDust != null)
                recoveryDust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void FixedUpdate()
        {
            if (landingCheckUntil <= 0f || body == null) return;
            if (Time.time > landingCheckUntil || !LocalPlayerRole.Controls(PlayerRole.Driver) ||
                !LocalPlayerRole.SimulatesPhysics || transform.up.y < .65f ||
                (body.position - expectedLanding).sqrMagnitude > 6f * 6f)
            {
                landingCheckUntil = 0f;
                return;
            }

            int count = 0;
            foreach (WheelCollider wheel in recoveryWheels)
            {
                if (count == groundContacts.Length) break;
                if (wheel == null || !wheel.enabled || !wheel.GetGroundHit(out WheelHit ground) ||
                    ground.collider == null || ground.collider.attachedRigidbody == body || ground.normal.y < .6f ||
                    (ground.point - expectedLanding).sqrMagnitude > 5f * 5f ||
                    WaterVolume.Contains(ground.point + Vector3.up * .05f)) continue;
                groundContacts[count++] = ground;
            }
            if (count < 2) return;
            landingCheckUntil = 0f;
            SupportedAfterRecovery?.Invoke();

            float dry = 1f - Mathf.InverseLerp(.10f, .42f, WheelEffects.Wetness);
            if (dry <= 0f || WakeBrush.Volume == null) return;
            for (int i = 0; i < count; ++i)
            {
                WheelHit touch = groundContacts[i];
                WheelEffects.Surface surface = WheelEffects.SurfaceOf(touch.collider);
                if (surface != WheelEffects.Surface.Gravel && surface != WheelEffects.Surface.Grass) continue;
                Vector3 point = touch.point + touch.normal * .075f;
                Vector3 side = Vector3.ProjectOnPlane(transform.right, touch.normal).normalized;
                side *= Vector3.Dot(point - transform.position, side) < 0f ? -1f : 1f;
                bool gravel = surface == WheelEffects.Surface.Gravel;
                PlayRecoveryDust(point, touch.normal, side, gravel, dry);
                // Only the crew authority confirms wheel contact. The other seat receives just this visual.
                GetComponent<CarDeformation>()?.ShareRecoveryDust(point, touch.normal, side, gravel, dry);
            }
        }

        internal void PlayRecoveryDust(Vector3 point, Vector3 normal, Vector3 side, bool gravel, float dry)
        {
            if (!isActiveAndEnabled || dry <= 0f || WakeBrush.Volume == null) return;
            if (recoveryDust == null)
                recoveryDust = WakeBrush.NewManual(transform, "Recovery / dry tyre settling", WakeBrush.Volume, 1, 24, .04f, false);
            Vector3 rear = Vector3.Cross(normal, side);
            var color = gravel
                ? new Color(.65f, .57f, .46f, .42f * dry) : new Color(.50f, .46f, .34f, .36f * dry);
            for (int p = 0; p < 4; ++p)
            {
                float spread = (p - 1.5f) * .23f;
                Vector3 drift = side * (.59f + .11f * p) + normal * (.29f + .06f * p) + rear * spread;
                WakeBrush.Emit(recoveryDust, point + rear * (.13f * spread), drift, .33f + p * .045f,
                    .42f + .08f * p, color, 31f * p + side.x * 47f);
            }
        }

        private void Update()
        {
            if (!LocalPlayerRole.Controls(PlayerRole.Driver) || !LocalPlayerRole.SimulatesPhysics || body == null)
            {
                Available = false;
                hold = 0f;
                return;
            }

            float dt = Time.deltaTime;
            flippedTime = Flipped ? flippedTime + dt : 0f;
            bool pushing = input != null && (input.Throttle > 0.3f || input.Brake > 0.3f);
            // Отпущенный газ (чтобы нажать R) застревание не сбрасывает — только движение
            if (body.linearVelocity.magnitude * 3.6f >= stuckSpeedKmh) stuckTime = 0f;
            else if (pushing) stuckTime += dt;
            // Из воды можно вытащить сразу, как машина ушла под поверхность
            bool wasAvailable = Available;
            Available = flippedTime > flippedDelay || stuckTime > stuckDelay || WaterVolume.UnderwaterTime(body) > 1f;

            if (Available && !wasAvailable) SoundLibrary.Play2D(SoundLibrary.Sfx.RecoveryReady, 0.75f);
            bool holding = GameKeys.IsPressed(GameAction.Recover) || (input != null && input.Options);
            hold = Available && holding ? hold + dt : 0f;
            if (hold >= holdTime)
                Recover();
        }

        private void Recover()
        {
            hold = 0f;
            flippedTime = 0f;
            stuckTime = 0f;
            Available = false;

            Vector3 origin = transform.position;
            Vector3 position = origin;
            bool submerged = WaterVolume.UnderwaterTime(body) > 0f;
            int agent = CarAgentType();
            NavMeshQueryFilter road = new NavMeshQueryFilter { agentTypeID = agent, areaMask = 1 << NavMesh.GetAreaFromName(RoadArea) };
            NavMeshQueryFilter any = new NavMeshQueryFilter { agentTypeID = agent, areaMask = NavMesh.AllAreas };
            // Из озера — сначала на ближайший берег (дно закрыто для NavMesh), от него уже ищется дорога
            if (submerged && NavMesh.SamplePosition(position, out NavMeshHit shore, waterSearchRadius, any))
                position = shore.position;
            bool hasStockRoad = NavMesh.SamplePosition(position, out NavMeshHit hit, searchRadius, road);
            if (hasStockRoad
                || NavMesh.SamplePosition(position, out hit, searchRadius, any))
                position = hit.position;
            position += Vector3.up * dropHeight;

            Vector3 forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            Quaternion rotation = Quaternion.LookRotation(forward.sqrMagnitude > 0.01f ? forward : Vector3.forward);

            if (LocalPlayerRole.IsSolo && FindFirstObjectByType<RoomController>() is { FreeDrive: true } &&
                FindFirstObjectByType<FreeDriveRoadRecovery>() is { } arrivals &&
                arrivals.TryGetPose(origin, forward, body, submerged ? waterSearchRadius : searchRadius,
                    out Vector3 roadPosition, out Quaternion roadHeading) &&
                (!hasStockRoad || FreeDriveRoadRecovery.DistanceScore(roadPosition, origin) <=
                    FreeDriveRoadRecovery.DistanceScore(position - Vector3.up*dropHeight, origin) + 25f))
            {
                position = roadPosition + Vector3.up*dropHeight;
                rotation = roadHeading;
            }
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = position;
            body.rotation = rotation;
            transform.SetPositionAndRotation(position, rotation);
            // Confirm settled, real wheel contacts on subsequent physics ticks before
            // playing the arrival-art cue. This does not choose or alter a recovery pose.
            expectedLanding = position;
            landingCheckUntil = Time.time + 1.55f;
            SoundLibrary.Play2D(SoundLibrary.Sfx.RecoveryDone, 0.85f);
            Recovered?.Invoke();
        }

        // NavMesh для машин запечён под тип агента «Car» (по нему ездят враги); без него — тип по умолчанию
        private static int CarAgentType()
        {
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
            {
                int id = NavMesh.GetSettingsByIndex(i).agentTypeID;
                if (NavMesh.GetSettingsNameFromID(id) == CarAgentName)
                    return id;
            }
            return 0;
        }
    }
}
