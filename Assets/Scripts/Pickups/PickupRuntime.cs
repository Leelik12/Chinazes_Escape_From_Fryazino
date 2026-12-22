using System;
using UnityEngine;
using RacingProject.Enemy;

namespace RacingProject.Pickups
{
    // Fixed scene pickups share one replicated bitmask. Only the server runs their timers.
    internal sealed class PickupSlots
    {
        readonly GameObject[] items;
        readonly float[] respawnAt;
        readonly Func<bool> collect;
        readonly Action pickedUp;

        internal PickupSlots(GameObject[] items, Func<bool> collect, Action pickedUp)
        {
            this.items = items;
            this.collect = collect;
            this.pickedUp = pickedUp;
            respawnAt = new float[items.Length];
        }

        internal int Tick(int mask, Vector3 car, float radius, float cooldown)
        {
            float now = Time.time, radiusSquared = radius * radius;
            for (int i = 0; i < items.Length; i++)
            {
                int bit = 1 << i;
                if ((mask & bit) == 0)
                {
                    if (now >= respawnAt[i]) mask |= bit;
                    continue; // Don't consume a slot in the same frame that it respawns.
                }
                var item = items[i];
                if (item != null && (item.transform.position - car).sqrMagnitude <= radiusSquared && collect())
                {
                    mask &= ~bit;
                    respawnAt[i] = now + cooldown;
                    pickedUp();
                }
            }
            return mask;
        }

        internal void Show(int mask)
        {
            for (int i = 0; i < items.Length; i++)
                if (items[i] != null) items[i].SetActive((mask & (1 << i)) != 0);
        }

        internal void OnMaskChanged(int previous, int current) => Show(current);
    }

    internal static class PickupGround
    {
        internal static Vector3 Below(Vector3 position, RaycastHit[] hits, LayerMask mask)
        {
            int count = Physics.RaycastNonAlloc(position + Vector3.up * 4f, Vector3.down, hits, 30f, mask, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.distance >= nearest || hit.collider.GetComponentInParent<EnemyHealth>() != null) continue;
                nearest = hit.distance;
                position = hit.point;
            }
            return position;
        }
    }
}
