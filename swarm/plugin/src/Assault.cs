using System;
using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Filmed demo on Heartland: the swarm pours through the pass south of the river,
    /// crosses the long bridge and heads for South Boscali airport while the defenders
    /// fight it. Started with -bloomassault [seconds]. Waves, camera and recording are
    /// all scripted here; the fighting is the game's own AI plus the swarm plugin.
    /// </summary>
    internal static class Assault
    {
        // Heartland, global coordinates.
        private static readonly Vector3 Airport = new Vector3(-9895f, 137f, -6310f);
        private static readonly Vector3 PassSouth = new Vector3(-6853f, 202f, -13369f);
        private static readonly Vector3 PassTop = new Vector3(-6823f, 246f, -12288f);
        private static readonly Vector3 PassExit = new Vector3(-6670f, 189f, -11753f);
        private static readonly Vector3 BridgeSouth = new Vector3(-7009f, 78f, -10819f);
        private static readonly Vector3 BridgeMid = new Vector3(-7402f, 70f, -9743f);
        private static readonly Vector3 BridgeNorth = new Vector3(-8125f, 68f, -7887f);

        private static bool auto;
        private static float duration = 150f;
        private static int stage;
        private static float start, nextWave, nextDiag;
        private static int wave;
        private static bool record = true;
        private static int capArg = 800;

        static Assault()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-bloomassault");
            if (i >= 0)
            {
                auto = true;
                if (i + 1 < args.Length && float.TryParse(args[i + 1], out float d)) duration = Mathf.Clamp(d, 20f, 900f);
            }
            if (Array.IndexOf(args, "-bloomnorec") >= 0) record = false;
            int c = Array.IndexOf(args, "-bloomcap");
            if (c >= 0 && c + 1 < args.Length && int.TryParse(args[c + 1], out int cap)) capArg = Mathf.Clamp(cap, 50, 2000);
        }

        public static bool Active => auto && stage == 1;

        public static void Tick()
        {
            if (!auto || stage == 2) return;
            if (!MissionManager.IsRunning || Datum.origin == null) return;
            float now = Time.time;
            if (stage == 0)
            {
                if (Time.timeSinceLevelLoad < 10f) return;
                FactionHQ boscali = FactionRegistry.HqFromName("Boscali");
                if (boscali == null) { SwarmPlugin.Log.LogWarning("ASSAULT: no Boscali faction"); stage = 2; return; }
                Targets.ForcedHQ = boscali;
                Targets.Refresh();
                Settings.CapOverride = capArg;
                stage = 1;
                start = now;
                nextWave = now;
                nextDiag = now + 2f;
                wave = 0;
                camOn = true;
                shotIndex = -1;
                if (record) Recorder.Start();
                SwarmPlugin.Log.LogInfo($"ASSAULT start: {duration:0} s, cap {Settings.Cap}, target {Flocks.Name(boscali)}");
                return;
            }

            float t = now - start;
            if (now >= nextWave)
            {
                nextWave = now + 10f;
                SpawnWave(t);
            }
            if (now >= nextDiag) { nextDiag = now + 5f; Diag(t); }
            if (t > duration)
            {
                if (record) Recorder.Stop();
                camOn = false;
                stage = 2;
                SwarmPlugin.Log.LogInfo($"ASSAULT DONE {Recorder.Frames} frames in {Recorder.Folder}; killed by bullets {Swarm.KilledByBullets}, blasts {Swarm.KilledByBlast}, crushed {Swarm.KilledByCrush}; alive {Swarm.AliveCount}");
            }
        }

        private static void SpawnWave(float t)
        {
            float speed = Settings.RunSpeed.Value;
            int size = 30;
            int made = 0;
            if (wave == 0)
            {
                // Opening: the pass is full and the head of the column is already at the bridge.
                made += Director.SpawnPacks(PassSouth, 7, size, true, Airport, speed);
                made += Director.SpawnPacks(PassExit, 5, size, true, Airport, speed);
                made += Director.SpawnPacks(BridgeSouth, 4, size, true, Airport, speed);
            }
            else
            {
                made += Director.SpawnPacks(PassSouth, 4, size, true, Airport, speed);
                if (wave % 2 == 0) made += Director.SpawnPacks(PassExit, 2, size, true, Airport, speed);
            }
            wave++;
            SwarmPlugin.Log.LogInfo($"ASSAULT wave {wave} at {t:0} s: {made} spawned, {Swarm.AliveCount} alive, {Director.Packs.Count} packs, {Carriers.Count} carriers");
        }

        private static void Diag(float t)
        {
            int defenders = 0, shooting = 0;
            FactionHQ hq = Targets.TargetHQ;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ != hq || Carriers.Is(u)) continue;
                if (u is GroundVehicle || u is Aircraft) defenders++;
                if (AimPatch.OwnerMember.ContainsKey(u)) shooting++;
            }
            int onBridge = 0, inPass = 0, pastBridge = 0;
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (!Swarm.IsAlive(i)) continue;
                float z = Swarm.Pos[i].z;
                if (z < -11500f) inPass++;
                else if (z < -7900f) onBridge++;
                else pastBridge++;
            }
            SwarmPlugin.Log.LogInfo($"ASSAULT diag t={t:0} fps={1000f / Mathf.Max(1f, Director.FrameMs):0} frame={Director.FrameMs:0.0} ms sim={Director.SimMs:0.00} ms draw={Director.DrawMs:0.00} ms alive={Swarm.AliveCount} pass={inPass} bridge={onBridge} past={pastBridge} packs={Director.Packs.Count} carriers={Carriers.Count} defenders={defenders} aimingAtSwarm={shooting} kills bullet={Swarm.KilledByBullets} blast={Swarm.KilledByBlast} crush={Swarm.KilledByCrush} shot={shotName}");
        }

        // ---- Camera ----

        private static bool camOn;
        private static int shotIndex;
        private static float shotStart;
        private static string shotName = "";
        private static GlobalPosition eye, look;
        private static Vector3 lookVel, eyeVel;
        private static Pack focus;
        private static Unit defender;

        private enum Shot { PassLedge, LowChase, BridgeSide, DefenderView, Aerial, BridgeEnd }
        private static readonly Shot[] Order = { Shot.PassLedge, Shot.LowChase, Shot.BridgeSide, Shot.DefenderView, Shot.Aerial, Shot.BridgeEnd, Shot.LowChase, Shot.DefenderView };
        private const float ShotLength = 8f;

        public static void LateTick()
        {
            if (!camOn) return;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || csm.mainCamera == null || Director.Packs.Count == 0) return;
            float now = Time.time;
            if (shotIndex < 0 || now - shotStart > ShotLength || focus == null || focus.Members.Count == 0 || !Director.Packs.Contains(focus))
                NextShot(now);
            if (focus == null) return;

            Vector3 origin = Datum.originPosition;
            Vector3 c = focus.Centroid;
            Vector3 fwd = focus.Heading.sqrMagnitude > 0.01f ? focus.Heading : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            float st = now - shotStart;
            Vector3 e, target;
            float fov = 50f;
            switch (Order[shotIndex % Order.Length])
            {
                case Shot.PassLedge:
                    e = PassTop + new Vector3(70f, 45f, 30f) + new Vector3(0f, 0f, st * 2f);
                    target = c + Vector3.up * 2f;
                    fov = 45f;
                    break;
                case Shot.LowChase:
                    e = c - fwd * 28f + side * 6f + Vector3.up * 4f;
                    target = c + fwd * 30f + Vector3.up * 1.5f;
                    fov = 60f;
                    break;
                case Shot.BridgeSide:
                {
                    Vector3 along = (BridgeNorth - BridgeSouth); along.y = 0f; along.Normalize();
                    Vector3 perp = Vector3.Cross(Vector3.up, along);
                    Vector3 onDeck = BridgeSouth + along * Vector3.Dot(c - BridgeSouth, along);
                    e = onDeck + perp * 140f - along * 60f + Vector3.up * 25f;
                    e.y = Mathf.Max(e.y, 40f);
                    target = c + Vector3.up * 2f;
                    fov = 40f;
                    break;
                }
                case Shot.DefenderView:
                    if (defender != null && !defender.disabled)
                    {
                        Vector3 dp = defender.transform.position - origin;
                        Vector3 toSwarm = c - dp; toSwarm.y = 0f;
                        Vector3 dir = toSwarm.sqrMagnitude > 1f ? toSwarm.normalized : Vector3.forward;
                        e = dp - dir * 18f + Vector3.Cross(Vector3.up, dir) * 5f + Vector3.up * 5f;
                        target = Vector3.Lerp(dp, c, 0.6f) + Vector3.up * 2f;
                        fov = 50f;
                    }
                    else
                    {
                        e = c - fwd * 60f + Vector3.up * 30f;
                        target = c;
                    }
                    break;
                case Shot.BridgeEnd:
                {
                    Vector3 along = (BridgeSouth - BridgeNorth); along.y = 0f; along.Normalize();
                    e = BridgeNorth - along * 80f + Vector3.up * 18f + Vector3.Cross(Vector3.up, along) * 10f;
                    target = c + Vector3.up * 2f;
                    fov = 35f;
                    break;
                }
                default: // Aerial
                    e = c - fwd * 160f + side * 90f + Vector3.up * 120f + fwd * st * 6f;
                    target = c + fwd * 40f;
                    fov = 55f;
                    break;
            }

            // Stay above the ground.
            Vector3 le = e + origin;
            if (Physics.Raycast(le + Vector3.up * 500f, Vector3.down, out RaycastHit h, 1500f, 1 << PhysicsLayers.Statics) && le.y < h.point.y + 2.5f)
                e.y = h.point.y - origin.y + 2.5f;

            bool fresh = now - shotStart < 0.05f;
            Vector3 prevEye = eye.ToLocalPosition() - origin, prevLook = look.ToLocalPosition() - origin;
            Vector3 eyeG = fresh ? e : Vector3.SmoothDamp(prevEye, e, ref eyeVel, 0.4f, 9999f, Time.deltaTime);
            Vector3 lookG = fresh ? target : Vector3.SmoothDamp(prevLook, target, ref lookVel, 0.3f, 9999f, Time.deltaTime);
            if (fresh) { eyeVel = Vector3.zero; lookVel = Vector3.zero; }
            eye = new GlobalPosition(eyeG);
            look = new GlobalPosition(lookG);
            Vector3 eyeL = eyeG + origin;
            csm.mainCamera.transform.SetPositionAndRotation(eyeL, Quaternion.LookRotation((lookG + origin) - eyeL, Vector3.up));
            csm.mainCamera.fieldOfView = fov;
        }

        private static void NextShot(float now)
        {
            for (int tries = 0; tries < Order.Length; tries++)
            {
                shotIndex = (shotIndex + 1) % Order.Length;
                Shot s = Order[shotIndex];
                Pack p = null;
                switch (s)
                {
                    case Shot.PassLedge: p = Nearest(PassTop, 700f); break;
                    case Shot.BridgeSide: p = NearestToSegment(BridgeSouth, BridgeNorth, 120f); break;
                    case Shot.BridgeEnd: p = NearestToSegment(BridgeSouth, BridgeNorth, 120f); break;
                    case Shot.DefenderView: p = PackNearDefender(out defender); break;
                    case Shot.LowChase: p = Biggest(); break;
                    default: p = Biggest(); break;
                }
                if (p == null) continue;
                focus = p;
                shotStart = now;
                shotName = s.ToString();
                SwarmPlugin.Log.LogInfo($"ASSAULT shot {shotName} at {now - start:0.0} s on pack {p.Id} ({p.Members.Count})");
                return;
            }
            focus = Biggest();
            shotStart = now;
        }

        private static Pack Nearest(Vector3 g, float maxRange)
        {
            Pack best = null;
            float bd = maxRange * maxRange;
            foreach (Pack p in Director.Packs)
            {
                if (p.Members.Count < 5) continue;
                Vector3 d = p.Centroid - g; d.y = 0f;
                if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = p; }
            }
            return best;
        }

        private static Pack NearestToSegment(Vector3 a, Vector3 b, float maxDist)
        {
            Pack best = null;
            float bd = maxDist * maxDist;
            Vector3 ab = b - a; ab.y = 0f;
            foreach (Pack p in Director.Packs)
            {
                if (p.Members.Count < 5) continue;
                Vector3 ap = p.Centroid - a; ap.y = 0f;
                float t = Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude);
                Vector3 d = ap - ab * t;
                if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = p; }
            }
            return best;
        }

        private static Pack Biggest()
        {
            Pack best = null;
            foreach (Pack p in Director.Packs)
                if (best == null || p.Members.Count > best.Members.Count) best = p;
            return best;
        }

        private static Pack PackNearDefender(out Unit def)
        {
            def = null;
            Pack best = null;
            float bd = 900f * 900f;
            FactionHQ hq = Targets.TargetHQ;
            Vector3 origin = Datum.originPosition;
            var defs = new List<Unit>();
            foreach (Unit u in UnitRegistry.allUnits)
                if (u is GroundVehicle && !u.disabled && u.NetworkHQ == hq && !Carriers.Is(u)) defs.Add(u);
            foreach (Unit u in defs)
            {
                Vector3 up = u.transform.position - origin;
                foreach (Pack p in Director.Packs)
                {
                    if (p.Members.Count < 5) continue;
                    Vector3 d = p.Centroid - up; d.y = 0f;
                    if (d.sqrMagnitude < bd && d.sqrMagnitude > 60f * 60f) { bd = d.sqrMagnitude; best = p; def = u; }
                }
            }
            return best;
        }
    }
}
