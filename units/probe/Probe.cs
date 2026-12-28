using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. Start the game with -bloomprobe: writes a unit log and takes pictures of the Bloom demo without anyone at the controls.
    [BepInPlugin("nick.nuclearoption.bloomprobe", "The Bloom Probe TEST BUILD", "0.1.0")]
    [DefaultExecutionOrder(32000)]
    public class Probe : BaseUnityPlugin
    {
        private const string Out = "X:/Nuclear Option Mods/TheBloom/captures/run/";
        private readonly HashSet<Unit> known = new HashSet<Unit>();
        private readonly Dictionary<Unit, Vector3> last = new Dictionary<Unit, Vector3>();
        private bool drive;
        private Vector3 eye;
        private GlobalPosition spot;
        private Quaternion look;
        private float fov = 50f;
        private int shot;

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloomprobe")) { enabled = false; return; }
            Application.runInBackground = true;
            Directory.CreateDirectory(Out);
            var h = new Harmony("nick.nuclearoption.bloomprobe");
            h.Patch(AccessTools.Method(typeof(UnitPart), "TakeDamage"), prefix: new HarmonyMethod(typeof(Probe), nameof(Hit)));
            h.Patch(AccessTools.Method(typeof(Gun), "SpawnBullet"), postfix: new HarmonyMethod(typeof(Probe), nameof(Shot)));
            StartCoroutine(Watch());
            if (!Environment.GetCommandLineArgs().Contains("-bloomfilm") && !Environment.GetCommandLineArgs().Contains("-bloomflood") && !Environment.GetCommandLineArgs().Contains("-bloompod")) StartCoroutine(Pictures()); // the film camera and the picture camera must not fight over the view
        }

        private static bool Ready => MissionManager.IsRunning && UnitRegistry.allUnits.Any(u => u != null && u.definition != null && u.definition.jsonKey.StartsWith("Bloom_"));

        private static readonly Dictionary<string, float[]> hits = new Dictionary<string, float[]>();
        private static void Hit(UnitPart __instance, float pierceDamage, float blastDamage, float amountAffected, PersistentID dealerID)
        {
            string from = "?";
            if (UnitRegistry.TryGetUnit(dealerID, out var d) && d != null && d.definition != null) from = d.definition.jsonKey;
            string k = from + ">" + (__instance.parentUnit != null && __instance.parentUnit.definition != null ? __instance.parentUnit.definition.jsonKey : "?");
            if (!hits.TryGetValue(k, out var v)) hits[k] = v = new float[3];
            v[0]++; v[1] = Mathf.Max(v[1], pierceDamage); v[2] = Mathf.Max(v[2], blastDamage * amountAffected);
        }

        private IEnumerator Watch()
        {
            while (true)
            {
                yield return new WaitForSeconds(1f);
                if (!Ready) { known.Clear(); last.Clear(); continue; }
                var sb = new StringBuilder();
                foreach (var u in UnitRegistry.allUnits.ToArray())
                {
                    if (u == null || u.definition == null || !known.Add(u)) continue;
                    var c = u;
                    sb.Append($"\n+ {T()} {Name(c)} {(c.NetworkHQ != null ? c.NetworkHQ.faction.factionName : "none")} at {c.GlobalPosition().AsVector3():F0}");
                    c.onDisableUnit += d => Logger.LogInfo($"- {T()} {Name(d)} disabled at {d.GlobalPosition().AsVector3():F0}");
                }
                if ((int)Time.timeSinceLevelLoad % 3 == 0)
                    foreach (var u in UnitRegistry.allUnits)
                        if (u is Aircraft a && !a.disabled && a.rb != null && a.definition != null && (a.definition.jsonKey.StartsWith("Bloom_") || a.definition.jsonKey == "AttackHelo1") && !a.definition.jsonKey.EndsWith("Carrier"))
                        {
                            var rs = a.GetComponentsInChildren<RotorShaft>();
                            sb.Append($"\n~ {T()} {Name(a)} {a.GlobalPosition().AsVector3():F0} agl{a.radarAlt:0} v{a.speed:0} vy{a.rb.linearVelocity.y:0} up{a.transform.up.y:0.00} thr{a.GetInputs().throttle:0.00} rpm {string.Join(",", rs.Select(r => r.GetRPM().ToString("0")))} lost{a.partDamageTracker?.GetDetachedRatio():0.00} hp {string.Join(",", a.partLookup.Where(p => p != null && p.hitPoints < 100f).Take(8).Select(p => p.name + ":" + p.hitPoints.ToString("0")))} {(a.pilots != null && a.pilots.Length > 0 && a.pilots[0] != null ? a.pilots[0].currentState?.GetType().Name + "/" + a.pilots[0].currentState?.stateDisplayName : "")}");
                        }
                if ((int)Time.timeSinceLevelLoad % 10 == 0)
                {
                    sb.Append($"\n= {T()} fps {1f / Time.smoothDeltaTime:0}");
                    sb.Append("\n   hits (count, max pierce, max blast): " + string.Join("; ", hits.Select(p => $"{p.Key} {p.Value[0]:0},{p.Value[1]:0},{p.Value[2]:0}")));
                    sb.Append("\n   shots: " + string.Join("; ", shots.Select(p => p.Key + " " + p.Value)));
                    foreach (var u in UnitRegistry.allUnits.Where(u => u is Ship && u.definition != null)) sb.Append($"\n   {Name(u)}{(u.disabled ? " dead" : "")} {u.GlobalPosition().AsVector3():F0} v{u.speed:0} tilt{Vector3.Angle(u.transform.up, Vector3.up):0} hp {string.Join(",", ((Ship)u).criticalParts.Where(p => p != null).Select(p => p.hitPoints.ToString("0")))}");
                    sb.Append("\n   aims: " + string.Join("; ", FindObjectsByType<Turret>(FindObjectsSortMode.None).Where(t => t.GetAttachedUnit() != null && !t.GetAttachedUnit().disabled && t.GetTarget() != null).GroupBy(t => t.GetAttachedUnit().definition.jsonKey + ">" + t.GetTarget().definition.jsonKey).Select(x => x.Key + " x" + x.Count())));
                    foreach (var g in UnitRegistry.allUnits.Where(u => u is GroundVehicle && !u.disabled).GroupBy(u => u.definition.jsonKey))
                    {
                        sb.Append($"\n   {g.Key} x{g.Count()}:");
                        foreach (var u in g.Take(6))
                        {
                            Physics.Raycast(u.transform.position + Vector3.up * 0.1f, Vector3.down, out var h, 50f, PhysicsLayers.StaticsMask);
                            var p = u.GlobalPosition().AsVector3();
                            float moved = last.TryGetValue(u, out var q) ? (p - q).magnitude / 10f : 0f;
                            last[u] = p;
                            sb.Append($" [{p.x:0},{p.z:0} v{u.speed:0.0} avg{moved:0.0} h{h.distance:0.00} tilt{Vector3.Angle(u.transform.up, Vector3.up):0}]");
                        }
                    }
                }
                if (sb.Length > 0) Logger.LogInfo(sb.ToString());
            }
        }

        private static readonly Dictionary<string, int> shots = new Dictionary<string, int>();
        private static void Shot(Gun __instance)
        {
            if (__instance.info == null || !__instance.name.Contains("_")) return;
            shots.TryGetValue(__instance.name, out int n);
            shots[__instance.name] = n + 1;
        }
        private static string T() => Time.timeSinceLevelLoad.ToString("0.0");
        private static string Name(Unit u) => u.definition.jsonKey + "#" + u.persistentID;
        private static Unit First(string key, System.Random r = null)
        {
            var l = UnitRegistry.allUnits.Where(u => u != null && !u.disabled && u.definition != null && u.definition.jsonKey == key).ToList();
            return l.Count == 0 ? null : r == null ? l[0] : l[r.Next(l.Count)];
        }

        private IEnumerator Pictures()
        {
            var rnd = new System.Random(4);
            int turn = 0;
            while (true)
            {
                if (!Ready || GameplayUIOpen()) { drive = false; yield return new WaitForSecondsRealtime(1f); continue; }
                Unit rock = First("Bloom_HiveBoulder"), reef = First("Bloom_Reef"), hive = First("Bloom_Hive");
                if (rock != null)
                {
                    for (int i = 0; i < 9 && rock != null && !rock.disabled; i++)
                    {
                        for (float t = 0; t < 1f && rock != null && !rock.disabled; t += Time.deltaTime) { Aim(rock, new Vector3(-0.8f, 0.15f, 0.6f), 45f, 45f); yield return null; }
                        if (rock != null) Aim(rock, new Vector3(-0.8f, 0.15f, 0.6f), 45f, 45f);
                        yield return Snap("boulder", 0f);
                        yield return new WaitForSeconds(2.5f);
                    }
                    continue;
                }
                if (hive == null)
                {
                    if (reef != null) { Aim(reef, new Vector3(-0.75f, 0.2f, 0.65f), 900f, 50f, 90f); yield return Snap("reef", 1f); }
                    yield return new WaitForSeconds(0.6f);
                    continue;
                }
                string[] order = { "Bloom_Hive", "Bloom_Skitter", "Bloom_Lobber", "MBT1", "Bloom_Skitter", "Bloom_Ironback", "wide", "Bloom_Matron", "Bloom_Skitter" };
                string key = order[turn++ % order.Length];
                if (key == "Bloom_Hive") Aim(hive, new Vector3(0.45f, 0.22f, 0.9f), 62f, 50f, 4f);
                else if (key == "wide") Aim(hive, new Vector3(0.15f, 0.35f, 1f), 260f, 45f, 0f);
                else
                {
                    var u = First(key, rnd);
                    if (u == null) continue;
                    float size = key == "Bloom_Matron" ? 24f : key == "Bloom_Ironback" ? 15f : key == "MBT1" ? 26f : 11f;
                    float side = rnd.NextDouble() < 0.5 ? -1f : 1f;
                    drive = true;
                    for (float t = 0; t < 0.9f && u != null && !u.disabled; t += Time.deltaTime) { Aim(u, new Vector3(side * 0.8f, 0.18f, key == "MBT1" ? -0.9f : 0.7f), size, 50f, key == "Bloom_Matron" ? 1.5f : 0.3f); yield return null; }
                    yield return Snap(key.Replace("Bloom_", ""), 0.05f);
                    continue;
                }
                yield return Snap(key.Replace("Bloom_", ""), 1f);
                yield return new WaitForSeconds(1.5f);
            }
        }

        private static bool GameplayUIOpen() => CameraStateManager.i == null || CameraStateManager.i.mainCamera == null || Time.timeSinceLevelLoad < 8f;

        private void Aim(Unit u, Vector3 dir, float dist, float f, float up = 0f)
        {
            Vector3 c = u.transform.position + Vector3.up * up, d = u.transform.TransformDirection(dir.normalized);
            d.y = dir.normalized.y;
            eye = c + d * dist;
            if (Physics.Raycast(eye + Vector3.up * 60f, Vector3.down, out var h, 200f, PhysicsLayers.StaticsMask) && eye.y < h.point.y + 1.2f) eye.y = h.point.y + 1.2f;
            look = Quaternion.LookRotation(c - eye);
            fov = f;
            spot = eye.ToGlobalPosition(); // the world origin moves with the camera, so a local position would run away
            drive = true;
        }

        private void LateUpdate() { SideCam.Calm(); Hold(); }

        private void Hold()
        {
            if (!drive || CameraStateManager.i == null) return;
            var cam = CameraStateManager.i.mainCamera;
            cam.transform.SetPositionAndRotation(spot.ToLocalPosition(), look);
            cam.fieldOfView = fov;
        }

        private IEnumerator Snap(string name, float settle)
        {
            if (settle > 0f) yield return new WaitForSeconds(settle);
            var canvas = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            var ui = FindObjectsByType(canvas, FindObjectsSortMode.None).Cast<Behaviour>().Where(c => c.enabled && Convert.ToInt32(canvas.GetProperty("renderMode").GetValue(c)) != 2).ToList();
            foreach (var c in ui) c.enabled = false;
            yield return new WaitForEndOfFrame();
            var t = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes($"{Out}{shot++:000}_{Time.timeSinceLevelLoad:000}_{name}.jpg", t.EncodeToJPG(80));
            Destroy(t);
            foreach (var c in ui) if (c != null) c.enabled = true;
        }
    }
}
