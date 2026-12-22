using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RacingProject.Enemy;

namespace RacingProject.Editor
{
    // One authored addition to SovietCity; call explicitly in Edit Mode. Never clones a
    // scene or the TerrainData, never regenerates the source highway/rails or saves a scene.
    public static class FreightStationPass
    {
        public const string MainName = "FreightStation_Main", ServiceName = "FreightStation_Service";
        const string ScenePath = "Assets/Scenes/SovietCity.unity", MeshPath = "Assets/Content/Roads/Meshes/FreightStation_Surface.asset";
        const string Industrial = "Assets/Content/FryazinoGate/Industrial/Prefabs/FG_Industrial_", Station = "Assets/SovietCityFreeDrive/Landmarks/Prefabs/Station", Cargo = "Assets/Prefabs/LevelProps/";
        static readonly Rect Area = Rect.MinMaxRect(956,1613,1236,1802);
        // Survey from this scene's terrain (world metres). Fixed control heights make a
        // repeated bake independent of previous cuts/fills. Between samples: bilinear.
        static readonly float[,] Elev = {
            {25.5f,25.1f,25.5f,27.2f,28.9f,30.7f,32.4f},
            {26.0f,27.9f,28.3f,29.0f,29.8f,31.6f,33.2f},
            {31.1f,30.9f,30.7f,30.8f,31.3f,32.2f,33.5f},
            {34.8f,34.4f,33.8f,33.1f,32.8f,33.1f,33.9f},
            {36.0f,35.6f,35.0f,34.0f,33.3f,33.2f,33.5f}
        };
        struct Placement
        {
            public string name, path; public Vector2 p; public float yaw; public Vector2 half; public int solid;
            public Placement(string n,string src,float x,float z,float a,float hx,float hz,int c=0)
            {name=n; path=src+".prefab"; p=new Vector2(x,z); yaw=a; half=new Vector2(hx,hz); solid=c;}
            public float Dist(Vector2 q)
            {
                float a=yaw*Mathf.Deg2Rad, c=Mathf.Cos(a),s=Mathf.Sin(a); Vector2 v=q-p;
                float dx=Mathf.Abs(c*v.x-s*v.y)-half.x,dz=Mathf.Abs(s*v.x+c*v.y)-half.y;
                return new Vector2(Mathf.Max(0,dx),Mathf.Max(0,dz)).magnitude+Mathf.Min(Mathf.Max(dx,dz),0);
            }
        }
        // solid: 1 closed shell, 2 four separate loading canopy columns, 3 weigh booth.
        static Placement[] Pieces() => new[]{
            new Placement("Dispatch_StationDepot",Station+"Depot",1080,1768,-7.5f,9.3f,4.6f),
            new Placement("Freight_PlatformCanopy",Station+"Canopy",1122,1774,-7.5f,11.8f,4.1f),
            new Placement("SortingHall",Industrial+"WorksHall",1056,1705,-16,13.8f,8.0f,1),
            new Placement("TransferWarehouse",Industrial+"Warehouse",1100,1748.0f,-7,9.1f,5.1f,1),
            new Placement("EastWarehouse",Industrial+"Warehouse",1156,1725,173,9.1f,5.1f,1),
            new Placement("OpenLoadingBay",Industrial+"LoadingBay",1109,1719,-7,7.6f,5.2f,2),
            new Placement("FreightWeighbridge",Industrial+"WeighStation",1031,1678,24,5.0f,3.8f,3),
            new Placement("PowerBooth","Assets/Content/SmallEnvironment/Transformer_substation_booth/Prefabs/Transformer_substation_booth",1175,1778,-7,3.3f,3.3f),
            new Placement("BlueFreightContainer",Cargo+"Container_Blue",1133,1718,-7,7,7,1),
            new Placement("OxideFreightContainer",Cargo+"Container_Rust",1175,1725,83,7,7,1)
        };
        static Vector2 P(float x,float z)=>new Vector2(x,z);
        static Vector2 XZ(Vector3 p)=>P(p.x,p.z);
        static float Ease(float a,float b,float x)=>Mathf.SmoothStep(0,1,Mathf.InverseLerp(a,b,x));
        static float Baseline(Vector2 q)
        {
            float x=Mathf.Clamp((q.x-980)/40,0,6),z=Mathf.Clamp((q.y-1640)/40,0,4);
            int i=Mathf.Min(5,(int)x),j=Mathf.Min(3,(int)z);
            return Mathf.Lerp(Mathf.Lerp(Elev[j,i],Elev[j,i+1],x-i),Mathf.Lerp(Elev[j+1,i],Elev[j+1,i+1],x-i),z-j);
        }
        static List<Vector2> Spline(params Vector2[] knots)
        {
            var a=new List<Vector2>(); a.Add(knots[0]);
            for(int i=0;i<knots.Length-1;i++){
                var p0=knots[Mathf.Max(0,i-1)];var p1=knots[i];var p2=knots[i+1];var p3=knots[Mathf.Min(knots.Length-1,i+2)];
                int steps=Mathf.CeilToInt((p2-p1).magnitude/2f);
                for(int j=1;j<=steps;j++){float t=(float)j/steps,t2=t*t,t3=t2*t;
                    a.Add(.5f*((2*p1)+(-p0+p2)*t+(2*p0-5*p1+4*p2-p3)*t2+(-p0+3*p1-3*p2+p3)*t3));}
            }return a;
        }
        class Site
        {
            public bool loadingApron; public Terrain terrain; public TerrainData td; public Vector3 o; public Vector3[] highway;
            public List<Vector2> main,service; public Placement[] pieces=Pieces(); public float half;
            // Each construction or foliage sample only inspects the segments in that 16 m cell.
            struct Segment{public Vector2 a,ab;public float inv,w;public Segment(Vector2 x,Vector2 y,float hw){a=x;ab=y-x;inv=1f/Mathf.Max(.00001f,ab.sqrMagnitude);w=hw;}}
            readonly Dictionary<Vector2Int,List<Segment>> cells=new Dictionary<Vector2Int,List<Segment>>();
            static Vector2Int Cell(Vector2 q)=>new Vector2Int(Mathf.FloorToInt(q.x/16),Mathf.FloorToInt(q.y/16));
            void Index(List<Vector2> l,float w){for(int i=1;i<l.Count;i++){
                var a=l[i-1];var b=l[i];var low=Cell(Vector2.Min(a,b)-Vector2.one*(w+18));var high=Cell(Vector2.Max(a,b)+Vector2.one*(w+18));var s=new Segment(a,b,w);
                for(int x=low.x;x<=high.x;x++)for(int z=low.y;z<=high.y;z++){var k=new Vector2Int(x,z);if(!cells.TryGetValue(k,out var v))cells[k]=v=new List<Segment>();v.Add(s);}}}
            public void Init(Terrain t,RoadNetwork.Road r){
                terrain=t;td=t.terrainData;o=t.transform.position;half=r.halfWidth;
                highway=r.points.Where(p=>p.x>920&&p.x<1260&&p.z>1570&&p.z<1730).OrderBy(p=>p.x).ToArray();
                if(highway.Length<75||half<8||Mathf.Abs(o.y)>.1f)throw new Exception("Unexpected Road2/topography; survey required.");
                var a=XZ(highway.OrderBy(p=>Mathf.Abs(p.x-985)).First());var b=XZ(highway.OrderBy(p=>Mathf.Abs(p.x-1210)).First());
                if(Mathf.Abs(a.y-1640)>3||Mathf.Abs(b.y-1675)>3)throw new Exception("Road2 junctions no longer match the layout.");
                var w=P(1030,1710);var e=P(1192,1734);
                main=Spline(a,P(1001,1663),P(1014,1692),w,P(1049,1723),P(1080,1734),P(1120,1739),P(1160,1745),P(1180,1744),e,P(1198,1716),P(1202,1692),b);
                service=Spline(w,P(1035,1729),P(1044,1746),P(1060,1754),P(1110,1760),P(1150,1765),P(1170,1765),P(1186,1756),e);
                Index(main,5.5f);Index(service,4.5f);
            }
            public float Road(Vector2 q){
                float best=999;if(cells.TryGetValue(Cell(q),out var list))foreach(var s in list){var v=q-s.a;float t=Mathf.Clamp01(Vector2.Dot(v,s.ab)*s.inv);best=Mathf.Min(best,(v-s.ab*t).magnitude-s.w);}return best;
            }
            // Nearest source Road2 section in XZ; use its own cross-road elevation at the mouths.
            public void Highway(Vector2 q,out float d,out float y){
                int lo=0,hi=highway.Length-1;while(lo+1<hi){int m=(lo+hi)>>1;if(highway[m].x<q.x)lo=m;else hi=m;}
                d=float.PositiveInfinity;y=0;
                for(int i=Mathf.Max(1,lo-17);i<=Mathf.Min(highway.Length-1,hi+17);i++){
                    var a=highway[i-1];var b=highway[i];var v=XZ(b)-XZ(a);float t=Mathf.Clamp01(Vector2.Dot(q-XZ(a),v)/v.sqrMagnitude);
                    float k=(q-(XZ(a)+v*t)).sqrMagnitude;if(k<d){d=k;y=Mathf.Lerp(a.y,b.y,t);}
                }d=Mathf.Sqrt(d);
            }
            public float Pad(Vector2 p){float d=999;foreach(var s in pieces)d=Mathf.Min(d,s.Dist(p));return d;}
            public float Grade(Vector2 q){
                float y=Baseline(q);float bp=999;Placement near=default;
                foreach(var s in pieces){float k=s.Dist(q);if(k<bp){bp=k;near=s;}}
                y=Mathf.Lerp(Baseline(near.p),y,Ease(1.0f,7,bp));
                if(q.y<1703){Highway(q,out var d,out var hy);y=Mathf.Lerp(hy,y,Ease(half+1,half+16,d));}return y;
            }
            public float RailDistance(Vector2 q)=>Mathf.Abs((q.y-1752f)-(.13f/.99f)*(q.x-856f))*.9915f;
            public float Mask(Vector2 q,float rd,float pd,float hd){
                float local=1-Ease(3.0f,10f,Mathf.Min(rd,pd));
                return local*Ease(7.5f,13.5f,RailDistance(q))*Ease(half+.2f,half+6,hd);
            }
            public bool Clear(Vector2 q){if(!Area.Contains(q)||RailDistance(q)<8)return false;return Mathf.Min(Road(q)-2,Pad(q)-1)<0;}
            public Vector3 World(Vector2 q)=>new Vector3(q.x,Grade(q)+.025f,q.y);
        }
        static Transform Group(string name,Transform parent){var go=new GameObject(name);go.transform.SetParent(parent,false);go.transform.position=Vector3.zero;return go.transform;}
        static RectInt Patch(Rect world,Vector3 o,Vector3 size,int nx,int nz,bool vertices)
        {
            int dx=vertices?nx-1:nx,dz=vertices?nz-1:nz;
            int x0=Mathf.Clamp(Mathf.FloorToInt((world.xMin-o.x)/size.x*dx)-1,0,nx),z0=Mathf.Clamp(Mathf.FloorToInt((world.yMin-o.z)/size.z*dz)-1,0,nz);
            int x1=Mathf.Clamp(Mathf.CeilToInt((world.xMax-o.x)/size.x*dx)+2,0,nx),z1=Mathf.Clamp(Mathf.CeilToInt((world.yMax-o.z)/size.z*dz)+2,0,nz);
            return new RectInt(x0,z0,x1-x0,z1-z0);
        }
        static int GradeTerrain(Site site,out int treesRemoved,out float largest)
        {
            var td=site.td;var o=site.o;var size=td.size;int n=td.heightmapResolution;var p=Patch(Area,o,size,n,n,true);
            var h=td.GetHeights(p.x,p.y,p.width,p.height);int affected=0;largest=0;
            for(int z=0;z<p.height;z++)for(int x=0;x<p.width;x++){
                var q=P(o.x+(p.x+x)*size.x/(n-1),o.z+(p.y+z)*size.z/(n-1));float rd=site.Road(q),pd=site.Pad(q);
                if(Mathf.Min(rd,pd)>10)continue; site.Highway(q,out var hd,out _);float w=site.Mask(q,rd,pd,hd);if(w<=0)continue;
                // Credit 10 cm of wearing course in the solid terrain under the road mesh. Surroundings feather out, rather than a hard vertical lip.
                float cushion=.10f*(1-Ease(1,4,rd));
                float dst=(site.Grade(q)-cushion-o.y)/size.y,old=h[z,x],v=Mathf.Lerp(old,dst,w);
                largest=Mathf.Max(largest,Mathf.Abs(v-old)*size.y);h[z,x]=v;affected++;
            }
            if(largest>4.5f)throw new Exception("Unexpected >4.5m earthwork; survey changed. Nothing applied.");
            Undo.RegisterCompleteObjectUndo(td,"FreightStation local terrain");td.SetHeights(p.x,p.y,h);
            var original=td.treeInstances;var kept=original.Where(t=>!site.Clear(P(o.x+t.position.x*size.x,o.z+t.position.z*size.z))).ToArray();
            treesRemoved=original.Length-kept.Length;if(treesRemoved>0)td.SetTreeInstances(kept,false);
            var dp=Patch(Area,o,size,td.detailWidth,td.detailHeight,false);
            if(dp.width>0&&dp.height>0){
                bool[,] clear=new bool[dp.height,dp.width];for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++)
                clear[z,x]=site.Clear(P(o.x+(dp.x+x+.5f)*size.x/td.detailWidth,o.z+(dp.y+z+.5f)*size.z/td.detailHeight));
                for(int layer=0;layer<td.detailPrototypes.Length;layer++){var a=td.GetDetailLayer(dp.x,dp.y,dp.width,dp.height,layer);bool dirty=false;
                    for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++)if(clear[z,x]&&a[z,x]>0){a[z,x]=0;dirty=true;}if(dirty)td.SetDetailLayer(dp.x,dp.y,layer,a);}
            }
            site.terrain.Flush();EditorUtility.SetDirty(td);return affected;
        }
        struct V
        {
            public Vector2 q; public float road, yard, mouth;
            public V(Vector2 pt,Site s){q=pt;road=s.Road(pt);yard=Mathf.Min(road-1.6f,s.Pad(pt)-2.5f);if(s.loadingApron)yard=Mathf.Min(yard,ApronDist(pt));s.Highway(pt,out var d,out _);mouth=s.half-2.3f-d;}
            public static V Mix(V a,V b,float t)=>new V{q=Vector2.Lerp(a.q,b.q,t),road=Mathf.Lerp(a.road,b.road,t),yard=Mathf.Lerp(a.yard,b.yard,t),mouth=Mathf.Lerp(a.mouth,b.mouth,t)};
            public float Side(int side)=>side==0?road:side==1?-road:side==2?yard:mouth;
        }
        // Clip each triangle at the signed-distance isolines. Both branches share a
        // single road surface: no overlapping ribbon colliders / z-fighting at the forks.
        static List<V> Clip(List<V> v,int side)
        {
            var outp=new List<V>(6);if(v.Count==0)return outp;
            var a=v[v.Count-1];float da=a.Side(side);
            foreach(var b in v){float db=b.Side(side);if((da<=0)!=(db<=0))outp.Add(V.Mix(a,b,da/(da-db)));if(db<=0)outp.Add(b);a=b;da=db;}return outp;
        }
        static Mesh Surface(Site site)
        {
            const float step=2; int nx=Mathf.CeilToInt(Area.width/step)+1,nz=Mathf.CeilToInt(Area.height/step)+1;
            var grid=new V[nz,nx];for(int z=0;z<nz;z++)for(int x=0;x<nx;x++)grid[z,x]=new V(P(Area.x+x*step,Area.y+z*step),site);
            var vertices=new List<Vector3>();var uv=new List<Vector2>();var ix=new[]{new List<int>(),new List<int>()};var cache=new Dictionary<Vector2Int,int>();
            int Id(V v){
                var key=new Vector2Int(Mathf.RoundToInt(v.q.x*2000),Mathf.RoundToInt(v.q.y*2000));if(cache.TryGetValue(key,out var existing))return existing;
                int id=vertices.Count;var p=site.World(v.q);
                // Terrain raster is ~3.9m, pavement tessellation 2m. Let actual sampled
                // ground win at the verge and where the original road shoulder meets it.
                p.y=Mathf.Max(p.y,site.terrain.SampleHeight(p)+site.o.y+.018f);
                vertices.Add(p);uv.Add(v.q/10f);cache[key]=id;return id;
            }
            void Emit(List<V> poly,int sub){
                if(poly.Count<3)return;int v0=Id(poly[0]);for(int i=1;i<poly.Count-1;i++){
                    int v1=Id(poly[i]),v2=Id(poly[i+1]);if(v0==v1||v1==v2||v0==v2)continue;
                    if(Vector3.Cross(vertices[v1]-vertices[v0],vertices[v2]-vertices[v0]).y<.00001f)continue;
                    ix[sub].Add(v0);ix[sub].Add(v1);ix[sub].Add(v2);
                }
            }
            void Tri(V a,V b,V c){
                if(a.yard>0 && b.yard>0 && c.yard>0)return;
                var cell=Clip(new List<V>{a,b,c},3);
                Emit(Clip(cell,0),0); Emit(Clip(Clip(cell,2),1),1);
            }
            for(int z=0;z<nz-1;z++)for(int x=0;x<nx-1;x++){var a=grid[z,x];var b=grid[z+1,x];var c=grid[z+1,x+1];var d=grid[z,x+1];Tri(a,b,c);Tri(a,c,d);}
            if(ix[0].Count/3<500||ix[1].Count/3<200)throw new Exception("Incomplete freight pavements.");
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);bool create=mesh==null;
            if(create)mesh=new Mesh();else mesh.Clear();mesh.name="FreightStation_Surface";
            mesh.indexFormat=vertices.Count>65534?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);mesh.SetUVs(0,uv);mesh.subMeshCount=2;
            mesh.SetTriangles(ix[0],0);mesh.SetTriangles(ix[1],1);mesh.RecalculateNormals();mesh.RecalculateTangents();mesh.RecalculateBounds();
            if(create)AssetDatabase.CreateAsset(mesh,MeshPath);else EditorUtility.SetDirty(mesh);
            return mesh;
        }
        static Bounds Geometry(Transform root)
        {
            Bounds b=default;bool used=false;
            foreach(var mf in root.GetComponentsInChildren<MeshFilter>(true)){if(!mf.sharedMesh)continue;var src=mf.sharedMesh.bounds;var m=root.worldToLocalMatrix*mf.transform.localToWorldMatrix;
                foreach(float x in new[]{src.min.x,src.max.x})foreach(float y in new[]{src.min.y,src.max.y})foreach(float z in new[]{src.min.z,src.max.z}){
                    var v=m.MultiplyPoint3x4(new Vector3(x,y,z));if(!used){b=new Bounds(v,Vector3.zero);used=true;}else b.Encapsulate(v);}
            }if(!used)throw new Exception("No render geometry on "+root.name);return b;
        }
        static void Box(GameObject o,Vector3 center,Vector3 size){var c=o.AddComponent<BoxCollider>();c.center=center;c.size=size;}
        static void Place(Site s,Transform parent,Placement item,GameObject prefab)
        {
            var go=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);go.name=item.name;var t=go.transform;
            t.rotation=Quaternion.Euler(0,item.yaw,0);
            var b=Geometry(t);var v=s.World(item.p);v.y=Mathf.Max(v.y,s.terrain.SampleHeight(v)+s.o.y+.025f)-b.min.y*t.lossyScale.y;t.position=v;
            if(!go.GetComponentsInChildren<Collider>(true).Any(c=>c.enabled&&!c.isTrigger)){
                if(item.solid==1){var size=b.size;size.x*=.95f;size.z*=.94f;Box(go,b.center,size);}
                else if(item.solid==2)foreach(float x in new[]{-6.89f,6.89f})foreach(float z in new[]{-4.92f,4.15f})
                    Box(go,new Vector3(x,2.455f,z),new Vector3(.38f,4.91f,.38f));
                else if(item.solid==3)Box(go,new Vector3(-2.83f,1.52f,0),new Vector3(3.96f,3.04f,6.08f));
            }
            if(item.solid!=0||go.GetComponentsInChildren<Collider>(true).Length>0){
                foreach(var c in go.GetComponentsInChildren<Collider>(true))if(!c.isTrigger)c.gameObject.isStatic=true;
            }
        }
        static T Load<T>(string path) where T:UnityEngine.Object => AssetDatabase.LoadAssetAtPath<T>(path)??throw new InvalidOperationException("Missing asset "+path);
        // A rounded apron from the actual loading pad to the south edge of Main. It is
        // merged into the existing mesh's gravel submesh, not laid over the asphalt.
        static readonly Placement ApronBlock=new Placement("LoadingApron","",1109,1728.2f,-7,9,8.0f);
        static float ApronDist(Vector2 q)=>ApronBlock.Dist(q)-1.4f;
        public static string LastApronReport {get; private set;}
        [MenuItem("Tools/Chinazes/Connect loading apron to freight lane")]
        public static void ConnectLoadingApron()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;
            var root=env.Find("FreeDriveExpansion/FreightStation");if(!root)throw new InvalidOperationException("Apply the freight station first.");
            var marker=root.Find("Carriageways/LoadingApronLimits");
            if(marker){LastApronReport="Loading apron already connected; nothing modified.";Debug.Log(LastApronReport);return;}
            var surface=root.Find("Carriageways/AsphaltAndAprons").GetComponent<MeshCollider>();
            if(!surface.sharedMesh||AssetDatabase.GetAssetPath(surface.sharedMesh)!=MeshPath)throw new InvalidOperationException("Unexpected source pavement; refusing to replace.");
            var terrain=Terrain.activeTerrains.Single(t=>t.gameObject.scene==scene);var td=terrain.terrainData;var o=terrain.transform.position;var size=td.size;
            var net=env.Find("RoadNetwork").GetComponent<RoadNetwork>();var s=new Site();s.Init(terrain,net.Roads.Single(r=>r.name=="Road2#0"));s.loadingApron=true;
            var bay=s.pieces.Single(k=>k.name=="OpenLoadingBay");
            var rect=Rect.MinMaxRect(1089,1707,1129,1747);int n=td.heightmapResolution;var p=Patch(rect,o,size,n,n,true);
            var heights=td.GetHeights(p.x,p.y,p.width,p.height);int affected=0;float highest=0;
            for(int z=0;z<p.height;z++)for(int x=0;x<p.width;x++){
                var q=P(o.x+(p.x+x)*size.x/(n-1),o.z+(p.y+z)*size.z/(n-1));float d=ApronDist(q);
                // Don't disturb established road lanes or already seated building footings.
                if(d>4||s.Road(q)<.1f||bay.Dist(q)<.4f)continue;
                float dst=(s.Grade(q)-.065f-o.y)/size.y,old=heights[z,x];float v=Mathf.Lerp(old,dst,1-Ease(.5f,4,d));
                highest=Mathf.Max(highest,Mathf.Abs(v-old)*size.y); heights[z,x]=v;affected++;
            }
            if(highest>1.3f)throw new InvalidOperationException("Unexpected terrain discontinuity under loading apron; nothing modified.");
            bool Clear(Vector2 q)=>rect.Contains(q)&&(ApronDist(q)<1.9f||bay.Dist(q)<3.2f);
            var oldTrees=td.treeInstances;var trees=oldTrees.Where(tr=>!Clear(P(o.x+tr.position.x*size.x,o.z+tr.position.z*size.z))).ToArray();
            int removed=oldTrees.Length-trees.Length;if(removed>12)throw new InvalidOperationException("Unexpected tree count in loading apron.");
            Undo.RegisterCompleteObjectUndo(td,"Connect freight loading apron");td.SetHeights(p.x,p.y,heights);if(removed>0)td.SetTreeInstances(trees,false);
            var dp=Patch(rect,o,size,td.detailWidth,td.detailHeight,false);int cells=0;
            if(dp.width>0&&dp.height>0)for(int l=0;l<td.detailPrototypes.Length;l++){var d=td.GetDetailLayer(dp.x,dp.y,dp.width,dp.height,l);bool dirty=false;
                for(int z=0;z<dp.height;z++)for(int x=0;x<dp.width;x++)if(d[z,x]>0&&Clear(P(o.x+(dp.x+x+.5f)*size.x/td.detailWidth,o.z+(dp.y+z+.5f)*size.z/td.detailHeight))){d[z,x]=0;dirty=true;cells++;}
                if(dirty)td.SetDetailLayer(dp.x,dp.y,l,d);
            }
            terrain.Flush();EditorUtility.SetDirty(td);
            var original=surface.sharedMesh;int before=original.vertexCount;Undo.RegisterCompleteObjectUndo(original,"Update freight gravel mesh");surface.sharedMesh=null;
            var pavement=Surface(s);surface.sharedMesh=pavement;surface.GetComponent<MeshFilter>().sharedMesh=pavement;
            var anchor=Group("LoadingApronLimits",root.Find("Carriageways"));anchor.position=s.World(ApronBlock.p);anchor.rotation=Quaternion.Euler(0,ApronBlock.yaw,0);
            Undo.RegisterCreatedObjectUndo(anchor.gameObject,"Loading apron");EditorSceneManager.MarkSceneDirty(scene);Physics.SyncTransforms();
            int hits=0;for(int z=1719;z<=1738;z++)for(int x=1105;x<=1113;x+=4){
                var ray=new Ray(new Vector3(x,s.Grade(P(x,z))+4,z),Vector3.down);if(surface.Raycast(ray,out _,8))hits++;}
            LastApronReport=$"Loading apron: 20.8m x 18.8m rounded gravel lane-to-loading-pad connection, {hits}/60 pavement rays; {pavement.vertexCount-before:+0;-0;0} mesh vertices (no new mesh/collider), {affected} height samples, max cut/fill {highest:F2}m, {removed} trees/{cells} detail-layer cells removed.";
            Debug.Log(LastApronReport);
        }
        public static string LastPolishReport {get; private set;}
        [MenuItem("Tools/Chinazes/Polish freight station wayfinding")]
        public static void Polish()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;
            var root=env.Find("FreeDriveExpansion/FreightStation");
            if(!root || !root.Find("FreightBuildings/Dispatch_StationDepot"))throw new InvalidOperationException("Apply the freight station first.");
            var done=root.Find("FreightWayfinding");
            if(done){
                if(!done.Find("WestApproach_Sign")||!done.Find("EastApproach_Sign"))throw new InvalidOperationException("Incomplete freight wayfinding; inspect the edited group.");
                LastPolishReport="Both freight approach signs and two visibility windows have already been applied; nothing modified.";Debug.Log(LastPolishReport);return;
            }
            // The authored atlas reads "ПРИВОКЗАЛЬНАЯ ПЕТЛЯ / МЕСТНЫЙ ПРОЕЗД"
            // on this tile; unlike the passenger-station sign it promises no settlement/platform.
            var sign=Load<GameObject>("Assets/Content/SovietFreeDrive/Wayfinding/Prefabs/FD_WF_Route_D.prefab");
            var terrain=Terrain.activeTerrains.Single(t=>t.gameObject.scene==scene);var td=terrain.terrainData;var o=terrain.transform.position;var size=td.size;
            var net=env.Find("RoadNetwork").GetComponent<RoadNetwork>();var s=new Site();s.Init(terrain,net.Roads.Single(r=>r.name=="Road2#0"));
            var signs=new Vector2[2]; var faces=new Vector2[2];
            for(int i=0;i<2;i++){
                var mouth=i==0?s.main[0]:s.main.Last();var basePt=i==0?s.main[10]:s.main[s.main.Count-11];var dir=(basePt-mouth).normalized;
                signs[i]=basePt+new Vector2(dir.y,-dir.x)*9.1f; faces[i]=mouth-signs[i];
                s.Highway(signs[i],out var dh,out _);
                if(dh<s.half+2.1f||s.Road(signs[i])<2.0f)throw new InvalidOperationException("Freight sign does not clear both driving envelopes.");
            }
            // Narrow, tapering sightlines from actual bends: west fork -> loading gantry,
            // service loop -> dispatch roof. Never touch the outside forest or rail corridor.
            bool Window(Vector2 q,Vector2 a,Vector2 b){
                var ab=b-a;float u=Vector2.Dot(q-a,ab)/ab.sqrMagnitude;if(u<0||u>1)return false;
                return (q-(a+ab*u)).sqrMagnitude<Mathf.Pow(Mathf.Lerp(2.6f,4.4f,u),2);
            }
            bool Clear(Vector2 q){
                if(!Area.Contains(q)||s.RailDistance(q)<10)return false;
                return (q-signs[0]).sqrMagnitude<5.3f||(q-signs[1]).sqrMagnitude<5.3f||
                   Window(q,P(1046,1722),P(1109,1719))||Window(q,P(1138,1764),P(1080,1768));
            }
            var old=td.treeInstances;
            var keep=old.Where(v=>!Clear(P(o.x+v.position.x*size.x,o.z+v.position.z*size.z))).ToArray();
            int removed=old.Length-keep.Length;if(removed>24)throw new InvalidOperationException("Unexpected tree density inside freight windows; no trees removed.");
            Undo.RegisterCompleteObjectUndo(td,"FreightStation sightlines");if(removed>0)td.SetTreeInstances(keep,false);
            var p=Patch(Area,o,size,td.detailWidth,td.detailHeight,false);int cells=0,stems=0;
            if(p.width>0&&p.height>0){
                bool[,] mask=new bool[p.height,p.width];for(int z=0;z<p.height;z++)for(int x=0;x<p.width;x++)
                mask[z,x]=Clear(P(o.x+(p.x+x+.5f)*size.x/td.detailWidth,o.z+(p.y+z+.5f)*size.z/td.detailHeight));
                for(int l=0;l<td.detailPrototypes.Length;l++){var d=td.GetDetailLayer(p.x,p.y,p.width,p.height,l);bool dirty=false;
                    for(int z=0;z<p.height;z++)for(int x=0;x<p.width;x++)if(mask[z,x]&&d[z,x]>0){cells++;stems+=d[z,x];d[z,x]=0;dirty=true;}
                    if(dirty)td.SetDetailLayer(p.x,p.y,l,d);}
            }
            var group=Group("FreightWayfinding",root);Undo.RegisterCreatedObjectUndo(group.gameObject,"Freight station signs");
            for(int i=0;i<2;i++){
                var go=(GameObject)PrefabUtility.InstantiatePrefab(sign,group);var t=go.transform;go.name=(i==0?"West":"East")+"Approach_Sign";
                var pt=signs[i];var ground=new Vector3(pt.x,0,pt.y);
                // Face +local Z (the real sign face sits at +0.116 m), not the metal back.
                t.rotation=Quaternion.LookRotation(new Vector3(faces[i].x,0,faces[i].y),Vector3.up);
                float y=Mathf.Min(terrain.SampleHeight(ground-t.right*1.03f),terrain.SampleHeight(ground+t.right*1.03f))+o.y-.018f;
                t.position=new Vector3(pt.x,y,pt.y);
                if(!go.GetComponentsInChildren<Collider>(true).Any(c=>c.enabled&&!c.isTrigger)){
                    foreach(float sx in new[]{-1.03f,1.03f})Box(go,new Vector3(sx,.84f,0),new Vector3(.16f,1.68f,.16f));
                    Box(go,new Vector3(0,2.61f,0),new Vector3(3.12f,2.07f,.18f));
                }
            }
            terrain.Flush();EditorUtility.SetDirty(td);EditorSceneManager.MarkSceneDirty(scene);Physics.SyncTransforms();
            LastPolishReport=$"FreightStation polish: 2 approach signs, 2 tapered view windows (63 m and 58 m; 5.2–8.8 m wide), {removed} tree instances and {cells} occupied detail-layer cells ({stems} density units) removed, no height changes.";
            Debug.Log(LastPolishReport);
        }
        public static string LastReport{get;private set;}
        [MenuItem("Tools/Chinazes/Apply freight station expansion")]
        public static void Apply()
        {
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open "+ScenePath+" in Edit Mode.");
            var env=scene.GetRootGameObjects().Single(x=>x.name=="Environment").transform;
            var net=env.Find("RoadNetwork").GetComponent<RoadNetwork>();
            var existing=env.Find("FreeDriveExpansion/FreightStation");
            if(existing){
                if(!existing.Find("Carriageways/AsphaltAndAprons")||!existing.Find("FreightBuildings/Dispatch_StationDepot")||
                   !net.Roads.Any(r=>r.name==MainName)||!net.Roads.Any(r=>r.name==ServiceName))throw new InvalidOperationException("FreightStation exists but is incomplete; refusing to overwrite hand edits.");
                LastReport="FreightStation already applied; nothing modified.";Debug.Log(LastReport);return;
            }
            if(net.Roads.Any(r=>r.name==MainName||r.name==ServiceName))throw new InvalidOperationException("Road entries already exist without their station.");
            var s=new Site();s.Init(Terrain.activeTerrains.Single(t=>t.gameObject.scene==scene),net.Roads.Single(r=>r.name=="Road2#0"));
            var prefab=s.pieces.ToDictionary(k=>k.name,k=>Load<GameObject>(k.path));
            var asphalt=Load<Material>("Assets/Content/Roads/Materials/Road_AsphaltWorn.mat");var gravel=Load<Material>("Assets/Content/Roads/Materials/Road_Gravel.mat");
            var physicsMaterial=Load<PhysicsMaterial>("Assets/Content/Roads/Physics/RoadAsphalt.physicMaterial");
            int changes=GradeTerrain(s,out int trees,out float max);
            var mesh=Surface(s);var expansion=env.Find("FreeDriveExpansion");if(!expansion)expansion=Group("FreeDriveExpansion",env);
            var root=Group("FreightStation",expansion);Undo.RegisterCreatedObjectUndo(root.gameObject,"Create freight station");
            var surface=Group("AsphaltAndAprons",Group("Carriageways",root)).gameObject;
            surface.isStatic=true;surface.AddComponent<MeshFilter>().sharedMesh=mesh;surface.AddComponent<MeshRenderer>().sharedMaterials=new[]{asphalt,gravel};
            var c=surface.AddComponent<MeshCollider>();c.sharedMesh=mesh;c.sharedMaterial=physicsMaterial;
            var roadModifier=env.Find("Roads").GetComponent<Unity.AI.Navigation.NavMeshModifier>();if(roadModifier&&roadModifier.overrideArea){var nav=surface.AddComponent<Unity.AI.Navigation.NavMeshModifier>();nav.overrideArea=true;nav.area=roadModifier.area;nav.ignoreFromBuild=false;}
            var props=Group("FreightBuildings",root);foreach(var item in s.pieces)Place(s,props,item,prefab[item.name]);
            var added=new List<RoadNetwork.Road>(net.Roads);
            added.Add(new RoadNetwork.Road{name=MainName,halfWidth=5.5f,points=s.main.Select(s.World).ToArray()});
            added.Add(new RoadNetwork.Road{name=ServiceName,halfWidth=4.5f,points=s.service.Select(s.World).ToArray()});
            Undo.RecordObject(net,"Connect freight station to Road2");net.SetRoads(added.ToArray());EditorUtility.SetDirty(net);
            Physics.SyncTransforms();EditorSceneManager.MarkSceneDirty(scene);
            float Len(List<Vector2> p){float l=0;for(int i=1;i<p.Count;i++)l+=Vector2.Distance(p[i-1],p[i]);return l;}
            LastReport=$"FreightStation: main {Len(s.main):F1}m x 11m, service {Len(s.service):F1}m x 9m; {s.pieces.Length} prefab placements; terrain {changes} samples, max cut/fill {max:F2}m, {trees} tree instances removed, {mesh.vertexCount} pavement vertices. Scene deliberately not saved.";
            Debug.Log(LastReport);
        }
    }
}
