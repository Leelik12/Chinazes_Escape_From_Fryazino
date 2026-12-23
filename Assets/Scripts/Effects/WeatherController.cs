using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using RacingProject.Audio;
using RacingProject.Car;
using RacingProject.Network;

namespace RacingProject.Effects
{
    // Погода раунда (её выбирает сервер в RoomController, у обоих игроков одна): дождь идёт вокруг слушателя,
    // асфальт, бордюры и разметка становятся тёмными и глянцевыми (в них отражаются фары), из-под колёс летят
    // брызги, по крыше стучит. В грозу — молнии (вспышка солнца и неба) и гром с задержкой по «расстоянию».
    // Сами молнии у каждого игрока свои: синхронна погода, а не каждый разряд
    public class WeatherController : MonoBehaviour
    {
        [SerializeField] private RoomController room;
        [Tooltip("Частицы дождя: летят вокруг слушателя (мировые координаты)")]
        [SerializeField] private ParticleSystem rain;
        [SerializeField] private float rainRate = 5000f;
        [SerializeField] private float stormRate = 9000f;
        [Tooltip("Материалы, которые мокнут (клоны на время раунда, ассеты не меняются)")]
        [SerializeField] private Material[] wetMaterials = new Material[0];
        [SerializeField, Range(0f, 1f)] private float wetSmoothness = 0.82f;
        [SerializeField, Range(0f, 1f)] private float wetDarken = 0.62f;
        [SerializeField] private WetSurfaceOverride[] wetSurfaceOverrides = new WetSurfaceOverride[0];
        [SerializeField] private WetMaterialOverride[] wetMaterialOverrides = new WetMaterialOverride[0];

        [Header("Звук")]
        [SerializeField] private AudioClip rainClip;
        [SerializeField] private AudioClip roofClip;
        [SerializeField] private AudioMixerGroup output;
        [SerializeField, Range(0f, 1f)] private float rainVolume = 0.55f;
        [SerializeField, Range(0f, 1f)] private float roofVolume = 0.5f;

        [Header("Гроза")]
        [SerializeField] private Light sun;
        [SerializeField] private Vector2 lightningInterval = new Vector2(10f, 30f);
        [SerializeField] private float lightningIntensity = 3.5f;
        [SerializeField] private Color lightningColor = new Color(0.75f, 0.82f, 1f);
        [Tooltip("Насколько гуще туман в дождь")]
        [SerializeField] private float rainFogMultiplier = 1.25f;

        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BumpScaleId = Shader.PropertyToID("_BumpScale");
        private static readonly int ChannelId = Shader.PropertyToID("_SmoothnessTextureChannel");

        [System.Serializable]
        private struct WetSurfaceOverride
        {
            public Renderer renderer;
            [Min(0)] public int materialSlot;
            [Range(0f, 1f)] public float smoothness;
            [Range(0f, 1f)] public float normalRetention;
        }

        [System.Serializable]
        private struct WetMaterialOverride
        {
            public Material material;
            [Range(0f, 1f)] public float smoothness;
            [Range(0f, 1f)] public float normalRetention;
        }

        private class WetMaterial
        {
            public Material clone;
            public float smoothness;
            public Color color;
            public float bump;
            public float wetSmoothness, wetNormalRetention;
            public bool albedoSmoothness;
        }

        private readonly List<WetMaterial> wet = new List<WetMaterial>();
        // Погода сейчас: 0 — сухо, 1 — дождь, 2 — гроза (капли на стекле и дворники, WindshieldRain)
        public static int Current { get; private set; }
        internal static float SurfaceWetness => WheelEffects.Wetness;
        internal static float StormSheet { get; private set; }
        private int weather = -1;
        private float wetness;
        private AudioSource rainSource;
        private AudioSource roofSource;
        private float nextLightning;
        private float flash;
        private float sunIntensity;
        private Color sunColor;
        private Color ambient;
        private Color sceneAmbient;
        private float fogDensity;
        private readonly List<float> pendingThunder = new List<float>();

        private RoadWeatherInk ink;
        private CityFireInk fireInk;
        private float appliedWet = -2f;
        private bool wetBound;
        private bool rainConfigured, lastVr, lastOutside;
        private int lastBudgetWeather = -1;
        private Vector3 previousEye;
        private Vector3 rainWind;
        private float nextWindSample;
        private bool haveEye;
        private readonly List<Renderer> changedRenderers = new List<Renderer>();
        private readonly List<Material> wetSlots = new List<Material>(8);
        private readonly Dictionary<Material, Material> originals = new Dictionary<Material, Material>();

        private void Awake()
        {
            if (room == null) room = FindFirstObjectByType<RoomController>();
            if (sun != null)
            {
                sunIntensity = sun.intensity;
                sunColor = sun.color;
            }
            ambient = RenderSettings.ambientLight;
            sceneAmbient = ambient;
            fogDensity = RenderSettings.fogDensity;
            FogZones.BaseDensity = fogDensity;
            ink = gameObject.AddComponent<RoadWeatherInk>();
            ink.Prepare(rain);
            fireInk=gameObject.AddComponent<CityFireInk>();
            rainSource = CreateLoop("Rain", rainClip);
            roofSource = CreateLoop("RainRoof", roofClip);
            if (rain != null)
            {
                var emission = rain.emission;
                emission.rateOverTime = 0f;
            }
        }

        private AudioSource CreateLoop(string name, AudioClip clip)
        {
            if (clip == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.volume = 0f;
            source.spatialBlend = 0f;
            source.outputAudioMixerGroup = output;
            return source;
        }

        // Клоны мокнущих материалов подставляются во все рендереры сцены один раз, при первом дожде
        private void MakeWetClones()
        {
            var map = new Dictionary<Material, Material>();
            foreach (Material source in wetMaterials)
            {
                if (source == null || map.ContainsKey(source)) continue;
                float target = wetSmoothness;
                float normalRetention = .55f;
                foreach (var surface in wetMaterialOverrides)
                {
                    if (surface.material != source) continue;
                    target = surface.smoothness;
                    normalRetention = surface.normalRetention;
                    break;
                }
                map[source] = MakeWetClone(source, target, normalRetention);
            }
            foreach (Renderer renderer in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                wetSlots.Clear();
                renderer.GetSharedMaterials(wetSlots);
                bool changed = false;
                for (int i = 0; i < wetSlots.Count; i++)
                    if (wetSlots[i] != null && map.TryGetValue(wetSlots[i], out Material clone))
                    {
                        // Tight parking slabs need a rougher wet response than the main
                        // approach. A slot-specific clone leaves all other users untouched.
                        foreach (var surface in wetSurfaceOverrides)
                        {
                            if (surface.renderer != renderer || surface.materialSlot != i) continue;
                            clone = MakeWetClone(wetSlots[i], surface.smoothness, surface.normalRetention);
                            break;
                        }
                        wetSlots[i] = clone;
                        changed = true;
                    }
                if (changed) { renderer.SetSharedMaterials(wetSlots); changedRenderers.Add(renderer); }
            }
            wetSlots.Clear();
            wetBound = true;
        }

        private Material MakeWetClone(Material source, float wetTarget, float wetNormalRetention)
        {
            var clone = new Material(source) { name = source.name + " (Wet)" };
            originals[clone] = source;
            wet.Add(new WetMaterial
            {
                clone = clone,
                smoothness = source.GetFloat(SmoothnessId),
                color = source.GetColor(BaseColorId),
                bump = source.HasProperty(BumpScaleId) ? source.GetFloat(BumpScaleId) : 1f,
                wetSmoothness = wetTarget,
                wetNormalRetention = wetNormalRetention,
                albedoSmoothness = source.IsKeywordEnabled("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A"),
            });
            clone.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            clone.SetFloat(ChannelId, 0f);
            return clone;
        }

        private void Update()
        {
            int current = room != null ? room.Weather : 0;
            if (current != weather)
            {
                weather = current;
                Current = weather;
                if (weather > 0 && !wetBound) MakeWetClones();
                nextLightning = Time.time + Random.Range(lightningInterval.x, lightningInterval.y) * 0.5f;
            }

            float dt = Time.deltaTime;
            // Дорога мокнет за полминуты, а в начале раунда сразу мокрая (дождь шёл и до него)
            float target = weather > 0 ? 1f : 0f;
            wetness = Time.timeSinceLevelLoad < 3f ? target : Mathf.MoveTowards(wetness, target, dt / 30f);
            WheelEffects.Wetness = wetness;
            if (wetBound && (Mathf.Abs(wetness - appliedWet) > .003f ||
                ((wetness <= 0f || wetness >= 1f) && wetness != appliedWet)))
            {
                ApplyWet();
                appliedWet = wetness;
            }

            var listener = ActiveListener.Current;
            Transform eye = listener != null ? listener.transform : null;
            bool outside = eye && !FogZones.Underwater && !RacingProject.Management.BunkerAmbience.OwnsAmbient;
            bool vr = RacingProject.Management.ViewModeService.IsVR;
            if (rain != null)
            {
                if (!rainConfigured || lastVr != vr || weather != lastBudgetWeather || outside != lastOutside)
                {
                    ConfigureRain(vr, outside);
                    rainConfigured = true; lastVr = vr; lastOutside = outside; lastBudgetWeather = weather;
                    nextWindSample = 0f;
                }
                if (outside && weather > 0)
                {
                    ApplyWind();
                    Vector3 origin = eye.position;
                    Vector3 delta = haveEye ? origin - previousEye : Vector3.zero;
                    if (delta.sqrMagnitude > 55f * 55f) { rain.Clear(); delta = Vector3.zero; }
                    // Lead the shallow rain cell while driving fast. World-space droplets do not follow the head.
                    Vector3 lead = Vector3.ClampMagnitude(Vector3.ProjectOnPlane(delta,Vector3.up) / Mathf.Max(.001f,dt) * .32f, 18f);
                    rain.transform.position = origin + lead + Vector3.up * 10f;
                    previousEye = origin; haveEye = true;
                }
                else haveEye = false;
            }
            UpdateStorm(dt, outside, vr);
            if (ink) ink.Sample(eye, weather, dt, rainWind);

            float cover = ink ? ink.ShelterCoverage : 0f;
            float hatch = LocalPlayerRole.Current == PlayerRole.Gunner ? 1f : 0.45f;
            SetLoop(rainSource, weather > 0 ? rainVolume * (weather == 2 ? 1f : 0.75f) * Mathf.Lerp(0.7f, 1f, hatch) * Mathf.Lerp(1f, .56f, cover) : 0f);
            // По крыше стучит громче всего в салоне у водителя
            SetLoop(roofSource, weather > 0 && LocalPlayerRole.Current != PlayerRole.None ? roofVolume * Mathf.Lerp(1f, 0.55f, hatch) * Mathf.Lerp(1f, .19f, cover) : 0f);

            RenderSettings.fogDensity = fogDensity * Mathf.Lerp(1f, Mathf.Min(rainFogMultiplier, vr ? 1.08f : 1.16f), wetness) * FogZones.DensityMultiplier;
        }

        private void ApplyWind()
        {
            if (Time.time < nextWindSample) return;
            nextWindSample = Time.time + .085f;
            float gust = .76f + .24f * Mathf.Sin(Time.time * 1.33f) + .11f * Mathf.Sin(Time.time * 3.08f + .65f);
            rainWind = weather == 2 ? new Vector3(-7.3f * gust, 0f, 3.4f * gust) : new Vector3(-3.1f * gust, 0f, 1.15f);
            var wind = rain.velocityOverLifetime;
            wind.x = rainWind.x; wind.y = 0f; wind.z = rainWind.z;
        }

        private void ConfigureRain(bool vr, bool outside)
        {
            var main = rain.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = vr ? 880 : 1700;
            main.startLifetime = new ParticleSystem.MinMaxCurve(.67f,.98f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(18f,25f);
            main.startSize = new ParticleSystem.MinMaxCurve(.027f,.051f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(.46f,.58f,.72f,.28f), new Color(.75f,.84f,.96f,.53f));
            var shape = rain.shape;
            shape.scale = new Vector3(vr ? 29f : 37f, vr ? 29f : 37f,.5f);
            var wind = rain.velocityOverLifetime;
            wind.enabled=true;wind.space=ParticleSystemSimulationSpace.World;
            wind.x = 0f; wind.y = 0f; wind.z = 0f;
            var emission = rain.emission;
            float limit = weather == 2 ? (vr ? 830f : 1630f) : (vr ? 465f : 930f);
            float want = weather==2 ? stormRate : weather==1 ? rainRate : 0f;
            emission.rateOverTime = outside ? Mathf.Min(Mathf.Max(0f,want),limit) : 0f;
            if(want>0f && outside) { if(!rain.isPlaying)rain.Play(); }
            else rain.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void ApplyWet()
        {
            foreach (WetMaterial material in wet)
            {
                float dry = material.albedoSmoothness ? 0.25f : material.smoothness;
                material.clone.SetFloat(SmoothnessId, Mathf.Lerp(dry, Mathf.Max(dry, material.wetSmoothness), wetness));
                material.clone.SetColor(BaseColorId, Color.Lerp(material.color, material.color * wetDarken, wetness));
                material.clone.SetFloat(BumpScaleId, material.bump * Mathf.Lerp(1f, material.wetNormalRetention, wetness));
                // Без дождя глянец снова из текстуры, как у ассета
                if (wetness <= 0f && material.albedoSmoothness)
                {
                    material.clone.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                    material.clone.SetFloat(ChannelId, 1f);
                    material.clone.SetFloat(SmoothnessId, material.smoothness);
                }
                else if (material.albedoSmoothness && appliedWet <= 0f)
                {
                    material.clone.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                    material.clone.SetFloat(ChannelId, 0f);
                }
            }
        }

        private void UpdateStorm(float dt, bool outside, bool vr)
        {
            if (weather == 2 && Time.time >= nextLightning)
            {
                nextLightning = Time.time + Random.Range(lightningInterval.x, lightningInterval.y);
                flash = 1f;
                if (outside && ink) ink.Strike(ActiveListener.Position);
                // Гром — через 0,4–3 с, как от разряда в 150–1000 м
                pendingThunder.Add(Time.time + Random.Range(0.4f, 3f));
            }
            for (int i = pendingThunder.Count - 1; i >= 0; i--)
            {
                if (Time.time < pendingThunder[i]) continue;
                pendingThunder.RemoveAt(i);
                SoundLibrary.Play2D(SoundLibrary.Sfx.Thunder, Random.Range(0.6f, 1f), Random.Range(0.9f, 1.05f));
            }

            // Single cloud pulse, no post/exposure flash. The existing directional light
            // catches lit roof planes and wet specular; the fill barely moves.
            flash = weather == 2 ? Mathf.MoveTowards(flash, 0f, dt * 2.5f) : 0f;
            float t = 1f - flash;
            float attack = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .23f, t));
            float release = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.23f, 1f, t));
            StormSheet = outside ? attack * release : 0f;
            float lift = Mathf.Lerp(.18f, .43f, TimeOfDay.Night);
            if (vr) lift *= .36f;
            if (sun != null)
            {
                float headroom = Mathf.Max(0f, lightningIntensity - sunIntensity);
                float intensity = sunIntensity + Mathf.Min(lift, headroom) * StormSheet;
                Color color = Color.Lerp(sunColor, lightningColor, StormSheet * (vr ? .12f : .32f));
                if (sun.intensity != intensity) sun.intensity = intensity;
                if (!sun.color.Equals(color)) sun.color = color;
            }
            if (!RacingProject.Management.BunkerAmbience.OwnsAmbient)
            {
                Color fill = ambient * (1f + StormSheet * (vr ? .025f : .071f));
                if (!RenderSettings.ambientLight.Equals(fill)) RenderSettings.ambientLight = fill;
            }
        }

        // Свет без молний — его меняет время суток (TimeOfDay); вспышки грозы идут поверх него
        public void SetBaseLighting(float intensity, Color color, Color ambientColor)
        {
            sunIntensity = intensity;
            sunColor = color;
            ambient = ambientColor;
        }

        private static void SetLoop(AudioSource source, float volume)
        {
            if (source == null) return;
            float current = source.volume;
            float next = Mathf.MoveTowards(current, volume, Time.deltaTime * 0.5f);
            if (current != next) source.volume = next;
            if (next > 0.001f && !source.isPlaying)
            {
                source.time = Random.Range(0f, source.clip.length);
                source.Play();
            }
            else if (next <= 0.001f && source.isPlaying)
                source.Stop();
        }

        private void OnDestroy()
        {
            WheelEffects.Wetness = 0f;
            Current = 0;
            StormSheet = 0f;
            if (sun) { sun.intensity = sunIntensity; sun.color = sunColor; }
            foreach (Renderer r in changedRenderers)
            {
                if (!r) continue;
                wetSlots.Clear();
                r.GetSharedMaterials(wetSlots);
                bool changed = false;
                for (int i=0;i<wetSlots.Count;i++)
                    if (wetSlots[i] && originals.TryGetValue(wetSlots[i],out Material source))
                    {wetSlots[i]=source;changed=true;}
                if (changed) r.SetSharedMaterials(wetSlots);
            }
            wetSlots.Clear();
            foreach (WetMaterial material in wet)
                if (material.clone != null) Destroy(material.clone);
            if(ink) Destroy(ink);
            if(fireInk) Destroy(fireInk);
            // Настройки освещения — свойства сцены, но в редакторе их лучше вернуть как были
            RenderSettings.ambientLight = sceneAmbient;
            RenderSettings.fogDensity = fogDensity;
        }
    }
}
