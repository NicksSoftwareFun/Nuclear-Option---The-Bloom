using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The Riptail: a second crowd kind, a long slender swimmer (Nick 12-29). Packs of about 30 instead of 100, 1.6 times the Skitter's speed
    /// on land and faster still in water (Nick 19:21: "fast in the water"), about 22 m/s. Waves send them in from the sea on a flank, away
    /// from the line between the hive and its target, so the defence is hit from a side it does not watch.
    /// </summary>
    internal static class Riptail
    {
        public const int PackSize = 30;
        public const float LandFactor = 1.6f, SwimMs = 22f;
        /// <summary>Set around a SpawnPacks call: the creatures made are Riptails.</summary>
        public static bool Next;
        public static float SwimSpeed => Settings.RunSpeed.Value * LandFactor;
        public static float SwimFactor => SwimMs / Mathf.Max(1f, SwimSpeed);

        /// <summary>Packs for wave n when the mission gives no list: none in the first wave, then one more every third wave, at most four.</summary>
        public static int PacksFor(int wave) => wave < 2 ? 0 : Mathf.Min(4, 1 + wave / 3);

        /// <summary>Sends packs from open water on a flank of the line from source to home. Map coordinates. Returns creatures made.</summary>
        public static int Send(Vector3 source, Vector3 home, int packs)
        {
            if (packs <= 0) return 0;
            Vector3 line = home - source; line.y = 0f;
            if (line.sqrMagnitude < 1f) line = Vector3.forward;
            line.Normalize();
            Vector3 side = new Vector3(line.z, 0f, -line.x);
            int made = 0;
            for (int p = 0; p < packs; p++)
            {
                float sign = (p % 2 == 0) == (Random.value < 0.5f) ? 1f : -1f;
                if (!Sea(home, side * sign, line, out Vector3 at) && !Sea(home, -side * sign, line, out at)) continue;
                Director.LastSpawned.Clear();
                Next = true;
                try { made += Director.SpawnPacks(at, 1, PackSize, true, home, SwimSpeed); }
                finally { Next = false; }
            }
            if (made > 0) BloomLog.Add($"RIPTAIL {made} creatures from the sea");
            return made;
        }

        // open water at least 8 m deep, 2.5 to 7 km out on one side of the target, leaning back toward the hive side a little
        internal static bool Sea(Vector3 home, Vector3 side, Vector3 line, out Vector3 at)
        {
            Vector3 o = Datum.originPosition;
            for (int k = 0; k < 24; k++)
            {
                float far = 2500f + 450f * (k % 12), lean = (k < 12 ? -0.25f : 0.35f) + Random.Range(-0.15f, 0.15f);
                Vector3 p = home + (side + line * lean).normalized * far;
                if (!Physics.Raycast(new Vector3(p.x + o.x, 4000f + o.y, p.z + o.z), Vector3.down, out RaycastHit h, 9000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) continue;
                float sea = Datum.LocalSeaY - o.y, bed = h.point.y - o.y;
                if (sea - bed < 8f) continue;
                at = new Vector3(p.x, sea, p.z);
                return true;
            }
            at = default;
            return false;
        }
    }
}
