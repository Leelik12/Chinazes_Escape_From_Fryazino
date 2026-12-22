using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace RacingProject.Effects
{
    // Дополнение к частицам взрыва: ударная волна кольцом по земле, марево (дрожание картинки сферой) и подпалина
    // на дороге, которая остаётся после взрыва. Создаётся сам при запуске и слушает ExplosionEffect.Exploded,
    // поэтому работает для всех взрывов (машины, ракеты, бочки, РПГ в обучении)
    public class ExplosionFx : MonoBehaviour
    {
        private const float WaveTime = 0.55f;
        private const float HeatTime = 0.9f;
        private const int MaxScorches = 30;
        // Подпалина не исчезает, пока не понадобится место под новую; на старых — плавное выцветание
        private const float ScorchFadeAfter = 90f;

        private class Wave
        {
            public MeshRenderer ring;
            public MeshRenderer heat;
            public float start;
            public float radius;
        }

        private static ExplosionFx instance;
        private Material ringMaterial;
        private Material heatMaterial;
        private Material scorchMaterial;
        private Mesh quad;
        private Mesh sphere;
        private readonly List<Wave> waves = new List<Wave>();
        private readonly Queue<Wave> freeWaves = new Queue<Wave>();
        private readonly (MeshRenderer renderer, float start)[] scorches = new (MeshRenderer, float)[MaxScorches];
        private int nextScorch;
        private MaterialPropertyBlock block;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (instance != null) return;
            var go = new GameObject("ExplosionFx");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<ExplosionFx>();
        }

        private void Awake()
        {
            ringMaterial = Resources.Load<Material>("Fx/Fx_Shockwave");
            heatMaterial = Resources.Load<Material>("Fx/Fx_Heat");
            scorchMaterial = Resources.Load<Material>("Fx/Fx_Scorch");
            quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            sphere = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
            block = new MaterialPropertyBlock();
        }

        private void OnEnable() => ExplosionEffect.Exploded += OnExploded;
        private void OnDisable() => ExplosionEffect.Exploded -= OnExploded;

        private void OnExploded(Vector3 position, float power)
        {
            Vector3 ground = position;
            Vector3 normal = Vector3.up;
            bool onGround = Physics.Raycast(position + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore)
                && hit.rigidbody == null;
            if (onGround)
            {
                ground = hit.point;
                normal = hit.normal;
            }
            SpawnWave(position, ground, normal, Mathf.Lerp(6f, 16f, power));
            if (onGround && hit.collider.GetComponentInParent<Unity.Netcode.NetworkObject>() == null)
                SpawnScorch(hit.point, hit.normal, Mathf.Lerp(2.5f, 5.5f, power));
        }

        private void SpawnWave(Vector3 center, Vector3 ground, Vector3 normal, float radius)
        {
            if (ringMaterial == null || quad == null) return;
            Wave wave = freeWaves.Count > 0 ? freeWaves.Dequeue() : CreateWave();
            wave.ring.gameObject.SetActive(true);
            // Квад лицом вверх по нормали земли, чуть выше неё
            wave.ring.transform.SetPositionAndRotation(ground + normal * 0.15f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            wave.ring.transform.localScale = Vector3.one * radius * 2f;
            bool heat = wave.heat != null && OpaqueTextureAvailable();
            wave.heat?.gameObject.SetActive(heat);
            if (heat) wave.heat.transform.position = center + Vector3.up * 1f;
            wave.start = Time.time;
            wave.radius = radius;
            waves.Add(wave);
        }

        private Wave CreateWave()
        {
            var wave = new Wave { ring = CreateRenderer("Shockwave", quad, ringMaterial) };
            if (heatMaterial != null && sphere != null)
                wave.heat = CreateRenderer("HeatHaze", sphere, heatMaterial);
            return wave;
        }

        private MeshRenderer CreateRenderer(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        // Марево берёт снимок сцены; на слабом качестве (Mobile) его нет, и сфера была бы чёрной
        private static bool OpaqueTextureAvailable()
        {
            var asset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            return asset != null && asset.supportsCameraOpaqueTexture;
        }

        private void Update()
        {
            for (int i = waves.Count - 1; i >= 0; i--)
            {
                Wave wave = waves[i];
                float age = Time.time - wave.start;
                float ringT = Mathf.Clamp01(age / WaveTime);
                // Кольцо быстро вылетает и тормозит
                block.SetFloat("_Progress", 1f - (1f - ringT) * (1f - ringT));
                wave.ring.SetPropertyBlock(block);
                if (wave.heat != null && wave.heat.gameObject.activeSelf)
                {
                    float heatT = Mathf.Clamp01(age / HeatTime);
                    wave.heat.transform.localScale = Vector3.one * wave.radius * Mathf.Lerp(0.3f, 1.1f, Mathf.Sqrt(heatT));
                    block.SetFloat("_Progress", heatT);
                    wave.heat.SetPropertyBlock(block);
                }
                if (age < Mathf.Max(WaveTime, HeatTime)) continue;
                wave.ring.gameObject.SetActive(false);
                wave.heat?.gameObject.SetActive(false);
                waves.RemoveAt(i);
                freeWaves.Enqueue(wave);
            }

            float now = Time.time;
            for (int i = 0; i < scorches.Length; i++)
            {
                ref var slot = ref scorches[i];
                float age = now - slot.start;
                if (age < ScorchFadeAfter || !slot.renderer) continue;
                float k = 1f - Mathf.Clamp01((age - ScorchFadeAfter) / 20f);
                block.SetColor("_BaseColor", new Color(1f, 1f, 1f, k));
                slot.renderer.SetPropertyBlock(block);
                if (k <= 0f)
                {
                    slot.renderer.gameObject.SetActive(false);
                    slot.start = float.PositiveInfinity;
                }
            }
            block.Clear();
        }

        // Подпалины — кольцевой буфер, как следы пуль
        private void SpawnScorch(Vector3 point, Vector3 normal, float size)
        {
            if (scorchMaterial == null || quad == null) return;
            ref var slot = ref scorches[nextScorch];
            MeshRenderer scorch = slot.renderer;
            if (scorch == null)
            {
                scorch = CreateRenderer("Scorch", quad, scorchMaterial);
                // В сцене, а не под этим объектом: при смене сцены подпалины уходят вместе с ней
                scorch.transform.SetParent(null, true);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(scorch.gameObject, UnityEngine.SceneManagement.SceneManager.GetActiveScene());
                slot.renderer = scorch;
            }
            scorch.gameObject.SetActive(true);
            scorch.SetPropertyBlock(null);
            scorch.transform.SetPositionAndRotation(point + normal * 0.03f, Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f)));
            scorch.transform.localScale = Vector3.one * size;
            slot.start = Time.time;
            nextScorch = (nextScorch + 1) % MaxScorches;
        }
    }
}
