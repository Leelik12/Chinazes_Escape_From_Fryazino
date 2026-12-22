using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RacingProject.Enemy
{
    // Cosmetic sway on the existing kit and standard road sign models, without adding
    // collision shapes or influencing the enemy route. Near passes use a 2D swept hull.
    internal sealed class PatrolSignFlex : MonoBehaviour
    {
        private const float CellSize=9f;
        private static readonly Dictionary<Vector2Int,List<Transform>> Cells=new();
        private static readonly List<SceneHandle> layout=new();
        private Quaternion rest;
        private float angle, rate, holdUntil;
        private Vector3 axis=Vector3.right;
        private bool authored;
        private Transform pivot;

        internal static void ResetIndex()
        {
            Cells.Clear();
            layout.Clear();
        }

        private static bool SignName(string name) =>
            name.StartsWith("FD_WF_Route_") || name.StartsWith("FD_WF_Z0") || name.StartsWith("FD_WF_Parking") ||
            name.StartsWith("FD_WF_Delineator") || name.StartsWith("RoadSign_");

        private static bool SignRoot(Transform tr)
        {
            if (SignName(tr.name)) return true;
            if (!tr.TryGetComponent(out LODGroup _)) return false;
            // SovietCity names placed prefab instances "Route A inbound", "Route A outbound",
            // etc. The original LOD children retain the actual kit name.
            for (int j=0;j<tr.childCount;j++)
                if (SignName(tr.GetChild(j).name)) return true;
            return false;
        }

        private static Vector2Int Key(Vector3 at) =>
            new Vector2Int(Mathf.FloorToInt(at.x/CellSize),Mathf.FloorToInt(at.z/CellSize));

        private static void Cache()
        {
            int count=SceneManager.sceneCount;
            bool same=count==layout.Count;
            for(int i=0;same&&i<count;i++) same=layout[i]==SceneManager.GetSceneAt(i).handle;
            if(same) return;
            ResetIndex();
            for(int i=0;i<count;i++) layout.Add(SceneManager.GetSceneAt(i).handle);
            foreach(var group in Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None))
            {
                if(group==null||!SignRoot(group.transform)) continue;
                Insert(group.transform);
            }
            // Small prop sign pack has only MeshRenderer objects, not LODGroup.
            foreach(var draw in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if(draw==null||!draw.name.StartsWith("RoadSign_")||draw.GetComponentInParent<LODGroup>()!=null) continue;
                Insert(draw.transform);
            }
        }

        private static void Insert(Transform tr)
        {
            var key=Key(tr.position);
            if(!Cells.TryGetValue(key,out var list)) Cells[key]=list=new List<Transform>(5);
            list.Add(tr);
        }

        internal static void Pass(EnemyCarController car,Vector3 before,Vector3 after,
            float width,float length,float speed)
        {
            if((after-before).sqrMagnitude>54f || Mathf.Abs(after.y-before.y)>3f) return;
            Cache();
            Vector2 a=new(before.x,before.z),b=new(after.x,after.z);
            Vector2 travel=b-a;
            if(travel.sqrMagnitude<.015f) return;
            Vector2 forward=travel.normalized;
            a-=forward*length*.65f;
            b+=forward*length*.76f;
            Vector2 sweep=b-a;
            Vector2Int center=Key(after);
            for(int x=-1;x<=1;x++) for(int z=-1;z<=1;z++)
            {
                if(!Cells.TryGetValue(center+new Vector2Int(x,z),out var signs)) continue;
                foreach(var sign in signs)
                {
                    if(sign==null||!sign.gameObject.activeInHierarchy||
                       Mathf.Abs(sign.position.y-after.y)>1.85f) continue;
                    Vector2 s=new(sign.position.x,sign.position.z);
                    float part=Mathf.Clamp01(Vector2.Dot(s-a,sweep)/Mathf.Max(.014f,sweep.sqrMagnitude));
                    Vector2 lateral=s-(a+sweep*part);
                    float d=lateral.magnitude;
                    float edge=width+.4f;
                    if(d>edge+1.6f) continue;
                    Vector3 push=new Vector3(lateral.x,0f,lateral.y);
                    if(push.sqrMagnitude<.022f) push=car.transform.right;
                    else push.Normalize();
                    Vector3 emitter=after+Vector3.up*.63f;
                    Vector3 signTip=sign.position+Vector3.up*.74f;
                    bool brush=d<edge;
                    if(!brush && PursuerVisuals.IsBlocked(emitter,signTip,car.transform,sign)) continue;
                    float energy=brush?Mathf.Lerp(3.0f,9f,Mathf.InverseLerp(6f,26f,speed)):
                        Mathf.Lerp(.35f,2.1f,Mathf.InverseLerp(6f,34f,speed))*(1f-Mathf.InverseLerp(edge,edge+1.6f,d));
                    Nudge(sign,push,energy);
                }
            }
        }

        internal static void Bump(Collider obstacle,Vector3 point,Vector3 direction,float speed)
        {
            if (obstacle==null) return;
            for (Transform tr=obstacle.transform; tr!=null; tr=tr.parent)
            {
                if(!SignRoot(tr)) continue;
                if(Mathf.Abs(point.y-tr.position.y)>3.6f) return;
                Vector3 push=Vector3.ProjectOnPlane(direction,Vector3.up).normalized;
                if(push.sqrMagnitude<.1f) return;
                Nudge(tr,push,Mathf.Lerp(4f,11f,Mathf.InverseLerp(1.7f,25f,speed)));
                return;
            }
        }

        private static void Nudge(Transform target,Vector3 push,float energy)
        {
            if(energy<.14f) return;
            if(!target.TryGetComponent(out PatrolSignFlex fx))
                fx=target.gameObject.AddComponent<PatrolSignFlex>();
            if(fx.pivot==null||Time.time<fx.holdUntil && energy<Mathf.Abs(fx.angle)*1.5f+.45f) return;
            Vector3 localAxis=fx.pivot.parent!=null
                ? fx.pivot.parent.InverseTransformDirection(Vector3.Cross(Vector3.up,push))
                : Vector3.Cross(Vector3.up,push);
            if(!fx.enabled || Mathf.Abs(fx.angle)<.25f || energy>3.1f) fx.axis=localAxis.normalized;
            fx.rate=Mathf.Clamp(fx.rate+energy*14f,-170f,170f);
            fx.holdUntil=Time.time+(energy>3f?.21f:.33f);
            fx.enabled=true;
        }

        private void Awake()
        {
            pivot=transform;
            // Do not move an authored physical collider. The FD kit is visual-only;
            // a stock collidable sign may have a separate noncollidable panel child.
            if(GetComponentInChildren<Collider>(true)!=null)
            {
                pivot=null;
                for(int i=0;i<transform.childCount;i++)
                {
                    var child=transform.GetChild(i);
                    if(child.GetComponentInChildren<Collider>(true)==null && child.GetComponentInChildren<Renderer>(true)!=null)
                    { pivot=child;break; }
                }
            }
            if(pivot!=null) rest=pivot.localRotation;
            authored=true;
            enabled=false;
        }

        private void Update()
        {
            if(pivot==null||!authored) { enabled=false;return; }
            float dt=Mathf.Min(.045f,Time.deltaTime);
            // Damped, bounded flex around the original sign pose.
            rate=Mathf.Lerp(rate,0f,dt*6.2f)-angle*148f*dt;
            angle=Mathf.Clamp(angle+rate*dt,-10f,10f);
            pivot.localRotation=Quaternion.AngleAxis(angle,axis)*rest;
            if(Mathf.Abs(angle)<.065f&&Mathf.Abs(rate)<.3f)
            {
                pivot.localRotation=rest;
                angle=rate=0f;
                enabled=false;
            }
        }

        private void OnDisable()
        {
            if(authored&&pivot!=null) pivot.localRotation=rest;
        }
    }
}
