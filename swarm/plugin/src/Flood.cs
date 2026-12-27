using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Flood water (the game's moving WaterBlocks, e.g. a burst dam) sweeps crowd creatures and corpses away.
    /// A few hundred creatures are checked per frame. Anything 2 m or more under a flood block is carried along
    /// with the water for a moment, then gone (no goo, no corpse). The sea is left to the normal swimming code.
    /// </summary>
    public static class Flood
    {
        private const int PerFrame = 400;
        private const float KillDepth = 2f;
        private static int cursor;
        public static int Washed;
        private static readonly Dictionary<WaterBlock, Vector3> lastPos = new Dictionary<WaterBlock, Vector3>();
        private static readonly Dictionary<WaterBlock, Vector3> blockVel = new Dictionary<WaterBlock, Vector3>();
        private static float lastVelTime;

        public static void Tick(float dt)
        {
            if (WaterManager.i == null || Datum.origin == null || Swarm.HighWater == 0) return;
            WaterManager.BurstWaterBlocks blocks = WaterManager.GetWaterBlocks();
            if (blocks.waterBlocks.Length == 0) return;
            float now = Time.time;
            if (now - lastVelTime > 0.25f) { lastVelTime = now; foreach (var k in new List<WaterBlock>(blockVel.Keys)) if (k == null) { blockVel.Remove(k); lastPos.Remove(k); } }
            Vector3 origin = Datum.originPosition;
            BurstDatum datum = Datum.GetBurstDatum();
            int hw = Swarm.HighWater;
            int n = Mathf.Min(PerFrame, hw);
            for (int c = 0; c < n; c++)
            {
                if (cursor >= hw) cursor = 0;
                int i = cursor++;
                CreatureState s = Swarm.State[i];
                if (s != CreatureState.Moving && s != CreatureState.Clinging && s != CreatureState.Corpse) continue;
                Vector3 world = Swarm.Pos[i] + origin + Vector3.up * 0.3f;
                WaterManager.UnderwaterSource src = WaterManager.Burst_GetUnderwaterSource(datum, blocks, world, KillDepth);
                if (!src.IsUnderwater || src.IsSea) continue;
                Vector3 flow = Vector3.zero;
                if (WaterManager.TryGetBlock(src, out WaterBlock b) && b != null) flow = FlowOf(b, now);
                flow.y = 0f;
                if (flow.sqrMagnitude < 25f) flow = (flow.sqrMagnitude > 0.01f ? flow.normalized : Random.insideUnitSphere.normalized) * 6f;
                flow.y = 0f;
                Swarm.WashAway(i, flow * Random.Range(0.8f, 1.3f) + Vector3.up * Random.Range(1f, 3f), now + Random.Range(1.2f, 2.2f));
                Creep.Wash(Swarm.Pos[i]);
                Washed++;
            }
        }

        private static Vector3 FlowOf(WaterBlock b, float now)
        {
            Vector3 p = b.transform.position - Datum.originPosition;
            if (lastPos.TryGetValue(b, out Vector3 lp))
            {
                float dt = Mathf.Max(Time.deltaTime, 1e-3f);
                Vector3 v = (p - lp) / dt;
                if (v.sqrMagnitude > 0.01f) blockVel[b] = blockVel.TryGetValue(b, out Vector3 ov) ? Vector3.Lerp(ov, v, 0.3f) : v;
            }
            lastPos[b] = p;
            return blockVel.TryGetValue(b, out Vector3 bv) ? bv : Vector3.zero;
        }
    }
}
