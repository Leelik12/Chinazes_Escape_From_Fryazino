using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Effects;

namespace RacingProject.Car
{
    // Фары машины игроков: у каждой — свет с маской (cookie), светящееся стекло и слабый луч в воздухе
    // (в дождь луч и ореол стекла заметнее). Сильный удар рядом с фарой заставляет её мигнуть, а если
    // от кузова оторвалось стекло фары — она гаснет до конца раунда. Отрыв деталей приходит из CarDeformation
    // у каждого игрока, поэтому разбитые фары у обоих одинаковые. Пули разбивают фары через CarDamageState,
    // ремкомплект их чинит
    public class CarHeadlights : MonoBehaviour
    {
        [System.Serializable]
        public class Headlight
        {
            public Light light;
            [Tooltip("Ореол стекла фары")]
            public Transform glow;
            [HideInInspector] public float intensity;
            [System.NonSerialized] public Quaternion mountRotation;
            [HideInInspector] public Vector3 glowScale;
            [HideInInspector] public Renderer beam;
            [HideInInspector] public bool broken;
            [HideInInspector] public float flicker;
        }

        [SerializeField] private Headlight[] headlights = new Headlight[0];
        [SerializeField] private CarDeformation deformation;

        [Header("Луч в воздухе")]
        [SerializeField] private Material beamMaterial;
        [SerializeField] private float beamLength = 18f;
        [SerializeField] private float beamRadius = 3.5f;
        [SerializeField, Range(0f, 1f)] private float beamAlpha = 0.18f;
        [Tooltip("Яркость луча в сухую погоду и в дождь")]
        [SerializeField] private float dryBeam = 0.25f;
        [SerializeField] private float wetBeam = 1f;
        [Tooltip("На сколько крупнее ореол стекла в дождь")]
        [SerializeField] private float wetGlowGrow = 0.5f;
        [Tooltip("С какого расстояния от камеры луч начинает проявляться, м (чтобы не слепил водителя и стрелка)")]
        [SerializeField] private float beamNearFade = 5f;

        [Header("Повреждения")]
        [Tooltip("Оторванное стекло ближе этого к фаре разбивает её, м")]
        [SerializeField] private float breakRadius = 1.3f;
        [Tooltip("Удар ближе этого к фаре заставляет её мигнуть, м")]
        [SerializeField] private float flickerRadius = 3f;
        [Tooltip("Скорость удара, с которой фара мигает, м/с")]
        [SerializeField] private float flickerSpeed = 6f;

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
        private MaterialPropertyBlock block;
        private Mesh beamMesh;
        private Color beamColor = Color.white;
        private int roadMask;
        private float nextAimSample, targetPitch, roadPitch;

        public int BrokenCount
        {
            get
            {
                int count = 0;
                foreach (Headlight h in headlights) if (h.broken) count++;
                return count;
            }
        }

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            int road = LayerMask.NameToLayer("Road");
            roadMask = road < 0 ? 0 : 1 << road;
            if (beamMaterial != null && beamMaterial.HasProperty(ColorId)) beamColor = beamMaterial.GetColor(ColorId);
            foreach (Headlight h in headlights)
            {
                if (h.light == null) continue;
                h.intensity = h.light.intensity;
                h.mountRotation = h.light.transform.localRotation;
                if (h.glow != null) h.glowScale = h.glow.localScale;
                if (beamMaterial != null) h.beam = CreateBeam(h.light.transform);
            }
        }

        private Renderer CreateBeam(Transform parent)
        {
            var go = new GameObject("Beam", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(parent, false);
            // Конус строится в мировых метрах, а машина отмасштабирована
            go.transform.localScale = Vector3.one / Mathf.Max(0.01f, parent.lossyScale.x);
            if (beamMesh == null) beamMesh = Searchlight.BuildCone(beamLength, beamRadius, beamAlpha);
            go.GetComponent<MeshFilter>().sharedMesh = beamMesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = beamMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private void OnDestroy()
        {
            // Generated for this car, shared by its lights; never destroy the shared material.
            if (beamMesh != null) Destroy(beamMesh);
        }

        private void OnEnable()
        {
            if (deformation == null) deformation = GetComponent<CarDeformation>();
            if (deformation == null) return;
            deformation.PartsDetached += OnPartsDetached;
        }

        private void OnDisable()
        {
            if (roadPitch != 0f)
            {
                foreach (Headlight h in headlights)
                    if (h.light != null) h.light.transform.localRotation = h.mountRotation;
            }
            nextAimSample = targetPitch = roadPitch = 0f;
            if (deformation == null) return;
            deformation.PartsDetached -= OnPartsDetached;
        }

        private void OnPartsDetached(Vector3 point, int count, bool glass)
        {
            if (!glass) return;
            for (int i = 0; i < headlights.Length; ++i)
            {
                Headlight h = headlights[i];
                if (h.light != null && !h.broken && Vector3.Distance(GlassPosition(h), point) < breakRadius)
                    Break(i);
            }
        }

        private static Vector3 GlassPosition(Headlight h) => h.glow != null ? h.glow.position : h.light.transform.position;

        // Для CarDamageState: фары по порядку, их стекло в осях машины, разбить пулей и починить ремкомплектом
        public int Count => headlights.Length;

        public Vector3 LocalGlassPosition(int index)
        {
            Headlight h = headlights[index];
            return h.light != null ? transform.InverseTransformPoint(GlassPosition(h)) : Vector3.zero;
        }

        private const float ExtinctionTime = .66f;

        public void Break(int index, bool transient = true)
        {
            if (index < 0 || index >= headlights.Length || headlights[index].broken) return;
            headlights[index].broken = true;
            // A lamp that was already broken in an initial network snapshot is simply dark.
            headlights[index].flicker = transient ? ExtinctionTime : 0f;
        }

        public void RepairAll()
        {
            foreach (Headlight h in headlights)
            {
                h.broken = false;
                h.flicker = 0f;
            }
        }

        internal static float Extinction(float elapsed)
        {
            // Three low-amplitude, eased afterglows at the lens, no fast noise, full-screen effect,
            // camera change or change to the intensity of any sound headlight.
            return DecayLobe(elapsed, 0f, .14f, .45f) +
                DecayLobe(elapsed, .23f, .37f, .26f) +
                DecayLobe(elapsed, .52f, .65f, .105f);
        }

        private static float DecayLobe(float x, float start, float end, float intensity)
        {
            if (x < start || x >= end) return 0f;
            float t = Mathf.InverseLerp(start,end,x);
            float attack = start == 0f ? 1f : Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,.26f,t));
            return intensity * attack * (1f - Mathf.SmoothStep(0f,1f,t));
        }

        internal static float DownhillPitch(Vector3 carForward, Vector3 roadForward)
        {
            static float Grade(Vector3 dir) =>
                Mathf.Atan2(dir.y, new Vector2(dir.x, dir.z).magnitude) * Mathf.Rad2Deg;
            float relativeDrop = Grade(carForward) - Grade(roadForward);
            // Follow downward grade only. Preserve the authored throw on flat or uphill roads
            // and do not double-compensate if the car is already pitched by its suspension.
            float engage = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.2f, 2.6f, relativeDrop));
            return Mathf.Clamp(relativeDrop - .55f, 0f, 5.75f) * engage;
        }

        private float SampleRoadPitch()
        {
            if (roadMask == 0 || transform.up.y < .65f) return 0f;
            Vector3 forward = transform.forward;
            Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up).normalized;
            if (flat.sqrMagnitude < .5f) return 0f;
            Vector3 at = transform.position;
            Vector3 origin = at + Vector3.up * 3.3f;
            // Two bounded taps on the paved receiver, not the camera or any foliage. Both must
            // be on a plausible near road; intersections or an off-road car fall back to stock aim.
            if (!Physics.Raycast(origin + flat * 3.1f, Vector3.down, out var near, 8.5f, roadMask, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(origin + flat * 11.5f, Vector3.down, out var far, 8.5f, roadMask, QueryTriggerInteraction.Ignore) ||
                near.normal.y < .78f || far.normal.y < .78f || Mathf.Abs(near.point.y - at.y) > 2.3f ||
                Mathf.Abs(far.point.y - near.point.y) > 2.8f) return 0f;
            return DownhillPitch(forward, far.point - near.point);
        }

        private void UpdateRoadAim()
        {
            if (Time.time >= nextAimSample)
            {
                nextAimSample = Time.time + .13f;
                targetPitch = SampleRoadPitch();
            }
            float next = Mathf.Lerp(roadPitch, targetPitch, 1f - Mathf.Exp(-8f * Time.deltaTime));
            if (Mathf.Abs(next - targetPitch) < .012f) next = targetPitch;
            if (Mathf.Approximately(roadPitch, next)) return;
            roadPitch = next;
            var tilt = Quaternion.AngleAxis(roadPitch, Vector3.right);
            foreach (Headlight h in headlights)
                if (h.light != null) h.light.transform.localRotation = h.mountRotation * tilt;
        }

        private void Update()
        {
            UpdateRoadAim();
            float wet = WheelEffects.Wetness;
            float beam = Mathf.Lerp(dryBeam, wetBeam, wet);
            foreach (Headlight h in headlights)
            {
                if (h.light == null) continue;
                // Мигание — неровное, как у контакта, который то есть, то нет
                float on = h.broken ? 0f : 1f;
                if (h.broken && h.flicker > 0f)
                {
                    on = Extinction(ExtinctionTime - h.flicker);
                    h.flicker = Mathf.Max(0f,h.flicker - Time.deltaTime);
                }
                h.light.intensity = h.intensity * on;
                h.light.enabled = on > 0.01f;
                if (h.glow != null)
                {
                    h.glow.gameObject.SetActive(on > 0.01f);
                    h.glow.localScale = h.glowScale * (1f + wetGlowGrow * wet) * (h.broken ? Mathf.Lerp(.38f,.76f,on) : 1f);
                }
                if (h.beam != null)
                {
                    h.beam.enabled = on > 0.01f;
                    block.SetColor(ColorId, beamColor * (beam * on));
                    block.SetFloat(NearFadeId, beamNearFade);
                    h.beam.SetPropertyBlock(block);
                }
            }
        }
    }
}
