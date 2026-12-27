using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using HarmonyLib;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. Start the game with -bloommenus: joins the Bloom's opponents, opens the aircraft select screen, logs what it offers and takes a picture.
    [BepInPlugin("nick.nuclearoption.bloommenushots", "The Bloom Menu Shots TEST BUILD", "0.1.0")]
    public class MenuShots : BaseUnityPlugin
    {
        private const string Out = "X:/Nuclear Option Mods/TheBloom/captures/run/";

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloommenus")) { enabled = false; return; }
            Application.runInBackground = true;
            Directory.CreateDirectory(Out);
            StartCoroutine(Look());
        }

        private IEnumerator Look()
        {
            while (!MissionManager.IsRunning || SceneSingleton<GameplayUI>.i == null || !GameManager.GetLocalPlayer<Player>(out _)) yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForSecondsRealtime(20f);
            GameManager.GetLocalPlayer<Player>(out var me);
            var bases = FindObjectsByType<Airbase>(FindObjectsSortMode.None).Where(b => b.CurrentHQ != null && b.GetAvailableAircraft().Any()).ToList();
            Logger.LogInfo("MENUS player side " + (me.HQ == null ? "none" : me.HQ.faction.factionName) + ", airbases " + string.Join(", ", bases.Select(b => b.SavedAirbase.DisplayName + " " + b.CurrentHQ.faction.factionName)));
            var home = bases.FirstOrDefault(b => me.HQ == null || b.CurrentHQ == me.HQ);
            if (home == null) { Logger.LogError("MENUS no airbase"); yield break; }
            if (me.HQ == null) { me.SetFaction(home.CurrentHQ); yield return new WaitForSecondsRealtime(3f); }
            var ui = SceneSingleton<GameplayUI>.i;
            ui.SelectAirbase(home);
            ui.SelectAircraft();
            yield return new WaitForSecondsRealtime(2f);
            var menu = FindFirstObjectByType<AircraftInventoryMenu>(FindObjectsInactive.Include);
            if (menu == null) { Logger.LogError("MENUS the aircraft screen did not open"); yield break; }
            var row = AccessTools.Field(typeof(AircraftInventoryMenu), "buttonsContainer").GetValue(menu) as Component;
            if (row != null && !row.gameObject.activeSelf) menu.ToggleAircraftButtons();
            var list = AccessTools.Field(typeof(AircraftInventoryMenu), "listAircraftButtons").GetValue(menu) as List<AircraftSelectionButton>;
            Logger.LogInfo("MENUS offered: " + string.Join(", ", list.Select(b => b.definition.jsonKey)));
            Logger.LogInfo("MENUS known to the game: " + string.Join(", ", Encyclopedia.i.aircraft.Select(a => a.jsonKey)));
            yield return new WaitForSecondsRealtime(1.5f);
            ScreenCapture.CaptureScreenshot(Out + "aircraft_select.png");
            yield return new WaitForSecondsRealtime(1f);
            var give = Resources.FindObjectsOfTypeAll<ContributeToFaction>().FirstOrDefault(c => c.gameObject.scene.IsValid());
            if (give == null) Logger.LogInfo("MENUS no donate menu in the scene");
            else
            {
                give.RefreshAircraftList();
                var box = AccessTools.Field(typeof(ContributeToFaction), "aircraftDropdown").GetValue(give) as TMP_Dropdown;
                Logger.LogInfo("MENUS donate list: " + string.Join(", ", box.options.Select(o => o.text)));
            }
            Logger.LogInfo("MENUS done");
        }
    }
}
