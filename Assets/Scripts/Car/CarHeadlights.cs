using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Effects;

namespace RacingProject.Car
{
    // The projected beam, emitter and damage share the same per-lamp state. The old glow
    // transform is retained only as a hit anchor; the emissive surface now belongs to the actual optic.
    public class CarHeadlights : MonoBehaviour
    {
        [System.Serializable]
        public class Headlight
        {
            public Light light;
            [Tooltip("Ореол стекла фары")]
            public Transform glow; // Stable glass/damage anchor; not a visual source.
            [Tooltip("Dedicated opaque optic surface, not the body or a transparent glare card.")]
            public Renderer lensRenderer;
            [Min(0)] public int lensMaterialIndex;
            [Tooltip("Only for a separate, single-material insert over the original optic. Never mark the body.")]
            public bool lensIsOverlay;
            [System.NonSerialized] public bool hideUnlitLens;
            [System.NonSerialized] public Color lensColor;
            [System.NonSerialized] public float appliedLensDrive;
            [System.NonSerialized] public bool lensReady;
            [HideInInspector] public float intensity;
            [System.NonSerialized] public Quaternion mountRotation;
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
        [Tooltip("С какого расстояния от камеры луч начинает проявляться, м (чтобы не слепил водителя и стрелка)")]
        [SerializeField] private float beamNearFade = 5f;

        [Header("Повреждения")]
        [Tooltip("Оторванное стекло ближе этого к фаре разбивает её, м")]
        [SerializeField] private float breakRadius = 1.3f;
        [Tooltip("Удар ближе этого к фаре заставляет её мигнуть, м")]
        [SerializeField] private float flickerRadius = 3f;
        [Tooltip("Скорость удара, с которой фара мигает, м/с")]
        [SerializeField] private float flickerSpeed = 6f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int NearFadeId = Shader.PropertyToID("_NearFade");
        private MaterialPropertyBlock block;
        private MaterialPropertyBlock lensBlock;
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
            lensBlock = new MaterialPropertyBlock();
            int road = LayerMask.NameToLayer("Road");
            roadMask = road < 0 ? 0 : 1 << road;
            if (beamMaterial != null && beamMaterial.HasProperty(ColorId)) beamColor = beamMaterial.GetColor(ColorId);
            foreach (Headlight h in headlights)
            {
                if (h.light == null) continue;
                h.intensity = h.light.intensity;
                h.mountRotation = h.light.transform.localRotation;
                BindLens(h);
                if (beamMaterial != null) h.beam = CreateBeam(h.light.transform);
            }
        }

        private void BindLens(Headlight h)
        {
            // Keep the transform (including its original local position) for replicated damage.
            // No billboard fallback: invalid setup leaves a working road light, not a floating card.
            if (h.glow != null && h.glow.TryGetComponent<Renderer>(out var oldCard))
                oldCard.enabled = false;
            if (h.lensRenderer == null) return;
            var materials = h.lensRenderer.sharedMaterials;
            int slot = h.lensMaterialIndex;
            if ((uint)slot >= (uint)materials.Length || materials[slot] == null ||
                !materials[slot].HasProperty(EmissionColorId) || !materials[slot].IsKeywordEnabled("_EMISSION"))
            {
                Debug.LogWarning("Headlight optic needs an emissive material at its assigned slot.", h.lensRenderer);
                return;
            }
            // Read the authored HDR colour once; never edit/instantiate the material.
            h.lensColor = materials[slot].GetColor(EmissionColorId);
            h.hideUnlitLens = h.lensIsOverlay && slot == 0 && materials.Length == 1;
            h.lensReady = true;
            h.appliedLensDrive = -1f;
            SetLens(h, 0f); // A late joiner must not flash before its initial damage mask arrives.
        }

        private void SetLens(Headlight h, float drive)
        {
            if (!h.lensReady || h.lensRenderer == null) return;
            if (drive <= .001f) drive = 0f;
            if (Mathf.Approximately(drive, h.appliedLensDrive)) return;
            // Keep unrelated *per-slot* overrides. Beam MPBs are deliberately a different object.
            h.lensRenderer.GetPropertyBlock(lensBlock, h.lensMaterialIndex);
            Color c = h.lensColor * drive;
            c.a = h.lensColor.a;
            lensBlock.SetColor(EmissionColorId, c);
            h.lensRenderer.SetPropertyBlock(lensBlock, h.lensMaterialIndex);
            // The dark underlying projector stays visible; never disable a shared body renderer.
            if (h.hideUnlitLens && h.lensRenderer.enabled != (drive > 0f))
                h.lensRenderer.enabled = drive > 0f;
            h.appliedLensDrive = drive;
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
            foreach (Headlight h in headlights) SetLens(h, 0f);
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
            if (!transient) SetLens(headlights[index], 0f);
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
            // The same lamps remain visible in daylight, but do not wash out the road and facades.
            float output = Mathf.Max(Mathf.Lerp(.08f, 1f, Mathf.SmoothStep(0f, 1f, TimeOfDay.Night)), Mathf.Lerp(.08f, .5f, wet));
            float beam = Mathf.Lerp(dryBeam, wetBeam, wet) * output;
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
                h.light.intensity = h.intensity * on * output;
                h.light.enabled = on > 0.01f;
                SetLens(h, on * output);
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
