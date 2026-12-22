using UnityEngine;

namespace RacingProject.Car
{
    // All cues are local rendering of replicated state / existing hit events. No screen flashes,
    // shell GameObjects, lights, additional colliders or gameplay RNG. Works in either seat.
    [DisallowMultipleComponent]
    public sealed class VehicleBodyArt : MonoBehaviour
    {
        private CarDamageState damage;
        private CarNitro boost;
        private CarDeformation bodywork;
        private Transform nozzleL, nozzleR;
        private VehiclePaintWear paint;
        private ParticleSystem condense, shimmer, flakes;
        private bool wasBoosting, ready;
        private float trailCredit, nextImpact;
        private uint rng=0x491987acu;
        private Vector3 previous, carried;

        private void Awake()
        {
            damage = GetComponent<CarDamageState>();
            boost = GetComponent<CarNitro>();
            bodywork = GetComponent<CarDeformation>();
        }

        private void OnEnable()
        {
            if (bodywork != null)
            {
                bodywork.Impacted += OnImpact;
                bodywork.PartsDetached += OnDetach;
            }
            previous=transform.position;
            carried=Vector3.zero;
            if (ready) wasBoosting = boost != null && boost.Boosting;
        }

        private void OnDisable()
        {
            if (bodywork != null)
            {
                bodywork.Impacted -= OnImpact;
                bodywork.PartsDetached -= OnDetach;
            }
            trailCredit=0f;
        }

        private void Start()
        {
            // Search once in the actual vehicle, never the active scene; preserve the authored
            // nozzle orientations, anchors and existing network-driven emission rates.
            foreach (var p in GetComponentsInChildren<ParticleSystem>(true))
            {
                switch(p.name)
                {
                    case "FlameLeft":
                    case "FlameRight":
                        if(p.name=="FlameLeft") nozzleL=p.transform; else nozzleR=p.transform;
                        WakeBrush.Look(p,WakeBrush.Hot,0,false,true);
                        var jet=p.main; jet.startColor=new ParticleSystem.MinMaxGradient(
                            new Color(.52f,.75f,1f,.75f),new Color(.92f,.94f,1f,.97f));
                        jet.maxParticles=65;
                        break;
                    case "GlassShards":
                        WakeBrush.Look(p,WakeBrush.Detail,3,false);
                        var glass=p.main; glass.startColor=new ParticleSystem.MinMaxGradient(
                            new Color(.38f,.62f,.72f,.68f),new Color(.85f,.97f,1,.95f));
                        break;
                    case "ImpactSparks":
                        StyleSparks(p);
                        break;
                }
            }
            condense=WakeBrush.NewManual(transform,"Exhaust envelope",WakeBrush.Volume,2,75,-.025f,false);
            shimmer=WakeBrush.NewManual(transform,"Boost ignition tongues",WakeBrush.Hot,1,32,-.06f,true);
            flakes=WakeBrush.NewManual(transform,"Bodycoat flakes",WakeBrush.Detail,3,68,.72f,false);
            rng^=unchecked((uint)GetEntityId().GetHashCode());
            if (damage != null) paint = new VehiclePaintWear(transform);
            ready = true;
        }

        private static void StyleSparks(ParticleSystem p)
        {
            WakeBrush.Look(p,WakeBrush.Hot,1,false,true);
            var main=p.main;
            main.startColor=new ParticleSystem.MinMaxGradient(new Color(1f,.64f,.25f),new Color(1f,.89f,.64f));
        }

        private void Update()
        {
            if(!ready || Time.deltaTime<=0f) return;
            Vector3 step=transform.position-previous;
            previous=transform.position;
            // Do not turn recovery/late join teleports into a kilometre-long plume.
            if(step.sqrMagnitude>25f) { carried=Vector3.zero; trailCredit=0; }
            else carried=Vector3.Lerp(carried,Vector3.ClampMagnitude(step/Time.deltaTime,74f),1f-Mathf.Exp(-Time.deltaTime*14f));
            bool boosting=boost!=null && boost.Boosting;
            if(boosting!=wasBoosting)
            {
                NozzleKick(nozzleL,boosting); NozzleKick(nozzleR,boosting);
                wasBoosting=boosting;
            }
            if(boosting)
            {
                trailCredit=Mathf.Min(3f,trailCredit+Mathf.Min(.06f,Time.deltaTime)*(10f+6f*WheelEffects.Wetness));
                while(trailCredit>=1f)
                {
                    trailCredit--;
                    Exhaust(nozzleL); Exhaust(nozzleR);
                }
            }
            else trailCredit=0f;
        }

        private void LateUpdate()
        {
            if (damage != null) paint?.Draw(damage);
        }

        private void Exhaust(Transform tip)
        {
            if(tip==null) return;
            float v=WakeBrush.NextUnit(ref rng);
            Vector3 rear=-transform.forward;
            WakeBrush.Emit(condense,tip.position+rear*(.08f+v*.19f),carried*.72f+rear*(2.1f+2.6f*v)+transform.up*(.33f+.6f*v),
                .17f+.20f*v,.27f+.22f*v,new Color(.68f,.78f,.87f,.18f+.11f*WheelEffects.Wetness),WakeBrush.NextUnit(ref rng)*360f);
        }

        private void NozzleKick(Transform tip,bool ignition)
        {
            if(tip==null) return;
            int count=ignition?4:6;
            for(int i=0;i<count;i++)
            {
                float v=WakeBrush.NextUnit(ref rng), q=WakeBrush.NextUnit(ref rng);
                Vector3 vel=carried*.87f-transform.forward*(ignition?4.0f+3.0f*v:1.8f+1.8f*v)+
                    transform.right*(q-.5f)*.7f+transform.up*(.30f+v*.5f);
                WakeBrush.Emit(ignition?shimmer:condense,tip.position,vel,
                    ignition ? .14f+v*.18f:.22f+v*.25f,
                    ignition ? .09f+v*.08f:.26f+v*.34f,
                    ignition?new Color(1f,.86f,.69f,.82f):new Color(.67f,.77f,.85f,.36f),q*360f);
            }
        }

        private void OnImpact(Vector3 point,float speed)
        {
            if(!ready || speed<4f || Time.time<nextImpact) return;
            nextImpact=Time.time+.11f;
            int count=Mathf.RoundToInt(Mathf.Lerp(3,13,Mathf.InverseLerp(4f,22f,speed)));
            Vector3 outward=(point-transform.position);outward.y=0f;
            outward=outward.sqrMagnitude>.01f ? outward.normalized : -transform.forward;
            for(int i=0;i<count;i++)
            {
                float v=WakeBrush.NextUnit(ref rng),q=WakeBrush.NextUnit(ref rng);
                WakeBrush.Emit(flakes,point,carried*.44f+outward*(.4f+v*1.9f)+transform.right*(q-.5f)*1.8f+Vector3.up*(.6f+v*2.7f),
                    .045f+.063f*q,.22f+.37f*v,Color.Lerp(new Color(.35f,.38f,.42f),new Color(.72f,.75f,.73f),q),v*360f);
            }
        }

        private void OnDetach(Vector3 point,int count,bool glass)
        {
            if(!ready || !glass) return;
            for(int i=0;i<Mathf.Clamp(4+count*2,4,12);i++)
            {
                float v=WakeBrush.NextUnit(ref rng);
                WakeBrush.Emit(flakes,point,carried*.65f+transform.right*(WakeBrush.NextUnit(ref rng)-.5f)*3.1f+Vector3.up*(.4f+v*2.5f),
                    .065f+v*.085f,.28f+v*.41f,new Color(.62f,.82f,.9f,.83f),WakeBrush.NextUnit(ref rng)*360f);
            }
        }
    }
}
