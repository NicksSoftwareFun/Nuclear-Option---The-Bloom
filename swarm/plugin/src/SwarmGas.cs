using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>Harm from a gas cloud (the gas Kingpin and PAB-125 of the units plugin, which calls this by name).</summary>
    internal static class SwarmGas
    {
        /// <summary>Hidden units that stand in for a pack or a flock.</summary>
        public static bool StandIn(Unit u) => Carriers.Is(u);

        /// <summary>
        /// Damages every creature and Skate within the radius. No hill or hull stops gas. center is in the frame of the map.
        /// Returns the number killed.
        /// </summary>
        public static int Apply(Vector3 center, float radius, float damage, PersistentID dealer)
        {
            if (damage <= 0f || radius <= 0f) return 0;
            int before = KillCredit.Snapshot(), kills = 0;
            float r2 = radius * radius;
            foreach (Flock f in Flocks.All)
            {
                if ((f.Center - center).magnitude > radius + f.Radius) continue;
                for (int k = f.Members.Count - 1; k >= 0; k--)
                {
                    if (k >= f.Members.Count) continue;
                    int i = f.Members[k];
                    if (!Flocks.Alive[i] || (Flocks.Pos[i] - center).sqrMagnitude > r2) continue;
                    if (Flocks.Damage(i, damage, Vector3.down)) kills++;
                }
            }
            int bk = LivingBridges.ApplyGas(center, radius, damage);
            kills += bk; Swarm.KilledByGas += bk;
            if (Swarm.HasBounds)
            {
                Swarm.Join();
                bool useHash = SpatialHash.CellsFor(radius) <= 4000;
                int n = useHash ? SpatialHash.Query(center, radius) : Swarm.HighWater;
                int[] buf = SpatialHash.QueryBuffer;
                for (int q = 0; q < n; q++)
                {
                    int i = useHash ? buf[q] : q;
                    if (!Swarm.IsAlive(i) || (Swarm.Pos[i] - center).sqrMagnitude > r2) continue;
                    // not all at the same moment
                    if (Swarm.Damage(i, damage * Random.Range(0.6f, 1.4f))) { kills++; Swarm.KilledByGas++; }
                }
            }
            if (kills > 0 && KillCredit.IsPlayer(dealer)) KillCredit.Credit(before);
            return kills;
        }
    }
}
