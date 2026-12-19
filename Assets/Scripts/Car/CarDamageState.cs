using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using RacingProject.Audio;
using RacingProject.Enemy;
using RacingProject.Network;

namespace RacingProject.Car
{
    // Поломки машины игроков, которые чувствуются в управлении. Решает сервер по каждому попаданию
    // (PlayerHealth.ServerHit: урон и откуда он пришёл), состояние уходит обоим игрокам в NetworkVariable:
    //  - пробитое колесо: машину тянет в его сторону, оно хуже держит дорогу, спущенная шина садится,
    //    голый диск искрит и скрежещет об асфальт;
    //  - пробитый радиатор (урон спереди): из-под капота пар, на газу мотор греется и теряет мощность;
    //  - трещины на лобовом стекле от попаданий спереди и разбитые пулями фары.
    // Ремкомплект (RepairKits) чинит всё сразу
    public class CarDamageState : NetworkBehaviour
    {
        [SerializeField] private PlayerHealth health;
        [SerializeField] private CarControllerSample controller;
        [SerializeField] private CarHeadlights headlights;
        [SerializeField] private CarWheelVisuals wheelVisuals;
        [SerializeField] private RadioChatter radio;
        [Tooltip("Колёса: передние, потом задние")]
        [SerializeField] private WheelCollider[] wheels = new WheelCollider[0];
        [Tooltip("С этого урона попадание считается тяжёлым (взрыв, таран, авария), меньше — пуля")]
        [SerializeField] private int heavyHit = 70;

        [Header("Колёса")]
        [SerializeField, Range(0f, 1f)] private float bulletPunctureChance = 0.006f;
        [SerializeField, Range(0f, 1f)] private float heavyPunctureChance = 0.3f;
        [Tooltip("Не чаще одного прокола за это время, с")]
        [SerializeField] private float punctureCooldown = 25f;
        [SerializeField] private int maxFlats = 2;
        [Tooltip("Радиус спущенного колеса, доля целого")]
        [SerializeField] private float flatRadius = 0.88f;
        [Tooltip("Боковое сцепление спущенного колеса, доля целого")]
        [SerializeField] private float flatGrip = 0.6f;
        [Tooltip("Сопротивление спущенного колеса: доля веса машины на каждый м/с скорости")]
        [SerializeField] private float flatDrag = 0.012f;
        [Tooltip("На сколько садится меш спущенного колеса, м")]
        [SerializeField] private float flatVisualDrop = 0.07f;
        [SerializeField] private Material sparkMaterial;
        [SerializeField] private AudioClip rimScrape;

        [Header("Радиатор")]
        [Tooltip("Столько урона спереди пробивает радиатор")]
        [SerializeField] private int frontDamageToBreak = 220;
        [Tooltip("Ниже этой доли прочности радиатор пробит в любом случае")]
        [SerializeField, Range(0f, 1f)] private float radiatorBelowHealth = 0.2f;
        [SerializeField] private ParticleSystem steam;
        [SerializeField] private AudioSource steamHiss;
        [Tooltip("Нагрев на полном газу и остывание без газа, доля в секунду")]
        [SerializeField] private float heatUp = 0.05f;
        [SerializeField] private float coolDown = 0.04f;
        [Tooltip("Мощность совсем перегретого мотора")]
        [SerializeField, Range(0f, 1f)] private float overheatPower = 0.45f;

        [Header("Стекло и фары")]
        [Tooltip("Лобовое стекло: центр, forward — наружу, масштаб — ширина и высота, м")]
        [SerializeField] private Transform windshield;
        [Tooltip("Атлас трещин 2×2, двусторонний прозрачный")]
        [SerializeField] private Material crackMaterial;
        [SerializeField] private int maxCracks = 7;
        [SerializeField, Range(0f, 1f)] private float bulletCrackChance = 0.1f;
        [SerializeField, Range(0f, 1f)] private float bulletHeadlightChance = 0.05f;
        [SerializeField, Range(0f, 1f)] private float heavyHeadlightChance = 0.5f;

        private readonly NetworkVariable<byte> flatMask = new NetworkVariable<byte>();
        private readonly NetworkVariable<bool> radiator = new NetworkVariable<bool>();
        private readonly NetworkVariable<float> heat = new NetworkVariable<float>();
        private readonly NetworkVariable<byte> headlightMask = new NetworkVariable<byte>();
        private NetworkList<uint> crackSites;
        private NetworkList<Vector4> scrapeMarks;
        private const float GlassHalfWidth = .465f, GlassHalfHeight = .435f;
        private readonly NetworkVariable<int> crackSeed = new NetworkVariable<int>();

        // Integrate every frame on the server; quantize only the network updates.
        private float serverHeat;
        private const float HeatSyncStep = 0.005f;
        private const float OverheatThreshold = 0.85f;
        private float nextPuncture;
        private int frontDamage;
        private bool overheatSaid;
        private bool warnedCrewOverheat;
        private float[] baseRadius;
        private float[] baseForward;
        private ParticleSystem[] rimSparks;
        private AudioSource[] rimAudio;
        private readonly List<MeshFilter> crackQuads = new List<MeshFilter>(7);
        private readonly RaycastHit[] rimTouches = new RaycastHit[8];
        private CarDeformation bodywork;
        private MeshFilter[] rimMeshes;
        private Vector2[] rimDimensions;
        private float[] rimNextSpark;
        private bool[] rimTouched;
        private bool steamStyled, steamWasActive;
        private float steamCredit, nextScuff;
        private uint fxRng = 0xb429ac81u;
        internal int ScrapeMarkCount => scrapeMarks == null ? 0 : scrapeMarks.Count;
        internal Vector4 GetScrapeMark(int index) => scrapeMarks[index];
        private MaterialPropertyBlock block;
        // Скорость машины по смещению: у второго игрока Rigidbody кинематический и своей скорости не знает
        private Vector3 lastPosition;
        private Vector3 velocity;
        private static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");

        // Для руля G29 и приборов
        public float Heat01 => heat.Value;
        public bool RadiatorBroken => radiator.Value;
        public bool Overheated => heat.Value > OverheatThreshold;
        public int FlatCount { get; private set; }
        // Куда тянет спущенное колесо: −1 влево … 1 вправо
        public float FlatPull { get; private set; }

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            // The server replicates compact cosmetic state, so both seats and late joiners see the same scars.
            crackSites = new NetworkList<uint>();
            scrapeMarks = new NetworkList<Vector4>();
            bodywork = GetComponent<CarDeformation>();
            lastPosition = transform.position;
            fxRng ^= unchecked((uint)GetInstanceID());
            rimMeshes = new MeshFilter[wheels.Length];
            rimDimensions = new Vector2[wheels.Length];
            rimNextSpark = new float[wheels.Length];
            rimTouched = new bool[wheels.Length];
            baseRadius = new float[wheels.Length];
            baseForward = new float[wheels.Length];
            rimSparks = new ParticleSystem[wheels.Length];
            rimAudio = new AudioSource[wheels.Length];
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                baseRadius[i] = wheels[i].radius;
                baseForward[i] = wheels[i].forwardFriction.stiffness;
            }
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                serverHeat = heat.Value;
                crackSeed.Value = Random.Range(1, int.MaxValue);
                if (health != null) health.ServerHitWithContact += OnServerHit;
            }
            flatMask.OnValueChanged += OnFlatChanged;
            headlightMask.OnValueChanged += OnHeadlightsChanged;
            crackSites.OnListChanged += OnCrackSitesChanged;
            ApplyFlats(flatMask.Value);
            ApplyHeadlights(0, headlightMask.Value, false);
            RefreshGlass(false);
        }

        public override void OnNetworkDespawn()
        {
            if (health != null) health.ServerHitWithContact -= OnServerHit;
            flatMask.OnValueChanged -= OnFlatChanged;
            headlightMask.OnValueChanged -= OnHeadlightsChanged;
            crackSites.OnListChanged -= OnCrackSitesChanged;
            ClearGlass();
            nextScuff = 0f;
            for (int i = 0; i < rimSparks.Length; ++i) StopRimEffects(i);
        }

        // ---------- сервер: решение по попаданию ----------

        private void OnServerHit(int damage, Vector3 source, Vector3? contact)
        {
            if (health.IsDead) return;
            bool heavy = damage >= heavyHit;
            Vector3 local = transform.InverseTransformPoint(source);
            local.y = 0f;
            Vector3 direction = local.sqrMagnitude > 0.01f ? local.normalized : Vector3.forward;

            int flats = CountBits(flatMask.Value);
            if (Time.time >= nextPuncture && flats < maxFlats && Random.value < (heavy ? heavyPunctureChance : bulletPunctureChance))
            {
                int wheel = NearestWheel(direction);
                if (wheel >= 0 && (flatMask.Value & (1 << wheel)) == 0)
                {
                    flatMask.Value = (byte)(flatMask.Value | (1 << wheel));
                    nextPuncture = Time.time + punctureCooldown;
                    TireBurstRpc(wheel);
                    if (radio != null) radio.SayCarEvent(RadioChatter.CarEvent.Flat);
                }
            }

            bool front = direction.z > 0.5f;
            if (front)
            {
                frontDamage += damage;
                if (headlights != null && Random.value < (heavy ? heavyHeadlightChance : bulletHeadlightChance))
                {
                    int lamp = NearestHeadlight(direction);
                    if (lamp >= 0) headlightMask.Value = (byte)(headlightMask.Value | (1 << lamp));
                }
                if (crackSites.Count < maxCracks && (heavy || Random.value < bulletCrackChance))
                    AddGlassDamage(source, contact, heavy);
            }
            bool wrecked = health.MaxHealth > 0 && (float)health.CurrentHealth / health.MaxHealth < radiatorBelowHealth;
            if (!radiator.Value && (frontDamage >= frontDamageToBreak || wrecked))
            {
                radiator.Value = true;
                if (radio != null) radio.SayCarEvent(RadioChatter.CarEvent.Radiator);
            }
        }

        // Колесо со стороны попадания
        private int NearestWheel(Vector3 direction)
        {
            int best = -1;
            float bestDot = float.MinValue;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                Vector3 local = transform.InverseTransformPoint(wheels[i].transform.position);
                local.y = 0f;
                float dot = Vector3.Dot(local.normalized, direction) + Random.Range(-0.3f, 0.3f);
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            return best;
        }

        private int NearestHeadlight(Vector3 direction)
        {
            int best = -1;
            float bestDot = float.MinValue;
            for (int i = 0; i < headlights.Count && i < 8; i++)
            {
                Vector3 local = headlights.LocalGlassPosition(i);
                float dot = Mathf.Sign(local.x) * direction.x + Random.Range(-0.4f, 0.4f);
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            return best;
        }

        // Ремкомплект: чинит всё; false — чинить было нечего
        public bool Repair(bool healthWasRestored = false)
        {
            if (!IsServer) return false;
            bool hadCracks = crackSites.Count > 0;
            bool hadBrokenLights = headlightMask.Value != 0;
            bool any = flatMask.Value != 0 || radiator.Value || hadBrokenLights || hadCracks || heat.Value > 0.01f;
            if (any || healthWasRestored) RestorePaint();
            if (!any)
            {
                if (healthWasRestored)
                {
                    frontDamage = 0;
                    overheatSaid = false;
                }
                return false;
            }

            flatMask.Value = 0;
            radiator.Value = false;
            serverHeat = 0f;
            heat.Value = 0f;
            headlightMask.Value = 0;
            if (hadCracks)
            {
                crackSites.Clear();
                crackSeed.Value = Random.Range(1, int.MaxValue);
            }
            frontDamage = 0;
            overheatSaid = false;
            if (hadBrokenLights && headlights != null) RepairHeadlightsRpc();
            return true;
        }

        [Rpc(SendTo.Everyone)]
        private void RepairHeadlightsRpc()
        {
            if (headlights != null) headlights.RepairAll();
        }

        [Rpc(SendTo.Everyone)]
        private void TireBurstRpc(int wheel)
        {
            if (wheel >= 0 && wheel < wheels.Length && wheels[wheel] != null)
                SoundLibrary.Play(SoundLibrary.Sfx.TireBurst, wheels[wheel].transform.position);
        }

        // ---------- состояние у обоих игроков ----------

        private void OnFlatChanged(byte previous, byte current)
        {
            ApplyFlats(current);
        }

        private void ApplyFlats(byte mask)
        {
            FlatCount = CountBits(mask);
            float pull = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                WheelCollider wheel = wheels[i];
                if (wheel == null) continue;
                bool flat = (mask & (1 << i)) != 0;
                if (wheelVisuals != null) wheelVisuals.SetFlat(wheel, flat ? flatVisualDrop : 0f);
                // Физику машины считает только тот, кто её ведёт
                wheel.radius = baseRadius[i] * (flat ? flatRadius : 1f);
                WheelFrictionCurve forward = wheel.forwardFriction;
                forward.stiffness = baseForward[i] * (flat ? 0.75f : 1f);
                wheel.forwardFriction = forward;
                if (controller != null) controller.SetDamageGrip(wheel, flat ? flatGrip : 1f);
                if (flat)
                {
                    float side = Mathf.Sign(transform.InverseTransformPoint(wheel.transform.position).x);
                    pull += side * (i < 2 ? 1f : 0.5f);
                    EnsureRimEffects(i);
                }
                else StopRimEffects(i);
            }
            FlatPull = Mathf.Clamp(pull, -1f, 1f);
        }

        private void EnsureRimEffects(int i)
        {
            if (rimSparks[i] == null)
            {
                BindRim(i);
                if (WakeBrush.Hot != null)
                    rimSparks[i] = WakeBrush.NewManual(transform, "Rim contact filaments", WakeBrush.Hot, 1, 25, .92f, true);
                else
                {
                    rimSparks[i] = EnemyWreck.MakeSparks(transform, sparkMaterial);
                    var main = rimSparks[i].main; main.maxParticles = 25;
                    var emission = rimSparks[i].emission; emission.enabled = false;
                    var shape = rimSparks[i].shape; shape.enabled = false;
                }
            }
            if (rimAudio[i] == null && rimScrape != null)
            {
                var source = wheels[i].gameObject.AddComponent<AudioSource>();
                source.clip = rimScrape;
                source.loop = true;
                source.spatialBlend = 1f;
                source.minDistance = 4f;
                source.maxDistance = 60f;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.dopplerLevel = 0f;
                source.volume = 0f;
                source.playOnAwake = false;
                source.priority = 144;
                if (steamHiss != null) source.outputAudioMixerGroup = steamHiss.outputAudioMixerGroup;
                rimAudio[i] = source;
            }
        }

        private void StopRimEffects(int i)
        {
            rimTouched[i] = false;
            rimNextSpark[i] = 0f;
            if (rimSparks[i] != null)
            {
                Destroy(rimSparks[i].gameObject);
                rimSparks[i] = null;
            }
            if (rimAudio[i] != null)
            {
                Destroy(rimAudio[i]);
                rimAudio[i] = null;
            }
        }

        private void OnHeadlightsChanged(byte previous, byte current) => ApplyHeadlights(previous, current, true);

        private void ApplyHeadlights(byte previous, byte current, bool fresh)
        {
            if (headlights == null) return;
            for (int i = 0; i < headlights.Count && i < 8; i++)
                if ((current & (1 << i)) != 0 && (previous & (1 << i)) == 0)
                {
                    headlights.Break(i, fresh);
                    if (fresh) SoundLibrary.Play(SoundLibrary.Sfx.Glass, transform.TransformPoint(headlights.LocalGlassPosition(i)), .6f);
                }
        }

        private void AddGlassDamage(Vector3 source, Vector3? contact, bool heavy)
        {
            if (windshield == null) return;
            Vector3 localSource = windshield.InverseTransformPoint(source);
            Vector3 site = contact.HasValue ? windshield.InverseTransformPoint(contact.Value) : localSource;

            if (contact.HasValue)
            {
                // Some car colliders sit just in front of the glazing. Preserve the actual ray XY
                // where it reaches the authored pane; never project a hood hit into the middle of the glass.
                Vector3 ray = site - localSource;
                if (Mathf.Abs(ray.z) > .0001f)
                {
                    float t = -localSource.z / ray.z;
                    float overhang = Mathf.Max(0f, t - 1f) * Vector3.Distance(source, contact.Value);
                    if (t >= 0f && overhang <= .68f)
                        site = localSource + ray * t;
                }
                if (!heavy && (Mathf.Abs(site.x) > GlassHalfWidth + .025f ||
                    Mathf.Abs(site.y) > GlassHalfHeight + .025f || Mathf.Abs(site.z) > .19f))
                    return;
            }
            else
            {
                Vector3 relative = transform.InverseTransformPoint(source);
                if (Mathf.Abs(relative.z) > 3.5f || Mathf.Abs(relative.x) > 1.8f || Mathf.Abs(site.z) > .60f)
                {
                    // Shock with no traced pane contact: stress starts at the appropriate seal edge.
                    // This includes front bumper/hood accidents; use their side, not a random screen position.
                    Vector3 center = windshield.InverseTransformPoint(transform.position);
                    Vector3 bearing = site - center;
                    float x = Mathf.Clamp(bearing.x / Mathf.Max(1f, Mathf.Abs(bearing.z)), -.40f, .40f);
                    float y = Mathf.Sign(bearing.y) * (GlassHalfHeight - .07f);
                    if (Mathf.Abs(bearing.x) > 1.28f * Mathf.Abs(bearing.y))
                    {
                        x = Mathf.Sign(bearing.x) * (GlassHalfWidth - .06f);
                        y = Mathf.Clamp(bearing.y / Mathf.Max(1f, Mathf.Abs(bearing.z)), -.35f, .35f);
                    }
                    site = new Vector3(x, y, 0f);
                }
            }

            var p = new Vector2(Mathf.Clamp(site.x, -GlassHalfWidth + .025f, GlassHalfWidth - .025f),
                Mathf.Clamp(site.y, -GlassHalfHeight + .025f, GlassHalfHeight - .025f));
            // A heavy hit can fork immediately beside its chip, not make a unrelated spiderweb across the glass.
            int add = Mathf.Min(heavy ? 2 : 1, maxCracks - crackSites.Count);
            for (int i = 0; i < add; ++i)
            {
                Vector2 q = p;
                if (i > 0) q += new Vector2(p.x > 0f ? -.088f : .088f, p.y > 0f ? -.060f : .060f);
                uint x = (uint)Mathf.RoundToInt(Mathf.InverseLerp(-.5f,.5f,q.x)*8191f);
                uint y = (uint)Mathf.RoundToInt(Mathf.InverseLerp(-.5f,.5f,q.y)*8191f);
                uint stamp = (uint)unchecked(crackSeed.Value + crackSites.Count * 17) & 63u;
                crackSites.Add((stamp << 26) | (y << 13) | x);
            }
        }

        private void OnCrackSitesChanged(NetworkListEvent<uint> change) =>
            RefreshGlass(change.Type == NetworkListEvent<uint>.EventType.Add && change.Index == crackSites.Count - 1);

        public override void OnDestroy()
        {
            ClearGlass();
            base.OnDestroy();
        }

        private void ClearGlass()
        {
            foreach (MeshFilter filter in crackQuads)
                if (filter != null)
                {
                    filter.gameObject.SetActive(false);
                    if (filter.sharedMesh != null) Destroy(filter.sharedMesh);
                    Destroy(filter.gameObject);
                }
            crackQuads.Clear();
        }

        private void RefreshGlass(bool audible)
        {
            if (windshield == null || crackMaterial == null) return;
            int current = crackSites.Count;
            if (current < crackQuads.Count) ClearGlass();
            for (int i = crackQuads.Count; i < current; i++)
            {
                uint packed = crackSites[i];
                float x = (packed & 8191u) / 8191f - .5f;
                float y = ((packed >> 13) & 8191u) / 8191f - .5f;
                var random = new System.Random(unchecked((int)packed ^ i * 7919));
                float size = Mathf.Lerp(.31f, .48f, (float)random.NextDouble());
                var scale = windshield.lossyScale;
                float halfX = size * .5f / Mathf.Max(.01f, Mathf.Abs(scale.x));
                float halfY = size * .5f / Mathf.Max(.01f, Mathf.Abs(scale.y));
                // Clip to the actual authored pane instead of showing the edge of a floating quad.
                float l = Mathf.Max(-GlassHalfWidth, x - halfX), r = Mathf.Min(GlassHalfWidth, x + halfX);
                float b = Mathf.Max(-GlassHalfHeight, y - halfY), t = Mathf.Min(GlassHalfHeight, y + halfY);
                var mesh = new Mesh { name = "Clipped fracture " + i, hideFlags = HideFlags.DontSave };
                const float surfaceOffset = .012f;
                mesh.vertices = new[] { new Vector3(l,b,surfaceOffset), new Vector3(r,b,surfaceOffset),
                    new Vector3(r,t,surfaceOffset), new Vector3(l,t,surfaceOffset) };
                mesh.triangles = new[] { 0,1,2, 0,2,3 };
                mesh.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
                mesh.RecalculateBounds();
                var flip = random.Next(2) == 1;
                float u0 = Mathf.InverseLerp(x-halfX,x+halfX,l), u1 = Mathf.InverseLerp(x-halfX,x+halfX,r);
                if (flip) { u0 = 1f-u0; u1 = 1f-u1; }
                float v0 = Mathf.InverseLerp(y-halfY,y+halfY,b), v1 = Mathf.InverseLerp(y-halfY,y+halfY,t);
                mesh.uv = new[] { new Vector2(u0,v0), new Vector2(u1,v0), new Vector2(u1,v1), new Vector2(u0,v1) };
                var go = new GameObject("Windshield fracture " + i, typeof(MeshFilter), typeof(MeshRenderer));
                go.layer = windshield.gameObject.layer;
                go.transform.SetParent(windshield, false);
                var filter = go.GetComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = crackMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                int cell = random.Next(4);
                block.SetVector(BaseMapSt, new Vector4(.5f,.5f,(cell%2)*.5f,(cell/2)*.5f));
                renderer.SetPropertyBlock(block);
                crackQuads.Add(filter);
                if (audible && i == current - 1)
                    SoundLibrary.Play(SoundLibrary.Sfx.Glass, windshield.TransformPoint(new Vector3(x,y,surfaceOffset)), .35f, 1.3f);
            }
        }

        private void UpdatePaintScrapes()
        {
            if (bodywork == null || Time.time < nextScuff ||
                !bodywork.TryGetSideContact(out var point, out _, out var tangent, out float strength) || strength < .25f) return;
            nextScuff = Time.time + .12f;
            Vector3 p = transform.InverseTransformPoint(point);
            if (Mathf.Abs(p.x) < .57f || Mathf.Abs(p.x) > 2.3f || p.y < -.65f || p.y > 1.5f || Mathf.Abs(p.z) > 3.35f)
                return;
            float direction = Vector3.Dot(transform.forward,tangent) < 0f ? -1f : 1f;
            var mark = new Vector4(p.x,p.y,p.z,strength * direction);
            for (int i = 0; i < scrapeMarks.Count; ++i)
            {
                var old = scrapeMarks[i];
                if (Mathf.Sign(old.x) != Mathf.Sign(mark.x) || Mathf.Abs(old.y-mark.y) > .11f || Mathf.Abs(old.z-mark.z) > .43f) continue;
                // More scraping can deepen this mark, but never heal it or re-spawn it at a different location.
                if (Mathf.Abs(old.w) + .11f < strength)
                {
                    old.w = strength * Mathf.Sign(old.w);
                    scrapeMarks[i] = old;
                }
                return;
            }
            if (scrapeMarks.Count < VehiclePaintWear.Capacity) scrapeMarks.Add(mark);
        }

        private void RestorePaint()
        {
            if (scrapeMarks.Count > 0) scrapeMarks.Clear();
            nextScuff = Time.time + .4f;
        }

        private void Update()
        {
            if (IsServer && IsSpawned)
            {
                UpdateHeat();
                UpdatePaintScrapes();
            }
            Vector3 step = transform.position - lastPosition;
            lastPosition = transform.position;
            if (Time.deltaTime > 0f)
                velocity = step.sqrMagnitude > 25f ? Vector3.zero : Vector3.Lerp(velocity,
                    Vector3.ClampMagnitude(step / Time.deltaTime,74f), 1f-Mathf.Exp(-Time.deltaTime*12f));
            UpdateSteam();
            if (heat.Value <= 0.7f || LocalPlayerRole.Current == PlayerRole.None) warnedCrewOverheat = false;
            else if (!warnedCrewOverheat && Overheated && health != null && !health.IsDead)
            {
                warnedCrewOverheat = true;
                SoundLibrary.Play2D(SoundLibrary.Sfx.RadiatorOverheat, 0.90f);
            }
            UpdateRims();
        }

        // Пробитый радиатор: на газу мотор греется, без газа остывает; перегретый теряет мощность
        private void UpdateHeat()
        {
            bool runningHot = radiator.Value && (health == null || !health.IsDead);
            float throttle = runningHot && controller != null ? Mathf.Clamp01(Mathf.Abs(controller.Throttle)) : 0f;
            float target = runningHot ? 0.3f + 0.7f * throttle : 0f;
            float rate = target > serverHeat ? heatUp * throttle : coolDown;
            serverHeat = Mathf.MoveTowards(serverHeat, target, rate * Time.deltaTime);

            float published = heat.Value;
            // Deliver the end stops and warning transitions even if the remaining delta is tiny.
            if (published != serverHeat && (Mathf.Abs(serverHeat - published) >= HeatSyncStep ||
                serverHeat == 0f || serverHeat == 1f || (serverHeat > OverheatThreshold) != (published > OverheatThreshold)))
                heat.Value = serverHeat;

            if (controller != null)
            {
                float power = radiator.Value ? 0.9f : 1f;
                if (serverHeat > 0.6f) power *= Mathf.Lerp(1f, overheatPower, Mathf.InverseLerp(0.6f, 1f, serverHeat));
                controller.DamagePower = power;
            }
            if (serverHeat > OverheatThreshold && !overheatSaid)
            {
                overheatSaid = true;
                if (radio != null) radio.SayCarEvent(RadioChatter.CarEvent.Overheat);
            }
            else if (serverHeat < 0.5f) overheatSaid = false;
        }

        private void UpdateSteam()
        {
            float amount = radiator.Value && (health == null || !health.IsDead) ? Mathf.Lerp(.25f,1f,heat.Value) : 0f;
            if (steam != null)
            {
                if (amount > 0f && !steamStyled)
                {
                    WakeBrush.Cloud(steam,2,.48f,1.08f,.23f,.58f,90);
                    var setup = steam.main;
                    setup.playOnAwake = false; setup.loop = true; setup.simulationSpace = ParticleSystemSimulationSpace.World;
                    setup.gravityModifier = 0f; setup.maxParticles = 90;
                    var emission = steam.emission; emission.enabled = false;
                    var shape = steam.shape; shape.enabled = false;
                    steamStyled = true;
                }
                if (amount > 0f)
                {
                    float travel = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.5f,18f,velocity.magnitude));
                    Vector3 flatFlow = Vector3.ProjectOnPlane(velocity,Vector3.up);
                    if (!steamWasActive) steamCredit = 4f;
                    steamCredit = Mathf.Min(6f,steamCredit + Mathf.Min(.06f,Time.deltaTime) * Mathf.Lerp(15f,44f,amount));
                    while (steamCredit >= 1f)
                    {
                        steamCredit--;
                        float q=Unit(), v=Unit();
                        Vector3 wind = flatFlow * Mathf.Lerp(.94f,.74f,travel);
                        Vector3 lift = Vector3.up * Mathf.Lerp(1.45f + q*1.35f,.19f + q*.32f,travel);
                        Vector3 spread = transform.right * (v-.5f) * (1f + .56f*travel);
                        WakeBrush.Emit(steam,steam.transform.position+transform.right*(v-.5f)*.24f,wind+lift+spread,
                            Mathf.Lerp(.28f,.49f,q), Mathf.Lerp(.57f,1.14f,v),
                            new Color(.77f,.87f,.9f,Mathf.Lerp(.49f,.31f,travel)*Mathf.Lerp(.75f,1f,amount)),
                            Unit()*360f);
                    }
                }
                else
                {
                    steamCredit = 0f;
                    if (steamWasActive) steam.Clear(false);
                }
                steamWasActive = amount > 0f;
            }
            if (steamHiss != null)
            {
                steamHiss.volume = Mathf.MoveTowards(steamHiss.volume, amount * .55f, Time.deltaTime);
                if (steamHiss.volume > .001f && !steamHiss.isPlaying) steamHiss.Play();
                else if (steamHiss.volume <= .001f && steamHiss.isPlaying) steamHiss.Stop();
            }
        }

        private float Unit()
        {
            fxRng ^= fxRng << 13; fxRng ^= fxRng >> 17; fxRng ^= fxRng << 5;
            return (fxRng >> 8) * (1f / 16777216f);
        }

        // Диск спущенного колеса на ходу высекает искры и скрежещет
        private void BindRim(int index)
        {
            if (rimMeshes[index] != null || wheels[index] == null) return;
            Vector3 wheelCenter = wheels[index].transform.position;
            float nearest = .49f;
            foreach (var filter in GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (mesh == null || mesh.subMeshCount < 4 || !filter.TryGetComponent(out MeshRenderer renderer))
                    continue;
                Material[] materials = renderer.sharedMaterials;
                // Tahoe has separate metallic rim and tire submeshes. Use the actual rim extents.
                bool isTahoeWheel = false;
                int metalIndex = -1;
                for (int i = 0; i < Mathf.Min(materials.Length,mesh.subMeshCount); ++i)
                {
                    if (materials[i] == null) continue;
                    string materialName = materials[i].name;
                    if (materialName.IndexOf("wheel1b_diff", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        isTahoeWheel = true; // brake disc confirms the mesh, but is not the ground-facing rim
                    if (materialName.Equals("Chrome",System.StringComparison.OrdinalIgnoreCase))
                        metalIndex = i;
                }
                if (!isTahoeWheel || metalIndex < 0) continue;
                float d = (filter.transform.position - wheelCenter).sqrMagnitude;
                if (d >= nearest) continue;
                Bounds bounds = mesh.GetSubMesh(metalIndex).bounds;
                float radius = Mathf.Max(bounds.extents.y,bounds.extents.z);
                float lip = Mathf.Max(Mathf.Abs(bounds.min.x),Mathf.Abs(bounds.max.x));
                if (radius < .10f || radius > .42f) continue;
                nearest = d;
                rimMeshes[index] = filter;
                rimDimensions[index] = new Vector2(radius,lip);
            }
        }

        private bool CheckRimContact(int index, out RaycastHit hit)
        {
            hit = default;
            var mesh = rimMeshes[index];
            if (mesh == null || !mesh.gameObject.activeInHierarchy) return false;
            var wheel = wheels[index];
            Transform visual = mesh.transform;
            Vector3 up = transform.up;
            if (wheel.GetGroundHit(out WheelHit ground) && Vector3.Dot(ground.normal,up) > .6f)
                up = ground.normal;
            Vector3 axle = visual.right;
            Vector3 down = Vector3.ProjectOnPlane(-up,axle).normalized;
            if (down.sqrMagnitude < .5f) return false;
            float side = Mathf.Sign(transform.InverseTransformPoint(visual.position).x);
            Vector3 outside = axle * (side * Mathf.Sign(Vector3.Dot(axle,transform.right)));
            Vector3 scale = visual.lossyScale;
            Vector3 lip = visual.position + down*(rimDimensions[index].x*Mathf.Abs(scale.y)) +
                outside*(rimDimensions[index].y*Mathf.Abs(scale.x));

            // Probe only a few centimetres around metal, not the suspension travel or the tyre sole.
            // The short outer probe can meet the vertical curb face as well as an up-facing surface.
            float best = .056f;
            int count = Physics.SphereCastNonAlloc(lip+up*.056f,.032f,-up,rimTouches,best,~0,QueryTriggerInteraction.Ignore);
            bool found = ClosestExternal(count, ref best, ref hit);
            if (!found)
            {
                best = .068f;
                count = Physics.SphereCastNonAlloc(lip-outside*.034f,.028f,outside,rimTouches,best,~0,QueryTriggerInteraction.Ignore);
                found = ClosestExternal(count, ref best, ref hit);
            }
            return found;
        }

        private bool ClosestExternal(int count, ref float best, ref RaycastHit hit)
        {
            bool found = false;
            for (int i = 0; i < count; ++i)
            {
                RaycastHit candidate = rimTouches[i];
                if (candidate.collider == null || candidate.distance <= .001f || candidate.distance > best ||
                    candidate.collider.transform.IsChildOf(transform)) continue;
                hit = candidate;
                best = candidate.distance;
                found = true;
            }
            return found;
        }

        private void UpdateRims()
        {
            if (FlatCount == 0 || Time.deltaTime <= 0f) return;
            float speed = velocity.magnitude;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (rimSparks[i] == null || wheels[i] == null) continue;
                RaycastHit hit = default;
                bool touching = speed > 3f && CheckRimContact(i, out hit);
                float amount = touching ? Mathf.InverseLerp(3f,22f,speed) : 0f;
                if (touching && Time.time >= rimNextSpark[i])
                {
                    // A handful at the actual contact, separated by a dark interval rather than a stream.
                    rimNextSpark[i] = Time.time + Mathf.Lerp(.61f,.31f,amount) + Unit()*.13f;
                    Vector3 skid = Vector3.ProjectOnPlane(velocity,hit.normal).normalized;
                    if (skid.sqrMagnitude < .1f) skid = transform.forward;
                    int count = Mathf.RoundToInt(Mathf.Lerp(3f,rimTouched[i] ? 6f : 9f,amount));
                    for (int j = 0; j < count; ++j)
                    {
                        float a = Unit(), b = Unit();
                        WakeBrush.Emit(rimSparks[i],hit.point + hit.normal*(.022f + b*.038f),
                            velocity*.23f - skid*(2.5f+a*5.2f) + hit.normal*(1f+2.7f*b)
                            + transform.right*(Unit()-.5f)*1.6f,.016f+b*.030f,.075f+a*.116f,
                            Color.Lerp(new Color(.96f,.39f,.08f,.85f),new Color(1f,.88f,.58f,.92f),b), a*360f);
                    }
                }
                rimTouched[i] = touching;
                if (rimAudio[i] != null)
                {
                    rimAudio[i].volume = Mathf.MoveTowards(rimAudio[i].volume, amount * .7f, Time.deltaTime * 3f);
                    rimAudio[i].pitch = .85f + amount * .35f;
                    if (!AudioListener.pause && rimAudio[i].volume > .01f && !rimAudio[i].isPlaying) rimAudio[i].Play();
                    else if (rimAudio[i].volume <= .002f && rimAudio[i].isPlaying) rimAudio[i].Stop();
                }
            }
        }

        // Спущенное колесо тормозит свою сторону — машину тянет вбок
        private void FixedUpdate()
        {
            if (!LocalPlayerRole.SimulatesPhysics || flatMask.Value == 0 || controller == null) return;
            Rigidbody body = controller.GetComponent<Rigidbody>();
            if (body == null || body.isKinematic) return;
            for (int i = 0; i < wheels.Length; i++)
            {
                if ((flatMask.Value & (1 << i)) == 0 || wheels[i] == null || !wheels[i].isGrounded) continue;
                Vector3 point = wheels[i].transform.position;
                float forward = Vector3.Dot(body.GetPointVelocity(point), transform.forward);
                body.AddForceAtPosition(-transform.forward * (forward * flatDrag * body.mass * Physics.gravity.magnitude * 0.25f), point);
            }
        }

        private static int CountBits(int mask)
        {
            int count = 0;
            for (; mask != 0; mask &= mask - 1) count++;
            return count;
        }
    }
}
