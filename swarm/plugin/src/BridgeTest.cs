using System;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Living bridge test run (launch flag -bloombridgetest [seconds], Heartland). Makes a bridge site on the strait under
    /// the South Boscali road bridge, sends packs from the south bank towards the airport, films the build with the hidden
    /// film camera, then shoots a few bodies out (break and refill) and later a third of them (collapse). Writes
    /// BRIDGETEST lines to the log every 5 s.
    /// </summary>
    internal static class BridgeTest
    {
        private static readonly Vector3 Airport = new Vector3(-9895f, 137f, -6310f);
        private static readonly Vector3 RoadSouth = new Vector3(-7009f, 78f, -10819f);
        private static readonly Vector3 RoadNorth = new Vector3(-8125f, 68f, -7887f);

        private static bool on;
        private static float duration = 600f;
        private static int stage;
        private static float start, nextWave, nextLog, completeAt = -1f, breakAt = -1f, collapseAt = -1f, nextShot;
        private static BridgeSite site;
        private static int shot;

        static BridgeTest()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-bloombridgetest");
            if (i < 0) return;
            on = true;
            if (i + 1 < args.Length && float.TryParse(args[i + 1], out float d)) duration = Mathf.Clamp(d, 60f, 1800f);
        }

        public static void Tick()
        {
            if (!on || stage == 3) return;
            if (!MissionManager.IsRunning || Datum.origin == null || Time.timeSinceLevelLoad < 8f) return;
            float now = Time.time;
            if (stage == 0)
            {
                FactionHQ boscali = FactionRegistry.HqFromName("Boscali");
                if (boscali != null) { Targets.ForcedHQ = boscali; Targets.Refresh(); }
                Vector3 d = RoadNorth - RoadSouth; d.y = 0f; d.Normalize();
                site = LivingBridges.TestSite(RoadSouth - d * 400f, RoadNorth + d * 400f);
                if (site == null) { SwarmPlugin.Log.LogInfo("BRIDGETEST no site, stopping"); stage = 3; return; }
                LivingBridges.PreferBridges = true;
                Settings.CapOverride = 9000;
                start = now; nextWave = now; nextLog = now + 5f; nextShot = now;
                stage = 1;
                Recorder.Start();
                SwarmPlugin.Log.LogInfo($"BRIDGETEST start: site {site.Id} span {site.Span:0} m, {site.Total} bodies, A ({site.A.x:0},{site.A.y:0},{site.A.z:0}) B ({site.B.x:0},{site.B.y:0},{site.B.z:0}) water {site.WaterY:0.0}");
                return;
            }
            float t = now - start;
            // Packs from the south bank, heading for the airport across the water.
            if (now >= nextWave && t < duration - 60f)
            {
                nextWave = now + 20f;
                Vector3 bank = site.A - site.Dir * 250f;
                int made = Director.SpawnPacks(bank, 4, 150, true, Airport, Settings.RunSpeed.Value);
                SwarmPlugin.Log.LogInfo($"BRIDGETEST wave at {t:0} s: {made} spawned");
            }
            if (site.Removed) { SwarmPlugin.Log.LogInfo("BRIDGETEST site was removed"); Finish(); return; }
            if (site.Complete && completeAt < 0f) { completeAt = now; breakAt = now + 25f; SwarmPlugin.Log.LogInfo($"BRIDGETEST complete at {t:0} s"); }
            if (breakAt > 0f && now >= breakAt)
            {
                breakAt = -1f;
                int k = LivingBridges.TestKill(site, 5);
                collapseAt = now + 45f;
                SwarmPlugin.Log.LogInfo($"BRIDGETEST killed {k} bodies at {t:0} s: complete={site.Complete} holes={site.Holes}");
            }
            if (collapseAt > 0f && now >= collapseAt)
            {
                collapseAt = -1f;
                int want = Mathf.CeilToInt(site.Total * Settings.BridgeCollapseShare.Value) + 2;
                int k = LivingBridges.TestKill(site, want);
                SwarmPlugin.Log.LogInfo($"BRIDGETEST collapse shot {k} bodies at {t:0} s: filled={site.Filled} collapses={site.Collapses}");
            }
            Film(now);
            if (now >= nextLog)
            {
                nextLog = now + 5f;
                int via = 0, waiting = 0;
                foreach (Pack p in Director.Packs) { if (p.ViaSite == site) via++; if (p.BridgeSite == site) waiting++; }
                Vector3 front = LivingBridges.Front(site);
                SwarmPlugin.Log.LogInfo($"BRIDGETEST t={t:0} fps={1000f / Mathf.Max(1f, Director.FrameMs):0} alive={Swarm.AliveCount} packs={Director.Packs.Count} filled={site.Filled}/{site.Total} crawling={site.Crawling} holes={site.Holes} complete={site.Complete} onDeck={LivingBridges.OnDeckCount(site)} front={Vector3.Distance(front, new Vector3(site.A.x, site.WaterY, site.A.z)):0} m packsWaiting={waiting} packsVia={via} killed={LivingBridges.KilledInBridges} collapseKills={LivingBridges.CollapseKills} patched={LivingBridges.Patched} probes={LivingBridges.ProbeCount} sim={Director.SimMs:0.0} ms");
            }
            if (t > duration) Finish();
        }

        // Shots: the near bank from above, the building front from the side, the whole span from high up.
        private static void Film(float now)
        {
            if (now < nextShot) return;
            nextShot = now + 0.05f;
            Vector3 o = Datum.originPosition;
            int which = Mathf.FloorToInt((now - start) / 20f) % 3;
            Vector3 eye, look;
            if (which == 0) { look = site.A + site.Dir * 60f; eye = site.A - site.Dir * 120f + site.Right * 90f + Vector3.up * 70f; }
            else if (which == 1) { look = LivingBridges.Front(site); eye = look - site.Dir * 60f + site.Right * 70f + Vector3.up * 30f; eye.y = Mathf.Max(eye.y, site.WaterY + 25f); }
            else { look = (site.A + site.B) * 0.5f; eye = look - site.Right * (site.Span * 0.6f) + Vector3.up * (site.Span * 0.35f + 80f); }
            if (which != shot) shot = which;
            FilmCam.Place(eye + o, Quaternion.LookRotation(look - eye), 50f);
        }

        private static void Finish()
        {
            stage = 3;
            Recorder.Stop();
            LivingBridges.PreferBridges = false;
            SwarmPlugin.Log.LogInfo($"BRIDGETEST DONE frames {Recorder.Frames} in {Recorder.Folder}; bridges built {LivingBridges.BridgesBuilt}, collapsed {LivingBridges.BridgesCollapsed}, killed in bridges {LivingBridges.KilledInBridges}");
        }
    }
}
