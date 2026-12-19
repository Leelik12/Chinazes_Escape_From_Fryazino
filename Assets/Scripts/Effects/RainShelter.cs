using System.Collections.Generic;
using RacingProject.Enemy;
using RacingProject.Management;
using RacingProject.Network;
using UnityEngine;

namespace RacingProject.Effects
{
    // Match roof colliders and authored rain masks for open awnings with no physics roof.
    // Calculate whether a drop traced back against the wind
    // meets the underside of that roof, so rain can still blow into the open edge under a canopy.
    internal sealed class RainShelter
    {
        private static readonly int RoofMatrix = Shader.PropertyToID("_ShelterWorldToBox");
        private static readonly int RoofFlow = Shader.PropertyToID("_ShelterFlow");
        private static readonly Vector3[] ProbeOffsets =
        {
            Vector3.zero, new Vector3(3.5f, 0f, 0f), new Vector3(-3.5f, 0f, 0f),
            new Vector3(0f, 0f, 3.5f), new Vector3(0f, 0f, -3.5f),
        };

        private readonly RaycastHit[] hits = new RaycastHit[10];
        private struct Mask { public Transform Frame; public Vector3 Center, Size; }
        private readonly List<Mask> visualRoofs = new List<Mask>(6);
        private Transform roof;
        private bool indexedVisuals;
        private Matrix4x4 worldToBox;
        private Vector3 flowInBox;
        private float nextProbe;
        private float coverage;
        private Vector3 lastSample;
        private Transform cachedCar, windshield, sampledGlass;

        public float Coverage => coverage;

        internal float CoverageAtGlass(Transform glass) => glass && glass == sampledGlass ? coverage : 0f;

        // Chase cameras can be several metres behind the Tahoe, on the opposite side of
        // a canopy edge. Weather on the car belongs to the car, not to the listener.
        private Transform SampleAnchor(Transform eye)
        {
            sampledGlass = null;
            if (LocalPlayerRole.Current == PlayerRole.None || DeathReplay.Active) return eye;
            Transform car = PlayerCarTarget.Find();
            if (!car) return eye;
            if (car != cachedCar)
            {
                cachedCar = car;
                windshield = car.Find("Windshield");
            }
            sampledGlass = windshield;
            return windshield ? windshield : car;
        }

        public void Update(Transform eye, bool outside, int weather, float dt, Vector3 wind, Material droplets)
        {
            if (!outside || !eye || weather < 1)
            {
                roof = null;
                sampledGlass = null;
                nextProbe = 0f;
                coverage = 0f;
                if (droplets) droplets.SetVector(RoofFlow, Vector4.zero);
                return;
            }

            Vector3 p = SampleAnchor(eye).position;
            if (Time.time >= nextProbe || (p - lastSample).sqrMagnitude > 100f)
            {
                if ((p - lastSample).sqrMagnitude > 55f * 55f) coverage = 0f;
                lastSample = p;
                nextProbe = Time.time + .12f;
                if (!indexedVisuals) IndexVisualRoofs();
                Mask mask = FindRoof(p);
                roof = mask.Frame;
                if (roof)
                {
                    Matrix4x4 localBounds = Matrix4x4.TRS(mask.Center, Quaternion.identity, mask.Size * .5f);
                    worldToBox = localBounds.inverse * roof.worldToLocalMatrix;
                    if (droplets) droplets.SetMatrix(RoofMatrix, worldToBox);
                }
            }

            float coverGoal = 0f;
            if (roof && roof.gameObject.activeInHierarchy)
            {
                // Inverse trajectory of drops from the existing 18–25 m/s emitter.
                flowInBox = worldToBox.MultiplyVector(new Vector3(-wind.x / 21.5f, 1f, -wind.z / 21.5f));
                if (flowInBox.y > .001f)
                {
                    Vector3 local = worldToBox.MultiplyPoint3x4(p);
                    if (local.y < -1f)
                    {
                        Vector3 strike = local + flowInBox * ((-1f - local.y) / flowInBox.y);
                        coverGoal = Mathf.Clamp01((1f - Mathf.Max(Mathf.Abs(strike.x), Mathf.Abs(strike.z))) * 6f);
                    }
                    if (droplets) droplets.SetVector(RoofFlow, new Vector4(flowInBox.x, flowInBox.y, flowInBox.z, 1f));
                }
                else if (droplets) droplets.SetVector(RoofFlow, Vector4.zero);
            }
            else
            {
                roof = null;
                if (droplets) droplets.SetVector(RoofFlow, Vector4.zero);
            }
            coverage = Mathf.Lerp(coverage, coverGoal, 1f - Mathf.Exp(-dt * 6f));
        }

        public bool Protects(Vector3 position)
        {
            if (!roof || flowInBox.y < .001f) return false;
            Vector3 local = worldToBox.MultiplyPoint3x4(position);
            if (local.y >= -1f) return false;
            Vector3 strike = local + flowInBox * ((-1f - local.y) / flowInBox.y);
            return Mathf.Abs(strike.x) < .96f && Mathf.Abs(strike.z) < .96f;
        }

        private void IndexVisualRoofs()
        {
            indexedVisuals = true;
            foreach (LODGroup group in Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None))
            {
                string name = group.name;
                // Local roof envelopes from the game's LOD0 mesh vertices, not whole-building
                // bounds (e.g. StationCanopy's only box is the raised platform, not the roof).
                if (name.Contains("StationCanopy"))
                    AddRoof(group.transform, 3.94f, 22.58f, .43f, 5.64f);
                else if (name.Contains("ME03_StallCanopy"))
                    AddRoof(group.transform, 2.98f, 12.40f, .77f, 6.34f);
                else if (name.Contains("FG_Industrial_Canopy"))
                    AddRoof(group.transform, 4.65f, 14.90f, .94f, 8.90f);
            }
        }

        private void AddRoof(Transform frame, float y, float width, float thickness, float depth)
        {
            visualRoofs.Add(new Mask { Frame = frame, Center = Vector3.up * y, Size = new Vector3(width, thickness, depth) });
        }

        private Mask FindRoof(Vector3 p)
        {
            Mask best = default;
            float bestScore = float.MaxValue;
            foreach (Vector3 offset in ProbeOffsets)
            {
                int count = Physics.RaycastNonAlloc(p + offset + Vector3.up * .32f, Vector3.up, hits, 9.5f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    var hit = hits[i];
                    if (hit.rigidbody || hit.normal.y > -.85f || !(hit.collider is BoxCollider box)) continue;
                    Vector3 size = Vector3.Scale(box.size, box.transform.lossyScale);
                    if (Mathf.Abs(size.y) < .045f || Mathf.Abs(size.y) > 1.65f ||
                        Mathf.Abs(size.x) < 2.4f || Mathf.Abs(size.z) < 2.4f || box.transform.up.y < .90f) continue;
                    float score = offset.sqrMagnitude + hit.distance * .40f;
                    if (score >= bestScore) continue;
                    best = new Mask { Frame = box.transform, Center = box.center, Size = box.size };
                    bestScore = score;
                }
            }
            foreach (Mask mask in visualRoofs)
            {
                if (!mask.Frame || !mask.Frame.gameObject.activeInHierarchy) continue;
                Vector3 q = mask.Frame.InverseTransformPoint(p) - mask.Center;
                float above = mask.Frame.TransformVector(Vector3.up * (-mask.Size.y * .5f - q.y)).y;
                if (above <= .14f || above > 9.5f) continue;
                float dx = Mathf.Max(0f, Mathf.Abs(q.x) - mask.Size.x * .5f) * mask.Frame.lossyScale.x;
                float dz = Mathf.Max(0f, Mathf.Abs(q.z) - mask.Size.z * .5f) * mask.Frame.lossyScale.z;
                float edge = dx * dx + dz * dz;
                float score = edge + above * .40f;
                if (edge > 4f * 4f || score >= bestScore) continue;
                best = mask;
                bestScore = score;
            }
            return best;
        }
    }
}
