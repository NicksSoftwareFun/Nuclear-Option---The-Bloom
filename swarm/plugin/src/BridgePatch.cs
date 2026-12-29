using HarmonyLib;
using RoadPathfinding;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Nick's rule: a destroyed bridge kills every creature on it. When the game breaks a
    /// bridge road, creatures standing on that road's deck drop with it.
    /// </summary>
    [HarmonyPatch(typeof(Bridge), "Bridge_OnUnitDisable")]
    internal static class BridgePatch
    {
        private static void Postfix(Unit unit)
        {
            if (unit == null) return;
            Swarm.Join(); // the background step reads the deck list
            var net = NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.roadNetwork : null;
            if (net == null || !net.TryGetNearestPoint(unit.GlobalPosition(), out _, out _, out Road road) || road == null || road.points == null) return;
            int killed = 0;
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (!Swarm.IsAlive(i)) continue;
                Vector3 p = Swarm.Pos[i];
                if (p.y < 15f) continue; // already down in the water or on the banks
                if (!NearRoad(road, p, 12f)) continue;
                BloomFx.GroundGoo(p + Datum.originPosition, Vector3.down * 5f, Swarm.SizeScale * 0.6f);
                Swarm.KilledByFall++;
                Swarm.Kill(i, false);
                killed++;
            }
            Roads.ResetDecks();
            LivingBridges.OnRoadBridgeDestroyed(road.points[0].AsVector3(), road.points[road.points.Count - 1].AsVector3());
            GroundGrid.MarkStale();
            SwarmPlugin.Log.LogInfo($"Bridge destroyed at {unit.unitName}: {killed} creatures fell with it");
            BloomLog.Add($"Bridge down: {killed} creatures lost");
        }

        private static bool NearRoad(Road road, Vector3 g, float range)
        {
            float r2 = range * range;
            for (int k = 0; k + 1 < road.points.Count; k++)
            {
                Vector3 a = road.points[k].AsVector3(), b = road.points[k + 1].AsVector3();
                float abx = b.x - a.x, abz = b.z - a.z;
                float len2 = abx * abx + abz * abz;
                float t = len2 > 0.01f ? Mathf.Clamp01(((g.x - a.x) * abx + (g.z - a.z) * abz) / len2) : 0f;
                float px = a.x + abx * t - g.x, pz = a.z + abz * t - g.z;
                if (px * px + pz * pz < r2) return true;
            }
            return false;
        }
    }
}
