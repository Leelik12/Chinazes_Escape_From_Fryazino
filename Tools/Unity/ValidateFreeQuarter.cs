// Edit-mode audit for the west FreeQuarter; execute this method body via Unity MCP.
// Read-only: no bakes, plays, editor scene changes, or populated runtime caches.
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (Application.isPlaying || scene.path!="Assets/Scenes/SovietCity.unity") return "NOT RUN: open SovietCity in Edit mode.";
var env=GameObject.Find("Environment"); if(!env || env.scene!=scene) return "NOT RUN: Environment missing.";
var report=new System.Text.StringBuilder();var issues=new System.Collections.Generic.List<string>();
System.Action<string> detail=s=>{if(issues.Count<24)issues.Add(s);};
System.Func<Vector3,string> at=p=>string.Format("{0:F1}/{1:F1}",p.x,p.z);
var ntr=env.transform.Find("RoadNetwork"); var net=ntr?ntr.GetComponent<RacingProject.Enemy.RoadNetwork>():null;
if(!net || net.Roads==null)return "NOT RUN: RoadNetwork missing.";
var roads=new System.Collections.Generic.List<RacingProject.Enemy.RoadNetwork.Road>();
var indices=new System.Collections.Generic.List<int>();
for(int i=0;i<net.Roads.Length;i++){var r=net.Roads[i];if(r!=null && r.name!=null && r.name.StartsWith("FreeQuarter",System.StringComparison.OrdinalIgnoreCase)){roads.Add(r);indices.Add(i);}}
if(roads.Count==0)return "NOT RUN: no serialized FreeQuarter* roads; nothing inferred from bare terrain.";
var outer=env.transform.Find("FreeDriveExpansion");if(!outer)return "NOT RUN: FreeDriveExpansion missing.";
Transform root=outer.Find("FreeQuarter");
if(!root)foreach(Transform child in outer)if(child.name.StartsWith("FreeQuarter",System.StringComparison.OrdinalIgnoreCase)){root=child;break;}
if(!root)return "NOT RUN: FreeQuarter scene root missing.";
var terrains = Terrain.activeTerrains;
System.Func<Vector3,float> ground = p => {
    foreach (var t in terrains) {
        if (t.gameObject.scene != scene || !t.terrainData) continue;
        var td=t.terrainData; var v=p-t.transform.position;
        float u=v.x/td.size.x,w=v.z/td.size.z; if(u<0 || w<0 || u>1 || w>1) continue;
        int n=td.holesResolution;
        if(n>0 && td.IsHole(Mathf.Min(n-1,(int)(u*n)),Mathf.Min(n-1,(int)(w*n)))) return float.NaN;
        return t.transform.position.y+td.GetInterpolatedHeight(u,w);
    }
    return float.NaN;
};
Physics.SyncTransforms();
Transform body=null;
foreach(var go in scene.GetRootGameObjects()) {
    foreach(var tr in go.GetComponentsInChildren<Transform>(true)) if(tr.name=="TahoeColliders") {body=tr;break;}
    if(body)break;
}
if(!body)return report.Append("ROUTES NOT RUN: TahoeColliders absent.").ToString();
var inv=Quaternion.Inverse(body.rotation); var loB=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue); var hiB=-loB; int boxes=0;
foreach(var b in body.GetComponentsInChildren<BoxCollider>(true)) {
    if(!b.enabled || b.isTrigger) continue;
    var e=b.size*0.5f;
    for(int j=0;j<8;j++){var local=b.center+new Vector3((j&1)==0?-e.x:e.x,(j&2)==0?-e.y:e.y,(j&4)==0?-e.z:e.z);var p=inv*(b.transform.TransformPoint(local)-body.position);loB=Vector3.Min(loB,p);hiB=Vector3.Max(hiB,p);}
    boxes++;
}
if(boxes==0)return report.Append("ROUTES NOT RUN: no Tahoe body boxes.").ToString();
var dims=hiB-loB; float width=dims.x,length=dims.z, height=dims.y;
report.AppendFormat("TAHOE world compound proxy: {0:F2}w x {1:F2}l x {2:F2}h m ({3} boxes); clearance adds 0.10m/side, starts 0.35m above pavement.\n",width,length,height,boxes);

int roadArea=UnityEngine.AI.NavMesh.GetAreaFromName("Road"),carID=0;bool gotCar=false;
for(int k=0;k<UnityEngine.AI.NavMesh.GetSettingsCount();k++){int id=UnityEngine.AI.NavMesh.GetSettingsByIndex(k).agentTypeID;if(UnityEngine.AI.NavMesh.GetSettingsNameFromID(id)=="Car"){carID=id;gotCar=true;break;}}
var roadFilter=new UnityEngine.AI.NavMeshQueryFilter{agentTypeID=carID,areaMask=(roadArea>=0?1<<roadArea:0)};
var allFilter=new UnityEngine.AI.NavMeshQueryFilter{agentTypeID=carID,areaMask=UnityEngine.AI.NavMesh.AllAreas};
if(!gotCar || roadArea<0)return report.Append("NOT RUN: missing Car agent or Road navigation area.").ToString();
var oldRoad=env.transform.Find("Roads");
var surfaces=new System.Collections.Generic.HashSet<Collider>();
foreach(var c in root.GetComponentsInChildren<Collider>()){
    if(!c.enabled||c.isTrigger||c.attachedRigidbody)continue;
    for(var t=c.transform;t && t!=root;t=t.parent){
        string name=t.name.ToLowerInvariant();
        if(name=="carriageways" || name=="roadsurfaces" || name=="drivablesurfaces" || name.StartsWith("asphalt") || name.StartsWith("pavement") || name=="drivableplazas"){
            surfaces.Add(c);break;
        }
    }
}
foreach(var c in (oldRoad?oldRoad.GetComponentsInChildren<Collider>():new Collider[0]))if(c.enabled&&!c.isTrigger&&(c.name=="Asphalt" || c.name.StartsWith("Shoulder",System.StringComparison.Ordinal)))surfaces.Add(c);
var legacyPave=new System.Collections.Generic.HashSet<Collider>();
var fd=GameObject.Find("SovietCityFreeDrive");if(fd && fd.scene==scene)foreach(var c in fd.GetComponentsInChildren<Collider>()){
    if(!c.enabled||c.isTrigger||c.attachedRigidbody || !c.name.StartsWith("Pavement_",System.StringComparison.OrdinalIgnoreCase))continue;
    legacyPave.Add(c);surfaces.Add(c);
}
int localSurfaces=0;foreach(var c in surfaces)if(c.transform.IsChildOf(root))localSurfaces++;
if(localSurfaces==0)return report.Append("NOT RUN: no identified FreeQuarter carriageway colliders, cannot treat arbitrary terrain as a paved route.").ToString();
System.Func<Vector3,float> pave=p=>{
    float best=float.MaxValue,y=float.NaN;
    foreach(var h in Physics.RaycastAll(p+Vector3.up*2,Vector3.down,4,~0,QueryTriggerInteraction.Ignore)){
        if(!surfaces.Contains(h.collider) || h.normal.y<.7f)continue;
        float err=Mathf.Abs(h.point.y-p.y);if(err<best){best=err;y=h.point.y;}
    }return y;
};
System.Func<Vector3,Vector3,Vector3,float> param=(p,a,b)=>{
    var d=new Vector2(b.x-a.x,b.z-a.z);return Mathf.Clamp01(Vector2.Dot(d,new Vector2(p.x-a.x,p.z-a.z))/Mathf.Max(.000001f,d.sqrMagnitude));
};
System.Func<Vector3,Vector3,float> dist=(a,b)=>new Vector2(a.x-b.x,a.z-b.z).magnitude;
int liftedNavProbes=0;
System.Func<Vector3,Vector3,bool> navSnap=(p,q)=> {float dy=Mathf.Abs(p.y-q.y);if(dy<.8f)return true;bool accepted=dy<=1.1f && dist(p,q)<=.5f;if(accepted)liftedNavProbes++;return accepted;};
System.Func<Vector3,UnityEngine.AI.NavMeshQueryFilter,float,bool> navAnchor=(p,f,r)=>{
    UnityEngine.AI.NavMeshHit hit;return UnityEngine.AI.NavMesh.SamplePosition(p,out hit,r,f) && navSnap(p,hit.position);
};
// Negative = no path, positive = actual polygon path length. Separate from the lane lookup.
System.Func<Vector3,Vector3,UnityEngine.AI.NavMeshQueryFilter,float,float> navLength=(a,b,f,snap)=>{
    UnityEngine.AI.NavMeshHit h1,h2;
    if(!UnityEngine.AI.NavMesh.SamplePosition(a,out h1,snap,f)||!UnityEngine.AI.NavMesh.SamplePosition(b,out h2,snap,f))return -1f;
    if(snap<=2.1f && (!navSnap(a,h1.position)||!navSnap(b,h2.position)))return -1;
    var path=new UnityEngine.AI.NavMeshPath();
    if(!UnityEngine.AI.NavMesh.CalculatePath(h1.position,h2.position,f,path)||path.status!=UnityEngine.AI.NavMeshPathStatus.PathComplete)return -1;
    float len=0;var pts=path.corners;for(int j=1;j<pts.Length;j++)len+=Vector3.Distance(pts[j-1],pts[j]);return len;
};
var wavePoints=new System.Collections.Generic.List<Transform>();float spawnMin=120f,spawnMax=650f;int initialCount=0;
float spawnLift=float.NaN,unseen=200f;int sightLayers=~0;var emGo=GameObject.Find("General/EnemyManager"); var em=emGo?emGo.GetComponent("EnemyManager"):null;
if(!em)foreach(var top in scene.GetRootGameObjects()){var ms=top.GetComponentsInChildren<MonoBehaviour>();foreach(var m in ms)if(m && m.GetType().FullName=="RacingProject.Enemy.EnemyManager"){em=m;break;}if(em)break;}
if(em && em.gameObject.scene==scene){
    var so=new UnityEditor.SerializedObject(em);var waves=so.FindProperty("spawnPoints");var init=so.FindProperty("initialSpawnPoints");
    var pp=so.FindProperty("enemyPrefab");var prefab=pp==null?null:pp.objectReferenceValue as GameObject;if(prefab){float low=float.MaxValue;foreach(var wc in prefab.GetComponentsInChildren<WheelCollider>(true)){float bottom=wc.transform.TransformPoint(wc.center).y-prefab.transform.position.y-(wc.radius+wc.suspensionDistance)*Mathf.Abs(wc.transform.lossyScale.y);low=Mathf.Min(low,bottom);}if(low<float.MaxValue)spawnLift=Mathf.Max(.08f,.1f-low);}
    var su=so.FindProperty("spawnUnseenDistance");var sm=so.FindProperty("sightMask");if(su!=null)unseen=su.floatValue;if(sm!=null)sightLayers=sm.intValue;
    var mn=so.FindProperty("spawnMinDistance");var mx=so.FindProperty("spawnMaxDistance");if(mn!=null && mx!=null){spawnMin=mn.floatValue;spawnMax=mx.floatValue;}
    var initial=new System.Collections.Generic.HashSet<Transform>();
    if(init!=null && init.isArray)for(int j=0;j<init.arraySize;j++){var t=init.GetArrayElementAtIndex(j).objectReferenceValue as Transform;if(t)initial.Add(t);}
    initialCount=initial.Count;
    if(waves!=null && waves.isArray)for(int j=0;j<waves.arraySize;j++){var t=waves.GetArrayElementAtIndex(j).objectReferenceValue as Transform;if(t && t.gameObject.scene==scene && !initial.Contains(t) && !wavePoints.Contains(t))wavePoints.Add(t);}
}
// Topology: register both an approach ending at an arterial and an existing road ending on an interior new road.
var links=new System.Collections.Generic.List<int>[net.Roads.Length];for(int i=0;i<links.Length;i++)links[i]=new System.Collections.Generic.List<int>();
var portals=new System.Collections.Generic.List<Vector3>(); var legacyLinks=new System.Collections.Generic.HashSet<int>();
for(int i=0;i<net.Roads.Length;i++){var rr=net.Roads[i];if(rr==null||rr.points==null||rr.points.Length<2)continue;
    for(int k=0;k<2;k++){var p=rr.points[k==0?0:rr.points.Length-1];
        for(int r=0;r<net.Roads.Length;r++){
            if(r==i || (!indices.Contains(i) && !indices.Contains(r)))continue;
            var other=net.Roads[r];if(other==null||other.points==null)continue;float best=2.1f,dy=float.MaxValue;Vector3 q=p;
            for(int j=1;j<other.points.Length;j++){var a=other.points[j-1];var b=other.points[j];var candidate=Vector3.Lerp(a,b,param(p,a,b));float xz=dist(p,candidate);
                if(xz<best && Mathf.Abs(candidate.y-p.y)<=.5f){q=candidate;best=xz;dy=Mathf.Abs(candidate.y-p.y);}
            }
            if(best>2.0f||dy>.5f)continue;
            if(!links[i].Contains(r))links[i].Add(r);if(!links[r].Contains(i))links[r].Add(i);
            if(indices.Contains(i)!=indices.Contains(r) && !float.IsNaN(pave(q)) && !portals.Exists(x=>dist(x,q)<8f))portals.Add(q);
        }
    }
}
var visited=new System.Collections.Generic.HashSet<int>();var queue=new System.Collections.Generic.Queue<int>();
foreach(int i in indices){var r=net.Roads[i]; if(r.points==null||r.points.Length<2)continue;
    for(int k=0;k<2;k++){var p=r.points[k==0?0:r.points.Length-1];foreach(var h in Physics.RaycastAll(p+Vector3.up*2,Vector3.down,4,~0,QueryTriggerInteraction.Ignore)){
        if(!legacyPave.Contains(h.collider) || h.normal.y<.70f || Mathf.Abs(h.point.y-p.y)>.5f)continue;
        legacyLinks.Add(i);if(!portals.Exists(x=>dist(x,p)<8f))portals.Add(p);break;
    }}
}
foreach(int i in legacyLinks){visited.Add(i);queue.Enqueue(i);}
for(int i=0;i<links.Length;i++)if(!indices.Contains(i) && links[i].Count>0){queue.Enqueue(i);visited.Add(i);}
while(queue.Count>0){int i=queue.Dequeue();foreach(var ix in links[i])if(visited.Add(ix))queue.Enqueue(ix);}
int connected=0;foreach(int i in indices)if(visited.Contains(i))connected++;
report.AppendFormat("GRAPH: {0}/{1} new roads connect to existing network; distinct physical entrances={2}; from serialized centerline joins or overlap with a legacy paved endpoint, not a Play Mode claim. Spawn points: {3} wave, {4} initial excluded; preferred ring {5:F0}-{6:F0}m.\n",connected,roads.Count,portals.Count,wavePoints.Count,initialCount,spawnMin,spawnMax);
// Drive footprint: use whole world-scale body and three ground lines. A pole, tree or closed world wall must not disappear as a mere trigger.
var poseFlags=new System.Collections.Generic.Dictionary<string,int>();
System.Func<Vector3,Vector3,string> pose=(p,forward)=>{
    var f=forward;f.y=0; if(f.sqrMagnitude<.0001f)return "zero tangent";f.Normalize();var right=Vector3.Cross(Vector3.up,f);float wheel=width*.42f;
    var l=p-right*wheel;var r=p+right*wheel;float yl=pave(l),y=pave(p),yr=pave(r);
    if(float.IsNaN(yl)||float.IsNaN(y)||float.IsNaN(yr))return "missing pavement (wheel/centre)";
    if(ground(l)>yl+.08f || ground(p)>y+.08f || ground(r)>yr+.08f)return "terrain over pavement >8cm";
    if(Mathf.Atan2(Mathf.Abs(yr-yl),wheel*2f)*Mathf.Rad2Deg>10f)return "crossfall >10deg";
    p.y=y;
    float grade=forward.y/Mathf.Max(.001f,new Vector2(forward.x,forward.z).magnitude);
    // Probe pavement ahead and behind as well, so the body pitches with the actual carriageway.
    var a=p-f*1.35f;var b=p+f*1.35f;a.y-=grade*1.35f;b.y+=grade*1.35f;
    float ya=pave(a),yb=pave(b);if(!float.IsNaN(ya)&&!float.IsNaN(yb))grade=(yb-ya)/2.70f;
    if(Mathf.Atan(Mathf.Abs(grade))*Mathf.Rad2Deg>16f)return "longitudinal grade >16deg";
    var fw=(f+Vector3.up*grade).normalized;var up=Vector3.Cross(fw,right+Vector3.up*((yr-yl)/(2*wheel))).normalized;var rot=Quaternion.LookRotation(fw,up);
    foreach(var cb in Physics.OverlapBox(p+up*(.35f+height*.5f),new Vector3(width*.5f+.10f,height*.5f,length*.5f),rot,~0,QueryTriggerInteraction.Ignore)){
        if(cb.gameObject.scene!=scene || cb.transform.IsChildOf(body) || cb.attachedRigidbody || !cb.enabled)continue;return "blocked:"+cb.name;
    }return "";
};
System.Func<RacingProject.Enemy.RoadNetwork.Road,Vector3,Vector3[]> nearestFrame=(r,p)=>{
    float best=float.MaxValue;var pt=p;var dir=Vector3.forward;for(int j=1;j<r.points.Length;j++){var a=r.points[j-1];var b=r.points[j];var q=Vector3.Lerp(a,b,param(p,a,b));float d=dist(q,p);if(d<best){best=d;pt=q;dir=b-a;}}return new[]{pt,dir};
};
var targets=new System.Collections.Generic.Dictionary<string,Vector3>();var posePass=new System.Collections.Generic.HashSet<string>();var navPass=new System.Collections.Generic.HashSet<string>();
int idx=0;bool liveLookup=false;
foreach(var r in roads){
    if(r.points==null||r.points.Length<2){report.AppendLine(r.name+" NOT RUN: no polyline.");idx++;continue;}
    var pts=r.points;var arc=new float[pts.Length];for(int j=1;j<pts.Length;j++)arc[j]=arc[j-1]+Vector3.Distance(pts[j-1],pts[j]);
    float total=arc[arc.Length-1];if(total<1f||total>5000 ||float.IsNaN(total)){report.AppendLine(r.name+" NOT RUN: invalid length");idx++;continue;}
    System.Func<float,Vector3[]> frame=d=>{int lo=0,hi=arc.Length-1;while(hi-lo>1){int m=(lo+hi)>>1;if(arc[m]<=d)lo=m;else hi=m;}return new[]{Vector3.Lerp(pts[lo],pts[hi],Mathf.InverseLerp(arc[lo],arc[hi],d)),pts[hi]-pts[lo]};};
    targets[r.name]=frame(total*.5f)[0];int stations=Mathf.CeilToInt(total/3f)+1, bad=0, acceptedLookup=0;
    for(int i=0;i<stations;i++){
        var fr=frame(total*i/(stations-1));var fail=pose(fr[0],fr[1]);
        if(fail!=""){bad++;if(!poseFlags.ContainsKey(fail))poseFlags[fail]=0;poseFlags[fail]++;if(bad<=2)detail(r.name+" "+fail+" "+at(fr[0]));}
    }
    bool measuredWidth=r.halfWidth*2>=width+.2f;if(bad==0 && measuredWidth)posePass.Add(r.name);
    int intervals=Mathf.Max(1,Mathf.CeilToInt(total/22f)),roadAnchor=0,allAnchor=0,roadLinks=0,allLinks=0;
    Vector3 prev=Vector3.zero;float ds=total/intervals;
    for(int i=0;i<=intervals;i++){
        var p=frame(ds*i)[0];if(navAnchor(p,roadFilter,1.8f))roadAnchor++;else if(i==0||i==intervals||i%4==0)detail(r.name+" no local Road NavMesh "+at(p));
        if(navAnchor(p,allFilter,1.8f))allAnchor++;
        Vector3 lane,f;float half;
        if(net.Nearest(p,16f,out lane,out f,out half)){liveLookup=true;if(dist(lane,p)<.36 && Mathf.Abs(lane.y-p.y)<.65f && half>=width*.5f+.10f)acceptedLookup++;}
        if(i>0){float a=navLength(prev,p,roadFilter,1.8f),b=navLength(prev,p,allFilter,1.8f);float limit=ds*1.55f+3;
            if(a>=0 && a<=limit)roadLinks++;else if(i==1||i==intervals||i%4==0)detail(r.name+" incomplete/detour Road link ending "+at(p));
            if(b>=0&&b<=limit)allLinks++;
        }prev=p;
    }
    if(roadLinks==intervals&&roadAnchor==intervals+1)navPass.Add(r.name);
    report.AppendFormat("{0}: length {1:F1}m, width {2:F1}m, Tahoe clear {3}/{4}, nominal width {5}; Car+Road anchors {6}/{7}, links {8}/{9}; AllAreas anchors {10}/{7}, links {11}/{9}; RoadNetwork.Nearest edit cache {12}/{7}.\n",r.name,total,r.halfWidth*2,stations-bad,stations,measuredWidth?"OK":"TOO NARROW",roadAnchor,intervals+1,roadLinks,intervals,allAnchor,allLinks,acceptedLookup);idx++;
}
if(!liveLookup)report.AppendLine("RoadNetwork edit-mode spatial cache cold; per-lane runtime Nearest not measured. Serialized joins above; RoadNetwork.Awake rebuilds cache in Play.");
if(poseFlags.Count>0)foreach(var kv in poseFlags)report.AppendFormat("  {0}: {1} stations\n",kv.Key,kv.Value);
var survey=root.Find("Survey");int gateOK=0,padOK=0,approachOK=0;var gatePoints=new System.Collections.Generic.Dictionary<string,Vector3>();
if(!survey)report.AppendLine("Survey missing: gates/pads NOT RUN.");
else{
    foreach(string tag in new[]{"SouthGate","NorthGate","A1","A2","A3","B1","B2","B3"}){
        var m=survey.Find(tag);if(!m){report.AppendLine(tag+" NOT RUN: marker missing");continue;}
        var p=m.position;float shortest=float.MaxValue;Vector3 near=p,dir=Vector3.forward;RacingProject.Enemy.RoadNetwork.Road rd=null;
        foreach(var r in roads){if(r.points==null||r.points.Length<2)continue;var ff=nearestFrame(r,p);var d=dist(ff[0],p);if(d<shortest){shortest=d;near=ff[0];dir=ff[1];rd=r;}}
        if(rd==null){report.AppendLine(tag+" NOT RUN: no route");continue;}
        if(tag.EndsWith("Gate")){
            gatePoints[tag]=near;int clear=0;var hv=new Vector3(dir.x,0,dir.z).normalized;
            for(int j=-1;j<=1;j++){var fr=nearestFrame(rd,near+hv*length*.65f*j);if(pose(fr[0],fr[1])=="")clear++;}
            bool n=navAnchor(near,roadFilter,1.8f);if(clear==3 && shortest<=2.0f && n)gateOK++;
            if(clear!=3 || shortest>2.0f || !n)detail(tag+" gate check at "+at(p));
            report.AppendFormat("  {0}: gate -> {1}, offset {2:F2}m, Tahoe entry/centre/exit {3}/3, Car+Road {4}.\n",tag,rd.name,shortest,clear,n);
        }else{
            // The six markers are occupied building plots, not automobile lanes. Measure the terrain, not a fictional drive through a wall.
            int hits=0;float mn=float.MaxValue,mx=-float.MaxValue;for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++){float y=ground(p+new Vector3(x*3,0,z*3));if(!float.IsNaN(y)){hits++;mn=Mathf.Min(y,mn);mx=Mathf.Max(y,mx);}}
            bool stage=hits==9 && mx-mn<.45f;if(stage)padOK++;
            targets["plot "+tag+" frontage"]=near;
            var curb=pose(near,dir);bool frontage=curb==""&&navAnchor(near,roadFilter,1.8f);if(frontage)approachOK++;
            report.AppendFormat("  {0}: 6x6m plot terrain {1}/9, relief {2:F2}m; nearest frontage {3} @ {4:F1}m, drive+AI {5}.\n",tag,hits,hits>0?mx-mn:0,rd.name,shortest,frontage);
        }
    }
}
var cityRoad=System.Array.Find(net.Roads,r=>r!=null && r.name=="Road2#0");
if(gatePoints.ContainsKey("NorthGate") && cityRoad!=null && cityRoad.points!=null && cityRoad.points.Length>1){
    var anchor=nearestFrame(cityRoad,new Vector3(618.928f,26.647f,1311.964f))[0];
    float rr=navLength(gatePoints["NorthGate"],anchor,roadFilter,1.8f),ar=navLength(gatePoints["NorthGate"],anchor,allFilter,1.8f);
    report.AppendFormat("  NorthGate -> authored Road2 via local tie-in @ {0}: filtered Road path {1:F1}m, all areas {2:F1}m; -1=unavailable. Geometry via ExistingG separately checked.\n",at(anchor),rr,ar);
}
// EnemyManager spawns at the stored transform. A high marker may fall to the road:
// report that route independently, NEVER silently count it as a valid immediate spawn.
var landing=new System.Collections.Generic.Dictionary<Transform,Vector3>();var landingName=new System.Collections.Generic.Dictionary<Transform,string>();
foreach(var t in wavePoints){float y=-10000;string hitName="";foreach(var h in Physics.RaycastAll(t.position+Vector3.up*.25f,Vector3.down,120,~0,QueryTriggerInteraction.Ignore)){
    if(h.collider.gameObject.scene!=scene || h.collider.attachedRigidbody || h.normal.y<.55f || h.point.y<=y)continue;y=h.point.y;hitName=h.collider.name;
}
if(y>-9999){landing[t]=new Vector3(t.position.x,y,t.position.z);landingName[t]=hitName;}
}
int uncovered=0;var needs=new System.Collections.Generic.List<Vector3>();int interior=0,interiorPreferred=0,interiorRedundant=0;
foreach(var target in targets){
    var pts=new System.Collections.Generic.List<Transform>();foreach(var t in wavePoints){float d=Vector3.Distance(t.position,target.Value);if(d>=spawnMin && d<=spawnMax)pts.Add(t);}
    int preferred=pts.Count;if(pts.Count==0)pts.AddRange(wavePoints);pts.Sort((a,b)=>Vector3.SqrMagnitude(a.position-target.Value).CompareTo(Vector3.SqrMagnitude(b.position-target.Value)));
    int use=Mathf.Min(3,pts.Count),roadReach=0,anyReach=0,landedReach=0;string firstFrom="-";
    for(int j=0;j<use;j++){float road=navLength(pts[j].position,target.Value,roadFilter,25f);float any=road>=0?road:navLength(pts[j].position,target.Value,allFilter,10f);if(landing.ContainsKey(pts[j])){var landed=landing[pts[j]];if(navLength(landed,target.Value,roadFilter,25f)>=0 || navLength(landed,target.Value,allFilter,10f)>=0)landedReach++;}
        if(road>=0)roadReach++;if(any>=0){anyReach++;if(firstFrom=="-")firstFrom=pts[j].name;}}
    if(preferred==0 || anyReach==0){uncovered++;needs.Add(target.Value);}
    if(target.Key.StartsWith("plot ")){interior++;if(preferred>0&&anyReach>0)interiorPreferred++;if(preferred>=2&&anyReach>=2)interiorRedundant++;}
    report.AppendFormat("  chase -> {0}: preferred sources {1}, tested {2}, immediate Road {3}/{2}, immediate incl fallback {4}/{2}, after grounding {6}/{2}, example {5}.\n",target.Key,preferred,use,roadReach,anyReach,firstFrom,landedReach);
}
report.AppendFormat("PURSUER COVERAGE: interior frontages with a preferred, reachable actual source {0}/{1}; with 2+ {2}/{1}; all tested goals lacking immediate preferred access {3}/{4}. Height projection is diagnostic, not equivalent to a safe spawn.\n",interiorPreferred,interior,interiorRedundant,uncovered,targets.Count);
foreach(var t in wavePoints)if(landing.ContainsKey(t)){var l=landing[t];report.AppendFormat("  {0} stored {1},y={2:F1}: first solid {3}, drop {4:F1}m.\n",t.name,at(t.position),t.position.y,landingName[t],t.position.y-l.y);}
// Advisory only: never write transforms. If needed, look for one verified open, non-junction spawn per approach.
if(needs.Count>0){
    var proposed=new System.Collections.Generic.List<Vector3>();
    foreach(string approachName in new[]{"FreeQuarter_SouthLink","FreeQuarter_NorthLink"}){
        var rr=roads.Find(v=>v.name==approachName);if(rr==null||rr.points==null||rr.points.Length<2)continue;
        float best=-1f;Vector3 bestP=Vector3.zero;float bestYaw=0;int bestCovered=0;
        var ring=roads.Find(v=>v.name=="FreeQuarter_Ring");if(ring==null||ring.points==null||ring.points.Length<2)continue;
        var pts=rr.points;float total=0;for(int j=1;j<pts.Length;j++)total+=Vector3.Distance(pts[j-1],pts[j]);float run=0,last=-100f;
        for(int j=1;j<pts.Length;j++){
            run+=Vector3.Distance(pts[j-1],pts[j]);if(run<22||total-run<22||run-last<16)continue;last=run;
            var p=pts[j];var f=pts[j]-pts[j-1];var v=new Vector3(f.x,0,f.z).normalized;
            var into=nearestFrame(ring,p)[0]-p;if(Vector3.Dot(v,into)<0){f=-f;v=-v;}
            if(Mathf.Abs(f.y)>.15f*new Vector2(f.x,f.z).magnitude || proposed.Exists(q=>dist(q,p)<110f))continue;
            if(portals.Exists(q=>dist(q,p)<19f))continue;
            if(gatePoints.ContainsKey("SouthGate")&&dist(p,gatePoints["SouthGate"])<18 || gatePoints.ContainsKey("NorthGate")&&dist(p,gatePoints["NorthGate"])<18)continue;
            if(!navAnchor(p,roadFilter,1.8f) || pose(p,f)!="")continue;float clear=0;
            foreach(float d in new[]{-9f,9f}){var q=nearestFrame(rr,p+v*d);if(pose(q[0],q[1])=="")clear++;}if(clear<2)continue;
            int n=0;float clearance=0;foreach(var t in needs){float dd=Vector3.Distance(p,t);if(dd<spawnMin||dd>spawnMax)continue;bool hidden=dd>unseen || Physics.Linecast(t+Vector3.up*2.5f,p+Vector3.up*((float.IsNaN(spawnLift)?1f:spawnLift)+1.5f),sightLayers,QueryTriggerInteraction.Ignore);if(!hidden||navLength(p,t,roadFilter,1.8f)<0)continue;n++;clearance+=dd>unseen?1f:0f;}
            float score=n*5f+clearance;if(n>0&&score>best){best=score;bestCovered=n;bestP=p;bestYaw=Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360f);}
        }
        if(best>=0){proposed.Add(bestP);var y=pave(bestP);report.AppendFormat("  Candidate only: {0} XZ={1} surfaceY={2:F2}, suggested root Y={3}, yaw={4:F0}, covers {5}/{6} lacking goals; clear road, approach and egress, not placed.\n",approachName,at(bestP),y,float.IsNaN(spawnLift)?"UNMEASURED":(y+spawnLift).ToString("F2"),bestYaw,bestCovered,needs.Count);}
        else report.AppendLine("  No verified candidate along "+approachName+"; do not place blind.");
    }
}
foreach(var want in new[]{"FreeQuarter_Ring","FreeQuarter_Market","FreeQuarter_SouthLink","FreeQuarter_NorthLink","FreeQuarter_ExistingG","FreeQuarter_Service"})if(!targets.ContainsKey(want))report.AppendLine("EXPECTED ROUTE MISSING: "+want);
report.AppendFormat("SUMMARY: physically clear routes {0}/{1}; preferred Car+Road links complete on {2}/{1}; gates {3}/2; usable sampled construction plots {4}/6; road frontage {5}/6. Not an FPS or live chase playtest.\n",posePass.Count,roads.Count,navPass.Count,gateOK,padOK,approachOK);
report.AppendLine("NavMesh vertical warning: "+liftedNavProbes+" accepted samples/calls with 0.8–1.1m Y difference and <=0.5m XZ; actual path and physical surface checked separately.");foreach(var s in issues)report.AppendLine("  "+s);return report.ToString();

