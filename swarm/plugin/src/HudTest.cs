using System;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>Test tool (flag -bloomhudtest): opens the Bloom menu, drops a hive rock and opens the Gameplay settings page with pictures, no input needed.</summary>
    internal static class HudTest
    {
        private static readonly bool on = Array.IndexOf(Environment.GetCommandLineArgs(), "-bloomhudtest") >= 0;
        private static float t0 = -1f;
        private static int step;
        private static float nextRockLog;
        private static string dir;

        public static void Tick()
        {
            if (!on) return;
            if (!MissionManager.IsRunning || Datum.origin == null) { t0 = -1f; step = 0; return; }
            if (t0 < 0f) { t0 = Time.time; dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "BloomFrames", "hudtest"); Directory.CreateDirectory(dir); }
            float t = Time.time - t0;
            try
            {
                if (step == 0 && t > 20f) { Settings.MenuVisible.Value = true; BloomMenu.settingsPage = false; Log("menu shown"); step++; }
                else if (step == 1 && t > 22f) { Shot("menu_main"); step++; }
                else if (step == 2 && t > 24f) { BloomMenu.settingsPage = true; step++; }
                else if (step == 3 && t > 26f) { Shot("menu_settings"); BloomMenu.settingsPage = false; step++; }
                else if (step == 4 && t > 30f)
                {
                    Vector3 g = HiveDrop.TestTarget();
                    Log($"placing at ({g.x:0},{g.y:0},{g.z:0})");
                    HiveDrop.TestPlace(g);
                    step++;
                }
                else if (step == 5 && t > 32f) { Shot("ring"); step++; }
                else if (step == 6 && t > 34f) { HiveDrop.TestDrop(); nextRockLog = 0f; step++; }
                else if (step == 7)
                {
                    if (Time.time > nextRockLog) { nextRockLog = Time.time + 2f; Log("rock " + HiveDrop.TestState()); }
                    if (t > 42f && t < 42.1f) Shot("rock_falling");
                    if (t > 60f) { Shot("after_rock"); step++; }
                }
                else if (step == 8 && t > 62f) { SettingsCheck(); step++; }
                else if (step == 9 && t > 64f) { Shot("settings_page"); Log("done"); step++; }
            }
            catch (Exception ex) { Log("step " + step + " failed: " + ex); step++; }
        }

        private static void SettingsCheck()
        {
            SettingsMenu menu = null;
            foreach (SettingsMenu m in Resources.FindObjectsOfTypeAll<SettingsMenu>()) if (m.gameObject.scene.IsValid()) { menu = m; break; }
            if (menu == null) { Log("no SettingsMenu in the scene"); return; }
            SettingsMenuButton gp = null;
            foreach (SettingsMenuButton b in Resources.FindObjectsOfTypeAll<SettingsMenuButton>())
            {
                if (!b.gameObject.scene.IsValid()) continue;
                Log($"settings button '{b.name}' prefab '{(b.MenuPrefab != null ? b.MenuPrefab.name : "-")}'");
                string w = (b.name + " " + (b.MenuPrefab != null ? b.MenuPrefab.name : "")).ToLowerInvariant();
                if (w.Contains("gameplay")) gp = b;
            }
            if (gp == null) { Log("no gameplay button"); return; }
            Transform t = menu.transform;
            while (t != null) { if (!t.gameObject.activeSelf) { t.gameObject.SetActive(true); } t = t.parent; }
            menu.OpenMenu(gp);
            GameObject sub = Traverse.Create(menu).Field("currentSubmenu").GetValue<GameObject>();
            Transform row = sub != null ? FindDeep(sub.transform, "BloomMenuToggle") : null;
            Log(row != null ? $"Bloom menu switch found under '{row.parent.name}', active {row.gameObject.activeInHierarchy}" : "Bloom menu switch NOT found");
        }

        private static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t) { Transform f = FindDeep(c, name); if (f != null) return f; }
            return null;
        }

        private static void Shot(string name) { string p = Path.Combine(dir, name + ".png"); ScreenCapture.CaptureScreenshot(p); Log("picture " + p); }
        private static void Log(string s) => SwarmPlugin.Log.LogInfo("HUDTEST " + s);
    }
}
