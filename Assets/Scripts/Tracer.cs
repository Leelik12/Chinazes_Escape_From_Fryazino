using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject
{
    // One tapered sprite ribbon. Its visual path is cosmetic and does not participate in hits.
    public class Tracer : MonoBehaviour
    {
        private static readonly AnimationCurve Profile = new AnimationCurve(
            new Keyframe(0f,.075f), new Keyframe(.42f,.37f), new Keyframe(.84f,1f), new Keyframe(1f,.58f));
        private LineRenderer line;
        private Queue<Tracer> owner;
        private Vector3 from, direction;
        private float distance, travelled, speed, tailLength;
        private bool flying;
        public static int ActiveCount { get; private set; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearCounter() => ActiveCount = 0;

        private void Awake()
        {
            line = gameObject.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.widthCurve = Profile;
            line.textureMode = LineTextureMode.Stretch;
            line.numCapVertices = 0;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.lightProbeUsage = LightProbeUsage.Off;
            line.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public void Launch(Queue<Tracer> pool, Vector3 start, Vector3 end, Material material) =>
            Launch(pool,start,end,material,false,false,Color.white);

        public void Launch(Queue<Tracer> pool, Vector3 start, Vector3 end, Material material, bool npc, bool atlas, Color authored)
        {
            owner=pool;
            from=start;
            Vector3 span=end-start;
            distance=span.magnitude;
            direction=distance>.001f ? span/distance : Vector3.forward;
            speed=npc?218f:285f;
            tailLength=Mathf.Min(npc?6.2f:5.0f,Mathf.Max(.20f,distance*.53f));
            travelled=Mathf.Min(distance,Mathf.Max(.25f,Mathf.Min(tailLength*.72f,speed*.012f)));
            line.sharedMaterial=material;
            line.widthMultiplier=npc?.115f:.099f;
            if(atlas){
                float key=Mathf.Max(.001f,Mathf.Max(authored.r,Mathf.Max(authored.g,authored.b)));
                var tint=new Color(authored.r/key,authored.g/key,authored.b/key,1f);
                var tail=Color.Lerp(npc?new Color(.25f,.76f,.61f):new Color(1f,.54f,.22f),tint,.21f);
                tail.a=.35f;
                line.startColor=tail;
                line.endColor=npc?new Color(.72f,1f,.87f,.95f):new Color(1f,.89f,.65f,.97f);
            } else { line.startColor=new Color(1f,1f,1f,.55f); line.endColor=Color.white; }
            gameObject.SetActive(true);
            if(!flying){flying=true; ActiveCount++;}
            Place();
        }

        private void Update()
        {
            travelled+=speed*Time.deltaTime;
            if(travelled-tailLength>=distance){
                gameObject.SetActive(false);
                owner?.Enqueue(this);
                return;
            }
            Place();
        }
        private void OnDisable()
        {
            if(flying){flying=false; ActiveCount=Mathf.Max(0,ActiveCount-1);}
        }
        private void Place()
        {
            float head=Mathf.Min(travelled,distance);
            float tail=Mathf.Clamp(travelled-tailLength,0f,head);
            line.SetPosition(0,from+direction*tail);
            line.SetPosition(1,from+direction*head);
        }
    }
}
