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
using NuclearOption.MissionEditorScripts.ObjectiveGraph;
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
            yield return NodeCheck(editor);
            yield return SideCheck(editor, units);
            string name = "[BLOOM] Test - Editor Check";
            MissionSaveLoad.SaveMission(MissionManager.CurrentMission, ref name);
            // load the copy again and see that every setting is still there
            if (MissionSaveLoad.TryLoad(new MissionKey(name, MissionGroup.User), out var again, out var fault))
            {
                foreach (var b in again.buildings.Where(b => b.type.StartsWith("Bloom_") && b.factoryOptions != null && b.factoryOptions.productionType != "")) Logger.LogInfo("EDITOR saved " + b.UniqueName + ": " + b.factoryOptions.productionType);
                foreach (var o in again.outcomes.OfType<NuclearOption.SavedMission.Outcomes.ModifyFactorySavedOutcome>()) Logger.LogInfo("EDITOR saved outcome " + o.UniqueName + ": " + o.productionType.Value + ", override " + o.productionType.IsOverride + ", units " + o.UnitsToModify.Count);
                foreach (var o in again.objectives.OfType<NuclearOption.SavedMission.Objectives.FactionScoreSavedObjective>()) Logger.LogInfo("EDITOR saved objective " + o.UniqueName + ": " + o.score.ToString("R"));
            }
            else Logger.LogError("EDITOR cannot load the copy: " + fault);
            Logger.LogInfo("EDITOR finished");
        }

        // opens every faction list an author uses, and moves a tank to the Bloom's side and back
        private IEnumerator SideCheck(MissionEditor editor, List<SavedUnit> units)
        {
            Logger.LogInfo("EDITOR sides in the game: " + string.Join(", ", FactionRegistry.factions.Select(f => f.factionName)) + "; in the mission: " + string.Join(", ", MissionManager.CurrentMission.factions.Select(f => f.factionName)));
            var tank = units.OfType<SavedVehicle>().FirstOrDefault(u => !u.type.StartsWith("Bloom_"));
            if (tank != null)
            {
                ObjectiveEditorV2.FocusUnit(tank);
                yield return new WaitForSecondsRealtime(1.5f);
                var panel = editor.GetComponentInChildren<UnitPanel>();
                var list = panel == null ? null : AccessTools.Field(typeof(UnitPanel), "factionDropdown").GetValue(panel) as TMP_Dropdown;
                if (list == null) Logger.LogError("EDITOR no faction list on the unit panel");
                else
                {
                    Logger.LogInfo("EDITOR unit faction list: " + string.Join(", ", list.options.Select(o => o.text)));
                    int before = list.value, bloom = list.options.FindIndex(o => o.text == "The Bloom");
                    list.Show();
                    yield return Snap("factions_unit");
                    list.Hide();
                    if (bloom >= 0)
                    {
                        list.value = bloom;
                        yield return new WaitForSecondsRealtime(0.5f);
                        Logger.LogInfo("EDITOR tank now on " + tank.faction + ", headquarters " + (tank.Unit.NetworkHQ == null ? "none" : tank.Unit.NetworkHQ.faction.factionName));
                        yield return Snap("tank_on_bloom");
                        list.value = before;
                        yield return new WaitForSecondsRealtime(0.5f);
                        Logger.LogInfo("EDITOR tank back on " + tank.faction);
                    }
                }
                editor.Tabs.HideTab(true);
            }
            foreach (var button in editor.GetComponentsInChildren<HighlightButton>())
            {
                button.GetComponent<Button>().onClick.Invoke();
                yield return new WaitForSecondsRealtime(1f);
                foreach (var d in editor.GetComponentsInChildren<TMP_Dropdown>(true).Where(d => d.options.Any(o => o.text == "Boscali"))) Logger.LogInfo("EDITOR list on " + button.name + " / " + d.transform.parent.name + ": " + string.Join(", ", d.options.Select(o => o.text)));
                editor.Tabs.HideTab(true);
                yield return new WaitForSecondsRealtime(0.3f);
            }
            var plain = new Mission("plain");
            foreach (var f in FactionRegistry.factions) plain.EnsureFactionExists(f, out _);
            Logger.LogInfo("EDITOR a mission without Bloom saves the side: " + NewtonsoftHelper.ToJson(plain).Contains("\"The Bloom\"") + ", the entry is still there afterwards: " + plain.factions.Any(f => f.factionName == "The Bloom"));
        }

        // makes one node of each kind through the panels an author uses, then opens the node graph
        private IEnumerator NodeCheck(MissionEditor editor)
        {
            foreach (var button in editor.GetComponentsInChildren<HighlightButton>())
            {
                button.GetComponent<Button>().onClick.Invoke();
                yield return new WaitForSecondsRealtime(1f);
                var lists = editor.GetComponentInChildren<ObjectiveEditorV2>();
                if (lists != null)
                {
                    yield return Pick<ObjectiveType>(editor, lists, "ShowNewObjectivePanel", "Bloom Status");
                    lists.ShowOutcomeList();
                    yield return Pick<OutcomeType>(editor, lists, "ShowNewOutcomePanel", "Bloom Waves");
                    lists.ShowOutcomeList();
                    yield return Snap("outcomes");
                }
                var graph = editor.GetComponentInChildren<ObjectiveOutcomeGraph>();
                if (graph != null)
                {
                    yield return Snap("graph");
                    var menu = graph.GetComponentInChildren<NuclearOption.NodeGraph.GraphEditor>();
                    menu.OpenContextMenu(default, new Vector2(Screen.width * 0.4f, Screen.height * 0.8f));
                    foreach (var f in menu.ContextMenu.GetComponentsInChildren<TMP_InputField>()) f.text = "Bloom";
                    yield return Snap("graph_menu");
                }
                editor.Tabs.HideTab(true);
                yield return new WaitForSecondsRealtime(0.3f);
            }
        }

        private IEnumerator Pick<T>(MissionEditor editor, ObjectiveEditorV2 lists, string show, string label) where T : struct, Enum
        {
            AccessTools.Method(typeof(ObjectiveEditorV2), show).Invoke(lists, null);
            yield return new WaitForSecondsRealtime(0.6f);
            var panel = editor.GetComponentInChildren<NewPanelBase<T>>();
            var list = panel == null ? null : AccessTools.Field(typeof(NewPanelBase<T>), "typeDropdown").GetValue(panel) as TMP_Dropdown;
            int at = list == null ? -1 : list.options.FindIndex(o => o.text == label);
            Logger.LogInfo("EDITOR node " + label + ": panel " + (panel != null) + ", in the list at " + at);
            if (at < 0) yield break;
            list.value = at;
            yield return Snap("new_" + label.Replace(" ", ""));
            AccessTools.Method(typeof(NewPanelBase<T>), "Create").Invoke(panel, null);
            yield return Snap("edit_" + label.Replace(" ", ""));
        }
    }
}
