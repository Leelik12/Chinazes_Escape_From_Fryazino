using RacingProject.Audio;
using RacingProject.Network;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Enemy
{
    // Geometry-calibrated inserts for the Tahoe Body side mirrors. The background stays
    // dark glass: only physically located rear lamp pairs are approximated, not the scenery.
    [DisallowMultipleComponent]
    internal sealed class PursuerMirrorHint : MonoBehaviour
    {
        private static readonly int[] Glints =
        {
            Shader.PropertyToID("_Glint0"), Shader.PropertyToID("_Glint1"),
            Shader.PropertyToID("_Glint2"), Shader.PropertyToID("_Glint3")
        };
        private readonly MeshRenderer[] glass = new MeshRenderer[2];
        private readonly MaterialPropertyBlock[] props = new MaterialPropertyBlock[2];
        private readonly Vector4[,] target = new Vector4[2,4], live = new Vector4[2,4];
        private float refreshAt;

        private void Awake()
        {
            Material material = PursuerVisuals.CueMaterial(2);
            if (material == null) { enabled=false; return; }
            for (int i=0;i<2;i++)
            {
                float side=i==0?-1f:1f;
                var node=new GameObject(i==0?"Tahoe mirror • driver glass":"Tahoe mirror • passenger glass", typeof(MeshFilter),typeof(MeshRenderer));
                Transform panel=node.transform;
                panel.SetParent(transform,false);
                // Vertex scan of Tahoe_Body: rearward cap at |x|=1.00–1.125, y=.54–.71, z~.811–.85.
                panel.localPosition=new Vector3(side*1.065f,.619f,.802f);
                panel.localRotation=Quaternion.LookRotation(new Vector3(-side*.38f,.024f,-.925f),Vector3.up);
                panel.localScale=new Vector3(.112f,.106f,1);
                node.GetComponent<MeshFilter>().sharedMesh=PursuerVisuals.Quad;
                var r=node.GetComponent<MeshRenderer>();
                r.sharedMaterial=material; r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false;
                r.lightProbeUsage=LightProbeUsage.Off; r.reflectionProbeUsage=ReflectionProbeUsage.Off;
                r.enabled=false; glass[i]=r; props[i]=new MaterialPropertyBlock();
            }
        }

        private void OnDisable()
        {
            foreach (var r in glass) if (r!=null) r.enabled=false;
        }

        private void LateUpdate()
        {
            AudioListener listener=ActiveListener.Current;
            Vector3 eye=listener!=null ? listener.transform.position : Vector3.zero;
            Vector3 local=transform.InverseTransformPoint(eye);
            bool inside=listener!=null && Mathf.Abs(local.x)<.94f && local.y>.26f && local.y<1.38f &&
                        local.z>-.54f && local.z<1.29f;
            PlayerRole role=LocalPlayerRole.Current;
            if (!inside || (role!=PlayerRole.Driver && role!=PlayerRole.Solo))
            {
                OnDisable();
                for(int s=0;s<2;s++) for(int i=0;i<4;i++) target[s,i]=live[s,i]=default;
                refreshAt=0f;
                return;
            }
            if (Time.unscaledTime>=refreshAt)
            {
                refreshAt=Time.unscaledTime+.077f;
                Refresh(0,eye);
                Refresh(1,eye);
            }
            float lerp=1f-Mathf.Exp(-16f*Mathf.Min(.075f,Time.unscaledDeltaTime));
            for(int s=0;s<2;s++)
            {
                bool lit=false;
                var block=props[s];
                for(int i=0;i<4;i++)
                {
                    Vector4 wanted=target[s,i];
                    Vector4 prior=live[s,i];
                    if (wanted.z>.002f && (prior.z<.002f || new Vector2(prior.x-wanted.x,prior.y-wanted.y).magnitude>.21f))
                        prior=new Vector4(wanted.x,wanted.y,0f,wanted.w);
                    if (wanted.z<.001f) { wanted.x=prior.x;wanted.y=prior.y;wanted.w=prior.w; }
                    live[s,i]=Vector4.Lerp(prior,wanted,lerp);
                    block.SetVector(Glints[i],live[s,i]);
                    lit |= live[s,i].z>.005f;
                }
                glass[s].enabled=lit;
                if(lit) glass[s].SetPropertyBlock(block);
            }
        }

        private void Refresh(int i, Vector3 eye)
        {
            for(int j=0;j<4;j++) target[i,j]=default;
            Transform panel=glass[i].transform;
            Vector3 p=panel.position, n=panel.forward;
            Vector3 toEye=(eye-p).normalized;
            if(Vector3.Dot(toEye,n)<.08f) return;
            Vector3 view=Vector3.Reflect(-toEye,n);
            // Convex rather than flat optics: show a useful wider rear sector without any view camera.
            view=(view*.59f-transform.forward*.41f).normalized;
            Vector3 horizontal=Vector3.Cross(view,Vector3.up).normalized;
            Vector3 vertical=Vector3.Cross(horizontal,view).normalized;
            PursuerVisuals first=null, second=null;
            float best=9999f, next=9999f;
            foreach(var hint in PursuerVisuals.Cars)
            {
                if(hint==null||!hint.CanAppear||!hint.HasLights) continue;
                Transform tail=hint.transform;
                Vector3 ray=tail.position-p;
                float distance=ray.magnitude;
                if(distance<3.2f||distance>110f||Vector3.Dot(ray,transform.forward)>-1.6f) continue;
                Vector3 direction=ray/distance;
                float alignment=Vector3.Dot(direction,view);
                if(alignment<.62f||Vector3.Dot(-direction,tail.forward)<.38f) continue;
                float rank=distance+(1f-alignment)*43f;
                if(rank<best){second=first;next=best;first=hint;best=rank;}
                else if(rank<next){second=hint;next=rank;}
            }
            PaintPair(i,0,first,p,view,horizontal,vertical);
            PaintPair(i,2,second,p,view,horizontal,vertical);
        }

        private void PaintPair(int surface, int offset, PursuerVisuals targetCar, Vector3 origin,
            Vector3 view, Vector3 horizontal, Vector3 vertical)
        {
            if (targetCar==null) return;
            for(int i=0;i<2;i++)
            {
                if (!targetCar.LampPosition(i,out Vector3 p)) continue;
                Vector3 ray=p-origin;
                float depth=Vector3.Dot(ray,view);
                if(depth<2.8f) continue;
                float x=.5f+Vector3.Dot(ray,horizontal)/(depth*1.31f);
                float y=.53f+Vector3.Dot(ray,vertical)/(depth*.73f);
                if(x<.11f||x>.89f||y<.12f||y>.88f ||
                   PursuerVisuals.IsBlocked(origin,p,transform,targetCar.transform)) continue;
                float power=Mathf.Lerp(1.05f,.24f,Mathf.InverseLerp(6f,102f,depth));
                float size=Mathf.Lerp(.078f,.027f,Mathf.InverseLerp(5f,85f,depth));
                target[surface,offset+i]=new Vector4(x,y,power,size);
            }
        }
    }
}
