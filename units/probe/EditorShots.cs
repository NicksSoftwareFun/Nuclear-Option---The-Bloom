using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.Buttons;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BloomProbe
{
    // Test tool only. Start the game with -bloomeditor "mission name": walks through the mission editor, takes pictures of every place where Bloom shows, changes a hive setting and saves a copy.
    [BepInPlugin("nick.nuclearoption.bloomeditorshots", "The Bloom Editor Shots TEST BUILD", "0.1.0")]
    public class EditorShots : BaseUnityPlugin
    {
        private const string Out = "X:/Nuclear Option Mods/TheBloom/captures/run/";

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloomeditor")) { enabled = false; return; }
            Application.runInBackground = true;
            Directory.CreateDirectory(Out);
            StartCoroutine(Walk());
        }

        private IEnumerator Snap(string name)
        {
            yield return new WaitForSecondsRealtime(0.8f);
            ScreenCapture.CaptureScreenshot(Out + "editor_" + name + ".png");
            yield return new WaitForSecondsRealtime(0.4f);
        }

        private IEnumerator Walk()
        {
            // the menu has to be up and the mod's units registered before a mission can be opened
            while (GameManager.gameState != GameState.Menu || MainMenu.State != MainMenu.LoadingState.Loaded || Encyclopedia.i == null || !Encyclopedia.i.vehicles.Any(v => v.jsonKey == "Bloom_Skitter")) yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForSecondsRealtime(12f);
            var args = Environment.GetCommandLineArgs();
            string wanted = args[Array.IndexOf(args, "-bloomeditor") + 1];
            if (!MissionSaveLoad.TryLoad(new MissionKey(wanted, MissionGroup.User), out var opened, out var error)) { Logger.LogError("EDITOR cannot load " + wanted + ": " + error); yield break; }
            Logger.LogInfo("EDITOR opening " + wanted);
            MissionEditor.LoadEditor(opened).Forget();
            while (SceneSingleton<MissionEditor>.i == null) yield return new WaitForSecondsRealtime(1f);
            yield return new WaitForSecondsRealtime(8f);
            var editor = SceneSingleton<MissionEditor>.i;
            Logger.LogInfo("EDITOR open");
            var units = new List<SavedUnit>();
            MissionManager.GetAllSavedUnitsNonAlloc(units, false);
            Logger.LogInfo("EDITOR units: " + string.Join(", ", units.GroupBy(u => u.type + " " + u.faction).Select(g => g.Key + " x" + g.Count())));
            yield return Snap("start");
            foreach (var type in new[] { "Bloom_Hive", "Bloom_Nest", "Bloom_Reef", "Bloom_ReefSpawner", "Bloom_Skitter", "Bloom_GreatSkate" })
            {
                var s = units.FirstOrDefault(u => u.type == type);
                if (s == null || s.Unit == null) { Logger.LogInfo("EDITOR no " + type); continue; }
                ObjectiveEditorV2.FocusUnit(s);
                yield return new WaitForSecondsRealtime(1.5f);
                yield return Snap("selected_" + type);
                if (type == "Bloom_Hive")
                {
                    var panel = GameObject.Find("BloomPanel");
                    var slider = panel == null ? null : panel.GetComponentInChildren<Slider>();
                    Logger.LogInfo("EDITOR hive before " + ((SavedBuilding)s).factoryOptions?.productionType + ", panel " + (panel != null) + ", slider " + (slider != null));
                    if (slider != null) { slider.value = slider.maxValue; yield return Snap("changed_" + type); }
                    Logger.LogInfo("EDITOR hive after " + ((SavedBuilding)s).factoryOptions?.productionType);
                }
                editor.Tabs.HideTab(true);
                yield return new WaitForSecondsRealtime(0.3f);
            }
            foreach (var button in editor.GetComponentsInChildren<HighlightButton>())
            {
                button.GetComponent<Button>().onClick.Invoke();
                yield return new WaitForSecondsRealtime(1f);
                var panel = editor.GetComponentInChildren<NewUnitPanel>();
                if (panel == null) { yield return Snap("tab_" + button.name.Replace(" ", "")); editor.Tabs.HideTab(true); yield return new WaitForSecondsRealtime(0.3f); continue; }
                foreach (var tab in panel.GetTabButtons())
                {
                    if (tab.name.IndexOf("airbase", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    tab.onClick.Invoke();
                    yield return new WaitForSecondsRealtime(0.4f);
                    var list = AccessTools.FieldRefAccess<NewUnitPanel, TMP_Dropdown>(panel, "typeDropdown");
                    var names = list.options.Select((o, i) => (o.text, i)).Where(o => o.text.StartsWith("Bloom")).ToList();
                    Logger.LogInfo($"EDITOR list {tab.name}: {string.Join(", ", names.Select(n => n.text))}");
                    if (names.Count == 0) continue;
                    foreach (var n in names) { list.value = n.i; yield return new WaitForSecondsRealtime(0.25f); }
                    list.value = names[0].i;
                    list.Show();
                    yield return Snap("list_" + tab.name.Replace(" ", ""));
                    list.Hide();
                    yield return new WaitForSecondsRealtime(0.3f);
                }
                panel.CancelPlace();
                editor.Tabs.HideTab(true);
                yield return new WaitForSecondsRealtime(0.3f);
            }
            var hive = units.FirstOrDefault(u => u.type == "Bloom_Hive");
            if (hive != null)
            {
                var copy = editor.DuplicateUnit(hive, new Vector3(120f, 0f, 0f));
                MissionManager.GetAllSavedUnitsNonAlloc(units, false);
                var saved = units.FirstOrDefault(u => u.Unit == copy) as SavedBuilding;
                Logger.LogInfo("EDITOR duplicate hive " + saved?.factoryOptions?.productionType);
            }
            string name = "TEST - Bloom Editor Check";
            MissionSaveLoad.SaveMission(MissionManager.CurrentMission, ref name);
            Logger.LogInfo("EDITOR finished");
        }
    }
}
