// Read-only geometry/material diagnostic. Paste as a Unity MCP execute_code method body.
// Saves four 770x433 diagnostic images under Logs/. Does not save, dirty, or alter source assets.
// Reversible non-serialized visibility is restored in finally; do not interleave with other editor commands.
var report = new System.Text.StringBuilder();
var roots = new System.Collections.Generic.List<LODGroup>();
var names = new[]{"rus_build_9et_03a","rus_build_5et_01a","rus_build_9et_02a","rus_build_5et_03d"};
var locs = new[]{new Vector3(575,62,503),new Vector3(525,62,448),new Vector3(555,62,355),new Vector3(505,62,410)};
var all = UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None);
for (int i=0;i<names.Length;i++) {
    LODGroup best=null; float dist=27f;
    foreach(var g in all) {
        if(!g.name.StartsWith(names[i],System.StringComparison.Ordinal)) continue;
        var d=Vector3.Distance(g.transform.position,locs[i]);
        if(d<dist){dist=d;best=g;}
    }
    if(best!=null){roots.Add(best);report.AppendLine(best.name+" @ "+best.transform.position);}
}
if(roots.Count==0)return "No expected apartment roots matched; do not run the probe from another scene.";
var vis = new System.Collections.Generic.Dictionary<Renderer,bool>();
var generated = new System.Collections.Generic.List<UnityEngine.Object>();
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
bool dirty=scene.isDirty;
Camera cam=null; RenderTexture rt=null;Texture2D grab=null;
var previous=RenderTexture.active;
var asyncProp=typeof(UnityEditor.ShaderUtil).GetProperty("allowAsyncCompilation",System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static);
bool asyncWas=false,asyncChanged=false;
var folder=System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath,"../Logs"));
try {
    if(asyncProp!=null && asyncProp.CanRead && asyncProp.CanWrite) {
        asyncWas=(bool)asyncProp.GetValue(null,null);asyncProp.SetValue(null,false,null);asyncChanged=true;
    }
    var cameraGo=UnityEditor.EditorUtility.CreateGameObjectWithHideFlags("Facade probe (transient)",HideFlags.HideAndDontSave,typeof(Camera));
    generated.Add(cameraGo); cam=cameraGo.GetComponent<Camera>();cam.enabled=false;
    cam.transform.position=new Vector3(620.53f,67.1f,495.88f);
    cam.transform.rotation=Quaternion.LookRotation(new Vector3(600f,66.5f,460f)-cam.transform.position);
    cam.fieldOfView=60;cam.nearClipPlane=.1f;cam.farClipPlane=1800;cam.clearFlags=CameraClearFlags.Skybox;
    cam.allowHDR=false;cam.allowMSAA=false;
    rt=new RenderTexture(770,433,24,RenderTextureFormat.ARGB32);rt.hideFlags=HideFlags.HideAndDontSave;rt.Create();cam.targetTexture=rt;
    grab=new Texture2D(770,433,TextureFormat.RGB24,false);grab.hideFlags=HideFlags.HideAndDontSave;
    System.Action<string> shot=(tag)=>{
        cam.Render();RenderTexture.active=rt;
        grab.ReadPixels(new Rect(0,0,770,433),0,0);grab.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder,"city-facade-"+tag+".png"),grab.EncodeToPNG());
        var px=grab.GetPixels32();double avg=0,avg2=0;int n=0;
        for(int y=433-190;y<433-65;y++) for(int x=610;x<725;x++) {
            var c=px[y*770+x];float l=(c.r*.2126f+c.g*.7152f+c.b*.0722f);
            n++;avg+=l;avg2+=l*l;
        }
        avg/=n;report.AppendLine(tag+" ROI luma sd="+System.Math.Sqrt(System.Math.Max(0,avg2/n-avg*avg)).ToString("F2"));
    };
    shot("A-normal");
    foreach(var g in roots)foreach(var r in g.GetComponentsInChildren<Renderer>(true)){
        if(vis.ContainsKey(r))continue;vis.Add(r,r.forceRenderingOff);r.forceRenderingOff=true;
    }
    shot("B-hidden");
    var unlit=Shader.Find("Universal Render Pipeline/Unlit");if(!unlit)throw new System.Exception("URP Unlit unavailable.");
    var proxies = new System.Collections.Generic.List<MeshRenderer>();var debug = new System.Collections.Generic.List<Material[]>();
    foreach(var g in roots){
        var levels=g.GetLODs();if(levels.Length==0)continue;
        foreach(var orig in levels[0].renderers) {
            if(orig==null||!orig.enabled||!orig.gameObject.activeInHierarchy)continue;
            var mf=orig.GetComponent<MeshFilter>();if(mf==null||mf.sharedMesh==null)continue;
            var go=UnityEditor.EditorUtility.CreateGameObjectWithHideFlags("Facade geometry probe",HideFlags.HideAndDontSave,typeof(MeshFilter),typeof(MeshRenderer));
            generated.Add(go);go.layer=orig.gameObject.layer;
            go.transform.SetPositionAndRotation(orig.transform.position,orig.transform.rotation);go.transform.localScale=orig.transform.lossyScale;
            go.GetComponent<MeshFilter>().sharedMesh=mf.sharedMesh;var mr=go.GetComponent<MeshRenderer>();mr.sharedMaterials=orig.sharedMaterials;
            // Keep lighting and property overrides when comparing the original high-detail material.
            var block=new MaterialPropertyBlock();orig.GetPropertyBlock(block);mr.SetPropertyBlock(block);
            if (mf.sharedMesh.isReadable) {
                var uvs=mf.sharedMesh.uv;var min=new Vector2(999,999);var max=new Vector2(-999,-999);
                foreach(var uv in uvs){min=Vector2.Min(min,uv);max=Vector2.Max(max,uv);}
                report.AppendLine("UV0 "+g.name+"/"+mf.sharedMesh.name+": count="+uvs.Length+", range="+min+".."+max);
            }
            var ds=new Material[mr.sharedMaterials.Length];
            for(int j=0;j<ds.Length;j++){
                var m=mr.sharedMaterials[j];var u=new Material(unlit);u.hideFlags=HideFlags.HideAndDontSave;generated.Add(u);
                if(m!=null && m.HasProperty("_BaseMap")){
                    var tex=m.GetTexture("_BaseMap");u.SetTexture("_BaseMap",tex);u.SetTextureScale("_BaseMap",m.GetTextureScale("_BaseMap"));u.SetTextureOffset("_BaseMap",m.GetTextureOffset("_BaseMap"));
                    report.AppendLine("LOD0 "+g.name+"/"+orig.name+": "+m.name+" / "+(tex?tex.name+" "+tex.width+"x"+tex.height:"NO BASE MAP")+"; mesh="+mf.sharedMesh.name+", verts="+mf.sharedMesh.vertexCount);
                }ds[j]=u;
            }
            proxies.Add(mr);debug.Add(ds);
        }
    }
    shot("C-explicitLOD0");
    for(int i=0;i<proxies.Count;i++){proxies[i].SetPropertyBlock(null);proxies[i].sharedMaterials=debug[i];}
    shot("D-unlitAlbedo");
} finally {
    foreach(var kv in vis)if(kv.Key!=null)kv.Key.forceRenderingOff=kv.Value;
    if(cam!=null)cam.targetTexture=null;RenderTexture.active=previous;
    for(int i=generated.Count-1;i>=0;i--)if(generated[i]!=null)UnityEngine.Object.DestroyImmediate(generated[i]);
    if(grab!=null)UnityEngine.Object.DestroyImmediate(grab);
    if(rt!=null){rt.Release();UnityEngine.Object.DestroyImmediate(rt);}
    if(asyncChanged)asyncProp.SetValue(null,asyncWas,null);
}
report.AppendLine("Scene dirty before/after: "+dirty+"/"+scene.isDirty+" (scene not saved)");
return report.ToString();
