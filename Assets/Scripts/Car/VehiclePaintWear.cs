using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace RacingProject.Car
{
    // One additional draw on just the paint submesh when there are marks. No flat world decals:
    // draw the current deformable mesh, so its original surfaces/removed triangles decide coverage.
    internal sealed class VehiclePaintWear
    {
        internal const int Capacity = 12;
        private static readonly int CarMatrix = Shader.PropertyToID("_CarWorldToLocal");
        private static readonly int Scuffs = Shader.PropertyToID("_PanelScuffs");
        private static readonly int ScuffCount = Shader.PropertyToID("_PanelScuffCount");
        private static Material sharedPaintScar;
        private static bool unavailable;
        private readonly Transform car;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly Vector4[] marks = new Vector4[Capacity];
        private int uploadedCount = -1;
        private readonly List<Panel> panels = new List<Panel>(2);
        private readonly struct Panel
        {
            public readonly MeshFilter filter;
            public readonly MeshRenderer renderer;
            public readonly int subMesh;
            public Panel(MeshFilter filter, MeshRenderer renderer, int subMesh)
            {
                this.filter = filter;
                this.renderer = renderer;
                this.subMesh = subMesh;
            }
        }

        internal VehiclePaintWear(Transform owner)
        {
            car = owner;
            foreach (var filter in owner.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer renderer)) continue;
                Material[] materials = renderer.sharedMaterials;
                for (int s = 0; s < materials.Length && s < filter.sharedMesh.subMeshCount; ++s)
                    if (materials[s] != null && materials[s].name.IndexOf("PAINT", StringComparison.OrdinalIgnoreCase) >= 0)
                        panels.Add(new Panel(filter, renderer, s));
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetMaterial()
        {
            if (sharedPaintScar != null) UnityEngine.Object.Destroy(sharedPaintScar);
            sharedPaintScar = null;
            unavailable = false;
        }

        private static bool EnsureMaterial()
        {
            if (unavailable) return false;
            if (sharedPaintScar != null) return true;
            Shader shader = Resources.Load<Shader>("Fx/VehiclePaintScuff");
            if (shader == null || !shader.isSupported) { unavailable = true; return false; }
            sharedPaintScar = new Material(shader) { name = "Tahoe / road scuff layer", hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        internal void Draw(CarDamageState damage)
        {
            int count = Mathf.Min(Capacity, damage.ScrapeMarkCount);
            if (count == 0 || panels.Count == 0 || !EnsureMaterial()) return;
            bool changed = count != uploadedCount;
            for (int i = 0; i < count; ++i)
            {
                Vector4 mark = damage.GetScrapeMark(i);
                if (marks[i].Equals(mark)) continue;
                marks[i] = mark;
                changed = true;
            }
            if (changed)
            {
                block.SetVectorArray(Scuffs, marks);
                block.SetFloat(ScuffCount, count);
                uploadedCount = count;
            }
            block.SetMatrix(CarMatrix, car.worldToLocalMatrix);
            foreach (Panel panel in panels)
            {
                if (panel.filter == null || panel.renderer == null || !panel.renderer.enabled || panel.renderer.forceRenderingOff ||
                    !panel.renderer.gameObject.activeInHierarchy ||
                    panel.renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                Mesh mesh = panel.filter.sharedMesh;
                if (mesh == null || panel.subMesh >= mesh.subMeshCount || mesh.GetIndexCount(panel.subMesh) == 0) continue;
                Graphics.DrawMesh(mesh, panel.filter.transform.localToWorldMatrix, sharedPaintScar,
                    panel.filter.gameObject.layer, null, panel.subMesh, block, ShadowCastingMode.Off, false);
            }
        }
    }
}
