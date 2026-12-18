using System;
using UnityEngine;
using RacingProject.Props;

namespace RacingProject.Car
{
    // Baked road poses for the offline exploration map. No Update, no runtime NavMesh rebake.
    [DisallowMultipleComponent]
    public sealed class FreeDriveRoadRecovery : MonoBehaviour
    {
        [Serializable]
        public struct RoadPose
        {
            public Vector3 center, tangent;
            public string route;
            public float halfWidth;
        }

        [SerializeField] private RoadPose[] roadPoses = Array.Empty<RoadPose>();
        private readonly Collider[] blockers = new Collider[48];

#if UNITY_EDITOR
        public void SetBakedPoses(RoadPose[] poses) => roadPoses = poses ?? Array.Empty<RoadPose>();
#endif

        public static float DistanceScore(Vector3 a, Vector3 b)
        {
            var d = a - b;
            return d.x*d.x + d.z*d.z + 4f*d.y*d.y;
        }

        public bool TryGetPose(Vector3 origin, Vector3 forward, Rigidbody vehicle, float maxDistance,
            out Vector3 position, out Quaternion heading)
        {
            position = origin;
            heading = Quaternion.identity;
            float best = float.PositiveInfinity;
            forward.y = 0f;
            int roadLayer = LayerMask.NameToLayer("Road");
            if (roadLayer < 0 || !vehicle || maxDistance <= 0f) return false;
            float radius2 = maxDistance * maxDistance;

            foreach (var p in roadPoses)
            {
                if ((new Vector2(p.center.x - origin.x, p.center.z - origin.z)).sqrMagnitude > radius2) continue;
                float approximateCost = DistanceScore(p.center, origin);
                if (approximateCost > best + 36f) continue;
                var dir = Vector3.ProjectOnPlane(p.tangent, Vector3.up).normalized;
                if (dir.sqrMagnitude < .5f) continue;
                if (Vector3.Dot(dir, forward) < 0f) dir = -dir;
                Quaternion rotation = Quaternion.LookRotation(dir);
                // Keep the landing out of the opposing lane without putting the SUV's outer wheels on the verge.
                var side = rotation * Vector3.right;
                var center = p.center + side * Mathf.Clamp((p.halfWidth - 1.65f)*.7f, 0f, 1.25f);
                if (!TryGround(center, roadLayer, out var surface)) continue;
                center.y = surface.point.y;
                float cost = DistanceScore(center, origin);
                if (cost >= best || WaterVolume.Contains(center + Vector3.up*.25f)) continue;

                bool supported = true;
                for (int j = -1; j <= 1 && supported; j += 2)
                for (int i = -1; i <= 1; i += 2)
                {
                    if (!TryGround(center + side * (i*.93f) + dir * (j*1.6f), roadLayer, out var ground) ||
                        Mathf.Abs(ground.point.y - center.y) > .42f)
                    {
                        supported = false;
                        break;
                    }
                }
                if (!supported) continue;

                int count = Physics.OverlapBoxNonAlloc(center + Vector3.up*1.22f, new Vector3(1.13f, .83f, 2.67f),
                    blockers, rotation, ~0, QueryTriggerInteraction.Ignore);
                if (count == blockers.Length) continue; // Refuse ambiguous, crowded destinations.
                bool clear = true;
                for (int i = 0; i < count; i++)
                {
                    var c = blockers[i];
                    if (!c || c.attachedRigidbody == vehicle || c.transform.IsChildOf(vehicle.transform) ||
                        c == surface.collider || c is TerrainCollider ||
                        (c.gameObject.layer == roadLayer && c.transform.IsChildOf(transform))) continue;
                    clear = false;
                    break;
                }
                if (!clear) continue;
                best = cost; position = center; heading = rotation;
            }
            return !float.IsPositiveInfinity(best);
        }

        private bool TryGround(Vector3 point, int roadLayer, out RaycastHit hit) =>
            Physics.Raycast(point + Vector3.up*1.4f, Vector3.down, out hit, 3.2f,
                1 << roadLayer, QueryTriggerInteraction.Ignore) &&
            hit.collider.transform.IsChildOf(transform) && hit.normal.y >= .88f;
    }
}
