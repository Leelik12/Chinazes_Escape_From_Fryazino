using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RacingProject.EditorTools
{
    // SovietCity-only authoring operation. Never opens a scene, moves a prop or changes a terrain hole.
    // First run Audit(), then Apply(), then Audit() again. Don't save the open scene on behalf of the caller.
    public static class CityGroundContacts
    {
        const string ScenePath = "Assets/Scenes/SovietCity.unity";
        const string DataPath = "Assets/Content/SovietCityFreeDrive/Arrivals/LocalRoads/Generated/Arrival_Terrain.asset";
        const string RoadPath = "Assets/Content/Roads/Meshes/RoadMeshes.asset";
        public static string Audit() => Run(false);
        public static string Apply() => Run(true);
        struct Range { public float low,high; public Range(float a,float b){low=a;high=b;} }
        sealed class Pad { public Transform owner; public Vector3 c,rx,fz; public float ex,ez,y; }
        static readonly string[] roads = {"Environment/Roads", "SovietCityFreeDrive/RoadNetwork", "SovietCityFreeDrive/Arrivals/LocalRoads", "SovietCityFreeDrive/Arrivals/CoreArrivals", "FryazinoGate/05_Footways", "Environment/FreeDriveExpansion/FreightStation/Carriageways", "Environment/FreeDriveExpansion/WestLake", "Environment/FreeDriveCity/MarketEast"};
        static bool Dynamic(Transform t)
        {
            if(t.GetComponentInChildren<Rigidbody>(true) || t.GetComponentInChildren<Animator>(true) || t.GetComponentInChildren<Joint>(true)) return true;
            return t.GetComponentsInChildren<MonoBehaviour>(true).Any(m => !m || new[]{"Breakable","LooseProp","Network","Vehicle","Moving","DoorController","Interactive"}.Any(s=>m.GetType().Name.IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0));
        }

        static Pad Foot(Transform t)
        {
            if(Vector3.Dot(t.up,Vector3.up)<.998f) return null;
            // Direct urban building box is the lower occupied shell, not balconies/TV aerials/attic ornaments.
            var boxes=t.GetComponents<BoxCollider>().Where(b=>b.enabled && !b.isTrigger && b.size.y>.5f)
                .OrderByDescending(b=>b.size.x*b.size.z).ToArray();
            Vector3 center, size; Transform f;
            if(boxes.Length>0){var b=boxes[0];center=b.center;size=b.size;f=b.transform;}
            else {
                // For authored wooden houses use the actual bottom of the primary static collision mesh.
                var mc=t.GetComponentsInChildren<MeshCollider>().Where(m=>m.enabled&&!m.isTrigger&&m.sharedMesh)
                    .OrderByDescending(m=>m.bounds.size.x*m.bounds.size.z).FirstOrDefault();
                if(!mc) return null;
                var mesh=mc.sharedMesh; var min=mesh.bounds.min; var max=mesh.bounds.max;
                f=mc.transform;
                if(Vector3.Dot(f.up,Vector3.up)<.998f || f.lossyScale.x<=0 || f.lossyScale.y<=0 || f.lossyScale.z<=0) return null;
                Vector3[] vb;
                if(mesh.isReadable) vb=mesh.vertices;
                else {using(var data=MeshUtility.AcquireReadOnlyMeshData(mesh))
                    using(var vs=new Unity.Collections.NativeArray<Vector3>(mesh.vertexCount,Unity.Collections.Allocator.Temp)){
                        data[0].GetVertices(vs);vb=vs.ToArray();}}
                 var aa=new Vector2(float.PositiveInfinity,float.PositiveInfinity);var bb=new Vector2(float.NegativeInfinity,float.NegativeInfinity);
                foreach(var v in vb){if((v.y-min.y)*f.lossyScale.y>.22f)continue;var pt=new Vector2(v.x,v.z);aa=Vector2.Min(aa,pt);bb=Vector2.Max(bb,pt);}
                if(bb.x-aa.x<=.5f||bb.y-aa.y<=.5f)return null;
                center=new Vector3((aa.x+bb.x)/2,(min.y+max.y)/2,(aa.y+bb.y)/2);size=new Vector3(bb.x-aa.x,max.y-min.y,bb.y-aa.y);
            }
            if(f.lossyScale.x<=0||f.lossyScale.y<=0||f.lossyScale.z<=0)return null;
            var c=f.TransformPoint(center-Vector3.up*.5f*size.y);
            // The generated private houses intentionally have a continuous plinth extending 0.4 Blender metres
            // below their authored ground datum (0.8 world metres at import scale 2). Keep it buried.
            if(t.name.StartsWith("House_",StringComparison.Ordinal) && t.parent && t.parent.name=="Yard") c.y=t.position.y;
            var p=new Pad{owner=t,c=c,rx=f.right,fz=f.forward,ex=.5f*size.x*f.lossyScale.x,ez=.5f*size.z*f.lossyScale.z,y=c.y+.045f};
            return p.ex>=1.8f&&p.ez>=1.8f&&p.ex<85&&p.ez<85?p:null;
        }


        // A second pass restricted to four walls independently identified in SovietCity.
        // The broad road AABBs in the general sweep intentionally over-protect: here use real contact geometry.
        public static string RefineAudit()=>Refine(false);
        public static string RefineApply()=>Refine(true);
        struct Face {public Vector3 a,b,c; public string owner;}
        static bool FaceInColumn(Face f,float x,float z,float ex,float ez,float low,float high)
        {
            if(Mathf.Min(f.a.y,Mathf.Min(f.b.y,f.c.y))>high||Mathf.Max(f.a.y,Mathf.Max(f.b.y,f.c.y))<low)return false;
            Vector2 a=new Vector2(f.a.x-x,f.a.z-z),b=new Vector2(f.b.x-x,f.b.z-z),c=new Vector2(f.c.x-x,f.c.z-z);
            if(Mathf.Min(a.x,Mathf.Min(b.x,c.x))>ex||Mathf.Max(a.x,Mathf.Max(b.x,c.x))< -ex||
               Mathf.Min(a.y,Mathf.Min(b.y,c.y))>ez||Mathf.Max(a.y,Mathf.Max(b.y,c.y))< -ez)return false;
            bool sep(Vector2 e){var ax=new Vector2(e.y,-e.x);float rr=ex*Mathf.Abs(ax.x)+ez*Mathf.Abs(ax.y);float aa=Vector2.Dot(a,ax),bb=Vector2.Dot(b,ax),cc=Vector2.Dot(c,ax);
                return Mathf.Min(aa,Mathf.Min(bb,cc))>rr||Mathf.Max(aa,Mathf.Max(bb,cc))< -rr;}
            return !sep(b-a)&&!sep(c-b)&&!sep(a-c);
        }
        static string Refine(bool apply)
        {
            var sc=SceneManager.GetActiveScene();if(Application.isPlaying||sc.path!=ScenePath)throw new InvalidOperationException("Open SovietCity in edit mode.");
            var env=sc.GetRootGameObjects().First(g=>g.name=="Environment").transform;var t=env.Find("Terrain").GetComponent<Terrain>();var td=t.terrainData;
            if(AssetDatabase.GetAssetPath(td)!=DataPath)throw new InvalidOperationException("Unexpected terrain");
            var roots=sc.GetRootGameObjects();Transform at(string s){string[] bits=s.Split('/');var root=roots.FirstOrDefault(g=>g.name==bits[0]);return root?root.transform.Find(s.Substring(bits[0].Length+1)):null;}
            var ss=new[]{(name:"rus_build_5et_05 (4)",region:"City2",q:new Vector2(1747.9f,484.2f)),(name:"rus_build_5et_02a",region:"City3",q:new Vector2(470.7f,1619.3f)),(name:"House_Wood_B",region:"PrivateSector",q:new Vector2(1247.6f,1470.1f)),(name:"House_Brick",region:"PrivateSector",q:new Vector2(1431.1f,1553.1f))};
            int n=td.heightmapResolution;var o=t.transform.position;float dx=td.size.x/(n-1),dz=td.size.z/(n-1),height=td.size.y;
            var old=td.GetHeights(0,0,n,n);var edit=new Dictionary<int,float>();var memo=new List<string>();
            var surfaces=roads.Select(at).Where(x=>x).SelectMany(r=>r.GetComponentsInChildren<MeshFilter>())
                .Where(m=>m.sharedMesh&&m.GetComponent<Renderer>()&&!m.GetComponents<Collider>().Any(cc=>cc.enabled&&!cc.isTrigger)).Distinct().ToArray();
            Physics.SyncTransforms();
            foreach(var s in ss){
                var rr=env.Find(s.region);
                var p=rr.GetComponentsInChildren<Transform>().Where(g=>g.name==s.name&&!Dynamic(g)&&
                     ((s.region=="PrivateSector"&&g.parent&&g.parent.name=="Yard")||g.parent==rr)).Select(Foot).Where(z=>z!=null)
                     .OrderBy(z=>Vector2.Distance(new Vector2(z.c.x,z.c.z),s.q)).FirstOrDefault();
                if(p==null||Vector2.Distance(new Vector2(p.c.x,p.c.z),s.q)>80){memo.Add(s.name+": missing");continue;}
                bool deep=s.region=="City2";float apron=Mathf.Sqrt(dx*dx+dz*dz), blend=deep?19:5, maxCut=deep?6.65f:2.6f;
                float ex=Mathf.Abs(p.rx.x)*p.ex+Mathf.Abs(p.fz.x)*p.ez+apron+blend,ez=Mathf.Abs(p.rx.z)*p.ex+Mathf.Abs(p.fz.z)*p.ez+apron+blend;
                var bb=new Bounds(p.c,new Vector3(2*ex+2*dx,22,2*ez+2*dz));
                var faces=new List<Face>();
                foreach(var mf in surfaces){
                    var render=mf.GetComponent<Renderer>();if(!render.bounds.Intersects(bb))continue;var m=mf.sharedMesh;
                    using(var md=MeshUtility.AcquireReadOnlyMeshData(m))using(var vv=new Unity.Collections.NativeArray<Vector3>(m.vertexCount,Unity.Collections.Allocator.Temp)){
                        var data=md[0];data.GetVertices(vv);var va=vv.ToArray();for(int k=0;k<va.Length;k++)va[k]=mf.transform.TransformPoint(va[k]);
                        for(int sub=0;sub<m.subMeshCount;sub++){var desc=data.GetSubMesh(sub);if(desc.topology!=MeshTopology.Triangles)continue;
                            using(var ia=new Unity.Collections.NativeArray<int>(desc.indexCount,Unity.Collections.Allocator.Temp)){
                                data.GetIndices(ia,sub,true);for(int k=0;k+2<ia.Length;k+=3){var a=va[ia[k]];var b=va[ia[k+1]];var c=va[ia[k+2]];
                                    var box=new Bounds(a,Vector3.zero);box.Encapsulate(b);box.Encapsulate(c);if(box.Intersects(bb))faces.Add(new Face{a=a,b=b,c=c,owner=mf.name});}
                            }}
                    }}
                var why=new Dictionary<string,int>();int covered=0,changed=0;float biggest=0;
                void protect(string name){why.TryGetValue(name,out var k);why[name]=k+1;}
                for(int iz=Mathf.Max(0,Mathf.FloorToInt((p.c.z-ez-o.z)/dz));iz<=Mathf.Min(n-1,Mathf.CeilToInt((p.c.z+ez-o.z)/dz));iz++)
                for(int ix=Mathf.Max(0,Mathf.FloorToInt((p.c.x-ex-o.x)/dx));ix<=Mathf.Min(n-1,Mathf.CeilToInt((p.c.x+ex-o.x)/dx));ix++){
                    float x=o.x+ix*dx,z=o.z+iz*dz;var d=new Vector3(x-p.c.x,0,z-p.c.z);
                    float u=Mathf.Max(0,Mathf.Abs(Vector3.Dot(d,p.rx))-p.ex),v=Mathf.Max(0,Mathf.Abs(Vector3.Dot(d,p.fz))-p.ez),dist=Mathf.Sqrt(u*u+v*v);
                    if(dist>apron+blend||td.IsHole(Mathf.Min(n-2,ix),Mathf.Min(n-2,iz)))continue;
                    float h=o.y+old[iz,ix]*height,range=.045f+Mathf.Max(0,dist-apron)*(deep?.36f:.55f),target=Mathf.Clamp(h,p.y-range,p.y+range);
                    if(Mathf.Abs(target-h)<.035f||h-target>maxCut||target-h>2.65f)continue;
                    float low=Mathf.Min(h,target)-.12f,high=Mathf.Max(h,target)+.3f;
                    var pt=new Vector3(x,(low+high)*.5f,z);var eb=new Vector3(dx-.005f,(high-low)*.5f,dz-.005f);
                    // Every point whose interpolated height can change lies inside this column. Terrain and this site's
                    // own shell are expected; protect every other enabled solid in the actual swept slab.
                    var hit=Physics.OverlapBox(pt,eb,Quaternion.identity,~0,QueryTriggerInteraction.Ignore)
                          .FirstOrDefault(cc=>cc&&!(cc is TerrainCollider)&&cc.gameObject.scene==sc&&!cc.transform.IsChildOf(p.owner));
                    if(hit){protect(hit.name);covered++;continue;}
                    var ff=faces.FindIndex(f=>FaceInColumn(f,x,z,eb.x,eb.z,low,high));if(ff>=0){protect(faces[ff].owner);covered++;continue;}
                    edit[iz*n+ix]=Mathf.Clamp01((target-o.y)/height);changed++;biggest=Mathf.Max(biggest,Mathf.Abs(target-h));
                }
                memo.Add(string.Format("{0}: {1} vertices, max {2:F2}m, protected {3} [{4}]",s.name,changed,biggest,covered,string.Join(", ",why.OrderByDescending(k=>k.Value).Take(4).Select(k=>k.Key+":"+k.Value))));
            }
            if(apply&&edit.Count>0){
                int lx=edit.Keys.Min(i=>i%n),hx=edit.Keys.Max(i=>i%n),lz=edit.Keys.Min(i=>i/n),hz=edit.Keys.Max(i=>i/n);
                var patch=td.GetHeights(lx,lz,hx-lx+1,hz-lz+1);foreach(var e in edit)patch[e.Key/n-lz,e.Key%n-lx]=e.Value;
                Undo.RegisterCompleteObjectUndo(td,"Repair four verified facade contacts");td.SetHeights(lx,lz,patch);t.Flush();EditorUtility.SetDirty(td);AssetDatabase.SaveAssetIfDirty(td);
            }
            return "Fine facade "+(apply?"APPLY":"audit")+"; total "+edit.Count+"; "+string.Join("; ",memo);
        }

        static string Run(bool apply)
        {
            var scene=SceneManager.GetActiveScene();
            if(Application.isPlaying||scene.path!=ScenePath) throw new InvalidOperationException("Open SovietCity in Edit Mode first.");
            Transform at(string p){var parts=p.Split('/');var root=scene.GetRootGameObjects().FirstOrDefault(g=>g.name==parts[0]);return !root?null:parts.Length==1?root.transform:root.transform.Find(p.Substring(parts[0].Length+1));}
            var tg=at("Environment/Terrain");var tt=tg?tg.GetComponent<Terrain>():null;
            if(!tt||!tt.terrainData||AssetDatabase.GetAssetPath(tt.terrainData)!=DataPath)throw new InvalidOperationException("Unexpected terrain; nothing changed.");
            var td=tt.terrainData; int n=td.heightmapResolution; var size=td.size; var o=tt.transform.position;
            float dx=size.x/(n-1),dz=size.z/(n-1);
            var before=td.GetHeights(0,0,n,n); var mask=new bool[n,n];
            var bands=new Dictionary<int,Range>();var pads=new List<Pad>();var skipped=new List<string>();
            var edges=new List<string>();var examples=new List<string>();int dynamic=0,unfit=0,tilted=0;
            void add(Transform t) {if(!t || !t.gameObject.activeInHierarchy)return;if(Dynamic(t)){dynamic++;return;}var p=Foot(t);if(p!=null)pads.Add(p);else unfit++;}
            foreach(string k in new[]{"City1","City2","City3"}) {var g=at("Environment/"+k);if(g)foreach(Transform t in g)if(t.name.StartsWith("rus_build_",StringComparison.Ordinal))add(t);}
            var yards=at("Environment/Yards");if(yards)foreach(Transform yard in yards){var houses=yard.Find("Houses");if(houses)foreach(Transform h in houses)if(h.name.StartsWith("rus_build_",StringComparison.Ordinal))add(h);}
            var ps=at("Environment/PrivateSector");if(ps)foreach(Transform plot in ps){var yard=plot.Find("Yard");if(yard)foreach(Transform h in yard)if(h.name.StartsWith("House_",StringComparison.Ordinal)||h.name=="Garage"||h.name=="Shed"||h.name=="Outhouse")add(h);}
            // Protect the complete terrain interpolation cell of every road, including sidewalks and shoulders.
            // Triangle bounding boxes are conservative: loss of a few optional pad points is preferable to a lane change.
            void mark(float ax,float bx,float az,float bz){
                int xa=Mathf.Clamp(Mathf.FloorToInt((ax-o.x)/dx),0,n-1),xb=Mathf.Clamp(Mathf.CeilToInt((bx-o.x)/dx),0,n-1);
                int za=Mathf.Clamp(Mathf.FloorToInt((az-o.z)/dz),0,n-1),zb=Mathf.Clamp(Mathf.CeilToInt((bz-o.z)/dz),0,n-1);
                for(int z=za;z<=zb;z++)for(int x=xa;x<=xb;x++)mask[z,x]=true;
            }
            foreach(string loc in roads){var root=at(loc);if(!root)continue;
                foreach(var mf in root.GetComponentsInChildren<MeshFilter>()){var mesh=mf.sharedMesh;if(!mesh)continue;
                    if(!mesh.isReadable){var r=mf.GetComponent<Renderer>();if(r){var b=r.bounds;mark(b.min.x,b.max.x,b.min.z,b.max.z);}continue;}
                    var v=mesh.vertices;var ix=mesh.triangles;for(int i=0;i<v.Length;i++)v[i]=mf.transform.TransformPoint(v[i]);
                    for(int i=0;i+2<ix.Length;i+=3){var a=v[ix[i]];var b=v[ix[i+1]];var c=v[ix[i+2]];
                        mark(Mathf.Min(a.x,Mathf.Min(b.x,c.x)),Mathf.Max(a.x,Mathf.Max(b.x,c.x)),Mathf.Min(a.z,Mathf.Min(b.z,c.z)),Mathf.Max(a.z,Mathf.Max(b.z,c.z)));}
                }}
            var water=at("Environment/water");var wc=water?water.GetComponent<Collider>():null;if(wc){var b=wc.bounds;mark(b.min.x,b.max.x,b.min.z,b.max.z);}
            int badPads=0,blocked=0,conflict=0,held=0,terrainChanges=0;
            float maxGap=0,maxBurial=0,peakEdit=0;
            float height(Vector3 w)=>o.y+tt.SampleHeight(w);
            bool deepSite(Pad p)=>p.owner.name=="rus_build_5et_05 (4)" && p.owner.parent && p.owner.parent.name=="City2"
                && Mathf.Abs(p.c.x-1735f)<20f && Mathf.Abs(p.c.z-527f)<20f;
            // Cut the one independently confirmed buried City2 facade, but never undermine a neighbour's collider.
            // Protect a one-cell margin through mark(); large terrain/whole-scene bounds are not contact props.
            Physics.SyncTransforms();
            foreach(var p in pads.Where(deepSite)){
                var seen=Physics.OverlapBox(p.c,new Vector3(p.ex+28f,14f,p.ez+28f),p.owner.rotation,~0,QueryTriggerInteraction.Ignore);
                foreach(var c in seen){if(!c||c is TerrainCollider||c.transform.IsChildOf(p.owner)||c.gameObject.scene!=scene)continue;
                    var b=c.bounds;if(b.size.x>240||b.size.z>240||b.max.y<p.c.y-5f||b.min.y>p.c.y+8f)continue;
                    mark(b.min.x,b.max.x,b.min.z,b.max.z);}
            }
            var deepCells=new HashSet<int>();
            foreach(var p in pads){
                float gap=0,burial=0;float low=float.MaxValue,high=float.MinValue;
                int uN=Mathf.Max(2,Mathf.CeilToInt(2*p.ex/3)),vN=Mathf.Max(2,Mathf.CeilToInt(2*p.ez/3));
                for(int u=0;u<=uN;u++)for(int v=0;v<=vN;v++){if(u!=0&&u!=uN&&v!=0&&v!=vN)continue;
                    var pt=p.c+p.rx*Mathf.Lerp(-p.ex,p.ex,(float)u/uN)+p.fz*Mathf.Lerp(-p.ez,p.ez,(float)v/vN);
                    float g=p.c.y-height(pt);gap=Mathf.Max(gap,g);burial=Mathf.Max(burial,-g);low=Mathf.Min(low,g);high=Mathf.Max(high,g);}
                maxGap=Mathf.Max(maxGap,gap);maxBurial=Mathf.Max(maxBurial,burial);
                if(gap>.14f||burial>.32f){badPads++;if(examples.Count<8)examples.Add(p.owner.name+" +"+gap.ToString("F2")+"/-"+burial.ToString("F2"));}
                // Reject uncertain bases / steep banks in entirety; no limitless cutting a slope or filling a basement.
                bool deep=deepSite(p);
                if(high>2.8f||low< (deep?-6.65f:-2.8f)||high-low>(deep?7f:3.6f)){tilted++;if(skipped.Count<6)skipped.Add(p.owner.name);continue;}
                float collar=Mathf.Max(dx,dz)*1.44f, blend=deep?19f:4f;
                float ex=Mathf.Abs(p.rx.x)*p.ex+Mathf.Abs(p.fz.x)*p.ez+collar+blend,ez=Mathf.Abs(p.rx.z)*p.ex+Mathf.Abs(p.fz.z)*p.ez+collar+blend;
                for(int z=Mathf.Max(0,Mathf.FloorToInt((p.c.z-ez-o.z)/dz));z<=Mathf.Min(n-1,Mathf.CeilToInt((p.c.z+ez-o.z)/dz));z++)
                for(int x=Mathf.Max(0,Mathf.FloorToInt((p.c.x-ex-o.x)/dx));x<=Mathf.Min(n-1,Mathf.CeilToInt((p.c.x+ex-o.x)/dx));x++){
                    var d=new Vector3(o.x+x*dx-p.c.x,0,o.z+z*dz-p.c.z);
                    float du=Mathf.Max(0,Mathf.Abs(Vector3.Dot(d,p.rx))-p.ex),dv=Mathf.Max(0,Mathf.Abs(Vector3.Dot(d,p.fz))-p.ez);
                    float dist=Mathf.Sqrt(du*du+dv*dv);
                    if(dist>collar+blend)continue;
                    if(mask[z,x]){blocked++;continue;}
                    if(td.IsHole(Mathf.Min(x,n-2),Mathf.Min(z,n-2)))continue;
                    float spread=.07f+Mathf.Max(0,dist-collar)*(deep?.36f:.69f);
                    var b=new Range(p.y-spread,p.y+spread);int k=z*n+x;if(deep)deepCells.Add(k);
                    if(bands.TryGetValue(k,out var old)){b.low=Mathf.Max(b.low,old.low);b.high=Mathf.Min(b.high,old.high);}bands[k]=b;
                }
            }
            var after=(float[,])before.Clone();int lx=n,lz=n,hx=0,hz=0;
            foreach(var e in bands){
                var r=e.Value;if(r.low>r.high){conflict++;continue;}
                int x=e.Key%n,z=e.Key/n;float y=o.y+size.y*before[z,x];float target=Mathf.Clamp(y,r.low,r.high);
                float diff=Mathf.Abs(target-y);
                if(diff<.03f)continue;if(diff>(deepCells.Contains(e.Key)&&target<y?6.65f:2.8f)){held++;continue;}
                after[z,x]=Mathf.Clamp01((target-o.y)/size.y);peakEdit=Mathf.Max(peakEdit,diff);terrainChanges++;
                lx=Math.Min(lx,x);hx=Math.Max(hx,x);lz=Math.Min(lz,z);hz=Math.Max(hz,z);
            }
            if(apply&&terrainChanges>0){
                Undo.RegisterCompleteObjectUndo(td,"Repair SovietCity building contact");
                var patch=new float[hz-lz+1,hx-lx+1];for(int z=lz;z<=hz;z++)for(int x=lx;x<=hx;x++)patch[z-lz,x-lx]=after[z,x];
                td.SetHeights(lx,lz,patch);tt.Flush();EditorUtility.SetDirty(td);AssetDatabase.SaveAssetIfDirty(td);
            }
            int stripChecks=0,stripDefects=0,stripUncertain=0,stripMeshes=0,verticesChanged=0;float worstEdge=0f;
            var road=at("Environment/Roads");
            var meshes=road?road.GetComponentsInChildren<MeshFilter>():Array.Empty<MeshFilter>();
            var use=meshes.Where(m=>m.sharedMesh).GroupBy(m=>m.sharedMesh).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var mf in meshes){
                var mesh=mf.sharedMesh;var nm=mf.name;
                bool walk=nm=="SidewalkL"||nm=="SidewalkR",shoulder=nm=="ShoulderL"||nm=="ShoulderR";
                if((!walk&&!shoulder)||!mesh||!mesh.isReadable||use[mesh]!=1||AssetDatabase.GetAssetPath(mesh)!=RoadPath)continue;
                int cols=walk?3:4;var v=mesh.vertices;if(v.Length%(2*cols)!=0)continue;bool dirty=false;
                for(int i=0;i<v.Length;i+=2*cols){
                    int ia=i+cols-1,ib=i+2*cols-1;
                    var a=mf.transform.TransformPoint(v[ia]);var b=mf.transform.TransformPoint(v[ib]);
                    var ta=mf.transform.TransformPoint(v[ia-1]);var tb=mf.transform.TransformPoint(v[ib-1]);
                    if(Vector2.Distance(new Vector2(a.x,a.z),new Vector2(ta.x,ta.z))>.32f||Vector2.Distance(new Vector2(b.x,b.z),new Vector2(tb.x,tb.z))>.32f||ta.y-a.y<.35f||tb.y-b.y<.35f||Vector3.Distance(a,b)<.01f)continue;
                    var len=Vector2.Distance(new Vector2(a.x,a.z),new Vector2(b.x,b.z));if(len>45)continue;
                    int count=Math.Max(2,Mathf.CeilToInt(len/.75f));float gap=0;
                    for(int j=0;j<=count;j++){var pt=Vector3.Lerp(a,b,(float)j/count);gap=Mathf.Max(gap,pt.y-height(pt));}stripChecks++;
                    if(gap<=.07f)continue;
                    stripDefects++;worstEdge=Mathf.Max(worstEdge,gap);if(edges.Count<4)edges.Add(mf.transform.parent.name+"/"+nm+":"+gap.ToString("F2"));
                    if(gap>2.8f){stripUncertain++;continue;}
                    // Only the two bottom return vertices: NO change to the curb lip, shoulder top, lane or walkable deck.
                    v[ia]=mf.transform.InverseTransformPoint(a-Vector3.up*(gap+.06f));v[ib]=mf.transform.InverseTransformPoint(b-Vector3.up*(gap+.06f));
                    verticesChanged+=2;dirty=true;
                }
                if(dirty){stripMeshes++;if(apply){Undo.RegisterCompleteObjectUndo(mesh,"Close SovietCity roadside skirt");mesh.vertices=v;mesh.RecalculateBounds();EditorUtility.SetDirty(mesh);}}
            }
            if(apply&&stripMeshes>0){var main=AssetDatabase.LoadMainAssetAtPath(RoadPath);if(main){EditorUtility.SetDirty(main);AssetDatabase.SaveAssetIfDirty(main);}}
            return string.Format("Contact {0}: terrain {1}, grid {2}, cell {3:F2}m. Candidates {4}, protected dynamic {5}, unsuitable {6}; bad footprints {7}, worst gap/burial +{8:F2}/-{9:F2}m, steep/ambiguous {10} [{11}]. Terrain vertices {12}, biggest delta {13:F2}m, protected samples {14}, conflicts {15}, extreme cells held {16}. Road skirt segments {17}, open {18}, large/manual {19}, meshes {20}, bottom vertices {21}, worst gap {22:F2}m. Examples: {23}; roads: {24}.",
                apply?"APPLY":"AUDIT",td.size,n,dx,pads.Count,dynamic,unfit,badPads,maxGap,maxBurial,tilted,string.Join(", ",skipped),terrainChanges,peakEdit,blocked,conflict,held,stripChecks,stripDefects,stripUncertain,stripMeshes,verticesChanged,worstEdge,string.Join(", ",examples),string.Join(", ",edges));
        }
    }
}