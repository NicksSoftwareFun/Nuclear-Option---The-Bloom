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

        public static void Credit(int before)
        {
            int n = Snapshot() - before;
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
