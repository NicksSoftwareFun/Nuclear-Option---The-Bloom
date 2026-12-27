using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Hooks for sound and other listeners outside the swarm code. Positions are Unity world positions
    /// (floating origin already applied). Handlers must be cheap: some fire many times a frame in a big fight.
    /// </summary>
    public static class SwarmEvents
    {
        /// <summary>A crowd creature died. bool = carried off by flood water.</summary>
        public static event Action<Vector3, bool> Death;
        /// <summary>A pack picked a new target: pack centroid, creatures in the pack, target position.</summary>
        public static event Action<Vector3, int, Vector3> PackCharge;
        /// <summary>Creatures came out of the ground (burrow or warren tunnel): where, how many.</summary>
        public static event Action<Vector3, int> Emerge;
        /// <summary>A Skate starts a dive on something.</summary>
        public static event Action<Vector3> FlockDive;
        /// <summary>A Skate is shot or strikes and bursts.</summary>
        public static event Action<Vector3> FlockSplat;

        /// <summary>Living packs for loops: centroid, creature count, engaged in melee.</summary>
        public static void GetPacks(List<(Vector3 pos, int count, bool engaged)> into)
        {
            into.Clear();
            Vector3 o = Datum.originPosition;
            foreach (Pack p in Director.Packs)
                if (!p.Dead && p.Members.Count > 0) into.Add((p.Centroid + o, p.Members.Count, p.Engaged));
        }

        /// <summary>Living Skate flocks for loops: centre, Skates alive.</summary>
        public static void GetFlocks(List<(Vector3 pos, int count)> into)
        {
            into.Clear();
            Vector3 o = Datum.originPosition;
            foreach (Flock f in Flocks.All)
                if (f.Members.Count > 0) into.Add((f.Center + o, f.Members.Count));
        }

        internal static void OnDeath(Vector3 g, bool flood) { if (Death != null) try { Death(g + Datum.originPosition, flood); } catch { } }
        internal static void OnPackCharge(Vector3 g, int n, Vector3 t) { if (PackCharge != null) try { PackCharge(g + Datum.originPosition, n, t + Datum.originPosition); } catch { } }
        internal static void OnEmerge(Vector3 g, int n) { if (Emerge != null) try { Emerge(g + Datum.originPosition, n); } catch { } }
        internal static void OnFlockDive(Vector3 g) { if (FlockDive != null) try { FlockDive(g + Datum.originPosition); } catch { } }
        internal static void OnFlockSplat(Vector3 g) { if (FlockSplat != null) try { FlockSplat(g + Datum.originPosition); } catch { } }
    }
}
