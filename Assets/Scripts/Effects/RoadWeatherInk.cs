using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Management;

namespace RacingProject.Effects
{
    // Camera-local client dressing; does not sample the network or consume UnityEngine.Random.
    // 1 pooled mesh for all contact marks; 2 pooled strips for a distant fork. No lights or colliders.
    internal sealed class RoadWeatherInk : MonoBehaviour
    {
        const int Capacity = 48;
        struct Contact { public Vector3 p, tangent, bitangent; public float age, life, radius; public Color tint; }
        readonly Contact[] contacts = new Contact[Capacity];
        readonly RainShelter shelter = new RainShelter();
        internal float ShelterCoverage => shelter.Coverage;
        internal static float CoverageAtGlass(Transform glass) =>
            live && live.isActiveAndEnabled ? live.shelter.CoverageAtGlass(glass) : 0f;
        readonly Vector3[] vertices = new Vector3[4 * Capacity];
        readonly Color32[] colors = new Color32[4 * Capacity];
        Mesh mesh;
        MeshRenderer surface;
        Material ink, filament, droplets;
        ParticleSystemRenderer drops;
        Material original;
        readonly LineRenderer[] fork = new LineRenderer[2];
        static RoadWeatherInk live;
        readonly LineRenderer[] wire = new LineRenderer[3];
        readonly Vector3[] sparkPath = new Vector3[8];
        readonly float[] wireTime = new float[3];
        int wireNext;
        readonly Vector3[] trunk = new Vector3[11], branch = new Vector3[5];
        uint seed = 0x7d3776d1u;
        int cursor;
        float probe, boltAge = 1f;
        bool ready;
        static readonly int Mode = Shader.PropertyToID("_Mode");
        float Next()
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            return (seed >> 8) * (1f/16777216f);
        }

        public void Prepare(ParticleSystem rain)
        {
            Shader shader = Resources.Load<Shader>("Fx/RoadWeatherInk");
            if (!shader || !shader.isSupported) return; // scene material remains a valid fallback
            ink = Make(shader,0); droplets = Make(shader,1); filament = Make(shader,2);
            if (rain && rain.TryGetComponent(out drops))
            {
                original=drops.sharedMaterial; drops.sharedMaterial=droplets;
                drops.renderMode=ParticleSystemRenderMode.Stretch; drops.velocityScale=.015f; drops.lengthScale=3.4f;
                drops.cameraVelocityScale=0; drops.maxParticleSize=.035f;
            }
            var go = new GameObject("Rain contact glints",typeof(MeshFilter),typeof(MeshRenderer));
            go.transform.SetParent(transform,false);
            mesh = new Mesh {name="Local rain contact pool"}; mesh.MarkDynamic();
            mesh.vertices=vertices;
            var uv=new Vector2[vertices.Length]; var tris=new int[Capacity*6];
            for(int j=0;j<Capacity;j++)
            {
                int k=j*4,t=j*6;
                uv[k]=Vector2.zero;uv[k+1]=Vector2.right;uv[k+2]=Vector2.up;uv[k+3]=Vector2.one;
                tris[t]=k;tris[t+1]=k+2;tris[t+2]=k+1;tris[t+3]=k+2;tris[t+4]=k+3;tris[t+5]=k+1;
            }
            mesh.uv=uv;mesh.triangles=tris;mesh.colors32=colors;
            go.GetComponent<MeshFilter>().sharedMesh=mesh;
            surface=go.GetComponent<MeshRenderer>(); surface.sharedMaterial=ink; CityStreetResponse.NoExtraPasses(surface); surface.enabled=false;
            for(int i=0;i<2;i++)
            {
                var g=new GameObject(i==0?"Sheet lightning: spine":"Sheet lightning: fork");
                g.transform.SetParent(transform,false);
                var l=g.AddComponent<LineRenderer>(); l.useWorldSpace=true;l.sharedMaterial=filament;
                l.numCornerVertices=1;l.numCapVertices=0;l.alignment=LineAlignment.View;
                l.textureMode=LineTextureMode.Stretch;l.enabled=false;CityStreetResponse.NoExtraPasses(l);fork[i]=l;
            }
            for (int i=0;i<wire.Length;i++)
            {
                var g=new GameObject("Downed wire corona "+i);
                g.transform.SetParent(transform,false);
                var l=g.AddComponent<LineRenderer>(); l.useWorldSpace=true;l.sharedMaterial=filament;l.alignment=LineAlignment.View;
                l.textureMode=LineTextureMode.Stretch;l.numCornerVertices=0;l.positionCount=sparkPath.Length;l.enabled=false;CityStreetResponse.NoExtraPasses(l);wire[i]=l;
            }
            live=this;ready=true;
        }

        static Material Make(Shader s,int mode)
        {
            var m=new Material(s){name="Weather ink "+mode,hideFlags=HideFlags.DontSave};
            m.SetFloat(Mode,mode);return m;
        }
        public void Strike(Vector3 eye)
        {
            if(!ready||FogZones.Underwater||BunkerAmbience.OwnsAmbient)return;
            float a=Next()*6.283185f; var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
            Vector3 side=Vector3.Cross(Vector3.up,dir);
            Vector3 top=eye+dir*(190+Next()*75)+Vector3.up*(100+Next()*38);
            Vector3 end=top+side*(Next()*40-20)-Vector3.up*74;
            for(int i=0;i<trunk.Length;i++){
                float s=i/(float)(trunk.Length-1);
                trunk[i]=Vector3.Lerp(top,end,s)+side*(Mathf.Sin(s*Mathf.PI)*(Next()-.5f)*19);
            }
            branch[0]=trunk[4];float sign=Next()<.5f?-1:1;
            for(int i=1;i<branch.Length;i++)
                branch[i]=branch[i-1]+side*sign*(2+Next()*5)-Vector3.up*(3+Next()*5);
            fork[0].positionCount=trunk.Length;fork[0].SetPositions(trunk);
            fork[1].positionCount=branch.Length;fork[1].SetPositions(branch);
            for(int i=0;i<2;i++)
            {
                fork[i].startWidth=i==0?.85f:.38f;fork[i].endWidth=.06f;
                fork[i].enabled=true;
            }
            boltAge=0;
        }

        // Cosmetic only, called from the existing local visual burst on each client.
        internal static void WireFlash(Vector3 origin)
        {
            var a=live;
            if(!a || !a.ready || !a.isActiveAndEnabled || !Audio.ActiveListener.Current || BunkerAmbience.OwnsAmbient)return;
            Vector3 eye=Audio.ActiveListener.Position;
            bool vr=ViewModeService.IsVR;
            float d=(origin-eye).sqrMagnitude;
            if(d>(vr?45f*45f:65f*65f)||d<(vr?4f:2f))return;
            float phi=a.Next()*6.283185f;Vector3 side=new Vector3(Mathf.Cos(phi),0,Mathf.Sin(phi));
            Vector3 offset=side*(.14f+a.Next()*.68f);
            Vector3 end=origin+offset-Vector3.up*.48f;
            if(Physics.Raycast(origin+offset+Vector3.up*.12f,Vector3.down,out var hit,1.5f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                end=hit.point+hit.normal*.035f;
            var across=Vector3.Cross(side,Vector3.up);
            for (int i=0;i<a.sparkPath.Length;i++)
            {
                float t=i/(a.sparkPath.Length-1f),mid=Mathf.Sin(t*Mathf.PI);
                a.sparkPath[i]=Vector3.Lerp(origin,end,t)+mid*(across*((a.Next()-.5f)*.38f)+Vector3.up*(a.Next()*.22f));
            }
            int slot=a.wireNext;a.wireNext=(slot+1)%a.wire.Length;
            var l=a.wire[slot];l.SetPositions(a.sparkPath);l.startWidth=vr?.024f:.044f;l.endWidth=.012f;
            l.startColor=new Color(.70f,.77f,1f,vr?.4f:.74f);l.endColor=new Color(.45f,.73f,1f,vr?.22f:.46f);
            l.enabled=true;a.wireTime[slot]=Time.time+.085f;
        }

        public void Sample(Transform eye,int weather,float dt,Vector3 wind)
        {
            if(!ready)return;
            for(int i=0;i<wire.Length;i++) if(wire[i].enabled && Time.time>=wireTime[i])wire[i].enabled=false;
            bool vr=ViewModeService.IsVR;
            bool exterior=eye && !FogZones.Underwater && !BunkerAmbience.OwnsAmbient;
            shelter.Update(eye,exterior,weather,dt,wind,droplets);
            if(boltAge<.42f)
            {
                boltAge+=dt;
                float t=boltAge/.4f;
                float a=Mathf.Clamp01(Mathf.Min(t*14f,(1-t)*(1-t)))*(vr?.37f:.75f);
                for(int i=0;i<fork.Length;i++)
                {
                    fork[i].enabled=exterior&&weather==2&&t<1;
                    fork[i].startColor=new Color(.65f,.76f,1f,a);
                    fork[i].endColor=new Color(.46f,.58f,.91f,a*.5f);
                }
            }
            if(!exterior||weather==0)
            {
                if(surface.enabled){System.Array.Clear(contacts,0,contacts.Length);surface.enabled=false;}
                probe=0;return;
            }
            // Probe ahead in the ground plane. Reject floating points, vehicles and steep walls.
            probe=Mathf.Min(probe+dt*(vr?11f:(weather==2?32f:20f)),2f);
            Vector3 forward=Vector3.ProjectOnPlane(eye.forward,Vector3.up);
            if(forward.sqrMagnitude<.01f) forward=Vector3.forward;else forward.Normalize();
            Vector3 right=Vector3.Cross(Vector3.up,forward);
            Vector3 eyePos=eye.position;
            while(probe>=1)
            {
                probe-=1;
                Vector3 x=eyePos+forward*(5+Next()*18)+right*((Next()-.5f)*23);
                if(!Physics.Raycast(x+Vector3.up*8,Vector3.down,out var hit,23,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                    || hit.rigidbody || hit.normal.y<.68f || hit.point.y>eyePos.y+.5f || shelter.Protects(hit.point))continue;
                Vector3 t0=Vector3.Cross(right,hit.normal).normalized;
                Color tint=StreetLights.ContactTint(hit.point);
                ref var c=ref contacts[cursor];
                c=new Contact{p=hit.point+hit.normal*.035f,tangent=t0,bitangent=Vector3.Cross(hit.normal,t0),
                    age=0,life=.29f+Next()*.24f,radius=.1f+Next()*.17f,tint=tint};
                cursor=(cursor+1)%Capacity;
            }
            Matrix4x4 toLocal=surface.transform.worldToLocalMatrix;
            var bounds=new Bounds(toLocal.MultiplyPoint3x4(eyePos),Vector3.one);
            float sheet=WeatherController.StormSheet;
            int used=0;
            for(int i=0;i<contacts.Length;i++)
            {
                ref var c=ref contacts[i];
                if(c.age>=c.life) continue;
                int k=used++*4;
                c.age+=dt;float t=Mathf.Clamp01(c.age/c.life);
                float r=c.radius*(.22f+.78f*(1-(1-t)*(1-t)));
                Vector3 p=toLocal.MultiplyPoint3x4(c.p);
                Vector3 x=toLocal.MultiplyVector(c.tangent*r), z=toLocal.MultiplyVector(c.bitangent*r);
                vertices[k]=p-x-z;vertices[k+1]=p+x-z;vertices[k+2]=p-x+z;vertices[k+3]=p+x+z;
                var col=Color.Lerp(c.tint,new Color(.67f,.79f,.95f),sheet*.27f);
                col.a=Mathf.Min(t*10,1-t)*(vr?.40f:.64f)*(1f+sheet*(vr?.05f:.14f));
                colors[k]=colors[k+1]=colors[k+2]=colors[k+3]=col;
                bounds.Encapsulate(vertices[k]);bounds.Encapsulate(vertices[k+1]);
                bounds.Encapsulate(vertices[k+2]);bounds.Encapsulate(vertices[k+3]);
            }
            surface.enabled=used>0;
            if(used==0)return;
            // Keep the fixed UV/index buffers. Only live quads go to the renderer.
            mesh.SetVertices(vertices,0,vertices.Length,MeshUpdateFlags.DontRecalculateBounds);
            mesh.SetColors(colors);
            bounds.Expand(1f);
            var draw=new SubMeshDescriptor(0,used*6) { bounds=bounds, firstVertex=0, vertexCount=used*4 };
            mesh.SetSubMesh(0,draw,MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds=bounds;
        }

        void OnDisable()
        {
            if(!ready)return;
            surface.enabled=false;foreach(var f in fork) if(f)f.enabled=false;
            foreach(var l in wire) if(l)l.enabled=false;
            System.Array.Clear(contacts,0,contacts.Length);boltAge=1;probe=0;
            shelter.Update(null,false,0,0f,Vector3.zero,droplets);
        }
        void OnDestroy()
        {
            if(live==this)live=null;
            if(drops && drops.sharedMaterial==droplets)drops.sharedMaterial=original;
            if(mesh)Destroy(mesh);if(ink)Destroy(ink);if(droplets)Destroy(droplets);if(filament)Destroy(filament);
        }
    }
}
