using System.Collections.Generic;
using RacingProject.Audio;
using RacingProject.Car;
using RacingProject.Management;
using RacingProject.Network;
using RacingProject.Props;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Effects
{
    // One world-space spray pool, one rail mesh and one glass quad per local viewer.
    // These effects read the interpolated train; they do not drive train gameplay or spawn lights.
    internal sealed class RailAtmosphere : MonoBehaviour
    {
        private const int SegmentsPerRail = 12;
        private const int Quads = SegmentsPerRail * 2;
        private const int SprayCap = 64;
        private static readonly int Mode = Shader.PropertyToID("_Mode");
        private static readonly int Wash = Shader.PropertyToID("_Wash");
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        private static readonly List<Material> Slots = new List<Material>(12);
        private readonly Dictionary<Material, Material> glass = new Dictionary<Material, Material>();
        private readonly List<Glazing> glazing = new List<Glazing>(8);
        private readonly List<Transform> trackPieces = new List<Transform>(6);
        private readonly Vector3[] vertices = new Vector3[Quads * 4];
        private readonly Vector3[] centers = new Vector3[Quads];
        private readonly Color32[] colors = new Color32[Quads * 4];
        private readonly float[] luminance = new float[Quads], targets = new float[Quads];
        private Rigidbody[] bodies;
        private BoxCollider[] boxes;
        private float[] sprayDebt;
        private ElectricTrain train;
        private Material railInk, mistInk, glassInk;
        private Mesh mesh;
        private MeshRenderer railRenderer, reflection;
        private ParticleSystem spray;
        private RailCrossing paintedCrossing;
        private Transform windshield, receiverCar;
        private readonly RaycastHit[] glassHits = new RaycastHit[16];
        private MaterialPropertyBlock block;
        private float washStrength, washSide, nextGlassFind, nextReflectionProbe, emissionNight = -1f;
        private uint seed = 0xb7d412acu;

        private struct Glazing { public Renderer renderer; public Material[] original; }

        internal static RailAtmosphere Attach(ElectricTrain owner, Rigidbody[] cars)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            Shader shader = Resources.Load<Shader>("Fx/RailAtmosphere");
            if (!shader || !shader.isSupported) return null;
            var fx = owner.gameObject.AddComponent<RailAtmosphere>();
            fx.Prepare(owner, cars, shader);
            return fx;
        }

        private Material Make(Shader s, int mode)
        {
            var m = new Material(s) { name = "Rail atmosphere " + mode, hideFlags = HideFlags.DontSave };
            m.SetFloat(Mode, mode);
            return m;
        }

        private static void Cheap(Renderer r)
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
        }

        private void Prepare(ElectricTrain owner, Rigidbody[] cars, Shader shader)
        {
            train = owner;
            bodies = cars;
            boxes = new BoxCollider[cars.Length];
            sprayDebt = new float[cars.Length];
            railInk = Make(shader, 0);
            mistInk = Make(shader, 1);
            glassInk = Make(shader, 2);
            block = new MaterialPropertyBlock();
            for (int i = 0; i < cars.Length; i++)
            {
                if (!cars[i]) continue;
                boxes[i] = cars[i].GetComponent<BoxCollider>();
                foreach (Renderer r in cars[i].GetComponentsInChildren<MeshRenderer>(true))
                {
                    Slots.Clear();
                    r.GetSharedMaterials(Slots);
                    Material[] originals = null;
                    for (int j = 0; j < Slots.Count; j++)
                    {
                        Material original = Slots[j];
                        if (!original || !original.HasProperty(Emission) ||
                            (original.name != "PS_Glass" && !original.name.StartsWith("TR_Glass", System.StringComparison.Ordinal))) continue;

                        originals ??= r.sharedMaterials;
                        if (!glass.TryGetValue(original, out Material windows))
                        {
                            windows = new Material(original) { name = original.name + " (Train Windows)", hideFlags = HideFlags.DontSave };
                            windows.EnableKeyword("_EMISSION");
                            windows.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                            glass.Add(original, windows);
                        }
                        Slots[j] = windows;
                    }
                    if (originals == null) continue;
                    r.SetSharedMaterials(Slots);
                    glazing.Add(new Glazing { renderer = r, original = originals });
                }
            }

            var railGo = new GameObject("Local signal reflections", typeof(MeshFilter), typeof(MeshRenderer));
            railGo.transform.SetParent(transform, false);
            mesh = new Mesh { name = "Rail-head specular patches", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            var uv = new Vector2[vertices.Length];
            var triangles = new int[Quads * 6];
            for (int i = 0; i < Quads; i++)
            {
                int k = i * 4, t = i * 6;
                uv[k] = Vector2.zero; uv[k + 1] = Vector2.right; uv[k + 2] = Vector2.up; uv[k + 3] = Vector2.one;
                triangles[t] = k; triangles[t + 1] = k + 1; triangles[t + 2] = k + 2;
                triangles[t + 3] = k + 2; triangles[t + 4] = k + 1; triangles[t + 5] = k + 3;
            }
            mesh.uv = uv; mesh.triangles = triangles; mesh.colors32 = colors;
            railGo.GetComponent<MeshFilter>().sharedMesh = mesh;
            railRenderer = railGo.GetComponent<MeshRenderer>();
            railRenderer.sharedMaterial = railInk;
            railRenderer.enabled = false;
            Cheap(railRenderer);

            var sprayGo = new GameObject("Rail wheel wake", typeof(ParticleSystem));
            sprayGo.transform.SetParent(transform, false);
            spray = sprayGo.GetComponent<ParticleSystem>();
            spray.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            spray.useAutoRandomSeed = false;
            spray.randomSeed = seed;
            var main = spray.main;
            main.playOnAwake = false; main.loop = true; main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = SprayCap; main.gravityModifier = .32f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            var emission = spray.emission; emission.enabled = false;
            var shape = spray.shape; shape.enabled = false;
            var size = spray.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, .20f), new Keyframe(.33f, .88f), new Keyframe(1f, 1.22f)));
            var color = spray.colorOverLifetime;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(.1f, 0f), new GradientAlphaKey(.85f, .17f),
                    new GradientAlphaKey(.41f, .62f), new GradientAlphaKey(0f, 1f) });
            color.enabled = true; color.color = fade;
            var sr = spray.GetComponent<ParticleSystemRenderer>();
            sr.sharedMaterial = mistInk;
            sr.renderMode = ParticleSystemRenderMode.Stretch;
            sr.velocityScale = .018f; sr.lengthScale = 1.6f;
            sr.cameraVelocityScale = 0f; sr.maxParticleSize = .032f;
            Cheap(sr);
        }

        private float Next()
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            return (seed >> 8) * (1f / 16777216f);
        }

        private void LateUpdate()
        {
            if (!train || !train.isActiveAndEnabled) { StopDressing(); return; }
            var listener = ActiveListener.Current;
            if (!listener || FogZones.Underwater || BunkerAmbience.OwnsAmbient)
            {
                StopDressing();
                return;
            }
            Vector3 eye = listener.transform.position;
            bool vr = ViewModeService.IsVR;
            float dt = Time.deltaTime;
            float night = Mathf.Lerp(.34f, 1f, TimeOfDay.Night);
            if (Mathf.Abs(night - emissionNight) > .016f)
            {
                var warm = new Color(1f, .73f, .43f) * (night * .58f);
                foreach (Material m in glass.Values) m.SetColor(Emission, warm);
                emissionNight = night;
            }
            UpdateRail(eye, vr, dt);
            UpdateTrainWake(eye, vr, dt);
            UpdateGlass(eye, vr, night, dt);
        }

        private void StopDressing()
        {
            if (railRenderer) railRenderer.enabled = false;
            if (reflection) reflection.enabled = false;
            washStrength = 0f;
            if (spray && spray.isPlaying) spray.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (sprayDebt != null) System.Array.Clear(sprayDebt, 0, sprayDebt.Length);
        }

        private void BuildRail(RailCrossing crossing)
        {
            var basis = railRenderer.transform;
            trackPieces.Clear();
            Transform line = crossing.transform.parent ? crossing.transform.parent.Find("Track") : null;
            if (line)
                foreach (Transform piece in line)
                    if (piece.name == "RailTrack" && (piece.position - crossing.transform.position).sqrMagnitude < 42f * 42f)
                        trackPieces.Add(piece);
            // Width and height match BuildRailway / RailTrack (FBX scale x2).
            for (int side = 0; side < 2; side++)
                for (int i = 0; i < SegmentsPerRail; i++)
                {
                    int q = side * SegmentsPerRail + i;
                    float s = crossing.TrackDistance + (i - (SegmentsPerRail - 1) * .5f) * 2.45f;
                    Vector3 middle = RailPoint(s, side, out _);
                    Vector3 a = RailPoint(s - 1.25f, side, out Vector3 ar);
                    Vector3 b = RailPoint(s + 1.25f, side, out Vector3 br);
                    centers[q] = middle;
                    int k = q * 4;
                    vertices[k] = basis.InverseTransformPoint(a - ar * .056f);
                    vertices[k + 1] = basis.InverseTransformPoint(a + ar * .056f);
                    vertices[k + 2] = basis.InverseTransformPoint(b - br * .056f);
                    vertices[k + 3] = basis.InverseTransformPoint(b + br * .056f);
                }
            mesh.vertices = vertices; mesh.RecalculateBounds();
            System.Array.Clear(luminance, 0, luminance.Length);
            System.Array.Clear(targets, 0, targets.Length);
            nextReflectionProbe = 0f;
        }

        private Vector3 RailPoint(float s, int side, out Vector3 right)
        {
            train.VisualFrame(s, out Vector3 basePoint, out Vector3 forward);
            float offset = side == 0 ? -1.52f : 1.52f;
            // Under crossings the authored rail pieces bank with the asphalt, not the train body.
            Transform use = null;
            float best = 12.35f, along = 0f;
            foreach (Transform piece in trackPieces)
            {
                Vector3 p = piece.InverseTransformPoint(basePoint);
                if (Mathf.Abs(p.z) >= best) continue;
                use = piece; along = p.z; best = Mathf.Abs(p.z);
            }
            if (use)
            {
                right = use.right;
                return use.TransformPoint(offset, .705f, along);
            }

            right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 up = Vector3.Cross(forward, right);
            return basePoint + right * offset + up * .705f;
        }

        private void UpdateRail(Vector3 eye, bool vr, float dt)
        {
            RailCrossing nearest = null;
            float best = vr ? 74f * 74f : 110f * 110f;
            foreach (RailCrossing crossing in train.Crossings)
            {
                if (!crossing || !crossing.isActiveAndEnabled || !crossing.Closed) continue;
                float d = (crossing.transform.position - eye).sqrMagnitude;
                if (d >= best) continue;
                nearest = crossing; best = d;
            }
            if (!nearest)
            {
                paintedCrossing = null;
                railRenderer.enabled = false;
                return;
            }
            if (nearest != paintedCrossing)
            {
                paintedCrossing = nearest;
                BuildRail(nearest);
            }
            float distanceFade = 1f - Mathf.InverseLerp(vr ? 40f : 64f, vr ? 74f : 110f, Mathf.Sqrt(best));
            float peak = Mathf.Lerp(.20f, .48f, WeatherController.SurfaceWetness) * distanceFade * (vr ? .72f : 1f);
            if (Time.time >= nextReflectionProbe)
            {
                nextReflectionProbe = Time.time + (vr ? .085f : .055f);
                bool hasA = nearest.TryGetLitSignal(0, out Vector3 a);
                bool hasB = nearest.TryGetLitSignal(1, out Vector3 b);
                for (int i = 0; i < centers.Length; i++)
                {
                    Vector3 center = centers[i];
                    if (UnderCar(center)) { targets[i] = 0f; continue; }
                    float value = 0f;
                    if (hasA) value = Signal(center, a);
                    if (hasB) value = Mathf.Max(value, Signal(center, b));
                    targets[i] = value * peak;
                }
            }
            bool any = false;
            float weight = 1f - Mathf.Exp(-21f * dt);
            for (int i = 0; i < luminance.Length; i++)
            {
                float value = luminance[i] = Mathf.Lerp(luminance[i], targets[i], weight);
                any |= value > .004f;
                Color32 color = new Color(1f, .24f, .13f, value);
                int k = i * 4; colors[k] = colors[k + 1] = colors[k + 2] = colors[k + 3] = color;
            }
            railRenderer.enabled = any;
            if (any) mesh.colors32 = colors;
        }

        private bool UnderCar(Vector3 p)
        {
            foreach (BoxCollider box in boxes)
            {
                if (!box || !box.gameObject.activeInHierarchy) continue;
                Vector3 q = box.transform.InverseTransformPoint(p) - box.center;
                if (Mathf.Abs(q.x) < box.size.x * .5f + .18f && Mathf.Abs(q.z) < box.size.z * .5f + .18f)
                    return true;
            }
            return false;
        }

        private float Signal(Vector3 center, Vector3 lamp)
        {
            Vector3 ray = center - lamp;
            float length = ray.magnitude;
            if (length > 32f || length < .1f) return 0f;
            var r = new Ray(lamp, ray / length);
            foreach (BoxCollider box in boxes)
                if (box && box.enabled && box.gameObject.activeInHierarchy && box.Raycast(r, out _, length)) return 0f;
            float x = Mathf.Clamp01(1f - length / 32f);
            return x * x;
        }

        private void UpdateTrainWake(Vector3 eye, bool vr, float dt)
        {
            float wet = WeatherController.SurfaceWetness;
            if (!train.Running || wet < .12f || train.VisualSpeed < 8f) return;
            int first = -1, second = -1;
            float radius = vr ? 53f : 85f;
            float a = radius * radius, b = a;
            for (int i = 0; i < bodies.Length; i++)
            {
                Rigidbody body = bodies[i];
                if (!body || !body.gameObject.activeInHierarchy) { sprayDebt[i] = 0f; continue; }
                float d = (body.transform.position - eye).sqrMagnitude;
                if (d < a) { second = first; b = a; first = i; a = d; }
                else if (d < b) { second = i; b = d; }
            }
            if (first < 0) return;
            EmitWake(first, eye, wet, vr, dt);
            if (!vr && second >= 0) EmitWake(second, eye, wet, false, dt);
        }

        private void EmitWake(int i, Vector3 eye, float wet, bool vr, float dt)
        {
            float storm = WeatherController.Current == 2 ? 1f : .64f;
            int budget = vr ? 34 : SprayCap;
            sprayDebt[i] = Mathf.Min(2f, sprayDebt[i] + dt * (vr ? 22f : 31f) * wet * storm);
            if (sprayDebt[i] < 1f || spray.particleCount >= budget) return;
            if (!spray.isPlaying) spray.Play(false);
            Transform car = bodies[i].transform;
            Vector3 velocity = train.VisualTravel(car, i);
            float nearSide = car.InverseTransformPoint(eye).x < 0f ? -1f : 1f;
            while (sprayDebt[i] >= 1f && spray.particleCount < budget)
            {
                sprayDebt[i] -= 1f;
                float sign = !vr && Next() < .18f ? -nearSide : nearSide;
                float bogie = Next() < .5f ? -15f : 15f;
                Vector3 p = car.TransformPoint(sign * (2.12f + Next() * .28f), .89f + Next() * .18f, bogie + (Next() - .5f) * 3f);
                Color tint = Color.Lerp(new Color(.37f, .47f, .57f), StreetLights.ContactTint(p), .53f);
                tint.a = (vr ? .25f : .37f) * wet;
                var e = new ParticleSystem.EmitParams
                {
                    position = p,
                    velocity = velocity * (.16f + Next() * .11f) + car.right * sign * (3.3f + Next() * 3.5f) + Vector3.up * (1.2f + Next() * 1.5f),
                    startSize = 1.03f + Next() * 1.2f,
                    startLifetime = .4f + Next() * .26f,
                    startColor = tint,
                    randomSeed = seed | 1u,
                };
                spray.Emit(e, 1);
            }
        }

        private void UpdateGlass(Vector3 eye, bool vr, float night, float dt)
        {
            float glow = 0f, side = washSide;
            if (train.Running && LocalPlayerRole.Current != PlayerRole.None && !DeathReplay.Active)
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    Rigidbody body = bodies[i];
                    if (!body || !body.gameObject.activeInHierarchy || (body.transform.position - eye).sqrMagnitude > 55f * 55f) continue;
                    if (!windshield) FindGlass();
                    if (!windshield || (windshield.position - eye).sqrMagnitude > 7f * 7f) break;
                    var car = body.transform;
                    Vector3 p = car.InverseTransformPoint(windshield.position);
                    float broadside = Mathf.Abs(p.x);
                    if (broadside < 3.5f || broadside > 42f) continue;
                    float along = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(15f, 24f, Mathf.Abs(p.z)));
                    float across = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, 33f, broadside));
                    float distance = along * across;
                    float cell = i == 0 || i == bodies.Length - 1 ? 3.55f : 3.28f;
                    float litWindow = Mathf.SmoothStep(.25f, 1f, .5f + .5f * Mathf.Cos((p.z + i * .69f) * (6.283185f / cell)));
                    float pulse = distance * Mathf.Lerp(.16f, 1f, litWindow);
                    if (pulse <= Mathf.Max(glow, .001f)) continue;
                    Vector3 source = car.TransformPoint(Mathf.Sign(p.x) * 3.51f, 6.15f, Mathf.Clamp(p.z, -20f, 20f));
                    if (!WindowVisible(windshield.position, source, body)) continue;
                    glow = pulse;
                    side = Mathf.Clamp(Vector3.Dot(windshield.right, (source - windshield.position).normalized) * 1.24f, -1f, 1f);
                }
            }

            if (!windshield || !reflection) return;
            if ((windshield.position - eye).sqrMagnitude > 7f * 7f) glow = 0f;
            washStrength = Mathf.Lerp(washStrength, glow, 1f - Mathf.Exp(-dt * (vr ? 12f : 24f)));
            washSide = Mathf.Lerp(washSide, side, 1f - Mathf.Exp(-dt * 14f));
            reflection.enabled = washStrength > .007f;
            if (!reflection.enabled) return;
            float optics = Mathf.Lerp(.7f, 1f, WeatherController.SurfaceWetness);
            block.SetVector(Wash, new Vector4(washSide, washStrength * night * optics * (vr ? .068f : .155f), .89f, 0f));
            reflection.SetPropertyBlock(block);
        }

        // The receiving car and emitting carriage can both have oversized collision hulls.
        // Ignore only those endpoints, not other cars, stations, terrain or crossing gates.
        private bool WindowVisible(Vector3 receiver, Vector3 source, Rigidbody carriage)
        {
            Vector3 delta = source - receiver;
            float distance = delta.magnitude;
            if (distance < .02f) return false;
            int n = Physics.RaycastNonAlloc(receiver, delta / distance, glassHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            if (n == glassHits.Length) return false;
            for (int i = 0; i < n; i++)
            {
                Collider obstacle = glassHits[i].collider;
                if (obstacle.attachedRigidbody == carriage ||
                    (receiverCar && obstacle.transform.IsChildOf(receiverCar))) continue;
                return false;
            }
            return true;
        }

        private void FindGlass()
        {
            if (Time.unscaledTime < nextGlassFind) return;
            nextGlassFind = Time.unscaledTime + 1.25f;
            var car = FindFirstObjectByType<CarControllerSample>();
            if (!car) return;
            foreach (Transform t in car.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "Windshield") continue;
                windshield = t;
                break;
            }
            if (!windshield) return;
            receiverCar = car.transform;
            Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            if (!quad) return;
            if (reflection) Destroy(reflection.gameObject);
            var go = new GameObject("Local train reflections on glass", typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = windshield.gameObject.layer;
            go.transform.SetParent(windshield, false);
            go.transform.localPosition = new Vector3(0f, .025f, .027f);
            go.transform.localScale = new Vector3(.94f, .84f, 1f);
            go.GetComponent<MeshFilter>().sharedMesh = quad;
            reflection = go.GetComponent<MeshRenderer>();
            reflection.sharedMaterial = glassInk;
            reflection.enabled = false;
            Cheap(reflection);
        }

        private void OnDisable() => StopDressing();

        private void OnDestroy()
        {
            foreach (Glazing slot in glazing) if (slot.renderer) slot.renderer.sharedMaterials = slot.original;
            foreach (Material m in glass.Values) if (m) Destroy(m);
            if (reflection) Destroy(reflection.gameObject);
            if (mesh) Destroy(mesh);
            if (railInk) Destroy(railInk);
            if (mistInk) Destroy(mistInk);
            if (glassInk) Destroy(glassInk);
        }
    }
}
