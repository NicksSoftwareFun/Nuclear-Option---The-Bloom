using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace BloomProbe
{
    // Test tool only. With -bloompod: two Brawlers, one with the stock 30 mm pod and one with the anti-swarm pod, fire bursts of the same
    // length into the thickest part of the crowd. The guns are aimed by this script. Logs shells, kills and misses for each pod.
    [BepInPlugin("nick.nuclearoption.bloompod", "The Bloom Gun Pod Test TEST BUILD", "0.1.0")]
    public class PodFilm : BaseUnityPlugin
    {
        private class Shooter
        {
            public Aircraft plane; public Gun gun; public WeaponStation station; public Transform muzzle; public Quaternion rest; public Vector3 fix, miss; public int shells, hits, kills, burstHits, burstKills, bursts;
        }
        private static readonly Dictionary<Unit, Shooter> shooters = new Dictionary<Unit, Shooter>();
        private static Shooter firing;
        private static Vector3 mark; // map frame
        private Array pos; private Func<int, bool> alive; private System.Reflection.FieldInfo high, killed, count;
        private static Func<int> kills = () => 0;
        private Vector3 eye; private bool chase, rolling;
        private Type canvas; private float nextHide;

        private void Awake()
        {
            if (!Environment.GetCommandLineArgs().Contains("-bloompod")) { enabled = false; return; }
            Application.runInBackground = true;
            canvas = Type.GetType("UnityEngine.Canvas, UnityEngine.UIModule");
            new Harmony("nick.nuclearoption.bloompod").Patch(AccessTools.Method(typeof(BulletSim.Bullet), nameof(BulletSim.Bullet.TrajectoryTrace)),
                prefix: new HarmonyMethod(typeof(PodFilm), nameof(Before)) { priority = Priority.First }, postfix: new HarmonyMethod(typeof(PodFilm), nameof(After)) { priority = Priority.Last });
            StartCoroutine(Script());
        }

        private static void Before(BulletSim.Bullet __instance, out (int, bool) __state) => __state = (kills(), __instance.impacted);
        private static void After(BulletSim.Bullet __instance, Unit owner, (int, bool) __state)
        {
            if (owner == null || !shooters.TryGetValue(owner, out var s)) return;
            int n = kills() - __state.Item1;
            s.kills += n; s.burstKills += n;
            if (__state.Item2 || !__instance.impacted) return;
            s.hits++; s.burstHits++; s.miss += __instance.position.AsVector3() - mark;
        }

        private Vector3 Crowd()
        {
            // the creature with the most others within 25 m, out of a sample
            var all = new List<Vector3>();
            int top = (int)high.GetValue(null);
            for (int i = 0; i < top; i++) if (alive(i)) all.Add((Vector3)pos.GetValue(i));
            if (all.Count == 0) return Vector3.zero;
            Vector3 best = all[0]; int most = -1;
            for (int k = 0; k < 60; k++)
            {
                var c = all[UnityEngine.Random.Range(0, all.Count)];
                int n = all.Count(p => (p - c).sqrMagnitude < 625f);
                if (n > most) { most = n; best = c; }
            }
            return best;
        }

        private IEnumerator Script()
        {
            while (GameManager.gameState != GameState.SinglePlayer) yield return null;
            var t = AccessTools.TypeByName("TheBloom.Swarm.Swarm");
            if (t == null) { Logger.LogError("POD no swarm plugin"); yield break; }
            pos = (Array)AccessTools.Field(t, "Pos").GetValue(null);
            alive = (Func<int, bool>)Delegate.CreateDelegate(typeof(Func<int, bool>), AccessTools.Method(t, "IsAlive"));
            high = AccessTools.Field(t, "HighWater"); killed = AccessTools.Field(t, "TotalKilled"); count = AccessTools.Field(t, "AliveCount");
            kills = () => (int)killed.GetValue(null);
            yield return new WaitForSeconds(5f);
            foreach (var a in UnitRegistry.allUnits.OfType<Aircraft>().ToList())
            {
                var g = a.GetComponentsInChildren<Gun>().FirstOrDefault(x => x.info != null && x.info.weaponName.EndsWith("30mm Rotary Cannon"));
                Logger.LogInfo($"POD {a.UniqueName}: guns {string.Join(", ", a.GetComponentsInChildren<Gun>().Select(x => x.info?.weaponName))}, stations {string.Join(", ", a.weaponStations.Select(w => w.WeaponInfo?.shortName + " " + w.Ammo))}");
                if (g == null) continue;
                var m = ((Transform[])AccessTools.Field(typeof(Gun), "muzzles").GetValue(g))[0];
                shooters[a] = new Shooter { plane = a, gun = g, muzzle = m, rest = m.localRotation, station = a.weaponStations.FirstOrDefault(w => w.WeaponInfo == g.info) };
            }
            while ((int)count.GetValue(null) < 250) yield return new WaitForSeconds(1f);
            rolling = true;
            for (int n = 0; n < 40; n++)
            {
                foreach (var s in shooters.Values.ToList())
                {
                    float until = Time.time + 25f; bool ready = false;
                    while (Time.time < until && !ready)
                    {
                        if (s.plane == null || s.plane.disabled || s.station == null || s.station.Ammo < 50) break;
                        mark = Crowd();
                        Vector3 to = mark - s.plane.transform.position.ToGlobalPosition().AsVector3();
                        ready = mark != Vector3.zero && to.magnitude > 500f && to.magnitude < 2200f && Vector3.Angle(to, s.plane.transform.forward) < 60f && to.normalized.y < -0.08f;
                        if (!ready) yield return new WaitForSeconds(0.5f);
                    }
                    if (!ready) continue;
                    Vector3 side = Vector3.Cross(Vector3.up, mark - s.plane.transform.position.ToGlobalPosition().AsVector3()).normalized;
                    eye = mark + side * 75f + Vector3.up * 28f; chase = n % 4 == 3;
                    yield return new WaitForSeconds(0.7f);
                    int ammo = s.station.Ammo; float range = (mark - s.plane.transform.position.ToGlobalPosition().AsVector3()).magnitude;
                    s.burstHits = s.burstKills = 0; s.miss = Vector3.zero; firing = s;
                    if (SideCam.On) SideCam.Name("burst " + s.plane.UniqueName);
                    int before = (int)count.GetValue(null);
                    yield return new WaitForSeconds(1f);
                    firing = null;
                    yield return new WaitForSeconds(4f);
                    int shot = ammo - s.station.Ammo; s.shells += shot; s.bursts++;
                    Vector3 off = s.burstHits > 0 ? s.miss / s.burstHits : Vector3.zero;
                    if (off.magnitude < 200f) s.fix -= off * 0.7f;
                    Logger.LogInfo($"POD {DateTime.Now:HH:mm:ss} {s.plane.UniqueName} burst {s.bursts}: {shot} shells from {range:0} m, {s.burstHits} landed, {s.burstKills} kills, mean miss {off.magnitude:0} m, crowd {before} | so far {s.shells} shells {s.kills} kills | {1f / Time.smoothDeltaTime:0} FPS");
                }
                if (shooters.Values.All(s => s.plane == null || s.plane.disabled || s.station == null || s.station.Ammo < 50)) break;
            }
            Logger.LogInfo("POD done: " + string.Join(" | ", shooters.Values.Select(s => $"{s.gun?.info?.weaponName}: {s.shells} shells, {s.kills} kills")));
        }

        private void FixedUpdate()
        {
            var s = firing;
            foreach (var o in shooters.Values) if (o != s && o.muzzle != null) o.muzzle.localRotation = o.rest;
            if (s == null || s.plane == null || s.muzzle == null) return;
            Vector3 to = (mark + s.fix) - s.muzzle.position.ToGlobalPosition().AsVector3(), own = s.plane.rb != null ? s.plane.rb.linearVelocity : Vector3.zero;
            float t = to.magnitude / (s.gun.info.muzzleVelocity * 0.85f + own.magnitude * 0.7f);
            s.muzzle.rotation = Quaternion.LookRotation(to / t - own + Vector3.up * 4.9f * t);
        }

        private void Update()
        {
            if (firing != null && firing.plane != null) firing.station.Fire(firing.plane, null);
        }

        private void LateUpdate()
        {
            if (!rolling || CameraStateManager.i == null || CameraStateManager.i.mainCamera == null) return;
            if (!SideCam.On && Time.unscaledTime > nextHide)
            {
                nextHide = Time.unscaledTime + 0.25f;
                foreach (var c in FindObjectsByType(canvas, FindObjectsSortMode.None).Cast<Behaviour>()) if (c.enabled && Convert.ToInt32(canvas.GetProperty("renderMode").GetValue(c)) != 2) c.enabled = false;
            }
            Vector3 at = new GlobalPosition(mark).ToLocalPosition(), e = new GlobalPosition(eye).ToLocalPosition();
            if (chase && firing != null && firing.plane != null) e = firing.plane.transform.position - (at - firing.plane.transform.position).normalized * 26f + Vector3.up * 7f;
            if (Physics.Raycast(e + Vector3.up * 200f, Vector3.down, out var h, 600f, PhysicsLayers.StaticsMask) && e.y < h.point.y + 6f) e.y = h.point.y + 6f;
            if (SideCam.On) { SideCam.Place(e, Quaternion.LookRotation(at - e), 50f); return; }
            var cam = CameraStateManager.i.mainCamera;
            cam.transform.SetPositionAndRotation(e, Quaternion.LookRotation(at - e));
            cam.fieldOfView = 50f;
        }
    }
}
