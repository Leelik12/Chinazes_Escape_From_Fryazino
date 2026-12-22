// SovietCity only. Re-seat two already verified outliers, only on solid, vacant ground.
// Not a batch placer: preserves authored heights/orientation, and aborts on ambiguous attachments or drive surfaces.
// Leave APPLY false for preflight; switch to true after reviewing the printed candidates. Caller saves target scene.
const bool APPLY=false;
var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(Application.isPlaying||scene.path!="Assets/Scenes/SovietCity.unity") return "Wrong scene or Play Mode; no changes.";
var env=GameObject.Find("Environment"); var terrain=env.transform.Find("Terrain").GetComponent<Terrain>(); Physics.SyncTransforms();
var result=new System.Text.StringBuilder();var roadsRoot=env.transform.Find("Roads");
var surfaces=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<MeshRenderer>()).Where(r=>r.enabled&&r.bounds.size.magnitude<300).ToArray();
foreach(var site in new[]{new object[]{"City2","rus_build_5et_05 (4)",new Vector2(1735,527),18f},new object[]{"City3","rus_build_5et_02a",new Vector2(473.4f,1640.1f),5f}}){
    var loc=(Vector2)site[2];var maxMove=(float)site[3];var parent=env.transform.Find((string)site[0]);
    var owner=parent.Cast<Transform>().Where(g=>g.name==(string)site[1]).OrderBy(g=>Vector2.Distance(new Vector2(g.position.x,g.position.z),loc)).FirstOrDefault();
    if(!owner||Vector2.Distance(new Vector2(owner.position.x,owner.position.z),loc)>12){result.AppendLine("Unexpected owner; held.");continue;}
    var shell=owner.GetComponents<BoxCollider>().Where(c=>c.enabled&&!c.isTrigger).OrderByDescending(c=>c.size.x*c.size.z).FirstOrDefault();
    if(!shell||owner.GetComponentInChildren<Rigidbody>()){result.AppendLine(owner.name+": unsuitable or dynamic; held.");continue;}
    var basePoint=owner.TransformPoint(shell.center-Vector3.up*shell.size.y*.5f);
    var sx=owner.lossyScale; var hh=Vector3.Scale(shell.size,sx)*.5f; var cc=owner.TransformPoint(shell.center);
    System.Func<Vector3,float> ground=q=>terrain.transform.position.y+terrain.SampleHeight(q);
    var samples=new System.Collections.Generic.List<Vector3>();
    for(int s=0;s<4;s++){var ex=s<2?hh.x:hh.z;var along=s<2?owner.right:owner.forward;var outdir=s<2?owner.forward:owner.right;var ey=s<2?hh.z:hh.x;int n=Mathf.Max(4,Mathf.CeilToInt(ex*2/1.5f));
        for(int i=0;i<=n;i++)samples.Add(basePoint+along*Mathf.Lerp(-ex,ex,(float)i/n)+outdir*((s%2==0?1:-1)*ey));}
    float initialGap=samples.Max(q=>basePoint.y-ground(q)),initialBurial=samples.Max(q=>ground(q)-basePoint.y);
    if(initialGap<.16f&&initialBurial<.70f){result.AppendLine(owner.name+": already seated");continue;}
    var affiliates=new System.Collections.Generic.List<Transform>();bool ambiguous=false;
    // Attachments generated independently of the prefab. A roof antenna/facade decal moves with this exact surface only.
    var decor=env.transform.Find("LevelDressing/PanelHouses");
    var own=owner.GetComponentsInChildren<Collider>().Where(c=>c.enabled&&!c.isTrigger).ToArray();
    foreach(Transform ob in decor){
        var pp=ob.position;var nearest=own.OfType<BoxCollider>().Select(c=>(c.ClosestPoint(pp)-pp).magnitude).DefaultIfEmpty(99f).Min();
        if(nearest<.50f&&(ob.name=="TvAntenna"||ob.name=="Scorch"))affiliates.Add(ob);
        else if(nearest<1.6f)ambiguous=true;
    }
    foreach(string groupName in new[]{"CityFires","CityLife/Laundry","CityLife/Flags"}){var gg=env.transform.Find(groupName);if(!gg)continue;
        foreach(var q in gg.GetComponentsInChildren<Transform>()){var d=q.position-basePoint;
            if(q.position.y>basePoint.y+.8f&&q.position.y<basePoint.y+2*hh.y+6&&Mathf.Abs(Vector3.Dot(d,owner.right))<hh.x+2&&Mathf.Abs(Vector3.Dot(d,owner.forward))<hh.z+2){ambiguous=true;break;}}}
    if(ambiguous){result.AppendLine(owner.name+": attached city art ambiguous; held.");continue;}
    Vector3 best=Vector3.zero;float score=float.MaxValue;int occupied=0,nav=0,probes=0;string block="";
    var candidates=new System.Collections.Generic.List<Vector3>{Vector3.zero}; for(float r=1;r<=maxMove;r+=(r<6?1:2))for(int j=0;j<24;j++){float a=j*Mathf.PI/12;candidates.Add(new Vector3(r*Mathf.Cos(a),0,r*Mathf.Sin(a)));}
    foreach(var off in candidates){
        float low=10000,high=-10000;foreach(var q in samples){float y=ground(q+off);low=Mathf.Min(low,y);high=Mathf.Max(high,y);}
        if(high-low>.67f)continue;
        float yoff=Mathf.Clamp(low+.085f-basePoint.y,-.75f,.75f),yg=basePoint.y+yoff-low,bur=high-basePoint.y-yoff;
        if(yg>.17f||bur>.62f)continue;var delta=off+Vector3.up*yoff;float val=off.magnitude+Mathf.Abs(yoff)*3+Mathf.Max(0,yg)*3+Mathf.Max(0,bur)*2;if(val>=score)continue;probes++;
        var overlap=Physics.OverlapBox(cc+delta,hh+new Vector3(.35f,.48f,.35f),owner.rotation,~0,QueryTriggerInteraction.Ignore);
        bool bad=false;foreach(var hit in overlap){if(hit is TerrainCollider||hit.transform.IsChildOf(owner)||affiliates.Any(f=>hit.transform.IsChildOf(f)))continue;bad=true;block=hit.name;break;}
        if(!bad)foreach(var rr in surfaces){if(rr.transform.IsChildOf(owner)||affiliates.Any(f=>rr.transform.IsChildOf(f))||rr.bounds.max.y<basePoint.y+.35f)continue;var wp=rr.bounds.center-(basePoint+delta);
            if(Mathf.Abs(Vector3.Dot(wp,owner.right))<hh.x-.25f&&Mathf.Abs(Vector3.Dot(wp,owner.forward))<hh.z-.25f&&wp.y>0&&wp.y<2*hh.y){bad=true;block=rr.name;break;}}
        if(bad){occupied++;continue;}
        // Do not move an obstacle onto baked drivable/nav area formerly clear. Re-baking is deliberately not automatic.
        bool navHit=false;
        if(off.sqrMagnitude>.16f)for(float x=-hh.x;x<=hh.x+.01f&&!navHit;x+=2)for(float z=-hh.z;z<=hh.z+.01f;z+=2){
            var q=basePoint+delta+owner.right*x+owner.forward*z;var d=q-basePoint;
            if(Mathf.Abs(Vector3.Dot(d,owner.right))<=hh.x&&Mathf.Abs(Vector3.Dot(d,owner.forward))<=hh.z)continue;
            q.y=ground(q);UnityEngine.AI.NavMeshHit nh;if(UnityEngine.AI.NavMesh.SamplePosition(q,out nh,.45f,UnityEngine.AI.NavMesh.AllAreas)){navHit=true;break;}}
        if(navHit){nav++;continue;}
        score=val;best=delta;
    }
    if(score==float.MaxValue){result.AppendLine(owner.name+": held, poses="+probes+" blocked="+occupied+" nav="+nav+" last="+block);continue;}
    if(APPLY){foreach(var q in new[]{owner}.Concat(affiliates)){Undo.RecordObject(q,"Re-seat verified facade");q.position+=best;PrefabUtility.RecordPrefabInstancePropertyModifications(q);EditorUtility.SetDirty(q);}UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);Physics.SyncTransforms();}
    result.AppendLine(owner.name+": "+(APPLY?"moved ":"safe candidate ")+best.ToString("F2")+"; attached art "+affiliates.Count+"; before gap/burial "+initialGap.ToString("F2")+"/"+initialBurial.ToString("F2")+" after "+samples.Max(q=>basePoint.y+best.y-ground(q+best)).ToString("F2")+"/"+samples.Max(q=>ground(q+best)-basePoint.y-best.y).ToString("F2"));
}
return result.ToString();
