using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace RacingProject.EditorTools
{
    // Scene authoring only. No scripts or procedural textures at runtime. Unity static art retains shared mesh/materials.
    public static class FreeQuarterDressing
    {
        const string ScenePath="Assets/Scenes/SovietCity.unity", RootName="Dressing", Stamp="_VQ_Settlement_01";
        const string LP="Assets/Prefabs/LevelProps/", LK="Assets/FreeDriveExpansion/WestLake/Prefabs/", RP="Assets/Prefabs/Roadside/";
        const string GD="Assets/Content/FryazinoGate/Dressing/Prefabs/", FN="Assets/Content/FryazinoGate/Industrial/Prefabs/";
        const string SM="Assets/Content/SovietFreeDrive/ArrivalNavigation/Materials/";
        class Plot { public string name; public Rect box; public Plot(string n,float x,float z,float w,float h){name=n;box=new Rect(x,z,w,h);} }
        static readonly Plot M=new Plot("01_Exchange",302,1082,30,22), W=new Plot("02_MotorPool",294,1207,16,15), H=new Plot("03_KitchenGarden",152,1200,21,19), C=new Plot("04_ShiftSquare",224,1203,25,13);
        struct Spec {public Plot plot;public string id,path;public float x,z,yaw,span;public Spec(Plot p,string n,string a,float xx,float zz,float y,float s){plot=p;id=n;path=a+".prefab";x=xx;z=zz;yaw=y;span=s;} }
        // Maximum span along the longer horizontal axis, not arbitrary Unity import scale; one person-metre here ~= 2 units.
        static readonly Spec[] stock={
            new Spec(M,"HaberdasheryKiosk",RP+"Kiosk_Yellow",307,1087,90,6.1f), new Spec(M,"MorningExchangeTable",LK+"PicnicSet",308.8f,1098.7f,5,3.8f),
            new Spec(M,"ReturnableBoxes",LP+"Crate",325.2f,1086,12,1.30f),new Spec(M,"SmallStockBox",LP+"Crate",327.2f,1086.4f,-7,1.05f),
            new Spec(M,"WaitingBench",LK+"YardBench",326.7f,1098,91,3.55f),
            new Spec(W,"MoskvichInService",LP+"Moskvich_Blue",299.1f,1214.8f,10,7.9f),new Spec(W,"WheelChange",LP+"TireStack_Low",304.2f,1217.3f,-13,1.9f),
            new Spec(W,"SpareTyres",LP+"TireStack",306.8f,1218.7f,18,1.44f),new Spec(W,"StoresChest",LP+"Crate",305.8f,1210.7f,-3,1.75f),
            new Spec(W,"ReturnParts",LP+"Crate",307.8f,1211.4f,11,1.35f),
            new Spec(H,"AllotmentBeds",GD+"FG_Dressing_CourtyardGarden",159,1213.8f,-2,9.25f),new Spec(H,"DryingLinen",LP+"Clothesline",160.2f,1202.9f,2,10.6f),
            new Spec(H,"Firewood",LK+"WoodStack",169.5f,1212.2f,-4,2.25f),new Spec(H,"BenchAtWell",LK+"YardBench",169,1207.5f,-85,3.45f),
            new Spec(H,"HandDrawnWell",LP+"Well",168.6f,1216.2f,-12,2.8f),
            new Spec(C,"ShiftShelter",GD+"FG_Dressing_BusShelter",241.8f,1212.3f,180,9.3f),
            new Spec(C,"DominoTable",LK+"PicnicSet",228.3f,1206.5f,5,3.70f),new Spec(C,"LunchBench",LK+"YardBench",228.8f,1212.0f,-85,3.5f)};
        static T Load<T>(string p) where T:Object {var a=AssetDatabase.LoadAssetAtPath<T>(p);if(!a)throw new InvalidOperationException("Missing project asset: "+p);return a;}
        static Transform Group(Transform p,string n){var g=new GameObject(n).transform;g.SetParent(p,false);return g;}
        static bool Road(Transform t){for(;t;t=t.parent){if(t.name=="Carriageways"||t.name=="RoadNetwork"||t.name=="Roads"||t.name=="RoadDeck"||t.name=="RoadSurface")return true;}return false;}
        static Renderer[] MainRenderers(GameObject src){var lod=src.GetComponentInChildren<LODGroup>();var arr=lod?lod.GetLODs():null;
            return arr!=null&&arr.Length>0?arr[0].renderers.Where(r=>r is MeshRenderer).ToArray():src.GetComponentsInChildren<MeshRenderer>().Cast<Renderer>().ToArray();}
        static Bounds SourceBounds(GameObject src) {var rs=MainRenderers(src);bool any=false;var b=new Bounds();
            foreach(var r in rs){var m=r.GetComponent<MeshFilter>();if(!m||!m.sharedMesh)continue;var box=m.sharedMesh.bounds;for(int a=0;a<8;a++){
                var v=box.center+Vector3.Scale(box.extents,new Vector3((a&1)==0?-1:1,(a&2)==0?-1:1,(a&4)==0?-1:1));
                var p=src.transform.InverseTransformPoint(r.transform.TransformPoint(v));if(!any){b=new Bounds(p,Vector3.zero);any=true;}else b.Encapsulate(p);}}
            if(!any)throw new InvalidOperationException("No visible mesh: "+src.name);return b;}
        // Networked/loose/explosive prefabs are never instantiated as gameplay. Instead reference their resources
        // via a visual-only hierarchy with the original LOD assignments and shared PBR materials.
        static Transform Art(GameObject src,Transform parent,bool solid){
            bool natural=src.GetComponentsInChildren<MonoBehaviour>(true).Length==0&&!src.GetComponentInChildren<Rigidbody>(true);
            if(natural){var g=(GameObject)PrefabUtility.InstantiatePrefab(src,parent);return g.transform;}
            var map=new Dictionary<Transform,Transform>();var rend=new Dictionary<Renderer,Renderer>();
            foreach(Transform a in src.GetComponentsInChildren<Transform>(true)){var n=Group(a==src.transform?parent:map[a.parent],a.name);map.Add(a,n);
                if(a!=src.transform){n.localPosition=a.localPosition;n.localRotation=a.localRotation;n.localScale=a.localScale;}
                n.gameObject.SetActive(a.gameObject.activeSelf);var r=a.GetComponent<MeshRenderer>();var mf=a.GetComponent<MeshFilter>();
                if(r&&mf&&mf.sharedMesh){n.gameObject.AddComponent<MeshFilter>().sharedMesh=mf.sharedMesh;var nr=n.gameObject.AddComponent<MeshRenderer>();nr.sharedMaterials=r.sharedMaterials;
                    nr.enabled=r.enabled;nr.shadowCastingMode=r.shadowCastingMode;nr.receiveShadows=r.receiveShadows;rend.Add(r,nr);}
                if(solid){foreach(var bc in a.GetComponents<BoxCollider>())if(bc.enabled&&!bc.isTrigger){var col=n.gameObject.AddComponent<BoxCollider>();col.center=bc.center;col.size=bc.size;}}
            }
            foreach(var l in src.GetComponentsInChildren<LODGroup>(true)){var groups=l.GetLODs().Select(q=>new LOD(q.screenRelativeTransitionHeight,q.renderers.Where(r=>r&&rend.ContainsKey(r)).Select(r=>rend[r]).ToArray())).ToArray();if(groups.All(v=>v.renderers.Length==0))continue;
                var lg=map[l.transform].gameObject.AddComponent<LODGroup>();lg.SetLODs(groups);lg.localReferencePoint=l.localReferencePoint;lg.size=l.size;}
            return map[src.transform];}
        static bool LevelSurface(Collider c){for(var q=c.transform;q;q=q.parent){var n=q.name.ToLowerInvariant();if(n.Contains("apron")||n.Contains("footway")||n.Contains("sidewalk")||n.Contains("grading")||n=="pads"||n=="tableland"||n.Contains("hardsurface"))return true;}return false;}
        static float Support(Terrain t,Vector3 p){var h=t.SampleHeight(p)+t.transform.position.y;
            foreach(var hit in Physics.RaycastAll(new Vector3(p.x,h+2,p.z),Vector3.down,3,~0,QueryTriggerInteraction.Ignore))
                if(hit.normal.y>.84f&&LevelSurface(hit.collider)&&hit.point.y>h&&hit.point.y<h+1.50f)h=hit.point.y;return h;}
        static string Place(Spec s,Transform parent,Terrain tt,List<Bounds> used,Transform ours){
            var src=Load<GameObject>(s.path);var box=SourceBounds(src);float sc=s.span/Mathf.Max(box.size.x,box.size.z);
            var rot=Quaternion.Euler(0,s.yaw,0);var e=box.extents*sc;var r=rot*Vector3.right;var f=rot*Vector3.forward;
            var ext=new Vector3(Mathf.Abs(r.x)*e.x+Mathf.Abs(f.x)*e.z,e.y,Mathf.Abs(r.z)*e.x+Mathf.Abs(f.z)*e.z);
            bool ok=false;float best=float.MaxValue;Vector3 at=Vector3.zero;Bounds region=new Bounds();
            foreach(var delta in new[]{Vector2.zero,new Vector2(1.05f,0),new Vector2(-1.05f,0),new Vector2(0,1.05f),new Vector2(0,-1.05f),new Vector2(.85f,.85f),new Vector2(-.85f,-.85f)}){
                var p=new Vector3(s.x+delta.x,0,s.z+delta.y);if(!s.plot.box.Contains(new Vector2(p.x-ext.x-.05f,p.z-ext.z-.05f))||!s.plot.box.Contains(new Vector2(p.x+ext.x+.05f,p.z+ext.z+.05f)))continue;
                // Keep the visual axis from the exchange hall and the door/motor-access corridors free.
                if((s.plot==M&&p.x+ext.x>314&&p.x-ext.x<320)||(s.plot==C&&p.x+ext.x>232&&p.x-ext.x<236.5f))continue;
                float lo=99999,hi=-99999;for(int u=-1;u<=1;u++)for(int v=-1;v<=1;v++){var q=p+r*(e.x*.91f*u)+f*(e.z*.91f*v);float y=Support(tt,q);lo=Mathf.Min(lo,y);hi=Mathf.Max(hi,y);}
                var relief=hi-lo;if(relief>.28f)continue;float baseY=lo+.018f;
                var b=new Bounds(new Vector3(p.x,baseY+e.y,p.z),2*ext+new Vector3(.20f,0,.20f));if(used.Any(x=>x.Intersects(b)))continue;
                bool blocked=Physics.OverlapBox(b.center,new Vector3(Mathf.Max(.08f,e.x-.04f),Mathf.Max(.035f,e.y-.09f),Mathf.Max(.08f,e.z-.04f)),rot,~0,QueryTriggerInteraction.Ignore)
                    .Any(c=>!(c is TerrainCollider)&&!c.transform.IsChildOf(ours)&&(Road(c.transform)||(!LevelSurface(c)&&c.bounds.max.y>baseY+.19f)));
                if(blocked)continue;float vscore=relief+delta.magnitude*.015f;if(vscore>=best)continue;best=vscore;at=new Vector3(p.x,baseY,p.z);region=b;ok=true;
            }
            if(!ok)return s.id;
            var root=Group(parent,s.id);root.position=at;root.rotation=rot;var art=Art(src,root,true);
            art.localRotation=Quaternion.identity;art.localScale=Vector3.one*sc;art.localPosition=new Vector3(-box.center.x,-box.min.y,-box.center.z)*sc;used.Add(region);return null;
        }
        class Materials {public Material blue,brown,bright,post,baseMat,iron;public Font heavy,aux;public Type textType;
            public Materials(){blue=Load<Material>(SM+"EnamelBlue.mat");brown=Load<Material>(SM+"EnamelBrown.mat");bright=Load<Material>(SM+"MutedReflectiveIvory.mat");
                post=Load<Material>(SM+"Galvanized.mat");baseMat=Load<Material>(SM+"BaseFooting.mat");iron=Load<Material>(SM+"Fasteners.mat");
                heavy=Load<Font>("Assets/Content/BlackOpsOne-Regular.otf");aux=Load<Font>("Assets/TextMesh Pro/Fonts/LiberationSans.ttf");
                textType=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("UnityEngine.UI.Text")).FirstOrDefault(t=>t!=null);
                if(textType==null)throw new InvalidOperationException("Unity UI.Text not present.");}
        }
        static void Set(Component c,string name,object value){var prop=c.GetType().GetProperty(name,BindingFlags.Instance|BindingFlags.Public);if(prop==null)throw new InvalidOperationException(name);prop.SetValue(c,value);}
        static void Label(Transform cv,Materials m,string id,string s,Font font,int size,float y,float width,float height){
            if(s.Any(c=>!char.IsWhiteSpace(c)&&!font.HasCharacter(c))) {font=m.aux;if(s.Any(c=>!char.IsWhiteSpace(c)&&!font.HasCharacter(c)))throw new InvalidOperationException("Missing Russian glyph in '"+s+"'");}
            var go=new GameObject(id,typeof(RectTransform),typeof(CanvasRenderer));var rt=(RectTransform)go.transform;rt.SetParent(cv,false);rt.anchorMin=rt.anchorMax=rt.pivot=new Vector2(.5f,.5f);rt.anchoredPosition=new Vector2(0,y);
            rt.sizeDelta=new Vector2(width,height);var text=go.AddComponent(m.textType);Set(text,"font",font);Set(text,"fontSize",size);Set(text,"alignment",TextAnchor.MiddleCenter);
            Set(text,"resizeTextForBestFit",true);Set(text,"resizeTextMinSize",8);Set(text,"resizeTextMaxSize",size);Set(text,"raycastTarget",false);
            Set(text,"color",new Color(.98f,.95f,.81f,1));Set(text,"text",s);
        }
        // World-space Canvas uses the existing font/UGUI depth-tested world rendering. No TMP fallback/font atlas is edited.
        static void TypePlate(Transform p,Materials m,string title,string sub,float w,float h){
            const float pp=64;
            var go=new GameObject("EnamelLettering",typeof(RectTransform),typeof(Canvas));var rt=(RectTransform)go.transform;rt.SetParent(p,false);
            rt.localPosition=new Vector3(0,0,-.093f);rt.localRotation=Quaternion.identity;rt.localScale=Vector3.one/pp;rt.sizeDelta=new Vector2(w*pp,h*pp);
            var canvas=go.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.overrideSorting=false;
            Label(rt,m,"Main",title,m.heavy,Mathf.CeilToInt(h*pp*.64f),h*pp*.13f,w*pp*.91f,h*pp*.62f);
            Label(rt,m,"Index",sub,m.aux,Mathf.CeilToInt(h*pp*.26f),-h*pp*.281f,w*pp*.90f,h*pp*.28f);
        }
        static void Part(Transform p,string name,Vector3 c,Vector3 size,Material mat){
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);go.name=name;go.transform.SetParent(p,false);go.transform.localPosition=c;go.transform.localScale=size;
            Object.DestroyImmediate(go.GetComponent<Collider>());go.GetComponent<MeshRenderer>().sharedMaterial=mat;}
        static void PlateParts(Transform board,Materials m,string title,string sub,float w,float h,bool warm){
            // Lightweight assembled road furniture; these are existing built-in box meshes and existing authored enamel,
            // galvanized-steel and footing materials, not generated atlases or newly created model assets.
            Part(board,"Folded steel case",Vector3.zero,new Vector3(w,h,.16f),warm?m.brown:m.blue);
            Part(board,"Upper enamel rule",new Vector3(0,h*.466f,-.085f),new Vector3(w*.96f,.035f,.008f),m.bright);
            foreach(float x in new[]{-1f,1f})foreach(float y in new[]{-1f,1f})Part(board,"Face fastener",new Vector3(x*(w*.5f-.075f),y*(h*.5f-.09f),-.084f),new Vector3(.055f,.055f,.015f),m.iron);
            TypePlate(board,m,title,sub,w,h);
        }
        static Transform StandingSign(Transform parent,Materials m,Terrain terrain,string id,string title,string sub,float x,float z,Vector3 normal,float w,float h,float level,bool warm){
            var p=Group(parent,id);var c=new Vector3(x,0,z);p.position=new Vector3(x,Support(terrain,c),z);p.rotation=Quaternion.LookRotation(-normal,Vector3.up);
            var board=Group(p,"EnamelBoard");board.localPosition=new Vector3(0,level,0);PlateParts(board,m,title,sub,w,h,warm);
            foreach(float k in new[]{-.33f,.33f}){var post=Group(p,"Bolted support");post.localPosition=new Vector3(w*k,0,.14f);var wp=post.position;
                float floor=Support(terrain,wp)-p.position.y;float top=level+h*.36f;Part(post,"Concrete foot",new Vector3(0,floor-.035f,0),new Vector3(.49f,.31f,.49f),m.baseMat);
                Part(post,"Steel column",new Vector3(0,(floor+top)*.5f,0),new Vector3(.16f,top-floor,.14f),m.post);
                foreach(var yy in new[]{level-h*.30f,level+h*.30f})Part(post,"Stand-off bracket",new Vector3(0,yy,-.05f),new Vector3(.37f,.12f,.18f),m.iron);}
            return p;}
        class Tri {public Vector3 a,b,c; public Tri(Vector3 aa,Vector3 bb,Vector3 cc){a=aa;b=bb;c=cc;}}
        static List<Tri> Geometry(GameObject src){var result=new List<Tri>();
            foreach(var r in MainRenderers(src)){var filter=r.GetComponent<MeshFilter>();if(!filter||!filter.sharedMesh)continue;var mesh=filter.sharedMesh;
                using(var data=MeshUtility.AcquireReadOnlyMeshData(mesh))using(var v=new Unity.Collections.NativeArray<Vector3>(mesh.vertexCount,Unity.Collections.Allocator.Temp)){
                    var md=data[0];md.GetVertices(v);var va=v.ToArray();for(int k=0;k<va.Length;k++)va[k]=filter.transform.TransformPoint(va[k]);
                    for(int j=0;j<mesh.subMeshCount;j++){var desc=md.GetSubMesh(j);if(desc.topology!=MeshTopology.Triangles)continue;
                        using(var ind=new Unity.Collections.NativeArray<int>(desc.indexCount,Unity.Collections.Allocator.Temp)){md.GetIndices(ind,j,true);
                            for(int k=0;k+2<ind.Length;k+=3)result.Add(new Tri(va[ind[k]],va[ind[k+1]],va[ind[k+2]]));}}}}
            return result;}
        static bool RaySurface(List<Tri> geo,Ray ray,out Vector3 hit,out Vector3 normal){
            float best=float.MaxValue;hit=Vector3.zero;normal=Vector3.zero;
            foreach(var f in geo){var e1=f.b-f.a;var e2=f.c-f.a;var h=Vector3.Cross(ray.direction,e2);var det=Vector3.Dot(e1,h);if(Mathf.Abs(det)<.00001f)continue;
                var s=ray.origin-f.a;float u=Vector3.Dot(s,h)/det;if(u<0||u>1)continue;var q=Vector3.Cross(s,e1);float v=Vector3.Dot(ray.direction,q)/det;if(v<0||u+v>1)continue;
                float d=Vector3.Dot(e2,q)/det;if(d<.003f||d>=best)continue;best=d;hit=ray.GetPoint(d);normal=Vector3.Cross(e1,e2).normalized;if(Vector3.Dot(normal,ray.direction)>0)normal=-normal;}
            return best<float.MaxValue;}
        static Bounds WorldBox(GameObject src){var rs=MainRenderers(src);if(rs.Length==0)throw new InvalidOperationException("No renderer for "+src.name);var box=rs[0].bounds;foreach(var r in rs)box.Encapsulate(r.bounds);return box;}
        static bool WallSign(Transform city,Transform signs,Terrain tt,Materials m,string rel,string id,string title,string sub,float w,float h){
            var obj=city.Find(rel);if(!obj)return false;
            var geom=Geometry(obj.gameObject);var bb=WorldBox(obj.gameObject);var normal=Vector3.back;
            foreach(float factor in new[]{-.245f,.245f,0f,-.33f,.33f})foreach(float elevation in new[]{5.4f,6.6f,4.2f}){
                var from=new Vector3(bb.center.x+bb.size.x*factor,bb.min.y+elevation,bb.min.z-3);Vector3 hit,n;
                if(!RaySurface(geom,new Ray(from,-normal),out hit,out n)||Vector3.Dot(n,normal)<.99f)continue;
                bool fits=true;foreach(float a in new[]{-.48f,0f,.48f})foreach(float b in new[]{-.47f,.47f}){
                    var orig=from+new Vector3(a*w,b*h,0);Vector3 hh,nn;if(!RaySurface(geom,new Ray(orig,-normal),out hh,out nn)||Mathf.Abs(hh.z-hit.z)>.065f||Vector3.Dot(nn,normal)<.988f){fits=false;break;}}
                if(!fits)continue;
                var board=Group(signs,id);board.position=hit+normal*.155f;board.rotation=Quaternion.LookRotation(-normal,Vector3.up);
                foreach(float k in new[]{-.33f,.33f})Part(board,"Wall mounting rail",new Vector3(k*w,0,.12f),new Vector3(.17f,h*.8f,.14f),m.post);
                PlateParts(board,m,title,sub,w,h,true);return true;}
            // No suitable continuous wall plane: sign stands on two anchored posts beside, not across, the entrance.
            float xx=bb.center.x+bb.extents.x*.52f,zz=bb.min.z-1.6f;StandingSign(signs,m,tt,id,title,sub,xx,zz,normal,w,h,4.5f,true);return true;}
        static int MarketLamps(Transform city,Transform parent){
            int count=0;var lamp=Load<GameObject>("Assets/Prefabs/Bunker/Bunker_Lamp.prefab");
            foreach(string k in new[]{"SouthProduceCanopy","NorthHardwareCanopy"}){var t=city.Find("Architecture/Market/"+k);if(!t)continue;var g=Geometry(t.gameObject);var bb=WorldBox(t.gameObject);
                foreach(float x in new[]{-.22f,.22f}){var start=new Vector3(bb.center.x+bb.size.x*x,bb.min.y+bb.size.y*.48f,bb.center.z);Vector3 top,n;
                    if(!RaySurface(g,new Ray(start,Vector3.up),out top,out n)||n.y>-.6f||top.y-bb.min.y<bb.size.y*.59f)continue;
                    var obj=(GameObject)PrefabUtility.InstantiatePrefab(lamp,parent);obj.name=k+(x<0?"_A":"_B")+"_CagedLamp";obj.transform.SetPositionAndRotation(top+Vector3.up*.008f,Quaternion.identity);obj.transform.localScale=Vector3.one*1.35f;
                    var l=obj.GetComponentInChildren<Light>();if(l){l.shadows=LightShadows.None;l.range=8.5f;l.intensity=2.15f;l.color=k.StartsWith("South")?new Color(1f,.77f,.51f):new Color(.92f,.85f,.68f);}count++;}}
            return count;}
        public static string Apply(){
            var scene=SceneManager.GetActiveScene();if(Application.isPlaying||scene.path!=ScenePath)throw new InvalidOperationException("Run in SovietCity edit mode.");
            var env=scene.GetRootGameObjects().SingleOrDefault(g=>g.name=="Environment");if(!env)throw new InvalidOperationException("Missing Environment.");
            var city=env.transform.Find("FreeDriveExpansion/FreeQuarter");var terrain=env.transform.Find("Terrain").GetComponent<Terrain>();
            if(!city||!city.Find("Architecture/Market/SouthProduceCanopy")||!city.Find("Architecture/Market/NorthHardwareCanopy"))throw new InvalidOperationException("Apply the quarter's roads and architecture first.");
            var old=city.Find(RootName);if(old){if(old.Find(Stamp))return "Already installed; "+Validate();throw new InvalidOperationException("Existing unowned Dressing root; left intact.");}
            var m=new Materials();foreach(var s in stock)Load<GameObject>(s.path);
            var held=new List<string>();var used=new List<Bounds>();var root=Group(city,RootName);
            try{
                var folders=new Dictionary<Plot,Transform>();foreach(var plot in new[]{M,W,H,C})folders.Add(plot,Group(root,plot.name));
                foreach(var s in stock){var reason=Place(s,folders[s.plot],terrain,used,root);if(reason!=null)held.Add(reason);}
                var signs=Group(root,"05_EnamelWayfinding");
                // Both pylons are on the outside flank of the east wall, never across its sixteen-unit clear openings.
                StandingSign(signs,m,terrain,"SouthGateIdentity","ВОЛЬНЫЙ КВАРТАЛ","ЮЖНЫЕ ВОРОТА  /  РЫНОК",416.15f,1081f,Vector3.right,10.8f,2.1f,5.1f,false);
                StandingSign(signs,m,terrain,"NorthGateIdentity","ВОЛЬНЫЙ КВАРТАЛ","СЕВЕРНЫЕ ВОРОТА  /  МАСТЕРСКИЕ",416.15f,1229f,Vector3.right,10.8f,2.1f,5.1f,false);
                StandingSign(signs,m,terrain,"MarketSquare","ПЛОЩАДЬ / РЫНОК","ОБМЕННЫЙ РЯД  /  СЕКТОР 01",329.8f,1092.3f,Vector3.right,6.8f,1.66f,4.1f,false);
                StandingSign(signs,m,terrain,"MotorPool","РЕМОНТ","ПРИЁМКА  /  СЕКТОР 02",308.8f,1214.8f,Vector3.right,4.65f,1.58f,4.05f,true);
                if(!WallSign(city,signs,terrain,m,"Architecture/Civic/FormerWorksAdministration","WorksAdministration","ЗАВОДОУПРАВЛЕНИЕ","ПРИЁМНАЯ  /  КВАРТАЛЬНЫЙ СОВЕТ",7.5f,1.70f))held.Add("Administration sign (no building)");
                if(!WallSign(city,signs,terrain,m,"Architecture/Civic/QuarterClinic","QuarterClinic","МЕДПУНКТ","ДЕЖУРНЫЙ КАБИНЕТ  /  04",4.85f,1.50f))held.Add("Clinic sign (no building)");
                var lights=Group(root,"06_SuspendedMarketLights");int lamps=MarketLamps(city,lights);Group(root,Stamp);Undo.RegisterCreatedObjectUndo(root.gameObject,"Install Free Quarter street life");
                EditorSceneManager.MarkSceneDirty(scene);
                return $"Quarter dressing: {stock.Length-held.Count(v=>!v.Contains(" sign ("))}/{stock.Length} art groups, {signs.childCount} mounted signs, {lamps} physical market fixtures; held: {string.Join(", ",held)}. "+Validate();
            }catch{Object.DestroyImmediate(root.gameObject);throw;}
        }
        public static string Validate(){
            var root=GameObject.Find("Environment/FreeDriveExpansion/FreeQuarter/Dressing");if(!root)return "Dressing absent.";
            var t=root.transform;var cv=t.GetComponentsInChildren<Canvas>();var rt=t.Find("05_EnamelWayfinding");
            int wrong=cv.Count(x=>x.renderMode!=RenderMode.WorldSpace||!x.transform.parent||Mathf.Abs(x.transform.localPosition.z+.093f)>.002f);
            int dynamics=t.GetComponentsInChildren<Rigidbody>(true).Length;int leaks=t.GetComponentsInChildren<MonoBehaviour>(true).Count(q=>q&&new[]{"ExplosiveBarrel","BreakableProp","LooseProp","NetworkObject"}.Contains(q.GetType().Name));
            int garageIntrusions=0;var rm=t.Find(W.name);if(rm)foreach(var r in rm.GetComponentsInChildren<Renderer>())if(r.bounds.max.x>=317)garageIntrusions++;
            return $"Validation: {rt?.childCount??0} sign assemblies / {cv.Length} world-space type panels, {wrong} unmounted; {dynamics} rigidbodies / {leaks} gameplay behaviours; {garageIntrusions} repair meshes over drive x317.";
        }
    }
}