using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace RacingProject.Audio
{
    // Разовые звуки игры (удары, стекло, обломки, пули, гильзы, сигналы): клипы по видам и общий пул источников.
    // Каждый игрок проигрывает их сам: то, что видят оба (удары, взрывы, выстрелы), приходит в RPC владельцев событий.
    // У вида свой предел одновременных голосов, лишний звук забирает самый старый голос того же вида
    public class SoundLibrary : MonoBehaviour
    {
        public enum Sfx
        {
            ImpactHeavy,
            ImpactLight,
            Glass,
            DebrisClatter,
            Backfire,
            GearShift,
            BulletWhizz,
            HitMetal,
            HitConcrete,
            HitDirt,
            Casing,
            GunOverheat,
            GunCooled,
            BossHorn,
            DeafRing,
            Thunder,
            Splash,
            TireBurst,
            RecoveryReady,
            RecoveryDone,
            CrewCritical,
            CrewDown,
            RadiatorOverheat,
            LauncherEmpty,
            CardsAvailable,
            AchievementUnlock,
            RadioTuneOn,
            RadioTuneOff,
        }

        [Serializable]
        public class Entry
        {
            public Sfx kind;
            public AudioClip[] clips = new AudioClip[0];
            [Range(0f, 1f)] public float volume = 1f;
            [Tooltip("До этого расстояния громкость полная, м")]
            public float minDistance = 4f;
            [Tooltip("Дальше этого звук не слышен, м")]
            public float maxDistance = 120f;
            [Tooltip("Случайный разброс высоты тона, доля")]
            public float pitchJitter = 0.06f;
            [Tooltip("Сколько таких звуков может звучать одновременно")]
            public int maxVoices = 4;
            [Tooltip("Чаще этого один и тот же вид не запускается, с")]
            public float minInterval = 0.02f;
            public AudioMixerGroup output;
        }

        [SerializeField] private Entry[] entries = new Entry[0];
        [SerializeField] private int poolSize = 32;

        [SerializeField] private AudioMixer chaseMixer;
        [SerializeField] private AudioMixer worldMixer;
        [SerializeField] private AudioMixer musicMixer;

        private static SoundLibrary instance;
        private const int ReservedVoices = 5;
        private float focusUntil;
        private float focusNow;
        private float lastFocus = -1f;

        private class Voice
        {
            public AudioSource source;
            public Sfx kind;
            public float startTime;
            public int rank;
        }

        private readonly List<Voice> voices = new List<Voice>();
        private readonly Dictionary<Sfx, Entry> byKind = new Dictionary<Sfx, Entry>();
        private readonly Dictionary<Sfx, float> lastPlay = new Dictionary<Sfx, float>();
        private readonly Dictionary<Sfx, int> lastClip = new Dictionary<Sfx, int>();

        public static bool Ready => instance != null;
        public static AudioMixerGroup CombatOutput => instance != null &&
            instance.byKind.TryGetValue(Sfx.HitMetal, out Entry hit) ? hit.output : null;

        private void Awake()
        {
            instance = this;
            foreach (Entry entry in entries)
            {
                if (entry == null || entry.clips == null || entry.clips.Length == 0) continue;
                if (byKind.ContainsKey(entry.kind)) Debug.LogWarning($"Duplicate SFX: {entry.kind}", this);
                byKind[entry.kind] = entry;
            }
            for (int i = 0; i < poolSize; i++)
            {
                var go = new GameObject("Sfx " + i);
                go.transform.SetParent(transform, false);
                var source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.rolloffMode = AudioRolloffMode.Logarithmic;
                source.dopplerLevel = 0f;
                voices.Add(new Voice { source = source, startTime = float.NegativeInfinity });
            }
        }

        private void LateUpdate()
        {
            float target = Time.unscaledTime < focusUntil ? 1f : 0f;
            focusNow = Mathf.MoveTowards(focusNow, target, Time.unscaledDeltaTime * (target > 0f ? 12f : 2.2f));
            if (Mathf.Abs(lastFocus - focusNow) > 0.015f || (focusNow == 0f && lastFocus != 0f))
                ApplyFocus(focusNow);
        }

        private void ApplyFocus(float amount)
        {
            lastFocus = amount;
            if (chaseMixer != null)
            {
                chaseMixer.SetFloat("ChaseVehicleDb", Mathf.Lerp(-2f, -5f, amount));
                chaseMixer.SetFloat("ChaseCombatDb", Mathf.Lerp(-3f, -7f, amount));
            }
            if (worldMixer != null) worldMixer.SetFloat("ChaseDistrictDb", Mathf.Lerp(-3f, -9f, amount));
            if (musicMixer != null)
            {
                musicMixer.SetFloat("ChaseScoreDb", Mathf.Lerp(-4f, -13f, amount));
                musicMixer.SetFloat("ChaseStereoDb", Mathf.Lerp(-4f, -13f, amount));
            }
        }

        public static void Focus(float seconds)
        {
            if (instance != null && seconds > 0f)
                instance.focusUntil = Mathf.Max(instance.focusUntil, Time.unscaledTime + Mathf.Min(seconds, 5f));
        }

        private void OnDestroy()
        {
            if (instance != this) return;
            ApplyFocus(0f);
            instance = null;
        }

        // Звук в точке мира (объёмный)
        public static void Play(Sfx kind, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            if (instance != null) instance.PlayInternal(kind, position, volume, pitch, true);
        }

        // Звук «в голове» (двумерный): сигналы, звон в ушах
        public static void Play2D(Sfx kind, float volume = 1f, float pitch = 1f)
        {
            if (instance != null) instance.PlayInternal(kind, Vector3.zero, volume, pitch, false);
        }

        public static float Duration(Sfx kind)
        {
            if (instance == null || !instance.byKind.TryGetValue(kind, out Entry entry) || entry.clips.Length == 0 || entry.clips[0] == null)
                return 0f;
            return entry.clips[0].length;
        }

        private void PlayInternal(Sfx kind, Vector3 position, float volume, float pitch, bool spatial)
        {
            if (!byKind.TryGetValue(kind, out Entry entry) || entry.clips.Length == 0 || volume <= 0.001f) return;
            float now = Time.unscaledTime;
            if (lastPlay.TryGetValue(kind, out float last) && now - last < entry.minInterval) return;

            // Слишком далеко от слушателя — не тратим голос
            if (spatial)
            {
                AudioListener listener = ActiveListener.Current;
                if (listener != null && (listener.transform.position - position).sqrMagnitude > entry.maxDistance * entry.maxDistance)
                    return;
            }

            int index = PickClip(entry.clips, lastClip.TryGetValue(kind, out int previous) ? previous : -1);
            if (index < 0) return;
            int rank = Rank(kind);
            Voice voice = TakeVoice(kind, entry.maxVoices, rank);
            if (voice == null) return;
            lastPlay[kind] = now;
            lastClip[kind] = index;

            AudioSource source = voice.source;
            source.Stop();
            source.clip = entry.clips[index];
            source.outputAudioMixerGroup = entry.output;
            source.volume = entry.volume * Mathf.Clamp01(volume);
            source.priority = rank == 0 ? 28 : rank == 1 ? 76 : 158;
            source.pitch = pitch * (1f + UnityEngine.Random.Range(-entry.pitchJitter, entry.pitchJitter));
            source.spatialBlend = spatial ? 1f : 0f;
            // Звуки «в голове» не глушатся фильтром слушателя (звон в ушах звучит поверх оглушения)
            source.bypassListenerEffects = !spatial;
            source.minDistance = entry.minDistance;
            source.maxDistance = entry.maxDistance;
            source.transform.position = position;
            source.Play();
            voice.kind = kind;
            voice.rank = rank;
            if (rank == 0) Focus(kind == Sfx.BossHorn ? 1.15f : 0.55f);
            voice.startTime = now;
        }

        private static int PickClip(AudioClip[] clips, int previous)
        {
            int start = UnityEngine.Random.Range(0, clips.Length);
            for (int i = 0; i < clips.Length; i++)
            {
                int index = (start + i) % clips.Length;
                if (index != previous && clips[index] != null) return index;
            }
            return previous >= 0 && previous < clips.Length && clips[previous] != null ? previous : -1;
        }

        private static int Rank(Sfx kind) => kind switch
        {
            Sfx.BossHorn or Sfx.GunOverheat or Sfx.TireBurst or Sfx.CrewCritical or Sfx.CrewDown or Sfx.RadiatorOverheat => 0,
            Sfx.BulletWhizz or Sfx.GunCooled or Sfx.Glass or Sfx.ImpactHeavy => 1,
            _ => 2
        };

        // Higher-priority signals may interrupt a lesser sound, never the reverse.
        private Voice TakeVoice(Sfx kind, int maxVoices, int rank)
        {
            int sameKind = 0, freeCount = 0;
            Voice oldestSame = null, victim = null, free = null;
            foreach (Voice voice in voices)
            {
                if (!voice.source.isPlaying)
                {
                    freeCount++;
                    free ??= voice;
                    continue;
                }
                if (voice.kind == kind)
                {
                    sameKind++;
                    if (oldestSame == null || voice.startTime < oldestSame.startTime) oldestSame = voice;
                }
                if (voice.rank < rank || voice.rank == 0) continue;
                if (victim == null || voice.rank > victim.rank ||
                    (voice.rank == victim.rank && voice.startTime < victim.startTime))
                    victim = voice;
            }
            if (sameKind >= Mathf.Max(1, maxVoices)) return rank == 0 ? null : oldestSame;
            if (free != null && (rank == 0 || freeCount > Mathf.Min(ReservedVoices, voices.Count / 4)))
                return free;
            return victim;
        }
    }
}
