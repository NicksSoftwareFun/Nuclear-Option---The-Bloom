using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mirage;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.MultiSelect;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TheBloom
{
    // The Bloom as a side of its own, next to Boscali and Primeva and hostile to both.
    // The game keeps one headquarters object per side in the map scene. This makes a third one from an untouched copy of Primeva's.
    // It exists in the mission editor, in missions that name the side, and from the moment another part of the mod asks for it with Make().
    // Missions that put the Bloom on Primeva's side keep working as before.
    public static class ThirdSide
    {
        public const string Name = "The Bloom";
        private const int NetKey = 0x0B1003D5;
        private static readonly AccessTools.FieldRef<NetworkIdentity, bool> spawned = AccessTools.FieldRefAccess<NetworkIdentity, bool>("_hasSpawned");

        internal static Faction Side { get; private set; }
        private static FactionHQ model, hq;
        private static bool copying, failed;

        // the Bloom headquarters, or null while there is none
        public static FactionHQ Find() => hq != null && hq.Identity.IsSpawned ? hq : null;

        // the Bloom headquarters, made on the spot if the running game has none yet; null on a client
        public static FactionHQ Make()
        {
            if (Find() != null) return hq;
            var net = NetworkManagerNuclearOption.i;
            if (model == null || failed || net == null || !net.Server.Active || FactionRegistry.HQLookup.Count < 2) return null;
            try
            {
                Register();
                var made = Copy();
                net.ServerObjectManager.Spawn(made.Identity, NetKey);
                Plugin.Log.LogInfo("The Bloom joins as a side of its own, sides now: " + string.Join(", ", FactionRegistry.factions.Select(f => f.factionName)));
            }
            catch (Exception e) { failed = true; Plugin.Log.LogError("The Bloom side could not be made: " + e); }
            return Find();
        }

        // Throws a missile that belongs to the Bloom and to no unit in particular, so a hive rock can come down in a mission that has no Bloom yet. The game arms a missile without an owner at once.
        public static Missile Throw(GameObject missile, Vector3 at, Quaternion facing, Vector3 velocity)
        {
            var side = Make();
            if (side == null) return null;
            var made = UnityEngine.Object.Instantiate(missile, at, facing.normalized);
            made.GetComponent<Rigidbody>().linearVelocity = velocity;
            var m = made.GetComponent<Missile>();
            m.NetworkHQ = side;
            m.NetworkstartingVelocity = velocity;
            NetworkManagerNuclearOption.i.ServerObjectManager.Spawn(made);
            return m;
        }

        private static FactionHQ Copy()
        {
            hq = UnityEngine.Object.Instantiate(model);
            SceneManager.MoveGameObjectToScene(hq.gameObject, model.gameObject.scene);
            hq.name = "HQ The Bloom";
            FactionDress.Paint(Side);
            return hq;
        }

        internal static bool Needed(Mission m) => GameManager.gameState == GameState.Editor || Plugin.InGame && Named(m);
        internal static bool Named(Mission m) => m != null && m.factions != null && m.factions.Exists(f => f.factionName == Name);

        internal static void Check(Mission m) { if (Find() == null && Needed(m)) Make(); }

        // an untouched copy, taken before the game has used the original, waits switched off in the same scene
        internal static void Keep(FactionHQ stock)
        {
            if (copying || model != null || stock.faction == null || stock.faction.factionName != FactionHelper.Primeva) return;
            copying = true;
            try
            {
                Register();
                failed = false;
                var shelf = new GameObject("Bloom side");
                shelf.SetActive(false);
                SceneManager.MoveGameObjectToScene(shelf, stock.gameObject.scene);
                model = UnityEngine.Object.Instantiate(stock, shelf.transform);
                model.name = "HQ model";
                model.faction = Side;
                foreach (var id in model.GetComponentsInChildren<NetworkIdentity>(true)) { id.ClearSceneId(); spawned(id) = false; }
                bool whole = Inside(model.missionStatsTracker) && Inside(model.RearmMissionController);
                Plugin.Log.LogInfo("Bloom side: model taken from " + stock.name + " (" + string.Join(", ", model.GetComponentsInChildren<Component>(true).Select(c => c.GetType().Name)) + ")" + (whole ? "" : ", but it leans on objects outside itself"));
                if (!whole) failed = true;
            }
            catch (Exception e) { failed = true; Plugin.Log.LogError("Bloom side model: " + e); }
            finally { copying = false; }
        }

        private static bool Inside(Component c) => c != null && c.transform.IsChildOf(model.transform);

        // The game sends a side over the network by its place in the encyclopedia.
        internal static void Register()
        {
            if (Side == null)
            {
                Side = ScriptableObject.CreateInstance<Faction>();
                Side.hideFlags = HideFlags.HideAndDontSave;
                Side.name = Side.factionName = Side.factionExtendedName = Side.WorkshopTag = Name;
                Side.factionTag = "BLOOM";
                Side.LeaderboardOrder = 99;
                FactionDress.Paint(Side);
            }
            var book = Encyclopedia.i;
            if (book == null || book.factions.Contains(Side)) return;
            book.factions.Add(Side);
            if (book.IndexLookup == null || book.IndexLookup.Count == 0) return;
            ((INetworkDefinition)Side).LookupIndex = book.IndexLookup.Count;
            book.IndexLookup.Add(Side);
        }

        // on a player's own machine the server's third headquarters is made from the same copy
        internal static void Listen(ClientObjectManager client)
        {
            client.UnregisterSpawnHandler(NetKey);
            client.RegisterSpawnHandler(NetKey, _ => model == null ? null : Copy().Identity, gone => UnityEngine.Object.Destroy(gone.gameObject));
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "Awake")]
    internal static class SideModelPatch
    {
        private static void Postfix(FactionHQ __instance) => ThirdSide.Keep(__instance);
    }

    [HarmonyPatch(typeof(FactionHQ), "OnStartClient")]
    internal static class SideStartPatch
    {
        private static void Postfix() => ThirdSide.Check(MissionManager.CurrentMission);
    }

    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.SetMission))]
    internal static class SideMissionPatch
    {
        private static void Prefix(Mission mission) => ThirdSide.Check(mission);
    }

    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "RegisterPrefabs")]
    internal static class SideNetPatch
    {
        private static void Postfix(NetworkManagerNuclearOption __instance) => ThirdSide.Listen(__instance.ClientObjectManager);
    }

    [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
    internal static class SideIndexPatch
    {
        private static void Prefix(Encyclopedia __instance)
        {
            if (ThirdSide.Side != null && !__instance.factions.Contains(ThirdSide.Side)) __instance.factions.Add(ThirdSide.Side);
        }
    }

    // The scoreboard and the join screen have room for two sides, and nobody can join the Bloom.
    [HarmonyPatch(typeof(FactionRegistry), nameof(FactionRegistry.GetSortedHQs))]
    internal static class SideBoardPatch
    {
        private static void Postfix(ref FactionHQ[] __result) => __result = __result.Where(h => h.faction != ThirdSide.Side).ToArray();
    }

    [HarmonyPatch(typeof(Mission), nameof(Mission.EnsureFactionExists))]
    internal static class SideEntryPatch
    {
        private static void Prefix(Mission __instance, Faction faction, out bool __state) => __state = faction == ThirdSide.Side && faction != null && !ThirdSide.Named(__instance);
        private static void Postfix(bool __state, MissionFaction missionFaction) { if (__state) missionFaction.preventJoin = missionFaction.preventDonation = true; }
    }

    // A mission saved in the editor names the Bloom only if it uses it, so other missions stay as the game wrote them.
    [HarmonyPatch(typeof(NewtonsoftHelper), nameof(NewtonsoftHelper.ToJson))]
    internal static class SideSavePatch
    {
        private static void Postfix(object obj, bool prettyPrint, ref string __result)
        {
            if (!(obj is Mission m) || !ThirdSide.Named(m)) return;
            var entry = m.factions.First(f => f.factionName == ThirdSide.Name);
            string word = "\"" + ThirdSide.Name + "\"";
            int first = __result.IndexOf(word, StringComparison.Ordinal);
            if (first < 0 || __result.IndexOf(word, first + 1, StringComparison.Ordinal) >= 0 || entry.supplies != null && entry.supplies.Count > 0) return;
            int at = m.factions.IndexOf(entry);
            m.factions.RemoveAt(at);
            try { __result = NewtonsoftHelper.ToJson(m, prettyPrint); }
            finally { m.factions.Insert(at, entry); }
        }
    }

    [HarmonyPatch(typeof(FilterSet), "SetupFilter")]
    internal static class SideFilterPatch
    {
        private static void Prefix(string filterKey, List<string> options) { if (filterKey == "FilterFaction" && !options.Contains(ThirdSide.Name)) options.Add(ThirdSide.Name); }
    }

    // "Both" in the faction settings keeps meaning the two armies
    [HarmonyPatch(typeof(FactionSettingsTab), nameof(FactionSettingsTab.SelectFaction))]
    internal static class SideBothPatch
    {
        private static void Postfix(TMP_Dropdown ___factionSelect, MultiSelect<MissionFaction> ___selectedFactions, Mission ___mission)
        {
            if (___factionSelect.value == 0 && ThirdSide.Named(___mission)) ___selectedFactions.ReplaceTargets(___mission.factions.Where(f => f.factionName != ThirdSide.Name).ToList());
        }
    }
}
