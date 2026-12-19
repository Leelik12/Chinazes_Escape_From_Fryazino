using System.Collections.Generic;
using RacingProject.Audio;
using RacingProject.Car;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Enemy
{
    // Driver-facing information from existing lights and wheel geometry. No AI or force changes.
    [DisallowMultipleComponent]
    internal sealed class PursuerVisuals : MonoBehaviour
    {
        internal static readonly List<PursuerVisuals> Cars = new();
        private static readonly RaycastHit[] Hits = new RaycastHit[24];
        private static readonly List<Light> Lamps = new();
        private static float lampsAt;
        private static Transform viewer;
        private static Material beamMat, shadowMat, mirrorMat;
        private static Mesh quad;

        private EnemyCarController car;
        private EnemyHealth health;
        private Light lampLeft, lampRight;
        private Transform tr;
        private readonly WheelCollider[] wheels = new WheelCollider[4];
        private Patch wallPool, projectedShade;
        private ParticleSystem shoulderPuff, shoulderClods;
        private Vector3 previous, signedPathStart, velocity;
        private float width, length, nextFx, nextSign;
        private bool havePrevious;
        private uint rand;
        private float currentSpeed;

        internal bool HasLights => Live(lampLeft) || Live(lampRight);
        private static bool Live(Light lamp) => lamp != null && lamp.isActiveAndEnabled && lamp.intensity > .01f;
        internal bool CanAppear => car != null && car.isActiveAndEnabled && (health == null || health.HealthFraction > 0f);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Cars.Clear();
            Lamps.Clear();
            lampsAt = 0f;
            viewer = null;
            PatrolSignFlex.ResetIndex();
        }

        internal static PursuerVisuals Bind(EnemyCarController controller, float halfWidth, float halfLength)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
            var fx = controller.gameObject.AddComponent<PursuerVisuals>();
            fx.car = controller;
            fx.health = controller.GetComponent<EnemyHealth>();
            fx.tr = controller.transform;
            fx.width = Mathf.Max(.65f, halfWidth);
            fx.length = Mathf.Max(1f, halfLength);
            fx.wheels[0] = controller.rearLeftWheel; fx.wheels[1] = controller.rearRightWheel;
            fx.wheels[2] = controller.frontLeftWheel; fx.wheels[3] = controller.frontRightWheel;
            foreach (Light light in controller.GetComponentsInChildren<Light>(true))
            {
                if (light.type != LightType.Spot) continue;
                if (light.name == "LSpot Light") fx.lampLeft = light;
                if (light.name == "RSpot Light") fx.lampRight = light;
            }
            fx.rand = unchecked((uint)controller.GetInstanceID()) ^ 0x7b197cb1u;
            fx.nextFx = Time.time + .04f * fx.Unit();
            fx.signedPathStart = fx.tr.position;
            fx.EnsureMirror();
            return fx;
        }

        private void OnEnable() { if (!Cars.Contains(this)) Cars.Add(this); }
        private void OnDisable()
        {
            Cars.Remove(this);
            wallPool?.Hide();
            projectedShade?.Hide();
            if (shoulderPuff != null) shoulderPuff.Clear();
            if (shoulderClods != null) shoulderClods.Clear();
            havePrevious = false;
        }

        internal bool LampPosition(int side, out Vector3 p)
        {
            Light l = side == 0 ? lampLeft : lampRight;
            p = l != null ? l.transform.position : Vector3.zero;
            return Live(l);
        }

        private void EnsureMirror()
        {
            Transform player = PlayerCarTarget.Find();
            if (player == null || player == viewer) return;
            viewer = player;
            if (player.Find("TahoeBody") != null && !player.TryGetComponent(out PursuerMirrorHint _))
                player.gameObject.AddComponent<PursuerMirrorHint>();
        }

        private void LateUpdate()
        {
            if (car == null) return;
            float dt = Time.deltaTime;
            Vector3 at = tr.position;
            // A hidden AI recovery/catch-up leap is not a gust, tyre contact or lamp sweep.
            bool continuous = havePrevious && dt > 0 && dt < .3f && (at - previous).sqrMagnitude <= 64f;
            if (continuous)
                velocity = Vector3.Lerp(velocity, Vector3.ClampMagnitude((at - previous) / dt, 85f), 1f - Mathf.Exp(-8f * dt));
            else
            {
                velocity = Vector3.zero;
                signedPathStart = at;
                wallPool?.Hide();
                projectedShade?.Hide();
            }
            previous = at;
            havePrevious = true;
            currentSpeed = velocity.magnitude;

            if (!CanAppear || ActiveListener.Current == null || (at - ActiveListener.Position).sqrMagnitude > 78f * 78f)
            {
                wallPool?.Hide(); projectedShade?.Hide();
                signedPathStart = at;
                return;
            }
            if (!continuous || Time.time < nextFx) return;
            nextFx = Time.time + .085f + .022f * Unit();
            if (viewer == null) EnsureMirror();
            Vector3 eye = ActiveListener.Position;
            float eyeDistance = (at - eye).sqrMagnitude;
            int closer = 0;
            foreach (var other in Cars)
                if (other != this && other != null && other.CanAppear &&
                    (other.transform.position - eye).sqrMagnitude < eyeDistance) closer++;
            if (closer < 3) PaintCorner(); else wallPool?.Hide();
            if (closer < 2) PaintYardShadow(); else projectedShade?.Hide();
            if (closer < 5) PaintShoulder();
            if (Time.time >= nextSign)
            {
                nextSign = Time.time + .125f;
                if (currentSpeed > 6f)
                    PatrolSignFlex.Pass(car, signedPathStart, at, width, length, currentSpeed);
                signedPathStart = at;
            }
        }

        internal void Bump(Collider obstacle, Vector3 point, Vector3 direction, float speed)
        {
            if (CanAppear && speed > 1.7f && (point - ActiveListener.Position).sqrMagnitude < 86f * 86f)
                PatrolSignFlex.Bump(obstacle, point, direction, speed);
        }

        internal static bool IsBlocked(Vector3 from, Vector3 to, Transform skipA, Transform skipB)
        {
            Vector3 delta = to - from;
            float len = delta.magnitude;
            return len > .30f && Probe(from, delta / len, len - .23f, skipA, skipB, out _);
        }

        private static bool Probe(Vector3 at, Vector3 dir, float distance, Transform skipA, Transform skipB, out RaycastHit hit)
        {
            int n = Physics.RaycastNonAlloc(at, dir, Hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            hit = default;
            float limit = distance + .01f;
            for (int i = 0; i < n; i++)
            {
                var h = Hits[i];
                if (h.collider == null || h.distance >= limit || h.collider is WheelCollider) continue;
                Transform wall = h.collider.transform;
                if ((skipA != null && (wall == skipA || wall.IsChildOf(skipA))) ||
                    (skipB != null && (wall == skipB || wall.IsChildOf(skipB)))) continue;
                limit = h.distance;
                hit = h;
            }
            return hit.collider != null;
        }

        // Test a rectangle against the same physical receiver before drawing any light or shade.
        // Never paints across a doorway, outside a corner, or behind the nearest obstruction.
        private static bool FitWall(Vector3 emitter, RaycastHit wall, Transform skip, float wantX, float wantY, out Vector2 extent)
        {
            extent = new Vector2(wantX, wantY);
            Vector3 right = Vector3.Cross(Vector3.up, wall.normal).normalized;
            Vector3 up = Vector3.Cross(wall.normal, right);
            if (right.sqrMagnitude < .8f || Mathf.Abs(wall.normal.y) > .42f) return false;
            for (int step = 0; step < 3; step++)
            {
                bool whole = true;
                for (int i = 0; i < 4; i++)
                {
                    Vector3 corner = wall.point + right * extent.x * ((i & 1) == 0 ? -.48f : .48f) +
                                     up * extent.y * ((i & 2) == 0 ? -.48f : .48f);
                    Vector3 ray = corner - emitter;
                    float distance = ray.magnitude;
                    if (distance < .12f || !Probe(emitter, ray / distance, distance + .30f, skip, null, out var edge) ||
                        edge.collider != wall.collider || Vector3.Dot(edge.normal, wall.normal) < .91f ||
                        Mathf.Abs(Vector3.Dot(edge.point - wall.point, wall.normal)) > .18f)
                    { whole = false; break; }
                }
                if (whole) return true;
                extent *= .68f;
            }
            return false;
        }

        private void PaintCorner()
        {
            if (!HasLights || currentSpeed < 2.4f || car.frontLeftWheel == null)
            { wallPool?.Hide(); return; }
            Vector3 f = Vector3.ProjectOnPlane(tr.forward, Vector3.up).normalized;
            float steer = Mathf.Clamp(car.SteerAngle, -44f, 44f);
            if (Mathf.Abs(steer) < 3.2f || Vector3.Dot(velocity, f) < 0f || f.sqrMagnitude < .5f)
            { wallPool?.Hide(); return; }

            Light spot = steer > 0f ? lampRight : lampLeft;
            if (!Live(spot)) spot = Live(lampLeft) ? lampLeft : lampRight;
            Vector3 source = spot.transform.position;
            Vector3 pointed = Quaternion.AngleAxis(steer * .72f, Vector3.up) * f;
            pointed = (pointed - Vector3.up * .016f).normalized;
            float distance = Mathf.Min(29f, Mathf.Min(spot.range, 12f + currentSpeed * .78f));
            if (!Probe(source, pointed, distance, tr, null, out var wall) || wall.distance < 2.0f ||
                wall.collider.attachedRigidbody != null || Mathf.Abs(wall.normal.y) > .42f ||
                !FitWall(source, wall, tr, Mathf.Clamp(1.75f + .16f * wall.distance, 2.0f, 5.3f),
                    Mathf.Clamp(.83f + .087f * wall.distance, 1.0f, 2.65f), out var extents))
            { wallPool?.Hide(); return; }
            float incidence = Mathf.Clamp01(Vector3.Dot(wall.normal, -pointed));
            float power = Mathf.Lerp(.38f, 1f, Mathf.InverseLerp(6f, 30f, Mathf.Abs(steer))) *
                          Mathf.Lerp(.81f, .29f, wall.distance / Mathf.Max(1f, distance)) * incidence;
            Light sun = RenderSettings.sun;
            if (sun != null) power *= Mathf.Lerp(1f, .28f, Mathf.InverseLerp(.2f, 1.2f, sun.intensity));
            (wallPool ??= NewPatch(tr, "Corner headlamp wall pool", 0)).Paint(wall, extents,
                new Color(1.0f,.88f,.68f,power * .59f), .02f);
        }

        private static void CacheLamps()
        {
            if (Time.unscaledTime < lampsAt) return;
            lampsAt = Time.unscaledTime + 2.8f;
            Lamps.Clear();
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l.type != LightType.Spot && l.type != LightType.Point) continue;
                // StreetLights creates these actual fixtures from the SovietCity lamp points.
                if (l.name.StartsWith("StreetLight ") || l.name.StartsWith("YardLamp") || l.name.StartsWith("CourtyardLamp"))
                    Lamps.Add(l);
            }
        }

        private void PaintYardShadow()
        {
            if (currentSpeed < 1.5f || (tr.position - ActiveListener.Position).sqrMagnitude > 58f * 58f)
            { projectedShade?.Hide(); return; }
            Vector3 mid = tr.position + Vector3.up * .92f;
            Vector3 side = Vector3.ProjectOnPlane(tr.right, Vector3.up).normalized;
            if (!Probe(mid, side, 6.7f, tr, null, out var right) || !Probe(mid, -side, 6.7f, tr, null, out var left) ||
                right.collider.attachedRigidbody != null || left.collider.attachedRigidbody != null ||
                right.distance + left.distance > 10.1f || Mathf.Abs(right.normal.y) > .45f || Mathf.Abs(left.normal.y) > .45f)
            { projectedShade?.Hide(); return; }
            CacheLamps();
            Light fixture = null;
            float closest = 16f * 16f;
            foreach (var l in Lamps)
            {
                if (!Live(l)) continue;
                Vector3 ray = mid - l.transform.position;
                float sq = ray.sqrMagnitude;
                float cone = Mathf.Cos(l.spotAngle * .5f * Mathf.Deg2Rad);
                if (sq < 1f || sq > closest || sq > l.range * l.range ||
                    (l.type == LightType.Spot && Vector3.Dot(ray.normalized, l.transform.forward) <= cone)) continue;
                closest = sq; fixture = l;
            }
            if (fixture == null) { projectedShade?.Hide(); return; }
            Vector3 origin = fixture.transform.position, line = (mid - origin).normalized;
            Vector3 behind = mid + line * .12f;
            if (IsBlocked(origin, mid, tr, null) || !Probe(behind, line, 7f, tr, null, out var wall) ||
                (wall.collider != right.collider && wall.collider != left.collider) ||
                !FitWall(behind, wall, tr, Mathf.Clamp(width * 2.0f,1.5f,3.8f), 1.32f, out var size))
            { projectedShade?.Hide(); return; }
            // Only a soft, directional proxy. It never replaces URP light shadows or changes world lighting.
            (projectedShade ??= NewPatch(tr, "Yard wall silhouette proxy", 1)).Paint(wall, size,
                new Color(.41f,.47f,.59f, Mathf.Lerp(.47f,.16f,wall.distance / 7f)), .025f);
        }

        private bool TryShoulder(WheelCollider w, out Vector3 p, out Vector3 n)
        {
            p = default; n = default;
            if (w == null || !w.enabled) return false;
            if (!car.IsSpawned || car.IsServer)
            {
                if (!w.GetGroundHit(out WheelHit h)) return false;
                WheelEffects.Surface surface = WheelEffects.SurfaceOf(h.collider);
                if (surface != WheelEffects.Surface.Gravel && surface != WheelEffects.Surface.Grass) return false;
                p = h.point; n = h.normal;
                return Vector3.Dot(n, Vector3.up) > .42f;
            }
            // NGO remote cars are kinematic. Resolve their visible wheel directly against
            // the same surface with a bounded probe rather than pretending GetGroundHit ran.
            w.GetWorldPose(out Vector3 center, out _);
            float radius = w.radius * Mathf.Max(.01f, Mathf.Abs(w.transform.lossyScale.y));
            if (!Probe(center + tr.up * .20f, -tr.up, radius + .46f, tr, null, out var remote)) return false;
            WheelEffects.Surface material = WheelEffects.SurfaceOf(remote.collider);
            if (material != WheelEffects.Surface.Gravel && material != WheelEffects.Surface.Grass) return false;
            p = remote.point; n = remote.normal;
            return Vector3.Dot(n,Vector3.up) > .42f;
        }

        private void PaintShoulder()
        {
            float wet = WheelEffects.Wetness;
            if (currentSpeed < 7f || (tr.position - ActiveListener.Position).sqrMagnitude > 45f * 45f) return;
            float pace = Mathf.InverseLerp(7f, 28f, currentSpeed);
            float wetDay = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.06f,.9f,wet));
            for (int side = 0; side < 2; side++)
            {
                if (!TryShoulder(wheels[side], out Vector3 point, out Vector3 normal) &&
                    !TryShoulder(wheels[side+2], out point, out normal)) continue;
                Vector3 along = Vector3.ProjectOnPlane(velocity,normal).normalized;
                if (along.sqrMagnitude < .4f) continue;
                Vector3 outward = Vector3.ProjectOnPlane(tr.right * (side == 0 ? -1f : 1f), normal).normalized;
                if (shoulderPuff == null) shoulderPuff = WakeBrush.NewManual(tr, "Pursuer shoulder plume", WakeBrush.Volume,1,25,.14f,false);
                if (shoulderClods == null) shoulderClods = WakeBrush.NewManual(tr, "Pursuer shoulder clods", WakeBrush.Detail,3,44,.68f,false);
                Vector3 source = point + normal * .058f;
                Color air = Color.Lerp(new Color(.67f,.54f,.36f,.42f), new Color(.39f,.39f,.33f,.54f), wetDay);
                Color mud = Color.Lerp(new Color(.50f,.47f,.36f,.90f), new Color(.26f,.20f,.14f,.94f), wetDay);
                WakeBrush.Emit(shoulderPuff, source, -along * (1.2f + pace*2.7f) + outward *.6f + normal *.48f,
                    .19f + pace * .36f, .38f + .25f * Unit(), air, Unit()*360f);
                int grains = 1 + Mathf.RoundToInt(pace * (1f + wetDay*2f));
                for (int i = 0; i < grains; i++)
                    WakeBrush.Emit(shoulderClods, source + outward * (Unit()*.15f),
                        -along*(1.9f + pace*2.9f + Unit()*1.7f) + outward*(.8f+Unit()*1.9f) + normal*(.8f+Unit()*2.2f),
                        .055f+(.065f+.04f*wetDay)*Unit(), .28f+.24f*Unit(), mud, Unit()*360f);
            }
        }

        private float Unit()
        {
            rand ^= rand << 13; rand ^= rand >> 17; rand ^= rand << 5;
            return (rand >> 8) * (1f/16777216f);
        }

        internal static Mesh Quad
        {
            get
            {
                if (quad != null) return quad;
                quad = new Mesh { name = "Pursuit cue quad", hideFlags = HideFlags.DontSave };
                quad.vertices = new[] { new Vector3(-.5f,-.5f,0f), new Vector3(.5f,-.5f,0f), new Vector3(.5f,.5f,0f), new Vector3(-.5f,.5f,0f) };
                quad.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                quad.triangles = new[] { 0,1,2, 0,2,3 };
                quad.RecalculateBounds();
                return quad;
            }
        }

        internal static Material CueMaterial(int mode)
        {
            Material result = mode == 0 ? beamMat : mode == 1 ? shadowMat : mirrorMat;
            if (result != null) return result;
            var shader = Resources.Load<Shader>("Fx/PursuitCue");
            if (shader == null) return null;
            result = new Material(shader) { name = "Pursuit Cue " + mode, hideFlags = HideFlags.DontSave };
            result.SetFloat("_CueMode", mode);
            result.SetFloat("_Src", (float)(mode == 1 ? BlendMode.DstColor : BlendMode.SrcAlpha));
            result.SetFloat("_Dst", (float)(mode == 0 ? BlendMode.One : mode == 1 ? BlendMode.Zero : BlendMode.OneMinusSrcAlpha));
            result.renderQueue = mode==0 ? 3003 : mode==1 ? 3004 : 3010;
            if(mode==0) beamMat=result; else if(mode==1) shadowMat=result; else mirrorMat=result;
            return result;
        }

        private static Patch NewPatch(Transform parent, string name, int mode)
        {
            var node=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
            node.transform.SetParent(parent,false);
            var view=node.GetComponent<MeshRenderer>();
            node.GetComponent<MeshFilter>().sharedMesh=Quad;
            view.sharedMaterial=CueMaterial(mode);
            view.shadowCastingMode=ShadowCastingMode.Off; view.receiveShadows=false;
            view.lightProbeUsage=LightProbeUsage.Off; view.reflectionProbeUsage=ReflectionProbeUsage.Off;
            view.enabled=false;
            return new Patch(node.transform,view);
        }

        private sealed class Patch
        {
            private static readonly int Tint = Shader.PropertyToID("_CueTint");
            private readonly Transform tr;
            private readonly Renderer renderer;
            private readonly MaterialPropertyBlock block = new();
            internal Patch(Transform transform, Renderer r) { tr=transform;renderer=r; }
            internal void Hide() { if(renderer!=null) renderer.enabled=false; }
            internal void Paint(RaycastHit hit, Vector2 extent, Color color, float lift)
            {
                if (renderer.sharedMaterial == null || color.a < .017f) { Hide();return; }
                tr.SetPositionAndRotation(hit.point+hit.normal*lift,Quaternion.LookRotation(hit.normal,Vector3.up));
                Vector3 ps = tr.parent.lossyScale;
                tr.localScale=new Vector3(extent.x/Mathf.Max(.01f,Mathf.Abs(ps.x)),extent.y/Mathf.Max(.01f,Mathf.Abs(ps.y)),1);
                block.SetColor(Tint,color);
                renderer.SetPropertyBlock(block);
                renderer.enabled=true;
            }
        }
    }
}
