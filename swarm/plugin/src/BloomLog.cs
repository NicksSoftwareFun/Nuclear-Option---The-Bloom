using System.Collections.Generic;
using System.Text;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Testing window: swarm counts, frame cost, kills, targets under attack, and a
    /// pop-up banner for each new wave.
    /// </summary>
    internal static class BloomLog
    {
        private const int MaxLines = 40;
        private static readonly List<string> lines = new List<string>();
        // Starts hidden; F10 shows it.
        private static bool visible = false;
        private static readonly bool filming = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-bloomfilm") >= 0;
        private static Rect window = new Rect(20f, 120f, 430f, 520f);
        private static Vector2 scroll;
        private static string banner;
        private static float bannerUntil;
        private static GUIStyle bannerStyle;
        private static readonly StringBuilder sb = new StringBuilder(1024);

        public static void Add(string text, bool popup = false)
        {
            float t = Time.time;
            int m = (int)(t / 60f), s = (int)(t % 60f);
            lines.Add($"[{m:00}:{s:00}] {text}");
            if (lines.Count > MaxLines) lines.RemoveAt(0);
            scroll.y = float.MaxValue;
            SwarmPlugin.Log?.LogInfo(text);
            if (popup && visible) // debug popups only while the Bloom Log (F10) is open; players see the wave banner only
            {
                banner = text;
                bannerUntil = Time.time + 4f;
            }
        }

        public static void CheckKeys()
        {
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) return;
            if (Settings.LogKey.Value.IsDown()) visible = !visible;
            if (Settings.MenuKey.Value.IsDown()) Settings.MenuVisible.Value = !Settings.MenuVisible.Value;
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            if (Settings.ClearKey.Value.IsDown())
            {
                Director.ResetAll();
                Add("Swarm cleared");
                return;
            }
            if (Settings.WaveKey.Value.IsDown()) Director.ToggleAutoWaves();
            if (Settings.RecordKey.Value.IsDown()) Recorder.Toggle();
            if (Settings.FlockKey.Value.IsDown()) Demo.SpawnFlockNearTarget();
            if (Settings.SpawnKey.Value.IsDown())
            {
                if (Director.TryGetAimPoint(out Vector3 p)) Director.SpawnWave(p, false);
                else Add("No ground under the camera to spawn on");
            }
        }

        public static void Draw()
        {
            if (filming) return;
            if (Time.time < bannerUntil && !string.IsNullOrEmpty(banner) && !Recorder.Recording)
            {
                if (bannerStyle == null)
                {
                    bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
                    bannerStyle.normal.textColor = new Color(1f, 0.65f, 0.2f);
                }
                GUI.Label(new Rect(0f, Screen.height * 0.18f, Screen.width, 40f), banner, bannerStyle);
            }
            if (!visible || Recorder.Recording) return;
            if (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer) return;
            window = GUILayout.Window(0x5B100, window, DrawWindow, "Bloom Log");
        }

        private static void DrawWindow(int id)
        {
            sb.Length = 0;
            sb.Append("Attacking: ").Append(Targets.TargetName)
              .Append("    targets ").Append(Targets.ActiveCount).Append('\n');
            sb.Append("Alive ").Append(Swarm.AliveCount).Append(" / cap ").Append(Settings.Cap)
              .Append(Settings.StressMode.Value ? " (stress)" : "")
              .Append("   packs ").Append(Director.Packs.Count)
              .Append("   corpses ").Append(Swarm.CorpseCount).Append('\n');
            sb.Append("Flyers ").Append(Flocks.AliveCount).Append(" in ").Append(Flocks.All.Count)
              .Append(" flocks   splatted ").Append(Flocks.Killed)
              .Append(Recorder.Recording ? "   RECORDING " + Recorder.Frames : "").Append('\n');
            sb.Append("Sim ").Append(Director.SimMs.ToString("0.00")).Append(" ms (peak ")
              .Append(Director.SimMsPeak.ToString("0.0")).Append(")   draw ")
              .Append(SwarmRenderer.RenderMs.ToString("0.00")).Append(" ms\n");
            sb.Append("Killed: bullets ").Append(Swarm.KilledByBullets)
              .Append("  blast ").Append(Swarm.KilledByBlast)
              .Append("  gas ").Append(Swarm.KilledByGas)
              .Append("  crushed ").Append(Swarm.KilledByCrush)
              .Append("  absorbed ").Append(Swarm.Absorbed).Append('\n');
            if (LivingBridges.Any || LivingBridges.KilledInBridges > 0)
                sb.Append("Living bridges ").Append(LivingBridges.Sites.Count).Append(" (done ").Append(LivingBridges.CompleteCount)
                  .Append(")   in them ").Append(LivingBridges.FrozenCount).Append("   swimming out ").Append(LivingBridges.CrawlerCount)
                  .Append("   killed ").Append(LivingBridges.KilledInBridges).Append("   collapses ").Append(LivingBridges.BridgesCollapsed).Append('\n');
            sb.Append("Road nodes ").Append(Roads.NodeCount)
              .Append("   creep cells ").Append(Creep.CellCount).Append(" chunks ").Append(CreepRenderer.ChunkCount).Append(" rebuilds ").Append(CreepRenderer.Rebuilds).Append(" hives ").Append(Creep.Hives).Append(" scatter ").Append(Scatter.Pieces).Append(" nests ").Append(Nests.All.Count).Append(" poured ").Append(Nests.Poured).Append(" lifted ").Append(Nests.Lifted)
              .Append("   auto waves ").Append(Director.AutoWaves ? "on" : "off").Append('\n');

            int shown = 0;
            foreach (TargetEntry e in Targets.Entries)
            {
                if (!e.Active || (e.Clingers == 0 && e.DamageDealt <= 0f)) continue;
                string name = e.Unit != null && e.Unit.definition != null ? e.Unit.definition.unitName : "?";
                float hp = e.Part != null ? e.Part.hitPoints : 0f;
                sb.Append("  ").Append(name).Append("  tier ").Append(e.ArmorTier.ToString("0.#"))
                  .Append("  clinging ").Append(e.Clingers)
                  .Append("  hp ").Append(hp.ToString("0"))
                  .Append("  speed ").Append((e.Speed * 3.6f).ToString("0")).Append(" km/h\n");
                if (++shown >= 6) break;
            }
            GUILayout.Label(sb.ToString());

            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(240f));
            foreach (string l in lines) GUILayout.Label(l);
            GUILayout.EndScrollView();

            GUILayout.Label($"{Settings.SpawnKey.Value} spawn wave at camera aim   {Settings.ClearKey.Value} clear\n{Settings.WaveKey.Value} automatic waves   {Settings.LogKey.Value} hide");
            GUI.DragWindow();
        }
    }
}
