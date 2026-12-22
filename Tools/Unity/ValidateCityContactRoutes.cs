// Edit-mode audit, no saves, bakes, scene switches or temporary objects.
// Run the contents with the project's Unity execute_code tool (C#6); returns text.
// Physical corridor is tested with the authored Tahoe body, not a NavMesh agent.
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (Application.isPlaying || scene.path != "Assets/Scenes/SovietCity.unity")
    return "NOT RUN: open SovietCity in Edit mode.";
var env = GameObject.Find("Environment"); if (env == null) return "NOT RUN: missing Environment.";
var report = new System.Text.StringBuilder();
var faults = new System.Collections.Generic.List<string>();
System.Action<string> note = s => { if (faults.Count < 15) faults.Add(s); };
System.Func<Vector3,string> at = p => string.Format("{0:F1}/{1:F1}",p.x,p.z);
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
// Physical wall profile, not renderer AABBs (which include roof overhangs).
// A negative delta is burial; large burial is reported separately from daylight below the wall.
int belowFloor=0; float maxBelowFloor=0;
int houses=0, measured=0, probes=0, largeBurial=0, noTerrain=0, floatHouses=0, unsupported=0, limited=0;
float maxGap=0, maxBurial=0;
var counts = new System.Collections.Generic.Dictionary<string,int>();
var worst = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<float,string>>();
var buried = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<float,string>>();
var stack = new System.Collections.Generic.Stack<Transform>(); stack.Push(env.transform);
var district=env.transform.Find("FreeDriveExpansion/FreightStation"); var yardsurface=district?district.Find("Carriageways/AsphaltAndAprons"):null;var apron=yardsurface?yardsurface.GetComponent<MeshCollider>():null;
while(stack.Count>0) {
    var tr=stack.Pop(); if(!tr.gameObject.activeInHierarchy) continue;
    string n=tr.name; bool panel = n.StartsWith("rus_build_2et_") || n.StartsWith("rus_build_4et_") || n.StartsWith("rus_build_5et_") || n.StartsWith("rus_build_9et_");
    bool cottage=(n.StartsWith("House_Wood") || n.StartsWith("House_Brick") || n.StartsWith("Shed") || n.StartsWith("Garage")) && tr.parent && tr.parent.name=="Yard";
    bool warehouse=district && tr.parent && tr.parent.name=="FreightBuildings" && tr.IsChildOf(district) && (n=="Dispatch_StationDepot" || n=="SortingHall" || n=="TransferWarehouse" || n=="EastWarehouse");
    if(!panel && !cottage && !warehouse) { for(int i=0;i<tr.childCount;i++) stack.Push(tr.GetChild(i)); continue; }
    houses++; string family=panel?"panel":(cottage?"private":"freight");
    if(!counts.ContainsKey(family)) counts[family]=0; counts[family]++;
    Collider wall=null; Bounds local=new Bounds();
    float bestArea=0;
    foreach(var c in tr.GetComponentsInChildren<Collider>()) {
        if(!c.enabled || c.isTrigger || c.attachedRigidbody || !c.gameObject.activeInHierarchy) continue;
        var box=c as BoxCollider; var mesh=c as MeshCollider;
        if(!box && (!mesh || !mesh.sharedMesh)) continue;
        var b=box?new Bounds(box.center,box.size):mesh.sharedMesh.bounds;
        var sx=c.transform.TransformVector(Vector3.right*b.size.x).magnitude;
        var sz=c.transform.TransformVector(Vector3.forward*b.size.z).magnitude;
        if(sx<1.6f || sz<1.6f || c.transform.TransformVector(Vector3.up*b.size.y).magnitude<0.7f || Mathf.Abs(Vector3.Dot(c.transform.up,Vector3.up))<0.995f) continue;
        // Prefer the declared body box of a panel building over a render-derived mesh.
        float area=sx*sz*((panel && box)?100f:1f);
        if(area>bestArea){bestArea=area;wall=c;local=b;}
    }
    if(!wall){unsupported++; continue;}
    var cf=wall.transform;
    float baseY=cf.TransformPoint(new Vector3(local.center.x,local.min.y,local.center.z)).y;
    int accepted=0; bool missing=false; float hi=-10000f,lo=10000f; Vector3 worstP=tr.position, deepP=tr.position;
    for(int side=0;side<4;side++) for(int j=0;j<3;j++) {
        float s=(j+1)*0.25f; var a=local.center; a.y=local.min.y; var dir=Vector3.zero;
        if(side<2) {a.x=side==0?local.min.x:local.max.x; a.z=Mathf.Lerp(local.min.z,local.max.z,s);dir=side==0?cf.right:-cf.right;}
        else {a.z=side==2?local.min.z:local.max.z; a.x=Mathf.Lerp(local.min.x,local.max.x,s);dir=side==2?cf.forward:-cf.forward;}
        var p=cf.TransformPoint(a);dir.y=0;dir.Normalize();
        if(!(wall is BoxCollider)) {
            var origin=new Vector3(p.x,baseY+0.20f,p.z)-dir*0.50f;
            RaycastHit hit;
            if(!wall.Raycast(new Ray(origin, dir),out hit, 0.6f+Mathf.Max(wall.bounds.size.x,wall.bounds.size.z))) continue;
            p=hit.point;
        }
        p+=dir*0.08f;
        float g=ground(p); if(warehouse && apron){RaycastHit hit; if(apron.Raycast(new Ray(new Vector3(p.x,baseY+4f,p.z),Vector3.down),out hit,8f))g=float.IsNaN(g)?hit.point.y:Mathf.Max(g,hit.point.y);}
        if(float.IsNaN(g)){missing=true;noTerrain++;continue;}
        float delta=baseY-g; if(delta>hi){hi=delta;worstP=p;} if(delta<lo){lo=delta;deepP=p;} accepted++; probes++;
    }
    if(accepted<4){unsupported++; continue;}
    if(accepted<12 || missing) limited++;
    measured++; maxGap=Mathf.Max(maxGap,hi);maxBurial=Mathf.Max(maxBurial,-lo);
    if(hi>0.20f){floatHouses++;worst.Add(new System.Collections.Generic.KeyValuePair<float,string>(hi,n+" @ "+at(worstP)));}
    float plinth=(cottage && n.StartsWith("House_"))?Mathf.Max(0,tr.position.y-baseY):0f; float overfloor=-lo-plinth;
    if(overfloor>0.75f)belowFloor++; maxBelowFloor=Mathf.Max(maxBelowFloor,overfloor);
    if(lo < -0.75f){largeBurial++;buried.Add(new System.Collections.Generic.KeyValuePair<float,string>(-lo,n+" @ "+at(deepP)+" (max exposed "+hi.ToString("F2")+"m, "+wall.GetType().Name+")"));}
}
report.AppendFormat("WALL/terrain: buildings={0}, measured={1}, partialIncluded={2}, unmeasured={3}, samples={4}, hole/offTerrain={5}; buildings with daylight >0.20m={6}, worst={7:F2}m; buried >0.75m={8}, deepest={9:F2}m.\n",houses,measured,limited,unsupported,probes,noTerrain,floatHouses,maxGap,largeBurial,maxBurial);
report.AppendFormat("  Ground >0.75m above expected footing (house pivot discounts authored plinth): {0}, worst {1:F2}m. Freight contact uses higher of apron and terrain.\n",belowFloor,maxBelowFloor);
foreach(var kv in counts) report.AppendFormat(" {0}={1}",kv.Key,kv.Value);
report.AppendLine(); worst.Sort((x,y)=>y.Key.CompareTo(x.Key));
for(int i=0;i<Mathf.Min(worst.Count,3);i++) report.AppendFormat(" gap {0:F2}m {1}\n",worst[i].Key,worst[i].Value);
buried.Sort((x,y)=>y.Key.CompareTo(x.Key));
for(int i=0;i<Mathf.Min(buried.Count,3);i++) report.AppendFormat(" burial {0:F2}m {1}\n",buried[i].Key,buried[i].Value);
// Compute envelope from the actual authored compound colliders in their orientation.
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
var nr=env.transform.Find("RoadNetwork"); var net=nr?nr.GetComponent<RacingProject.Enemy.RoadNetwork>():null;
var freight=env.transform.Find("FreeDriveExpansion/FreightStation/Carriageways");
if(!net || net.Roads==null || !freight)return report.Append("FREIGHT ROUTES NOT RUN: missing RoadNetwork or FreightStation/Carriageways.").ToString();
var oldRoads=env.transform.Find("Roads");
System.Func<Collider,bool> pavement=c=>(c.transform.IsChildOf(freight) || (oldRoads && c.transform.IsChildOf(oldRoads) && c.name=="Asphalt"));
System.Func<Vector3,float> roadY=p=>{
    float result=float.NaN, best=float.MaxValue;
    foreach(var h in Physics.RaycastAll(p+Vector3.up*2f,Vector3.down,4f,~0,QueryTriggerInteraction.Ignore)){
        if(h.collider.gameObject.scene!=scene || h.normal.y<0.70f || !pavement(h.collider)) continue;
        float err=Mathf.Abs(h.point.y-p.y); if(err<best){best=err;result=h.point.y;}
    }
    return result;
};
var carFilter = new UnityEngine.AI.NavMeshQueryFilter(); bool foundCar=false;
for(int k=0;k<UnityEngine.AI.NavMesh.GetSettingsCount();k++){var id=UnityEngine.AI.NavMesh.GetSettingsByIndex(k).agentTypeID;if(UnityEngine.AI.NavMesh.GetSettingsNameFromID(id)=="Car"){carFilter.agentTypeID=id;carFilter.areaMask=UnityEngine.AI.NavMesh.AllAreas;foundCar=true;break;}}
var routeNames=new[]{"FreightStation_Main","FreightStation_Service"};
foreach(string rn in routeNames){
    var r=System.Array.Find(net.Roads,x=>x!=null && x.name==rn);
    if(r==null || r.points==null || r.points.Length<2){report.AppendLine(rn+" NOT RUN: absent / too few points");continue;}
    var pts=r.points; float pathLen=0; var arc=new float[pts.Length]; for(int i=1;i<pts.Length;i++){pathLen+=Vector3.Distance(pts[i-1],pts[i]);arc[i]=pathLen;}
    if(pathLen<1f || float.IsNaN(pathLen) || pathLen>5000f){report.AppendLine(rn+" NOT RUN: invalid length");continue;}
    int N=Mathf.CeilToInt(pathLen/3f);int seg=0, missing=0, missingStations=0, blocked=0, gradeFails=0, camberFails=0, submerged=0;
    float worstGrade=0f,worstCamber=0f,upTerrain=0; bool hasPrev=false; Vector3 prev=Vector3.zero;
    for(int i=0;i<=N;i++){
        float s=pathLen*i/N; while(seg<arc.Length-2 && arc[seg+1]<=s) seg++;
        var fwd=pts[seg+1]-pts[seg]; var hFwd=new Vector3(fwd.x,0,fwd.z).normalized;
        if(hFwd.sqrMagnitude<0.90f){missingStations++;hasPrev=false;note(rn+" collapsed segment "+seg);continue;}
        var p=Vector3.Lerp(pts[seg],pts[seg+1],Mathf.InverseLerp(arc[seg],arc[seg+1],s));
        var right=Vector3.Cross(Vector3.up,hFwd);float wheel=width*0.42f;
        var lp=p-right*wheel;var rp=p+right*wheel; float a=roadY(lp),b=roadY(p),c=roadY(rp);
        int no=(float.IsNaN(a)?1:0)+(float.IsNaN(b)?1:0)+(float.IsNaN(c)?1:0);
        if(no!=0){missing+=no;missingStations++;hasPrev=false;if(missingStations<=2)note(rn+" no pavement @ "+at(p));continue;}
        p.y=b; float over=0f;var tw=new[]{ground(lp)-a,ground(p)-b,ground(rp)-c};
        foreach(float d in tw) if(!float.IsNaN(d)) over=Mathf.Max(over,d);
        if(over>0.08f)submerged++;upTerrain=Mathf.Max(upTerrain,over);
        float tilt=Mathf.Atan2(Mathf.Abs(c-a),2f*wheel)*Mathf.Rad2Deg;worstCamber=Mathf.Max(worstCamber,tilt);if(tilt>10f)camberFails++;
        float grade=fwd.y/Mathf.Max(0.01f,new Vector2(fwd.x,fwd.z).magnitude);
        if(hasPrev){float horizontal=new Vector2(p.x-prev.x,p.z-prev.z).magnitude;grade=(p.y-prev.y)/Mathf.Max(0.01f,horizontal);float deg=Mathf.Atan(Mathf.Abs(grade))*Mathf.Rad2Deg;worstGrade=Mathf.Max(worstGrade,deg);if(deg>16f)gradeFails++;}
        prev=p;hasPrev=true;
        var f=(hFwd+Vector3.up*grade).normalized;
        var roadRight=right+Vector3.up*((c-a)/(wheel*2f));var up=Vector3.Cross(f,roadRight).normalized;
        var rotation=Quaternion.LookRotation(f,up);
        // Keep pavement and terrain in the test: a buckled seam can obstruct the actual body.
        var centre=p+up*(0.35f+height*0.5f); string blocker=null;
        foreach(var cb in Physics.OverlapBox(centre,new Vector3(width*0.5f+0.10f,height*0.5f,length*0.5f),rotation,~0,QueryTriggerInteraction.Ignore)){
            if(cb.gameObject.scene!=scene || !cb.enabled || cb.transform.IsChildOf(body) || cb.attachedRigidbody || !cb.gameObject.activeInHierarchy)continue;
            blocker=cb.name;break;
        }
        if(blocker!=null){blocked++;if(blocked<=2)note(rn+" blocked by "+blocker+" @ "+at(p));}
    }
    int joints=0;var joins=new Vector3[2]; 
    for(int end=0;end<2;end++){
        var p=pts[end==0?0:pts.Length-1];float best=float.MaxValue,dy=float.MaxValue;Vector3 nearest=p;string dest="none";
        foreach(var other in net.Roads){
            if(other==null || other.points==null || (rn=="FreightStation_Main"?other.name!="Road2#0":other.name!="FreightStation_Main"))continue;
            for(int j=1;j<other.points.Length;j++){var A=other.points[j-1];var B=other.points[j];var v=new Vector2(B.x-A.x,B.z-A.z);var rel=new Vector2(p.x-A.x,p.z-A.z);
                float t=Mathf.Clamp01(Vector2.Dot(rel,v)/Mathf.Max(0.00001f,v.sqrMagnitude));var q=Vector3.Lerp(A,B,t);
                float dxz=new Vector2(q.x-p.x,q.z-p.z).magnitude;if(dxz<best){best=dxz;dy=Mathf.Abs(q.y-p.y);dest=other.name;nearest=q;}
            }
        }
        joins[end]=nearest; bool ok=best<=2.0f && dy<=0.35f && !float.IsNaN(roadY(nearest));
        if(ok)joints++;
        if(dest=="none")report.AppendFormat("  {0} end{1}: missing required target road\n",rn,end+1);
        else report.AppendFormat("  {0} end{1} -> {2}: xz {3:F2}m / dy {4:F2}m / {5}\n",rn,end+1,dest,best,dy,ok?"OK":"CHECK");
    }
    float joinedApart=new Vector2(joins[1].x-joins[0].x,joins[1].z-joins[0].z).magnitude;
    bool envelope=r.halfWidth*2f>=width+0.2f;
    bool passed=missingStations==0 && blocked==0 && submerged==0 && gradeFails==0 && camberFails==0 && joints==2 && joinedApart>length && envelope;
    report.AppendFormat("{0}: {1}; {2:F1}m, authored {3:F2}m wide; {4} stations <=3m; missing pavement {5}/{6} rays ({7} stations); obstructed {8}; terrain >8cm above pavement {9}, worst {10:F2}m; peak grade {11:F1}deg (>16: {12}), camber {13:F1}deg (>10: {14}); joins {15}/2, {16:F1}m apart.\n",rn,passed?"PASS":"CHECK",pathLen,r.halfWidth*2,N+1,missing,(N+1)*3,missingStations,blocked,submerged,upTerrain,worstGrade,gradeFails,worstCamber,camberFails,joints,joinedApart);
    // Separate AI evidence. CalculatePath on just the endpoints could silently detour around the entire district.
    if(!foundCar){report.AppendLine("  Car NavMesh NOT RUN: no Car build profile.");continue;}
    int meshOK=0,adjOK=0,atCount=0,navNotes=0;bool prevNavValid=false;var prevNav=new Vector3();float prevS=0;
    var path=new UnityEngine.AI.NavMeshPath();int ns=Mathf.CeilToInt(pathLen/25f);seg=0;
    for(int i=0;i<=ns;i++){
        float s=pathLen*i/ns;while(seg<arc.Length-2 && arc[seg+1]<=s)seg++;
        var p=Vector3.Lerp(pts[seg],pts[seg+1],Mathf.InverseLerp(arc[seg],arc[seg+1],s));
        UnityEngine.AI.NavMeshHit hit;
        bool valid=UnityEngine.AI.NavMesh.SamplePosition(p,out hit,1.5f,carFilter) && Mathf.Abs(hit.position.y-p.y)<0.65f;
        if(!valid && navNotes<3){note(rn+" missing Car NavMesh anchor @ "+at(p));navNotes++;}
        if(valid){meshOK++;if(prevNavValid && UnityEngine.AI.NavMesh.CalculatePath(prevNav,hit.position,carFilter,path) && path.status==UnityEngine.AI.NavMeshPathStatus.PathComplete){
            float len=0;var corners=path.corners;for(int j=1;j<corners.Length;j++)len+=Vector3.Distance(corners[j],corners[j-1]);
            if(len<=(s-prevS)*1.5f+3f)adjOK++;
        } prevNav=hit.position;}
        prevNavValid=valid;prevS=s;atCount++;
    }
    report.AppendFormat("  AI existing Car NavMesh, separate from physics: anchors {0}/{1}; consecutive complete non-detour links {2}/{3}.\n",meshOK,atCount,adjOK,atCount-1);
}
foreach(var s in faults)report.AppendLine("  "+s);
return report.ToString();

