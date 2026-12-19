using UnityEngine;
using UnityEngine.Audio;
using RacingProject.Car;
using RacingProject.Network;

namespace RacingProject.Audio
{
    // Мотор машины игроков из четырёх зацикленных слоёв, записанных на своих оборотах (холостые, низкие, средние,
    // высокие): соседние слои плавно сменяют друг друга, высота тона следует оборотам. Под нагрузкой мотор громче
    // и ярче, на сбросе газа глуше. Переключение передачи — стук и короткий провал, сброс газа на высоких
    // оборотах — хлопки в выхлоп. Обороты, газ и передачу считает водитель и передаёт напарнику
    public class CarEngineAudio : RoleSyncedBehaviour
    {
        [SerializeField] private CarControllerSample car;
        [Tooltip("Слои по возрастанию оборотов")]
        [SerializeField] private AudioClip[] layers = new AudioClip[0];
        [Tooltip("Closed-throttle takes in the same RPM order. Missing takes fall back to the driven loop.")]
        [SerializeField] private AudioClip[] coastLayers = new AudioClip[0];
        [Tooltip("Обороты, на которых записан каждый слой (Tools/Audio/generate_vehicle_sounds.py)")]
        [SerializeField] private float[] layerRpm = { 820f, 1900f, 3400f, 5400f };
        [SerializeField] private AudioMixerGroup output;
        [SerializeField, Range(0f, 1f)] private float volume = 0.75f;
        [Tooltip("0 — звук в голове (как у водителя в салоне), 1 — от машины")]
        [SerializeField, Range(0f, 1f)] private float spatialBlend = 0.35f;

        [Header("Обороты")]
        [SerializeField] private float idleRpm = 820f;
        [SerializeField] private float redlineRpm = 5600f;
        [Tooltip("Скорость, с которой стрелка оборотов догоняет нужное значение, доля в секунду")]
        [SerializeField] private float rpmResponse = 6f;

        [Header("Нагрузка")]
        [Tooltip("Срез высоких частот на сбросе газа и под полной нагрузкой, Гц")]
        [SerializeField] private float offLoadCutoff = 1400f;
        [SerializeField] private float onLoadCutoff = 16000f;
        [SerializeField, Range(0f, 1f)] private float offLoadVolume = 0.55f;

        [Header("Хлопки и переключения")]
        [Tooltip("Точка выхлопа (хлопки звучат оттуда)")]
        [SerializeField] private Transform exhaust;
        [SerializeField, Range(0f, 1f)] private float backfireChance = 0.6f;
        [Tooltip("Хлопки — только со сброса газа выше этой доли оборотов")]
        [SerializeField, Range(0f, 1f)] private float backfireRpm = 0.55f;

        private AudioSource[] sources;
        private AudioLowPassFilter[] filters;
        private AudioSource[] coastSources;
        private AudioLowPassFilter[] coastFilters;
        private float cabinMix;
        private float roleGain;
        private double startDsp;
        private float rpm01;
        private float throttle;
        private int gear;
        private bool misfire;
        private float smoothRpm;
        private float smoothLoad;
        private float lastThrottle;
        private int lastGear = -1;
        private float shiftDip;
        private float misfireDip;
        private float nextPop;

        private void Start()
        {
            int count = Mathf.Min(layers.Length, layerRpm.Length);
            sources = new AudioSource[count];
            filters = new AudioLowPassFilter[count];
            coastSources = new AudioSource[count];
            coastFilters = new AudioLowPassFilter[count];
            startDsp = AudioSettings.dspTime;
            for (int i = 0; i < count; i++)
            {
                sources[i] = MakeLayer("EngineDrive " + i, layers[i], out filters[i]);
                if (coastLayers != null && i < coastLayers.Length)
                    coastSources[i] = MakeLayer("EngineCoast " + i, coastLayers[i], out coastFilters[i]);
            }
            smoothRpm = idleRpm;
        }

        private AudioSource MakeLayer(string name, AudioClip clip, out AudioLowPassFilter filter)
        {
            filter = null;
            if (clip == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.clip = clip;
            source.loop = true;
            source.volume = 0f;
            source.priority = 93;
            source.spatialBlend = spatialBlend;
            source.minDistance = 6f;
            source.maxDistance = 140f;
            source.dopplerLevel = 0f;
            source.outputAudioMixerGroup = output;
            filter = go.AddComponent<AudioLowPassFilter>();
            filter.lowpassResonanceQ = 1f;
            return source;
        }

        private void Blend(AudioSource source, AudioLowPassFilter filter, float gain, float pitch, float cutoff, float dt)
        {
            if (source == null) return;
            source.volume = Mathf.MoveTowards(source.volume, gain, dt * 6f);
            source.pitch = pitch;
            filter.cutoffFrequency = cutoff;
            if (source.volume > 0.0015f && !source.isPlaying && !AudioListener.pause)
            {
                // Inactive RPM bands don't consume real voices. Re-entry does not retrigger a fixed attack.
                source.timeSamples = (int)(((AudioSettings.dspTime - startDsp) * source.clip.frequency) % Mathf.Max(1, source.clip.samples));
                source.Play();
            }
            else if (source.volume < 0.0007f && source.isPlaying) source.Stop();
        }

        private void Update()
        {
            if (sources == null) return;
            // Водитель (и одиночная игра) считает сам, у напарника значения приходят по сети
            if (IsLocallyControlled && car != null)
            {
                rpm01 = car.EngineRpm01;
                throttle = car.Throttle;
                gear = car.CurrentGear;
                misfire = car.Misfiring;
            }

            float dt = Time.deltaTime;
            float targetRpm = Mathf.Lerp(idleRpm, redlineRpm, Mathf.Clamp01(rpm01));
            smoothRpm = Mathf.Lerp(smoothRpm, targetRpm, 1f - Mathf.Exp(-rpmResponse * dt));
            smoothLoad = Mathf.Lerp(smoothLoad, throttle, 1f - Mathf.Exp(-8f * dt));

            UpdateEvents(dt);

            float load = Mathf.Clamp01(smoothLoad);
            var role = LocalPlayerRole.Current;
            cabinMix = Mathf.MoveTowards(cabinMix, role == PlayerRole.Driver ? 1f : role == PlayerRole.Solo ? .36f : 0f, dt * 3f);
            roleGain = Mathf.MoveTowards(roleGain, role == PlayerRole.None ? 0f : 1f, dt * 3f);
            float master = roleGain * volume * Mathf.Lerp(offLoadVolume, 1f, Mathf.Sqrt(load)) *
                           (1f - shiftDip * .58f) * (1f - misfireDip * .62f);
            float openness = Mathf.Lerp(.16f, 1f, Mathf.Sqrt(load));
            float cutoff = Mathf.Clamp(Mathf.Lerp(offLoadCutoff, onLoadCutoff, openness) * Mathf.Lerp(1f, .52f, cabinMix), 600f, 19800f);
            float drive = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.08f, .88f, load));
            for (int i = 0; i < sources.Length; i++)
            {
                float band = master * LayerWeight(i, smoothRpm);
                float pitch = Mathf.Clamp(smoothRpm / Mathf.Max(1f, layerRpm[i]), .5f, 2.2f) * (1f - misfireDip * .13f);
                bool hasCoast = coastSources[i] != null;
                Blend(sources[i], filters[i], band * (hasCoast ? Mathf.Sqrt(drive) : 1f), pitch, cutoff, dt);
                if (hasCoast) Blend(coastSources[i], coastFilters[i], band * Mathf.Sqrt(1f - drive), pitch, cutoff * .82f, dt);
            }
        }

        // Вес слоя: треугольник по логарифму оборотов между соседними слоями, сумма весов — около единицы по мощности
        private float LayerWeight(int i, float rpm)
        {
            int count = Mathf.Min(sources.Length, layerRpm.Length);
            if (i >= count) return 0f;
            float x = Mathf.Log(rpm);
            float center = Mathf.Log(layerRpm[i]);
            float w;
            if (x <= center)
                w = i == 0 ? 1f : Mathf.InverseLerp(Mathf.Log(layerRpm[i - 1]), center, x);
            else
                w = i == count - 1 ? 1f : 1f - Mathf.InverseLerp(center, Mathf.Log(layerRpm[i + 1]), x);
            // Равная мощность при смешивании
            return Mathf.Sin(w * Mathf.PI * 0.5f);
        }

        private void UpdateEvents(float dt)
        {
            shiftDip = Mathf.MoveTowards(shiftDip, 0f, dt * 5f);
            misfireDip = Mathf.MoveTowards(misfireDip, misfire ? 1f : 0f, dt * (misfire ? 30f : 8f));

            if (LocalPlayerRole.Current == PlayerRole.None) { lastGear = -1; nextPop = 0f; lastThrottle = 0f; return; }
            if (lastGear >= 0 && gear != lastGear && gear != 0)
            {
                shiftDip = 1f;
                SoundLibrary.Play(SoundLibrary.Sfx.GearShift, transform.position, 0.8f);
            }
            lastGear = gear;

            // Сброс газа на высоких оборотах — хлопок, иногда очередь хлопков
            bool lifted = lastThrottle > 0.6f && throttle < 0.15f;
            if (lifted && rpm01 > backfireRpm && Random.value < backfireChance)
                nextPop = Time.time + Random.Range(0.05f, 0.18f);
            if (nextPop > 0f && Time.time >= nextPop)
            {
                nextPop = throttle < 0.15f && rpm01 > backfireRpm * 0.8f && Random.value < 0.35f ? Time.time + Random.Range(0.12f, 0.3f) : 0f;
                Vector3 at = exhaust != null ? exhaust.position : transform.position;
                SoundLibrary.Play(SoundLibrary.Sfx.Backfire, at, Random.Range(0.6f, 1f));
            }
            lastThrottle = throttle;
        }

        public override void Serialize(SyncStream stream)
        {
            byte rpmByte = (byte)Mathf.RoundToInt(Mathf.Clamp01(rpm01 / 1.05f) * 255f);
            byte throttleByte = (byte)Mathf.RoundToInt(Mathf.Clamp01(throttle) * 255f);
            byte gearByte = (byte)Mathf.Clamp(gear, 0, 255);
            bool misfireFlag = misfire;
            stream.Serialize(ref rpmByte);
            stream.Serialize(ref throttleByte);
            stream.Serialize(ref gearByte);
            stream.Serialize(ref misfireFlag);
            if (!stream.IsWriting)
            {
                rpm01 = rpmByte / 255f * 1.05f;
                throttle = throttleByte / 255f;
                gear = gearByte;
                misfire = misfireFlag;
            }
        }
    }
}
