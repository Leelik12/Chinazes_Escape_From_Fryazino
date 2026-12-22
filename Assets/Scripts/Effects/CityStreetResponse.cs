using System.Collections.Generic;
using RacingProject.Audio;
using RacingProject.Car;
using RacingProject.Enemy;
using RacingProject.Management;
using RacingProject.Network;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Effects
{
    // Presentation only; no colliders, damage, shared physics, or random gameplay state.
    internal sealed class CityStreetResponse : MonoBehaviour
    {
        const int Capacity = 60;
        const float CellSize = 12f;
        struct Canopy { public Vector3 Base; public float Radius, Crown; }
        struct Fleck { public Vector3 P, V; public float Life, Age, Size, Twist, Phase; public Color Albedo; public bool Leaf; }
        readonly Dictionary<Vector2Int, List<Canopy>> trees = new Dictionary<Vector2Int, List<Canopy>>();
        readonly Fleck[] flecks = new Fleck[Capacity];
        readonly Vector3[] vertices = new Vector3[Capacity*4];
        readonly Vector2[] uv = new Vector2[Capacity*4], modes = new Vector2[Capacity*4];
        readonly Color[] colors = new Color[Capacity*4];
        readonly int[] indices = new int[Capacity*6];
        readonly RaycastHit[] hits = new RaycastHit[20];
        private static CityStreetResponse instance;
        private Mesh mesh;
        private MeshRenderer meshRenderer;
        private Material ink;
        private int cursor;
        private uint seed = 0xfe13b3a5u;
        private Transform car;
        private Rigidbody body;
        private Collider[] carShape = System.Array.Empty<Collider>();
        private Light[] headlights = System.Array.Empty<Light>();
        private Vector3 previous, measured, velocity;
        private float nextDriver, nextLeaves;
        private CityStreetProps props;

        private void Start()
        {
            if (instance != null && instance != this) { Destroy(this); return; }
            instance = this;
            var fx = Resources.Load<Shader>("Fx/StreetResponse");
            if (fx != null && fx.isSupported)
            {
                var draw = new GameObject("Street flecks / leaf and contact batch");
                draw.transform.SetParent(transform, true);
                mesh = new Mesh { name = "Street fleck vertices", hideFlags = HideFlags.DontSave };
                mesh.MarkDynamic();
                for (int i=0; i<Capacity; ++i)
                {
                    int j=i*4, k=i*6;
                    uv[j]=Vector2.zero; uv[j+1]=Vector2.right; uv[j+2]=Vector2.up; uv[j+3]=Vector2.one;
                    indices[k]=j; indices[k+1]=j+1; indices[k+2]=j+2;
                    indices[k+3]=j+2; indices[k+4]=j+1; indices[k+5]=j+3;
                }
                draw.AddComponent<MeshFilter>().sharedMesh = mesh;
                meshRenderer = draw.AddComponent<MeshRenderer>();
                ink = new Material(fx) { name = "Street response", hideFlags = HideFlags.DontSave };
                meshRenderer.sharedMaterial = ink;
                NoExtraPasses(meshRenderer);
                meshRenderer.enabled=false;
                CacheTrees();
            }
            props = gameObject.AddComponent<CityStreetProps>();
            props.Place();
        }

        internal static void NoExtraPasses(Renderer r)
        {
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.receiveShadows=false;
            r.lightProbeUsage=LightProbeUsage.Off;
            r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
        }

        internal static void Glint(Vector3 point, Vector3 normal, float force, bool electric=false)
        {
            if (instance == null || instance.meshRenderer == null ||
                (point-ActiveListener.Position).sqrMagnitude > 65f*65f) return;
            Vector3 axis = normal.normalized;
            int count = electric ? 9 : 3;
            if (axis.sqrMagnitude < .01f) axis=Vector3.up;
            for (int i=0; i<count; i++)
            {
                float j=instance.Next();
                Vector3 scatter=new Vector3(j-.5f, .22f+instance.Next(), instance.Next()-.5f);
                instance.Add(new Fleck
                {
                    P=point+axis*.05f, V=(axis+scatter).normalized*(1.9f+j*(electric?5:3)),
                    Life=.12f+j*.14f, Size=(.035f+j*.061f)*Mathf.Clamp(force,.55f,1.35f),
                    Albedo=electric ? new Color(.53f,.78f,1f,1) : new Color(1f,.67f,.31f,1)
                });
            }
        }

        float Next()
        {
            seed ^= seed<<13; seed ^= seed>>17; seed ^= seed<<5;
            return (seed >> 8) * (1f/16777216f);
        }
        void Add(Fleck f) { flecks[cursor]=f; cursor=(cursor+1)%Capacity; }
        static Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x/CellSize),Mathf.FloorToInt(p.z/CellSize));

        void RegisterTree(Vector3 p, float radius, float crown)
        {
            var key=Cell(p);
            if (!trees.TryGetValue(key,out var bucket)) trees[key]=bucket=new List<Canopy>(4);
            bucket.Add(new Canopy { Base=p, Radius=Mathf.Clamp(radius,1.5f,8.5f), Crown=Mathf.Clamp(crown,2.4f,11f) });
        }

        void CacheTrees()
        {
            foreach (Terrain ground in Terrain.activeTerrains)
            {
                if (ground.gameObject.scene!=gameObject.scene || ground.terrainData==null) continue;
                var data=ground.terrainData;
                var prototypes=data.treePrototypes;
                var sizes=new Vector2[prototypes.Length];
                for(int i=0;i<prototypes.Length;i++)
                {
                    var model=prototypes[i].prefab;
                    if(model==null || IsConifer(model.name)) continue;
                    Bounds b=default;
                    bool set=false;
                    foreach(var mr in model.GetComponentsInChildren<MeshRenderer>())
                    {
                        if(mr.shadowCastingMode==ShadowCastingMode.ShadowsOnly) continue;
                        if(!set) { b=mr.bounds; set=true; } else b.Encapsulate(mr.bounds);
                    }
                    sizes[i]=set && b.size.y>1.2f && Mathf.Max(b.extents.x,b.extents.z)>.4f
                        ? new Vector2(Mathf.Max(b.extents.x,b.extents.z)*.84f,b.size.y*.51f)
                        : new Vector2(2.4f,4.7f);
                }
                foreach (var t in data.treeInstances)
                {
                    int i=t.prototypeIndex;
                    if(i>=0 && i<sizes.Length && sizes[i].x>0)
                        RegisterTree(ground.transform.position+Vector3.Scale(t.position,data.size),
                            sizes[i].x*t.widthScale,sizes[i].y*t.heightScale);
                }
            }

            // Hand-placed trees in the yards do not live in TerrainData.
            foreach (var root in gameObject.scene.GetRootGameObjects())
            {
                if (root.name!="Environment") continue;
                var yards=root.transform.Find("Yards");
                if(yards==null) break;
                foreach(Transform yard in yards)
                {
                    var collection=yard.Find("Props/Trees");
                    if(collection==null) continue;
                    foreach(Transform tree in collection)
                    {
                        if(IsConifer(tree.name)) continue;
                        Bounds b=default;
                        bool set=false;
                        foreach(var renderer in tree.GetComponentsInChildren<MeshRenderer>())
                        {
                            if(!set) { b=renderer.bounds; set=true; } else b.Encapsulate(renderer.bounds);
                        }
                        if(set && b.size.y>3f) RegisterTree(b.center-Vector3.up*b.extents.y,
                            Mathf.Max(b.extents.x,b.extents.z)*.86f,b.size.y*.48f);
                    }
                }
            }
        }

        static bool IsConifer(string n) => n.IndexOf("pine",System.StringComparison.OrdinalIgnoreCase)>=0 ||
            n.IndexOf("spruce",System.StringComparison.OrdinalIgnoreCase)>=0 ||
            n.IndexOf("conifer",System.StringComparison.OrdinalIgnoreCase)>=0;

        void Update()
        {
            if (Time.deltaTime<=0f) return;
            if(car==null && Time.time>=nextDriver)
            {
                nextDriver=Time.time+.75f;
                car=PlayerCarTarget.Find();
                if(car!=null)
                {
                    body=car.GetComponentInParent<Rigidbody>();
                    carShape=car.GetComponentsInChildren<Collider>();
                    headlights=car.GetComponentsInChildren<Light>(true);
                    previous=car.position;
                    measured=Vector3.zero;
                }
            }
            if(car==null || !car.gameObject.activeInHierarchy)
            {
                car=null;
                return;
            }
            Vector3 old=previous;
            Vector3 step=car.position-old;
            bool teleport=step.sqrMagnitude>100f;
            float dt=Time.deltaTime;
            measured=teleport?Vector3.zero:Vector3.Lerp(measured,step/Mathf.Max(.008f,dt),1-Mathf.Exp(-16*dt));
            velocity=body!=null && LocalPlayerRole.SimulatesPhysics ? body.linearVelocity : measured;
            previous=car.position;
            if(!teleport)
            {
                if(meshRenderer!=null && Time.time>=nextLeaves && velocity.sqrMagnitude>64f)
                    BrushCanopy();
                if(props!=null) props.Tick(car,carShape,old,velocity,dt,hits);
            }
        }

        void BrushCanopy()
        {
            nextLeaves=Time.time+.16f;
            Vector3 flat=Vector3.ProjectOnPlane(velocity,Vector3.up);
            Vector3 p=car.position+flat*.11f;
            var key=Cell(p);
            Vector3 origin=default;
            float best=1f;
            for(int z=-1;z<=1;z++)
                for(int x=-1;x<=1;x++)
                {
                    if(!trees.TryGetValue(key+new Vector2Int(x,z),out var nearby)) continue;
                    foreach(var tree in nearby)
                    {
                        float h=tree.Base.y+tree.Crown-p.y;
                        if(h<1.6f || h>8.5f || Mathf.Abs(tree.Base.y-p.y)>3.2f) continue;
                        Vector3 lateral=p-tree.Base; lateral.y=0f;
                        float penetration=lateral.sqrMagnitude/(tree.Radius*tree.Radius);
                        if(penetration>=best) continue;
                        best=penetration;
                        origin=new Vector3(p.x,p.y+Mathf.Min(h,5.9f),p.z);
                    }
                }
            if(best>=1f) return;
            // Roofs/overpasses still block airborne leaves from entering the cockpit.
            if(Blocked(origin-Vector3.up*.07f,car.position+Vector3.up*1.35f,car,hits)) return;
            nextLeaves=Time.time+.43f+Next()*.2f;
            int count=ViewModeService.IsVR ? 5 : 8;
            Vector3 along=flat.normalized, across=Vector3.Cross(Vector3.up,along);
            for(int i=0;i<count;i++)
            {
                float j=Next(), k=Next();
                var green=Color.Lerp(new Color(.29f,.33f,.092f,1),new Color(.65f,.34f,.09f,1),j*j);
                Add(new Fleck
                {
                    P=origin+across*(j-.5f)*2.65f+along*(k-.5f)*2.4f-Vector3.up*Next()*1.28f,
                    V=along*(1.7f+k*3.1f)+across*(j-.5f)*3.3f-Vector3.up*(.8f+k*1.1f),
                    Life=1.13f+k*.68f, Size=.076f+Next()*.07f, Twist=3.4f+j*7.9f, Phase=Next()*7f,
                    Leaf=true, Albedo=green
                });
            }
        }

        internal static bool Blocked(Vector3 from,Vector3 to,Transform exclude,RaycastHit[] reusable)
        {
            Vector3 ray=to-from;
            float length=ray.magnitude;
            if(length<.1f) return false;
            int num=Physics.RaycastNonAlloc(from,ray/length,reusable,length-.03f,~0,QueryTriggerInteraction.Ignore);
            if(num>=reusable.Length) return true;
            for(int i=0;i<num;i++)
            {
                var hit=reusable[i].collider;
                if(hit!=null && (exclude==null || !hit.transform.IsChildOf(exclude))) return true;
            }
            return false;
        }

        float InHeadlights(Vector3 p)
        {
            if(car==null || (p-car.position).sqrMagnitude>1600f) return 0f;
            float lighting=0f;
            foreach(var l in headlights)
            {
                if(l==null || !l.enabled || !l.gameObject.activeInHierarchy || l.intensity<.01f ||
                    l.type!=LightType.Spot || Vector3.Dot(l.transform.forward,car.forward)<.5f) continue;
                Vector3 delta=p-l.transform.position;
                float distance=delta.magnitude;
                if(distance<.01f || distance>l.range) continue;
                float cone=Mathf.Cos(.5f*l.spotAngle*Mathf.Deg2Rad);
                float angle=Vector3.Dot(delta/distance,l.transform.forward);
                lighting=Mathf.Max(lighting,Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(cone,Mathf.Min(.999f,cone+.16f),angle))*
                    (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(6f,28f,distance))));
            }
            return lighting;
        }

        void LateUpdate()
        {
            if(meshRenderer==null) return;
            float dt=Time.deltaTime;
            var listener=ActiveListener.Current;
            if(listener==null) {meshRenderer.enabled=false;return;}
            Vector3 eye=listener.transform.position;
            Matrix4x4 toLocal=meshRenderer.transform.worldToLocalMatrix;
            int used=0;
            for(int i=0;i<Capacity;i++)
            {
                ref var f=ref flecks[i];
                if(f.Age>=f.Life) continue;
                f.Age+=dt;
                if(f.Age>=f.Life) continue;
                f.V+=Vector3.down*(f.Leaf?2.45f:12f)*dt;
                float ph=f.Phase+f.Age*f.Twist;
                Vector3 flutter=f.Leaf ? new Vector3(Mathf.Sin(ph)*1.3f,Mathf.Cos(ph*.7f)*.51f,Mathf.Cos(ph)*1.3f) : Vector3.zero;
                f.P+=(f.V+flutter)*dt;
                Vector3 toEye=eye-f.P;
                float dist=toEye.sqrMagnitude;
                if(dist<2.08f || dist>100f*100f) continue;
                float span=f.Size;
                Vector3 up=f.Leaf ? Quaternion.AngleAxis(ph*57.2958f,Vector3.one.normalized)*Vector3.up : f.V.normalized;
                Vector3 across=Vector3.Cross(up,toEye).normalized;
                if(across.sqrMagnitude<.1f) across=Vector3.right;
                up=Vector3.Cross(toEye,across).normalized;
                Vector3 u=across*span*(f.Leaf?(.26f+.31f*Mathf.Abs(Mathf.Cos(ph))):.21f);
                Vector3 v=up*span*(f.Leaf?1f:1.55f);
                float age=f.Age/f.Life;
                Color c=f.Albedo;
                if(f.Leaf)
                {
                    float beam=InHeadlights(f.P);
                    float amb=Mathf.Lerp(.96f,.30f,TimeOfDay.Night);
                    c*=amb+beam*1.42f;
                    c.a=Mathf.Clamp01(age*14f)*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.61f,1f,age)));
                }
                else c.a=(1f-age)*.84f;
                int a=used*4;
                vertices[a]=toLocal.MultiplyPoint3x4(f.P-u-v);
                vertices[a+1]=toLocal.MultiplyPoint3x4(f.P+u-v);
                vertices[a+2]=toLocal.MultiplyPoint3x4(f.P-u+v);
                vertices[a+3]=toLocal.MultiplyPoint3x4(f.P+u+v);
                colors[a]=colors[a+1]=colors[a+2]=colors[a+3]=c;
                modes[a]=modes[a+1]=modes[a+2]=modes[a+3]=f.Leaf?Vector2.zero:Vector2.right;
                used++;
            }
            meshRenderer.enabled=used>0;
            if(used==0) return;
            mesh.Clear(false);
            mesh.SetVertices(vertices,0,used*4);
            mesh.SetUVs(0,uv,0,used*4);
            mesh.SetUVs(1,modes,0,used*4);
            mesh.SetColors(colors,0,used*4);
            mesh.SetIndices(indices,0,used*6,MeshTopology.Triangles,0,true);
        }

        void OnDestroy()
        {
            if(instance==this)instance=null;
            if(meshRenderer!=null) Destroy(meshRenderer.gameObject);
            if(mesh!=null) Destroy(mesh);
            if(ink!=null) Destroy(ink);
            if(props!=null) Destroy(props);
        }
    }
}
