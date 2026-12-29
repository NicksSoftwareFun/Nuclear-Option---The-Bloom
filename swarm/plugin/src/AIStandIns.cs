using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Helps the game's attack AI with swarm packs, only where its old and new choices are both pack stand-ins
    /// (Nick 12-29 19:30: don't change vanilla AI much). The game re-picks an aircraft's target every 5 s by score with
    /// no preference for the current one; with dozens of near-equal packs that flips the target mid-approach and the
    /// pilot keeps setting up runs. Here an aircraft keeps its pack unless it is gone, much further than the new pick,
    /// or held for 90 s. It also records which stand-ins are being attacked, so the director does not hand them to
    /// other packs or remove them, and their lock point holds steadier. Logs "AI-PACKS:" once a minute.
    /// cfg Swarm/AIStandInHelp switches the help off (logging stays) for A/B runs.
    /// </summary>
    [HarmonyPatch(typeof(AIPilotCombatModes), "AssessHQTargets")]
    internal static class AIStandIns
    {
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, Unit> targetRef = AccessTools.FieldRefAccess<AIPilotCombatModes, Unit>("currentTarget");
        private static readonly AccessTools.FieldRef<AIPilotCombatModes, TrackingInfo> trackingRef = AccessTools.FieldRefAccess<AIPilotCombatModes, TrackingInfo>("currentTargetTracking");
        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> aircraftRef = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");

        private const float KeepSeconds = 90f, TargetedMemory = 12f;
        private static readonly Dictionary<Unit, float> targetedAt = new Dictionary<Unit, float>();
        private static readonly Dictionary<AIPilotCombatModes, float> heldSince = new Dictionary<AIPilotCombatModes, float>();
        private static int assess, picksPack, switches, kept, released, lostTargeted, sparedSwap, sparedDrop, handedOn;
        private static float nextLog;

        public static bool On => Settings.AIStandInHelp == null || Settings.AIStandInHelp.Value;

        private static bool IsPack(Unit u) => u != null && Carriers.ByPack.ContainsKey(u);

        /// <summary>True when some AI aircraft has had this stand-in as its target in the last few seconds.</summary>
        public static bool Targeted(Unit u) => u != null && targetedAt.TryGetValue(u, out float t) && Time.time - t < TargetedMemory;

        private static void Prefix(AIPilotCombatModes __instance, out Unit __state)
        {
            __state = targetRef(__instance);
        }

        private static void Postfix(AIPilotCombatModes __instance, Unit __state)
        {
            try { After(__instance, __state); }
            catch (System.Exception ex) { if (errors++ < 3) SwarmPlugin.Log.LogWarning("AI stand-in help: " + ex.Message); }
        }
        private static int errors;

        private static void After(AIPilotCombatModes ai, Unit old)
        {
            Unit now = targetRef(ai);
            float t = Time.time;
            assess++;
            bool oldPack = IsPack(old) && !old.disabled;
            bool newPack = IsPack(now);
            if (newPack) picksPack++;
            if (oldPack && newPack && !ReferenceEquals(old, now))
            {
                Aircraft me = aircraftRef(ai);
                float held = heldSince.TryGetValue(ai, out float h) ? t - h : 0f;
                float dOld = me != null ? Vector3.Distance(me.transform.position, old.transform.position) : 0f;
                float dNew = me != null ? Vector3.Distance(me.transform.position, now.transform.position) : 1f;
                if (On && held < KeepSeconds && dOld < 2f * dNew + 1500f && me != null)
                {
                    // Keep the pack it was already lining up on. The weapon picked suits any pack, as all stand-ins are alike.
                    targetRef(ai) = old;
                    trackingRef(ai) = me.NetworkHQ.GetTrackingData(old.persistentID);
                    me.weaponManager.ClearTargetList();
                    me.weaponManager.AddTargetList(old);
                    now = old;
                    kept++;
                }
                else { switches++; heldSince[ai] = t; if (held >= KeepSeconds) released++; }
            }
            else if (!ReferenceEquals(old, now)) heldSince[ai] = t;
            if (IsPack(now)) targetedAt[now] = t;
            if (t >= nextLog) Log(t);
        }

        /// <summary>Director: a targeted stand-in is about to be swapped away or dropped.</summary>
        public static void Spared(bool swap, Unit u = null)
        {
            // Once per stand-in per minute: the drop check runs every frame.
            if (u != null && !sparedUnits.Add(u)) return;
            if (swap) sparedSwap++; else sparedDrop++;
        }
        private static readonly HashSet<Unit> sparedUnits = new HashSet<Unit>();
        public static void HandedOn() => handedOn++;

        /// <summary>Carriers.Destroy: counts stand-ins removed while an aircraft was attacking them.</summary>
        public static void OnDestroy(Unit u)
        {
            if (Targeted(u)) lostTargeted++;
            targetedAt.Remove(u);
        }

        private static void Log(float t)
        {
            nextLog = t + 60f;
            if (assess == 0) return;
            SwarmPlugin.Log.LogInfo($"AI-PACKS: help={(On ? "on" : "off")} assess={assess} picksPack={picksPack} switchPackToPack={switches} kept={kept} releasedAfter90s={released} removedWhileTargeted={lostTargeted} sparedSwap={sparedSwap} sparedDrop={sparedDrop} carriers={Carriers.Count} handedOn={handedOn} targetedNow={CountTargeted(t)}");
            assess = picksPack = switches = kept = released = lostTargeted = sparedSwap = sparedDrop = handedOn = 0;
            sparedUnits.Clear();
            // Forget pilots and stand-ins gone a while.
            var dropAi = new List<AIPilotCombatModes>();
            foreach (var kv in heldSince) if (t - kv.Value > 600f) dropAi.Add(kv.Key);
            foreach (var k in dropAi) heldSince.Remove(k);
            var dropU = new List<Unit>();
            foreach (var kv in targetedAt) if (kv.Key == null || t - kv.Value > 120f) dropU.Add(kv.Key);
            foreach (var k in dropU) targetedAt.Remove(k);
        }

        private static int CountTargeted(float t)
        {
            int n = 0;
            foreach (var kv in targetedAt) if (kv.Key != null && t - kv.Value < TargetedMemory) n++;
            return n;
        }

        public static void Clear() { targetedAt.Clear(); heldSince.Clear(); }
    }
}
