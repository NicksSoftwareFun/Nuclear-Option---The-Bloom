using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using NuclearOption.MissionEditorScripts.ObjectiveGraph;
using NuclearOption.NodeGraph;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.Objectives;
using NuclearOption.SavedMission.Outcomes;
using TMPro;
using UnityEngine;

namespace TheBloom
{
    // Two extra nodes for the mission editor, "Bloom Waves" (an outcome) and "Bloom Status" (an objective).
    //
    // The mission file knows neither of them. A Bloom Waves outcome is saved as a stock Modify Factory outcome with its override switched off and the orders
    // as text in the unused production type. A Bloom Status objective is saved as a stock Faction Score objective with a score nobody can reach, and the
    // question is written into that number. A game without the mod loads both, the outcome changes nothing and the objective never completes.
    internal static class Nodes
    {
        internal const string OutcomeLabel = "Bloom Waves", ObjectiveLabel = "Bloom Status", Mark = "bloom:";
        internal static readonly Color Amber = new Color(1f, 0.55f, 0.12f);

        // set while the editor makes one of our nodes, so that the stock node made next carries our mark
        internal static bool MakeOutcome, MakeObjective;

        internal static bool Ours(SavedOutcome o) => o is ModifyFactorySavedOutcome f && Ours(f.productionType.Value);
        internal static bool Ours(string text) => text != null && text.StartsWith(Mark);
        internal static bool Ours(SavedObjective o) => o is FactionScoreSavedObjective f && Question.Is(f.score);

        internal static void Guard(string what, Action act)
        {
            try { act(); }
            catch (Exception e) { Plugin.Log.LogError("Bloom node, " + what + ": " + e); }
        }
    }

    // the orders in a Bloom Waves outcome
    internal class Orders
    {
        internal static readonly string[] Verbs = { "start", "stop", "now", "set" };
        internal static readonly List<string> VerbLabels = new List<string> { "Start waves", "Stop waves", "Send one wave now", "Change settings only" };

        internal class Entry { public string key, label; public int min, max, step, start; }

        internal static readonly Entry[] Entries =
        {
            new Entry { key = "wave", label = "Large animals per wave", min = 0, max = 40, step = 1, start = 12 },
            new Entry { key = "every", label = "Time between waves (s)", min = 0, max = 900, step = 10, start = 150 },
            new Entry { key = "alive", label = "Most large animals alive", min = 1, max = 100, step = 1, start = 30 },
            new Entry { key = "swarm", label = "Swarm creatures per wave", min = 0, max = 4000, step = 50, start = 400 },
            new Entry { key = "swarmrest", label = "Pause between swarms (s)", min = 0, max = 900, step = 5, start = 40 },
        };

        internal string Verb = "start";
        internal readonly Dictionary<string, int> Set = new Dictionary<string, int>();
        internal readonly List<KeyValuePair<string, string>> More = new List<KeyValuePair<string, string>>(); // written by hand in the mission file, for the swarm

        internal static Orders Read(string text)
        {
            var o = new Orders();
            if (!Nodes.Ours(text)) return o;
            foreach (var part in text.Substring(Nodes.Mark.Length).Split(','))
            {
                int eq = part.IndexOf('=');
                if (eq < 1) continue;
                string key = part.Substring(0, eq), value = part.Substring(eq + 1);
                if (key == "do") { if (Array.IndexOf(Verbs, value) >= 0) o.Verb = value; continue; }
                var e = Array.Find(Entries, x => x.key == key);
                if (e != null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) o.Set[key] = Mathf.Clamp(v, e.min, e.max);
                else if (key.StartsWith("swarm")) o.More.Add(new KeyValuePair<string, string>(key, value));
            }
            return o;
        }

        public override string ToString()
        {
            string t = Nodes.Mark + "do=" + Verb;
            foreach (var e in Entries) if (Set.TryGetValue(e.key, out int v)) t += "," + e.key + "=" + v.ToString(CultureInfo.InvariantCulture);
            foreach (var p in More) if (!Set.ContainsKey(p.Key)) t += "," + p.Key + "=" + p.Value;
            return t;
        }
    }

    // The question of a Bloom Status objective, packed into a float without rounding: 8388608 + kind * 131072 + number, times 2^60.
    internal static class Question
    {
        internal static readonly List<string> Kinds = new List<string> { "Wave has started", "Wave is beaten", "All waves are beaten", "Bloom killed", "Bloom left alive, or fewer" };
        private const double Unit = 1152921504606846976.0;
        private const int Base = 8388608, Room = 131072;

        internal static bool Is(float score) => score >= Base * Unit && score < 2 * Base * Unit;
        internal static float Pack(int kind, int number) => (float)((Base + Mathf.Clamp(kind, 0, Kinds.Count - 1) * Room + Mathf.Clamp(number, 0, Room - 1)) * Unit);

        internal static void Unpack(float score, out int kind, out int number)
        {
            int m = (int)(score / Unit) - Base;
            kind = Mathf.Clamp(m / Room, 0, Kinds.Count - 1);
            number = m % Room;
        }
    }

    // What a mission has told one building to do. Hives, reefs and artillery read their settings through it.
    internal class WaveSwitch : MonoBehaviour
    {
        private static readonly List<WaveSwitch> all = new List<WaveSwitch>();
        private readonly Dictionary<string, int> changed = new Dictionary<string, int>();

        internal bool On = true;
        internal int Extra; // waves asked for with "send one wave now"
        internal int Sent;
        internal bool Finished; // nothing more comes on its own
        internal readonly List<KeyValuePair<int, Unit>> Animals = new List<KeyValuePair<int, Unit>>(); // wave number and animal

        internal static IEnumerable<WaveSwitch> All { get { all.RemoveAll(w => w == null); return all; } }

        internal static WaveSwitch Of(Component building)
        {
            if (!building.TryGetComponent<WaveSwitch>(out var w)) w = building.gameObject.AddComponent<WaveSwitch>();
            return w;
        }

        private void Awake() => all.Add(this);
        private void OnDestroy() => all.Remove(this);

        internal int Get(HiveSettings s, string key) => changed.TryGetValue(key, out int v) ? v : s[key];

        internal void Obey(Orders o)
        {
            foreach (var p in o.Set) changed[p.Key] = p.Value;
            if (o.Verb == "start") { On = true; if (Finished) Extra++; } // a hive that was done sends one more
            else if (o.Verb == "stop") { On = false; Extra = 0; }
            else if (o.Verb == "now") Extra++;
        }

        internal bool Beaten(int wave) => Sent >= wave && !Animals.Exists(a => a.Key <= wave && a.Value != null && !a.Value.disabled);
        internal bool Dead => TryGetComponent<Unit>(out var u) && u.disabled;
    }

    // Carries orders to the buildings and to the swarm, and answers the questions of the objectives.
    internal static class WaveControl
    {
        private static Mission counted;
        private static float lastTime;
        private static int kills;

        // The swarm is looked up by name, because it can come as its own plugin.
        private static bool looked;
        private static MethodInfo swarmOrder, swarmBeaten, swarmDone;
        private static FieldInfo swarmWave;
        private static PropertyInfo swarmAlive, swarmKilled, swarmCounts;

        private static void Look()
        {
            if (looked) return;
            looked = true;
            var t = AccessTools.TypeByName("TheBloom.Swarm.Waves");
            if (t == null) { Plugin.Log.LogInfo("Bloom nodes: no swarm plugin, orders go to the buildings only"); return; }
            const BindingFlags f = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            swarmOrder = t.GetMethod("Order", f, null, new[] { typeof(Unit), typeof(string) }, null);
            swarmBeaten = t.GetMethod("IsBeaten", f, null, new[] { typeof(int) }, null);
            swarmDone = t.GetMethod("AllBeaten", f, null, Type.EmptyTypes, null);
            swarmWave = t.GetField("Wave", f);
            swarmAlive = t.GetProperty("Alive", f);
            swarmKilled = t.GetProperty("Killed", f);
            swarmCounts = t.GetProperty("Counts", f);
            Plugin.Log.LogInfo("Bloom nodes: swarm plugin found, orders " + (swarmOrder != null ? "supported" : "not supported by this version"));
        }

        private static int Number(PropertyInfo p) { Look(); return p != null ? Convert.ToInt32(p.GetValue(null)) : 0; }

        internal static bool Listens(Unit u) => u != null && u.definition != null && HiveSettings.Rows(u.definition.jsonKey) != null;

        internal static bool Listens(SavedUnit s) => s != null && HiveSettings.Rows(s.type) != null;

        internal static void Run(Orders o, List<SavedUnit> chosen, RandomExecutionSettings pick)
        {
            Look();
            if (chosen.Count == 0)
            {
                int n = 0;
                foreach (var u in UnitRegistry.allUnits.ToList()) if (Listens(u) && !u.disabled) { WaveSwitch.Of(u).Obey(o); n++; }
                Tell(null, o);
                Plugin.Log.LogInfo("Bloom waves: " + o + " to all " + n + " Bloom buildings");
                return;
            }
            RandomExecutionSettings.ExecuteList(pick, chosen, s =>
            {
                WaveSwitch.Of(s.Unit).Obey(o);
                Tell(s.Unit, o);
                Plugin.Log.LogInfo("Bloom waves: " + o + " to " + s.UniqueName);
            }, s => s.Unit != null && !s.Unit.disabled && Listens(s.Unit));
        }

        private static void Tell(Unit u, Orders o)
        {
            if (swarmOrder == null) return;
            // the swarm reads "wave" as the number of waves, here it is the number of large animals in one
            var crowd = new Orders { Verb = o.Verb };
            foreach (var p in o.Set) if (p.Key != "wave" && p.Key != "alive") crowd.Set[p.Key] = p.Value;
            crowd.More.AddRange(o.More);
            try { swarmOrder.Invoke(null, new object[] { u, crowd.ToString().Substring(Nodes.Mark.Length) }); }
            catch (Exception e) { Plugin.Log.LogError("Bloom waves, swarm: " + (e.InnerException ?? e)); }
        }

        private static void Fresh()
        {
            if (ReferenceEquals(counted, MissionManager.CurrentMission) && Time.timeSinceLevelLoad >= lastTime) { lastTime = Time.timeSinceLevelLoad; return; }
            counted = MissionManager.CurrentMission;
            lastTime = Time.timeSinceLevelLoad;
            kills = 0;
        }

        internal static void Died(Unit u) { Fresh(); if (!(u is Building) && !(u is Missile) && !(u is Scenery)) kills++; }

        internal static int Killed { get { Fresh(); return kills + Number(swarmKilled); } }

        internal static int Alive
        {
            get
            {
                int n = Number(swarmAlive);
                foreach (var u in UnitRegistry.allUnits)
                    if (u != null && !u.disabled && (u is GroundVehicle || u is Ship || u is Aircraft) && u.definition != null && u.definition.jsonKey != null && u.definition.jsonKey.StartsWith("Bloom_") && !u.definition.jsonKey.EndsWith("Carrier")) n++;
                return n;
            }
        }

        private static int SwarmWave { get { Look(); return swarmWave != null ? (int)swarmWave.GetValue(null) : 0; } }

        // Where a swarm comes in waves, those are the waves a mission asks about. The hives send their large animals far more often.
        private static bool SwarmCounts { get { Look(); return swarmCounts != null && (bool)swarmCounts.GetValue(null); } }

        internal static bool Started(int wave) => SwarmCounts ? SwarmWave >= wave : SwarmWave >= wave || WaveSwitch.All.Any(w => w.Sent >= wave);

        internal static bool Beaten(int wave)
        {
            if (!Started(wave)) return false;
            if (SwarmWave > 0 && (swarmBeaten == null || !(bool)swarmBeaten.Invoke(null, new object[] { wave }))) return false;
            if (SwarmCounts) return true;
            return WaveSwitch.All.All(w => w.Sent == 0 || w.Beaten(Mathf.Min(wave, w.Sent)));
        }

        internal static bool AllBeaten()
        {
            if (!Started(1)) return false;
            if (SwarmWave > 0 && (swarmDone == null || !(bool)swarmDone.Invoke(null, null))) return false;
            return WaveSwitch.All.All(w => w.Sent == 0 ? w.Finished || w.Dead || !w.On : (w.Finished || w.Dead || !w.On) && w.Beaten(w.Sent));
        }
    }

    // ---- the outcome ----

    [HarmonyPatch(typeof(SavedOutcomeFactory), nameof(SavedOutcomeFactory.CreateSaved))]
    internal static class NewOutcomeMark
    {
        private static void Prefix(OutcomeType type, ref string uniqueName) { if (Nodes.MakeOutcome && type == OutcomeType.ModifyFactory) uniqueName = uniqueName == type.ToString() ? "BloomWaves" : uniqueName; }

        private static void Postfix(SavedOutcome __result)
        {
            if (!Nodes.MakeOutcome || !(__result is ModifyFactorySavedOutcome f)) return;
            Nodes.MakeOutcome = false;
            f.productionType = new Override<string>(false, new Orders().ToString());
        }
    }

    // the fields of one outcome, shared by the panel and the graph node
    internal class OutcomeFields
    {
        private static readonly ConditionalWeakTable<Outcome, OutcomeFields> all = new ConditionalWeakTable<Outcome, OutcomeFields>();
        internal readonly ValueWrapperFloat Verb = new ValueWrapperFloat();
        internal readonly Dictionary<string, ValueWrapperOverride<float>> Values = new Dictionary<string, ValueWrapperOverride<float>>();
        private bool reading;

        internal static OutcomeFields Of(Outcome o, ValueWrapperOverride<string> text)
        {
            if (!all.TryGetValue(o, out var f)) { f = new OutcomeFields(text); all.Add(o, f); }
            f.Read(text);
            return f;
        }

        private OutcomeFields(ValueWrapperOverride<string> text)
        {
            Verb.RegisterOnChange(this, () => Write(text));
            foreach (var e in Orders.Entries)
            {
                var w = new ValueWrapperOverride<float>();
                w.SetValue(new Override<float>(false, e.start), null);
                w.RegisterOnChange(this, () => Write(text));
                Values[e.key] = w;
            }
        }

        private void Read(ValueWrapperOverride<string> text)
        {
            reading = true;
            var o = Orders.Read(text.Value.Value);
            Verb.SetValue(Array.IndexOf(Orders.Verbs, o.Verb), null);
            foreach (var p in Values) p.Value.SetValue(o.Set.TryGetValue(p.Key, out int v) ? new Override<float>(true, v) : new Override<float>(false, p.Value.Value.Value), null);
            reading = false;
        }

        private void Write(ValueWrapperOverride<string> text)
        {
            if (reading) return;
            var o = new Orders { Verb = Orders.Verbs[Mathf.Clamp(Mathf.RoundToInt(Verb.Value), 0, Orders.Verbs.Length - 1)] };
            foreach (var e in Orders.Entries) if (Values[e.key].IsOverride) o.Set[e.key] = Mathf.Clamp(Mathf.RoundToInt(Values[e.key].Value.Value), e.min, e.max);
            o.More.AddRange(Orders.Read(text.Value.Value).More);
            text.SetValue(new Override<string>(false, o.ToString()), this);
        }
    }

    [HarmonyPatch]
    internal static class OutcomeRunPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method("NuclearOption.SavedMission.Outcomes.ModifyFactoryOutcome:Complete");

        private static bool Prefix(Outcome __instance, ValueWrapperOverride<string> ___productionType, List<SavedUnit> ___UnitsToModify)
        {
            if (!Nodes.Ours(___productionType.Value.Value)) return true;
            Nodes.Guard("orders", () => WaveControl.Run(Orders.Read(___productionType.Value.Value), ___UnitsToModify, __instance.SavedOutcome.executionSettings));
            return false;
        }
    }

    [HarmonyPatch]
    internal static class OutcomePanelPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method("NuclearOption.SavedMission.Outcomes.ModifyFactoryOutcome:DrawData");

        private static bool Prefix(Outcome __instance, DataDrawer drawer, ValueWrapperOverride<string> ___productionType, List<SavedUnit> ___UnitsToModify)
        {
            if (!Nodes.Ours(___productionType.Value.Value)) return true;
            Nodes.Guard("panel", () =>
            {
                var f = OutcomeFields.Of(__instance, ___productionType);
                drawer.DrawDropdown("Action", Orders.VerbLabels, Mathf.RoundToInt(f.Verb.Value), v => f.Verb.SetValue(v, null)).LabelWidth(160);
                foreach (var e in Orders.Entries)
                {
                    var field = drawer.DrawOverride(e.label, f.Values[e.key], drawer.Prefabs.FloatFieldPrefab).Item2;
                    field.SetSliderSettings(new FloatDataField.IntSlider(e.min, e.max));
                    field.SetSteps(e.step);
                    if (field.LabelLayout != null) field.LabelLayout.minWidth = 200f;
                    // the long names leave little room, a slider of the usual width would stick out of the panel
                    var bar = field.GetComponentInChildren<UnityEngine.UI.Slider>(true);
                    if (bar == null) continue;
                    var room = bar.GetComponent<UnityEngine.UI.LayoutElement>();
                    if (room == null) room = bar.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                    room.minWidth = room.preferredWidth = 52f;
                    room.flexibleWidth = 0f;
                }
                drawer.Space(10);
                drawer.DrawLabel("Bloom buildings. An empty list means all of them.");
                var units = ___UnitsToModify;
                if (__instance.SavedOutcome.executionSettings == null) __instance.SavedOutcome.executionSettings = new RandomExecutionSettings(units.Count);
                var pick = drawer.DrawRandomExecutionSettings(__instance.SavedOutcome.executionSettings, units.Count);
                pick.BindList(drawer.DrawList(300, units, true, WaveControl.Listens));
            });
            return false;
        }
    }

    [HarmonyPatch]
    internal static class OutcomePinsPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method("NuclearOption.SavedMission.Outcomes.ModifyFactoryOutcome:AddPins");

        private static bool Prefix(Outcome __instance, GraphNodeData data, ValueWrapperOverride<string> ___productionType, List<SavedUnit> ___UnitsToModify)
        {
            if (!Nodes.Ours(___productionType.Value.Value)) return true;
            Nodes.Guard("graph", () =>
            {
                var f = OutcomeFields.Of(__instance, ___productionType);
                data.TagText = Nodes.OutcomeLabel;
                data.NodeColor = data.TagColor = Nodes.Amber;
                data.InputElements.Add(new GraphDropdownFieldData { PinId = new PinId("Bloom Action"), DisplayName = "Action", Options = Orders.VerbLabels, ValueWrapper = new IntView(f.Verb) });
                foreach (var e in Orders.Entries) data.InputElements.Add(new GraphFloatFieldData { PinId = new PinId("Bloom " + e.key), DisplayName = e.label, ValueWrapper = f.Values[e.key] });
                data.InputElements.Add(new GraphListCountFieldData { PinId = new PinId("Units Count"), DisplayName = "Buildings (0 = all)", list = ___UnitsToModify });
            });
            return false;
        }
    }

    // a number shown as the index of a dropdown
    internal class IntView : IValueWrapper<int>
    {
        private readonly ValueWrapperFloat inner;
        internal IntView(ValueWrapperFloat w) { inner = w; }
        public int Value => Mathf.RoundToInt(inner.Value);
        public void SetValue(int value, object source, bool invokeOnChangeOnly = true) => inner.SetValue(value, source, invokeOnChangeOnly);
        public void RegisterOnChange(object owner, Action callback) => inner.RegisterOnChange(owner, callback);
        public void RegisterOnChange(object owner, ValueWrapper<int>.OnChangeDelegate callback) => inner.RegisterOnChange(owner, (ValueWrapper<float>.OnChangeDelegate)(v => callback(Mathf.RoundToInt(v))));
        public void UnregisterOnChange(object owner) => inner.UnregisterOnChange(owner);
    }

    // ---- the objective ----

    [HarmonyPatch(typeof(SavedObjectiveFactory), nameof(SavedObjectiveFactory.CreateSavedObjective))]
    internal static class NewObjectiveMark
    {
        private static void Prefix(ObjectiveType type, ref string uniqueName) { if (Nodes.MakeObjective && type == ObjectiveType.FactionScore) uniqueName = uniqueName == type.ToString() ? "BloomStatus" : uniqueName; }

        private static void Postfix(SavedObjective __result)
        {
            if (!Nodes.MakeObjective || !(__result is FactionScoreSavedObjective f)) return;
            Nodes.MakeObjective = false;
            f.score = Question.Pack(1, 1);
        }
    }

    // the stock objective only takes over the saved score when a mission is loaded, so a new one needs it here
    [HarmonyPatch(typeof(SavedObjectiveFactory), nameof(SavedObjectiveFactory.Create))]
    internal static class ObjectiveMadePatch
    {
        private static void Postfix(Objective __result)
        {
            if (__result is FactionScoreObjective f && Question.Is(f.Saved.score)) f.score.SetValue(f.Saved.score, null);
        }
    }

    // the stock objective does not copy its score
    [HarmonyPatch(typeof(Objective), nameof(Objective.DuplicateFrom))]
    internal static class ObjectiveCopyPatch
    {
        private static void Postfix(Objective __instance, Objective original)
        {
            if (original is FactionScoreObjective a && __instance is FactionScoreObjective b && Question.Is(a.score.Value)) { b.score.SetValue(a.score.Value, null); b.Saved.score = a.score.Value; }
        }
    }

    internal class ObjectiveState
    {
        private static readonly ConditionalWeakTable<Objective, ObjectiveState> all = new ConditionalWeakTable<Objective, ObjectiveState>();
        internal readonly ValueWrapperFloat Kind = new ValueWrapperFloat(), Number = new ValueWrapperFloat();
        private bool reading, above;
        private float next;
        private bool done;
        internal float Share;

        internal static ObjectiveState Of(FactionScoreObjective o)
        {
            if (all.TryGetValue(o, out var s)) return s;
            s = new ObjectiveState();
            all.Add(o, s);
            s.Read(o);
            Action write = () => { if (!s.reading) o.score.SetValue(Question.Pack(Mathf.RoundToInt(s.Kind.Value), Mathf.RoundToInt(s.Number.Value)), s); };
            s.Kind.RegisterOnChange(s, write);
            s.Number.RegisterOnChange(s, write);
            o.score.RegisterOnChange(s, () => s.Read(o));
            return s;
        }

        private void Read(FactionScoreObjective o)
        {
            if (!Question.Is(o.score.Value)) return;
            reading = true;
            Question.Unpack(o.score.Value, out int k, out int n);
            Kind.SetValue(k, null);
            Number.SetValue(n, null);
            reading = false;
        }

        internal void Restart() { above = false; done = false; next = 0f; Share = 0f; }

        internal bool Check()
        {
            if (done || Time.timeSinceLevelLoad < next) return done;
            next = Time.timeSinceLevelLoad + 0.5f;
            int n = Mathf.RoundToInt(Number.Value);
            switch (Mathf.RoundToInt(Kind.Value))
            {
                case 0: done = WaveControl.Started(Mathf.Max(1, n)); break;
                case 1: done = WaveControl.Beaten(Mathf.Max(1, n)); break;
                case 2: done = WaveControl.AllBeaten(); break;
                case 3: { int k = WaveControl.Killed; Share = n > 0 ? Mathf.Clamp01(k / (float)n) : 1f; done = k >= n; break; }
                // there must have been more of them first, or a mission would be won before the first wave
                case 4: { int a = WaveControl.Alive; if (a > n) above = true; done = above && a <= n; break; }
            }
            if (done) { Share = 1f; Plugin.Log.LogInfo("Bloom status reached: " + Question.Kinds[Mathf.RoundToInt(Kind.Value)] + ", " + n); }
            return done;
        }
    }

    [HarmonyPatch(typeof(FactionScoreObjective), nameof(FactionScoreObjective.OnStart))]
    internal static class ObjectiveStartPatch
    {
        private static void Postfix(FactionScoreObjective __instance) { if (Question.Is(__instance.score.Value)) ObjectiveState.Of(__instance).Restart(); }
    }

    [HarmonyPatch(typeof(FactionScoreObjective), nameof(FactionScoreObjective.UpdateAndCheck))]
    internal static class ObjectiveCheckPatch
    {
        private static bool Prefix(FactionScoreObjective __instance, ref bool __result)
        {
            if (!Question.Is(__instance.score.Value)) return true;
            bool r = false;
            Nodes.Guard("objective", () => r = ObjectiveState.Of(__instance).Check());
            __result = r;
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionScoreObjective), nameof(FactionScoreObjective.CompletePercent), MethodType.Getter)]
    internal static class ObjectiveSharePatch
    {
        private static bool Prefix(FactionScoreObjective __instance, ref float __result)
        {
            if (!Question.Is(__instance.score.Value)) return true;
            __result = ObjectiveState.Of(__instance).Share;
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionScoreObjective), nameof(FactionScoreObjective.DrawData))]
    internal static class ObjectivePanelPatch
    {
        private static bool Prefix(FactionScoreObjective __instance, DataDrawer drawer)
        {
            if (!Question.Is(__instance.score.Value)) return true;
            Nodes.Guard("panel", () =>
            {
                var s = ObjectiveState.Of(__instance);
                drawer.DrawDropdown("Complete when", Question.Kinds, Mathf.RoundToInt(s.Kind.Value), v => s.Kind.SetValue(v, null)).LabelWidth(160);
                drawer.InstantiateWithParent(drawer.Prefabs.FloatFieldPrefab).Setup("Wave or number", s.Number, new FloatDataField.DataSettings { WholeNumber = true, Steps = 1f });
                drawer.DrawLabel("All waves are beaten needs no number.");
            });
            return false;
        }
    }

    [HarmonyPatch(typeof(FactionScoreObjective), nameof(FactionScoreObjective.AddPins))]
    internal static class ObjectivePinsPatch
    {
        private static void Postfix(FactionScoreObjective __instance, GraphNodeData data)
        {
            if (!Question.Is(__instance.score.Value)) return;
            Nodes.Guard("graph", () =>
            {
                var s = ObjectiveState.Of(__instance);
                data.TagText = Nodes.ObjectiveLabel;
                data.NodeColor = data.TagColor = Nodes.Amber;
                data.InputElements.RemoveAll(e => e is GraphFloatFieldData f && f.DisplayName == "Score");
                data.InputElements.Add(new GraphDropdownFieldData { PinId = new PinId("Bloom Kind"), DisplayName = "Complete when", Options = Question.Kinds, ValueWrapper = new IntView(s.Kind) });
                data.InputElements.Add(new GraphFloatFieldData { PinId = new PinId("Bloom Number"), DisplayName = "Wave or number", ValueWrapper = s.Number });
            });
        }
    }

    // ---- making and naming them in the editor ----

    // the dropdown of the "new outcome" and "new objective" panels gets one more line
    internal static class ExtraType
    {
        internal static void Add(List<string> options, TMP_Dropdown dropdown, string label)
        {
            if (options == null || options.Contains(label)) return;
            options.Add(label);
            dropdown.AddOptions(new List<string> { label });
        }

        internal static bool Picked(List<string> options, TMP_Dropdown dropdown, string label) => options != null && dropdown.value >= 0 && dropdown.value < options.Count && options[dropdown.value] == label;
    }

    [HarmonyPatch(typeof(NewPanelBase<OutcomeType>), "Start")]
    internal static class OutcomeTypesPatch
    {
        private static void Postfix(List<string> ___options, TMP_Dropdown ___typeDropdown) => ExtraType.Add(___options, ___typeDropdown, Nodes.OutcomeLabel);
    }

    [HarmonyPatch(typeof(NewPanelBase<OutcomeType>), "Create")]
    internal static class OutcomeCreatePatch
    {
        private static readonly MethodInfo make = AccessTools.Method(typeof(NewOutcomePanel), "CreateItem");
        private static bool Prefix(NewPanelBase<OutcomeType> __instance, List<string> ___options, TMP_Dropdown ___typeDropdown)
        {
            if (!ExtraType.Picked(___options, ___typeDropdown, Nodes.OutcomeLabel)) return true;
            Nodes.Guard("new outcome", () => { Nodes.MakeOutcome = true; try { make.Invoke(__instance, new object[] { OutcomeType.ModifyFactory }); } finally { Nodes.MakeOutcome = false; } });
            return false;
        }
    }

    [HarmonyPatch(typeof(NewPanelBase<ObjectiveType>), "Start")]
    internal static class ObjectiveTypesPatch
    {
        private static void Postfix(List<string> ___options, TMP_Dropdown ___typeDropdown) => ExtraType.Add(___options, ___typeDropdown, Nodes.ObjectiveLabel);
    }

    [HarmonyPatch(typeof(NewPanelBase<ObjectiveType>), "Create")]
    internal static class ObjectiveCreatePatch
    {
        private static readonly MethodInfo make = AccessTools.Method(typeof(NewObjectivePanel), "CreateItem");
        private static bool Prefix(NewPanelBase<ObjectiveType> __instance, List<string> ___options, TMP_Dropdown ___typeDropdown)
        {
            if (!ExtraType.Picked(___options, ___typeDropdown, Nodes.ObjectiveLabel)) return true;
            Nodes.Guard("new objective", () => { Nodes.MakeObjective = true; try { make.Invoke(__instance, new object[] { ObjectiveType.FactionScore }); } finally { Nodes.MakeObjective = false; } });
            return false;
        }
    }

    // the right click menu of the node graph
    [HarmonyPatch(typeof(GraphEditor), nameof(GraphEditor.SetBackgroundMenuConfig))]
    internal static class GraphMenuPatch
    {
        private static void Prefix(ContextMenuConfig config)
        {
            Nodes.Guard("graph menu", () =>
            {
                if (config == null || config.Options == null) return;
                var a = config.Options.Find(o => o.optionId.category == "Outcomes" && o.optionId.id == (int)OutcomeType.ModifyFactory);
                var b = config.Options.Find(o => o.optionId.category == "Objectives" && o.optionId.id == (int)ObjectiveType.FactionScore);
                if (a != null) config.Options.Add(Copy(a, Nodes.OutcomeLabel, 9001, on => Nodes.MakeOutcome = on));
                if (b != null) config.Options.Add(Copy(b, Nodes.ObjectiveLabel, 9001, on => Nodes.MakeObjective = on));
            });
        }

        private static ContextMenuOption Copy(ContextMenuOption stock, string label, int id, Action<bool> flag) => new ContextMenuOption
        {
            optionId = new ContextMenuOptionId(stock.optionId.category, id),
            label = label,
            compatibilityPins = stock.compatibilityPins,
            onClick = _ => { flag(true); try { stock.onClick(stock.optionId); } finally { flag(false); } },
        };
    }

    // the type shown in lists and at the top of the panels
    [HarmonyPatch(typeof(Outcome), nameof(Outcome.ToUIString))]
    internal static class OutcomeNamePatch
    {
        private static void Postfix(Outcome __instance, ref string __result) { if (Nodes.Ours(__instance.SavedOutcome)) __result = __result.Replace("ModifyFactory", Nodes.OutcomeLabel); }
    }

    [HarmonyPatch(typeof(Objective), nameof(Objective.ToUIString))]
    internal static class ObjectiveNamePatch
    {
        private static void Postfix(Objective __instance, ref string __result) { if (Nodes.Ours(__instance.SavedObjective)) __result = __result.Replace("FactionScore", Nodes.ObjectiveLabel); }
    }

    [HarmonyPatch(typeof(EditOutcomePanel), nameof(EditOutcomePanel.SetOutcome))]
    internal static class OutcomeTitlePatch
    {
        private static void Postfix(Outcome outcome, TextMeshProUGUI ___typeText) { if (Nodes.Ours(outcome.SavedOutcome)) ___typeText.text = Nodes.OutcomeLabel; }
    }

    [HarmonyPatch(typeof(EditObjectivePanel), nameof(EditObjectivePanel.SetObjective))]
    internal static class ObjectiveTitlePatch
    {
        private static void Postfix(Objective objective, TextMeshProUGUI ___typeText) { if (Nodes.Ours(objective.SavedObjective)) ___typeText.text = Nodes.ObjectiveLabel; }
    }

    internal static class NodePatches
    {
        internal static readonly Type[] All =
        {
            typeof(NewOutcomeMark), typeof(OutcomeRunPatch), typeof(OutcomePanelPatch), typeof(OutcomePinsPatch), typeof(NewObjectiveMark), typeof(ObjectiveMadePatch), typeof(ObjectiveCopyPatch),
            typeof(ObjectiveStartPatch), typeof(ObjectiveCheckPatch), typeof(ObjectiveSharePatch), typeof(ObjectivePanelPatch), typeof(ObjectivePinsPatch), typeof(OutcomeTypesPatch), typeof(OutcomeCreatePatch),
            typeof(ObjectiveTypesPatch), typeof(ObjectiveCreatePatch), typeof(GraphMenuPatch), typeof(OutcomeNamePatch), typeof(ObjectiveNamePatch), typeof(OutcomeTitlePatch), typeof(ObjectiveTitlePatch),
        };
    }
}
