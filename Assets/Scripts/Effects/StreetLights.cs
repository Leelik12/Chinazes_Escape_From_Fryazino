using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Audio;

namespace RacingProject.Effects
{
    // Уличные фонари: большинство горит (натрий — тёплый, ртуть — холодный), часть мигает, часть разбита.
    // Состояние фонаря зависит только от его позиции, поэтому у обоих игроков одно и то же.
    // У горящего — светящийся плафон (виден сквозь туман) и слабый конус света в воздухе; настоящий свет
    // (прожектор вниз, без теней) — только у maxLights ближайших к слушателю, остальные дорого и издалека не видны.
    // Сбитый машиной фонарь (наклон больше 35°) гаснет со снопом искр
    public class StreetLights : MonoBehaviour
    {
        [SerializeField] private Transform[] lamps = new Transform[0];
        [Tooltip("Плафон в координатах фонаря")]
        [SerializeField] private Vector3 headOffset = new Vector3(0f, 15.6f, 4.0f);
        [SerializeField] private Material glowMaterial;
        [SerializeField] private Material beamMaterial;
        [SerializeField] private ParticleSystem sparks;

        [Header("Свет")]
        [SerializeField] private int maxLights = 32;
        [SerializeField] private float intensity = 450f;
        [SerializeField] private float range = 34f;
        [SerializeField] private float spotAngle = 120f;
        [SerializeField] private Color sodium = new Color(1f, 0.68f, 0.36f);
        [SerializeField] private Color mercury = new Color(0.72f, 0.86f, 1f);
        [SerializeField, Range(0f, 1f)] private float mercuryShare = 0.3f;
        [SerializeField, Range(0f, 1f)] private float flickerShare = 0.15f;
        [SerializeField, Range(0f, 1f)] private float brokenShare = 0.15f;
        [SerializeField] private float glowSize = 2.2f;
        [SerializeField] private float beamLength = 15f;
        [SerializeField] private float beamRadius = 6f;
        [SerializeField, Range(0f, 1f)] private float beamAlpha = 0.1f;

        private enum State { On, Flicker, Broken }

        private class Lamp
        {
            public Transform root;
            public State state;
            public Color color;
            public float seed;
            public Renderer glow;
            public Renderer beam;
            public Vector3 restBase;
            public Vector3 restUp;
            public float level = 1f;
            public bool knocked;
        }

        private static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BeamColorId = Shader.PropertyToID("_Color");
        private readonly List<Lamp> all = new List<Lamp>();
        private readonly List<Light> pool = new List<Light>();
        private readonly List<Lamp> nearest = new List<Lamp>();
        private MaterialPropertyBlock block;
        private Mesh quad;
        private Mesh cone;
        private float nextSort;
        private static StreetLights local;
        private static readonly Color SkyTint = new Color(.48f,.64f,.83f);
        internal static Color ContactTint(Vector3 point)
        {
            if (!local || !local.isActiveAndEnabled) return SkyTint;
            float best = 22f*22f; Color tint=SkyTint;
            foreach (Lamp l in local.nearest)
            {
                if (!l.root || l.knocked || l.level<.1f) continue;
                Vector3 v=l.root.TransformPoint(local.headOffset)-point;v.y*=.4f;
                float d=v.sqrMagnitude;if(d>=best)continue;
                best=d;tint=Color.Lerp(SkyTint,l.color,.77f*(1f-Mathf.Sqrt(d)/22f)*l.level);
            }
            return tint;
        }
        private void OnDestroy()
        {
            if (local==this) local=null;
            if(quad)Destroy(quad); if(cone)Destroy(cone);
        }

        private void Start()
        {
            local=this;
            if (GetComponent<CityStreetResponse>() == null) gameObject.AddComponent<CityStreetResponse>();
            block = new MaterialPropertyBlock();
            quad = BuildQuad();
            cone = Searchlight.BuildCone(beamLength, beamRadius, beamAlpha);
            foreach (Transform root in lamps)
            {
                if (root == null) continue;
                Vector3 p = root.position;
                // Детерминированный «случай» по позиции: одинаков у обоих игроков
                float h = Hash(p.x * 0.731f + p.z * 1.379f);
                var lamp = new Lamp
                {
                    root = root,
                    restBase = root.position,
                    restUp = root.up,
                    seed = Hash(p.z * 0.517f - p.x * 0.913f) * 100f,
                    state = h < brokenShare ? State.Broken : h < brokenShare + flickerShare ? State.Flicker : State.On,
                    color = Hash(p.x * 2.17f + p.z * 0.29f) < mercuryShare ? mercury : sodium,
                };
                if (lamp.state != State.Broken) CreateVisuals(lamp);
                all.Add(lamp);
            }
            for (int i = 0; i < Mathf.Clamp(maxLights, 0, 20); i++)
            {
                var go = new GameObject("StreetLight " + i);
                go.transform.SetParent(transform, false);
                var light = go.AddComponent<Light>();
                light.type = LightType.Spot;
                light.shadows = LightShadows.None;
                light.range = range;
                light.spotAngle = spotAngle;
                light.innerSpotAngle = spotAngle * 0.4f;
                light.enabled = false;
                pool.Add(light);
            }
        }

        private static float Hash(float x)
        {
            float s = Mathf.Sin(x * 12.9898f) * 43758.5453f;
            return s - Mathf.Floor(s);
        }

        private void CreateVisuals(Lamp lamp)
        {
            var head = new GameObject("LampGlow");
            head.transform.SetParent(lamp.root, false);
            head.transform.localPosition = headOffset;
            head.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            if (glowMaterial != null)
            {
                head.AddComponent<MeshFilter>().sharedMesh = quad;
                var renderer = head.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = glowMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                head.transform.localScale = Vector3.one * glowSize;
                lamp.glow = renderer;
            }
            if (beamMaterial != null)
            {
                var beam = new GameObject("LampBeam", typeof(MeshFilter), typeof(MeshRenderer));
                beam.transform.SetParent(lamp.root, false);
                beam.transform.localPosition = headOffset - Vector3.up * 0.2f;
                beam.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                beam.GetComponent<MeshFilter>().sharedMesh = cone;
                var renderer = beam.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = beamMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                lamp.beam = renderer;
            }
        }

        // Квадрат 1×1, смотрит вниз после поворота на 90° по X
        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "LampGlowQuad" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void Update()
        {
            float time = Time.time;
            Vector3 eye=ActiveListener.Position; bool vr=RacingProject.Management.ViewModeService.IsVR;
            int lightBudget=vr?10:20;
            foreach (Lamp lamp in all)
            {
                if (lamp.root == null || lamp.state == State.Broken) continue;
                // Read the resolved pose of this pole; never brown out other fixtures on the block.
                if (!lamp.knocked && (Vector3.Dot(lamp.restUp, lamp.root.up) < .866f ||
                    (lamp.root.position - lamp.restBase).sqrMagnitude > 1.56f))
                {
                    lamp.knocked = true;
                    lamp.level = 0f;
                    Vector3 head = lamp.root.TransformPoint(headOffset);
                    CityStreetResponse.Glint(head, Vector3.up + lamp.root.forward * .3f, 1.05f, true);
                    if (sparks != null)
                    {
                        sparks.transform.position = head;
                        if ((head - eye).sqrMagnitude < 58f * 58f) sparks.Emit(vr ? 12 : 22);
                    }
                    if ((head - eye).sqrMagnitude < 72f * 72f)
                        SoundLibrary.Play(SoundLibrary.Sfx.Glass, head, 0.8f);
                }
                lamp.level = lamp.knocked ? 0f : lamp.state == State.Flicker ? Flicker(time, lamp.seed) : 1f;
                SetVisual(lamp, (lamp.root.position-eye).sqrMagnitude, vr);
            }

            if (time >= nextSort)
            {
                nextSort = time + 0.5f;
                SortNearest();
            }
            for (int i = 0; i < pool.Count; i++)
            {
                Light light = pool[i];
                if (i >= lightBudget || i >= nearest.Count || !nearest[i].root || nearest[i].level <= 0.01f)
                {
                    light.enabled = false;
                    continue;
                }
                Lamp lamp = nearest[i];
                light.enabled = true;
                light.transform.SetPositionAndRotation(lamp.root.TransformPoint(headOffset - Vector3.up * 0.3f), lamp.root.rotation * Quaternion.Euler(90f, 0f, 0f));
                light.color = lamp.color;
                float d=(lamp.root.position-eye).magnitude;
                float farFade=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(vr?58f:82f,vr?86f:120f,d));
                light.intensity = intensity * lamp.level * farFade; light.enabled=farFade>.005f;
            }
        }

        // Неисправная лампа: подолгу горит, потом трещит сериями вспышек и гаснет на секунду-две
        private static float Flicker(float time, float seed)
        {
            float slow = Mathf.PerlinNoise(time * 0.35f, seed);
            float ballast = Mathf.SmoothStep(.35f, 1f, Mathf.InverseLerp(.25f,.55f,slow));
            return ballast * (.92f + .08f * Mathf.PerlinNoise(time*2.7f,seed+7f));
        }

        private void SetVisual(Lamp lamp, float distanceSq, bool vr)
        {
            if (lamp.glow != null)
            {
                block.Clear();
                Color g=lamp.color*(Mathf.Lerp(1.6f,3.8f,TimeOfDay.Night)*lamp.level);
                g.a=Mathf.Clamp01(lamp.level); block.SetColor(ColorId,g);
                lamp.glow.SetPropertyBlock(block);
                lamp.glow.enabled = lamp.level > 0.01f;
            }
            if (lamp.beam != null)
            {
                block.Clear();
                float radius=vr?78f:125f;
                float vis=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(radius*radius*.32f,radius*radius,distanceSq));
                float humidity=WeatherController.Current==2?1.18f:WeatherController.Current==1?.88f:.38f;
                block.SetColor(BeamColorId,lamp.color*(lamp.level*vis*humidity));
                lamp.beam.SetPropertyBlock(block);
                lamp.beam.enabled = vis > .04f && lamp.level > .05f;
            }
        }

        private void SortNearest()
        {
            Vector3 eye = ActiveListener.Position;
            nearest.Clear();
            foreach (Lamp lamp in all)
                if (lamp.root != null && lamp.state != State.Broken && !lamp.knocked)
                    nearest.Add(lamp);
            nearest.Sort((a, b) => (a.root.position - eye).sqrMagnitude.CompareTo((b.root.position - eye).sqrMagnitude));
            if (nearest.Count > pool.Count) nearest.RemoveRange(pool.Count, nearest.Count - pool.Count);
        }
    }
}
