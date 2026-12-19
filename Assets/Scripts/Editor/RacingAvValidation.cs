using System;
using System.Collections.Generic;
using System.Linq;
using RacingProject.Audio;
using RacingProject.Car;
using RacingProject.Props;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.SceneManagement;

namespace RacingProject.EditorTools
{
    // Batch-safe; does not start the game, XR, steering wheel or motion hardware.
    public static class RacingAvValidation
    {
        private const string SoundRoot = "Assets/Content/Sound/";
        private static readonly string[] Mixers = { "RacingMaster", "CarMixer", "AmbientMixer", "MusikMixer" };

        [MenuItem("Tools/Racing/Validate chase audio and effects")]
        public static void Run()
        {
            var issues = new List<string>();
            var setup = EditorSceneManager.GetSceneManagerSetup();
            int scenes = 0, sources = 0, catalogCount = 0, clipsInCatalog = 0, materials = 0, radios = 0, crossings = 0, vehicleMixes = 0;
            if (!Application.isBatchMode && Enumerable.Range(0, SceneManager.sceneCount)
                    .Any(i => SceneManager.GetSceneAt(i).isDirty))
                throw new InvalidOperationException("Save open scenes before validating the chase assets.");
            try
            {
                foreach (string name in Mixers)
                {
                    var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(SoundRoot + name + ".mixer");
                    Require(mixer != null, issues, $"Missing mixer: {name}");
                    if (mixer == null) continue;
                    string[] groups = mixer.FindMatchingGroups(string.Empty).Select(g => g.name).ToArray();
                    string[] expected = name switch
                    {
                        "CarMixer" => new[] { "Master", "Vehicle", "Engine", "Pursuers", "Combat", "Threat", "Crew UI" },
                        "AmbientMixer" => new[] { "Master", "District", "Radio", "Rail" },
                        "MusikMixer" => new[] { "Master", "Score", "Stereo" },
                        _ => new[] { "Master" },
                    };
                    foreach (string group in expected)
                        Require(groups.Contains(group), issues, $"{name}: missing group {group}");
                }

                foreach (var buildScene in EditorBuildSettings.scenes.Where(s => s.enabled))
                {
                    var scene = EditorSceneManager.OpenScene(buildScene.path, OpenSceneMode.Single);
                    scenes++;
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        foreach (var a in root.GetComponentsInChildren<AudioSource>(true))
                        {
                            sources++;
                            Require(a.outputAudioMixerGroup != null, issues, $"{scene.name}/{a.name}: unassigned AudioSource");
                        }
                        foreach (var radio in root.GetComponentsInChildren<Magnitola>(true))
                        {
                            radios++;
                            Require(radio.fireTracks is { Length: 4 } &&
                                radio.fireTracks.All(c => c != null && c.channels == 2 && c.loadType == AudioClipLoadType.Streaming),
                                issues, "Magnitola must reference four original stereo streaming tracks.");
                        }
                        foreach (var crossing in root.GetComponentsInChildren<RailCrossing>(true))
                        {
                            crossings++;
                            var serialized = new SerializedObject(crossing);
                            foreach (string field in new[] { "driveClip", "latchClip" })
                                Require(serialized.FindProperty(field)?.objectReferenceValue is AudioClip, issues, $"Missing rail crossing {field}.");
                        }
                        foreach (var engine in root.GetComponentsInChildren<CarEngineAudio>(true))
                        {
                            vehicleMixes++;
                            var e = new SerializedObject(engine);
                            Require(HasClips(e, "layers", 4) && HasClips(e, "coastLayers", 4), issues, "Tahoe engine layer binding failed.");
                            Require(e.FindProperty("output").objectReferenceValue is AudioMixerGroup motor && motor.name == "Engine", issues, "Tahoe engine bypasses engine volume.");
                            var wheel = engine.GetComponent<WheelEffects>();
                            Require(wheel != null, issues, "No wheel audio controller on the player vehicle.");
                            if (wheel != null)
                            {
                                var w = new SerializedObject(wheel);
                                Require(w.FindProperty("audioOutput").objectReferenceValue is AudioMixerGroup tyres && tyres.name == "Vehicle", issues, "Tyres and suspension must not follow engine volume.");
                                Require(HasClips(w, "landingClips", 3)
                                    && w.FindProperty("wetClip")?.objectReferenceValue is AudioClip
                                    && w.FindProperty("scrubClip")?.objectReferenceValue is AudioClip, issues, "Wheel/Airborne clip binding failed.");
                            }
                        }
                        foreach (var lib in root.GetComponentsInChildren<SoundLibrary>(true))
                        {
                            var entries = new SerializedObject(lib).FindProperty("entries");
                            var seen = new HashSet<int>();
                            for (int i = 0; i < entries.arraySize; i++)
                            {
                                var e = entries.GetArrayElementAtIndex(i);
                                int kind = e.FindPropertyRelative("kind").intValue;
                                Require(seen.Add(kind), issues, $"Duplicate SFX: {(SoundLibrary.Sfx)kind}");
                                var clips = e.FindPropertyRelative("clips");
                                Require(clips.arraySize > 0, issues, $"Empty SFX: {(SoundLibrary.Sfx)kind}");
                                Require(e.FindPropertyRelative("output").objectReferenceValue != null, issues, $"Unrouted SFX: {(SoundLibrary.Sfx)kind}");
                                bool engineCue = (SoundLibrary.Sfx)kind is SoundLibrary.Sfx.Backfire or SoundLibrary.Sfx.GearShift;
                                Require(e.FindPropertyRelative("output").objectReferenceValue is AudioMixerGroup bus && (bus.name == "Engine") == engineCue, issues, $"Wrong engine bus routing for {(SoundLibrary.Sfx)kind}.");
                                for (int k = 0; k < clips.arraySize; k++)
                                {
                                    var clip = clips.GetArrayElementAtIndex(k).objectReferenceValue as AudioClip;
                                    Require(clip != null && clip.samples > 0, issues, $"Invalid clip: {(SoundLibrary.Sfx)kind}[{k}]");
                                    if (clip != null) clipsInCatalog++;
                                }
                            }
                            foreach (SoundLibrary.Sfx cue in Enum.GetValues(typeof(SoundLibrary.Sfx)))
                                Require(seen.Contains((int)cue), issues, $"Unregistered SFX: {cue}");
                            catalogCount += seen.Count;
                        }
                    }
                }

                string[] important = {
                    "Assets/Resources/EnemySedan.prefab", "Assets/Prefabs/Enemy/EnemyUaz.prefab",
                    "Assets/Prefabs/Enemy/EnemyUral.prefab", "Assets/Prefabs/Enemy/EnemyBoss.prefab",
                    "Assets/Prefabs/Effects/EnemyExplosion.prefab", "Assets/Prefabs/Effects/HitMarker.prefab",
                    "Assets/Resources/Pistol Variant.prefab"
                };
                var enemyLoops = new HashSet<string>();
                foreach (var path in important)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    Require(prefab != null, issues, $"Missing prefab: {path}");
                    if (prefab == null) continue;
                    foreach (var a in prefab.GetComponentsInChildren<AudioSource>(true))
                    {
                        sources++;
                        Require(a.outputAudioMixerGroup != null, issues, $"{prefab.name}/{a.name}: unassigned AudioSource");
                        if (a.name == "EngineSound")
                        {
                            string clip = AssetDatabase.GetAssetPath(a.clip);
                            Require(!string.IsNullOrEmpty(clip) && enemyLoops.Add(clip), issues, $"{prefab.name}: missing or repeated engine loop ({clip}).");
                        }
                    }
                }
                Require(enemyLoops.Count == 4, issues, "Four pursuing vehicles must have separate engine loops.");
                foreach (string name in new[] { "ChaseContact", "ChaseContactMarks", "RP_WakeDetailMat", "RP_WakeVolumeMat", "RP_WakeHotMat", "RP_GlazingCracksMat" })
                {
                    var mat = Resources.Load<Material>("Fx/" + name);
                    Require(mat != null && mat.shader != null, issues, $"Missing VFX material/shader: {name}");
                    if (mat != null && mat.shader != null)
                    {
                        var messages = ShaderUtil.GetShaderMessages(mat.shader);
                        Require(!messages.Any(m => m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                            issues, $"{name}: {string.Join("; ", messages.Select(m => m.message))}");
                        materials++;
                    }
                }
                Require(catalogCount == Enum.GetValues(typeof(SoundLibrary.Sfx)).Length, issues, "Expected a single, complete sound catalog.");
                Require(radios == 2 && crossings == 2 && vehicleMixes == 1, issues,
                    $"Expected 2 radios, 2 crossings and 1 player vehicle mix; got {radios}, {crossings}, {vehicleMixes}.");
                foreach (string shaderName in new[] {
                    "CityFireInk", "RoadWeatherInk", "PanelContactFilament", "PursuitCue", "RailAtmosphere",
                    "StreetResponse", "VehiclePaintScuff", "WheelGravelRock", "WheelWaterFilm"
                })
                {
                    var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/Fx/" + shaderName + ".shader");
                    Require(shader != null && !ShaderUtil.GetShaderMessages(shader).Any(m =>
                        m.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error),
                        issues, $"Missing or invalid world VFX shader: {shaderName}");
                }
            }
            finally
            {
                if (!Application.isBatchMode && setup.Length > 0) EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
            foreach (string issue in issues) Debug.LogError("[Racing AV] " + issue);
            if (issues.Count > 0) throw new InvalidOperationException($"{issues.Count} AV validation failures.");
            Debug.Log($"RACING_AV_PASS scenes={scenes} sources={sources} cues={catalogCount} catalogClips={clipsInCatalog} materials={materials} enemyLoops=4 radios={radios} crossings={crossings} vehicleMixes={vehicleMixes}");
        }

        private static bool HasClips(SerializedObject obj, string field, int count)
        {
            var a = obj.FindProperty(field);
            if (a == null || !a.isArray || a.arraySize != count) return false;
            for (int i = 0; i < count; i++)
                if (!(a.GetArrayElementAtIndex(i).objectReferenceValue is AudioClip)) return false;
            return true;
        }

        private static void Require(bool ok, List<string> issues, string detail)
        {
            if (!ok) issues.Add(detail);
        }
    }
}
