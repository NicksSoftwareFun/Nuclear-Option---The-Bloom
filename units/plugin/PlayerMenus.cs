using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using TMPro;

namespace TheBloom
{
    // The Bloom flyers are stock aircraft to the game, so it also offers them to players. These patches take them out of the menus where a
    // player picks, buys or donates an aircraft. The mission editor and the encyclopedia still list them.
    internal static class PlayerMenus
    {
        internal static bool Ours(UnitDefinition d) => d != null && d.jsonKey != null && d.jsonKey.StartsWith("Bloom_");
    }

    [HarmonyPatch(typeof(AircraftInventoryMenu), nameof(AircraftInventoryMenu.Initialize))]
    internal static class HangarMenuPatch
    {
        private static readonly AccessTools.FieldRef<AircraftInventoryMenu, List<AircraftSelectionButton>> buttons = AccessTools.FieldRefAccess<AircraftInventoryMenu, List<AircraftSelectionButton>>("listAircraftButtons");

        private static void Postfix(AircraftInventoryMenu __instance)
        {
            var all = buttons(__instance);
            for (int i = all.Count - 1; i >= 0; i--)
            {
                if (!PlayerMenus.Ours(all[i].definition)) continue;
                all[i].gameObject.SetActive(false);
                Object.Destroy(all[i].gameObject);
                all.RemoveAt(i);
            }
        }
    }

    [HarmonyPatch(typeof(ContributeToFaction), nameof(ContributeToFaction.RefreshAircraftList))]
    internal static class DonateMenuPatch
    {
        private static readonly AccessTools.FieldRef<ContributeToFaction, List<UnitDefinition>> units = AccessTools.FieldRefAccess<ContributeToFaction, List<UnitDefinition>>("sortedUnitList");
        private static readonly AccessTools.FieldRef<ContributeToFaction, TMP_Dropdown> box = AccessTools.FieldRefAccess<ContributeToFaction, TMP_Dropdown>("aircraftDropdown");

        private static void Postfix(ContributeToFaction __instance)
        {
            // the menu finds the aircraft by its place in the list, so both lists lose the same lines
            var list = units(__instance);
            var drop = box(__instance);
            if (list.Count != drop.options.Count) return;
            for (int i = list.Count - 1; i >= 0; i--)
                if (PlayerMenus.Ours(list[i])) { list.RemoveAt(i); drop.options.RemoveAt(i); }
            drop.value = 0;
            drop.RefreshShownValue();
        }
    }
}
