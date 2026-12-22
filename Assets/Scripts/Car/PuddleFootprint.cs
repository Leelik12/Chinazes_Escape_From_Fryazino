using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RacingProject.Car
{
    // The two authored puddle prefabs are decals, not colliders. Index each scene's existing
    // renderer footprints once; wheels query the already resolved road hit, never a new raycast.
    internal static class PuddleFootprint
    {
        private const float Tile = 14f;
        private sealed class SceneIndex
        {
            public readonly Dictionary<Vector2Int, List<Patch>> cells = new();
        }

        private sealed class Patch
        {
            public MeshRenderer renderer;
            public Transform t;
            public Bounds bounds;
            public bool variant, flipX, flipZ;
            public float verticalTolerance;
        }

        private static readonly Dictionary<SceneHandle, SceneIndex> scenes = new();
        private static readonly List<GameObject> roots = new();
        private static readonly List<MeshRenderer> renderers = new();
        private static readonly string[] Water0 =
        {
            "0000000000000000", "0000006c84100000", "000003efffcb8000", "000018ffffffc000",
            "0000afffffffc100", "0005efffffffe200", "007efffffffff900", "05effffffffffe10",
            "2cffffffffffff80", "1dffffffffffffb0", "09ffffffffffffd1", "03dfffffffffffd1",
            "002cffffffffff60", "0001cffffffffa10", "00002ac964474100", "0000000000000000"
        };
        private static readonly string[] Water1 =
        {
            "0000011000000000", "00025bea40000000", "005defffe9530000", "08fffffffffa0000",
            "0cfffffffffd7100", "1cfffffffffffb00", "2efffffffffffe40", "1effffffffffffa1",
            "1cffffffffffffc2", "4effffffffffff90", "4effffffffffff70", "1affffffffea7500",
            "007ffffffc610000", "002dffc841000000", "00029a1000000000", "0000020000000000"
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            scenes.Clear();
            SceneManager.sceneLoaded -= Loaded;
            SceneManager.sceneUnloaded -= Unloaded;
            SceneManager.sceneLoaded += Loaded;
            SceneManager.sceneUnloaded += Unloaded;
        }

        private static void Loaded(Scene scene, LoadSceneMode mode) => Index(scene);
        private static void Unloaded(Scene scene) => scenes.Remove(scene.handle);
        private static Vector2Int Cell(Vector3 p) => new(Mathf.FloorToInt(p.x / Tile), Mathf.FloorToInt(p.z / Tile));

        private static SceneIndex Index(Scene scene)
        {
            if (!scene.isLoaded) return null;
            if (scenes.TryGetValue(scene.handle, out var index)) return index;
            index = new SceneIndex();
            scenes.Add(scene.handle, index);
            scene.GetRootGameObjects(roots);
            foreach (var root in roots)
            {
                // All shipped puddles are in this authored road-dressing group; do not walk the city
                // building meshes when opening the host scene. Scan alternate maps only once.
                Transform source = root.name == "Environment" ? root.transform.Find("LevelDressing/Roads/Surface") : null;
                if (source != null) source.GetComponentsInChildren(true,renderers);
                else if (scene.name != "SovietCity") root.GetComponentsInChildren(true,renderers);
                else continue;
                foreach (var r in renderers)
                {
                    if (r.name != "Puddle_0" && r.name != "Puddle_1") continue;
                    Material m = r.sharedMaterial;
                    if (!m || m.shader.name != "RacingProject/Environment/StandingWaterDecal") continue;
                    if (!r.TryGetComponent(out MeshFilter meshFilter) || !meshFilter.sharedMesh) continue;
                    Bounds b = meshFilter.sharedMesh.bounds;
                    Transform t = r.transform;
                    if (b.size.x <= .001f || b.size.z <= .001f || Mathf.Abs(t.lossyScale.y) < .001f) continue;
                    bool v = r.name == "Puddle_1";
                    // Both masks are from the FBX face UVs. The off-centre bounds identify
                    // Unity's import-axis reflection, even if root transforms turn the decal.
                    var patch = new Patch { renderer = r, t = t, bounds = b, variant = v,
                        flipX = v ? b.center.x < 0f : b.center.x > 0f,
                        flipZ = v ? b.center.z > 0f : b.center.z < 0f,
                        verticalTolerance = .20f / Mathf.Abs(t.lossyScale.y) };
                    var low = Cell(r.bounds.min - Vector3.one * .25f);
                    var high = Cell(r.bounds.max + Vector3.one * .25f);
                    for (int x = low.x; x <= high.x; x++)
                    for (int z = low.y; z <= high.y; z++)
                    {
                        var key = new Vector2Int(x, z);
                        if (!index.cells.TryGetValue(key, out var list)) index.cells.Add(key, list = new List<Patch>(2));
                        list.Add(patch);
                    }
                }
            }
            renderers.Clear();
            roots.Clear();
            return index;
        }

        internal static float Sample(Scene scene, Vector3 hit)
        {
            var index = Index(scene);
            if (index == null || !index.cells.TryGetValue(Cell(hit), out var patches)) return 0f;
            float strongest = 0f;
            foreach (var p in patches)
            {
                if (!p.renderer || !p.renderer.enabled || !p.t.gameObject.activeInHierarchy) continue;
                var q = p.t.InverseTransformPoint(hit);
                if (Mathf.Abs(q.y - p.bounds.center.y) > p.verticalTolerance) continue;
                float u = (q.x - p.bounds.min.x) / p.bounds.size.x;
                float v = (q.z - p.bounds.min.z) / p.bounds.size.z;
                if (u <= 0f || u >= 1f || v <= 0f || v >= 1f) continue;
                if (p.flipX) u = 1f - u;
                if (p.flipZ) v = 1f - v;
                strongest = Mathf.Max(strongest, Mask(p.variant ? Water1 : Water0, u, v));
            }
            return strongest;
        }

        private static float Mask(string[] mask, float u, float v)
        {
            // Box-downsampled G (standing water, not merely damp R) from Puddle_*_WetMask.png.
            // Bilinear sampling in the centre of each texel, 4-bit quantized to avoid a readable texture.
            float x = Mathf.Clamp(u * 16f - .5f, 0f, 15f), y = Mathf.Clamp(v * 16f - .5f, 0f, 15f);
            int i = (int)x, j = (int)y, k = Mathf.Min(i + 1, 15), l = Mathf.Min(j + 1, 15);
            return Mathf.Lerp(Mathf.Lerp(Value(mask[j][i]), Value(mask[j][k]), x - i),
                Mathf.Lerp(Value(mask[l][i]), Value(mask[l][k]), x - i), y - j) / 15f;
        }

        private static float Value(char c) => c <= '9' ? c - '0' : c - 'a' + 10;
    }
}
