// Extend only the formerly inaccessible west strip around the approved FreeQuarter.
// Unity MCP execute_code. No changes to the other three world walls.
var scene=UnityEngine.SceneManagement.SceneManager.GetActiveScene();
if(scene.path!="Assets/Scenes/SovietCity.unity" || Application.isPlaying) return "Wrong scene";
var root=GameObject.Find("Environment/BordersWorld").transform;
if(root.Find("FreeQuarterWestBoundary")) return "Already expanded";
var wall=root.Find("Cube (2)"); if(!wall || !wall.GetComponent<BoxCollider>())throw new System.Exception("Original west wall missing");
var bounds=wall.GetComponent<BoxCollider>().bounds;
if(Mathf.Abs(bounds.center.x-234f)>.1f || Mathf.Abs(bounds.size.z-2100f)>.1f || wall.GetComponent<Renderer>().enabled)throw new System.Exception("Original boundary changed; inspect first");
const float minZ=930f,maxZ=1400f,newX=20f; float oldX=bounds.center.x, y=bounds.center.y, h=bounds.size.y, thick=bounds.size.x;
var group=new GameObject("FreeQuarterWestBoundary");Undo.RegisterCreatedObjectUndo(group,"Extend west boundary locally");group.transform.SetParent(root,false);
System.Action<string,Vector3,Vector3,Quaternion> add=(name,pos,size,rot)=>{var go=new GameObject(name);Undo.RegisterCreatedObjectUndo(go,"Create local world boundary");go.transform.SetParent(group.transform,false);go.transform.SetPositionAndRotation(pos,rot);go.transform.localScale=size;go.layer=wall.gameObject.layer;go.isStatic=wall.gameObject.isStatic;var c=go.AddComponent<BoxCollider>();var source=wall.GetComponent<BoxCollider>();c.sharedMaterial=source.sharedMaterial;c.isTrigger=source.isTrigger;};
Undo.RecordObject(wall,"Keep south segment of west boundary");wall.position=new Vector3(oldX,y,(bounds.min.z+minZ)*.5f);wall.localScale=new Vector3(minZ-bounds.min.z+.02f,h,thick);
add("West_legacy_north",new Vector3(oldX,y,(maxZ+bounds.max.z)*.5f),new Vector3(bounds.max.z-maxZ+.03f,h,thick),Quaternion.Euler(0,90,0));
add("West_quarter",new Vector3(newX,y,(minZ+maxZ)*.5f),new Vector3(maxZ-minZ+thick,h,thick),Quaternion.Euler(0,90,0));
float mid=(oldX+newX)*.5f,span=oldX-newX+thick;
add("South_return",new Vector3(mid,y,minZ),new Vector3(span,h,thick),Quaternion.identity);
add("North_return",new Vector3(mid,y,maxZ),new Vector3(span,h,thick),Quaternion.identity);
Physics.SyncTransforms();UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
return "West boundary notch x20..234 z930..1400, old boundaries preserved outside; four new invisible colliders.";

