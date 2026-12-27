using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    /// <summary>What each Bloom unit sounds like. Keys are matched by prefix, longest first.</summary>
    internal sealed class Voicing
    {
        internal string idle, alert, charge, pain, death, step, loop;
        internal float range = 900f, idleGap = 9f, loopVolume = 0.8f, stepEvery, stepRange = 120f, loud = 1f;

        private static readonly Dictionary<string, Voicing> table = new Dictionary<string, Voicing>
        {
            { "Bloom_Skitter", new Voicing { idle = "skitter_idle", alert = "skitter_alert", charge = "skitter_charge", pain = "skitter_pain", death = "skitter_death", step = "skitter_step", stepEvery = 1.6f, stepRange = 120f, range = 1500f, idleGap = 6f } },
            { "Bloom_Lobber", new Voicing { idle = "lobber_idle", alert = "lobber_alert", charge = "lobber_alert", pain = "lobber_pain", death = "lobber_death", step = "heavy_step", stepEvery = 2.2f, stepRange = 250f, range = 2000f } },
            { "Bloom_Ironback", new Voicing { idle = "ironback_idle", alert = "ironback_alert", charge = "ironback_charge", pain = "ironback_pain", death = "ironback_death", step = "heavy_step", stepEvery = 2.5f, stepRange = 400f, range = 2500f } },
            { "Bloom_Plower", new Voicing { idle = "ironback_idle", alert = "ironback_alert", charge = "plower_charge", pain = "ironback_pain", death = "ironback_death", step = "heavy_step", stepEvery = 2.8f, stepRange = 400f, range = 2500f } },
            { "Bloom_Matron", new Voicing { idle = "matron_idle", alert = "matron_alert", charge = "matron_alert", pain = "matron_pain", death = "matron_death", step = "heavy_step", stepEvery = 5.5f, stepRange = 500f, range = 3000f, idleGap = 12f } },
            { "Bloom_Snapjaw", new Voicing { idle = "snapjaw_idle", alert = "snapjaw_alert", charge = "snapjaw_alert", pain = "snapjaw_alert", death = "snapjaw_death", range = 3500f, idleGap = 12f } },
            { "Bloom_BrineTyrant", new Voicing { idle = "tyrant_idle", alert = "tyrant_roar", charge = "tyrant_roar", pain = "tyrant_idle", death = "tyrant_death", range = 5000f, idleGap = 15f } },
            { "Bloom_GreatSkate", new Voicing { idle = "great_skate_call", alert = "great_skate_call", death = "flyer_death_big", range = 4000f, idleGap = 18f } },
            { "Bloom_Quillback", new Voicing { idle = "quillback_call", alert = "quillback_call", death = "flyer_death_big", range = 3000f, idleGap = 14f } },
            { "Bloom_MissileSkate", new Voicing { loop = "missile_skate_loop", loopVolume = 1f, death = "skate_splat", range = 2500f } },
            { "Bloom_MortarGlob", new Voicing { death = "glob_impact", range = 3500f } },
            { "Bloom_AcidSac", new Voicing { death = "glob_impact", range = 3500f } },
            { "Bloom_HiveBoulder", new Voicing { loop = "hive_rock_flight_loop", loopVolume = 1f, death = "hive_rock_impact", range = 7000f } },
            { "Bloom_Hive", new Voicing { loop = "hive_loop", pain = "building_hurt", death = "building_death", range = 2500f, loopVolume = 0.9f } },
            { "Bloom_Nest", new Voicing { loop = "hive_loop", pain = "building_hurt", death = "building_death", range = 2200f, loopVolume = 0.8f } },
            { "Bloom_Warren", new Voicing { loop = "warren_loop", pain = "building_hurt", death = "building_death", range = 2200f } },
            { "Bloom_Brood", new Voicing { loop = "warren_loop", pain = "building_hurt", death = "building_death", range = 2200f } },
            { "Bloom_Rookery", new Voicing { loop = "rookery_loop", pain = "building_hurt", death = "building_death", range = 2200f } },
            { "Bloom_ReefNursery", new Voicing { loop = "warren_loop", pain = "building_hurt", death = "building_death", range = 2000f, loopVolume = 0.6f } },
            { "Bloom_SmokerVents", new Voicing { loop = "vents_loop", pain = "building_hurt", death = "building_death", range = 2000f } },
            { "Bloom_AcidWell", new Voicing { loop = "acidwell_loop", pain = "building_hurt", death = "building_death", range = 1600f } },
            { "Bloom_ReefWall", new Voicing { loop = "creep_loop", pain = "building_hurt", range = 600f, loopVolume = 0.4f } },
            { "Bloom_Reef", new Voicing { loop = "hive_loop", pain = "building_hurt", death = "building_death", range = 2800f, loopVolume = 0.7f } },
            { "Bloom_Mortar", new Voicing { loop = "creep_loop", pain = "building_hurt", death = "building_death", range = 1500f, loopVolume = 0.6f } },
            { "Bloom_", new Voicing { loop = "creep_loop", pain = "building_hurt", death = "building_death", range = 700f, loopVolume = 0.5f } },
        };

        private static readonly List<string> order = new List<string>(table.Keys);
        private static readonly Dictionary<string, Voicing> found = new Dictionary<string, Voicing>();

        static Voicing() => order.Sort((a, b) => b.Length.CompareTo(a.Length));

        internal static Voicing For(Unit u)
        {
            string key = u != null && u.definition != null ? u.definition.jsonKey : null;
            if (key == null || !key.StartsWith("Bloom_") || key.EndsWith("Carrier") || key.StartsWith("Bloom_shot") || key == "Bloom_NoEffect") return null;
            if (found.TryGetValue(key, out var v)) return v;
            foreach (var k in order) if (key.StartsWith(k)) { v = table[k]; break; }
            // the catch-all only covers buildings and scenery, never animals the table does not know
            if (v != null && v == table["Bloom_"] && !(u is Building) && !(u is Scenery)) v = null;
            found[key] = v;
            return v;
        }

        // gun object name -> sound stem; guns are named after their weapon id in the Unity build
        internal static readonly Dictionary<string, string> Guns = new Dictionary<string, string>
        {
            { "Skitter_Bite", "bite" }, { "Plower_Gore", "bite" }, { "Ironback_Gore", "bite" }, { "Snapjaw_Bite", "bite" }, { "Tyrant_Bite", "bite" },
            { "Skitter_Spines", "spines" }, { "Tyrant_Spines", "spines" }, { "Quillback_Quills", "spines" },
            { "Lobber_Acid", "lob" }, { "Tyrant_Bile", "mortar_fire" },
            { "Ironback_Spit", "spit" }, { "Matron_Spit", "spit" }, { "Snapjaw_Spit", "spit" }, { "Spitter_Acid", "spit" }, { "Quillback_Spit", "spit" },
            { "Matron_Spray", "spray" }, { "Sprayer_Acid", "spray_grain" },
            { "Spore_Burst", "spore_burst" }, { "Reef_Spores", "spore_burst" }, { "Skate_Throw", "skate_dive" },
        };

        // placeholder clips baked into the bundle -> their replacements
        internal static readonly Dictionary<string, string> Clips = new Dictionary<string, string>
        {
            { "eggpop", "egg_burst" }, { "wings", "quillback_loop" }, { "glide", "great_skate_glide_loop" },
            { "bite", "bite" }, { "spit", "spit" }, { "lob", "lob" }, { "spines", "spines" }, { "spray", "spray" }, { "roar", "ironback_charge" }, { "impact", "glob_impact" },
        };
    }

    /// <summary>Rides on every Bloom unit: idle calls, footsteps, building loops, and the bookkeeping for alert and pain.</summary>
    internal sealed class BloomVoice : MonoBehaviour
    {
        private static readonly Dictionary<Unit, BloomVoice> all = new Dictionary<Unit, BloomVoice>();
        private static readonly AccessTools.FieldRef<Gun, AudioClip[]> fireSounds = AccessTools.FieldRefAccess<Gun, AudioClip[]>("fireSounds");
        private static readonly AccessTools.FieldRef<Gun, AudioClip> fireStart = AccessTools.FieldRefAccess<Gun, AudioClip>("fireStart");

        internal Unit unit;
        internal Voicing v;
        private AudioSource loop;
        private float nextIdle, nextCheck, stepDist, nextPain, nextAlert, lastTargetTime;
        internal Unit lastTarget;
        private Vector3 lastPos;
        private bool dead;

        internal static BloomVoice Of(Unit u) => u != null && all.TryGetValue(u, out var b) ? b : null;

        internal static void On(Unit u)
        {
            if (GameManager.IsHeadless || all.ContainsKey(u)) return;
            var v = Voicing.For(u);
            if (v == null) return;
            BloomAudio.Wake();
            var b = u.gameObject.AddComponent<BloomVoice>();
            b.unit = u;
            b.v = v;
            all[u] = b;
            b.Swap();
            b.nextIdle = Time.time + UnityEngine.Random.Range(2f, v.idleGap * 1.5f);
            b.lastPos = u.transform.position;
            if (v.loop != null) b.loop = BloomAudio.Loop(u.transform, v.loop, v.loopVolume, v.range);
        }

        // the bundle still carries placeholder clips; this puts the new ones in without a rebuild
        private void Swap()
        {
            foreach (var g in GetComponentsInChildren<Gun>(true))
            {
                if (!Voicing.Guns.TryGetValue(g.gameObject.name.Replace("(Clone)", ""), out string stem)) continue;
                var set = BloomAudio.All(stem);
                if (set == null) continue;
                fireSounds(g) = set;
                if (fireStart(g) != null) fireStart(g) = set[0];
            }
            foreach (var a in GetComponentsInChildren<AudioSource>(true))
            {
                if (a.clip == null || !Voicing.Clips.TryGetValue(a.clip.name, out string stem)) continue;
                var c = BloomAudio.Pick(stem);
                if (c == null) continue;
                bool was = a.isPlaying;
                a.clip = c;
                if (was) a.Play();
            }
        }

        internal void Hurt(float amount)
        {
            if (dead || v.pain == null || Time.time < nextPain || amount < 0.25f) return;
            bool building = unit is Building;
            nextPain = Time.time + (building ? 3f : 1.4f) + UnityEngine.Random.Range(0f, 1f);
            BloomAudio.Play(v.pain, unit.transform.position + Vector3.up * 2f, building ? 0.9f : 0.85f, v.range * 0.8f);
        }

        internal void Target(Unit target)
        {
            if (dead || target == null || target == lastTarget) { if (target == null) lastTarget = null; return; }
            bool fresh = lastTarget == null && Time.time - lastTargetTime > 10f;
            lastTarget = target;
            lastTargetTime = Time.time;
            if (Time.time < nextAlert) return;
            string s = fresh ? v.alert : (UnityEngine.Random.value < 0.5f ? v.charge : null);
            if (s == null) return;
            nextAlert = Time.time + UnityEngine.Random.Range(5f, 9f);
            nextIdle = Time.time + v.idleGap;
            BloomAudio.Play(s, unit.transform.position + Vector3.up * 2f, 1f, v.range);
        }

        internal void Charge()
        {
            if (dead || v.charge == null || Time.time < nextAlert - 3f) return;
            nextAlert = Time.time + 6f;
            BloomAudio.Play(v.charge, unit.transform.position + Vector3.up * 2f, 1f, v.range);
        }

        internal void Died()
        {
            if (dead) return;
            dead = true;
            if (v.death != null) BloomAudio.Play(v.death, unit.transform.position + Vector3.up * 1.5f, 1f, v.range * 1.2f, 0.08f);
            if (loop != null) StartCoroutine(FadeOut(loop, unit is Building ? 3f : 0.4f));
        }

        private static System.Collections.IEnumerator FadeOut(AudioSource a, float over)
        {
            float v0 = a.volume;
            for (float t = 0f; t < over && a != null; t += Time.deltaTime)
            {
                a.volume = v0 * (1f - t / over);
                yield return null;
            }
            if (a != null) Destroy(a.gameObject);
        }

        private void Update()
        {
            if (dead || unit == null || Time.time < nextCheck) return;
            nextCheck = Time.time + 0.2f;
            if (unit.disabled) { Died(); return; }
            Vector3 at = unit.transform.position;
            float far = BloomAudio.Distance(at);
            if (loop != null) BloomAudio.Muffle(loop, far, loop.maxDistance);
            if (v.step != null)
            {
                Vector3 move = at - lastPos;
                move.y = 0f;
                // a jump in position is the floating origin moving, not a step
                if (move.sqrMagnitude < 400f) stepDist += move.magnitude;
                if (stepDist > v.stepEvery * (unit.definition.length / 8f + 0.5f))
                {
                    stepDist = 0f;
                    if (far < v.stepRange) BloomAudio.Play(v.step, at, 0.55f, v.stepRange, 0.12f);
                }
            }
            lastPos = at;
            if (v.idle != null && Time.time > nextIdle)
            {
                nextIdle = Time.time + v.idleGap * UnityEngine.Random.Range(0.7f, 1.6f);
                if (far < v.range * 0.7f) BloomAudio.Play(v.idle, at + Vector3.up * 2f, lastTarget != null ? 0.6f : 0.8f, v.range * 0.7f, 0.1f);
            }
        }

        private void OnDestroy()
        {
            if (unit != null) all.Remove(unit);
        }
    }

    /// <summary>The swarm runs in TheBloomSwarm.dll until the merge, so it is found by name and heard through its events.</summary>
    internal sealed class SwarmAudio : MonoBehaviour
    {
        private const int PackLoops = 4, StepLoops = 2, FlockLoops = 3;
        private readonly List<(Vector3 pos, int count, bool engaged)> packs = new List<(Vector3 pos, int count, bool engaged)>();
        private readonly List<(Vector3 pos, int count)> flocks = new List<(Vector3 pos, int count)>();
        private Action<List<(Vector3 pos, int count, bool engaged)>> getPacks;
        private Action<List<(Vector3 pos, int count)>> getFlocks;
        private AudioSource[] crowd, feet, wings;
        private bool hooked;
        private float nextLook, nextHook, deathTokens, diveTokens, splatTokens;
        private readonly List<Vector3> deaths = new List<Vector3>();
        private readonly List<int> order = new List<int>();

        private void Hook()
        {
            nextHook = Time.unscaledTime + 5f;
            Type t = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType("TheBloom.Swarm.SwarmEvents", false);
                if (t != null) break;
            }
            if (t == null) return;
            try
            {
                Sub(t, "Death", (Action<Vector3, bool>)OnDeath);
                Sub(t, "PackCharge", (Action<Vector3, int, Vector3>)OnCharge);
                Sub(t, "Emerge", (Action<Vector3, int>)OnEmerge);
                Sub(t, "FlockDive", (Action<Vector3>)OnDive);
                Sub(t, "FlockSplat", (Action<Vector3>)OnSplat);
                var gp = t.GetMethod("GetPacks", BindingFlags.Public | BindingFlags.Static);
                var gf = t.GetMethod("GetFlocks", BindingFlags.Public | BindingFlags.Static);
                if (gp != null) getPacks = (Action<List<(Vector3 pos, int count, bool engaged)>>)Delegate.CreateDelegate(typeof(Action<List<(Vector3 pos, int count, bool engaged)>>), gp);
                if (gf != null) getFlocks = (Action<List<(Vector3 pos, int count)>>)Delegate.CreateDelegate(typeof(Action<List<(Vector3 pos, int count)>>), gf);
                hooked = true;
                Plugin.Log.LogInfo("Bloom sounds: listening to the swarm");
            }
            catch (Exception ex) { hooked = true; Plugin.Log.LogWarning("Bloom sounds: swarm events not usable: " + ex.Message); }
        }

        private static void Sub(Type t, string name, Delegate d) => t.GetEvent(name, BindingFlags.Public | BindingFlags.Static)?.AddEventHandler(null, d);

        private void OnDeath(Vector3 at, bool flood) { if (!flood && deaths.Count < 256) deaths.Add(at); }

        private void OnCharge(Vector3 at, int count, Vector3 target)
        {
            if (count < 4 || BloomAudio.Distance(at) > 3000f) return;
            string cell = "charge" + Mathf.RoundToInt(at.x / 200f) + "," + Mathf.RoundToInt(at.z / 200f);
            if (BloomAudio.Gate(cell, 5f)) BloomAudio.Play("swarm_charge", at, Mathf.Clamp(0.5f + count / 80f, 0.5f, 1f), 3000f, 0.1f);
        }

        private void OnEmerge(Vector3 at, int count)
        {
            if (BloomAudio.Gate("emerge", 0.8f)) BloomAudio.Play("burrow_erupt", at, Mathf.Clamp(0.5f + count / 60f, 0.5f, 1f), 2500f);
        }

        private void OnDive(Vector3 at)
        {
            if (diveTokens < 1f || BloomAudio.Distance(at) > 2000f) return;
            diveTokens -= 1f;
            BloomAudio.Play("skate_dive", at, 0.9f, 2000f, 0.12f);
        }

        private void OnSplat(Vector3 at)
        {
            if (splatTokens < 1f || BloomAudio.Distance(at) > 1500f) return;
            splatTokens -= 1f;
            BloomAudio.Play("skate_splat", at, 0.9f, 1500f, 0.12f);
        }

        private void Update()
        {
            if (!Plugin.InGame) { Quiet(); deaths.Clear(); return; }
            if (!hooked && Time.unscaledTime > nextHook) Hook();
            float dt = Time.deltaTime;
            deathTokens = Mathf.Min(4f, deathTokens + dt * 10f);
            diveTokens = Mathf.Min(2f, diveTokens + dt * 2f);
            splatTokens = Mathf.Min(4f, splatTokens + dt * 6f);
            // a bomb can kill a hundred in one frame: that is one mass splat, plus the nearest few on their own
            if (deaths.Count > 0)
            {
                Vector3 ear = BloomAudio.Ear;
                if (deaths.Count >= 8)
                {
                    Vector3 mid = Vector3.zero;
                    foreach (var p in deaths) mid += p;
                    mid /= deaths.Count;
                    string cell = "mass" + Mathf.RoundToInt(mid.x / 150f) + "," + Mathf.RoundToInt(mid.z / 150f);
                    if (BloomAudio.Gate(cell, 0.7f)) BloomAudio.Play("swarm_mass_death", mid, Mathf.Clamp(0.55f + deaths.Count / 60f, 0.55f, 1f), 4000f, 0.08f);
                }
                deaths.Sort((a, b) => (a - ear).sqrMagnitude.CompareTo((b - ear).sqrMagnitude));
                for (int i = 0; i < deaths.Count && i < 3 && deathTokens >= 1f; i++)
                {
                    float d = Vector3.Distance(deaths[i], ear);
                    if (d > 1500f) break;
                    deathTokens -= 1f;
                    BloomAudio.Play(d < 300f ? "skitter_death" : "skate_splat", deaths[i], 0.9f, 1500f, 0.12f);
                }
                deaths.Clear();
            }
            if (Time.unscaledTime < nextLook) return;
            nextLook = Time.unscaledTime + 0.3f;
            if (getPacks != null) Packs();
            if (getFlocks != null) Flocks();
        }

        private void Packs()
        {
            try { getPacks(packs); } catch { getPacks = null; return; }
            Vector3 ear = BloomAudio.Ear;
            Nearest(packs.Count, i => (packs[i].pos - ear).sqrMagnitude);
            if (crowd == null) crowd = Make("swarm_crowd_loop", PackLoops, 2500f);
            if (feet == null) feet = Make("swarm_footsteps_loop", StepLoops, 600f);
            for (int k = 0; k < PackLoops; k++)
            {
                bool on = k < order.Count && (packs[order[k]].pos - ear).sqrMagnitude < 2500f * 2500f;
                var p = on ? packs[order[k]] : default;
                Drive(crowd[k], on, p.pos, Mathf.Clamp(Mathf.Sqrt(p.count) / 7f, 0.35f, 1f) * (p.engaged ? 1f : 0.8f), p.engaged ? 1.08f : 1f, ear);
                if (k < StepLoops) Drive(feet[k], on && (p.pos - ear).sqrMagnitude < 600f * 600f, p.pos, Mathf.Clamp(Mathf.Sqrt(p.count) / 8f, 0.3f, 1f), 1f, ear);
            }
        }

        private void Flocks()
        {
            try { getFlocks(flocks); } catch { getFlocks = null; return; }
            Vector3 ear = BloomAudio.Ear;
            Nearest(flocks.Count, i => (flocks[i].pos - ear).sqrMagnitude);
            if (wings == null) wings = Make("skate_wings_loop", FlockLoops, 2500f);
            for (int k = 0; k < FlockLoops; k++)
            {
                bool on = k < order.Count && (flocks[order[k]].pos - ear).sqrMagnitude < 2500f * 2500f;
                var f = on ? flocks[order[k]] : default;
                Drive(wings[k], on, f.pos, Mathf.Clamp(Mathf.Sqrt(f.count) / 6f, 0.4f, 1f), 1f, ear);
            }
        }

        private void Nearest(int n, Func<int, float> dist)
        {
            order.Clear();
            for (int i = 0; i < n; i++) order.Add(i);
            order.Sort((a, b) => dist(a).CompareTo(dist(b)));
        }

        private AudioSource[] Make(string stem, int n, float far)
        {
            var a = new AudioSource[n];
            for (int i = 0; i < n; i++)
            {
                var g = new GameObject(stem + i);
                g.transform.SetParent(transform, false);
                a[i] = BloomAudio.Setup(g.AddComponent<AudioSource>(), far * 0.05f, far);
                a[i].clip = BloomAudio.Clip(stem);
                a[i].loop = true;
                a[i].volume = 0f;
            }
            return a;
        }

        // loops glide to their pack rather than jumping, and fade instead of cutting
        private static void Drive(AudioSource a, bool on, Vector3 at, float volume, float pitch, Vector3 ear)
        {
            if (a == null || a.clip == null) return;
            if (on)
            {
                if (!a.isPlaying) { a.transform.position = at; a.time = UnityEngine.Random.Range(0f, a.clip.length * 0.9f); a.volume = 0f; a.Play(); }
                a.transform.position = (a.transform.position - at).sqrMagnitude > 250f * 250f ? at : Vector3.Lerp(a.transform.position, at, 0.5f);
                a.volume = Mathf.MoveTowards(a.volume, volume, 0.15f);
                a.pitch = Mathf.MoveTowards(a.pitch, pitch, 0.02f);
                BloomAudio.Muffle(a, Vector3.Distance(a.transform.position, ear), a.maxDistance);
            }
            else if (a.isPlaying)
            {
                a.volume = Mathf.MoveTowards(a.volume, 0f, 0.2f);
                if (a.volume <= 0f) a.Stop();
            }
        }

        private void Quiet()
        {
            foreach (var set in new[] { crowd, feet, wings }) if (set != null) foreach (var a in set) if (a != null && a.isPlaying) a.Stop();
        }
    }

    // ---------------- hooks into the game and the rest of TheBloom ----------------

    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    internal static class VoiceStartPatch
    {
        private static void Postfix(Unit __instance)
        {
            if (!Plugin.InGame || GameManager.IsHeadless) return;
            try
            {
                BloomVoice.On(__instance);
                // the mortar's glob and a thrown hive rock are heard leaving
                if (Plugin.Is(__instance, "Bloom_MortarGlob") && BloomAudio.Gate("mortarfire", 0.4f)) BloomAudio.Play("mortar_fire", __instance.transform.position, 1f, 3000f);
                if (Plugin.Is(__instance, "Bloom_HiveBoulder")) BloomAudio.Play("mortar_fire", __instance.transform.position, 1f, 5000f, 0.02f);
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Bloom sounds: " + ex.Message); }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.UnitDisabled))]
    internal static class VoiceDeathPatch
    {
        private static void Postfix(Unit __instance, bool nowDisabled)
        {
            if (nowDisabled && Plugin.InGame) BloomVoice.Of(__instance)?.Died();
        }
    }

    // runs on every client: the server's TakeDamage only runs on the host
    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.InvokeDamage))]
    internal static class VoicePainPatch
    {
        private static void Postfix(UnitPart __instance, float netPierceDamage, float netBlastDamage, float netFireDamage, float netImpactDamage)
        {
            var b = BloomVoice.Of(__instance.parentUnit);
            if (b != null) b.Hurt(netPierceDamage + netBlastDamage + netFireDamage + netImpactDamage);
        }
    }

    [HarmonyPatch(typeof(Turret), nameof(Turret.SetTarget), new[] { typeof(PersistentID), typeof(byte) })]
    internal static class VoiceTargetPatch
    {
        private static readonly AccessTools.FieldRef<Turret, Unit> owner = AccessTools.FieldRefAccess<Turret, Unit>("attachedUnit");
        private static readonly AccessTools.FieldRef<Turret, Unit> aim = AccessTools.FieldRefAccess<Turret, Unit>("target");

        private static void Postfix(Turret __instance)
        {
            var b = BloomVoice.Of(owner(__instance));
            if (b != null && !(b.unit is Building)) b.Target(aim(__instance));
        }
    }

    // the melee brain changing mood: a charge gets its roar
    [HarmonyPatch]
    internal static class VoiceMoodPatch
    {
        private static readonly AccessTools.FieldRef<Melee, GroundVehicle> self = AccessTools.FieldRefAccess<Melee, GroundVehicle>("self");

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Melee), "Go");

        private static void Postfix(Melee __instance, object[] __args)
        {
            if (__args.Length > 0 && __args[0] != null && __args[0].ToString() == "Charge") BloomVoice.Of(self(__instance))?.Charge();
        }
    }

    // a bite or ram that lands
    [HarmonyPatch]
    internal static class VoiceBitePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Melee), "Hit");

        private static void Postfix(Melee __instance, Vector3 way)
        {
            if (BloomAudio.Gate("bite" + __instance.GetInstanceID(), 0.3f)) BloomAudio.Play("bite", __instance.transform.position + way * 3f, 1f, 400f, 0.1f);
        }
    }

    [HarmonyPatch]
    internal static class VoiceStompPatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Melee), "Stomp");

        private static void Postfix(Melee __instance)
        {
            BloomAudio.Play("building_hurt", __instance.transform.position, 1f, 900f, 0.1f);
            BloomAudio.Play("heavy_step", __instance.transform.position, 1f, 900f, 0.05f);
        }
    }

    // how each creature or building arrives
    [HarmonyPatch]
    internal static class VoiceEmergePatch
    {
        private static readonly FieldInfo wayField = AccessTools.Field(typeof(Emerge), "way");
        private static readonly FieldInfo eggField = AccessTools.Field(typeof(Emerge), "egg");
        private static readonly FieldInfo hiveField = AccessTools.Field(typeof(Emerge), "hive");

        private static MethodBase TargetMethod() => AccessTools.Method(typeof(Emerge), "Begin");

        private static void Postfix(Emerge __instance)
        {
            if (__instance == null || GameManager.IsHeadless) return;
            try
            {
                string way = wayField.GetValue(__instance)?.ToString();
                var hive = hiveField.GetValue(__instance) as Transform;
                Vector3 at = hive != null ? hive.position : __instance.transform.position;
                switch (way)
                {
                    case "Egg":
                        var egg = eggField.GetValue(__instance) as GameObject;
                        if (egg != null)
                        {
                            var pop = egg.GetComponent<AudioSource>();
                            if (pop != null) { var c = BloomAudio.Pick("egg_burst"); if (c != null) { pop.clip = c; pop.outputAudioMixerGroup = BloomAudio.Mixer; pop.maxDistance = Mathf.Max(pop.maxDistance, 1500f); } }
                            egg.AddComponent<EggBeat>().Watch(__instance);
                        }
                        break;
                    case "Dig": if (BloomAudio.Gate("dig", 0.6f)) BloomAudio.Play("burrow_erupt", at, 0.9f, 1000f); break;
                    case "Pour":
                    case "Launch": if (BloomAudio.Gate("pour" + (hive != null ? hive.GetInstanceID() : 0), 1.2f)) BloomAudio.Play("spawn_burp", at, 0.9f, 900f); break;
                    case "Swim": if (BloomAudio.Gate("swim", 1f)) BloomAudio.Play("spawn_burp", at, 1f, 1500f, 0.15f); break;
                    case "Grow": BloomAudio.Play("burrow_erupt", at, 1f, 1500f, 0.1f); BloomAudio.Play("spawn_burp", at, 1f, 1500f); break;
                }
            }
            catch (Exception ex) { Plugin.Log.LogWarning("Bloom sounds (emerge): " + ex.Message); }
        }
    }

    /// <summary>A fast heartbeat inside an egg until it bursts.</summary>
    internal sealed class EggBeat : MonoBehaviour
    {
        private static readonly FieldInfo burstField = AccessTools.Field(typeof(Emerge), "burst");
        private Emerge mother;
        private AudioSource beat;

        internal void Watch(Emerge e)
        {
            mother = e;
            beat = BloomAudio.Loop(transform, "egg_loop", 0.8f, 500f);
        }

        private void Update()
        {
            if (beat == null) { Destroy(this); return; }
            if (mother == null || (bool)burstField.GetValue(mother)) { Destroy(beat.gameObject); Destroy(this); }
        }
    }

    [HarmonyPatch(typeof(Crumble), nameof(Crumble.Start))]
    internal static class CrumbleSoundPatch
    {
        private static void Postfix(bool __result, Vector3 centre, float reach)
        {
            if (__result) BloomAudio.Play("crumble", centre, Mathf.Clamp(0.5f + reach / 200f, 0.5f, 1f), Mathf.Clamp(reach * 12f, 800f, 3000f), 0.08f);
        }
    }

    // effects that fire many times a second get a token bucket and a distance limit
    internal static class Busy
    {
        private static readonly Dictionary<string, (float tokens, float last)> buckets = new Dictionary<string, (float tokens, float last)>();

        internal static bool Take(string key, float perSecond, float burst)
        {
            float now = Time.unscaledTime;
            if (!buckets.TryGetValue(key, out var b)) b = (burst, now);
            b.tokens = Mathf.Min(burst, b.tokens + (now - b.last) * perSecond);
            b.last = now;
            bool ok = b.tokens >= 1f;
            if (ok) b.tokens -= 1f;
            buckets[key] = b;
            return ok;
        }
    }

    [HarmonyPatch(typeof(Gore), nameof(Gore.Rockdust))]
    internal static class RubbleSoundPatch
    {
        private static void Postfix(Vector3 at, float size)
        {
            if (BloomAudio.Distance(at) < 1000f && Busy.Take("rubble", 5f, 3f)) BloomAudio.Play("rubble_dust", at, Mathf.Clamp(size / 12f, 0.3f, 1f), 1000f, 0.15f);
        }
    }

    [HarmonyPatch(typeof(Gore), nameof(Gore.Poof))]
    internal static class PoofSoundPatch
    {
        private static void Postfix(Vector3 at, float size)
        {
            if (BloomAudio.Distance(at) < 700f && Busy.Take("poof", 4f, 2f)) BloomAudio.Play("poof", at, Mathf.Clamp(size / 6f, 0.3f, 0.9f), 700f, 0.15f);
        }
    }

    // spit, spines and spores landing
    [HarmonyPatch(typeof(Gore), nameof(Gore.Splat))]
    internal static class SplatSoundPatch
    {
        private static void Postfix(Vector3 at, float size)
        {
            float d = BloomAudio.Distance(at);
            if (d > 1200f || !Busy.Take("splat", 8f, 4f)) return;
            BloomAudio.Play(size >= 6f ? "glob_impact" : "acid_hit", at, Mathf.Clamp(0.4f + size / 8f, 0.4f, 1f), size >= 6f ? 2500f : 1200f, 0.12f);
        }
    }
}
