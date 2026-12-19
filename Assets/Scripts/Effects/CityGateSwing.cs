using RacingProject.Audio;
using RacingProject.Props;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Effects
{
    // One visual proxy per gate touched; legacy solid collider and high-speed break remain unchanged.
    internal static class CityGateSwing
    {
        internal static bool Matches(BreakableProp gate)
        {
            if(gate==null || gate.name!="Gate")return false;
            var anchor=gate.transform.parent;
            return anchor!=null && anchor.name=="Fences" && anchor.parent!=null && anchor.parent.name.StartsWith("Plot_",System.StringComparison.Ordinal);
        }

        internal static void Tap(BreakableProp gate,Vector3 position,Vector3 drive,float speed)
        {
            if(!Matches(gate) || gate.Broken || (ActiveListener.Position-position).sqrMagnitude>62f*62f) return;
            var wobble=gate.GetComponent<CityGateWobble>();
            if(wobble==null) wobble=gate.gameObject.AddComponent<CityGateWobble>();
            wobble.Play(gate,position,drive,speed);
        }
    }

    internal sealed class CityGateWobble:MonoBehaviour
    {
        BreakableProp gate;
        MeshRenderer source, proxy;
        Mesh mesh;
        Renderer[] old;
        bool[] wasOff;
        Vector3[] basePositions, pose, normals, sourceNormals;
        int[] panel;
        Vector3 hinge;
        float age=2f, kick, cooldown, duration=1.17f;
        int side;
        bool active;
        int Facing { get; set; }
        float Extent { get; set; }
        float Center { get; set; }

        internal void Play(BreakableProp prop,Vector3 position,Vector3 drive,float speed)
        {
            if(Time.time<cooldown) return;
            cooldown=Time.time+.52f;
            if(proxy==null && !Make(prop)) return;
            Vector3 local=source.transform.InverseTransformPoint(position);
            float x=(local.x-Center)/Extent*Facing;
            if(local.y<mesh.bounds.min.y+mesh.bounds.size.y*.113f || local.y>mesh.bounds.max.y*.89f ||
                Mathf.Abs(x)>.935f || (x>.465f && x<.52f)) return;
            side = x<-.192f ? 1 : x<.48f ? 2 : 3;
            float pivot=side==1 ? -.913f : side==2 ? .46f : .929f;
            hinge=new Vector3(Center+pivot*Extent*Facing,local.y,0);
            float polarity=Mathf.Sign(Vector3.Dot(drive,source.transform.forward))*(side==1?-Facing:Facing);
            if(Mathf.Abs(polarity)<.1f)return;
            kick=polarity*Mathf.Lerp(4.5f,11.8f,Mathf.InverseLerp(1.7f,6f,speed));
            age=0f;
            if(!active)
            {
                for(int i=0;i<old.Length;i++)
                {
                    if(old[i]==null)continue;
                    wasOff[i]=old[i].forceRenderingOff;
                    old[i].forceRenderingOff=true;
                }
            }
            active=true;
            proxy.enabled=true;
            CityStreetResponse.Glint(position,Vector3.ProjectOnPlane(-drive,Vector3.up),.85f);
        }

        bool Make(BreakableProp prop)
        {
            if(!prop.TryGetComponent<LODGroup>(out var lod))return false;
            var level=lod.GetLODs();
            if(level.Length==0 || level[0].renderers.Length!=1 ||
                !(level[0].renderers[0] is MeshRenderer r) ||
                !r.TryGetComponent<MeshFilter>(out var f) || f.sharedMesh==null || !f.sharedMesh.isReadable)
                return false;
            var input=f.sharedMesh;
            if(input.bounds.size.x<input.bounds.size.z*4f)return false;
            source=r;gate=prop;old=prop.GetComponentsInChildren<Renderer>(true);wasOff=new bool[old.Length];
            basePositions=input.vertices;pose=(Vector3[])basePositions.Clone();
            sourceNormals=input.normals;normals=(Vector3[])sourceNormals.Clone();
            Bounds b=input.bounds;Extent=b.extents.x;Center=b.center.x;
            float midPost=0f;int found=0;
            foreach(var p in basePositions)
            {
                float x=(p.x-b.center.x)/Extent;
                float y=(p.y-b.min.y)/b.size.y;
                if(y<.055f && Mathf.Abs(x)>.30f && Mathf.Abs(x)<.68f){midPost+=x;found++;}
            }
            if(found==0)return false; // never deform an unknown replacement model
            Facing = midPost>0f ? 1 : -1;
            panel=new int[basePositions.Length];
            for(int i=0;i<panel.Length;i++)
            {
                Vector3 p=basePositions[i]; float x=(p.x-Center)/Extent*Facing;
                float y=(p.y-b.min.y)/b.size.y;
                if(y<.15f || y>.863f || Mathf.Abs(x)>.944f || (x>.457f && x<.516f))continue;
                panel[i]=x<-.1915f?1:x<.518f?2:3;
            }
            mesh=Instantiate(input);mesh.name="Gate LOD0 / transient leaf flex";mesh.hideFlags=HideFlags.DontSave;mesh.MarkDynamic();
            mesh.bounds=new Bounds(b.center,b.size+new Vector3(.2f,0f,1.9f));
            var go=new GameObject("Gate leaf / contact animation",typeof(MeshFilter),typeof(MeshRenderer));
            go.transform.SetParent(source.transform,false); go.layer=source.gameObject.layer;
            go.GetComponent<MeshFilter>().sharedMesh=mesh;
            proxy=go.GetComponent<MeshRenderer>();proxy.sharedMaterials=source.sharedMaterials;
            proxy.shadowCastingMode=source.shadowCastingMode;proxy.receiveShadows=source.receiveShadows;
            proxy.enabled=false;enabled=true;return true;
        }

        void LateUpdate()
        {
            if(!active)return;
            if(gate==null || gate.Broken || proxy==null){ResetVisual();return;}
            age+=Time.deltaTime;
            if(age>=duration || (ActiveListener.Position-transform.position).sqrMagnitude>70f*70f)
            {
                ResetVisual();return;
            }
            float swing=kick*Mathf.Exp(-3.55f*age)*Mathf.Sin(age*14.8f)*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.82f,duration,age)));
            Quaternion yaw=Quaternion.Euler(0,swing,0);
            System.Array.Copy(basePositions,pose,basePositions.Length);
            if(normals.Length==pose.Length)System.Array.Copy(sourceNormals,normals,normals.Length);
            for(int i=0;i<pose.Length;i++)
            {
                if(panel[i]!=side) continue;
                pose[i]=hinge+yaw*(basePositions[i]-hinge);
                if(normals.Length==pose.Length)normals[i]=yaw*sourceNormals[i];
            }
            mesh.SetVertices(pose,0,pose.Length,MeshUpdateFlags.DontRecalculateBounds);
            if(normals.Length==pose.Length)mesh.SetNormals(normals,0,normals.Length,MeshUpdateFlags.DontRecalculateBounds);
        }

        void ResetVisual()
        {
            if(!active)return;
            active=false;
            if(proxy!=null)proxy.enabled=false;
            if(old==null)return;
            for(int i=0;i<old.Length;i++)
                if(old[i]!=null)old[i].forceRenderingOff=wasOff[i];
        }

        void OnDisable()=>ResetVisual();
        void OnDestroy()
        {
            ResetVisual();
            if(proxy!=null)Destroy(proxy.gameObject);
            if(mesh!=null)Destroy(mesh);
        }
    }
}
