using System.Collections.Generic;
using RacingProject.Audio;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Effects
{
    // One cart at the market lay-by, one sheet on a Works service frontage. No runtime colliders.
    internal sealed class CityStreetProps : MonoBehaviour
    {
        const int ClothX=11, ClothY=8;
        readonly List<Material> materials=new List<Material>(6);
        readonly List<Mesh> owned=new List<Mesh>(4);
        readonly RaycastHit[] groundHits=new RaycastHit[14];
        readonly Collider[] spaceHits=new Collider[10];
        Transform cart, sheet;
        MeshRenderer cartRenderer, sheetRenderer, struts;
        Mesh sheetMesh;
        Vector3[] clothVertices, clothRest;
        Vector3 cartHome, cartVelocity, moveDir;
        float cartSpin, lastTap, wake, wakeSign;
        bool cartSliding, cartDisplaced, didLayCloth;
        Quaternion cartRestRotation;
        Vector3 cartRestPosition;

        internal void Place()
        {
            Transform market=null, works=null;
            foreach(var r in gameObject.scene.GetRootGameObjects())
            {
                if(r.name!="SovietCityFreeDrive") continue;
                market=r.transform.Find("Arrivals/CoreArrivals/Market/Market_Visitor_Layby");
                works=r.transform.Find("03_Works/Foundation_03_05");
                break;
            }
            if(market==null && works==null) return;
            var lit=Shader.Find("Universal Render Pipeline/Lit");
            if(lit==null || !lit.isSupported) return;
            Add(lit,"Zinc / oxidised",new Color(.39f,.48f,.47f),.63f,.41f);
            Add(lit,"Iron oxide / handle",new Color(.48f,.124f,.065f),.23f,.27f);
            Add(lit,"Cracked dark rubber",new Color(.047f,.052f,.05f),.03f,.24f);
            Add(lit,"Dust on zinc",new Color(.40f,.328f,.223f),.25f,.32f);
            Add(lit,"Cold reinforced site polyethylene",new Color(.21f,.36f,.42f),.08f,.50f);
            if(market!=null)
            {
                // Three proved flat-enough points on the authored lay-by collider, not arbitrary terrain.
                foreach(var offset in new[] {new Vector3(12.4f,0f,3.8f),new Vector3(11.8f,0f,4.1f),new Vector3(12.4f,0f,2.4f)})
                {
                    if(!Ground(market.TransformPoint(offset),out var hit,5.2f) || hit.collider.transform!=market ||
                        !Clear(hit.point,Quaternion.Euler(0,83,0),new Vector3(.42f,.47f,.63f))) continue;
                    BuildCart(hit);
                    break;
                }
            }
            if(works!=null)
            {
                foreach(var offset in new[] {new Vector3(.55f,0,-5.7f),new Vector3(-1.85f,0,-5.7f),new Vector3(5.95f,0,-1.7f)})
                {
                    if(!Ground(works.TransformPoint(offset),out var hit,7f) || works.IsChildOf(hit.collider.transform) ||
                        !Clear(hit.point,works.rotation,new Vector3(1.09f,.64f,.18f))) continue;
                    BuildCloth(hit.point,works.rotation);
                    break;
                }
            }
        }

        void Add(Shader shader,string name,Color tint,float metal,float smooth)
        {
            var m=new Material(shader){name=name,hideFlags=HideFlags.DontSave};
            m.SetColor("_BaseColor",tint); m.SetFloat("_Metallic",metal); m.SetFloat("_Smoothness",smooth);
            materials.Add(m);
        }

        bool Ground(Vector3 origin,out RaycastHit best,float depth)
        {
            int n=Physics.RaycastNonAlloc(origin+Vector3.up*1.7f,Vector3.down,groundHits,depth,~0,QueryTriggerInteraction.Ignore);
            best=default;
            float closest=depth;
            for(int i=0;i<n;i++)
            {
                var h=groundHits[i];
                if(h.distance>=closest || h.normal.y<.72f || h.collider==null || h.rigidbody!=null) continue;
                closest=h.distance; best=h;
            }
            return best.collider!=null;
        }

        bool Clear(Vector3 ground,Quaternion rot,Vector3 ext)
        {
            return Physics.OverlapBoxNonAlloc(ground+Vector3.up*(ext.y+.09f),ext,spaceHits,rot,~0,QueryTriggerInteraction.Ignore)==0;
        }

        MeshRenderer Object(string name,Transform parent,Mesh mesh,params int[] palette)
        {
            var go=new GameObject(name,typeof(MeshFilter),typeof(MeshRenderer));
            go.transform.SetParent(parent,false);
            var r=go.GetComponent<MeshRenderer>();
            go.GetComponent<MeshFilter>().sharedMesh=mesh;
            var assigned=new Material[palette.Length];
            for(int i=0;i<palette.Length;i++) assigned[i]=materials[palette[i]];
            r.sharedMaterials=assigned;
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.motionVectorGenerationMode=MotionVectorGenerationMode.ForceNoMotion;
            owned.Add(mesh);
            return r;
        }

        void BuildCart(RaycastHit hit)
        {
            var b=new Smith(4);
            for(int k=-1;k<=1;k+=2)
            {
                float side=k*.29f;
                b.Rod(new Vector3(side,.29f,-.41f),new Vector3(side,.21f,.47f),.021f,0);
                b.Rod(new Vector3(side,.28f,-.40f),new Vector3(side*1.04f,.93f,-.53f),.020f,0);
                b.Rod(new Vector3(side,.73f,.47f),new Vector3(side*1.04f,.83f,-.45f),.015f,0);
                for(int s=-1;s<=1;s+=2)
                {
                    float z=s*.36f;
                    Vector3 pin=new Vector3(side*.84f,.097f,z);
                    b.Rod(pin,pin+Vector3.up*.15f,.020f,0);
                    b.Rod(pin-Vector3.right*.028f,pin+Vector3.right*.028f,.094f,2,12);
                    b.Rod(pin+Vector3.right*.028f*k,pin+Vector3.right*.038f*k,.042f,0,9);
                    b.Rod(pin+Vector3.right*.037f*k,pin+Vector3.right*.041f*k,.013f,3,7);
                }
                for(int q=0;q<12;q++)
                {
                    float z=Mathf.Lerp(-.43f,.43f,q/11f);
                    b.Rod(new Vector3(side*.74f,.37f,z*.88f),new Vector3(side*1.04f,.78f+.06f*(1-q/11f),z),q%4==0?.009f:.0054f,0);
                }
                for(int r=0;r<6;r++)
                {
                    float h=r/5f;
                    b.Rod(new Vector3(side*Mathf.Lerp(.74f,1.04f,h),.37f+.46f*h,-.44f),
                          new Vector3(side*Mathf.Lerp(.74f,1.04f,h),.37f+.41f*h,.45f),r==0||r==5?.012f:.0054f,0);
                }
            }
            for(int q=0;q<8;q++)
            {
                float x=Mathf.Lerp(-.29f,.29f,q/7f);
                b.Rod(new Vector3(x*.74f,.373f,-.42f),new Vector3(x*.74f,.377f,.43f),.006f,0);
                b.Rod(new Vector3(x*.74f,.376f,.411f),new Vector3(x,.78f,.45f),.0057f,0);
                b.Rod(new Vector3(x*.74f,.376f,-.415f),new Vector3(x,.83f,-.45f),.0057f,0);
            }
            for(int r=0;r<6;r++)
            {
                float h=r/5f, x=Mathf.Lerp(.214f,.302f,h);
                b.Rod(new Vector3(-x,.37f+h*.41f,.45f),new Vector3(x,.37f+h*.41f,.45f),.0062f,0);
                b.Rod(new Vector3(-x,.37f+h*.46f,-.45f),new Vector3(x,.37f+h*.46f,-.45f),.0062f,0);
            }
            b.Rod(new Vector3(-.32f,.94f,-.54f),new Vector3(.32f,.94f,-.54f),.029f,1,10);
            b.Rod(new Vector3(-.313f,.94f,-.54f),new Vector3(-.276f,.94f,-.54f),.031f,3,10);
            b.Rod(new Vector3(.27f,.94f,-.54f),new Vector3(.313f,.94f,-.54f),.031f,3,10);
            for(int i=0;i<5;i++)
                b.Rod(new Vector3(-.24f,.94f,-.54f)+Vector3.right*.014f*i,
                    new Vector3(-.235f,.94f,-.54f)+Vector3.right*.014f*i,.030f,3,8);
            cartRenderer=Object("Market lay-by / worn wire trolley",transform,b.Build("Trolley braid, basket and caster struts"),0,1,2,3);
            cart=cartRenderer.transform;
            cartHome=hit.point;
            cartRestPosition=cartHome+.018f*hit.normal;
            cartRestRotation=Quaternion.FromToRotation(Vector3.up,hit.normal)*Quaternion.Euler(0,83,0);
            cart.SetPositionAndRotation(cartRestPosition,cartRestRotation);
        }

        void BuildCloth(Vector3 floor,Quaternion orientation)
        {
            var b=new Smith(4);
            for(int x=-1;x<=1;x+=2)
            {
                var pin=new Vector3(x*1.04f,0,0);
                b.Rod(pin,pin+Vector3.up*1.45f,.037f,0,8);
                b.Rod(pin+Vector3.up*.06f-Vector3.forward*.325f,pin+Vector3.up*.06f+Vector3.forward*.325f,.026f,3);
                b.Rod(pin+Vector3.up*.02f,pin+Vector3.up*1.08f+Vector3.right*x*.18f,.021f,0);
            }
            b.Rod(new Vector3(-1.05f,1.39f,0),new Vector3(1.05f,1.39f,0),.017f,0,6);
            struts=Object("Works frontage / temporary sheet frame",transform,b.Build("Sheet frame / brackets"),0,1,2,3);
            struts.transform.SetPositionAndRotation(floor,orientation);
            int face=(ClothX+1)*(ClothY+1);
            clothRest=new Vector3[face*2]; clothVertices=new Vector3[face*2];
            var tex=new Vector2[face*2]; var tris=new int[ClothX*ClothY*12];
            for(int j=0;j<=ClothY;j++)
                for(int i=0;i<=ClothX;i++)
                {
                    float u=i/(float)ClothX,v=j/(float)ClothY;
                    int k=j*(ClothX+1)+i;
                    float rag=Mathf.Sin(21f*u+1.4f)*.037f + Mathf.Sin(47f*u)*.016f;
                    Vector3 p=new Vector3(Mathf.Lerp(-.99f,.99f,u),1.37f-v*(1.12f+rag),.044f*Mathf.Sin(u*27f)*v-.025f);
                    clothRest[k]=clothRest[k+face]=clothVertices[k]=clothVertices[k+face]=p;
                    tex[k]=tex[k+face]=new Vector2(u,v);
                }
            int at=0;
            for(int j=0;j<ClothY;j++)
                for(int i=0;i<ClothX;i++)
                {
                    int a=j*(ClothX+1)+i, c=a+ClothX+1, d=c+1;
                    tris[at++]=a; tris[at++]=a+1; tris[at++]=c;
                    tris[at++]=a+1; tris[at++]=d; tris[at++]=c;
                    tris[at++]=a+face; tris[at++]=c+face; tris[at++]=a+1+face;
                    tris[at++]=a+1+face; tris[at++]=c+face; tris[at++]=d+face;
                }
            sheetMesh=new Mesh { name="Pinned reinforced sheet",hideFlags=HideFlags.DontSave };
            sheetMesh.MarkDynamic(); sheetMesh.vertices=clothVertices; sheetMesh.uv=tex; sheetMesh.triangles=tris;
            sheetMesh.RecalculateNormals();
            sheetMesh.bounds=new Bounds(new Vector3(0,.8f,0),new Vector3(2.4f,1.6f,1.8f));
            var map=new Texture2D(96,96,TextureFormat.RGBA32,true){name="Sheet weave and wear",hideFlags=HideFlags.DontSave};
            var px=new Color32[96*96];
            for(int y=0;y<96;y++)
                for(int x=0;x<96;x++)
                {
                    float w=Mathf.PerlinNoise(x*.088f+10,y*.101f+1)*.32f+Mathf.PerlinNoise(x*.39f+2,y*.28f)*.15f;
                    float seam=(x<3||x>92||y<4||y>92)?.59f:1f;
                    float r=(.68f+w+(x%5==1||y%7==1?.064f:0f))*seam;
                    if(y<8 && (x%19<4 || (x+3)%23<5))r*=.60f;
                    float chalk=(y+x*.13f>65 && y+x*.13f<69)?.15f:0f;
                    px[y*96+x]=new Color(r+chalk,r+chalk,r+chalk,1);
                }
            map.SetPixels32(px); map.Apply(true,true); map.wrapMode=TextureWrapMode.Clamp;
            materials[4].SetTexture("_BaseMap",map);
            sheetRenderer=Object("Works frontage / reinforced construction sheet",struts.transform,sheetMesh,4);
            sheet=sheetRenderer.transform;
        }

        internal void Tick(Transform car,Collider[] carShape,Vector3 oldPos,Vector3 speed,float dt,RaycastHit[] ray)
        {
            Vector3 eye=ActiveListener.Position;
            if(cart!=null)
            {
                Vector3 p=cart.position;
                cartRenderer.enabled=(p-eye).sqrMagnitude<68f*68f;
                // Cosmetic, collider-free trolley. Once both viewer and shared vehicle have left the
                // lay-by, restore the authored pose out of sight; local bumps cannot accumulate forever.
                if (cartDisplaced && !cartRenderer.enabled && (car.position-cartHome).sqrMagnitude>80f*80f)
                {
                    cart.SetPositionAndRotation(cartRestPosition,cartRestRotation);
                    cartSliding=cartDisplaced=false;
                    cartSpin=0f;
                    cartVelocity=Vector3.zero;
                    p=cartRestPosition;
                }
                if((car.position-p).sqrMagnitude<27f && Time.time>=lastTap && speed.sqrMagnitude>2.7f &&
                    TryBumper(car,carShape,oldPos,p,speed,ray,out var contact))
                {
                    lastTap=Time.time+.7f;
                    Vector3 along=Vector3.ProjectOnPlane(speed,Vector3.up);
                    Vector3 outward=Vector3.ProjectOnPlane(p-contact,Vector3.up).normalized;
                    moveDir=(along.normalized*.80f+outward*.51f).normalized;
                    cartVelocity=moveDir*Mathf.Min(4.0f,.65f+along.magnitude*.19f);
                    cartSpin=Vector3.Dot(moveDir,cart.right)*75f;
                    cartSliding=cartDisplaced=true;
                    SoundLibrary.Play(SoundLibrary.Sfx.HitMetal,contact,.43f,1.22f);
                }
                if(cartSliding) Slide(dt,car,ray);
            }
            if(sheet!=null)
            {
                Vector3 delta=sheet.position+Vector3.up*.7f-car.position;
                bool visible=(sheet.position-eye).sqrMagnitude<73f*73f;
                struts.enabled=sheetRenderer.enabled=visible;
                float flat=new Vector2(delta.x,delta.z).magnitude;
                Vector3 forward=Vector3.ProjectOnPlane(speed,Vector3.up).normalized;
                float lane=Vector3.Dot(delta,forward);
                Vector3 across=delta-forward*lane;across.y=0f;
                float impulse=0f;
                if(flat<12f && Mathf.Abs(delta.y)<2.9f && speed.sqrMagnitude>24f &&
                    lane>-8.5f && lane<3f && across.sqrMagnitude<7.2f*7.2f &&
                    !CityStreetResponse.Blocked(car.position+Vector3.up*.9f,sheet.position+Vector3.up*.92f,car,ray))
                {
                    wakeSign=Vector3.Dot(across,sheet.forward)>0?1f:-1f;
                    impulse=(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(2f,7.2f,across.magnitude)))*
                        Mathf.Clamp01((speed.magnitude-3f)/18f);
                }
                wake=Mathf.Max(impulse,wake*Mathf.Exp(-2.2f*dt));
                if(visible && (wake>.008f || didLayCloth)) AnimateCloth();
            }
        }

        bool TryBumper(Transform car,Collider[] shape,Vector3 old,Vector3 cartP,Vector3 speed,RaycastHit[] ray,out Vector3 contact)
        {
            contact=default;
            float best=.22f*.22f;
            Vector3 swept=Vector3.ClampMagnitude(car.position-old,1.9f);
            Vector3 aligned=cartP+Vector3.up*.47f;
            Vector3 along=cart.forward*.37f;
            for(int i=-1;i<=1;i++)
            {
                Vector3 probe=aligned+along*i;
                foreach(var c in shape)
                {
                    if(c==null || c.isTrigger || !c.enabled || c is WheelCollider || !c.gameObject.activeInHierarchy ||
                       (c is MeshCollider m && !m.convex))continue;
                    for(int t=0;t<3;t++)
                    {
                        Vector3 shift=swept*(.5f*t);
                        Vector3 closest=c.ClosestPoint(probe+shift)-shift;
                        Vector3 d=probe-closest;
                        if(d.sqrMagnitude>=best || (d.sqrMagnitude>.0003f && Vector3.Dot(d.normalized,speed)<-.3f)) continue;
                        // Sample the preceding swept edge too, but never let a solid wall carry the impulse.
                        Vector3 from=closest-swept.normalized*.28f;
                        if(CityStreetResponse.Blocked(from,probe,car,ray)) continue;
                        best=d.sqrMagnitude; contact=closest;
                    }
                }
            }
            return best<.22f*.22f;
        }

        void Slide(float dt,Transform car,RaycastHit[] ray)
        {
            Vector3 p=cart.position;
            Vector3 next=p+cartVelocity*dt;
            Vector3 radial=next-cartHome;radial.y=0;
            // Keep the trolley within the lay-by even after multiple bumps.
            if(radial.sqrMagnitude>1.65f*1.65f ||
                CityStreetResponse.Blocked(p+Vector3.up*.42f,next+moveDir*.38f+Vector3.up*.42f,car,ray) ||
                !Ground(next,out var hit,3.1f) || Mathf.Abs(hit.point.y-cartHome.y)>.48f)
            {
                cartSliding=false;cartVelocity=Vector3.zero;return;
            }
            cart.position=hit.point+hit.normal*.018f;
            cart.Rotate(0,cartSpin*dt,0,Space.Self);
            cartSpin*=Mathf.Exp(-4*dt);
            cartVelocity*=Mathf.Exp(-3.1f*dt);
            if(cartVelocity.sqrMagnitude<.015f)cartSliding=false;
        }

        void AnimateCloth()
        {
            // Derive the ripple phase from shared time, not the number of frames this seat saw it.
            var net=Unity.Netcode.NetworkManager.Singleton;
            double seconds=net!=null && net.IsListening ? net.ServerTime.Time : Time.timeAsDouble;
            // Each sine has its own wrapped phase; wrapping both at the same period would pop.
            float primary=(float)((seconds*5.2)%(2.0*System.Math.PI));
            float secondary=(float)((seconds*(5.2*1.71))%(2.0*System.Math.PI));
            int face=clothRest.Length/2;
            for(int i=0;i<face;i++)
            {
                var p=clothRest[i];
                float v=Mathf.Clamp01((1.37f-p.y)/1.12f);
                float pin=v*v;
                float surf=Mathf.Sin(primary-p.x*4.6f+v*5f)*.35f+
                    Mathf.Sin(secondary+p.x*9.8f)*.17f;
                p.z+=wakeSign*wake*pin*(.26f+surf*.58f);
                p.y+=wake*pin*(.09f+.07f*surf);
                clothVertices[i]=clothVertices[i+face]=p;
            }
            sheetMesh.vertices=clothVertices; sheetMesh.RecalculateNormals();
            didLayCloth=wake>.008f;
        }

        void OnDestroy()
        {
            if(cart!=null)Destroy(cart.gameObject);
            if(struts!=null)Destroy(struts.gameObject);
            if(materials.Count>4)
            {
                var atlas=materials[4].GetTexture("_BaseMap");
                if(atlas!=null && atlas.name=="Sheet weave and wear")Destroy(atlas);
            }
            foreach(var m in owned)if(m!=null)Destroy(m);
            foreach(var m in materials)if(m!=null)Destroy(m);
        }

        private sealed class Smith
        {
            readonly List<Vector3> v=new List<Vector3>(), n=new List<Vector3>();
            readonly List<int>[] sub;
            public Smith(int groups)
            {
                sub=new List<int>[groups]; for(int i=0;i<groups;i++)sub[i]=new List<int>();
            }
            public void Rod(Vector3 start,Vector3 end,float radius,int mat,int sides=6)
            {
                Vector3 axis=(end-start).normalized;
                if(axis.sqrMagnitude<.1f)return;
                Vector3 bit=Vector3.Cross(axis,Mathf.Abs(axis.y)>.92f?Vector3.right:Vector3.up).normalized;
                Vector3 tan=Vector3.Cross(axis,bit);
                int k=v.Count;
                for(int j=0;j<2;j++)
                    for(int i=0;i<sides;i++)
                    {
                        float a=i*Mathf.PI*2/sides;
                        Vector3 normal=bit*Mathf.Cos(a)+tan*Mathf.Sin(a);
                        v.Add((j==0?start:end)+normal*radius);n.Add(normal);
                    }
                List<int> t=sub[mat];
                for(int i=0;i<sides;i++)
                {
                    int a=k+i,b=k+(i+1)%sides,c=a+sides,d=b+sides;
                    t.Add(a);t.Add(b);t.Add(c);t.Add(b);t.Add(d);t.Add(c);
                }
                int caps=v.Count;
                v.Add(start);v.Add(end);n.Add(-axis);n.Add(axis);
                for(int i=0;i<sides;i++)
                {
                    int a=k+i,b=k+(i+1)%sides;
                    t.Add(caps);t.Add(b);t.Add(a);
                    t.Add(caps+1);t.Add(a+sides);t.Add(b+sides);
                }
            }
            public Mesh Build(string name)
            {
                var m=new Mesh {name=name,hideFlags=HideFlags.DontSave};
                m.SetVertices(v);m.SetNormals(n);m.subMeshCount=sub.Length;
                for(int i=0;i<sub.Length;i++)m.SetTriangles(sub[i],i,false);
                m.RecalculateBounds(); return m;
            }
        }
    }
}
