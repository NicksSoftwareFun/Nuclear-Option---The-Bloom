using System.Collections.Generic;
using UnityEngine;

namespace TheBloom
{
    // The big walkers push through map props, houses and small buildings in their way instead of stopping at them. The Dreadmaw goes
    // through anything but hardened shelters. Bunkers, shelters, underground and hardened hangars always hold (Nick's rule).
    internal class Crush : MonoBehaviour
    {
        private class Kind { public float impact, maxLength; }
        private static readonly Dictionary<string, Kind> kinds = new Dictionary<string, Kind>
        {
            { "Bloom_Plower", new Kind { impact = 600f, maxLength = 40f } },
            { "Bloom_Ironback", new Kind { impact = 500f, maxLength = 40f } },
            { "Bloom_Matron", new Kind { impact = 700f, maxLength = 40f } },
            { "Bloom_Roostback", new Kind { impact = 700f, maxLength = 40f } },
            { "Bloom_Spewer", new Kind { impact = 900f, maxLength = 50f } },
            { "Bloom_Dreadmaw", new Kind { impact = 4000f, maxLength = 1e6f } },
        };
        private const float Tick = 0.25f;
        private static readonly Collider[] hits = new Collider[64];
        private Unit self;
        private Rigidbody body;
        private Kind kind;
        private float next, reach, wide;
        private Vector3 last;

        internal static void On(Unit u)
        {
            if (u == null || u.definition == null || u.definition.jsonKey == null || !kinds.TryGetValue(u.definition.jsonKey, out var k)) return;
            var c = u.gameObject.AddComponent<Crush>();
            c.self = u;
            c.kind = k;
            c.body = u.rb;
            c.reach = u.definition.length * 0.45f;
            c.wide = Mathf.Max(u.definition.width * 0.55f, 2f);
            c.last = u.transform.position;
        }

        private void FixedUpdate()
        {
            if (self == null || self.disabled) { enabled = false; return; }
            if (Time.time < next) return;
            next = Time.time + Tick;
            Vector3 at = transform.position;
            float moved = (at - last).magnitude / Tick;
            last = at;
            if (!self.IsServer || moved < 0.8f) return;
            Vector3 front = at + transform.forward * reach + Vector3.up * Mathf.Min(wide, 6f);
            int n = Physics.OverlapSphereNonAlloc(front, wide, hits, -1, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = hits[i];
                if (c == null || c.attachedRigidbody == body) continue;
                if (!c.TryGetComponent<IDamageable>(out var d)) continue;
                if (d is MapBuilding mb)
                {
                    if (Hardened(mb.name)) continue;
                    d.TakeDamage(0f, 0f, 1f, 0f, kind.impact, self.persistentID);
                    continue;
                }
                Unit u = d.GetUnit();
                if (u == null || u.disabled || u == self || !(u is Building || u is Scenery)) continue;
                if (SwarmSide.Animal(u) || u.NetworkHQ == self.NetworkHQ || u.definition == null) continue;
                if (Hardened(u.definition.jsonKey + " " + u.definition.unitName) || u.definition.length > kind.maxLength) continue;
                d.TakeDamage(0f, 0f, 1f, 0f, kind.impact, self.persistentID);
            }
        }

        // the same words the swarm uses to keep its claws off shelters
        internal static bool Hardened(string name)
        {
            string k = (name ?? "").ToLowerInvariant();
            return k.Contains("bunker") || k.Contains("harden") || k.Contains("shelter") || k.Contains("underground") || k.Contains("pillbox");
        }
    }
}
