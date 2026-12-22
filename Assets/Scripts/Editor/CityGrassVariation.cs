using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RacingProject.EditorTools
{
    // One edit-time paint operation, no runtime component or custom terrain shader.
    public static class CityGrassVariation
    {
        const string Scene = "Assets/Scenes/SovietCity.unity";
        const string Data = "Assets/Content/SovietCityFreeDrive/Arrivals/LocalRoads/Generated/Arrival_Terrain.asset";
        const string Variant = "Assets/Content/VisualUpgrade/Terrain/VergeMeadow_Offset.terrainlayer";

        public static string Apply() => Run(true, false);
        public static string Revert() => Run(false, false);
        public static string Validate() => Run(true, true);

        static int Byte(float weight) => Mathf.RoundToInt(weight * 255f);

        // Paint broad, irregular patches, not the texture itself. Positive UV scales preserve normal orientation.
        static float Share(float x, float z, float slope)
        {
            float broad = Mathf.PerlinNoise(43f + x / 43f, 27f + z / 43f);
            float small = Mathf.PerlinNoise(101f + (x + .42f * z) / 17f, 37f + (z - .42f * x) / 17f);
            float field = .62f * broad + .38f * small + .08f * Mathf.Clamp01(slope / 20f);
            return Mathf.Lerp(.16f, .84f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.36f, .68f, field)));
        }

        static string Run(bool enable, bool inspect)
        {
            var scene = SceneManager.GetActiveScene();
            if (Application.isPlaying || scene.path != Scene) throw new InvalidOperationException("Open SovietCity in Edit mode.");
            var t = Array.Find(Terrain.activeTerrains, x => x.gameObject.scene == scene && AssetDatabase.GetAssetPath(x.terrainData) == Data);
            if (!t) throw new InvalidOperationException("SovietCity Arrival_Terrain not found.");
            var d = t.terrainData;
            var layers = d.terrainLayers;
            var v = AssetDatabase.LoadAssetAtPath<TerrainLayer>(Variant);
            bool already = layers.Length == 4;
            if (!(already || layers.Length == 3) || d.alphamapTextureCount != 1 || !v ||
                !layers[0] || !layers[1] || !layers[2] || (already && layers[3] != v) ||
                layers[0].name != "Ground006" || layers[1].name != "Ground003" || layers[2].name != "Ground002" ||
                v.diffuseTexture != layers[0].diffuseTexture || v.normalMapTexture != layers[0].normalMapTexture ||
                v.maskMapTexture != layers[0].maskMapTexture || v.normalScale != layers[0].normalScale)
                throw new InvalidOperationException("Unexpected terrain layer layout or PBR inputs; nothing changed.");

            int w = d.alphamapWidth, h = d.alphamapHeight;
            var original = d.GetAlphamaps(0, 0, w, h);
            int nextCount = enable ? 4 : 3;
            var next = !inspect ? new float[h, w, nextCount] : null;
            int mismatch = 0, grassCells = 0;
            uint signature = 2166136261;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int oldVariant = already ? Byte(original[z, x, 3]) : 0;
                int grass = Byte(original[z, x, 0]) + oldVariant;
                if (grass > 255) throw new InvalidOperationException("Unnormalized meadow; nothing changed.");
                int alt = 0;
                if (grass > 0) {
                    grassCells++;
                    if (enable) {
                        float u = (x + .5f) / w, s = (z + .5f) / h;
                        alt = Mathf.RoundToInt(grass * Share(u * d.size.x, s * d.size.z, d.GetSteepness(u, s)));
                    }
                }
                if (Math.Abs(oldVariant - alt) > 1) mismatch++;
                signature = unchecked((signature ^ (uint)grass) * 16777619);
                signature = unchecked((signature ^ (uint)Byte(original[z, x, 1])) * 16777619);
                signature = unchecked((signature ^ (uint)Byte(original[z, x, 2])) * 16777619);
                if (next == null) continue;
                next[z, x, 0] = (grass - alt) / 255f;
                next[z, x, 1] = original[z, x, 1];
                next[z, x, 2] = original[z, x, 2];
                if (enable) next[z, x, 3] = alt / 255f;
            }

            string detail = $"grass cells={grassCells}, protected weights (grass total/loam/ballast)={signature:X8}";
            if (inspect) return $"layers={layers.Length}, control textures={d.alphamapTextureCount}, split mismatches >1 byte={mismatch}; {detail}";
            if (enable == already && mismatch == 0) return $"Already {(enable ? "applied" : "reverted")}; {detail}";
            Undo.RegisterCompleteObjectUndo(d, "Change SovietCity meadow tiling");
            foreach (var tex in d.alphamapTextures) Undo.RegisterCompleteObjectUndo(tex, "Change SovietCity meadow tiling");
            try {
                d.terrainLayers = enable ? new[] { layers[0], layers[1], layers[2], v } : new[] { layers[0], layers[1], layers[2] };
                d.SetAlphamaps(0, 0, next);
                var actual = d.GetAlphamaps(0, 0, w, h);
                int maxError = 0;
                for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++) {
                    int total = Byte(actual[z, x, 0]) + (enable ? Byte(actual[z, x, 3]) : 0);
                    int previous = Byte(original[z, x, 0]) + (already ? Byte(original[z, x, 3]) : 0);
                    maxError = Math.Max(maxError, Math.Abs(total - previous));
                    for (int layer = 0; layer < nextCount; layer++)
                        maxError = Math.Max(maxError, Math.Abs(Byte(actual[z, x, layer]) - Byte(next[z, x, layer])));
                }
                if (maxError > 1 || d.alphamapTextureCount != 1) throw new InvalidOperationException($"Unexpected splat change: {maxError} bytes, controls={d.alphamapTextureCount}");
                d.SetBaseMapDirty(); t.Flush(); EditorUtility.SetDirty(d);
                return $"SovietCity layers={nextCount}, one control texture, max byte error={maxError}; {detail}. Save the TerrainData to keep.";
            }
            catch {
                d.terrainLayers = layers; d.SetAlphamaps(0, 0, original);
                d.SetBaseMapDirty(); t.Flush();
                throw;
            }
        }
    }
}
