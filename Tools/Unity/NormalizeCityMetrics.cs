// SovietCity, live Editor MCP snippet. Run in Edit Mode BEFORE the terrain seating pass.
// Scene units are deliberate: VolgaCar uses scale 2 (Tahoe chassis 3.80 x 9.80).
// Published house kit is 0.35; the existing city art standard is 1.5 times that;
// yard furniture is 2x. Do not change vehicle, source prefabs, terrain or road meshes.
var sc = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if (Application.isPlaying || sc.path != "Assets/Scenes/SovietCity.unity") return "WRONG scene/mode, no edits";
var env = GameObject.Find("Environment"); var terrain = Terrain.activeTerrain;
if (!env || !terrain || !env.transform.Find("Roads")) return "MISSING terrain/roads, no edits";
var objects = new System.Collections.Generic.List<Transform>();
foreach (var n in new[]{"City1","City2","City3","City1SmallEnvironment","City2SmallEnvironment"}) {
    var district=env.transform.Find(n); if (district==null) continue;
    foreach (Transform t in district) objects.Add(t);
}
objects.Sort((a,b)=>{int i=string.CompareOrdinal(a.parent.name,b.parent.name);return i==0?a.GetSiblingIndex().CompareTo(b.GetSiblingIndex()):i;});
var report = new System.Text.StringBuilder(); int inspected=0, conform=0, fixedHomes=0, fixedProps=0, blocked=0, moved=0; float maxShift=0;
var terrainOrigin=terrain.transform.position; var terrainSize=terrain.terrainData.size;
System.Func<Vector3,float> ground=p=>terrain.SampleHeight(p)+terrainOrigin.y;
var offsets=new System.Collections.Generic.List<Vector2>(); offsets.Add(Vector2.zero);
foreach (float radius in new[]{3f,6f,9f,12f,15f,18f,24f,30f,36f}) for(int i=0;i<12;i++){float a=i*Mathf.PI/6f;offsets.Add(radius*new Vector2(Mathf.Cos(a),Mathf.Sin(a)));}
Physics.SyncTransforms();
// Some purely visual trees, kiosks and street props have NO collision; do not engulf them.
var visualOnly = new System.Collections.Generic.List<MeshRenderer>();
foreach(var r in env.GetComponentsInChildren<MeshRenderer>()) {
    if(!r.enabled || r.bounds.size.y < .65f || r.GetComponentInParent<Terrain>() || r.GetComponent<Collider>())continue;
    if(r.transform.IsChildOf(env.transform.Find("Roads")))continue;
    visualOnly.Add(r);
}
// Narrow phase matters here: the bounds of Wires_Road2 span ~1.5 km although
// most lots are nowhere near one of its thin cables.
var vv=new System.Collections.Generic.Dictionary<MeshRenderer,Vector3[]>();
var tt=new System.Collections.Generic.Dictionary<MeshRenderer,int[]>();
System.Func<Vector3,Vector3,Vector3,Vector3,Vector3,bool> axisSep=(a,b,c,h,axis)=>{
 float pa=Vector3.Dot(a,axis),pb=Vector3.Dot(b,axis),pc=Vector3.Dot(c,axis);
 float r=Mathf.Abs(axis.x)*h.x+Mathf.Abs(axis.y)*h.y+Mathf.Abs(axis.z)*h.z;
 return Mathf.Min(pa,Mathf.Min(pb,pc))>r || Mathf.Max(pa,Mathf.Max(pb,pc)) < -r;
};
System.Func<MeshRenderer,Vector3,Vector3,Quaternion,bool> geomHit=(mr,cWorld,half,rot)=>{
 Vector3[] verts; int[] ids;
 if(!vv.TryGetValue(mr,out verts)){
  var mf=mr.GetComponent<MeshFilter>();if(!mf||!mf.sharedMesh)return true;
  try {verts=mf.sharedMesh.vertices;ids=mf.sharedMesh.triangles;} catch(System.Exception){return true;}
  if(ids==null||ids.Length<3)return true;var mx=mf.transform.localToWorldMatrix;
  for(int j=0;j<verts.Length;j++)verts[j]=mx.MultiplyPoint3x4(verts[j]);vv[mr]=verts;tt[mr]=ids;
 } else ids=tt[mr];
 var ir=Quaternion.Inverse(rot);
 for(int j=0;j+2<ids.Length;j+=3){
  var a=ir*(verts[ids[j]]-cWorld);var b=ir*(verts[ids[j+1]]-cWorld);var c=ir*(verts[ids[j+2]]-cWorld);
  if((a.x>half.x&&b.x>half.x&&c.x>half.x)||(a.x< -half.x&&b.x< -half.x&&c.x< -half.x)||
     (a.z>half.z&&b.z>half.z&&c.z>half.z)||(a.z< -half.z&&b.z< -half.z&&c.z< -half.z)||
     (a.y>half.y&&b.y>half.y&&c.y>half.y)||(a.y< -half.y&&b.y< -half.y&&c.y< -half.y))continue;
  var ab=b-a;var bc=c-b;var ca=a-c;
  if(axisSep(a,b,c,half,Vector3.Cross(ab,bc)))continue;
  if(axisSep(a,b,c,half,Vector3.Cross(ab,Vector3.right))||axisSep(a,b,c,half,Vector3.Cross(ab,Vector3.up))||axisSep(a,b,c,half,Vector3.Cross(ab,Vector3.forward))||
     axisSep(a,b,c,half,Vector3.Cross(bc,Vector3.right))||axisSep(a,b,c,half,Vector3.Cross(bc,Vector3.up))||axisSep(a,b,c,half,Vector3.Cross(bc,Vector3.forward))||
     axisSep(a,b,c,half,Vector3.Cross(ca,Vector3.right))||axisSep(a,b,c,half,Vector3.Cross(ca,Vector3.up))||axisSep(a,b,c,half,Vector3.Cross(ca,Vector3.forward)))continue;
  return true;
 }
 return false;
};
// Track detached roof antennas, facade scorch and apartment fire FX that are intentionally
// outside the prefab hierarchy. Only move a fixture if its anchor is on the house shell.
var anchors=new System.Collections.Generic.Dictionary<Transform,Vector3>();
var ph=env.transform.Find("LevelDressing/PanelHouses");
if(ph)foreach(Transform x in ph)anchors[x]=x.position;
var cf=env.transform.Find("CityFires");if(cf)foreach(Transform group in cf)if(group.name.StartsWith("ApartmentFire_"))
    foreach(Transform x in group)if(x.name=="Fire")anchors[x]=x.position-x.forward*.8f;
var flags=env.transform.Find("CityLife/Flags");if(flags)foreach(Transform fl in flags){
 var pole=fl.Find("Pole"); if(pole) {var r=pole.GetComponent<Renderer>();if(r)anchors[fl]=new Vector3(r.bounds.center.x,r.bounds.min.y,r.bounds.center.z);}}
int fixedPitch=0,carried=0;
foreach(var t in objects){
    string srcPath=UnityEditor.PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
    if(string.IsNullOrEmpty(srcPath)||UnityEditor.PrefabUtility.GetNearestPrefabInstanceRoot(t.gameObject)!=t.gameObject)continue;
    var file=System.IO.Path.GetFileNameWithoutExtension(srcPath);
    bool home=srcPath.StartsWith("Assets/Content/Buildings/russian_buildings/prefabs/buildings/rus_build_",System.StringComparison.Ordinal)
         && System.Text.RegularExpressions.Regex.IsMatch(file,@"^rus_build_[2459]et_");
    bool prop=srcPath.StartsWith("Assets/Content/SmallEnvironment/Road props for games/Prefabs/",System.StringComparison.Ordinal)
        && ((t.parent.name=="City3" && (file=="Benche"||file=="Urn"||file=="Urn_2")) || ((t.parent.name=="City1SmallEnvironment"||t.parent.name=="City2SmallEnvironment") && file=="BenchesPrefab"));
    if(!home&&!prop)continue;
    inspected++;
    var src=UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
    Vector3 target=src.transform.localScale*(home?1.5f:2f), old=t.localScale;
    if ((target-old).sqrMagnitude<.0000001f){conform++;continue;}
    var good=home?(Mathf.Abs(old.x-.35f)<.001f || Mathf.Abs(old.x-.4375f)<.001f):Mathf.Abs(old.x-1)<.001f;
    if(!good || (old-Vector3.one*old.x).sqrMagnitude>.000001f || (t.parent.lossyScale-Vector3.one).sqrMagnitude>.000001f
       || Vector3.Dot(t.up,Vector3.up)<(home?.9999f:.98f) || t.GetComponentInChildren<Rigidbody>(true)
       || t.GetComponentsInChildren<MonoBehaviour>(true).Length!=0) {blocked++;report.AppendLine("nonstandard: "+t.parent.name+"/"+t.name);continue;}
    Bounds bb=new Bounds();bool have=false;
    // Calculate tight ROOT-local bounds from mesh local bounds (not world AABB) for yawed blocks.
    foreach(var mf in t.GetComponentsInChildren<MeshFilter>()){
        var mr=mf.GetComponent<MeshRenderer>(); if(!mr||!mr.enabled||!mf.sharedMesh)continue;
        var b=mf.sharedMesh.bounds; var m=t.worldToLocalMatrix*mf.transform.localToWorldMatrix;
        for(int i=0;i<8;i++){var pt=m.MultiplyPoint3x4(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
            if(!have){bb=new Bounds(pt,Vector3.zero);have=true;}else bb.Encapsulate(pt);}
    }
    foreach(var c in t.GetComponentsInChildren<BoxCollider>()){if(!c.enabled||c.isTrigger)continue;
        var m=t.worldToLocalMatrix*c.transform.localToWorldMatrix;
        for(int i=0;i<8;i++){var pt=m.MultiplyPoint3x4(c.center+Vector3.Scale(c.size*.5f,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
            if(!have){bb=new Bounds(pt,Vector3.zero);have=true;}else bb.Encapsulate(pt);}
    }
    if(!have){blocked++;continue;}
    var fixtures=new System.Collections.Generic.Dictionary<Transform,Vector3>();
    if(home){
       var boxes=t.GetComponentsInChildren<BoxCollider>();foreach(var pair in anchors){if(!pair.Key)continue;
         bool on=false;foreach(var bx in boxes){if(bx.enabled && !bx.isTrigger && (bx.ClosestPoint(pair.Value)-pair.Value).sqrMagnitude<.13f*.13f){on=true;break;}}
         if(on)fixtures[pair.Key]=t.InverseTransformPoint(pair.Value);}
    }
    var ignoreFixture=new System.Collections.Generic.HashSet<MeshRenderer>();
    foreach(var fx in fixtures.Keys)foreach(var rr in fx.GetComponentsInChildren<MeshRenderer>())ignoreFixture.Add(rr);
    var basePos=t.position; var scale=target.x; var rotation=t.rotation;
    float best=1e9f; bool chosen=false; var bestPos=basePos;
    var nearVisual=new System.Collections.Generic.List<MeshRenderer>();
    float nearLimit=bb.extents.magnitude*scale+75f;
    foreach(var r in visualOnly)if(r && !r.transform.IsChildOf(t) && !ignoreFixture.Contains(r) && r.bounds.SqrDistance(basePos)<nearLimit*nearLimit)nearVisual.Add(r);
    foreach(var offset in offsets){
        // Keep urban frontage, never migrate buildings across the district or change their facing.
        if(!home&&offset.magnitude>18.1f)break; if(chosen && offset.magnitude>best+1f)break;
        var p=basePos+new Vector3(offset.x,0,offset.y);
        float lo=1e9f,hi=-1e9f; bool fits=true;
        for(int ix=0;ix<=4&&fits;ix++)for(int iz=0;iz<=4;iz++){
            var pt=p+rotation*(new Vector3(Mathf.Lerp(bb.min.x,bb.max.x,ix*.25f)*scale,0,Mathf.Lerp(bb.min.z,bb.max.z,iz*.25f)*scale));
            if(pt.x<terrainOrigin.x || pt.z<terrainOrigin.z || pt.x>terrainOrigin.x+terrainSize.x || pt.z>terrainOrigin.z+terrainSize.z){fits=false;break;}
            float hh=ground(pt);lo=Mathf.Min(lo,hh);hi=Mathf.Max(hi,hh);
        }
        if(!fits || hi-lo>(home?1.5f:.65f))continue;
        // Set the bottom against the lowest footprint sample; no newly floating corners.
        // Keep the lowest physical corner seated even on furniture aligned to a slight slope.
        float bottom=1e9f;
        for(int i=0;i<8;i++){var pt=rotation*((bb.center+Vector3.Scale(bb.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)))*scale);bottom=Mathf.Min(bottom,pt.y);}
        p.y=lo-bottom-.025f;
        var cWorld=p+rotation*(bb.center*scale);
        var half=bb.extents*scale+new Vector3(home?1.5f:.25f,0,home?1.5f:.25f);
        // Include road surfaces and walkways all the way down to the graded plane.
        float yLo=Mathf.Min(lo-1,cWorld.y-half.y-1),yHi=cWorld.y+half.y;
        cWorld.y=(yLo+yHi)*.5f;half.y=(yHi-yLo)*.5f;
        foreach(var hit in Physics.OverlapBox(cWorld,half,rotation,~0,QueryTriggerInteraction.Ignore)){
            if(!hit||hit is TerrainCollider||hit.transform.IsChildOf(t))continue;
            fits=false;break;
        }
        if(!fits)continue;
        foreach(var r in nearVisual){
            var b=r.bounds; var cp=Quaternion.Inverse(rotation)*(b.center-cWorld);
            var rv=rotation*Vector3.right;var fw=rotation*Vector3.forward;
            var ex= b.extents.x*Mathf.Abs(rv.x)+b.extents.z*Mathf.Abs(rv.z);
            var ez= b.extents.x*Mathf.Abs(fw.x)+b.extents.z*Mathf.Abs(fw.z);
            if(Mathf.Abs(cp.y)<=half.y+b.extents.y && Mathf.Abs(cp.x)<=half.x+ex && Mathf.Abs(cp.z)<=half.z+ez && geomHit(r,cWorld,half,rotation)){fits=false;break;}
        }
        if(!fits)continue;
        // Never hop across a road to solve a neighbouring plot's shortage of space.
        if(offset.sqrMagnitude>4f){int steps=Mathf.CeilToInt(offset.magnitude/2f);
           for(int j=1;j<steps&&fits;j++){var sample=Vector3.Lerp(basePos,p,j/(float)steps);sample.y=ground(sample)+2;
             foreach(var hit in Physics.RaycastAll(sample,Vector3.down,8f,~0,QueryTriggerInteraction.Ignore)){
               if(hit.collider.transform.IsChildOf(env.transform.Find("Roads"))){fits=false;break;}}}
        }
        if(!fits)continue;
        float cost=offset.magnitude+(hi-lo)*.5f;
        if(cost<best){best=cost;bestPos=p;chosen=true;}
        if(chosen&&offset==Vector2.zero)break;
    }
    bool pitchOnly=false;
    if(!chosen && home){
       // Dense short sections cannot widen into the street. Preserve the plan exactly;
       // bring floor heights closer to the 0.525 standard without >25% facade distortion.
       float sy=Mathf.Min(target.y,old.x*1.25f); float dy=bb.size.y*(sy-old.y);
       Vector3 top=t.TransformPoint(new Vector3(bb.center.x,bb.max.y,bb.center.z));
       var cap=new Vector3(bb.extents.x*old.x,dy*.5f,bb.extents.z*old.z);
       var cp=top+Vector3.up*(dy*.5f+.02f);
       bool clear=dy>.001f;
       if(clear)foreach(var hit in Physics.OverlapBox(cp,cap,t.rotation,~0,QueryTriggerInteraction.Ignore)){
          if(hit && !hit.transform.IsChildOf(t) && !(hit is TerrainCollider)){clear=false;break;}}
       if(clear)foreach(var rr in nearVisual){
          if(!rr)continue;var rb=rr.bounds;
          if(rb.max.y<=top.y+.02f || rb.min.y>=top.y+dy+.02f)continue;
          if(geomHit(rr,cp,cap,t.rotation)){clear=false;break;}
       }
       if(clear){target=new Vector3(old.x,sy,old.z);bestPos=basePos-Vector3.up*(bb.min.y*(sy-old.y));chosen=true;pitchOnly=true;fixedPitch++;}
    }
    if(!chosen){blocked++;report.AppendLine("kept (clearance/grade): "+t.parent.name+"/"+t.name+" @ "+basePos.ToString("F1"));continue;}
    UnityEditor.Undo.RecordObject(t,"Normalize SovietCity block metrics");
    t.localScale=target;t.position=bestPos;
    // Each seat/bin in a plaza has its own feet; a level group pivot is insufficient
    // on a graded plot. Never change child geometry or horizontal spacing.
    if(prop && file=="BenchesPrefab")foreach(Transform child in t){
       var boxes=child.GetComponentsInChildren<BoxCollider>();float gap=float.PositiveInfinity;
       foreach(var bx in boxes){if(!bx.enabled||bx.isTrigger)continue;
          for(int ix=0;ix<2;ix++)for(int iz=0;iz<2;iz++){
            var v=bx.transform.TransformPoint(bx.center+Vector3.Scale(bx.size*.5f,new Vector3(ix==0?-1:1,-1,iz==0?-1:1)));
            gap=Mathf.Min(gap,v.y-ground(v));}}
       if(!float.IsInfinity(gap)&&Mathf.Abs(gap)>.005f){
          UnityEditor.Undo.RecordObject(child,"Seat courtyard furniture on this lot");child.position-=Vector3.up*(gap+.012f);
          UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(child);UnityEditor.EditorUtility.SetDirty(child);}
    }
    foreach(var fx in fixtures){
       var anchor=anchors[fx.Key];var next=t.TransformPoint(fx.Value);
       UnityEditor.Undo.RecordObject(fx.Key,"Keep dressing seated on normalized house");
       fx.Key.position+=next-anchor;
       if(UnityEditor.PrefabUtility.IsPartOfPrefabInstance(fx.Key.gameObject))UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(fx.Key);
       UnityEditor.EditorUtility.SetDirty(fx.Key);anchors[fx.Key]=next;carried++;
       foreach(var rr in fx.Key.GetComponentsInChildren<MeshRenderer>()){vv.Remove(rr);tt.Remove(rr);}
    }
    foreach(var rr in t.GetComponentsInChildren<MeshRenderer>()){vv.Remove(rr);tt.Remove(rr);}
    UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(t);
    UnityEditor.EditorUtility.SetDirty(t);Physics.SyncTransforms();
    float shift=Vector2.Distance(new Vector2(basePos.x,basePos.z),new Vector2(bestPos.x,bestPos.z));
    if(shift>.01f)moved++;maxShift=Mathf.Max(maxShift,shift);if(home)fixedHomes++;else fixedProps++;
    report.AppendLine("corrected: "+t.parent.name+"/"+t.name+" "+old.ToString("F4")+" -> "+target.ToString("F4")+(pitchOnly?" (floor pitch only)":"")+", XZ shift "+shift.ToString("F1"));
}
if(fixedHomes+fixedProps>0)UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(sc);
return "scanned="+inspected+" existing_standard="+conform+" homes_corrected="+fixedHomes+" props_corrected="+fixedProps+" of_which_pitch_only="+fixedPitch+" carried_fixtures="+carried+" repositioned="+moved+" max_XZ="+maxShift.ToString("F1")+" kept_for_safety="+blocked+"\n"+report.ToString();
