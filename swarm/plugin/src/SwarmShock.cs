using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Warheads over 200 kg (GPO-500s, big bombs and nukes) never call the game's frag blast: their damage comes from a
    /// Shockwave that grows at 340 m/s and hits colliders. The creatures have none, so those weapons barely touched the
    /// swarm (Nick 12-28 17:16: nuke). Each such shockwave now also sweeps the swarm, creature by creature as the front
    /// reaches it, with the same falloff as smaller blasts. Kills are credited to the player when the weapon was theirs.
    /// </summary>
    [HarmonyPatch(typeof(Missile.Warhead), nameof(Missile.Warhead.Detonate))]
    internal static class SwarmShock
    {
        private sealed class Wave
        {
            public Vector3 Centre;
            public float Yield, P, Range, Start;
            public bool Player;
            public int Next;
            public readonly List<int> Order = new List<int>();
            public readonly List<float> Dist = new List<float>();
        }

        private const float Speed = 340f, MaxRaysPerFrame = 32;
        private static readonly List<Wave> waves = new List<Wave>();

        // Hooked on the warhead rather than its Shockwave, since not every big warhead's effect carries one.
        private static void Prefix(Missile.Warhead __instance, out bool __state)
        {
            __state = Traverse.Create(__instance).Field("detonated").GetValue<bool>();
        }

        private static void Postfix(PersistentID ownerID, Vector3 position, bool armed, float blastYield, bool __state)
        {
            try
            {
                if (__state || !armed) return;
                if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
                float kg = blastYield;
                if (kg <= 200f) return;
                Vector3 c = position - Datum.originPosition;
                var w = new Wave { Centre = c, Yield = kg, P = Mathf.Pow(kg, 0.3333f), Start = Time.time, Player = KillCredit.IsPlayer(ownerID) };
                w.Range = 20f * w.P;
                // Skates in the air go at once.
                int before = KillCredit.Snapshot();
                int fk = Flocks.ApplyBlast(kg, c);
                if (w.Player) KillCredit.Credit(before);
                if (Swarm.HasBounds)
                {
                    float r2 = w.Range * w.Range;
                    var tmp = new List<KeyValuePair<float, int>>();
                    for (int i = 0; i < Swarm.HighWater; i++)
                    {
                        if (!Swarm.IsAlive(i)) continue;
                        Vector3 d = Swarm.Pos[i] - c;
                        float s = d.sqrMagnitude;
                        if (s < r2) tmp.Add(new KeyValuePair<float, int>(s, i));
                    }
                    tmp.Sort((a, b) => a.Key.CompareTo(b.Key));
                    foreach (var kv in tmp) { w.Order.Add(kv.Value); w.Dist.Add(Mathf.Sqrt(kv.Key)); }
                }
                waves.Add(w);
                SwarmPlugin.Log.LogInfo($"Shockwave {kg:0} kg: {w.Order.Count} creatures within {w.Range:0} m, {fk} Skates killed");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Swarm shockwave: " + ex.Message); }
        }

        public static void Clear() => waves.Clear();

        /// <summary>Advances every shockwave front over the creatures it has reached since the last frame.</summary>
        public static void Tick()
        {
            if (waves.Count == 0) return;
            float now = Time.time;
            float tol = Mathf.Max(0.01f, Settings.BlastTolerance.Value);
            Vector3 origin = Datum.originPosition;
            for (int k = waves.Count - 1; k >= 0; k--)
            {
                Wave w = waves[k];
                float front = (now - w.Start) * Speed;
                int before = KillCredit.Snapshot();
                int kills = 0, rays = 0;
                Vector3 localCentre = w.Centre + origin + Vector3.up * 2f;
                while (w.Next < w.Order.Count && w.Dist[w.Next] <= front)
                {
                    int i = w.Order[w.Next++];
                    if (!Swarm.IsAlive(i)) continue;
                    Vector3 c = Swarm.Pos[i]; c.y += Swarm.BodyHeight;
                    float d = Vector3.Distance(c, w.Centre);
                    float scaled = Mathf.Max(d / w.P, 1f);
                    float dmg = 25000f / (scaled * scaled * scaled) / tol;
                    if (dmg < 1f) continue;
                    // Hills shelter what is behind them, checked for some creatures each frame.
                    if (d > 30f && rays < MaxRaysPerFrame)
                    {
                        rays++;
                        if (Physics.Linecast(localCentre, c + origin, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) continue;
                    }
                    if (Swarm.Damage(i, dmg)) { kills++; Swarm.KilledByBlast++; }
                    float kb = Settings.BlastKnockback.Value;
                    if (kb > 0f && d < w.Range * 0.5f && Swarm.IsAlive(i) == false)
                    {
                        Vector3 away = c - w.Centre; away.y = 0f;
                        away = away.sqrMagnitude > 0.01f ? away.normalized : Random.insideUnitSphere;
                        float push = kb * Mathf.Lerp(16f, 4f, d / (w.Range * 0.5f));
                        Swarm.Launch(i, away * push + Vector3.up * push * Random.Range(0.5f, 0.9f));
                    }
                }
                if (w.Player) KillCredit.Credit(before);
                if (kills > 0) Swarm.ShockKills += kills;
                if (w.Next >= w.Order.Count || front > w.Range)
                {
                    BloomLog.Add($"Shockwave {w.Yield:0} kg killed {Swarm.ShockKills}");
                    Swarm.ShockKills = 0;
                    waves.RemoveAt(k);
                }
            }
        }
    }
}
