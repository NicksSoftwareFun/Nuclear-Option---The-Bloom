using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. With -bloomprobe: every 15 seconds, how many units each side has and how much damage each side did to each other side.
    [BepInPlugin("nick.nuclearoption.bloomsides", "The Bloom Sides Log TEST BUILD", "0.1.0")]
    public class Sides : BaseUnityPlugin
    {
        private static readonly SortedDictionary<string, float> harm = new SortedDictionary<string, float>();
        private float next;

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloomprobe")) { enabled = false; return; }
            new Harmony("nick.nuclearoption.bloomsides").Patch(AccessTools.Method(typeof(Unit), nameof(Unit.RecordDamage)), prefix: new HarmonyMethod(typeof(Sides), nameof(Hurt)));
        }

        private static string Of(FactionHQ hq) => hq == null ? "nobody" : hq.faction.factionName;

        private static void Hurt(Unit __instance, PersistentID lastDamagedBy, float damageAmount)
        {
            string by = UnitRegistry.TryGetUnit(lastDamagedBy, out var u) ? Of(u.NetworkHQ) : "gone";
            string k = by + " > " + Of(__instance.NetworkHQ);
            harm.TryGetValue(k, out float n);
            harm[k] = n + damageAmount;
        }

        private void Update()
        {
            if (Time.unscaledTime < next || GameManager.gameState != GameState.SinglePlayer) return;
            next = Time.unscaledTime + 15f;
            var units = FactionRegistry.HQLookup.Values.Select(hq => Of(hq) + " " + UnitRegistry.allUnits.Count(u => u != null && !u.disabled && u.NetworkHQ == hq));
            Logger.LogInfo($"SIDES {Time.timeSinceLevelLoad:0} s units: {string.Join(", ", units)} | damage: {string.Join(", ", harm.Select(h => h.Key + " " + h.Value.ToString("0")))}");
        }
    }
}
