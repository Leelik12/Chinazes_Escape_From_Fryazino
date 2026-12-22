using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Car
{
    // One instance per styled wheel; shares the contact and slip already computed by WheelEffects.
    // No extra wheel raycasts, render textures, gameplay forces, RPCs or Update method.
    [DisallowMultipleComponent]
    public sealed class VehicleSurfaceArt : MonoBehaviour
    {
        private ParticleSystem spray, chips, gravel, compression;
        private Transform axle;
        private float side, sprayBudget, chipBudget;
        private uint seed = 0xa15147b9u;

        public static void Tick(ParticleSystem rubber, ParticleSystem soil, WheelEffects.Surface surface,
            float wet, float slip, float speed, bool grounded, RaycastHit contact, Vector3 forward,
            Vector3 travel, float settle, float smokeRate, float dustRate, float dustFullSpeed)
        {
            ParticleSystem anchor = rubber != null ? rubber : soil;
            if (anchor == null || !anchor.gameObject.activeInHierarchy) return;
            if (!anchor.TryGetComponent(out VehicleSurfaceArt art))
            {
                art = anchor.gameObject.AddComponent<VehicleSurfaceArt>();
                art.Bind(rubber, soil);
            }
            art.Paint(rubber, soil, surface, wet, slip, speed, grounded, contact, forward,
                travel, settle, smokeRate, dustRate, dustFullSpeed);
        }

        private void Bind(ParticleSystem rubber, ParticleSystem soil)
        {
            if (rubber != null) WakeBrush.Cloud(rubber, 0, .38f, 1.0f, .29f, .65f, 72);
            if (soil != null) WakeBrush.Cloud(soil, 1, .34f, .78f, .19f, .46f, 52);
            // Emit at each resolved contact, leaving particles behind when the wheel/camera moves.
            spray = WakeBrush.NewManual(transform, "Tyre fan droplets", WakeBrush.Detail, 2, 54, .38f, true);
            chips = WakeBrush.NewManual(transform, "Grass and clay flecks", WakeBrush.Detail, 3, 18, .38f, false);
            var effects = GetComponentInParent<WheelEffects>();
            axle = effects != null ? effects.transform : transform.parent;
            seed ^= unchecked((uint)GetEntityId().GetHashCode());
        }

        private static void Rate(ParticleSystem p, float r)
        {
            if (p == null) return;
            var e = p.emission;
            e.rateOverTime = r;
        }

        private void Paint(ParticleSystem rubber, ParticleSystem soil, WheelEffects.Surface surface,
            float wet, float slip, float speed, bool grounded, RaycastHit hit, Vector3 forward,
            Vector3 travel, float settle, float smokeRate, float dustRate, float dustFullSpeed)
        {
            wet = Mathf.Clamp01(wet);
            bool moving = grounded && speed >= 1.45f && speed < 95f && Time.deltaTime > 0;
            float drive = moving ? Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(1.45f,Mathf.Max(6f,dustFullSpeed),speed)) : 0f;
            bool asphalt = surface == WheelEffects.Surface.Asphalt;
            bool grass = surface == WheelEffects.Surface.Grass;
            bool stones = surface == WheelEffects.Surface.Gravel;
            float dry = 1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.04f,.22f,wet));
            float dust = (grass ? .52f : stones ? .54f : 0f) * dry * drive;
            float sprayWeight = wet * drive * (grass ? .21f : 1f);
            Color pigment = grass ? new Color(.49f,.45f,.30f,.47f) : stones ? new Color(.69f,.56f,.40f,.38f) :
                new Color(.53f,.52f,.49f,.23f);
            Rate(rubber, moving && asphalt ? slip * dry * Mathf.Min(32f, smokeRate) : 0f);
            Rate(soil, dust * Mathf.Min(28f,dustRate) * (.66f + .30f * slip));
            // Wet marks, fans and contact bands never emit opaque dust. Old motes naturally die.
            if (grounded && rubber != null)
            {
                rubber.transform.position = hit.point + hit.normal * .11f;
                var m = rubber.main;
                m.startColor = new Color(.62f,.66f,.69f,.32f + .12f * slip);
            }
            if (grounded && soil != null)
            {
                soil.transform.position = hit.point + hit.normal * .09f;
                var m = soil.main;
                m.startColor = pigment;
            }
            if (!grounded) { sprayBudget=chipBudget=0f;return; }
            Vector3 normal = hit.normal;
            Vector3 roll = Vector3.ProjectOnPlane(travel,normal).normalized;
            if (roll.sqrMagnitude < .5f) roll = Vector3.ProjectOnPlane(forward,normal).normalized;
            if (roll.sqrMagnitude < .5f) return;
            Vector3 carSide = axle != null ? axle.right : Vector3.Cross(normal,forward);
            Vector3 cross = Vector3.Cross(normal,roll);
            if (Vector3.Dot(cross,carSide)<0f) cross=-cross;
            if (Mathf.Abs(side) < .5f && axle != null)
                side = axle.InverseTransformPoint(hit.point).x < 0 ? -1f : 1f;
            Vector3 outside = cross * side;
            Vector3 origin = hit.point + normal * .067f;
            if (settle > 0f && dry > .18f)
            {
                // Compact fan at the actual compressed corner; no full-car billow.
                if (compression == null)
                    compression = WakeBrush.NewManual(transform,"Suspension release",WakeBrush.Volume,1,16,-.05f,false);
                int count=1+Mathf.RoundToInt((asphalt ? 2f : 5f)*settle);
                float alpha=pigment.a; pigment.a=alpha*dry*(.64f+.31f*settle);
                for (int j=0;j<count;j++)
                {
                    float r=WakeBrush.NextUnit(ref seed), q=WakeBrush.NextUnit(ref seed);
                    Vector3 velocity=outside*(.55f+1.15f*r)-roll*(.30f+q*.96f)+normal*(.18f+.36f*r);
                    WakeBrush.Emit(compression,origin+outside*(r*.14f),velocity,.17f+q*.24f,.22f+.19f*q,pigment,r*360f);
                }
            }

            if (!moving) { sprayBudget=chipBudget=0f;return; }
            float dt = Mathf.Min(.06f, Time.deltaTime);
            sprayBudget = Mathf.Min(4f, sprayBudget + dt * sprayWeight * (24f + 12f * slip));
            chipBudget = Mathf.Min(2f, chipBudget + dt * (stones ? (1.3f+4.4f*slip) : grass ? 3f : 0f)*drive);
            while (sprayBudget >= 1f)
            {
                sprayBudget--;
                float r=WakeBrush.NextUnit(ref seed), q=WakeBrush.NextUnit(ref seed);
                WakeBrush.Emit(spray, origin + outside * (.03f+.08f*r),
                    -roll*(1.0f+drive*3.0f+r) + normal*(.65f+1.4f*q) + outside*(1.2f+1.65f*r),
                    Mathf.Lerp(.10f,.22f,r), .22f+.18f*q, new Color(.68f,.84f,.96f,.50f+.22f*r), r*360f);
            }
            while (chipBudget >= 1f)
            {
                chipBudget--;
                float r=WakeBrush.NextUnit(ref seed), q=WakeBrush.NextUnit(ref seed);
                Vector3 v=-roll*(1.3f+2.7f*r) + normal*(.85f+1.45f*q) + outside*(.56f+1.28f*r);
                if (stones)
                {
                    if (gravel == null) gravel = WakeBrush.NewGravel(transform);
                    Color rock = Color.Lerp(new Color(.29f,.30f,.28f),new Color(.75f,.63f,.50f),q) * Mathf.Lerp(1f,.72f,wet);
                    rock.a=1f;
                    if (gravel != null)
                        WakeBrush.Stone(gravel,origin,v,Mathf.Lerp(.04f,.098f,r),.27f+.25f*q,rock,new Vector3(r*360f,q*360f,WakeBrush.NextUnit(ref seed)*360f));
                    else WakeBrush.Emit(chips,origin,v,.06f+r*.042f,.32f+q*.15f,rock,r*360f);
                }
                else if (grass && dry > .18f)
                    WakeBrush.Emit(chips,origin,v,.063f+.048f*r,.24f+.16f*q,new Color(.48f,.57f,.30f,.76f*dry),r*360f);
            }
        }

        private void OnDisable()
        {
            sprayBudget = chipBudget = 0f;
        }
    }

    internal static class WakeBrush
    {
        // Each effect keeps its own stream so unrelated emission never changes its sequence.
        internal static float NextUnit(ref uint state)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state >> 8) * (1f / 16777216f);
        }

        private static Material volume, detail, hot;
        internal static Material Volume => volume != null ? volume : volume=Resources.Load<Material>("Fx/RP_WakeVolumeMat");
        internal static Material Detail => detail != null ? detail : detail=Resources.Load<Material>("Fx/RP_WakeDetailMat");
        internal static Material Hot => hot != null ? hot : hot=Resources.Load<Material>("Fx/RP_WakeHotMat");

        private static Gradient Fade(bool smoke)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white,0), new GradientColorKey(smoke ? new Color(.86f,.89f,.92f) : Color.white,1) },
                new[] { new GradientAlphaKey(smoke ? 0f : .85f,0f), new GradientAlphaKey(1f,smoke ? .18f : .09f),
                    new GradientAlphaKey(smoke ? .52f : .78f,.59f), new GradientAlphaKey(0f,1f) });
            return g;
        }
        internal static void Look(ParticleSystem p, Material material, int row, bool smoke, bool stretch=false)
        {
            if (p == null || material == null) return;
            var r=p.GetComponent<ParticleSystemRenderer>();
            if (r==null) return;
            r.sharedMaterial = material;
            r.renderMode = stretch ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode=ShadowCastingMode.Off; r.receiveShadows=false;
            r.lightProbeUsage=LightProbeUsage.Off; r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            r.velocityScale=stretch ? .035f : 0f; r.lengthScale=stretch ? 1.45f : 1f;
            r.maxParticleSize=smoke ? .42f : .25f; r.minParticleSize=0;
            var sheet=p.textureSheetAnimation;
            sheet.enabled=true; sheet.mode=ParticleSystemAnimationMode.Grid; sheet.numTilesX=4; sheet.numTilesY=4;
            sheet.animation=ParticleSystemAnimationType.WholeSheet; sheet.cycleCount=1;
            sheet.startFrame=0f;
            sheet.frameOverTime=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.Linear(0f,(row*4+.02f)/16f,1f,(row*4+3.96f)/16f));
            var color=p.colorOverLifetime; color.enabled=true; color.color=Fade(smoke);
            var size=p.sizeOverLifetime; size.enabled=true; size.separateAxes=false;
            size.size=new ParticleSystem.MinMaxCurve(1f,smoke ?
                new AnimationCurve(new Keyframe(0,.40f),new Keyframe(.30f,.80f),new Keyframe(1,1.52f)) :
                new AnimationCurve(new Keyframe(0,.74f),new Keyframe(.18f,1f),new Keyframe(1,.50f)));
        }

        internal static void Cloud(ParticleSystem p,int row,float lifeA,float lifeB,float sizeA,float sizeB,int cap)
        {
            if (p==null) return;
            Look(p,Volume,row,true);
            var m=p.main; m.simulationSpace=ParticleSystemSimulationSpace.World;
            m.scalingMode=ParticleSystemScalingMode.Shape; m.maxParticles=cap;
            m.startSize3D=false; m.startSize=new ParticleSystem.MinMaxCurve(sizeA,sizeB);
            m.startLifetime=new ParticleSystem.MinMaxCurve(lifeA,lifeB); m.startRotation3D=false;
            m.startRotation=new ParticleSystem.MinMaxCurve(-1.5f,1.5f);
        }

        internal static ParticleSystem NewManual(Transform parent,string name,Material material,int row,int cap,float gravity,bool stretch)
        {
            var go=new GameObject(name); go.layer=parent.gameObject.layer; go.transform.SetParent(parent,false);
            var ps=go.AddComponent<ParticleSystem>(); ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var m=ps.main; m.playOnAwake=false; m.loop=true; m.simulationSpace=ParticleSystemSimulationSpace.World;
            m.scalingMode=ParticleSystemScalingMode.Shape; m.maxParticles=cap; m.gravityModifier=gravity; m.startSpeed=0f;
            m.cullingMode=ParticleSystemCullingMode.Automatic;
            var em=ps.emission; em.enabled=false;
            var shape=ps.shape; shape.enabled=false;
            Look(ps,material,row,material==Volume,stretch);
            ps.Play(false);
            return ps;
        }

        private static Material gravelMaterial;
        private static Mesh gravelMesh;

        internal static ParticleSystem NewGravel(Transform parent)
        {
            if (gravelMaterial == null)
            {
                Shader shader = Resources.Load<Shader>("Fx/WheelGravelRock");
                if (shader == null || !shader.isSupported) return null;
                gravelMaterial = new Material(shader) {name="Local gravel facets",hideFlags=HideFlags.DontSave};
            }
            if (gravelMesh == null)
            {
                Vector3[] forms={ new(-.52f,-.21f,-.25f),new(.39f,-.28f,-.45f),new(.41f,-.14f,.22f),
                    new(-.20f,-.18f,.49f),new(-.26f,.34f,.09f),new(.16f,.19f,-.19f) };
                int[] faces={0,5,1,0,4,5,1,5,2,2,5,4,2,4,3,3,4,0,0,1,2,0,2,3};
                var verts=new Vector3[faces.Length]; var tris=new int[faces.Length];
                for(int i=0;i<faces.Length;i++){verts[i]=forms[faces[i]];tris[i]=i;}
                gravelMesh=new Mesh {name="Angular coarse road stone",hideFlags=HideFlags.DontSave};
                gravelMesh.vertices=verts;gravelMesh.triangles=tris;gravelMesh.RecalculateNormals();
                gravelMesh.RecalculateBounds();gravelMesh.UploadMeshData(true);
            }
            var p=NewManual(parent,"Coarse gravel",gravelMaterial,0,9,.88f,false);
            var r=p.GetComponent<ParticleSystemRenderer>();
            r.renderMode=ParticleSystemRenderMode.Mesh;
            r.mesh=gravelMesh;
            r.SetActiveVertexStreams(new System.Collections.Generic.List<ParticleSystemVertexStream>
                {ParticleSystemVertexStream.Position,ParticleSystemVertexStream.Normal,ParticleSystemVertexStream.Color});
            var m=p.main;m.startRotation3D=true;
            var sheet=p.textureSheetAnimation;sheet.enabled=false;
            var spin=p.rotationOverLifetime;spin.enabled=true;spin.separateAxes=true;
            spin.x=new ParticleSystem.MinMaxCurve(-12f,12f);
            spin.y=new ParticleSystem.MinMaxCurve(-8f,8f);
            spin.z=new ParticleSystem.MinMaxCurve(-10f,10f);
            return p;
        }

        internal static void Stone(ParticleSystem ps,Vector3 position,Vector3 velocity,float size,float life,Color color,Vector3 rotation)
        {
            if(!ps.isPlaying) ps.Play(false);
            var p=new ParticleSystem.EmitParams {position=position,velocity=velocity,startSize=size,startLifetime=life,
                startColor=color,rotation3D=rotation,applyShapeToPosition=false};
            ps.Emit(p,1);
        }

        internal static void Emit(ParticleSystem ps,Vector3 position,Vector3 velocity,float size,float life,Color color,float rotation)
        {
            if(ps==null) return;
            if(!ps.isPlaying) ps.Play(false);
            var e=new ParticleSystem.EmitParams { position=position, velocity=velocity, startSize=size,
                startLifetime=life, startColor=color, rotation=rotation, applyShapeToPosition=false };
            ps.Emit(e,1);
        }
    }
}
