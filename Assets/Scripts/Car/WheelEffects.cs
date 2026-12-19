using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using RacingProject.Network;

namespace RacingProject.Car
{
    // Дым из-под колёс и следы шин при пробуксовке и заносе. Проскальзывание колёс знает только хост
    // (у него физика), напарнику оно приходит по сети байтом на колесо; точку касания с дорогой
    // каждый игрок находит лучом вниз от колеса
    public class WheelEffects : RoleSyncedBehaviour
    {
        [SerializeField] private WheelCollider[] wheels;
        [Tooltip("Шаблон дыма: копируется на каждое колесо")]
        [SerializeField] private ParticleSystem smokeTemplate;
        [SerializeField] private Material skidMaterial;

        [Header("Проскальзывание")]
        [Tooltip("Продольное проскальзывание, с которого начинается эффект (буксование, блокировка)")]
        [SerializeField] private float forwardSlipStart = 0.45f;
        [Tooltip("Боковое проскальзывание, с которого начинается эффект (занос)")]
        [SerializeField] private float sidewaysSlipStart = 0.25f;
        [Tooltip("Проскальзывание сверх порога, при котором эффект на полную")]
        [SerializeField] private float slipRange = 0.6f;

        [Header("Дым")]
        [SerializeField] private float maxSmokeRate = 45f;
        [Tooltip("Медленнее этого колесо не дымит и не оставляет следов, м/с: на месте проскальзывание шумит")]
        [SerializeField] private float minSpeed = 1.5f;

        [Header("Следы")]
        [Tooltip("Следы появляются от этой силы проскальзывания (0–1)")]
        [SerializeField, Range(0f, 1f)] private float skidStart = 0.25f;
        [SerializeField] private float skidWidth = 0.5f;
        [SerializeField] private float skidLifetime = 25f;
        [SerializeField] private LayerMask groundMask = ~0;

        [Header("Звук шин")]
        [Tooltip("Визг при проскальзывании (петля)")]
        [SerializeField] private AudioClip skidClip;
        [Tooltip("Шорох качения по асфальту, гравию и траве/грунту (петли)")]
        [SerializeField] private AudioClip roadClip;
        [SerializeField] private AudioClip gravelClip;
        [SerializeField] private AudioClip grassClip;
        [SerializeField] private AudioClip wetClip;
        [SerializeField] private AudioClip scrubClip;
        [SerializeField] private AudioClip[] landingClips = new AudioClip[0];
        [SerializeField] private AudioMixerGroup audioOutput;
        [SerializeField, Range(0f, 1f)] private float skidVolume = 0.7f;
        [SerializeField, Range(0f, 1f)] private float rollVolume = 0.45f;
        [Tooltip("Скорость, на которой шорох качения звучит в полную силу, м/с")]
        [SerializeField] private float rollFullSpeed = 25f;

        [Header("Пыль")]
        [Tooltip("Шаблон пыли из-под колёс на гравии и траве: копируется на каждое колесо")]
        [SerializeField] private ParticleSystem dustTemplate;
        [SerializeField] private float maxDustRate = 30f;
        [Tooltip("Скорость, на которой пыль летит в полную силу, м/с")]
        [SerializeField] private float dustFullSpeed = 20f;

        // Покрытие под колесом: от него зависят шорох и пыль
        public enum Surface { None, Asphalt, Gravel, Grass }

        private byte[] slip;
        // Сглаженная сила проскальзывания: у хоста она скачет от кадра к кадру, а по сети приходит рывками
        private float[] shown;
        private ParticleSystem[] smoke;
        private TrailRenderer[] skids;
        private Vector3[] lastPositions;
        private ParticleSystem[] dust;
        private WheelRoadArt roadArt;
        private bool[] visualSupports;
        private AudioSource skidSource;
        private AudioSource roadSource;
        private AudioSource gravelSource;
        private AudioSource grassSource;
        private AudioSource wetSource;
        private AudioSource scrubSource;
        private bool havePreviousWheelPositions;
        private AudioSource suspensionSource;
        private Vector3 previousChassis;
        private float airborneTime, fallingSpeed, landingCooldown;
        private bool hasTouchedGround;
        private int lastLanding = -1;
        // Доли колёс на каждом покрытии и средняя скорость колёс за кадр: из них громкость петель
        private float roadShare, gravelShare, grassShare, wheelSpeed, maxSlip;

        // Сырость дороги 0–1 (дождь): пыль сменяется брызгами, их задаёт погода
        public static float Wetness { get; set; }

        private void Awake()
        {
            slip = new byte[wheels.Length];
            shown = new float[wheels.Length];
            smoke = new ParticleSystem[wheels.Length];
            skids = new TrailRenderer[wheels.Length];
            lastPositions = new Vector3[wheels.Length];
            visualSupports = new bool[wheels.Length];
            roadArt = gameObject.AddComponent<WheelRoadArt>();
            roadArt.Bind(wheels.Length);
            for (int i = 0; i < wheels.Length; i++)
            {
                if (smokeTemplate == null || wheels[i] == null) continue;
                smoke[i] = Instantiate(smokeTemplate, smokeTemplate.transform.parent);
                smoke[i].name = "WheelSmoke " + wheels[i].name;
                smoke[i].gameObject.SetActive(true);
            }
            if (smokeTemplate != null)
                smokeTemplate.gameObject.SetActive(false);

            dust = new ParticleSystem[wheels.Length];
            for (int i = 0; i < wheels.Length; i++)
            {
                if (dustTemplate == null || wheels[i] == null) continue;
                dust[i] = Instantiate(dustTemplate, dustTemplate.transform.parent);
                dust[i].name = "WheelDust " + wheels[i].name;
                dust[i].gameObject.SetActive(true);
            }
            if (dustTemplate != null)
                dustTemplate.gameObject.SetActive(false);

            skidSource = CreateLoop("TyreSkid", skidClip);
            roadSource = CreateLoop("TyreRoad", roadClip);
            gravelSource = CreateLoop("TyreGravel", gravelClip);
            grassSource = CreateLoop("TyreGrass", grassClip);
            wetSource = CreateLoop("TyreWetSpray", wetClip);
            scrubSource = CreateLoop("TyreShoulder", scrubClip);
            previousChassis = transform.position;
            if (landingClips != null && landingClips.Length != 0)
            {
                var node = new GameObject("SuspensionContact");
                node.transform.SetParent(transform, false);
                suspensionSource = node.AddComponent<AudioSource>();
                suspensionSource.playOnAwake = false;
                suspensionSource.priority = 101;
                suspensionSource.spatialBlend = .56f;
                suspensionSource.minDistance = 4f;
                suspensionSource.maxDistance = 70f;
                suspensionSource.dopplerLevel = 0f;
                suspensionSource.outputAudioMixerGroup = audioOutput;
            }
        }

        private AudioSource CreateLoop(string name, AudioClip clip)
        {
            if (clip == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.volume = 0f;
            source.spatialBlend = 0.6f;
            source.minDistance = 5f;
            source.maxDistance = 90f;
            source.dopplerLevel = 0f;
            source.outputAudioMixerGroup = audioOutput;
            source.playOnAwake = false;
            source.priority = 112;
            return source;
        }

        // Покрытие по коллайдеру: террейн — трава и грунт, дорожный материал с «Gravel» — гравий, остальное — асфальт
        public static Surface SurfaceOf(Collider collider)
        {
            if (collider == null) return Surface.None;
            if (collider is TerrainCollider) return Surface.Grass;
            PhysicsMaterial material = collider.sharedMaterial;
            if (material != null && material.name.Contains("Gravel")) return Surface.Gravel;
            return Surface.Asphalt;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            bool physicsOwner = LocalPlayerRole.SimulatesPhysics;
            if (physicsOwner) MeasureSlip();
            roadArt.BeginFrame(dt);

            int road = 0, gravel = 0, grass = 0, counted = 0, suspensionContacts = 0;
            float speedSum = 0f, slipMax = 0f;
            for (int i = 0; i < wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                shown[i] = Mathf.MoveTowards(shown[i], slip[i] / 255f, Time.deltaTime * 4f);
                float amount = shown[i];
                var wheel = wheels[i];
                float scale = Mathf.Abs(wheel.transform.lossyScale.y);
                float suspensionReach = (wheel.radius + wheel.suspensionDistance) * scale;
                bool grounded = Physics.Raycast(wheel.transform.TransformPoint(wheel.center), -wheel.transform.up, out RaycastHit ground,
                    suspensionReach + 0.3f,
                    groundMask, QueryTriggerInteraction.Ignore) && !ground.collider.transform.IsChildOf(transform);
                // Скорость колеса по его перемещению: одинаково у хоста и у напарника
                Vector3 position = wheels[i].transform.position;
                Vector3 travel = havePreviousWheelPositions ? position - lastPositions[i] : Vector3.zero;
                float distance = travel.magnitude;
                bool continuous = dt > 0f && dt < .21f && distance < 8f;
                if (!continuous) travel = Vector3.zero;
                float speed = continuous ? Mathf.Min(105f, distance / dt) : 0f;
                lastPositions[i] = position;
                if (!grounded || speed < minSpeed) amount = 0f;

                Surface surface = grounded ? SurfaceOf(ground.collider) : Surface.None;
                counted++;
                speedSum += grounded ? speed : 0f;
                slipMax = Mathf.Max(slipMax, surface == Surface.Asphalt ? amount : amount * 0.35f);
                if (surface == Surface.Asphalt) road++;
                else if (surface == Surface.Gravel) gravel++;
                else if (surface == Surface.Grass) grass++;
                // The old longer ray is useful for audio but does not mean a tyre is on the surface.
                // Reuse the host's measured WheelHit; clients use the actual suspension envelope.
                bool touching = grounded && (physicsOwner ? visualSupports[i] : ground.distance <= suspensionReach + .075f * scale);
                // The long surface probe is not a landing. Trust the WheelCollider on the simulator;
                // the interpolated passenger uses full tyre reach plus just 1 cm of contact tolerance.
                if (physicsOwner ? visualSupports[i] : grounded && ground.distance <= suspensionReach + .01f)
                    suspensionContacts++;
                float film = roadArt.Sample(i, surface, touching, ground, travel, speed, dt, skidWidth, out float settle);
                bool skidding = touching && film < WheelRoadArt.WetThreshold && surface == Surface.Asphalt &&
                    amount >= (skids[i] != null ? skidStart * 0.5f : skidStart);
                UpdateSkid(i, skidding, ground);
                VehicleSurfaceArt.Tick(smoke[i], dust[i], surface, film, amount, speed, touching, ground, transform.forward,
                    travel, settle, maxSmokeRate, maxDustRate, dustFullSpeed);
            }

            havePreviousWheelPositions = true;
            if (counted > 0)
            {
                roadShare = road / (float)counted;
                gravelShare = gravel / (float)counted;
                grassShare = grass / (float)counted;
                wheelSpeed = speedSum / counted;
            }
            maxSlip = slipMax;
            UpdateSuspension(suspensionContacts);
            UpdateAudio();
        }

        // Громкость петель: шорох — по скорости и доле колёс на покрытии, визг — по сильнейшему проскальзыванию
        private void UpdateAudio()
        {
            float roll = Mathf.Clamp01(wheelSpeed / Mathf.Max(1f, rollFullSpeed));
            float travel = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.6f, 3.2f, wheelSpeed));
            float rollCurve = Mathf.Sqrt(roll) * travel;
            float rollPitch = Mathf.Lerp(.68f, 1.26f, roll);
            float wet = Mathf.Clamp01(Wetness);
            float slip = Mathf.Clamp01(maxSlip);
            float take = LocalPlayerRole.Current == PlayerRole.None ? 0f : 1f;
            SetLoop(roadSource, take * rollVolume * rollCurve * roadShare * Mathf.Lerp(1f, wetSource != null ? .43f : 1f, wet), rollPitch);
            SetLoop(gravelSource, take * rollVolume * 1.18f * rollCurve * gravelShare, rollPitch);
            SetLoop(grassSource, take * rollVolume * .94f * rollCurve * grassShare, rollPitch);
            float water = rollCurve * wet * (roadShare + gravelShare * .38f);
            SetLoop(wetSource, take * rollVolume * water * 1.31f, Mathf.Lerp(.72f, 1.31f, roll));
            float edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.035f, .42f, slip));
            float lockUp = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.28f, .92f, slip));
            SetLoop(scrubSource, take * skidVolume * edge * (1f - .62f * lockUp) * roadShare * travel *
                                 Mathf.Lerp(.82f, .39f, wet), Mathf.Lerp(.81f, 1.15f, slip));
            SetLoop(skidSource, take * skidVolume * (scrubSource == null ? slip : lockUp) * travel *
                                Mathf.Lerp(1f, .47f, wet), Mathf.Lerp(.86f, 1.15f, slip));
        }

        private void UpdateSuspension(int contacts)
        {
            float dt = Time.deltaTime;
            Vector3 position = transform.position;
            Vector3 delta = position - previousChassis;
            previousChassis = position;
            bool discontinuity = dt <= 0f || dt > .3f || delta.sqrMagnitude > 64f;
            if (discontinuity || LocalPlayerRole.Current == PlayerRole.None || suspensionSource == null)
            {
                airborneTime = fallingSpeed = 0f;
                hasTouchedGround = false;
                return;
            }
            if (contacts == 0)
            {
                if (hasTouchedGround)
                {
                    airborneTime += dt;
                    fallingSpeed = Mathf.Max(fallingSpeed, -delta.y / dt);
                }
                return;
            }
            if (airborneTime > .16f && fallingSpeed > 1.4f && Time.time >= landingCooldown && !AudioListener.pause)
            {
                int count = landingClips.Length;
                // Do not immediately repeat a take; no per-event allocations.
                int i = lastLanding < 0 || count == 1 ? Random.Range(0, count) : (lastLanding + Random.Range(1, count)) % count;
                if (landingClips[i] != null)
                {
                    float force = Mathf.InverseLerp(1.4f, 9.5f, fallingSpeed);
                    suspensionSource.pitch = Mathf.Lerp(1.08f, .89f, force);
                    suspensionSource.PlayOneShot(landingClips[i], Mathf.Lerp(.28f, .87f, force));
                    lastLanding = i;
                    landingCooldown = Time.time + .48f;
                }
            }
            hasTouchedGround = true;
            airborneTime = fallingSpeed = 0f;
        }

        private static void SetLoop(AudioSource source, float volume, float pitch)
        {
            if (source == null) return;
            source.volume = Mathf.MoveTowards(source.volume, volume, Time.deltaTime * 3f);
            source.pitch = pitch;
            if (source.volume > .0015f && !source.isPlaying && !AudioListener.pause) source.Play();
            else if (source.volume < .0007f && source.isPlaying) source.Stop();
        }

        // Хост: сила проскальзывания 0–1 по каждому колесу
        private void MeasureSlip()
        {
            for (int i = 0; i < wheels.Length; i++)
            {
                float amount = 0f;
                WheelHit hit = default;
                visualSupports[i] = wheels[i] != null && wheels[i].GetGroundHit(out hit);
                if (visualSupports[i])
                {
                    float forward = Mathf.Abs(hit.forwardSlip) - forwardSlipStart;
                    float sideways = Mathf.Abs(hit.sidewaysSlip) - sidewaysSlipStart;
                    amount = Mathf.Clamp01(Mathf.Max(forward, sideways) / slipRange);
                }
                slip[i] = (byte)Mathf.RoundToInt(amount * 255f);
            }
        }

        // Каждый след — отдельный TrailRenderer: если выключать и снова включать один и тот же,
        // новая полоса соединялась бы со старой через всю дорогу
        private void UpdateSkid(int i, bool active, RaycastHit ground)
        {
            if (active)
            {
                if (skids[i] == null)
                    skids[i] = CreateSkid();
                skids[i].transform.SetPositionAndRotation(ground.point + ground.normal * 0.02f, Quaternion.LookRotation(ground.normal));
            }
            else if (skids[i] != null)
            {
                skids[i].emitting = false;
                // Пустой след (одна точка) убираем сразу
                Destroy(skids[i].gameObject, skids[i].positionCount < 2 ? 0f : skidLifetime);
                skids[i] = null;
            }
        }

        private TrailRenderer CreateSkid()
        {
            var go = new GameObject("SkidMark");
            var trail = go.AddComponent<TrailRenderer>();
            trail.sharedMaterial = skidMaterial;
            trail.time = skidLifetime;
            trail.minVertexDistance = 0.3f;
            trail.widthMultiplier = skidWidth;
            // Плоско на дороге: TransformZ кладёт полосу перпендикулярно оси Z объекта, а Z смотрит вдоль нормали
            trail.alignment = LineAlignment.TransformZ;
            trail.textureMode = LineTextureMode.Tile;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0.8f, 0.7f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = gradient;
            return trail;
        }

        public override void Serialize(SyncStream stream)
        {
            for (int i = 0; i < slip.Length; i++)
                stream.Serialize(ref slip[i]);
        }

        private void OnEnable()
        {
            if (roadArt != null) roadArt.enabled = true;
        }

        private void OnDisable()
        {
            havePreviousWheelPositions = false;
            hasTouchedGround = false;
            airborneTime = fallingSpeed = 0f;
            if (roadArt != null) roadArt.enabled = false;
        }

        private void OnDestroy()
        {
            // Последние следы остаются на дороге и исчезают сами
            if (skids == null) return;
            foreach (TrailRenderer skid in skids)
                if (skid != null)
                {
                    skid.emitting = false;
                    Destroy(skid.gameObject, skidLifetime);
                }
        }
    }
}
