using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The local player's own Bloom kills (Nick 12-28 16:57), shown in the corner counter. Kills are counted as the
    /// change in the swarm's kill totals across one bullet, blast or laser tick fired by the player's aircraft.
    /// </summary>
    internal static class KillCredit
    {
        public static int Player;
        public static float LastGain = -10f;
        public static int LastAmount;

        public static int Snapshot() => Swarm.TotalKilled + Flocks.Killed;

        public static bool IsPlayer(Unit u) => u != null && (GameManager.IsLocalAircraft(u) || IsPlayer(u.persistentID));

        // Every aircraft the player has flown this mission: a bomb's blast still counts after its aircraft is gone
        // (Nick 17:16: kills from his nuke were not credited).
        private static readonly System.Collections.Generic.HashSet<PersistentID> mine = new System.Collections.Generic.HashSet<PersistentID>();

        public static void Tick()
        {
            if (GameManager.GetLocalAircraft(out Aircraft a) && a != null) mine.Add(a.persistentID);
        }

        public static bool IsPlayer(PersistentID id)
        {
            Tick();
            return mine.Contains(id);
        }

        public static void Credit(int before) => Add(Snapshot() - before);

        public static void Add(int n)
        {
            if (n <= 0) return;
            Player += n;
            // Kills close together add up into one flash.
            LastAmount = Time.unscaledTime - LastGain < 1.2f ? LastAmount + n : n;
            LastGain = Time.unscaledTime;
        }

        public static void Clear() { mine.Clear(); Player = 0; LastGain = -10f; LastAmount = 0; }
    }

    /// <summary>Remembers whether the blast being applied was set off by the player.</summary>
    [HarmonyPatch(typeof(DamageEffects), nameof(DamageEffects.BlastFrag))]
    internal static class BlastCreditPatch
    {
        private static int logged;

        private static void Prefix(PersistentID dealerID, PersistentID missileID, out int __state)
        {
            __state = KillCredit.Snapshot();
        }

        // Runs after the swarm's own BlastFrag postfix (lower priority), so its kills are counted.
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(float blastYield, PersistentID dealerID, PersistentID missileID, int __state)
        {
            int n = KillCredit.Snapshot() - __state;
            if (n <= 0) return;
            bool mine = KillCredit.IsPlayer(dealerID) || KillCredit.IsPlayer(missileID);
            if (!mine && UnitRegistry.TryGetUnit(missileID, out Unit mu) && mu is Missile m) mine = KillCredit.IsPlayer(m.ownerID);
            if (mine) KillCredit.Credit(__state);
            else if (logged++ < 20)
            {
                GameManager.GetLocalAircraft(out Aircraft a);
                SwarmPlugin.Log.LogInfo($"Blast {blastYield:0.#} killed {n}, not credited: dealer {dealerID} missile {missileID} player {(a != null ? a.persistentID.ToString() : "none")}");
            }
        }
    }

    [HarmonyPatch(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace))]
    internal static class BulletCreditPatch
    {
        private static void Prefix(Unit owner, bool visualOnly, out int __state)
        {
            __state = !visualOnly && KillCredit.IsPlayer(owner) ? KillCredit.Snapshot() : -1;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(int __state)
        {
            if (__state >= 0) KillCredit.Credit(__state);
        }
    }

    [HarmonyPatch(typeof(Laser), "FixedUpdate")]
    internal static class LaserCreditPatch
    {
        private static readonly AccessTools.FieldRef<Weapon, Unit> ownerRef = AccessTools.FieldRefAccess<Weapon, Unit>("attachedUnit");

        private static void Prefix(Laser __instance, out int __state)
        {
            __state = KillCredit.IsPlayer(ownerRef(__instance)) ? KillCredit.Snapshot() : -1;
        }

        [HarmonyPriority(Priority.Last)]
        private static void Postfix(int __state)
        {
            if (__state >= 0) KillCredit.Credit(__state);
        }
    }
}

namespace TheBloom.Swarm
{
    /// <summary>
    /// Full Bloom units (Ironbacks, Matrons, Great Skates, hives) count too when the player dealt at least a tenth of
    /// the damage that killed them. A nuke kills these through its shockwave, which never passes the blast patches.
    /// </summary>
    [HarmonyPatch(typeof(Unit), nameof(Unit.ReportKilled), new[] { typeof(KillCause) })]
    internal static class UnitKillCreditPatch
    {
        private static readonly AccessTools.FieldRef<Unit, System.Collections.Generic.Dictionary<PersistentID, float>> credit =
            AccessTools.FieldRefAccess<Unit, System.Collections.Generic.Dictionary<PersistentID, float>>("damageCredit");

        private static void Prefix(Unit __instance)
        {
            try
            {
                if (__instance == null || Carriers.Is(__instance) || __instance.definition == null) return;
                string k = __instance.definition.jsonKey;
                if (k == null || !k.StartsWith("Bloom_", System.StringComparison.Ordinal) || k == "Bloom_HiveBoulder") return;
                var d = credit(__instance);
                if (d == null || d.Count == 0) return;
                float all = 0f, mineDmg = 0f;
                foreach (var kv in d) { all += kv.Value; if (KillCredit.IsPlayer(kv.Key)) mineDmg += kv.Value; }
                if (all > 0f && mineDmg / all >= 0.1f) KillCredit.Add(1);
            }
            catch { }
        }
    }
}
