// Paint existing terrain layers and clear vegetation only on new quarter footpaths and courts.
// No texture generation and no changes to terrain heights or road collision.
var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();if(scene.path!="Assets/Scenes/SovietCity.unity"||Application.isPlaying)return "Wrong scene";
var root=GameObject.Find("Environment/FreeDriveExpansion/FreeQuarter");var t=Terrain.activeTerrain;var td=t.terrainData;var o=t.transform.position;var size=td.size;
if(root.transform.Find("GroundPolish"))return "Ground already polished";
int dirt=-1,gravel=-1;for(int i=0;i<td.terrainLayers.Length;i++){var a=td.terrainLayers[i].diffuseTexture;if(a&&a.name.Contains("CompactedLoam"))dirt=i;if(a&&a.name.Contains("CrushedBallast"))gravel=i;}if(dirt<0||gravel<0)throw new System.Exception("Required authored layers missing");
var loam=new System.Collections.Generic.List<Rect>();var ballast=new System.Collections.Generic.List<Rect>();
System.Action<System.Collections.Generic.List<Rect>,float,float,float,float> add=(ls,x0,z0,x1,z1)=>ls.Add(Rect.MinMaxRect(x0,z0,x1,z1));
add(ballast,203,1052,255,1126); add(ballast,280,1052,339,1126); add(ballast,279,1174,315,1248);add(ballast,221,1203,250,1223);
add(loam,144,1032,150,1065);add(loam,144,1100,150,1151);add(loam,127,1098,171,1103);add(loam,147,1070,153,1097);
add(loam,148,1150,154,1197);add(loam,151,1219,155,1270);add(loam,170,1195,175,1224);
add(ballast,223,1031,230,1053);add(ballast,229,1125,236,1150);add(ballast,318,1125,325,1150);add(ballast,318,1031,325,1053);
add(loam,230,1150,236,1205);add(loam,228,1223,234,1270);add(ballast,303,1150,309,1176);add(ballast,303,1243,309,1270);
add(ballast,224,1001,234,1032);add(ballast,224,1270,232,1303);
add(loam,396,1041,407,1053);add(loam,396,1258,407,1272);
var arch=root.transform.Find("Architecture");foreach(var g in arch.GetComponentsInChildren<Transform>()){if(!g.parent||g.parent.parent!=arch||g.name=="Fenceline"||g.name=="OldPrecastPlinths")continue;var rr=g.GetComponentsInChildren<Renderer>(true);if(rr.Length==0)continue;Bounds b=rr[0].bounds;foreach(var a in rr)b.Encapsulate(a.bounds);if(b.size.x<60&&b.size.z<70)add(ballast,b.min.x-1.6f,b.min.z-1.6f,b.max.x+1.6f,b.max.z+1.6f);}
System.Func<Vector2,Rect,float> dist=(q,r)=>Mathf.Sqrt(Mathf.Pow(Mathf.Max(r.xMin-q.x,0f,q.x-r.xMax),2)+Mathf.Pow(Mathf.Max(r.yMin-q.y,0f,q.y-r.yMax),2));
System.Func<Vector2, System.Collections.Generic.List<Rect>,float> field=(q,ls)=>{float v=999;foreach(var r in ls)v=Mathf.Min(v,dist(q,r));return 1-Mathf.SmoothStep(0,1,Mathf.Clamp01(v/5f));};
Undo.RegisterCompleteObjectUndo(td,"Polish Free Quarter yards and footpaths");
int ax0=Mathf.FloorToInt((95-o.x)/size.x*td.alphamapWidth),az0=Mathf.FloorToInt((985-o.z)/size.z*td.alphamapHeight),ax1=Mathf.CeilToInt((418-o.x)/size.x*td.alphamapWidth),az1=Mathf.CeilToInt((1315-o.z)/size.z*td.alphamapHeight);
var al=td.GetAlphamaps(ax0,az0,ax1-ax0,az1-az0);int painted=0;
for(int z=0;z<al.GetLength(0);z++)for(int x=0;x<al.GetLength(1);x++){var q=new Vector2(o.x+(ax0+x+.5f)*size.x/td.alphamapWidth,o.z+(az0+z+.5f)*size.z/td.alphamapHeight);float g=field(q,ballast)*.92f,d=field(q,loam)*.88f;float v=Mathf.Max(g,d);if(v<=.02f)continue;int layer=g>d?gravel:dirt;for(int k=0;k<al.GetLength(2);k++)al[z,x,k]*=(1-v);al[z,x,layer]+=v;painted++;}
td.SetAlphamaps(ax0,az0,al);
int dx0=Mathf.FloorToInt((95-o.x)/size.x*td.detailWidth),dz0=Mathf.FloorToInt((985-o.z)/size.z*td.detailHeight),dx1=Mathf.CeilToInt((418-o.x)/size.x*td.detailWidth),dz1=Mathf.CeilToInt((1315-o.z)/size.z*td.detailHeight),removed=0;
for(int k=0;k<td.detailPrototypes.Length;k++){var map=td.GetDetailLayer(dx0,dz0,dx1-dx0,dz1-dz0,k);for(int z=0;z<map.GetLength(0);z++)for(int x=0;x<map.GetLength(1);x++){if(map[z,x]==0)continue;var q=new Vector2(o.x+(dx0+x+.5f)*size.x/td.detailWidth,o.z+(dz0+z+.5f)*size.z/td.detailHeight);if(Mathf.Max(field(q,ballast),field(q,loam))>.48f){map[z,x]=0;removed++;}}td.SetDetailLayer(dx0,dz0,k,map);}
var trees=td.treeInstances;var keep=new System.Collections.Generic.List<TreeInstance>();foreach(var ti in trees){var w=o+Vector3.Scale(ti.position,size);if(w.x>=95&&w.x<=418&&w.z>=985&&w.z<=1315&&Mathf.Max(field(new Vector2(w.x,w.z),ballast),field(new Vector2(w.x,w.z),loam))>.58f)continue;keep.Add(ti);}if(keep.Count!=trees.Length)td.SetTreeInstances(keep.ToArray(),false);
var mark=new GameObject("GroundPolish");Undo.RegisterCreatedObjectUndo(mark,"Polish quarter grounds");mark.transform.SetParent(root.transform,false);EditorUtility.SetDirty(td);UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
return painted+" terrain material cells; "+removed+" grass/detail cells cleared; "+(trees.Length-keep.Count)+" trees removed only from building margins and footpaths. Terrain elevations unchanged.";

