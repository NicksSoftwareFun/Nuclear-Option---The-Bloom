using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.Buttons;
using NuclearOption.MissionEditorScripts.MultiSelect;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;

namespace TheBloom
{
    // The missions are assets in the bundle. A mission that changed after the bundle was built also lies in the dll as text, and that text is used.
    // A mission that is only in the dll is added to the game's own mission list.
    [HarmonyPatch(typeof(MissionGroup.ResourceGroup), nameof(MissionGroup.ResourceGroup.TryGetJson))]
    internal static class MissionTextPatch
    {
        private const string Lead = "TheBloom.mission.", Mark = "[BLOOM]";
        private static readonly Dictionary<string, string> texts = new Dictionary<string, string>();
        private static List<string> names;

        internal static List<string> Names => names ?? (names = typeof(Plugin).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(Lead + Mark)).Select(n => n.Substring(Lead.Length)).OrderBy(n => n).ToList());

        private static void Postfix(MissionGroup.ResourceGroup __instance, MissionKey key, ref string json, ref bool __result)
        {
            if (key.Key == null || !key.Key.StartsWith(Mark) || (!__result && __instance != MissionGroup.BuiltIn)) return;
            if (!texts.TryGetValue(key.Key, out string text))
            {
                using (var file = typeof(Plugin).Assembly.GetManifestResourceStream(Lead + key.Key))
                    if (file != null) using (var read = new System.IO.StreamReader(file, Encoding.UTF8)) text = read.ReadToEnd();
                texts[key.Key] = text;
                if (text != null) Plugin.Log.LogInfo("Mission text from the dll: " + key.Key);
            }
            if (text != null) { json = text; __result = true; }
        }
    }

    [HarmonyPatch(typeof(MissionGroup.ResourceGroup), nameof(MissionGroup.ResourceGroup.GetMissions))]
    internal static class MissionListPatch
    {
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(MissionGroup.ResourceGroup __instance, ref IEnumerable<MissionKey> __result)
        {
            if (__result == null || __instance != MissionGroup.BuiltIn) return;
            var list = __result.ToList();
            int before = list.Count;
            foreach (var n in MissionTextPatch.Names) if (!list.Any(k => k.Key == n)) list.Add(new MissionKey(n, __instance));
            if (list.Count > before) __result = list;
        }
    }

    // What a mission author can set on a hive, a nest or a reef.
    // It is kept as text in the building's factory entry of the mission file. The game saves that entry for every building and reads it only for factories,
    // so a mission made with the mod still opens without it.
    internal class HiveSettings
    {
        internal const string Hive = "Bloom_Hive", Nest = "Bloom_Nest", Reef = "Bloom_Reef", Brood = "Bloom_ReefSpawner", Warren = "Bloom_Warren", Rookery = "Bloom_Rookery";
        private const string Mark = "bloom:";

        internal class Row { public string key, label; public int min, max, step, start; }

        private static readonly Row[] HiveRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "wave", label = "Wave size", min = 0, max = 40, step = 1, start = 12 },
            new Row { key = "first", label = "First wave (s)", min = 0, max = 900, step = 5, start = 10 },
            new Row { key = "every", label = "Next waves (s)", min = 0, max = 900, step = 10, start = 150 },
            new Row { key = "alive", label = "Most alive", min = 5, max = 100, step = 5, start = 30 },
            new Row { key = "mix", label = "Animals", min = 0, max = 2, step = 1, start = 1 },
        };
        private static readonly Row[] NestRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "wave", label = "Wave size", min = 0, max = 20, step = 1, start = 5 },
            new Row { key = "first", label = "First wave (s)", min = 0, max = 900, step = 5, start = 20 },
            new Row { key = "every", label = "Next waves (s)", min = 0, max = 900, step = 10, start = 90 },
            new Row { key = "alive", label = "Most alive", min = 5, max = 60, step = 5, start = 15 },
            new Row { key = "mix", label = "Animals", min = 0, max = 2, step = 1, start = 0 },
        };
        private static readonly Row[] ReefRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "throw", label = "First throw (s)", min = 0, max = 1800, step = 5, start = 25 },
            new Row { key = "again", label = "Next throws (s)", min = 40, max = 1800, step = 10, start = 100 },
            new Row { key = "count", label = "Hives thrown", min = 0, max = 20, step = 1, start = 3 },
            new Row { key = "wave", label = "Hive wave size", min = 0, max = 40, step = 1, start = 13 },
            new Row { key = "every", label = "Hive waves (s)", min = 0, max = 900, step = 10, start = 0 },
            new Row { key = "alive", label = "Most alive", min = 5, max = 100, step = 5, start = 30 },
            new Row { key = "mix", label = "Animals", min = 0, max = 2, step = 1, start = 1 },
        };
        private static readonly Row[] BroodRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "wave", label = "Swimmers per wave", min = 0, max = 8, step = 1, start = 2 },
            new Row { key = "first", label = "First wave (s)", min = 0, max = 900, step = 5, start = 20 },
            new Row { key = "every", label = "Next waves (s)", min = 0, max = 900, step = 10, start = 180 },
            new Row { key = "alive", label = "Most alive", min = 1, max = 16, step = 1, start = 6 },
            new Row { key = "mix", label = "Animals", min = 0, max = 1, step = 1, start = 0 },
        };
        private static readonly Row[] WarrenRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "wave", label = "Wave size", min = 0, max = 40, step = 1, start = 15 },
            new Row { key = "first", label = "First wave (s)", min = 0, max = 900, step = 5, start = 15 },
            new Row { key = "every", label = "Next waves (s)", min = 0, max = 900, step = 10, start = 120 },
            new Row { key = "alive", label = "Most alive", min = 5, max = 100, step = 5, start = 40 },
            new Row { key = "mix", label = "Animals", min = 0, max = 2, step = 1, start = 1 },
        };
        private static readonly Row[] RookeryRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "wave", label = "Flyers per wave", min = 0, max = 8, step = 1, start = 3 },
            new Row { key = "first", label = "First wave (s)", min = 0, max = 900, step = 5, start = 20 },
            new Row { key = "every", label = "Next waves (s)", min = 0, max = 900, step = 10, start = 180 },
            new Row { key = "alive", label = "Most alive", min = 1, max = 16, step = 1, start = 6 },
            new Row { key = "mix", label = "Animals", min = 0, max = 1, step = 1, start = 1 },
        };
        private static readonly Row[] MortarRows =
        {
            new Row { key = "hold", label = "Begins", min = 0, max = 1, step = 1, start = 0 },
            new Row { key = "first", label = "First salvo (s)", min = 0, max = 900, step = 5, start = 15 },
            new Row { key = "every", label = "Next salvos (s)", min = 10, max = 900, step = 5, start = 40 },
            new Row { key = "shots", label = "Globs per salvo", min = 1, max = 12, step = 1, start = 5 },
            new Row { key = "range", label = "Range (km)", min = 1, max = 8, step = 1, start = 8 },
        };
        internal static readonly List<string> Begins = new List<string> { "With the mission", "When a Bloom Waves node says so" };
        internal static readonly List<string> AirMixes = new List<string> { "Quillbacks only", "With Great Skates" };
        internal static readonly List<string> SeaMixes = new List<string> { "Snapjaws only", "With Brine Tyrants" };
        internal static readonly List<string> Mixes = new List<string> { "Skitters only", "Mixed", "Heavy" };

        internal static Row[] Rows(string type) => type == Hive ? HiveRows : type == Nest ? NestRows : type == Reef ? ReefRows : type == Brood ? BroodRows : type == Warren ? WarrenRows : type == Rookery ? RookeryRows : type == Mortar.Key ? MortarRows : null;

        private readonly Row[] rows;
        private readonly List<string> others = new List<string>();
        private readonly Dictionary<string, int> set = new Dictionary<string, int>();

        private HiveSettings(Row[] r) { rows = r; foreach (var x in r) set[x.key] = x.start; }

        internal int this[string key] { get => set.TryGetValue(key, out int v) ? v : 0; set => set[key] = value; }

        internal static HiveSettings Default(string type) => new HiveSettings(Rows(type));

        // null when the author never set anything, as in a mission made before these settings existed
        internal static HiveSettings Read(SavedBuilding b)
        {
            var r = b == null ? null : Rows(b.type);
            string text = b?.factoryOptions?.productionType;
            if (r == null || text == null || !text.StartsWith(Mark)) return null;
            var s = new HiveSettings(r);
            foreach (var part in text.Substring(Mark.Length).Split(','))
            {
                int eq = part.IndexOf('=');
                if (eq < 1) continue;
                // settings that another part of the mod reads stay in the text as they are
                if (!r.Any(x => x.key == part.Substring(0, eq))) { s.others.Add(part); continue; }
                if (!int.TryParse(part.Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
                var row = r.FirstOrDefault(x => x.key == part.Substring(0, eq));
                if (row != null) s.set[row.key] = Mathf.Clamp(v, row.min, row.max);
            }
            return s;
        }

        internal void Write(SavedBuilding b)
        {
            var t = new StringBuilder(Mark);
            for (int i = 0; i < rows.Length; i++) t.Append(i > 0 ? "," : "").Append(rows[i].key).Append('=').Append(set[rows[i].key].ToString(CultureInfo.InvariantCulture));
            foreach (var o in others) t.Append(',').Append(o);
            if (b.factoryOptions == null) b.factoryOptions = new SavedBuilding.FactoryOptions();
            b.factoryOptions.productionType = t.ToString();
        }
    }

    // a hive, nest or reef placed in the editor starts with the default settings written down
    [HarmonyPatch(typeof(MissionEditor), nameof(MissionEditor.RegisterNewUnit))]
    internal static class NewHivePatch
    {
        private static void Postfix(SavedUnit __result)
        {
            if (__result is SavedBuilding b && HiveSettings.Rows(b.type) != null && HiveSettings.Read(b) == null) HiveSettings.Default(b.type).Write(b);
            FactionDress.Refresh();
        }
    }

    // Copy and paste, and duplicating with shift, copy the settings too.
    [HarmonyPatch(typeof(UnitCopyPaste), nameof(UnitCopyPaste.CopyPaste))]
    internal static class CopyHivePatch
    {
        private static void Postfix(SavedUnit copyFrom, SavedUnit pasteTo)
        {
            if (copyFrom is SavedBuilding a && pasteTo is SavedBuilding b && a.type == b.type) HiveSettings.Read(a)?.Write(b);
        }
    }

    // The settings rows in the panel of a selected hive, nest or reef.
    [HarmonyPatch(typeof(BuildingOptions), nameof(BuildingOptions.OnTargetsChanged))]
    internal static class HivePanelPatch
    {
        private static UIPrefabs parts;

        private static void Postfix(BuildingOptions __instance, MultiSelect<SavedUnit> ___targets, UnitPanel ___unitMenu, GameObject ___factoryOptionsPanel)
        {
            try { Draw(__instance, ___targets, ___unitMenu, ___factoryOptionsPanel); }
            catch (Exception e) { Plugin.Log.LogError("Bloom settings panel: " + e); }
        }

        private static void Draw(BuildingOptions options, MultiSelect<SavedUnit> targets, UnitPanel menu, GameObject model)
        {
            var old = options.transform.Find("BloomPanel");
            if (old != null) { old.gameObject.SetActive(false); old.name = "gone"; UnityEngine.Object.Destroy(old.gameObject); }
            var picked = targets.Targets.OfType<SavedBuilding>().ToList();
            if (picked.Count == 0 || picked.Count != targets.Targets.Count) return;
            string type = picked[0].type;
            var rows = HiveSettings.Rows(type);
            if (rows == null || picked.Any(p => p.type != type)) return;
            if (parts == null) parts = Resources.FindObjectsOfTypeAll<UIPrefabs>().FirstOrDefault();
            if (parts == null) { Plugin.Log.LogWarning("no editor field prefabs found"); return; }

            var panel = UnityEngine.Object.Instantiate(model, options.transform);
            panel.name = "BloomPanel";
            for (int i = panel.transform.childCount - 1; i > 0; i--) UnityEngine.Object.DestroyImmediate(panel.transform.GetChild(i).gameObject);
            panel.transform.GetChild(0).GetComponent<TextMeshProUGUI>().text = type == HiveSettings.Reef ? "Reef: thrown hives" : type == HiveSettings.Brood ? "Reef: swimmers" : type == HiveSettings.Rookery ? "Rookery: flyers" : type == Mortar.Key ? "Artillery" : "Bloom waves";
            panel.SetActive(true);

            var now = HiveSettings.Read(picked[0]) ?? HiveSettings.Default(type);
            foreach (var row in rows)
            {
                string key = row.key;
                Action<int> store = v =>
                {
                    foreach (var b in picked)
                    {
                        menu.CheckOverride(b);
                        var s = HiveSettings.Read(b) ?? HiveSettings.Default(type);
                        s[key] = v;
                        s.Write(b);
                    }
                };
                if (key == "hold")
                {
                    var h = UnityEngine.Object.Instantiate(parts.Dropdown, panel.transform);
                    h.Setup(row.label, HiveSettings.Begins, now[key], store);
                    Widen(h);
                    continue;
                }
                if (key == "mix")
                {
                    var d = UnityEngine.Object.Instantiate(parts.Dropdown, panel.transform);
                    d.Setup(row.label, type == HiveSettings.Brood ? HiveSettings.SeaMixes : type == HiveSettings.Rookery ? HiveSettings.AirMixes : HiveSettings.Mixes, now[key], store);
                    Widen(d);
                    continue;
                }
                var f = UnityEngine.Object.Instantiate(parts.FloatFieldPrefab, panel.transform);
                var w = ValueWrapper.FromCallback<ValueWrapperFloat, float>(panel, now[key], v => store(Mathf.RoundToInt(v)));
                f.Setup(row.label, w, new FloatDataField.DataSettings { Slider = new FloatDataField.FloatSlider(row.min, row.max), WholeNumber = true, Steps = row.step });
                Widen(f);
            }
        }

        private static void Widen(DataField f)
        {
            if (f.LabelLayout != null) f.LabelLayout.minWidth = 150f;
        }
    }

    // While a mission holds Bloom on one of the two stock sides, that side is shown as The Bloom, with its own colour, tag and emblem. The game still finds that side under its own name.
    internal static class FactionDress
    {
        internal const string Name = "The Bloom";
        private const string DefaultSide = "Primeva";
        private static readonly Color Amber = new Color(1f, 0.45f, 0.08f), Bright = new Color(1f, 0.72f, 0.4f);

        private class Look { public string tag, full; public Sprite header, gray, logo; public Color color, selected; }

        private static readonly Dictionary<Faction, Look> stock = new Dictionary<Faction, Look>();
        private static Sprite logo, gray;
        private static Mission seen;
        private static float next;

        internal static Faction Worn { get; private set; }
        internal static string Side => Worn != null ? Worn.factionName : ThirdSide.Find() != null ? ThirdSide.Name : DefaultSide;

        internal static void Tick()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 2f;
            var m = MissionManager.CurrentMission;
            ThirdSide.Check(m);
            if (!ReferenceEquals(m, seen) || GameManager.gameState == GameState.Editor) Refresh();
        }

        internal static void Refresh()
        {
            var m = MissionManager.CurrentMission;
            var all = GameAssets.i != null ? GameAssets.i.defaultFactions : null;
            if (all == null) return;
            seen = m;
            Faction side = null;
            int most = 0;
            if (m != null)
                foreach (var f in all)
                {
                    int n = Count(m, f.factionName);
                    if (n > most) { most = n; side = f; }
                }
            if (side == Worn) return;
            if (Worn != null) Undress(Worn);
            Worn = side;
            if (side != null) Dress(side);
        }

        private static bool Ours(string type) => type != null && type.StartsWith("Bloom_");

        internal static bool Holds(Mission m) => m != null && m.factions != null && m.factions.Exists(f => Count(m, f.factionName) > 0);

        private static int Count(Mission m, string side)
        {
            int n = 0;
            foreach (var u in m.vehicles) if (u.faction == side && Ours(u.type)) n++;
            foreach (var u in m.buildings) if (u.faction == side && Ours(u.type)) n++;
            foreach (var u in m.ships) if (u.faction == side && Ours(u.type)) n++;
            foreach (var u in m.aircraft) if (u.faction == side && Ours(u.type)) n++;
            foreach (var f in m.factions) if (f.factionName == side && f.supplies != null) foreach (var s in f.supplies) if (Ours(s.UnitType)) n++;
            return n;
        }

        private static void Dress(Faction f)
        {
            if (!stock.ContainsKey(f)) stock[f] = new Look { tag = f.factionTag, full = f.factionExtendedName, header = f.factionHeaderSprite, gray = f.factionGrayscaleLogo, logo = f.factionColorLogo, color = f.color, selected = f.selectedColor };
            Paint(f);
            Plugin.Log.LogInfo("The Bloom takes the place of " + f.factionName);
        }

        internal static void Paint(Faction f)
        {
            if (logo == null && Encyclopedia.i != null && Encyclopedia.i.TryGetPrefab("Bloom_Skitter", out var kit))
            {
                logo = kit.transform.Find("emblem")?.GetComponent<SpriteRenderer>()?.sprite;
                gray = kit.transform.Find("emblemGray")?.GetComponent<SpriteRenderer>()?.sprite;
            }
            f.factionTag = "BLOOM";
            f.factionExtendedName = Name;
            f.color = Amber;
            f.selectedColor = Bright;
            if (logo != null) { f.factionColorLogo = logo; f.factionHeaderSprite = logo; }
            if (gray != null) f.factionGrayscaleLogo = gray;
        }

        private static void Undress(Faction f)
        {
            if (f == null || !stock.TryGetValue(f, out var s)) return;
            f.factionTag = s.tag; f.factionExtendedName = s.full; f.factionHeaderSprite = s.header; f.factionGrayscaleLogo = s.gray; f.factionColorLogo = s.logo; f.color = s.color; f.selectedColor = s.selected;
        }

        internal static string Label(string side) => Worn != null && side == Worn.factionName ? Name + " (" + side + ")" : side;

        internal static void Relabel(TMP_Dropdown d)
        {
            if (d == null || Worn == null) return;
            foreach (var o in d.options) if (o.text == Worn.factionName) o.text = Label(o.text);
            d.RefreshShownValue();
        }
    }

    // Nobody can join the Bloom, whatever the mission file says about the side it is on.
    [HarmonyPatch(typeof(FactionHQ), "OnMissionLoad")]
    internal static class ClosedSidePatch
    {
        private static void Prefix() => FactionDress.Refresh();
        private static void Postfix(FactionHQ __instance)
        {
            if (!Closed(__instance)) return;
            __instance.NetworkpreventJoin = __instance.NetworkpreventDonation = true;
            Plugin.Log.LogInfo("Closed to players: " + __instance.faction.factionExtendedName);
        }

        internal static bool Closed(FactionHQ hq) => Plugin.InGame && hq.faction != null && (hq.faction == FactionDress.Worn || hq.faction.factionName == ThirdSide.Name);
    }

    // a mission event cannot open it either
    [HarmonyPatch(typeof(FactionHQ), nameof(FactionHQ.NetworkpreventJoin), MethodType.Setter)]
    internal static class ClosedSideSetPatch
    {
        private static void Prefix(FactionHQ __instance, ref bool value) { if (ClosedSidePatch.Closed(__instance)) value = true; }
    }

    [HarmonyPatch(typeof(FactionHelper), nameof(FactionHelper.ToUIString), typeof(string))]
    internal static class NameTextPatch
    {
        private static void Postfix(string factionName, ref string __result)
        {
            if (FactionDress.Worn != null && factionName == FactionDress.Worn.factionName) __result = __result.Replace(factionName, FactionDress.Name);
        }
    }

    [HarmonyPatch(typeof(FactionHelper), nameof(FactionHelper.ToUIString), typeof(FactionHQ))]
    internal static class NameHqPatch
    {
        private static void Postfix(FactionHQ hq, ref string __result)
        {
            if (FactionDress.Worn != null && hq != null && hq.faction == FactionDress.Worn) __result = __result.Replace(hq.faction.factionName, FactionDress.Name);
        }
    }

    [HarmonyPatch(typeof(InfoPanel_Faction), nameof(InfoPanel_Faction.Initialize))]
    internal static class PanelNamePatch
    {
        private static void Postfix(InfoPanel_Faction __instance, TextMeshProUGUI ___factionName)
        {
            if (FactionDress.Worn != null && __instance.factionHQ != null && __instance.factionHQ.faction == FactionDress.Worn && ___factionName != null) ___factionName.text = "THE BLOOM";
        }
    }

    // picking a Bloom unit in the editor picks the Bloom side with it, and picking a stock unit afterwards goes back to the side used before
    [HarmonyPatch(typeof(NewUnitPanel), "SpawnUnit")]
    internal static class SidePatch
    {
        private static string before;
        private static bool on;

        private static void Prefix(UnitDefinition unitDefinition, TMP_Dropdown ___factionDropdown, List<string> ___factionOptions)
        {
            var ed = SceneSingleton<MissionEditor>.i;
            if (ed == null || unitDefinition == null || ___factionOptions == null) return;
            bool ours = unitDefinition.jsonKey != null && unitDefinition.jsonKey.StartsWith("Bloom_");
            if (ours == on) return;
            on = ours;
            if (ours) before = ed.stickyFaction;
            string side = ours ? FactionDress.Side : before;
            int i = side == null ? 0 : Mathf.Max(0, ___factionOptions.IndexOf(side));
            if (i >= ___factionOptions.Count) return;
            ed.stickyFaction = ___factionOptions[i];
            ___factionDropdown.SetValueWithoutNotify(i);
            ___factionDropdown.RefreshShownValue();
        }
    }

    [HarmonyPatch(typeof(NewUnitPanel), "Awake")]
    internal static class SideLabelPatch
    {
        private static void Postfix(TMP_Dropdown ___factionDropdown) => FactionDress.Relabel(___factionDropdown);
    }

    [HarmonyPatch(typeof(UnitPanel), nameof(UnitPanel.Start))]
    internal static class SideLabelPatch2
    {
        private static void Postfix(TMP_Dropdown ___factionDropdown) => FactionDress.Relabel(___factionDropdown);
    }
}
