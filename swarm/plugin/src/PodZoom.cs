using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The targeting camera frames a target by its unit length, so a swarm pack (one small hidden carrier) was zoomed in
    /// as tight as a jeep. A pack is now framed by the ground its creatures cover (Nick 12-28 19:01: zoom out on swarm
    /// packs, single units unchanged). Swarm/PodZoomOut scales it.
    /// </summary>
    [HarmonyPatch(typeof(TargetCam), "SingleTargetPositionAndSize")]
    internal static class PodZoomPatch
    {
        private static void Postfix(List<Unit> targets, ref float size)
        {
            try
            {
                if (targets == null || targets.Count != 1 || !Carriers.Is(targets[0])) return;
                if (!SwarmMarker.MembersOf(targets[0], out List<int> members, out bool air) || members == null || members.Count == 0) return;
                Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue), mx = -mn;
                int step = Mathf.Max(1, members.Count / 200);
                for (int q = 0; q < members.Count; q += step)
                {
                    int i = members[q];
                    Vector3 p = air ? Flocks.Pos[i] : Swarm.Pos[i];
                    mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p);
                }
                float spread = Mathf.Max(mx.x - mn.x, mx.z - mn.z);
                float scale = Settings.PodZoomOut != null ? Settings.PodZoomOut.Value : 1f;
                size = Mathf.Max(size, Mathf.Max(spread, 40f) * scale);
            }
            catch { }
        }
    }
}
