using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The Warbell drifts with a curtain of tentacles under it. A ship that comes into them is held back: it loses speed every half second
    // while it stays in reach, so a gunboat that closes in to finish it off gets stuck beside it. The sting itself is the gun on its mouth,
    // and the barb volleys are a flak gun, both made in Unity.
    internal class Warbell : MonoBehaviour
    {
        internal const string Key = "Bloom_Warbell";
        private const float Reach = 45f, Hold = 0.82f, Tick = 0.5f;
        private Ship self;
        private float next;
        private readonly HashSet<Unit> told = new HashSet<Unit>();

        internal static void On(Unit u)
        {
            if (!Plugin.Is(u, Key) || !(u is Ship s)) return;
            u.gameObject.AddComponent<Warbell>().self = s;
        }

        private void FixedUpdate()
        {
            if (self == null || self.disabled) { enabled = false; return; }
            if (Time.time < next || !self.IsServer) return;
            next = Time.time + Tick;
            Vector3 at = transform.position;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is Ship s) || s.disabled || s.NetworkHQ == null || s.NetworkHQ == self.NetworkHQ || SwarmSide.Animal(s) || s.rb == null) continue;
                float r = Reach + s.maxRadius;
                if ((s.transform.position - at).sqrMagnitude > r * r) continue;
                s.rb.linearVelocity *= Hold;
                if (told.Add(s)) Plugin.Log.LogInfo($"{self.unitName} caught {s.unitName} in its tentacles");
            }
        }
    }
}
