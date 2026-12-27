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
        private static bool fallShot, landShot;

        public static void Tick()
        {
            if (!on) return;
            if (!MissionManager.IsRunning || Datum.origin == null) { t0 = -1f; step = 0; return; }
            if (t0 < 0f) { t0 = Time.time; fallShot = landShot = false; dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "BloomFrames", "hudtest"); Directory.CreateDirectory(dir); }
            float t = Time.time - t0;
            try
            {
                if (step == 0 && t > 20f) { Settings.MenuVisible.Value = true; BloomMenu.settingsPage = false; Log("menu shown"); step++; }
                else if (step == 1 && t > 22f) { Shot("menu_main"); step++; }
                else if (step == 2 && t > 24f) { BloomMenu.settingsPage = true; step++; }
                else if (step == 3 && t > 26f) { Shot("menu_settings"); step++; }
                else if (step == 4 && t > 30f)
                {
                    BloomMenu.settingsPage = false;
                    Vector3 g = HiveDrop.TestTarget();
                    Log($"placing at ({g.x:0},{g.y:0},{g.z:0})");
                    HiveDrop.TestPlace(g);
                    step++;
                }
                else if (step == 5 && t > 32f) { Shot("ring"); ShotAt("ring_view", HiveDrop.TestRingCentre(), 700f); step++; }
                else if (step == 6 && t > 34f) { HiveDrop.TestDrop(); nextRockLog = 0f; step++; }
                else if (step == 7)
                {
                    if (Time.time > nextRockLog) { nextRockLog = Time.time + 2f; Log("rock " + HiveDrop.TestState()); }
                    if (t > 42f && !fallShot) { fallShot = true; Shot("rock_falling"); ShotAt("rock_view", HiveDrop.TestRingCentre(), 1100f); }
                    if (t > 50.5f && !landShot) { landShot = true; ShotAt("rock_landing", HiveDrop.TestRingCentre(), 700f); }
                    if (t > 60f) { Shot("after_rock"); step++; }
                }
                else if (step == 8 && t > 62f) { OpenSettings(); step++; }
                else if (step == 9 && t > 64f) { SettingsCheck(); step++; }
                else if (step == 10 && t > 66f) { Shot("settings_page"); CloseSettings(); Log("done"); step++; }
            }
            catch (Exception ex) { Log("step " + step + " failed: " + ex); step++; }
        }

        private static GameObject openedMenu;

        /// <summary>Opens the game's settings menu the way the in-mission menu's Settings button does.</summary>
        private static void OpenSettings()
        {
            GameplayUI ui = SceneSingleton<GameplayUI>.i;
            if (GameAssets.i == null || GameAssets.i.settingsMenu == null || ui == null || ui.menuCanvas == null) { Log("cannot open settings: no GameAssets or menu canvas"); return; }
            openedMenu = UnityEngine.Object.Instantiate(GameAssets.i.settingsMenu, ui.menuCanvas.transform);
            ui.menuCanvas.enabled = true;
            Log("settings menu opened");
        }

        private static void CloseSettings()
        {
            if (openedMenu == null) return;
            SettingsMenu m = openedMenu.GetComponent<SettingsMenu>();
            if (m != null) m.CloseSettingsMenu(); else UnityEngine.Object.Destroy(openedMenu);
        }

        private static void SettingsCheck()
        {
            SettingsMenu menu = openedMenu != null ? openedMenu.GetComponentInChildren<SettingsMenu>(true) : null;
            if (menu == null) foreach (SettingsMenu m in Resources.FindObjectsOfTypeAll<SettingsMenu>()) if (m.gameObject.scene.IsValid()) { menu = m; break; }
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

        /// <summary>Picture from a camera of our own, looking at a spot from the south-west and above.</summary>
        private static void ShotAt(string name, Vector3 g, float dist)
        {
            Camera main = Camera.main;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) main = csm.mainCamera;
            var go = new GameObject("HudTestCam");
            var cam = go.AddComponent<Camera>();
            if (main != null) cam.CopyFrom(main);
            Vector3 target = g + Datum.originPosition;
            go.transform.position = target + new Vector3(-0.55f, 0.45f, -0.7f).normalized * dist;
            go.transform.LookAt(target + Vector3.up * 150f);
            cam.fieldOfView = 55f; cam.farClipPlane = 30000f; cam.nearClipPlane = 1f;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            RenderTexture.active = prev;
            cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.Destroy(tex); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(go);
            Log("picture " + name + " (own camera)");
        }

        private static void Shot(string name) { string p = Path.Combine(dir, name + ".png"); ScreenCapture.CaptureScreenshot(p); Log("picture " + p); }
        private static void Log(string s) => SwarmPlugin.Log.LogInfo("HUDTEST " + s);
    }
}
