using UnityEngine;
using UnityEngine.Rendering;
using RacingProject.Audio;

namespace RacingProject
{
    // One world-space emitter per brush for the entire scene, not per contact.
    // These are presentation-only events. No state here modifies gameplay or Unity's shared RNG.
    public sealed class ChaseContactFx : MonoBehaviour
    {
        private enum Brush { Vapor, Silt, Stone, Flake, Streak, Glass, Pin, Grit, Bloom, Tongue, Soot, Cinder, Ring, Iris, Mist, Ribbon }
        private const int BrushCount = 16;
        private const int FrameLimit = 280;
        private static ChaseContactFx bank;
        private static bool missing;
        private readonly ParticleSystem[] clouds = new ParticleSystem[BrushCount];
        private readonly Material[] styles = new Material[BrushCount];
        private Material master;
        private uint seed = 0x8bef21d5u;
        private int frame = -1, emitted;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() { bank = null; missing = false; }

        private static ChaseContactFx Get()
        {
            if (bank != null) return bank;
            if (missing) return null;
            var mat = Resources.Load<Material>("Fx/ChaseContact");
            if (mat == null || mat.shader == null || !mat.shader.isSupported) { missing = true; return null; }
            bank = new GameObject("Contact FX bank").AddComponent<ChaseContactFx>();
            bank.master = mat;
            return bank;
        }

        private float Rand(float lo, float hi)
        {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            return Mathf.LerpUnclamped(lo, hi, (seed >> 8) * (1f / 16777216f));
        }

        private Vector3 Unit()
        {
            float y = Rand(-1f, 1f), phase = Rand(0f, Mathf.PI * 2f);
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - y*y));
            return new Vector3(r*Mathf.Cos(phase), y, r*Mathf.Sin(phase));
        }

        private static bool IsCloud(Brush b) => b == Brush.Vapor || b == Brush.Silt || b == Brush.Grit || b == Brush.Soot || b == Brush.Mist;
        private static bool IsGlow(Brush b) => b == Brush.Streak || b == Brush.Pin || b == Brush.Bloom || b == Brush.Tongue || b == Brush.Cinder || b == Brush.Iris || b == Brush.Ribbon;
        private static bool IsChip(Brush b) => b == Brush.Stone || b == Brush.Flake || b == Brush.Glass;
        private Material Style(Brush b)
        {
            int i = (int)b;
            if (styles[i] != null) return styles[i];
            var m = new Material(master) { name = "Chase FX / " + b };
            // Slight guard band keeps adjacent atlas cells out of bilinear samples.
            float t = .25f, pad = 1f/512f;
            m.SetVector("_Tile", new Vector4(t-pad*2, t-pad*2, (i%4)*t+pad, (i/4)*t+pad));
            bool glow = IsGlow(b);
            m.SetFloat("_DstBlend", glow ? (int)BlendMode.One : (int)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_Glow", glow ? 1f : 0f);
            m.SetFloat("_Gain", glow ? (b == Brush.Pin || b == Brush.Iris ? 2.8f : 2.15f) : 1f);
            return styles[i] = m;
        }
        public static Material RibbonMaterial() { var b = Get(); return b == null ? null : b.Style(Brush.Ribbon); }

        private ParticleSystem Cloud(Brush b)
        {
            int i = (int)b;
            if (clouds[i] != null) return clouds[i];
            bool haze = IsCloud(b), chip = IsChip(b);
            var go = new GameObject(b.ToString());
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main; m.playOnAwake = false; m.loop = true; m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.cullingMode = ParticleSystemCullingMode.AlwaysSimulate; m.maxParticles = haze ? 104 : (b == Brush.Streak ? 180 : 96);
            m.gravityModifier = chip ? .96f : (b == Brush.Streak ? .62f : (b == Brush.Cinder ? .16f : 0f));
            var emission = ps.emission; emission.enabled = false;
            var shape = ps.shape; shape.enabled = false;
            var size = ps.sizeOverLifetime; size.enabled = true;
            AnimationCurve curve = haze ? AnimationCurve.EaseInOut(0f,.42f,1f,1.36f)
                : (chip ? AnimationCurve.Linear(0f,1f,1f,.77f)
                : (b==Brush.Ring ? AnimationCurve.EaseInOut(0f,.13f,1f,1.28f)
                : AnimationCurve.EaseInOut(0f,1f,1f,.22f)));
            size.size = new ParticleSystem.MinMaxCurve(1f,curve);
            var col = ps.colorOverLifetime; col.enabled = true;
            var gradient = new Gradient();
            bool fire = b==Brush.Bloom || b==Brush.Tongue || b==Brush.Cinder || b==Brush.Streak;
            gradient.SetKeys(new[] { new GradientColorKey(Color.white,0f), new GradientColorKey(fire
                ? new Color(1f,.36f,.15f) : (haze ? new Color(.71f,.75f,.8f) : Color.white),1f) },
                new[] {new GradientAlphaKey(haze ? .12f : 1f,0f), new GradientAlphaKey(haze ? .82f : 1f,haze ? .19f : .07f),
                       new GradientAlphaKey(haze ? .53f : .76f,.55f),new GradientAlphaKey(0f,1f)});
            col.color = gradient;
            if (haze || chip || b == Brush.Tongue)
            {
                var spin = ps.rotationOverLifetime; spin.enabled = true;
                spin.z = new ParticleSystem.MinMaxCurve(chip ? -3.2f : -.6f, chip ? 3.2f : .6f);
            }
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = Style(b);
            rend.renderMode = b==Brush.Streak ? ParticleSystemRenderMode.Stretch :
                (b==Brush.Ring ? ParticleSystemRenderMode.HorizontalBillboard : ParticleSystemRenderMode.Billboard);
            if(b==Brush.Streak){rend.lengthScale=1.5f;rend.velocityScale=.085f;}
            rend.maxParticleSize = haze || b==Brush.Bloom || b==Brush.Tongue ? .18f : .085f;
            rend.shadowCastingMode = ShadowCastingMode.Off; rend.receiveShadows = false;
            rend.lightProbeUsage = LightProbeUsage.Off; rend.reflectionProbeUsage = ReflectionProbeUsage.Off;
            rend.sortMode = haze ? ParticleSystemSortMode.Distance : ParticleSystemSortMode.None;
            ps.Play(false);
            return clouds[i] = ps;
        }

        private void Emit(Brush brush, Vector3 pos, Vector3 velocity, float size, float life, Color color, bool key = false)
        {
            if(frame != Time.frameCount) { frame=Time.frameCount; emitted=0; }
            if(emitted >= (key ? FrameLimit : FrameLimit-40)) return;
            emitted++;
            var ps = Cloud(brush);
            var data = new ParticleSystem.EmitParams { position=pos, velocity=velocity, startSize=size,
                startLifetime=life, startColor=(Color32)color, rotation=Rand(-180f,180f), randomSeed=seed };
            ps.Emit(data,1);
        }

        private static float DistanceSquared(Vector3 point)
        {
            var ear = ActiveListener.Current;
            return ear == null ? 0f : (point - ear.transform.position).sqrMagnitude;
        }

        public static bool Muzzle(Vector3 pos, Vector3 direction, bool enemy)
        {
            var b=Get(); if (b==null) return false;
            float d=DistanceSquared(pos); if(d>260f*260f) return true;
            Vector3 n=direction.sqrMagnitude>.0001f?direction.normalized:Vector3.forward;
            Color hot = enemy ? new Color(1f,.61f,.32f,.92f) : new Color(1f,.84f,.57f,.86f);
            b.Emit(Brush.Iris,pos+n*.10f,n*2.2f,b.Rand(.33f,.54f),.055f,hot,true);
            if(d > 110f*110f) return true;
            b.Emit(Brush.Pin,pos+n*.16f,n*1.6f,.19f,.065f,new Color(1f,.96f,.78f,.8f),true);
            b.Emit(Brush.Vapor,pos+n*.21f,n*b.Rand(.8f,1.7f)+Vector3.up*.62f,b.Rand(.2f,.37f),b.Rand(.19f,.36f),new Color(.47f,.49f,.52f,.47f));
            return true;
        }

        public static bool Contact(ShotEffects.HitSurface surface, Vector3 pos, Vector3 normal)
        {
            var b=Get(); if(b==null)return false;
            float d=DistanceSquared(pos); if(d>225f*225f)return true;
            Vector3 n=normal.sqrMagnitude>.001f?normal.normalized:Vector3.up;
            bool metal=surface==ShotEffects.HitSurface.Metal, earth=surface==ShotEffects.HitSurface.Dirt;
            int count=d>105f*105f?3:(metal?12:(earth?7:9));
            if(metal) b.Emit(Brush.Pin,pos,Vector3.zero,.27f,.071f,new Color(.83f,.93f,1f,.9f),true);
            else b.Emit(earth?Brush.Silt:Brush.Vapor,pos+n*.04f,n*b.Rand(.45f,.85f),earth?.84f:.62f,b.Rand(.35f,.7f),
                earth?new Color(.45f,.34f,.23f,.69f):new Color(.64f,.60f,.53f,.70f),true);
            for(int i=0;i<count;i++)
            {
                Vector3 spread=b.Unit(); if(Vector3.Dot(n,spread)<0f)spread=Vector3.Reflect(spread,n);
                Vector3 dir=(n*.48f+spread).normalized;
                if(metal && i%4!=3)
                    b.Emit(Brush.Streak,pos,dir*b.Rand(3.2f,9.7f),b.Rand(.035f,.09f),b.Rand(.11f,.36f),new Color(1f,b.Rand(.57f,.92f),.31f,.95f));
                else if(metal) b.Emit(Brush.Flake,pos,dir*b.Rand(1.5f,4.7f),b.Rand(.04f,.10f),b.Rand(.17f,.36f),new Color(.74f,.79f,.84f,.88f));
                else if(i%3==0)
                    b.Emit(earth?Brush.Grit:Brush.Silt,pos,dir*b.Rand(.5f,1.5f)+Vector3.up*.25f,b.Rand(.15f,.34f),b.Rand(.28f,.62f),
                        earth?new Color(.46f,.34f,.23f,.78f):new Color(.61f,.60f,.57f,.67f));
                else b.Emit(Brush.Stone,pos,dir*b.Rand(1.6f,4.8f),b.Rand(.045f,.115f),b.Rand(.16f,.48f),
                        earth?new Color(.42f,.29f,.19f,.91f):new Color(.73f,.70f,.63f,.94f));
            }
            return true;
        }

        public static bool Detonation(Vector3 at,float strength)
        {
            var b=Get(); if(b==null)return false;
            float d=DistanceSquared(at), k=Mathf.Lerp(.65f,1.18f,Mathf.Clamp01(strength));
            if(d>480f*480f)return true;
            bool far=d>150f*150f;
            var hot=new Color(1f,.84f,.59f,.89f);
            Vector3 up=Vector3.up;
            b.Emit(Brush.Bloom,at+up*.7f*k,up*.75f,3.8f*k,.28f,hot,true);
            for(int i=0;i<(far?3:9);i++)
            {
                Vector3 v=b.Unit(); v.y=Mathf.Abs(v.y);
                b.Emit(Brush.Tongue,at+(v*.54f+up*.28f)*k,(v*2f+up*b.Rand(.35f,1.8f))*k,
                    b.Rand(1.1f,2.4f)*k,b.Rand(.21f,.54f),new Color(1f,b.Rand(.53f,.83f),.31f,.89f),true);
            }
            for(int i=0;i<(far?3:10);i++)
            {
                Vector3 v=b.Unit(); v.y=Mathf.Abs(v.y);
                b.Emit(i%3==0?Brush.Vapor:Brush.Soot,at+(v*b.Rand(.25f,.9f)+up*.45f)*k,
                    (v*b.Rand(.5f,1.6f)+up*b.Rand(.85f,2.35f))*k,b.Rand(1.4f,2.7f)*k,b.Rand(1.15f,2.8f),
                    i%3==0?new Color(.54f,.45f,.36f,.63f):new Color(.28f,.27f,.26f,.74f));
            }
            if(far)return true;
            // Dust only blooms against an actual floor. Never draw a horizontal contact in mid-air.
            if(Physics.Raycast(at+up*.45f,Vector3.down,out var hit,2.6f,~0,QueryTriggerInteraction.Ignore) && hit.normal.y>.65f)
            {
                Vector3 foot=hit.point+hit.normal*.09f;
                b.Emit(Brush.Ring,foot,up*.09f,4.3f*k,.46f,new Color(.72f,.60f,.48f,.44f));
                for(int i=0;i<8;i++){
                    float a=(i+b.Rand(-.31f,.31f))*Mathf.PI*.25f;
                    Vector3 drift=new Vector3(Mathf.Cos(a),.13f,Mathf.Sin(a));
                    b.Emit(Brush.Mist,foot+drift*.7f*k,drift*b.Rand(1.8f,3.9f)*k,
                        b.Rand(.72f,1.42f)*k,b.Rand(.5f,1.16f),new Color(.59f,.51f,.42f,.60f));
                }
            }
            for(int i=0;i<25;i++){
                Vector3 v=b.Unit();v.y=Mathf.Abs(v.y)+.11f;
                b.Emit(i%4==0?Brush.Flake:(i%3==0?Brush.Glass:Brush.Cinder),at+up*.55f*k+v*.34f*k,v*b.Rand(2.1f,7.3f)*k,
                    b.Rand(.05f,.15f)*k,b.Rand(.34f,1.4f),
                    i%4==0?new Color(.48f,.45f,.40f,.92f):(i%3==0?new Color(.73f,.82f,.83f,.76f):hot));
            }
            return true;
        }

        // A second pulse extends the current light rather than starting an older coroutine
        // which might switch the newer pulse off. Light ranking is local; it never affects shots.
        private struct Pulse { public Light light; public float authored, start, duration, scale; }
        private readonly Pulse[] pulses = new Pulse[8];
        private int pulseCount;

        public static bool LightFlash(Light light,float duration)
        {
            var b=Get(); if(b==null)return false;
            if(light==null || DistanceSquared(light.transform.position)>85f*85f)return true;
            bool vr=UnityEngine.XR.XRSettings.isDeviceActive;
            int slot=-1;
            for(int i=0;i<b.pulseCount;i++) if(b.pulses[i].light==light) { slot=i; break; }
            if(slot<0){
                if(b.pulseCount>=b.pulses.Length)return true;
                slot=b.pulseCount++;
                b.pulses[slot]=new Pulse {light=light, authored=light.intensity};
            }
            Pulse pulse=b.pulses[slot]; pulse.start=Time.time;
            pulse.duration=Mathf.Clamp(duration,.025f,vr?.045f:.09f); pulse.scale=vr?.47f:.8f;
            b.pulses[slot]=pulse;
            light.intensity=pulse.authored*pulse.scale; light.enabled=true;
            return true;
        }

        private void Update()
        {
            for(int i=pulseCount-1;i>=0;i--)
            {
                Pulse p=pulses[i];float t=(Time.time-p.start)/p.duration;
                if(p.light!=null && t<1f) {p.light.intensity=p.authored*p.scale*(1f-t)*(1f-t);continue;}
                if(p.light!=null){p.light.enabled=false;p.light.intensity=p.authored;}
                pulses[i]=pulses[--pulseCount]; pulses[pulseCount]=default;
            }
        }

        private void OnDestroy()
        {
            for(int i=0;i<styles.Length;i++) if(styles[i]!=null) Destroy(styles[i]);
            if(bank==this) bank=null;
        }
    }
}
