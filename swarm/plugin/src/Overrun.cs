using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Bloom take over airbases and depots they have cleared (Nick 12-28: the map should feel taken, not just
    /// creeped). Every few seconds each base not held by the Bloom is checked: when enough creatures stand in
    /// its capture range and no defender is left there for a while, the base changes hands through the game's
    /// own capture, gets a garrison and is flooded with creep so coral grows over it. Host only.
    /// </summary>
    internal static class Overrun
    {
        private const int CreaturesNeeded = 120;
        private const float ClearSeconds = 40f;

        private static Airbase[] bases = new Airbase[0];
        private static float nextScan, nextCheck;
        private static readonly Dictionary<Airbase, float> clearSince = new Dictionary<Airbase, float>();
        public static int Taken;

        public static void Tick()
        {
            if (!Settings.Overrun.Value) return;
            if (global::NuclearOption.Networking.NetworkManagerNuclearOption.i == null || !global::NuclearOption.Networking.NetworkManagerNuclearOption.i.Server.Active) return;
            float now = Time.time;
            if (now < nextCheck) return;
            nextCheck = now + 5f;
            FactionHQ bloom = Waves.BloomHQ;
            if (bloom == null || Director.Packs.Count == 0) return;
            if (now >= nextScan) { nextScan = now + 30f; bases = Object.FindObjectsByType<Airbase>(FindObjectsSortMode.None); }
            Vector3 origin = Datum.originPosition;
            foreach (Airbase ab in bases)
            {
                if (ab == null || ab.center == null || ab.capture == null) continue;
                if (ab.CurrentHQ == bloom) { clearSince.Remove(ab); continue; }
                if (ab.SavedAirbase != null && !ab.SavedAirbase.Capturable) continue;
                Vector3 c = ab.center.position - origin;
                float range = Mathf.Max(300f, ab.SavedAirbase != null ? ab.SavedAirbase.CaptureRange : 500f);
                float r2 = range * range;
                int bloomHere = 0;
                foreach (Pack p in Director.Packs)
                {
                    float dx = p.Centroid.x - c.x, dz = p.Centroid.z - c.z;
                    if (dx * dx + dz * dz < r2) bloomHere += p.Members.Count;
                }
                bool defended = false;
                foreach (TargetEntry e in Targets.Entries)
                {
                    if (!e.Active || e.Unit == null || e.Unit.disabled) continue;
                    if (e.Unit is Building) continue; // buildings standing in a base do not hold it
                    float dx = e.Pos.x - c.x, dz = e.Pos.z - c.z;
                    if (dx * dx + dz * dz < r2) { defended = true; break; }
                }
                if (bloomHere < CreaturesNeeded || defended) { clearSince.Remove(ab); continue; }
                if (!clearSince.TryGetValue(ab, out float since)) { clearSince[ab] = now; continue; }
                if (now - since < ClearSeconds) continue;
                clearSince.Remove(ab);
                Take(ab, bloom, c, range);
            }
        }

        private static void Take(Airbase ab, FactionHQ bloom, Vector3 c, float range)
        {
            string name = ab.SavedAirbase != null && !string.IsNullOrEmpty(ab.SavedAirbase.DisplayName) ? ab.SavedAirbase.DisplayName : ab.name;
            try { ab.capture.ForceCapture(bloom); }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Overrun capture failed: " + ex.Message); return; }
            Taken++;
            Creep.FeedDisc(c, Mathf.Min(range, 700f), 0.9f);
            Director.PlaceGarrison(c);
            Hivemind.OnBaseTaken(ab, c);
            Waves.Banner($"The Bloom overran {name}", 7f);
            SwarmPlugin.Log.LogInfo($"OVERRUN {name} at ({c.x:0},{c.z:0}) range {range:0}; bases taken {Taken}");
        }

        public static void Clear() { clearSince.Clear(); bases = new Airbase[0]; Taken = 0; }
    }
}
