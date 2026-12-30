using System.Collections.Generic;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Spawning Bloom sea animals (ships) so they stay where they were put.
    /// The game's Spawner.SpawnShip only sets the transform of the new ship. Its rigidbody can keep the prefab's own spot for the first physics
    /// steps and drag the animal to the middle of the loaded area, which is near the player. A playtester saw a Warbell's blue crest sticking
    /// out of the ground at a helipad: the animal had been pulled there and sat at sea level under the land. The reef spawner already put
    /// its swimmers back; the hivemind and the boss escorts did not. Both now spawn through here.
    /// A watchdog also removes any Bloom ship that ends up under land, whatever put it there.
    /// </summary>
    internal static class SeaSpawn
    {
        /// <summary>Spawn a ship at a map position (scene position minus the origin) and hold it there through its first physics steps.</summary>
        public static Ship Spawn(Spawner sp, GameObject prefab, Vector3 g, Quaternion way, FactionHQ hq, float skill)
        {
            var at = new GlobalPosition(g);
            Ship s = sp.SpawnShip(prefab, at, way, hq, null, skill, false);
            if (s == null) return null;
            Put(s, at, way);
            s.gameObject.AddComponent<SeaSettle>().Set(at, way);
            return s;
        }

        internal static void Put(Ship ship, GlobalPosition at, Quaternion way)
        {
            Vector3 p = at.ToLocalPosition();
            ship.transform.SetPositionAndRotation(p, way);
            if (ship.rb != null)
            {
                ship.rb.position = p;
                ship.rb.rotation = way;
                ship.rb.linearVelocity = Vector3.zero;
                ship.rb.angularVelocity = Vector3.zero;
            }
            Physics.SyncTransforms();
        }

        private static float nextCheck;
        private static readonly Dictionary<Unit, int> buried = new Dictionary<Unit, int>();

        public static void Reset() => buried.Clear();

        /// <summary>Every 5 s: a Bloom ship whose pivot is more than 4 m under the ground at and around it (on land, ground above sea level) for two checks in a row is removed.</summary>
        public static void Tick(float now)
        {
            if (now < nextCheck || NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            nextCheck = now + 5f;
            Vector3 o = Datum.originPosition;
            float sea = Datum.LocalSeaY;
            List<Unit> gone = null;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Ship s) || u.disabled || u.definition == null || u.definition.jsonKey == null || !u.definition.jsonKey.StartsWith("Bloom_")) continue;
                Vector3 p = s.transform.position;
                // lowest ground at the ship and 40 m around it, so a bridge or pier over the ship does not count as land
                float low = float.MaxValue;
                for (int k = 0; k < 5; k++)
                {
                    Vector3 q = p + (k == 0 ? Vector3.zero : Quaternion.Euler(0f, 90f * k, 0f) * new Vector3(0f, 0f, 40f));
                    low = Physics.Raycast(new Vector3(q.x, 4000f + o.y, q.z), Vector3.down, out RaycastHit h, 9000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore) ? Mathf.Min(low, h.point.y) : float.MinValue;
                    if (low < sea + 1f) break;
                }
                bool under = low > sea + 1f && low > p.y + 4f;
                if (!under) { buried.Remove(u); continue; }
                buried.TryGetValue(u, out int n);
                buried[u] = ++n;
                if (n < 2) continue;
                (gone ??= new List<Unit>()).Add(u);
            }
            if (gone == null) return;
            foreach (Unit u in gone)
            {
                Vector3 g = u.transform.position - o;
                SwarmPlugin.Log.LogWarning($"SEA {u.definition.unitName} was under the ground at ({g.x:0},{g.z:0}), removed");
                BloomLog.Add($"SEA {u.definition.unitName} was under the ground at ({g.x:0},{g.z:0}), removed");
                buried.Remove(u);
                Carriers.Destroy(u);
            }
        }
    }

    /// <summary>Puts a new ship back on its spawn spot if the physics moved it more than 40 m in its first 10 physics steps.</summary>
    internal class SeaSettle : MonoBehaviour
    {
        private GlobalPosition at;
        private Quaternion way;
        private int steps;

        public void Set(GlobalPosition a, Quaternion w) { at = a; way = w; }

        private void FixedUpdate()
        {
            Ship ship = GetComponent<Ship>();
            if (ship == null || ship.disabled || ++steps > 10) { Destroy(this); return; }
            if ((ship.transform.position - at.ToLocalPosition()).magnitude < 40f) return;
            SwarmPlugin.Log.LogInfo(ship.definition.unitName + " was moved back to its spawn spot");
            SeaSpawn.Put(ship, at, way);
        }
    }
}
