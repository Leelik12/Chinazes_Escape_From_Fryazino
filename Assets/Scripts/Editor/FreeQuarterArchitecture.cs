using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RacingProject.Enemy;
using Object=UnityEngine.Object;

namespace RacingProject.Editor
{
    // One edit-mode assembly pass: prefabs remain linked; no source mesh, material or terrain edits.
    public static class FreeQuarterArchitecture
    {
        const string ScenePath="Assets/Scenes/SovietCity.unity", RootName="Architecture";
        const string Low="Assets/FryazinoGate/Lowrise/Prefabs/", West="Assets/FreeDriveExpansion/WestLake/Prefabs/",
            Blocks="Assets/FryazinoGate/Blocks/Prefabs/", Town="Assets/FreeDriveCity/MarketEast/Prefabs/",
            Power="Assets/SovietCityFreeDrive/Landmarks/Prefabs/", Booth="Assets/FryazinoGate/Landmark/Prefabs/FG_CheckpointBooth",
            Chain="Assets/Content/SmallEnvironment/Assets_FenceChained/prefabs/chainlink_single", Stack="Assets/Prefabs/LevelProps/FactoryChimney";
        static readonly string[] Streets={"FreeQuarter_"};
        struct Lot
        {
            public string group,name,path; public Vector2 p; public float yaw,scale; public Rect bound; public bool civic;
            public Lot(string g,string n,string a,float x,float z,float r,float s,Rect b)
            {group=g;name=n;path=a+".prefab";p=new Vector2(x,z);yaw=r;scale=s;bound=b;civic=g!="Perimeter";}
        }
        static Rect R(float a,float b,float c,float d)=>Rect.MinMaxRect(a,b,c,d);
        static List<Lot> Lots(){
            // Pads measured from the road pass. Keep the 2 m ankle of each terrain platform clear.
            var a1=R(124.7f,1053.7f,175.3f,1124.3f);var a2=R(203.7f,1053.7f,253.3f,1124.3f);
            var a3=R(280.7f,1053.7f,337.3f,1124.3f);var b1=R(124.7f,1174.7f,175.3f,1246.3f);
            var b2=R(203.7f,1174.7f,253.3f,1246.3f);var b3=R(280.7f,1174.7f,337.3f,1246.3f);
            var s=R(392,1034,410,1053);var north=R(392,1257,410,1276);
            return new List<Lot>{
              // The old cooperative settlement surrounds a single shared lawn, not a row of clones.
              new Lot("Homes","SouthCooperativeDuplex",Low+"Duplex",147,1063,0,1.66f,a1),
              new Lot("Homes","WestBrickCottage",West+"SlobodaBrick",134,1090,90,1.65f,a1),
              new Lot("Homes","EastTimberHouse",Low+"TimberIzba",167,1090,-90,1.65f,a1),
              new Lot("Civic","QuarterClinic",Low+"Clinic",147,1114,180,1.52f,a1),
              // Factory edge: the asymmetric sawtooth/clerestory hall is the broad silhouette;
              // the narrow service annex and the shorter stack read as one heating plant.
              new Lot("Works","OldAssemblyHall",Power+"EnergoHall",217.6f,1089,90,1.32f,a2),
              new Lot("Works","BoilerHouse",Power+"EnergoService",243,1082,90,1.34f,a2),
              new Lot("Works","BoilerStack",Stack,244,1111,0,.285f,a2),
              new Lot("Works","SettlementWaterTower","Assets/Prefabs/LevelProps/WaterTower",228,1008,0,.57f,R(212,991,244,1025)),
              new Lot("Civic","CooperativeRadioMast","Assets/Prefabs/LevelProps/TvMast",228,1296,0,.155f,R(210,1278,246,1314)),
              // Exchange behind the two inward-facing stall roofs leaves a clear central market.
              new Lot("Market","ExchangeHall",Town+"ME01_ExchangeHall",290.5f,1092,90,1.62f,a3),
              new Lot("Market","SouthProduceCanopy",Town+"ME03_StallCanopy",322,1065,180,1.70f,a3),
              new Lot("Market","NorthHardwareCanopy",Town+"ME03_StallCanopy",322,1115,0,1.70f,a3),
              // The long gallery and two shorter barracks have their entrances towards the same court.
              new Lot("Homes","WorkersGallery",Blocks+"B05_WorkersCourtyard",137.5f,1210,90,1.70f,b1),
              new Lot("Homes","FoundryLodge",Power+"StationLodgeA",159.5f,1184,180,1.55f,b1),
              new Lot("Homes","NorthCooperativeDuplex",Low+"Duplex",162,1238,180,1.63f,b1),
              // Converted soviet enterprise club, post office and bakery flank a public square.
              new Lot("Civic","FormerWorksAdministration",West+"SlobodaClub",228.5f,1235,180,1.65f,b2),
              new Lot("Civic","CooperativePostOffice",Low+"PostOffice",214,1188,90,1.61f,b2),
              new Lot("Civic","CornerBakery",Low+"CornerBakery",243,1189,-90,1.50f,b2),
              // No buildings or collision boxes in B3's through service aisle X317..337.
              new Lot("MotorPool","MotorWorkshop",Town+"ME02_MotorWorkshop",291.5f,1189.7f,90,1.60f,b3),
              new Lot("MotorPool","CooperativeGarages",West+"CoopGarages",287.95f,1231.8f,90,1.48f,b3),
              // Gatehouses sit on the interior approach shoulders, not in the driveable openings.
              new Lot("Perimeter","SouthGatehouse",Booth,401,1046,180,1.36f,s),
              new Lot("Perimeter","NorthGatehouse",Power+"EnergoGate",401,1266,0,1.32f,north)
            };
        }
        static readonly Rect[] Dressing={
            new Rect(302,1082,30,22),new Rect(294,1207,16,15),new Rect(152,1200,21,19),
            new Rect(224,1203,25,13),new Rect(317,1176,20,65)};
        static Vector2 P(float x,float z)=>new Vector2(x,z);
        static readonly Vector2[] Boundary={P(53,1016),P(83,982),P(380,982),P(415,1016),P(415,1285),P(381,1318),P(83,1318),P(53,1287)};
        static Bounds SourceBounds(GameObject go){
            var regs=new HashSet<MeshRenderer>();
            foreach(var l in go.GetComponentsInChildren<LODGroup>(true)){
                var lod=l.GetLODs();if(lod.Length>0)foreach(var r in lod[0].renderers)if(r is MeshRenderer mr)regs.Add(mr);}
            foreach(var r in go.GetComponentsInChildren<MeshRenderer>(true))
                if(!r.GetComponentInParent<LODGroup>())regs.Add(r);
            if(regs.Count==0)foreach(var r in go.GetComponentsInChildren<MeshRenderer>(true))regs.Add(r);
            bool ok=false;Bounds box=default;
            foreach(var r in regs){var f=r.GetComponent<MeshFilter>();if(!f||!f.sharedMesh)continue;
                var m=go.transform.worldToLocalMatrix*f.transform.localToWorldMatrix;var b=f.sharedMesh.bounds;
                foreach(var c in Corners(b)){var p=m.MultiplyPoint3x4(c);if(!ok){box=new Bounds(p,Vector3.zero);ok=true;}else box.Encapsulate(p);}}
            if(!ok||box.size.y<=.08f)throw new Exception("Missing LOD0 mesh: "+go.name);
            // Do not widen legitimate open gates or porches with one synthetic box.
            foreach(var c in go.GetComponentsInChildren<BoxCollider>(true)){if(!c.enabled||c.isTrigger)continue;
                var m=go.transform.worldToLocalMatrix*c.transform.localToWorldMatrix;
                foreach(var pt in Corners(new Bounds(c.center,c.size)))box.Encapsulate(m.MultiplyPoint3x4(pt));}
            return box;
        }
        static IEnumerable<Vector3> Corners(Bounds b){for(int i=0;i<8;i++)yield return b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));}
        static bool Contains(Rect r,Rect s)=>s.xMin>=r.xMin-.05f&&s.xMax<=r.xMax+.05f&&s.yMin>=r.yMin-.05f&&s.yMax<=r.yMax+.05f;
        static float Dist(Vector3 p,Rect r){float x=Mathf.Max(r.xMin-p.x,0f,p.x-r.xMax),z=Mathf.Max(r.yMin-p.z,0f,p.z-r.yMax);return Mathf.Sqrt(x*x+z*z);}
        class Fit {public Lot l;public GameObject src;public Bounds box;public Rect plan;public Quaternion rot;public Vector3 anchor;public float relief;}
        class Site{
            public Terrain terrain;public RoadNetwork.Road[] roads;public Transform env;public bool metricsOnly;readonly Dictionary<string,GameObject> assets=new Dictionary<string,GameObject>();readonly Dictionary<string,Bounds> boxes=new Dictionary<string,Bounds>();
            public GameObject Src(string path){if(!assets.TryGetValue(path,out var v)){v=AssetDatabase.LoadAssetAtPath<GameObject>(path);if(!v)throw new Exception("Missing prefab: "+path);assets[path]=v;}return v;}
            public Bounds Box(string path){if(!boxes.TryGetValue(path,out var b)){b=SourceBounds(Src(path));boxes[path]=b;}return b;}
            public float H(float x,float z)=>terrain.SampleHeight(new Vector3(x,0,z))+terrain.transform.position.y;
            public Fit Test(Lot l){
                var src=Src(l.path);var b=Box(l.path);var rot=Quaternion.Euler(0,l.yaw,0);
                if(src.GetComponentsInChildren<Collider>(true).All(c=>!c.enabled||c.isTrigger))throw new Exception("No solid original collider on "+l.name);
                var center=new Vector3(l.p.x,0,l.p.y);var anchor=center-rot*(new Vector3(b.center.x,0,b.center.z)*l.scale);
                Rect fp=new Rect(center.x,center.z,0,0);
                foreach(var c in Corners(b)){var v=anchor+rot*(c*l.scale);fp=R(Mathf.Min(fp.xMin,v.x),Mathf.Min(fp.yMin,v.z),Mathf.Max(fp.xMax,v.x),Mathf.Max(fp.yMax,v.z));}
                if(!Contains(l.bound,fp))throw new Exception(l.name+" exceeds its reserved pad: "+fp+" vs "+l.bound);
                if(Dressing.Any(d=>fp.Overlaps(d)))throw new Exception(l.name+" intersects a courtyard or garage through lane: "+fp);
                if(metricsOnly)return new Fit{l=l,src=src,box=b,plan=fp,rot=rot,anchor=anchor};
                foreach(var road in roads){var points=road.points;if(points==null)continue;for(int i=0;i<points.Length;i++){
                    if(Dist(points[i],fp)<road.halfWidth+.80f)throw new Exception(l.name+" encroaches on "+road.name+"; footprint="+fp);}}
                float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                for(int i=0;i<7;i++)for(int j=0;j<7;j++){float y=H(Mathf.Lerp(fp.xMin,fp.xMax,i/6f),Mathf.Lerp(fp.yMin,fp.yMax,j/6f));lo=Mathf.Min(lo,y);hi=Mathf.Max(hi,y);}
                var relief=hi-lo;
                if(l.civic && relief>.84f)throw new Exception(l.name+" is outside prepared flat terrain (relief="+relief.ToString("F2")+")");
                if(!l.civic && relief>1.15f)throw new Exception(l.name+" gatehouse terrain requires a shoulder pad ("+relief.ToString("F2")+")");
                // Seat slightly below the lowest of 49 points. A supplied subgrade plinth (negative
                // source Y) is allowed to be buried; don't raise a knee-high step up in front of it.
                var baseLevel=lo-.045f-b.min.y*l.scale;
                anchor.y=(b.min.y*l.scale<-.08f && b.min.y*l.scale > -1.65f)?Mathf.Min(baseLevel,(lo+hi)*.5f):baseLevel;
                return new Fit{l=l,src=src,box=b,plan=fp,rot=rot,anchor=anchor,relief=relief};
            }
        }
        static Transform Group(Transform parent,string name){var go=new GameObject(name);Undo.RegisterCreatedObjectUndo(go,"Build Free Quarter architecture");go.transform.SetParent(parent,false);return go.transform;}
        static GameObject Spawn(GameObject source,Transform parent,string name){
            var go=(GameObject)PrefabUtility.InstantiatePrefab(source,parent);
            if(!go)throw new Exception("Failed to instantiate "+source.name);
            Undo.RegisterCreatedObjectUndo(go,"Build Free Quarter architecture");go.name=name;return go;
        }
        static void Pose(GameObject go,Vector3 pos,Quaternion rot,Vector3 scale){go.transform.SetPositionAndRotation(pos,rot);go.transform.localScale=scale;PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);EditorUtility.SetDirty(go.transform);}
        static void AddFence(Site s,Transform parent,Vector2 start,Vector2 end,GameObject src,Bounds b,ref int count){
            float len=(end-start).magnitude,scaleY=1.48f;
            int n=Mathf.Max(1,Mathf.RoundToInt(len/(b.size.x*1.77f)));
            for(int i=0;i<n;i++){var a=Vector2.Lerp(start,end,i/(float)n);var d=Vector2.Lerp(start,end,(i+1)/(float)n);
                var va=new Vector3(a.x,s.H(a.x,a.y),a.y);var vb=new Vector3(d.x,s.H(d.x,d.y),d.y);var dir=(vb-va).normalized;
                // X of the source is the length of one section. Sloped bays keep their mesh and
                // collision coincident rather than creating a floating, invisible level wall.
                var normal=Vector3.Cross(Vector3.up,dir).normalized;
                var rot=Quaternion.LookRotation(-normal,Vector3.Cross(-normal,dir));
                var sc=new Vector3((Vector3.Distance(va,vb)+.018f)/b.size.x,scaleY,1.52f);
                var mid=(va+vb)*.5f;float bias=0f;
                for(int q=1;q<=3;q++){float f=q*.25f;var p=Vector3.Lerp(va,vb,f);bias=Mathf.Max(bias,p.y-s.H(p.x,p.z));}
                mid.y-=Mathf.Max(0,bias)+.035f;
                var pivot=mid-rot*Vector3.Scale(new Vector3(b.center.x,b.min.y,b.center.z),sc);
                var go=Spawn(src,parent,"FenceBay_"+(++count).ToString("000"));Pose(go,pivot,rot,sc);
                if(!go.GetComponentInChildren<Collider>()){var c=Undo.AddComponent<BoxCollider>(go);c.center=b.center;c.size=new Vector3(b.size.x, b.size.y, Mathf.Max(.12f,b.size.z));}
                GameObjectUtility.SetStaticEditorFlags(go,StaticEditorFlags.BatchingStatic|StaticEditorFlags.OccludeeStatic);
            }
        }
        // Safe prior to road grading or scene mutation; checks LOD0 bounds and all explicit reserves.
        public static string Survey(){
            var site=new Site{metricsOnly=true};var fits=new List<Fit>();var issues=new List<string>();
            foreach(var l in Lots())try{fits.Add(site.Test(l));}catch(Exception e){issues.Add(e.Message);}
            for(int i=0;i<fits.Count;i++)for(int j=0;j<i;j++)if(fits[i].plan.Overlaps(fits[j].plan))issues.Add(fits[i].l.name+" overlaps "+fits[j].l.name);
            return "checked="+fits.Count+" issues="+issues.Count+" "+string.Join("; ",issues);
        }
        public static string Apply(){
            var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in Edit Mode.");
            var env=GameObject.Find("Environment");var tr=Terrain.activeTerrain;var net=Object.FindFirstObjectByType<RoadNetwork>();
            if(!env||!tr||!net)throw new InvalidOperationException("Missing Environment, Terrain, or RoadNetwork.");
            var roads=net.Roads.Where(r=>r!=null&&Streets.Any(prefix=>r.name.StartsWith(prefix,StringComparison.Ordinal))).ToArray();
            if(!roads.Any(r=>r.name.StartsWith("FreeQuarter_Service",StringComparison.Ordinal)))throw new InvalidOperationException("Apply the FreeQuarter road grading and garage bypass first.");
            var site=new Site{terrain=tr,roads=roads,env=env.transform};var lots=Lots();var fits=lots.Select(site.Test).ToList();
            for(int i=0;i<fits.Count;i++)for(int j=0;j<i;j++)if(fits[i].plan.Overlaps(fits[j].plan))throw new InvalidOperationException(fits[i].l.name+" overlaps "+fits[j].l.name);
            var src=site.Src(Chain+".prefab");var bay=site.Box(Chain+".prefab");
            if(bay.size.x<2||bay.size.x>4||bay.size.z>.4f)throw new InvalidOperationException("Fence source changed; remeasure before use.");
            Undo.IncrementCurrentGroup();int undo=Undo.GetCurrentGroup();Undo.SetCurrentGroupName("Assemble Free Quarter architecture");
            try{
                var expansion=env.transform.Find("FreeDriveExpansion");if(!expansion)throw new InvalidOperationException("Missing FreeDriveExpansion infrastructure.");
                var zone=expansion.Find("FreeQuarter");if(!zone)zone=Group(expansion,"FreeQuarter");
                var old=zone.Find(RootName);if(old)Undo.DestroyObjectImmediate(old.gameObject);
                var root=Group(zone,RootName);var groups=fits.Select(f=>f.l.group).Distinct().ToDictionary(n=>n,n=>Group(root,n));
                foreach(var fit in fits){var go=Spawn(fit.src,groups[fit.l.group],fit.l.name);Pose(go,fit.anchor,fit.rot,Vector3.one*fit.l.scale);}
                var perimeter=groups["Perimeter"];var runs=Group(perimeter,"Fenceline");int panels=0;
                for(int i=0;i<Boundary.Length;i++){var a=Boundary[i];var b=Boundary[(i+1)%Boundary.Length];
                  if(i==3){AddFence(site,runs,a,P(415,1055.75f),src,bay,ref panels);AddFence(site,runs,P(415,1072.25f),P(415,1237.75f),src,bay,ref panels);AddFence(site,runs,P(415,1254.25f),b,src,bay,ref panels);}
                  else AddFence(site,runs,a,b,src,bay,ref panels);}
                // The factory-facing reach has a low original precast plinth inside the fence;
                // keep the residential and market reaches transparent and the two gate mouths clear.
                var sill=site.Src("Assets/Prefabs/Roadside/ConcreteBlock.prefab");
                var sb=site.Box("Assets/Prefabs/Roadside/ConcreteBlock.prefab");
                var cast=Group(perimeter,"OldPrecastPlinths");int blocks=0;
                foreach(float start in new[]{183f,240f}) for(int j=0;j<7;j++){
                    float x=start+j*sb.size.x, z=983.05f;float ya=site.H(x-sb.extents.x,z),yb=site.H(x+sb.extents.x,z);
                    var right=new Vector3(sb.size.x,yb-ya,0).normalized;var r=Quaternion.LookRotation(Vector3.forward,Vector3.Cross(Vector3.forward,right));
                    var ctr=new Vector3(x,(ya+yb)*.5f-.035f,z);
                    var go=Spawn(sill,cast,"Plinth_"+(++blocks).ToString("00"));Pose(go,ctr-r*new Vector3(sb.center.x,sb.min.y,sb.center.z),r,Vector3.one);
                }
                Physics.SyncTransforms();EditorSceneManager.MarkSceneDirty(scene);Undo.CollapseUndoOperations(undo);
                return $"Free Quarter: {fits.Count} linked buildings and covered stalls, {panels} terrain-following fence bays; two 16.5 m clear gate openings. Largest 49-sample land relief: {fits.Max(v=>v.relief):F2} m. Garage service lane and 4 dressing courts clear. Scene not saved.";
            }catch{Undo.RevertAllDownToGroup(undo);throw;}
        }
    }
}
