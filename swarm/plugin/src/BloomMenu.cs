using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// The Bloom menu: a draggable window with live numbers, a hive rock drop and a settings page with sliders for
    /// testing values and keeping the frame rate up. Shown or hidden from the game's gameplay settings ("Bloom menu").
    /// </summary>
    internal static class BloomMenu
    {
        private static Rect win = new Rect(40f, 120f, 360f, 10f);
        internal static bool settingsPage;
        private static Vector2 scroll;
        private static GUIStyle title, label, small, button, toggle, window;
        private static Texture2D bg, btnBg, btnHover;
        private const int WinId = 0xB100;

        public static bool MouseOverWindow()
        {
            if (!Visible) return false;
            Vector2 m = Input.mousePosition; m.y = Screen.height - m.y;
            return win.Contains(m);
        }

        public static bool Visible => Settings.MenuVisible != null && Settings.MenuVisible.Value;

        public static void Draw()
        {
            if (!Visible || Recorder.Recording) return;
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) return;
            // In flight the game hides and locks the mouse. Holding Left Alt frees it to use the menu or place the hive rock.
            if (Input.GetKey(KeyCode.LeftAlt)) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            Styles();
            win.height = settingsPage ? 560f : 300f;
            win = GUILayout.Window(WinId, win, Window, "", window);
            win.x = Mathf.Clamp(win.x, 0f, Screen.width - 60f);
            win.y = Mathf.Clamp(win.y, 0f, Screen.height - 30f);
        }

        private static void Styles()
        {
            if (title != null && bg != null) return;
            // Solid dark panel with white text: the default skin's grey on grey was hard to read over terrain and sky.
            bg = Solid(new Color(0.07f, 0.06f, 0.09f, 0.95f));
            btnBg = Solid(new Color(0.22f, 0.17f, 0.27f, 1f));
            btnHover = Solid(new Color(0.36f, 0.24f, 0.45f, 1f));
            window = new GUIStyle(GUI.skin.window) { padding = new RectOffset(10, 10, 8, 10) };
            window.normal.background = bg; window.onNormal.background = bg;
            title = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold };
            title.normal.textColor = new Color(1f, 0.69f, 0.25f);
            label = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            label.normal.textColor = Color.white;
            small = new GUIStyle(GUI.skin.label) { fontSize = 12 };
            small.normal.textColor = new Color(0.85f, 0.85f, 0.9f);
            button = new GUIStyle(GUI.skin.button) { fontSize = 14, fixedHeight = 26f };
            button.normal.background = btnBg; button.hover.background = btnHover; button.active.background = btnHover;
            button.normal.textColor = button.hover.textColor = button.active.textColor = Color.white;
            toggle = new GUIStyle(GUI.skin.toggle) { fontSize = 14 };
            toggle.normal.textColor = toggle.onNormal.textColor = toggle.hover.textColor = toggle.onHover.textColor = Color.white;
        }

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c); t.Apply();
            return t;
        }

        private static void Window(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("THE BLOOM", title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(settingsPage ? "Back" : "Settings", button, GUILayout.Width(80f))) settingsPage = !settingsPage;
            if (GUILayout.Button("X", button, GUILayout.Width(26f))) Settings.MenuVisible.Value = false;
            GUILayout.EndHorizontal();

            if (!settingsPage) Main(); else SettingsPage();
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 26f));
        }

        private static bool Host => NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active;

        private static void Main()
        {
            GUILayout.Label($"Creatures {Swarm.AliveCount} / {Settings.Cap}   packs {Director.Packs.Count}   Skates {Flocks.AliveCount}", label);
            GUILayout.Label($"Creep cells {Creep.CellCount}   coral {Scatter.Pieces}   hives {Creep.Hives}", label);
            GUILayout.Label($"{1000f / Mathf.Max(1f, Director.FrameMs):0} fps   swarm {Director.SimMs:0.0} ms + draw {Director.DrawMs:0.0} ms", small);
            if (Waves.Running) GUILayout.Label($"Wave {Waves.Wave}", small);
            GUILayout.Space(6f);
            GUI.enabled = Host;
            if (HiveDrop.Placing)
            {
                GUILayout.Label("Aim at the ground. Left click drops the rock, right click cancels.", small);
                if (GUILayout.Button("Cancel", button)) HiveDrop.Cancel();
            }
            else if (GUILayout.Button("Drop Bloom hive rock", button)) HiveDrop.Begin();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Spawn wave at aim", button))
            {
                if (Director.TryGetAimPoint(out Vector3 p)) Director.SpawnWave(p, false);
                else BloomLog.Add("No ground under the camera to spawn on");
            }
            if (GUILayout.Button("Skate flock", button)) Demo.SpawnFlockNearTarget();
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Clear all creatures", button)) { Director.ResetAll(); BloomLog.Add("Swarm cleared"); }
            GUI.enabled = true;
            if (!Host) GUILayout.Label("Only the host can spawn or drop.", small);
        }

        private static void SettingsPage()
        {
            scroll = GUILayout.BeginScrollView(scroll);
            Header("Swarm");
            Toggle("Wave and kill counter (cockpit view)", Settings.ShowCounter);
            IntSlider("Most creatures alive", Settings.LiveCap, 100, Swarm.MaxAlive, 500, v => { if (Settings.CapOverride > 0) Settings.CapOverride = v; });
            IntSlider("Creatures per pack", Settings.PackSize, 20, 200, 10);
            IntSlider("Crowd spacing passes", Settings.SolverPasses, 1, 6, 1);
            FloatSlider("Lowest frame rate to keep", Settings.MinFps, 15f, 60f, 1f);
            FloatSlider("Crowd draw distance (m)", Settings.CrowdDrawDistance, 500f, 8000f, 250f);
            Toggle("Strafe and circle in melee", Settings.MeleeStrafe);
            Toggle("Dig out of the ground", Settings.BurrowSpawn);
            Header("Creep");
            Toggle("Creep", Settings.CreepEnabled);
            FloatSlider("Hive creep growth (m/s)", Settings.CreepHiveGrowth, 0f, 5f, 0.25f);
            FloatSlider("Hive creep radius (m)", Settings.CreepHiveMaxRadius, 100f, 2000f, 50f);
            Toggle("Coral and rock on old creep", Settings.ScatterEnabled);
            IntSlider("Coral pieces per cell", Settings.ScatterPerCell, 0, 24, 1, _ => Scatter.Clear());
            FloatSlider("Coral draw distance (m)", Settings.ScatterRange, 300f, 5000f, 100f);
            Header("Effects and physics");
            FloatSlider("Goo and dust amount", Settings.FxDensity, 0f, 1f, 0.05f);
            FloatSlider("Blast knockback", Settings.BlastKnockback, 0f, 2f, 0.1f);
            Header("Combat");
            FloatSlider("Claw damage per second", Settings.ClawDamagePerSecond, 0f, 10f, 0.25f);
            FloatSlider("Creature hit points", Settings.CreatureHitPoints, 10f, 500f, 10f);
            FloatSlider("Run speed (m/s)", Settings.RunSpeed, 3f, 20f, 0.5f);
            GUILayout.EndScrollView();
            GUILayout.Label("Changes save to the config file at once.", small);
        }

        private static void Header(string t) { GUILayout.Space(4f); GUILayout.Label(t, title); }

        private static void IntSlider(string name, BepInEx.Configuration.ConfigEntry<int> e, int min, int max, int step, System.Action<int> changed = null)
        {
            if (e == null) return;
            GUILayout.Label($"{name}: {e.Value}", label);
            int v = Mathf.RoundToInt(GUILayout.HorizontalSlider(e.Value, min, max) / step) * step;
            if (v != e.Value) { e.Value = Mathf.Clamp(v, min, max); changed?.Invoke(e.Value); }
        }

        private static void FloatSlider(string name, BepInEx.Configuration.ConfigEntry<float> e, float min, float max, float step)
        {
            if (e == null) return;
            GUILayout.Label($"{name}: {e.Value:0.##}", label);
            float v = Mathf.Round(GUILayout.HorizontalSlider(e.Value, min, max) / step) * step;
            if (Mathf.Abs(v - e.Value) > step * 0.01f) e.Value = Mathf.Clamp(v, min, max);
        }

        private static void Toggle(string name, BepInEx.Configuration.ConfigEntry<bool> e)
        {
            if (e == null) return;
            bool v = GUILayout.Toggle(e.Value, " " + name, toggle);
            if (v != e.Value) e.Value = v;
        }
    }
}
