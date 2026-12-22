using RacingProject.Effects;
using RacingProject.Management;
using RacingProject.Network;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Car
{
    // One small pool for the whole car, local on each client. No gameplay or camera state.
    internal sealed class WheelRoadArt : MonoBehaviour
    {
        private const int MarkCount = 64, BeadCount = 9;
        internal const float WetThreshold = .22f;
        private const float FilmStep = .46f;

        private struct Contact
        {
            public bool set, grounded, inWater, markReady;
            public Vector3 point, markAt;
            public float distance, nextSettle, waterUntil, lastBurst;
            public Collider collider;
        }
        private struct Mark
        {
            public Vector3 point, normal, direction;
            public Color tint;
            public float born, life, width, length, alpha;
        }
        private struct Bead
        {
            public Vector2 point;
            public float born, life, radius, aspect;
            public Color tint;
        }

        private Contact[] wheels;
        private readonly Mark[] marks = new Mark[MarkCount];
        private readonly Bead[] beads = new Bead[BeadCount];
        private int markCursor, glassCursor;
        private float marksUntil, beadsUntil;
        private Transform glass;
        private SurfaceMesh road, window;
        private Material wetMaterial, glassMaterial;
        private ParticleSystem fan;
        private Vector3 previousChassis;
        private bool haveChassis;
        private uint seed = 0xc07cd438u;

        internal Vector3 TravelVelocity { get; private set; }

        internal void Bind(int wheelCount)
        {
            wheels = new Contact[wheelCount];
            seed ^= unchecked((uint)GetEntityId().GetHashCode());
            // Use the rain/fracture anchor already fitted to the car, not a follower on either view.
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t.name == "Windshield") { glass = t; break; }
        }

        internal void BeginFrame(float dt)
        {
            Vector3 p = transform.position;
            Vector3 diff = p - previousChassis;
            bool discontinuity = dt > .21f || diff.sqrMagnitude > 64f;
            TravelVelocity = haveChassis && dt > 0f && !discontinuity ? diff / dt : Vector3.zero;
            if (haveChassis && discontinuity) ResetContacts();
            previousChassis = p;
            haveChassis = true;
        }

        internal float Sample(int i, WheelEffects.Surface surface, bool grounded, RaycastHit hit,
            Vector3 motion, float speed, float dt, float tyreWidth, out float settle)
        {
            settle = 0f;
            float wet = Mathf.Clamp01(WheelEffects.Wetness);
            if (wheels == null || dt <= 0f) return wet;
            ref Contact c = ref wheels[i];
            bool wasSet = c.set;
            bool wasGrounded = c.grounded;
            Vector3 previous = c.point;
            float oldDistance = c.distance;
            c.grounded = grounded;
            c.set = true;
            if (!grounded) { c.markReady = false; c.inWater = false; c.waterUntil = 0f; return wet; }
            c.point = hit.point;
            c.distance = hit.distance;
            bool sameGround = wasGrounded && c.collider == hit.collider && (hit.point - previous).sqrMagnitude < 6.25f;
            c.collider = hit.collider;

            float now = Time.time;
            float water = hit.normal.y >= .48f && hit.rigidbody == null
                ? PuddleFootprint.Sample(hit.collider.gameObject.scene, hit.point) : 0f;
            Vector3 lip = hit.point;
            Vector3 segment = hit.point - previous;
            if (water < .40f && sameGround && !c.inWater && segment.sqrMagnitude > .32f && hit.normal.y >= .48f)
            {
                // A faster wheel may cross a shallow, painted puddle between two samples.
                Vector3 middle = previous + segment * .53f;
                float swept = PuddleFootprint.Sample(hit.collider.gameObject.scene, middle);
                if (swept > water) { water = swept; lip = middle; }
            }
            float film = Mathf.Max(wet, water > .16f ? Mathf.Lerp(.52f, 1f, water) : wet);
            if (water >= .37f)
            {
                c.waterUntil = now + .085f;
                if (!c.inWater && sameGround && speed > 3.1f && now >= c.lastBurst + .20f)
                {
                    c.lastBurst = now;
                    EnterPuddle(lip, hit.normal, motion / dt, speed, water);
                }
                c.inWater = true;
            }
            else if (now > c.waterUntil) c.inWater = false;
            if (c.inWater) film = Mathf.Max(film, .43f);

            if (wasSet && now > c.nextSettle && dt < .085f && hit.normal.y > .40f)
            {
                // Rate of real measured compression, or a genuine downwards recontact, never an
                // idle timer. Compare runs per wheel so a single front landing still reads.
                float downward = Mathf.Max(0f, -Vector3.Dot(motion / dt, hit.normal));
                float compress = sameGround ? (oldDistance - hit.distance) / dt : 0f;
                float impulse = !wasGrounded ? downward : Mathf.Min(compress, downward * 1.15f);
                if (impulse > 1.4f)
                {
                    c.nextSettle = now + .27f;
                    settle = Mathf.InverseLerp(1.35f, 6.9f, impulse);
                }
            }

            if (film >= WetThreshold && speed > 3f && surface == WheelEffects.Surface.Asphalt &&
                hit.normal.y > .54f && hit.rigidbody == null && sameGround)
            {
                Vector3 line = Vector3.ProjectOnPlane(c.point - c.markAt, hit.normal);
                if (!c.markReady || (c.point - c.markAt).sqrMagnitude > 3.24f)
                {
                    // Start a new strip at a recontact/edge. No connecting a gap across a road.
                    c.markAt = c.point;
                }
                else if (line.sqrMagnitude >= FilmStep * FilmStep)
                {
                    float strength = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.16f, .73f, film));
                    RecordMark(c.point - line * .5f, hit.normal, line, strength, tyreWidth);
                    c.markAt = c.point;
                }
            }
            c.markReady = film >= WetThreshold && speed > 3f && surface == WheelEffects.Surface.Asphalt;
            return film;
        }

        private void RecordMark(Vector3 point, Vector3 normal, Vector3 line, float strength, float tyreWidth)
        {
            if (road == null && !MakeMesh(false)) return;
            Color tint = StreetLights.ContactTint(point);
            marks[markCursor] = new Mark { point = point + normal * .018f, normal = normal, direction = line.normalized,
                tint = tint, born = Time.time, life = Mathf.Lerp(.48f,1.1f,strength),
                length = Mathf.Min(1.75f, line.magnitude * 1.30f), width = Mathf.Clamp(tyreWidth*.56f,.105f,.22f),
                alpha = Mathf.Lerp(.27f,.72f,strength) };
            marksUntil = Mathf.Max(marksUntil, marks[markCursor].born + marks[markCursor].life);
            markCursor = (markCursor + 1) % marks.Length;
        }

        private void EnterPuddle(Vector3 point, Vector3 normal, Vector3 velocity, float speed, float depth)
        {
            Vector3 t = Vector3.ProjectOnPlane(velocity, normal);
            if (t.sqrMagnitude < .5f) return;
            Vector3 roll = t.normalized;
            Vector3 across = Vector3.Cross(normal, roll);
            float sign = transform.InverseTransformPoint(point).x < 0f ? -1f : 1f;
            Vector3 physicalOutside = across * (Vector3.Dot(across, transform.right) < 0f ? -sign : sign);
            float strength = Mathf.InverseLerp(3f, 22f, speed) * (.58f + .42f*depth);
            if (fan == null)
                fan = MakeFan(transform,"Puddle fans");
            Vector3 p = point + normal*.057f;
            // Two different sheets, not a sphere: low wide crest and crown pulled behind the tyre.
            Fan(fan, p, normal, roll, physicalOutside, strength, ref seed);
            // Secondary drips from the same leading splash must actually cross the fitted glass.
            if (glass == null || ViewModeService.IsVR || !LocalPlayerRole.Controls(PlayerRole.Driver) ||
                speed < 8f || Vector3.Dot(roll, transform.forward)<.58f ||
                Vector3.Dot(point - glass.position,transform.forward)<-.12f) return;

            var tint = Color.Lerp(new Color(.49f,.65f,.78f), StreetLights.ContactTint(point), .42f);
            int count = 4 + Mathf.RoundToInt(strength * 4f);
            for (int j=0;j<count;j++)
            {
                float a = WakeBrush.NextUnit(ref seed), b = WakeBrush.NextUnit(ref seed);
                Vector3 start = p - physicalOutside*(.055f+.14f*b);
                Vector3 rebound = -roll*(1.10f+1.28f*strength+.82f*a) - physicalOutside*(.65f+.95f*b)
                    + normal*(4.10f+2.80f*strength+1.16f*b);
                // Render the bead on the windshield only at its ballistic time of arrival.
                // Rebound here is relative to the moving contact patch; no extra Physics queries.
                if (GlassIntersection(glass, start, rebound, out var uv, out float delay))
                {
                    WakeBrush.Emit(fan, start, rebound + TravelVelocity, .066f + a*.038f,
                        delay, new Color(.69f,.82f,.90f,.48f), a*360f);
                    if (window == null && !MakeMesh(true)) continue;
                    beads[glassCursor] = new Bead { point = uv, born = Time.time + delay,
                        life = .31f + .40f*b, radius = .008f+.012f*a, aspect = 1.14f+1.45f*a, tint = tint };
                    beadsUntil = Mathf.Max(beadsUntil, beads[glassCursor].born + beads[glassCursor].life);
                    glassCursor = (glassCursor+1)%beads.Length;
                }
            }
        }

        private static bool GlassIntersection(Transform glass, Vector3 origin, Vector3 relativeVelocity,
            out Vector2 uv, out float arrival)
        {
            Vector3 p = glass.InverseTransformPoint(origin);
            Vector3 v = glass.InverseTransformVector(relativeVelocity);
            Vector3 gravity = glass.InverseTransformVector(Physics.gravity * .84f);
            float old = p.z;
            float last = 0f;
            uv=default; arrival=0f;
            if (Mathf.Abs(old)<.01f) return false;
            for (int j=1;j<=9;j++)
            {
                float t=j*.040f;
                Vector3 q=p+v*t+gravity*(.5f*t*t);
                if ((q.z <= 0f && old > 0f) || (q.z >= 0f && old < 0f))
                {
                    arrival=Mathf.Lerp(last,t,old/(old-q.z));
                    q=p+v*arrival+gravity*(.5f*arrival*arrival);
                    uv=new Vector2(q.x,q.y);
                    if (Mathf.Abs(q.x)<.455f && Mathf.Abs(q.y)<.405f) return true;
                }
                old=q.z;
                last=t;
            }
            return false;
        }

        internal static ParticleSystem MakeFan(Transform parent,string label)
        {
            return WakeBrush.Detail == null ? null : WakeBrush.NewManual(parent,label,WakeBrush.Detail,2,188,.84f,true);
        }

        internal static void Fan(ParticleSystem fan, Vector3 origin, Vector3 normal,
            Vector3 forward, Vector3 outside, float strength, ref uint seed)
        {
            if (fan == null) return;
            Color tint = Color.Lerp(new Color(.68f,.82f,.92f,.72f), StreetLights.ContactTint(origin), .28f);
            int count = Mathf.RoundToInt(Mathf.Lerp(5f,16f,strength));
            for (int j=0;j<2;j++)
            for (int i=0;i<count;i++)
            {
                float a=WakeBrush.NextUnit(ref seed), b=WakeBrush.NextUnit(ref seed);
                float y=j==0 ? .9f+(1.35f+2.25f*strength)*b : .52f+(1.0f+1.4f*strength)*b;
                Vector3 flow = normal*y + outside * ((j==0?1.7f:.72f)+(1.55f+3.1f*strength)*a)
                    - forward * ((j==0?.62f:1.9f)+(1.4f+3.1f*strength)*b);
                tint.a=(j==0?.64f:.48f)+.23f*a;
                WakeBrush.Emit(fan,origin+outside*(a*.12f)+normal*(.025f*b),
                    flow, .075f + (.13f+.10f*strength)*a, .16f + .24f*b, tint, a*360f);
            }
        }

        private bool MakeMesh(bool forGlass)
        {
            Shader shader = Resources.Load<Shader>("Fx/WheelWaterFilm");
            if (shader == null || !shader.isSupported) return false;
            var material = new Material(shader) { hideFlags=HideFlags.DontSave };
            material.SetFloat("_Glass",forGlass?1f:0f);
            if (forGlass)
            {
                glassMaterial=material;
                window=new SurfaceMesh(glass,"Emulsified beads on windscreen",material,BeadCount);
            }
            else
            {
                wetMaterial=material;
                road=new SurfaceMesh(transform,"Local wet tyre film",material,MarkCount);
            }
            return true;
        }

        private void LateUpdate()
        {
            float now=Time.time;
            if (marksUntil > 0f)
            {
                road.Begin();
                foreach (var m in marks)
                {
                    float t=(now-m.born)/Mathf.Max(.01f,m.life);
                    if (m.life<=0f || t>=1f) continue;
                    Color c=m.tint; c.a=m.alpha*(1-t)*(1-t);
                    road.Add(m.point,Vector3.Cross(m.normal,m.direction)*m.width*.5f,m.direction*m.length*.5f,m.normal,c);
                }
                road.End();
                // Run one final empty pass to hide the renderer, then sleep until a new mark.
                if (now > marksUntil) marksUntil = 0f;
            }
            if (beadsUntil > 0f)
            {
                window.Begin();
                if (glass != null && !ViewModeService.IsVR && LocalPlayerRole.Controls(PlayerRole.Driver))
                {
                    foreach (var b in beads)
                    {
                        float t=(now-b.born)/Mathf.Max(.01f,b.life);
                        if (b.life<=0f || t<0f || t>=1f) continue;
                        Color c=b.tint; c.a=.69f*Mathf.Min(t*14f,1f)*(1f-t*t);
                        window.Add(glass.TransformPoint(new Vector3(b.point.x,b.point.y-.017f*t*t,.016f)),
                            glass.right*b.radius*.5f,glass.up*(b.radius*b.aspect*.5f),glass.forward,c);
                    }
                }
                window.End();
                if (now > beadsUntil) beadsUntil = 0f;
            }
        }

        private void ResetContacts()
        {
            marksUntil = beadsUntil = 0f;
            if (wheels!=null) System.Array.Clear(wheels,0,wheels.Length);
            System.Array.Clear(marks,0,marks.Length);
            System.Array.Clear(beads,0,beads.Length);
            if (fan!=null) fan.Clear(false);
            road?.Hide();
            window?.Hide();
        }

        private void OnDisable()
        {
            haveChassis=false;
            TravelVelocity=Vector3.zero;
            ResetContacts();
        }

        private void OnDestroy()
        {
            road?.Dispose();
            window?.Dispose();
            if (wetMaterial!=null) Destroy(wetMaterial);
            if (glassMaterial!=null) Destroy(glassMaterial);
        }

        private sealed class SurfaceMesh
        {
            private readonly Mesh mesh;
            private readonly MeshRenderer renderer;
            private readonly Vector3[] vertices,normals;
            private readonly Color32[] colors;
            private int count, previous;
            private Bounds bounds;

            internal SurfaceMesh(Transform parent,string name,Material material,int capacity)
            {
                var obj=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
                obj.layer=parent.gameObject.layer;
                obj.transform.SetParent(parent,false);
                mesh=new Mesh {name=name,hideFlags=HideFlags.DontSave};
                mesh.MarkDynamic();
                int vc=capacity*4;
                vertices=new Vector3[vc]; normals=new Vector3[vc]; colors=new Color32[vc];
                var uv=new Vector2[vc]; var triangles=new int[capacity*6];
                for(int i=0;i<capacity;i++)
                {
                    int n=i*4,t=i*6;
                    uv[n]=Vector2.zero; uv[n+1]=Vector2.right; uv[n+2]=Vector2.up; uv[n+3]=Vector2.one;
                    triangles[t]=n; triangles[t+1]=n+1; triangles[t+2]=n+2;
                    triangles[t+3]=n+1; triangles[t+4]=n+3; triangles[t+5]=n+2;
                }
                mesh.vertices=vertices; mesh.normals=normals; mesh.uv=uv; mesh.colors32=colors; mesh.triangles=triangles;
                obj.GetComponent<MeshFilter>().sharedMesh=mesh;
                renderer=obj.GetComponent<MeshRenderer>(); renderer.sharedMaterial=material;
                renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
                renderer.lightProbeUsage=LightProbeUsage.Off; renderer.reflectionProbeUsage=ReflectionProbeUsage.Simple;
                renderer.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion; renderer.enabled=false;
            }
            internal void Begin() => count=0;
            internal void Add(Vector3 position,Vector3 right,Vector3 along,Vector3 normal,Color color)
            {
                Transform t=renderer.transform;
                Vector3 p=t.InverseTransformPoint(position),r=t.InverseTransformVector(right),f=t.InverseTransformVector(along);
                if(count==0) bounds=new Bounds(p,Vector3.zero);
                int o=4*count++;
                vertices[o]=p-r-f; vertices[o+1]=p+r-f; vertices[o+2]=p-r+f; vertices[o+3]=p+r+f;
                var n=t.localToWorldMatrix.transpose.MultiplyVector(normal).normalized;
                for(int i=0;i<4;i++){bounds.Encapsulate(vertices[o+i]);colors[o+i]=color;normals[o+i]=n;}
            }
            internal void End()
            {
                renderer.enabled=count>0;
                if(count>0)
                {
                    if(count<previous)
                    {
                        System.Array.Clear(vertices,count*4,(previous-count)*4);
                        System.Array.Clear(colors,count*4,(previous-count)*4);
                    }
                    bounds.Expand(.03f);
                    mesh.vertices=vertices; mesh.normals=normals; mesh.colors32=colors; mesh.bounds=bounds;
                }
                // Hidden on empty rather than uploading zeroes; clear old quads on reactivation.
                if(count>0) previous=count;
            }
            internal void Hide()
            {
                if (renderer!=null) renderer.enabled=false;
            }

            internal void Dispose()
            {
                Destroy(mesh);
                if (renderer!=null) Destroy(renderer.gameObject);
            }
        }
    }
}
