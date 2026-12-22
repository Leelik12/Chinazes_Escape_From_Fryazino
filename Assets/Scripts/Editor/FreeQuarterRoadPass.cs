using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using RacingProject.Enemy;

namespace RacingProject.Editor
{
    // SovietCity, western district. Call explicitly in Edit Mode; no autobake, save or scene copies.
    public static class FreeQuarterRoadPass
    {
        const string ScenePath="Assets/Scenes/SovietCity.unity", MeshPath="Assets/Content/Roads/Meshes/FreeQuarter_Surface.asset";
        const string RootPath="FreeDriveExpansion/FreeQuarter";
        const float Grid=2.5f;
        static readonly Rect Area=Rect.MinMaxRect(36,912,754,1329);
        public static string LastReport{get;private set;}
        struct Lot
        {
            public string name;public Rect box;public float y;
            public Lot(string n,float x0,float z0,float x1,float z1){name=n;box=Rect.MinMaxRect(x0,z0,x1,z1);y=0;}
        }
        static readonly Vector2 SG=P(415,1064), NG=P(415,1246);
        static Vector2 P(float x,float z)=>new Vector2(x,z);
        static Vector2 XZ(Vector3 q)=>P(q.x,q.z);
        static Vector3 XYZ(Vector2 q,float y)=>new Vector3(q.x,y,q.y);
        static float Ease(float a,float b,float x)=>Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(a,b,x));
        static float RectDist(Vector2 q,Rect r){
            var v=q-r.center; float x=Mathf.Abs(v.x)-r.width*.5f,z=Mathf.Abs(v.y)-r.height*.5f;
            return Mathf.Min(Mathf.Max(x,z),0)+new Vector2(Mathf.Max(x,0),Mathf.Max(z,0)).magnitude;
        }
        static void Line(List<Vector2> dst,Vector2 end){
            var a=dst[dst.Count-1];int n=Mathf.Max(1,Mathf.CeilToInt((end-a).magnitude/2f));
            for(int j=1;j<=n;j++)dst.Add(Vector2.Lerp(a,end,(float)j/n));
        }
        static void Arc(List<Vector2> dst,Vector2 center,float radius,float start,float end){
            int steps=Mathf.CeilToInt(Mathf.Abs(end-start)*Mathf.Deg2Rad*radius/2f);
            for(int i=1;i<=steps;i++){float a=Mathf.Lerp(start,end,(float)i/steps)*Mathf.Deg2Rad;dst.Add(center+P(Mathf.Cos(a),Mathf.Sin(a))*radius);}
        }
        static List<Vector2> Ring(){
            var p=new List<Vector2>{P(101,1150)};Line(p,P(101,1058));Arc(p,P(128,1058),27,180,270);
            Line(p,P(338,1031));Arc(p,P(338,1058),27,270,360);
            foreach(float z in new[]{1064f,1150f,1185f,1236f,1246f})Line(p,P(365,z));
            Arc(p,P(341,1246),24,0,90);Line(p,P(128,1270));Arc(p,P(128,1243),27,90,180);Line(p,P(101,1150));return p;
        }
        static List<Vector2> Spline(params Vector2[] k){
            var p=new List<Vector2>{k[0]};
            for(int i=0;i<k.Length-1;i++){var a=k[Mathf.Max(0,i-1)];var b=k[i];var c=k[i+1];var d=k[Mathf.Min(k.Length-1,i+2)];
                var tangent0=((c-a).normalized*Vector2.Distance(b,c));var tangent1=((d-b).normalized*Vector2.Distance(b,c));
                int n=Mathf.Max(2,Mathf.CeilToInt(Vector2.Distance(b,c)/1.8f));
                for(int j=1;j<=n;j++){float t=(float)j/n,t2=t*t,t3=t2*t;
                    p.Add((2*t3-3*t2+1)*b+(t3-2*t2+t)*tangent0+(-2*t3+3*t2)*c+(t3-t2)*tangent1);}
            }return p;
        }
        struct Route{public string name;public List<Vector2> line;public float half;public Route(string n,float hw,List<Vector2> l){name="FreeQuarter_"+n;half=hw;line=l;}}
        struct Seg{public Vector2 a,v;public float inv,w;public Seg(Vector2 x,Vector2 y,float hw){a=x;v=y-x;inv=1/Mathf.Max(.000001f,v.sqrMagnitude);w=hw;}}
        static RectInt Patch(Rect world,Vector3 o,Vector3 s,int nx,int nz,bool nodes){
            int dx=nodes?nx-1:nx,dz=nodes?nz-1:nz;int x=Mathf.Clamp(Mathf.FloorToInt((world.xMin-o.x)*dx/s.x)-2,0,nx),z=Mathf.Clamp(Mathf.FloorToInt((world.yMin-o.z)*dz/s.z)-2,0,nz);
            int x1=Mathf.Clamp(Mathf.CeilToInt((world.xMax-o.x)*dx/s.x)+3,0,nx),z1=Mathf.Clamp(Mathf.CeilToInt((world.yMax-o.z)*dz/s.z)+3,0,nz);return new RectInt(x,z,x1-x,z1-z);
        }
        class Site
        {
            public Terrain terrain;public TerrainData td;public Vector3 o,size;public int res;public RectInt hp;public float[,] src;
            public Lot[] lots={new Lot("A1",123,1052,177,1126),new Lot("A2",202,1052,255,1126),new Lot("A3",279,1052,339,1126),
                               new Lot("B1",123,1173,177,1248),new Lot("B2",202,1173,255,1248),new Lot("B3",279,1173,339,1248),new Lot("SouthGateOffice",395.5f,1042,406.5f,1050),new Lot("NorthGateOffice",393.7f,1261,408.3f,1271)};
            public readonly List<Route> routes=new List<Route>();public MeshCollider oldG;public Vector3[] sourceS,sourceN,bridge;public int gJoin;
            public Vector2 south,north;public float northHalf,southHalf;
            readonly Dictionary<Vector2Int,List<Seg>> cells=new Dictionary<Vector2Int,List<Seg>>();
            static Vector2Int Cell(Vector2 p)=>new Vector2Int(Mathf.FloorToInt(p.x/18),Mathf.FloorToInt(p.y/18));
            void Register(Route r){
                routes.Add(r); for(int i=1;i<r.line.Count;i++){var a=r.line[i-1];var b=r.line[i];var lo=Cell(Vector2.Min(a,b)-Vector2.one*(r.half+15));var hi=Cell(Vector2.Max(a,b)+Vector2.one*(r.half+15));var s=new Seg(a,b,r.half);
                    for(int x=lo.x;x<=hi.x;x++)for(int z=lo.y;z<=hi.y;z++){var key=new Vector2Int(x,z);if(!cells.TryGetValue(key,out var l))cells[key]=l=new List<Seg>();l.Add(s);}}
            }
            public float Distance(Vector2 p){
                if(!cells.TryGetValue(Cell(p),out var l))return 999;float d=999;foreach(var e in l){var u=p-e.a;float t=Mathf.Clamp01(Vector2.Dot(u,e.v)*e.inv);d=Mathf.Min(d,(u-t*e.v).magnitude-e.w);}return d;
            }
            public void Init(Terrain t,RoadNetwork net,MeshCollider g){
                terrain=t;td=t.terrainData;o=t.transform.position;size=td.size;res=td.heightmapResolution;hp=Patch(Area,o,size,res,res,true);src=td.GetHeights(hp.x,hp.y,hp.width,hp.height);
                for(int i=0;i<lots.Length;i++)lots[i].y=Smooth(lots[i].box.center);
                var a=net.Roads.Single(r=>r.name=="Road1#0");var b=net.Roads.Single(r=>r.name=="Road2#0");
                var ss=a.points.OrderBy(p=>(XZ(p)-P(730.9f,935.8f)).sqrMagnitude).First();south=XZ(ss);southHalf=a.halfWidth;
                int si=Array.IndexOf(a.points,ss);sourceS=a.points.Skip(Math.Max(0,si-30)).Take(61).ToArray();
                oldG=g;var v=g.sharedMesh.vertices;if(v.Length<120||v.Length%5!=0)throw new Exception("Road_G collision strip no longer has the surveyed five-column geometry.");
                sourceN=new Vector3[v.Length/5];for(int i=0;i<sourceN.Length;i++)sourceN[i]=g.transform.TransformPoint(v[i*5+2]);
                gJoin=Enumerable.Range(0,sourceN.Length).OrderBy(i=>(XZ(sourceN[i])-P(529.38f,1311.28f)).sqrMagnitude).First();
                north=XZ(sourceN[gJoin]);northHalf=Vector2.Distance(north,XZ(g.transform.TransformPoint(v[gJoin*5+4])));
                if((north-P(529.38f,1311.28f)).magnitude>2||(south-P(730.9f,935.8f)).magnitude>2||gJoin<10)throw new Exception("Road junction has moved. Re-survey required.");
                var back=sourceN.Take(gJoin+1).Reverse().ToList();var r2=b.points.OrderBy(p=>(XZ(p)-XZ(back.Last())).sqrMagnitude).First();if(Vector3.Distance(back.Last(),r2)>12)throw new Exception("Road_G no longer reaches Road2.");back.Add(r2);bridge=back.ToArray();
                Register(new Route("Ring",5.55f,Ring()));
                Register(new Route("Market",5.4f,Spline(P(101,1150),P(128,1150),P(174,1153),P(218,1153),P(262,1147),P(308,1147),P(340,1150),P(365,1150))));
                Register(new Route("SouthLink",5.55f,Spline(P(365,1064),P(392,1064),SG,P(449,1064),P(487,1057),P(528,1031),P(577,1006),P(628.99f,985.17f),P(674,964),P(706,951),south)));
                Register(new Route("NorthLink",5.55f,Spline(P(365,1246),P(392,1246),NG,P(447,1245),P(478,1249),P(505.57f,1268.64f),P(518,1285),north)));
                Register(new Route("Service",5f,Spline(P(365,1185),P(348,1186),P(335,1191),P(328,1198),P(325.5f,1207),P(326,1217),P(333,1227),P(343,1233),P(354,1236),P(365,1236))));
            }
            public float Raw(Vector2 q){
                float x=Mathf.Clamp((q.x-o.x)*(res-1)/size.x-hp.x,0,hp.width-1),z=Mathf.Clamp((q.y-o.z)*(res-1)/size.z-hp.y,0,hp.height-1);
                int ix=Mathf.Min((int)x,hp.width-2),iz=Mathf.Min((int)z,hp.height-2);float u=x-ix,w=z-iz;
                return o.y+size.y*Mathf.Lerp(Mathf.Lerp(src[iz,ix],src[iz,ix+1],u),Mathf.Lerp(src[iz+1,ix],src[iz+1,ix+1],u),w);
            }
            public float Smooth(Vector2 q)=>.4f*Raw(q)+.15f*(Raw(q+P(7,0))+Raw(q-P(7,0))+Raw(q+P(0,7))+Raw(q-P(0,7)));
            public float LotDist(Vector2 q,out int which){float d=999;which=0;for(int i=0;i<lots.Length;i++){float a=RectDist(q,lots[i].box);if(a<d){d=a;which=i;}}return d;}
            public float Apron(Vector2 q){
                if(q.y<1124 || q.y>1175)return 999;float x=q.x<189?150f:q.x<269?228.5f:309f;return RectDist(q,Rect.MinMaxRect(x-4.8f,1125,x+4.8f,1174));
            }
            public void Src(Vector2 q,out float d,out float y,out float hw){
                Vector3[] path=null;hw=0;if((q-south).sqrMagnitude<35*35){path=sourceS;hw=southHalf;}else if((q-north).sqrMagnitude<35*35){path=sourceN;hw=northHalf;}
                d=999;y=0;if(path==null)return;float sq=float.MaxValue;
                for(int i=1;i<path.Length;i++){var a=XZ(path[i-1]);var v=XZ(path[i])-a;var t=Mathf.Clamp01(Vector2.Dot(q-a,v)/Mathf.Max(.001f,v.sqrMagnitude));float dd=(q-a-t*v).sqrMagnitude;
                    if(dd<sq){sq=dd;y=Mathf.Lerp(path[i-1].y,path[i].y,t);}}d=Mathf.Sqrt(sq);
            }
            public float Grade(Vector2 q){
                float d=LotDist(q,out int k);float y=Mathf.Lerp(lots[k].y,Smooth(q),Ease(1.0f,15f,d));
                Src(q,out float sd,out float sy,out float hw);return sd>100?y:Mathf.Lerp(sy,y,Ease(hw+.4f,hw+16,sd));
            }
            public bool Clear(Vector2 q){if(!Area.Contains(q))return false;return Distance(q)<2.5f||Apron(q)<1.9f||LotDist(q,out _)<1.4f;}
            public Vector3 Pos(Vector2 q)=>XYZ(q,Grade(q)+.024f);
        }
        static Transform Group(string name,Transform p){var t=new GameObject(name).transform;t.SetParent(p,false);t.position=Vector3.zero;return t;}
        static void Mark(Transform p,string name,Vector2 q,float y){var t=Group(name,p);t.position=XYZ(q,y);}
        static void GradeSite(Site s,out int heightNodes,out float maxCut,out float maxFill,out int removed,out int details){
            heightNodes=0;maxFill=0;maxCut=0;var h=(float[,])s.src.Clone();
            for(int z=0;z<s.hp.height;z++)for(int x=0;x<s.hp.width;x++){
                var q=P(s.o.x+(s.hp.x+x)*s.size.x/(s.res-1),s.o.z+(s.hp.y+z)*s.size.z/(s.res-1));
                float a=s.Apron(q),r=s.Distance(q),p=s.LotDist(q,out _);
                float w=Mathf.Max(1-Ease(.5f,14,p),1-Ease(2,9,Mathf.Min(a,r)));
                if(w<=0)continue;s.Src(q,out var d,out _,out var hw);if(d<100)w*=Ease(hw,hw+6,d);if(w<=0)continue;
                float bed=.105f*(1-Ease(1,3,Mathf.Min(a,r)));float old=h[z,x],dst=(s.Grade(q)-s.o.y-bed)/s.size.y;
                float next=Mathf.Lerp(old,dst,w);float delta=(next-old)*s.size.y;maxFill=Mathf.Max(maxFill,delta);maxCut=Mathf.Max(maxCut,-delta);h[z,x]=next;heightNodes++;
            }
            if(Mathf.Max(maxFill,maxCut)>8.5f)throw new Exception("Local terrace exceeds 8.5m permitted cut/fill; nothing applied.");
            var t=s.td;Undo.RegisterCompleteObjectUndo(t,"Free Quarter local terraces");t.SetHeights(s.hp.x,s.hp.y,h);
            var all=t.treeInstances;var kept=all.Where(i=>!s.Clear(P(s.o.x+i.position.x*s.size.x,s.o.z+i.position.z*s.size.z))).ToArray();removed=all.Length-kept.Length;if(removed>0)t.SetTreeInstances(kept,false);
            var dp=Patch(Area,s.o,s.size,t.detailWidth,t.detailHeight,false);details=0;
            if(dp.width>0&&dp.height>0){var mask=new bool[dp.height,dp.width];
                for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++)mask[z,x]=s.Clear(P(s.o.x+(dp.x+x+.5f)*s.size.x/t.detailWidth,s.o.z+(dp.y+z+.5f)*s.size.z/t.detailHeight));
                for(int l=0;l<t.detailPrototypes.Length;l++){var d=t.GetDetailLayer(dp.x,dp.y,dp.width,dp.height,l);bool dirty=false;for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++)
                    if(mask[z,x]&&d[z,x]>0){d[z,x]=0;details++;dirty=true;}if(dirty)t.SetDetailLayer(dp.x,dp.y,l,d);}}
            s.terrain.Flush();EditorUtility.SetDirty(t);
        }
        struct V{
            public Vector2 q; public float road, yard, mouth;
            public V(Vector2 pt,Site s){q=pt;road=s.Distance(pt);yard=Mathf.Min(road-.9f,s.Apron(pt));s.Src(pt,out var d,out _,out var hw);mouth=hw-1.6f-d;}
            public static V Mix(V a,V b,float t)=>new V{q=Vector2.Lerp(a.q,b.q,t),road=Mathf.Lerp(a.road,b.road,t),yard=Mathf.Lerp(a.yard,b.yard,t),mouth=Mathf.Lerp(a.mouth,b.mouth,t)};
            public float Side(int i)=>i==0?road:i==1?-road:i==2?yard:mouth;
        }
        static List<V> Clip(List<V> v,int side){
            var o=new List<V>(6);if(v.Count==0)return o;var a=v[v.Count-1];float da=a.Side(side);
            foreach(var b in v){float db=b.Side(side);if((da<=0)!=(db<=0))o.Add(V.Mix(a,b,da/(da-db)));if(db<=0)o.Add(b);a=b;da=db;}return o;
        }
        static Mesh Surface(Site s){
            int nx=Mathf.CeilToInt(Area.width/Grid)+1,nz=Mathf.CeilToInt(Area.height/Grid)+1;
            var grid=new V[nz,nx];for(int z=0;z<nz;z++)for(int x=0;x<nx;x++)grid[z,x]=new V(P(Area.x+x*Grid,Area.y+z*Grid),s);
            var vertices=new List<Vector3>();var uv=new List<Vector2>();var ix=new[]{new List<int>(),new List<int>()};var cache=new Dictionary<Vector2Int,int>();
            int Id(V v){
                var key=new Vector2Int(Mathf.RoundToInt(v.q.x*2000),Mathf.RoundToInt(v.q.y*2000));if(cache.TryGetValue(key,out var existing))return existing;
                int id=vertices.Count;var p=s.Pos(v.q);p.y=Mathf.Max(p.y,s.terrain.SampleHeight(p)+s.o.y+.022f);
                vertices.Add(p);uv.Add(v.q/10f);cache[key]=id;return id;
            }
            void Emit(List<V> poly,int sub){
                if(poly.Count<3)return;int v0=Id(poly[0]);for(int i=1;i<poly.Count-1;i++){int v1=Id(poly[i]),v2=Id(poly[i+1]);
                    if(v0==v1||v1==v2||v0==v2||Vector3.Cross(vertices[v1]-vertices[v0],vertices[v2]-vertices[v0]).y<.00001f)continue;
                    ix[sub].Add(v0);ix[sub].Add(v1);ix[sub].Add(v2);}
            }
            void Tri(V a,V b,V c){if(a.yard>0 && b.yard>0 && c.yard>0)return;var t=Clip(new List<V>{a,b,c},3);Emit(Clip(t,0),0);Emit(Clip(Clip(t,2),1),1);}
            for(int z=0;z<nz-1;z++)for(int x=0;x<nx-1;x++){var a=grid[z,x];var b=grid[z+1,x];var c=grid[z+1,x+1];var d=grid[z,x+1];Tri(a,b,c);Tri(a,c,d);}
            if(ix[0].Count/3<3000||ix[1].Count/3<500)throw new Exception("Incomplete district pavement mesh.");
            if(AssetDatabase.LoadMainAssetAtPath(MeshPath)!=null)throw new Exception("Unexpected existing FreeQuarter_Surface without district; not overwriting.");
            var mesh=new Mesh{name="FreeQuarter_Surface"};mesh.indexFormat=vertices.Count>65534?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.subMeshCount=2;mesh.SetTriangles(ix[0],0);mesh.SetTriangles(ix[1],1);mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();AssetDatabase.CreateAsset(mesh,MeshPath);return mesh;
        }
        static T Load<T>(string p) where T:UnityEngine.Object=>AssetDatabase.LoadAssetAtPath<T>(p)??throw new InvalidOperationException("Missing asset: "+p);
        static void Modifier(GameObject go,Type tp,int road){
            var comp=go.GetComponent(tp);if(!comp)comp=Undo.AddComponent(go,tp);else Undo.RecordObject(comp,"Set FreeQuarter Road area");
            tp.GetProperty("overrideArea").SetValue(comp,true);tp.GetProperty("area").SetValue(comp,road);
            if(!(bool)tp.GetProperty("overrideArea").GetValue(comp)||(int)tp.GetProperty("area").GetValue(comp)!=road)throw new Exception("Road NavMesh modifier not applied.");
            EditorUtility.SetDirty(comp);
        }
        // Correct only the three locally steep vertical curves. The routes stay in XZ:
        // the repaired surface, terrain roadbed and serialized AI centerline share the profile.
        class VerticalCurve{
            public Vector3[] p;public float[] a;public float len,h0,h1,m0,m1,bank0,bank1,hw;public Rect bounds;
            public VerticalCurve(RoadNetwork.Road r,int i0,int i1,float startBank,float endBank){
                p=r.points.Skip(i0).Take(i1-i0+1).ToArray();a=new float[p.Length];hw=r.halfWidth;
                for(int i=1;i<a.Length;i++)a[i]=a[i-1]+Vector2.Distance(XZ(p[i-1]),XZ(p[i]));len=a.Last();h0=p[0].y;h1=p.Last().y;
                m0=Mathf.Clamp((p[2].y-h0)/a[2],-.11f,.11f);m1=Mathf.Clamp((h1-p[p.Length-3].y)/(len-a[a.Length-3]),-.11f,.11f);
                bank0=startBank;bank1=endBank;bounds=Rect.MinMaxRect(p.Min(v=>v.x)-15,p.Min(v=>v.z)-15,p.Max(v=>v.x)+15,p.Max(v=>v.z)+15);
            }
            public bool Eval(Vector2 q,out float y,out float w,bool bed){
                y=0;w=0;if(!bounds.Contains(q))return false;float best=9999,st=0,lat=0;
                for(int i=1;i<p.Length;i++){
                    var b=XZ(p[i-1]);var dir=XZ(p[i])-b;float d=dir.magnitude;dir/=d;float u=Vector2.Dot(q-b,dir);
                    float v=Mathf.Clamp(u,0,d);var off=q-(b+dir*v);float dd=off.sqrMagnitude;
                    if(dd<best){best=dd;st=a[i-1]+v;lat=Vector2.Dot(off,new Vector2(dir.y,-dir.x));}
                }
                float range=Mathf.Sqrt(best);float side=bed?1-Ease(hw+3.8f,hw+7.0f,range):1-Ease(hw+1.25f,hw+3.0f,range);
                w=Ease(0,5,st)*Ease(0,5,len-st)*side;if(w<.00001f)return false;
                float t=st/len,t2=t*t,t3=t2*t;y=(2*t3-3*t2+1)*h0+(t3-2*t2+t)*len*m0+(-2*t3+3*t2)*h1+(t3-t2)*len*m1;
                y+=Mathf.Lerp(bank0,bank1,Ease(0,1,t))*lat;return true;
            }
        }
        public static string LastGradeRepairReport{get;private set;}
        [MenuItem("Tools/Chinazes/Repair Free Quarter vertical road curves")]
        public static void RepairGrades(){
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(Application.isPlaying||scene.path!=ScenePath)throw new Exception("Open SovietCity in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;var root=env.Find(RootPath);if(!root)throw new Exception("Apply district first.");
            var survey=root.Find("Survey");if(survey.Find("VerticalCurvesV1")){LastGradeRepairReport="Vertical road curves already repaired; nothing modified.";Debug.Log(LastGradeRepairReport);return;}
            var net=env.Find("RoadNetwork").GetComponent<RoadNetwork>();var s=net.Roads.Single(r=>r.name=="FreeQuarter_Service");var south=net.Roads.Single(r=>r.name=="FreeQuarter_SouthLink");
            var obj=root.Find("Carriageways/AsphaltAndShoulders");var col=obj.GetComponent<MeshCollider>();var mesh=col.sharedMesh;
            if(AssetDatabase.GetAssetPath(mesh)!=MeshPath||s.points.Length<50||south.points.Length<120)throw new Exception("Unexpected project profile; resurvey.");
            int Nearest(RoadNetwork.Road r,Vector2 q)=>Enumerable.Range(0,r.points.Length).OrderBy(i=>(XZ(r.points[i])-q).sqrMagnitude).First();
            float Bank(RoadNetwork.Road r,int i){
                var fw=XZ(r.points[Mathf.Min(r.points.Length-1,i+1)])-XZ(r.points[Mathf.Max(0,i-1)]);fw.Normalize();var rt=new Vector3(fw.y,0,-fw.x);
                if(col.Raycast(new Ray(r.points[i]+rt*3+Vector3.up*10,Vector3.down),out var a,20)&&col.Raycast(new Ray(r.points[i]-rt*3+Vector3.up*10,Vector3.down),out var b,20))
                    return Mathf.Clamp((a.point.y-b.point.y)/6,-.105f,.105f);return 0;
            }
            VerticalCurve Curve(RoadNetwork.Road r,int begin,int end)=>new VerticalCurve(r,begin,end,Bank(r,begin),Bank(r,end));
            var ramps=new[]{Curve(s,0,Nearest(s,P(329,1195))),Curve(s,Nearest(s,P(325.27f,1213.76f)),s.points.Length-1),
                Curve(south,Nearest(south,P(680,962)),Nearest(south,P(723.62f,940.40f)))};
            bool Target(Vector2 q,bool bed,out float dest,out float mix){
                dest=0;mix=0;foreach(var ramp in ramps)if(ramp.Eval(q,out float y,out float w,bed)&&w>mix){dest=y;mix=w;}return mix>0;
            }
            var terrain=Terrain.activeTerrains.Single(t=>t.gameObject.scene==scene);var td=terrain.terrainData;var o=terrain.transform.position;var size=td.size;
            // Do not change any building pivot, collider or footprint. Only change the
            // reserved service strip in B3; keep actual foundations, wherever authored.
            var protectedFootprints=new List<Bounds>();var architecture=root.Find("Architecture");if(architecture)foreach(var c in architecture.GetComponentsInChildren<Collider>()){
                if(!c.isTrigger&&c.enabled)protectedFootprints.Add(c.bounds);}
            bool Foundation(Vector2 q){foreach(var b in protectedFootprints)if(q.x>=b.min.x-.3f&&q.x<=b.max.x+.3f&&q.y>=b.min.z-.3f&&q.y<=b.max.z+.3f)return true;return false;}
            Undo.RegisterCompleteObjectUndo(td,"Repair local district roadbed");int nodes=0;float mEarth=0;
            foreach(var region in new[]{Rect.MinMaxRect(310,1172,380,1250),Rect.MinMaxRect(662,926,739,983)}){
                int n=td.heightmapResolution;var patch=Patch(region,o,size,n,n,true);var h=td.GetHeights(patch.x,patch.y,patch.width,patch.height);
                for(int z=0;z<patch.height;z++)for(int x=0;x<patch.width;x++){
                    var q=P(o.x+(patch.x+x)*size.x/(n-1),o.z+(patch.y+z)*size.z/(n-1));if(!Target(q,true,out var g,out var w)||Foundation(q))continue;
                    float old=h[z,x],v=Mathf.Lerp(old,(g-.20f-o.y)/size.y,w);h[z,x]=v;nodes++;mEarth=Mathf.Max(mEarth,Mathf.Abs(v-old)*size.y);
                }td.SetHeights(patch.x,patch.y,h);
            }terrain.Flush();EditorUtility.SetDirty(td);
            Undo.RegisterCompleteObjectUndo(mesh,"Correct district road grades");var verts=mesh.vertices;int vertsChanged=0;float maxY=0;
            for(int i=0;i<verts.Length;i++){
                var world=obj.TransformPoint(verts[i]);var p=XZ(world);if(!Target(p,false,out var g,out var w))continue;
                var prev=world.y;world.y=Mathf.Lerp(prev,g,w);
                if(Mathf.Abs(prev-world.y)>.0005f){maxY=Mathf.Max(maxY,Mathf.Abs(prev-world.y));verts[i]=obj.InverseTransformPoint(world);vertsChanged++;}
            }
            col.sharedMesh=null;mesh.vertices=verts;mesh.RecalculateBounds();mesh.RecalculateNormals();mesh.RecalculateTangents();col.sharedMesh=mesh;
            obj.GetComponent<MeshFilter>().sharedMesh=mesh;EditorUtility.SetDirty(mesh);Physics.SyncTransforms();
            int pts=0;float serviceMax=0,southMax=0;
            Undo.RecordObject(net,"Update local district driving centerlines");foreach(var r in net.Roads){
                if(!r.name.StartsWith("FreeQuarter_",StringComparison.Ordinal)||r.name=="FreeQuarter_ExistingG")continue;
                for(int i=0;i<r.points.Length;i++){
                    var p=r.points[i];if(Target(XZ(p),false,out var g,out var w)){
                        if(col.Raycast(new Ray(p+Vector3.up*10,Vector3.down),out var hit,22)){p.y=hit.point.y;r.points[i]=p;pts++;}
                    }if(i>0){var dp=p-r.points[i-1];float a=Mathf.Atan2(Mathf.Abs(dp.y),Mathf.Max(.001f,XZ(dp).magnitude))*Mathf.Rad2Deg;
                        if(r.name==s.name)serviceMax=Mathf.Max(serviceMax,a);if(r.name==south.name)southMax=Mathf.Max(southMax,a);}
                }}
            net.SetRoads(net.Roads);EditorUtility.SetDirty(net);var marker=Group("VerticalCurvesV1",survey);marker.position=s.points[0];
            Undo.RegisterCreatedObjectUndo(marker.gameObject,"Repair FreeQuarter grades");EditorSceneManager.MarkSceneDirty(scene);
            LastGradeRepairReport=$"Three local vertical curves: surface vertices {vertsChanged}, terrain nodes {nodes}, max mesh/bed change {maxY:F2}/{mEarth:F2}m, centerline points {pts}, physical centerline max service {serviceMax:F1}°, south {southMax:F1}°. Buildings and other roads unchanged; rebuild nav and rerun clearance QA.";
            Debug.Log(LastGradeRepairReport);
        }
        public static string LastTowerReport{get;private set;}
        [MenuItem("Tools/Chinazes/Grade Free Quarter utility tower pads")]
        public static void GradeTowerPads(){
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;var sv=env.Find(RootPath+"/Survey");if(!sv)throw new Exception("Apply the quarter terrain and roads first.");
            if(sv.Find("WaterTower")&&sv.Find("RadioTower")){LastTowerReport="Both tower pads already present; nothing modified.";Debug.Log(LastTowerReport);return;}
            var t=Terrain.activeTerrains.Single(x=>x.gameObject.scene==scene);var td=t.terrainData;var o=t.transform.position;var size=td.size;int n=td.heightmapResolution;
            var centers=new[]{P(228,1008),P(228,1296)};var names=new[]{"WaterTower","RadioTower"};var affected=0;float max=0;int removed=0;var touched=false;
            for(int i=0;i<centers.Length;i++){
                if(sv.Find(names[i]))continue;var center=centers[i];float y=t.SampleHeight(XYZ(center,0))+o.y;var flat=Rect.MinMaxRect(center.x-7.5f,center.y-7.5f,center.x+7.5f,center.y+7.5f);
                var rect=Rect.MinMaxRect(center.x-15,center.y-15,center.x+15,center.y+15);var p=Patch(rect,o,size,n,n,true);var h=td.GetHeights(p.x,p.y,p.width,p.height);
                float localMax=0;for(int z=0;z<p.height;z++)for(int x=0;x<p.width;x++){
                    var q=P(o.x+(p.x+x)*size.x/(n-1),o.z+(p.y+z)*size.z/(n-1));float d=RectDist(q,flat),w=1-Ease(1.5f,7.5f,d);if(w<=0)continue;
                    float a=h[z,x],v=Mathf.Lerp(a,(y-o.y)/size.y,w);localMax=Mathf.Max(localMax,Mathf.Abs(v-a)*size.y);h[z,x]=v;affected++;}
                if(localMax>3f)throw new Exception("Unexpected tower foundation grade; stopped at "+names[i]);max=Mathf.Max(max,localMax);
                if(!touched){Undo.RegisterCompleteObjectUndo(td,"FreeQuarter local tower pads");touched=true;}td.SetHeights(p.x,p.y,h);
                var old=td.treeInstances;var keep=old.Where(v=>RectDist(P(o.x+v.position.x*size.x,o.z+v.position.z*size.z),flat)>1.3f).ToArray();removed+=old.Length-keep.Length;if(keep.Length<old.Length)td.SetTreeInstances(keep,false);
                var dp=Patch(rect,o,size,td.detailWidth,td.detailHeight,false);if(dp.width>0&&dp.height>0)for(int l=0;l<td.detailPrototypes.Length;l++){var d=td.GetDetailLayer(dp.x,dp.y,dp.width,dp.height,l);bool dirty=false;for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++){
                    if(d[z,x]>0&&RectDist(P(o.x+(dp.x+x+.5f)*size.x/td.detailWidth,o.z+(dp.y+z+.5f)*size.z/td.detailHeight),flat)<1){d[z,x]=0;dirty=true;}}if(dirty)td.SetDetailLayer(dp.x,dp.y,l,d);}
                Mark(sv,names[i],center,y);}
            t.Flush();EditorUtility.SetDirty(td);EditorSceneManager.MarkSceneDirty(scene);
            LastTowerReport="Two utility foundations 15 x 15 m, with blended margins; "+affected+" height points, max change "+max.ToString("F2")+"m, trees removed "+removed+". Road network unchanged.";Debug.Log(LastTowerReport);
        }
        [MenuItem("Tools/Chinazes/Apply Free Quarter roads and terraces")]
        public static void Apply(){
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;var net=env.Find("RoadNetwork").GetComponent<RoadNetwork>();
            var old=env.Find(RootPath);
            if(old&&old.Find("Carriageways/AsphaltAndShoulders")&&net.Roads.Count(r=>r.name.StartsWith("FreeQuarter_",StringComparison.Ordinal))==6){LastReport="FreeQuarter already applied; nothing modified.";Debug.Log(LastReport);return;}
            if((old&&old.Find("Carriageways"))||net.Roads.Any(r=>r.name.StartsWith("FreeQuarter_",StringComparison.Ordinal))||AssetDatabase.LoadMainAssetAtPath(MeshPath)!=null)
                throw new InvalidOperationException("Incomplete FreeQuarter data; refusing to overwrite hand edits.");
            var source=GameObject.Find("SovietCityFreeDrive/RoadNetwork/Road_G/Pavement_00");if(source==null)throw new Exception("Missing existing Road_G/Pavement_00.");
            var asph=Load<Material>("Assets/Content/Roads/Materials/Road_AsphaltWorn.mat");var gravel=Load<Material>("Assets/Content/Roads/Materials/Road_Gravel.mat");
            var friction=Load<PhysicsMaterial>("Assets/Content/Roads/Physics/RoadAsphalt.physicMaterial");
            var mod=Type.GetType("Unity.AI.Navigation.NavMeshModifier, Unity.AI.Navigation");int road=NavMesh.GetAreaFromName("Road");
            if(mod==null||mod.GetProperty("overrideArea")==null||mod.GetProperty("area")==null||road<0)throw new Exception("Missing dedicated Road NavMesh area or package.");
            var site=new Site();site.Init(Terrain.activeTerrains.Single(t=>t.gameObject.scene==scene),net,source.GetComponent<MeshCollider>());
            GradeSite(site,out int nodes,out float cut,out float fill,out int trees,out int det);
            var mesh=Surface(site);var ex=env.Find("FreeDriveExpansion");if(!ex)ex=Group("FreeDriveExpansion",env);var root=old?old:Group("FreeQuarter",ex);
            var ct=Group("Carriageways",root);Undo.RegisterCreatedObjectUndo(ct.gameObject,"FreeQuarter roads");var obj=Group("AsphaltAndShoulders",ct).gameObject;
            obj.layer=source.layer;obj.isStatic=true;obj.AddComponent<MeshFilter>().sharedMesh=mesh;obj.AddComponent<MeshRenderer>().sharedMaterials=new[]{asph,gravel};
            var mc=obj.AddComponent<MeshCollider>();mc.sharedMesh=mesh;mc.sharedMaterial=friction;Modifier(obj,mod,road);Modifier(source,mod,road);
            var sv=Group("Survey",root);Undo.RegisterCreatedObjectUndo(sv.gameObject,"FreeQuarter survey");
            foreach(var l in site.lots)Mark(sv,l.name,l.box.center,l.y);Mark(sv,"SouthGate",SG,site.Grade(SG));Mark(sv,"NorthGate",NG,site.Grade(NG));
            Mark(sv,"OldRoadG",site.north,site.Grade(site.north));Mark(sv,"OldRoad1",site.south,site.Grade(site.south));Mark(sv,"OldRoad2",XZ(site.bridge.Last()),site.bridge.Last().y);
            var all=new List<RoadNetwork.Road>(net.Roads);var summary=new List<string>();
            foreach(var r in site.routes){var pts=r.line.Select(site.Pos).ToArray();float len=0,grade=0;
                for(int i=1;i<pts.Length;i++){var delta=pts[i]-pts[i-1];float dxz=XZ(delta).magnitude;len+=dxz;if(dxz>.1f)grade=Mathf.Max(grade,Mathf.Atan2(Mathf.Abs(delta.y),dxz)*Mathf.Rad2Deg);}
                all.Add(new RoadNetwork.Road{name=r.name,halfWidth=r.half,points=pts});summary.Add(r.name.Replace("FreeQuarter_","")+"="+len.ToString("F0")+"m/"+(2*r.half).ToString("F1")+"m/maxPitch"+grade.ToString("F1"));}
            all.Add(new RoadNetwork.Road{name="FreeQuarter_ExistingG",halfWidth=Mathf.Min(4.0f,site.northHalf-.6f),points=site.bridge});
            Undo.RecordObject(net,"Connect FreeQuarter roads");net.SetRoads(all.ToArray());EditorUtility.SetDirty(net);EditorSceneManager.MarkSceneDirty(scene);Physics.SyncTransforms();
            LastReport="FreeQuarter: "+string.Join("; ",summary)+". "+nodes+" terrain nodes; max cut/fill "+cut.ToString("F2")+"/"+fill.ToString("F2")+"m; removed "+trees+" trees/"+det+" detail-layer cells. Six building terraces + two gate guards. Existing-G "+site.bridge.Length+" surveyed points, modifiers Road="+road+"; mesh "+mesh.vertexCount+" vertices. Not saved or baked.";
            Debug.Log(LastReport);
        }
    }
}
