using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Effects
{
    // Only the two authored exterior districts. Never repurpose the player's damage/weapon systems.
    internal sealed class CityFireInk : MonoBehaviour
    {
        readonly Material[] styles=new Material[4];
        readonly System.Collections.Generic.List<ParticleSystemRenderer> changed = new System.Collections.Generic.List<ParticleSystemRenderer>();
        readonly System.Collections.Generic.List<Material> previous = new System.Collections.Generic.List<Material>();
        float sampleAt;
        static readonly int Night=Shader.PropertyToID("_Night");
        void Start()
        {
            Shader sh=Resources.Load<Shader>("Fx/CityFireInk");
            var flame=Resources.Load<Texture2D>("Fx/CityFireInkFlame");
            var soot=Resources.Load<Texture2D>("Fx/CityFireInkSoot");
            if(!sh || !sh.isSupported || !flame || !soot){enabled=false;return;}
            for(int i=0;i<styles.Length;i++){
                var m=new Material(sh){name="Exterior "+(i%2==0?"flame":"smoke")+(i>=2?" horizon":" street"),hideFlags=HideFlags.DontSave};
                m.SetTexture("_MainTex",i%2==0?flame:soot);m.SetFloat("_Heat",i%2==0?1:0);m.SetFloat("_Far",i>=2?1:0);styles[i]=m;
            }
            foreach(var r in gameObject.scene.GetRootGameObjects())
            {
                if(r.name!="Environment")continue;
                Dress(r.transform.Find("CityFires"),false);
                Dress(r.transform.Find("HorizonFires"),true);
            }
        }
        void Dress(Transform group,bool far)
        {
            if(!group)return;
            foreach(var ps in group.GetComponentsInChildren<ParticleSystem>(true))
            {
                bool fire=ps.name=="Fire";
                if(!fire&&ps.name!="Smoke")continue;
                if(!ps.TryGetComponent<ParticleSystemRenderer>(out var r))continue;
                changed.Add(r);previous.Add(r.sharedMaterial);
                r.sharedMaterial=styles[(far?2:0)+(fire?0:1)];
                r.renderMode=ParticleSystemRenderMode.Billboard;
                r.alignment=ParticleSystemRenderSpace.View; r.shadowCastingMode=ShadowCastingMode.Off;
                r.receiveShadows=false; r.allowRoll=!fire;
                var sheet=ps.textureSheetAnimation;
                sheet.enabled=true;sheet.mode=ParticleSystemAnimationMode.Grid;sheet.numTilesX=4;sheet.numTilesY=4;
                sheet.animation=ParticleSystemAnimationType.WholeSheet;sheet.timeMode=ParticleSystemAnimationTimeMode.Lifetime;
                sheet.startFrame=0f;
                sheet.frameOverTime=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.Linear(0,0,1,.998f));sheet.cycleCount=1;
                var main=ps.main;
                main.maxParticles=Mathf.Min(main.maxParticles,far?(fire?28:40):(fire?66:92));
                r.maxParticleSize=far?.13f:.24f;
            }
        }
        void Update()
        {
            if(Time.unscaledTime<sampleAt)return;sampleAt=Time.unscaledTime+.25f;
            foreach(var m in styles)if(m)m.SetFloat(Night,TimeOfDay.Night);
        }
        void OnDestroy()
        {
            for(int i=0;i<changed.Count;i++)if(changed[i])changed[i].sharedMaterial=previous[i];
            foreach(var m in styles)if(m)Destroy(m);
        }
    }
}
