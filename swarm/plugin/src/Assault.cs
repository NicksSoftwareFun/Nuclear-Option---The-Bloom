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
        private static int containers;
        private static readonly System.Collections.Generic.List<Container> testContainers = new System.Collections.Generic.List<Container>();
        private static Container shotContainer;
        private static Vector3 shotContainerPos;
        private static bool hasShotContainer;

        /// <summary>Test setup: supply containers along the north half of the deck, to check that they blow up under the swarm.</summary>
        private static void SpawnContainers(FactionHQ hq)
        {
            if (containers <= 0 || Encyclopedia.i == null || Encyclopedia.i.otherUnits == null) return;
            UnitDefinition def = null;
            foreach (UnitDefinition d in Encyclopedia.i.otherUnits)
                if (d != null && d.unitPrefab != null && d.unitPrefab.GetComponent<Container>() != null) { def = d; break; }
            if (def == null) { SwarmPlugin.Log.LogInfo("ASSAULT no container type found"); return; }
            Spawner sp = NetworkSceneSingleton<Spawner>.i;
            int made = 0;
            for (int k = 0; k < containers; k++)
            {
                float f = Mathf.Lerp(0.55f, 0.9f, (k + 0.5f) / containers);
                Vector3 p = DeckPoint(f);
                Vector3 dir = DeckPoint(Mathf.Min(1f, f + 0.01f)) - DeckPoint(Mathf.Max(0f, f - 0.01f)); dir.y = 0f; dir.Normalize();
                p += new Vector3(dir.z, 0f, -dir.x) * ((k & 1) == 0 ? -4f : 4f) + Vector3.up * 1.5f;
                try { Container ct = sp.SpawnContainer(def.unitPrefab, new GlobalPosition(p), Quaternion.LookRotation(dir), hq, "Bloom Test Container " + k); if (ct != null) { made++; testContainers.Add(ct); } }
                catch (Exception ex) { SwarmPlugin.Log.LogWarning("Container spawn failed: " + ex.Message); break; }
            }
            SwarmPlugin.Log.LogInfo($"ASSAULT spawned {made} containers ({def.jsonKey}) on the deck");
        }

        static Assault()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-bloomgroundcam") >= 0) { groundCam = true; Order = GroundOrder; }
            if (Array.IndexOf(args, "-bloomnvg") >= 0) nightVision = true;
            int fs = Array.IndexOf(args, "-bloomshot");
            if (fs >= 0 && fs + 1 < args.Length && float.TryParse(args[fs + 1], out float sl)) ShotLength = Mathf.Clamp(sl, 4f, 60f);
            int fc = Array.IndexOf(args, "-bloomcontainers");
            if (fc >= 0 && fc + 1 < args.Length && int.TryParse(args[fc + 1], out int nc)) containers = Mathf.Clamp(nc, 0, 40);
            int fa = Array.IndexOf(args, "-bloomairflocks");
            if (fa >= 0 && fa + 1 < args.Length && int.TryParse(args[fa + 1], out int nf)) airFlocks = Mathf.Clamp(nf, 0, 20);
            if (Array.IndexOf(args, "-bloomheavy") >= 0)
                Order = new[] { Shot.BridgeEnd, Shot.BloomAir, Shot.LowChase, Shot.DefenderView, Shot.FlockView, Shot.CreepView, Shot.BloomAir, Shot.BridgeSide, Shot.ContainerView, Shot.Aerial, Shot.DefenderView };
            else if (containers > 0) Order = new[] { Shot.ContainerView, Shot.BridgeEnd, Shot.ContainerView, Shot.CreepView, Shot.ContainerView, Shot.DefenderView };
            else if (airFlocks > 0) Order = new[] { Shot.FlockView, Shot.BridgeEnd, Shot.CreepView, Shot.FlockView, Shot.DefenderView, Shot.FlockView, Shot.CreepView, Shot.LowChase };
            int i = Array.IndexOf(args, "-bloomassault");
            if (i >= 0)
            {
                auto = true;
                if (i + 1 < args.Length && float.TryParse(args[i + 1], out float d)) duration = Mathf.Clamp(d, 20f, 900f);
            }
            if (Array.IndexOf(args, "-bloomnorec") >= 0) record = false;
            int c = Array.IndexOf(args, "-bloomcap");
            if (c >= 0 && c + 1 < args.Length && int.TryParse(args[c + 1], out int cap)) capArg = Mathf.Clamp(cap, 50, Swarm.MaxAlive);
        }

        public static bool Active => auto && stage == 1;

        private static System.Reflection.MethodInfo nvSet;
        private static System.Reflection.FieldInfo nvPost;

        /// <summary>Holds the game's own spectator night vision on for the filming.</summary>
        private static void KeepNightVision()
        {
            NightVision nv = NightVision.i;
            if (nv == null) return;
            if (nvSet == null)
            {
                nvSet = typeof(NightVision).GetMethod("SetActive", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                nvPost = typeof(NightVision).GetField("postProcessing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            }
            var vol = nvPost != null ? nvPost.GetValue(nv) as Behaviour : null;
            if (vol != null && vol.enabled) return;
            nvSet?.Invoke(nv, new object[] { true });
        }

        private static bool MissionLoaded()
        {
            foreach (Unit u in UnitRegistry.allUnits)
                if (u != null && ((u.UniqueName != null && u.UniqueName.StartsWith("BDF Bridge")) || (u.unitName != null && u.unitName.StartsWith("BDF Bridge")))) return true;
            if (Time.realtimeSinceStartup >= nextWaitLog)
            {
                nextWaitLog = Time.realtimeSinceStartup + 10f;
                SwarmPlugin.Log.LogInfo("ASSAULT waiting for mission");
            }
            return false;
        }

        private static float recordAt;
        private static float nextWaitLog;

        public static void Tick()
        {
            if (!auto || stage == 2) return;
            if (!MissionManager.IsRunning || Datum.origin == null) return;
            float now = Time.time;
            if (stage == 0)
            {
                if (Time.timeSinceLevelLoad < 8f) return;
                // Only once the assault mission itself is loaded (its bridge guard exists).
                if (!MissionLoaded()) return;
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
                recordAt = now + 4f;
                if (!viaductAdded) { viaductAdded = true; Roads.AddDeck(Viaduct); }
                int nb = 0; foreach (Bridge b in UnityEngine.Object.FindObjectsByType<Bridge>(FindObjectsSortMode.None)) nb++;
                SwarmPlugin.Log.LogInfo($"ASSAULT destroyable bridges in scene: {nb}");
                SwarmPlugin.Log.LogInfo($"ASSAULT start: {duration:0} s, cap {Settings.Cap}, target {Flocks.Name(boscali)}");
                SpawnContainers(boscali);
                return;
            }

            float t = now - start;
            if (recordAt > 0f && now >= recordAt) { recordAt = 0f; if (record) Recorder.Start(); }
            if (nightVision && Time.frameCount % 60 == 0) KeepNightVision();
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

        // Bridge road centre line, south to north (roads 60 and 674).
        private static readonly Vector3[] Deck = {
            new Vector3(-7009f, 78f, -10819f), new Vector3(-7051f, 73f, -10713f), new Vector3(-7115f, 70f, -10536f),
            new Vector3(-7209f, 70f, -10275f), new Vector3(-7296f, 70f, -10036f), new Vector3(-7402f, 70f, -9743f),
            new Vector3(-7484f, 70f, -9517f), new Vector3(-7571f, 70f, -9281f), new Vector3(-7639f, 70f, -9096f),
            new Vector3(-7699f, 70f, -8929f), new Vector3(-7744f, 70f, -8805f), new Vector3(-7779f, 69f, -8709f),
            new Vector3(-7812f, 68f, -8615f), new Vector3(-7847f, 68f, -8519f), new Vector3(-7886f, 67f, -8418f),
            new Vector3(-7917f, 67f, -8329f), new Vector3(-7951f, 66f, -8239f), new Vector3(-7989f, 65f, -8131f),
            new Vector3(-8029f, 65f, -8031f), new Vector3(-8066f, 66f, -7968f), new Vector3(-8097f, 67f, -7924f),
            new Vector3(-8125f, 68f, -7887f) };

        private static float deckLen = -1f;

        // Road 59, the viaduct from the pass exit down to the bridge.
        private static readonly Vector3[] Viaduct = {
            new Vector3(-6670f, 189f, -11753f), new Vector3(-6701f, 177f, -11670f), new Vector3(-6774f, 148f, -11467f),
            new Vector3(-6845f, 121f, -11272f), new Vector3(-6906f, 102f, -11106f), new Vector3(-6959f, 88f, -10961f),
            new Vector3(-7009f, 78f, -10819f) };
        private static bool viaductAdded;

        /// <summary>The side vector flipped, if needed, so the camera has the sun behind it.</summary>
        private static Vector3 SunSide(Vector3 side)
        {
            Light sun = RenderSettings.sun;
            if (sun == null) return side;
            Vector3 toSun = -sun.transform.forward; toSun.y = 0f;
            return Vector3.Dot(side, toSun) >= 0f ? side : -side;
        }
        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        /// <summary>Point on the deck centre line at fraction f of its length.</summary>
        private static Vector3 DeckPoint(float f)
        {
            if (deckLen < 0f) { deckLen = 0f; for (int k = 1; k < Deck.Length; k++) deckLen += Vector3.Distance(Deck[k - 1], Deck[k]); }
            float d = Mathf.Clamp01(f) * deckLen;
            for (int k = 1; k < Deck.Length; k++)
            {
                float seg = Vector3.Distance(Deck[k - 1], Deck[k]);
                if (d <= seg) return Vector3.Lerp(Deck[k - 1], Deck[k], d / Mathf.Max(seg, 0.01f));
                d -= seg;
            }
            return Deck[Deck.Length - 1];
        }

        /// <summary>Pack count for the same number of creatures as n packs of 30.</summary>
        private static int P(int n, int size) => Mathf.Max(1, Mathf.RoundToInt(n * 30f / size));

        private static int SpawnOnDeck(float from, float to, int packs, int size, float speed)
        {
            int made = 0;
            for (int p = 0; p < packs; p++)
            {
                float f = packs == 1 ? (from + to) * 0.5f : Mathf.Lerp(from, to, p / (float)(packs - 1));
                made += Director.SpawnColumn(DeckPoint(f - 0.006f), DeckPoint(f + 0.006f), 1, size, 4f, true, Airport, speed);
            }
            return made;
        }

        private static void SpawnWave(float t)
        {
            float speed = Settings.RunSpeed.Value * 1.6f;
            int size = Mathf.Clamp(Settings.PackUnit, 10, 1000);
            // Bigger caps get proportionally bigger waves.
            int k = Mathf.Max(1, Mathf.RoundToInt(Settings.Cap / 800f));
            int made = 0;
            Director.LastSpawned.Clear();
            if (wave == 0)
            {
                // Skate flocks over the bridge; they go for the defenders' helicopters.
                for (int q = 0; q < airFlocks; q++)
                    Flocks.Spawn(Vector3.Lerp(BridgeMid, BridgeNorth, 0.3f + 0.15f * q) + new Vector3(q * 60f, 220f, 0f), Mathf.Clamp(Settings.FlockSize.Value, 4, 200));
                // Opening: the column already stretches from the pass to the middle of the bridge.
                made += Director.SpawnPacks(PassTop, P(5 * k, size), size, true, Airport, speed);
                made += Director.SpawnPacks(PassExit, P(5 * k, size), size, true, Airport, speed);
                // Bridge packs go down the deck centre line in narrow strips so none land in the water.
                // Most of them bunched on the northern half, so they hit the bridge guard together.
                made += SpawnOnDeck(0.05f, 0.5f, P(3 * k, size), size, speed);
                // A dense mass on the last stretch of deck, several packs abreast at each spot.
                for (int r = 0; r < 3; r++) made += SpawnOnDeck(0.72f + r * 0.01f, 0.93f + r * 0.01f, P(3 * k, size), size, speed);
            }
            else
            {
                // Refills keep the deck busy; only a trickle goes into the pass so the road there doesn't jam.
                // Refills land on the northern half so the guard sees wave after wave.
                made += SpawnOnDeck((wave & 1) == 0 ? 0.5f : 0.62f, (wave & 1) == 0 ? 0.8f : 0.92f, P(3 * k, size), size, speed);
                if ((wave % 3) == 1) made += Director.SpawnPacks(PassExit, P(k, size), size, true, Airport, speed);
            }
            // Waypoints along the bridge so the packs follow the deck to its north end, then the road to the airport.
            Vector3 bridgeExit = BridgeNorth + (BridgeNorth - BridgeSouth).normalized * 150f;
            foreach (Pack p in Director.LastSpawned)
            {
                var wps = new List<Vector3>();
                float along = Vector3.Dot(p.Centroid - BridgeSouth, (BridgeNorth - BridgeSouth).normalized);
                if (p.Centroid.z < BridgeSouth.z + 400f && along < 0f)
                {
                    if (p.Centroid.z < PassExit.z + 150f) wps.Add(PassExit);
                    foreach (Vector3 v in Viaduct) if (v.z > p.Centroid.z + 50f) wps.Add(v);
                }
                // Every deck point still ahead of the pack, so the straight legs between them stay on the road.
                int nearest = 0; float nd = float.MaxValue;
                for (int q = 0; q < Deck.Length; q++) { float dd = (Deck[q] - p.Centroid).sqrMagnitude; if (dd < nd) { nd = dd; nearest = q; } }
                int first = along < 0f ? 0 : nearest + 1;
                for (int q = first; q < Deck.Length - 1; q++) wps.Add(Deck[q]);
                wps.Add(BridgeNorth);
                wps.Add(bridgeExit);
                p.Waypoints = wps;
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
                if (u == null || u.disabled || !Targets.IsEnemyHQ(u.NetworkHQ) || Carriers.Is(u)) continue;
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
            // The three packs closest to the airport: the head of the assault.
            var lead = new List<Pack>(Director.Packs);
            lead.RemoveAll(q => q.Members.Count < 3);
            lead.Sort((a, b) => Flat(a.Centroid - Airport).CompareTo(Flat(b.Centroid - Airport)));
            float front = float.MaxValue;
            for (int i = 0; i < Swarm.HighWater; i++) if (Swarm.IsAlive(i)) front = Mathf.Min(front, Flat(Swarm.Pos[i] - Airport));
            SwarmPlugin.Log.LogInfo($"ASSAULT front {front:0} m from the airport");
            Pack slow = null;
            foreach (Pack q in Director.Packs) if (q.Members.Count >= 5 && !q.Engaged && (slow == null || q.AnchorSpeed < slow.AnchorSpeed)) slow = q;
            if (slow != null) SwarmPlugin.Log.LogInfo($"ASSAULT slowest pack {slow.Id} n={slow.Members.Count} at ({slow.Centroid.x:0},{slow.Centroid.y:0},{slow.Centroid.z:0}) speed={slow.AnchorSpeed:0.0} coh={slow.Cohesion:0.00} wp={(slow.Waypoints != null ? slow.Waypoints.Count : 0)} s={slow.S:0}/{(slow.Route != null ? slow.Route.Length : 0f):0} target={(slow.Target >= 0 ? "yes" : "-")}");
            for (int li = 0; li < lead.Count && li < 3; li++)
            {
                Pack p = lead[li];
                string tn = p.Target >= 0 && Targets.Entries[p.Target].Unit != null ? Targets.Entries[p.Target].Unit.unitName : "-";
                Vector3 g = p.Centroid;
                SwarmPlugin.Log.LogInfo($"ASSAULT pack {p.Id} n={p.Members.Count} at ({g.x:0},{g.y:0},{g.z:0}) engaged={p.Engaged} target={tn} wp={(p.Waypoints != null ? p.Waypoints.Count : 0)} coh={p.Cohesion:0.00} s={p.S:0}/{(p.Route != null ? p.Route.Length : 0f):0} speed={p.AnchorSpeed:0.0}");
            }
            SwarmPlugin.Log.LogInfo($"ASSAULT diag t={t:0} fps={1000f / Mathf.Max(1f, Director.FrameMs):0} frame={Director.FrameMs:0.0} ms sim={Director.SimMs:0.00} ms (packs {Director.PacksMs:0.00} step {Director.StepMs:0.00}) draw={Director.DrawMs:0.00} ms alive={Swarm.AliveCount} pass={inPass} bridge={onBridge} past={pastBridge} packs={Director.Packs.Count} merges={Director.Merges} splits={Director.Splits} flyers={Flocks.AliveCount} airStrikes={Flocks.AirStrikes} bites={Flocks.GroundBites} flyersKilled={Flocks.Killed} carriers={Carriers.Count} defenders={defenders} aimingAtSwarm={shooting} kills bullet={Swarm.KilledByBullets} blast={Swarm.KilledByBlast} crush={Swarm.KilledByCrush} fell={Swarm.KilledByFall} airborne={Swarm.AirborneCount} launched={Swarm.Launched} creepCells={Creep.CellCount} creepChunks={CreepRenderer.ChunkCount} creepRebuilds={CreepRenderer.Rebuilds} containersBlown={ContainerPatch.Explosions} shot={shotName}");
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

        private enum Shot { PassLedge, LowChase, BridgeSide, DefenderView, Aerial, BridgeEnd, GroundRush, FlockView, CreepView, ContainerView, BloomAir }
        private static Shot[] Order = { Shot.BridgeEnd, Shot.LowChase, Shot.BridgeSide, Shot.DefenderView, Shot.CreepView, Shot.BridgeEnd, Shot.Aerial, Shot.CreepView, Shot.LowChase, Shot.DefenderView };
        private static float ShotLength = 8f;
        private static readonly Shot[] GroundOrder = { Shot.GroundRush, Shot.GroundRush, Shot.DefenderView, Shot.GroundRush, Shot.GroundRush, Shot.BridgeEnd };
        private static bool groundCam, nightVision;
        private static int airFlocks;
        private static float shotLen = ShotLength;
        private static Vector3 groundEye;
        private static float groundF;

        /// <summary>Fraction along the deck centre line of the point nearest g, and its distance from the line.</summary>
        private static float DeckFraction(Vector3 g, out float off)
        {
            if (deckLen < 0f) DeckPoint(0f);
            float run = 0f, best = float.MaxValue, bestF = 0f;
            for (int k = 1; k < Deck.Length; k++)
            {
                Vector3 a = Deck[k - 1], b = Deck[k];
                float seg = Vector3.Distance(a, b);
                Vector3 ab = b - a; ab.y = 0f;
                Vector3 ag = g - a; ag.y = 0f;
                float t = Mathf.Clamp01(Vector3.Dot(ag, ab) / Mathf.Max(ab.sqrMagnitude, 0.01f));
                float d = (ag - ab * t).magnitude;
                if (d < best) { best = d; bestF = (run + seg * t) / deckLen; }
                run += seg;
            }
            off = best;
            return bestF;
        }

        /// <summary>True when a flock is within striking range of the aircraft it is chasing.</summary>
        private static bool FlockClose()
        {
            foreach (Flock f in Flocks.All)
                if (f.AirTarget != null && !f.AirTarget.disabled &&
                    ((f.AirTarget.transform.position - Datum.originPosition) - f.Center).sqrMagnitude < 1200f * 1200f) return true;
            return false;
        }

        /// <summary>The deck pack furthest north that still has open deck ahead of it.</summary>
        private static Pack DeckLead()
        {
            Pack best = null; float bf = -1f;
            foreach (Pack p in Director.Packs)
            {
                if (p.Members.Count < 10) continue;
                float f = DeckFraction(p.Centroid, out float off);
                if (off > 15f || f > 0.93f) continue;
                if (f > bf) { bf = f; best = p; }
            }
            return best;
        }

        public static void LateTick()
        {
            if (!camOn) return;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm == null || csm.mainCamera == null || Director.Packs.Count == 0) return;
            float now = Time.time;
            if (shotIndex < 0 || now - shotStart > shotLen || focus == null || focus.Members.Count == 0 || !Director.Packs.Contains(focus))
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
                    // Up on the pass wall on the sunlit side of the column, tracking it.
                    e = c + SunSide(side) * 45f - fwd * 25f + Vector3.up * 22f;
                    target = c + fwd * 15f + Vector3.up * 2f;
                    fov = 50f;
                    break;
                case Shot.LowChase:
                    e = c - fwd * 45f + side * 10f + Vector3.up * 10f;
                    e.y = Mathf.Max(e.y, c.y + 8f);
                    target = c + fwd * 25f + Vector3.up * 1.5f;
                    fov = 55f;
                    break;
                case Shot.BridgeSide:
                    // High and to the side of the pack, looking down past the deck edge onto it.
                    e = c + side * 55f - fwd * 20f + Vector3.up * 38f;
                    target = c + fwd * 8f;
                    fov = 42f;
                    break;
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
                case Shot.FlockView:
                {
                    // Behind the helicopter the flock is after, looking past it at the flock; or alongside the flock.
                    Flock fl = null;
                    float fd = float.MaxValue;
                    foreach (Flock q in Flocks.All)
                    {
                        if (q.AirTarget == null || q.AirTarget.disabled) continue;
                        float d = ((q.AirTarget.transform.position - origin) - q.Center).sqrMagnitude;
                        if (d < fd) { fd = d; fl = q; }
                    }
                    if (fl == null && Flocks.All.Count > 0) fl = Flocks.All[0];
                    if (fl == null) { e = c + Vector3.up * 60f; target = c; break; }
                    if (fl.AirTarget != null && !fl.AirTarget.disabled)
                    {
                        // In among the flock, looking at the helicopter, so the diving Skates fill the foreground.
                        Vector3 hp = fl.AirTarget.transform.position - origin;
                        Vector3 toHeli = hp - fl.Center;
                        Vector3 dirH = toHeli.sqrMagnitude > 1f ? toHeli.normalized : Vector3.forward;
                        e = fl.Center - dirH * 25f + Vector3.up * 6f + Vector3.Cross(Vector3.up, dirH) * 8f;
                        target = hp;
                    }
                    else
                    {
                        Vector3 fv = fl.AnchorVel.sqrMagnitude > 1f ? fl.AnchorVel.normalized : Vector3.forward;
                        e = fl.Center - fv * 70f + Vector3.up * 15f + Vector3.Cross(Vector3.up, fv) * 25f;
                        target = fl.Center + fv * 30f;
                    }
                    fov = 55f;
                    break;
                }
                case Shot.GroundRush:
                    e = groundEye;
                    target = c + Vector3.up * 2.5f;
                    fov = 55f;
                    // Cut once the head of the pack has run past the lens.
                    // Cut just before the nearest creature reaches the lens, so the camera never ends up inside a body.
                    if (st > 2f)
                    {
                        float near = float.MaxValue;
                        foreach (int i in focus.Members) near = Mathf.Min(near, (Swarm.Pos[i] - groundEye).sqrMagnitude);
                        if (near < 10f * 10f || DeckFraction(c, out _) > groundF + 0.01f) shotLen = st;
                    }
                    break;
                case Shot.BridgeEnd:
                {
                    // On the deck ahead of the pack, looking back at it as it comes on.
                    Vector3 north = (BridgeNorth - BridgeSouth); north.y = 0f; north.Normalize();
                    // Starts 60 m ahead and lets the pack close to 22 m over the shot.
                    e = c + north * Mathf.Lerp(60f, 22f, st / shotLen) + Vector3.Cross(Vector3.up, north) * 3f + Vector3.up * 7f;
                    e.y = Mathf.Max(e.y, c.y + 8f);
                    target = c + Vector3.up * 1.5f;
                    fov = 40f;
                    break;
                }
                case Shot.BloomAir:
                    if (shotAir != null && !shotAir.disabled)
                    {
                        // Behind and above a Bloom flyer, looking past it at what it is heading for.
                        Vector3 ap = shotAir.transform.position - origin;
                        Vector3 av = shotAir.rb != null ? shotAir.rb.linearVelocity : shotAir.transform.forward * 60f;
                        Vector3 af = av.sqrMagnitude > 4f ? av.normalized : shotAir.transform.forward;
                        Vector3 aside = Vector3.Cross(Vector3.up, af).normalized;
                        float back = shotAir.definition != null && shotAir.definition.jsonKey.Contains("GreatSkate") ? 70f : 35f;
                        e = ap - af * back + Vector3.up * back * 0.35f + aside * back * 0.25f;
                        target = ap + af * 120f + Vector3.down * 25f;
                        fov = 55f;
                        lastAirPos = ap;
                    }
                    else { e = lastAirPos + Vector3.up * 60f + Vector3.forward * 60f; target = lastAirPos; }
                    break;
                case Shot.ContainerView:
                    if (shotContainer != null && !shotContainer.disabled) shotContainerPos = shotContainer.transform.position - origin;
                    if (hasShotContainer)
                    {
                        // Beside the container, a little ahead of it, looking back at it and the pack arriving.
                        Vector3 cp = shotContainerPos;
                        Vector3 toPack = c - cp; toPack.y = 0f;
                        Vector3 dirP = toPack.sqrMagnitude > 1f ? toPack.normalized : -fwd;
                        e = cp - dirP * 30f + Vector3.Cross(Vector3.up, dirP) * 14f + Vector3.up * 9f;
                        target = cp + dirP * 6f;
                    }
                    else { e = c - fwd * 40f + Vector3.up * 20f; target = c; }
                    fov = 50f;
                    break;
                case Shot.CreepView:
                    // Ahead of and above the pack, looking back down the trail of creep it has left.
                    e = c + fwd * 35f + SunSide(side) * 30f + Vector3.up * 50f;
                    target = c - fwd * Mathf.Lerp(60f, 110f, st / shotLen);
                    fov = 50f;
                    break;
                default: // Aerial
                    e = c - fwd * 35f + SunSide(side) * 20f + Vector3.up * 65f;
                    target = c + fwd * 20f;
                    fov = 45f;
                    break;
            }

            // Stay above the ground.
            Vector3 le = e + origin;
            bool lowShot = Order[shotIndex % Order.Length] == Shot.GroundRush;
            // Short ray from just above the eye, so bridge towers and cables overhead don't lift it.
            if (!lowShot && Physics.Raycast(le + Vector3.up * 20f, Vector3.down, out RaycastHit h, 40f, 1 << PhysicsLayers.Statics) && le.y < h.point.y + 5f)
                e.y = h.point.y - origin.y + 5f;

            // Lift the eye until nothing solid (towers, piers, hillsides) is between it and the pack.
            // A fat ray, so a tower right beside the lens (filling half the frame) also counts as in the way.
            for (int tries = 0; tries < (lowShot ? 0 : 6); tries++)
            {
                Vector3 a = e + origin, b = target + origin;
                Vector3 ab = b - a;
                Shot cur = Order[shotIndex % Order.Length];
                bool high = cur == Shot.BridgeSide || cur == Shot.Aerial || cur == Shot.CreepView;
                float dist = ab.magnitude - (high ? 15f : 6f);
                bool blocked = dist > 1f && (high
                    ? Physics.SphereCast(a, 4f, ab.normalized, out _, dist, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)
                    : Physics.Linecast(a, a + ab.normalized * dist, 1 << PhysicsLayers.Statics));
                if (!blocked) break;
                // Slide along the column first (past the tower), then go higher.
                if ((tries & 1) == 0) e += fwd * 25f;
                else e += Vector3.up * 12f + (e - target).normalized * -6f;
            }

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

        private static Aircraft shotAir;
        private static Vector3 lastAirPos;

        /// <summary>A Bloom flyer unit (Great Skate, Quillback, missile Skate) still in the air, nearest the swarm's lead pack first.</summary>
        private static bool PickBloomAir()
        {
            shotAir = null;
            Pack lead = Lead();
            Vector3 c = lead != null ? lead.Centroid : Vector3.zero;
            Vector3 origin = Datum.originPosition;
            float bd = float.MaxValue;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (!(u is Aircraft a) || a.disabled || a.definition == null || Carriers.Is(a)) continue;
                string k = a.definition.jsonKey;
                if (k == null || !k.StartsWith("Bloom_") || k.EndsWith("Carrier")) continue;
                if (a.radarAlt < 10f) continue;
                float d = ((a.transform.position - origin) - c).sqrMagnitude;
                if (d < bd) { bd = d; shotAir = a; }
            }
            return shotAir != null;
        }

        /// <summary>A pack within 70 m of a test container that is still standing.</summary>
        private static Pack PackNearContainer()
        {
            shotContainer = null;
            hasShotContainer = false;
            Pack best = null;
            float bd = 70f * 70f;
            Vector3 origin = Datum.originPosition;
            foreach (Container ct in testContainers)
            {
                if (ct == null || ct.disabled) continue;
                Vector3 cp = ct.transform.position - origin;
                foreach (Pack p in Director.Packs)
                {
                    if (p.Members.Count == 0) continue;
                    float d = (p.Centroid - cp).sqrMagnitude;
                    if (d < bd) { bd = d; best = p; shotContainer = ct; shotContainerPos = cp; hasShotContainer = true; }
                }
            }
            return best;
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
                    case Shot.PassLedge: p = Nearest(PassTop, 450f) ?? Nearest(PassExit, 400f); break;
                    case Shot.BridgeSide: p = NearestToSegment(BridgeSouth, BridgeNorth, 120f); break;
                    case Shot.BridgeEnd: p = NearestToSegment(BridgeSouth, BridgeNorth, 120f); break;
                    case Shot.DefenderView: p = PackNearDefender(out defender); break;
                    case Shot.LowChase: p = Lead(); break;
                    case Shot.GroundRush: p = DeckLead(); break;
                    case Shot.FlockView: p = FlockClose() ? Lead() : null; break;
                    case Shot.CreepView: p = CreepRenderer.ChunkCount >= 3 ? Lead() : null; break;
                    case Shot.ContainerView: p = PackNearContainer(); break;
                    case Shot.BloomAir: p = PickBloomAir() ? Lead() : null; break;
                    default: p = Lead(); break;
                }
                if (p == null) continue;
                shotLen = ShotLength;
                if (s == Shot.FlockView) shotLen = Mathf.Max(14f, ShotLength);
                if (s == Shot.GroundRush)
                {
                    // A fixed spot low on the deck, 150-220 m ahead of the pack, at the lane edge.
                    float pf = DeckFraction(p.Centroid, out _);
                    groundF = Mathf.Min(0.985f, pf + UnityEngine.Random.Range(90f, 140f) / Mathf.Max(1f, deckLen));
                    Vector3 spot = DeckPoint(groundF);
                    Vector3 dir = DeckPoint(Mathf.Min(1f, groundF + 0.01f)) - DeckPoint(Mathf.Max(0f, groundF - 0.01f)); dir.y = 0f; dir.Normalize();
                    float lane = UnityEngine.Random.value < 0.5f ? -9f : 9f; // at the deck edge, beside the column rather than in it
                    groundEye = spot + new Vector3(dir.z, 0f, -dir.x) * lane + Vector3.up * 2.2f;
                    shotLen = Mathf.Max(16f, ShotLength);
                }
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

        /// <summary>The healthy pack nearest the airport: the head of the column.</summary>
        private static Pack Lead()
        {
            Pack best = null;
            float bd = float.MaxValue;
            foreach (Pack p in Director.Packs)
            {
                if (p.Members.Count < 10) continue;
                Vector3 d = p.Centroid - Airport; d.y = 0f;
                if (d.sqrMagnitude < bd) { bd = d.sqrMagnitude; best = p; }
            }
            return best ?? Biggest();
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
                if (u is GroundVehicle && !u.disabled && Targets.IsEnemyHQ(u.NetworkHQ) && !Carriers.Is(u)) defs.Add(u);
            foreach (Unit u in defs)
            {
                Vector3 up = u.transform.position - origin;
                foreach (Pack p in Director.Packs)
                {
                    if (p.Members.Count < 5) continue;
                    Vector3 d = p.Centroid - up; d.y = 0f;
                    if (d.sqrMagnitude < bd && d.sqrMagnitude > 60f * 60f && d.sqrMagnitude < 450f * 450f) { bd = d.sqrMagnitude; best = p; def = u; }
                }
            }
            return best;
        }
    }
}
