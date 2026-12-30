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
        public static int Apply(Vector3 center, float radius, float damage, PersistentID dealer) => ApplyOval(center, Vector3.forward, radius, radius, damage, dealer);

        /// <summary>The same over an oval: along metres each way on the flat direction way, across metres to each side.</summary>
        public static int ApplyOval(Vector3 center, Vector3 way, float along, float across, float damage, PersistentID dealer)
        {
            float radius = Mathf.Max(along, across);
            if (damage <= 0f || radius <= 0f || along <= 0f || across <= 0f) return 0;
            way.y = 0f; way = way.sqrMagnitude > 0.01f ? way.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, way);
            float ia = 1f / along, ic = 1f / across;
            System.Func<Vector3, bool> inside = p => { Vector3 d = p - center; float a = Vector3.Dot(d, way) * ia, c = Vector3.Dot(d, side) * ic, h = d.y / radius; return a * a + c * c + h * h <= 1f; };
            int before = KillCredit.Snapshot(), kills = 0;
            foreach (Flock f in Flocks.All)
            {
                if ((f.Center - center).magnitude > radius + f.Radius) continue;
                for (int k = f.Members.Count - 1; k >= 0; k--)
                {
                    if (k >= f.Members.Count) continue;
                    int i = f.Members[k];
                    if (!Flocks.Alive[i] || !inside(Flocks.Pos[i])) continue;
                    if (Flocks.Damage(i, damage, Vector3.down)) kills++;
                }
            }
            int bk = LivingBridges.ApplyGas(center, Mathf.Min(along, across), damage);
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
                    if (!Swarm.IsAlive(i) || !inside(Swarm.Pos[i])) continue;
                    // not all at the same moment
                    if (Swarm.Damage(i, damage * Random.Range(0.6f, 1.4f))) { kills++; Swarm.KilledByGas++; }
                }
            }
            if (kills > 0 && KillCredit.IsPlayer(dealer)) KillCredit.Credit(before);
            return kills;
        }
    }
}
