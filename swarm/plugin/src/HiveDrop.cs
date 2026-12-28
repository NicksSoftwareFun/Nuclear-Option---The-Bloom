using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Bloom menu tool: aim at the ground, see a purple warning circle where the hive rock will land, click, and a
    /// Bloom_HiveBoulder (from The Bloom) falls out of the sky onto it. The Bloom mod turns a rock that reaches the
    /// ground into a hive; shooting it down in the air stops that.
    /// </summary>
    internal static class HiveDrop
    {
        public static bool Placing { get; private set; }
        private static GameObject ring;
        private static LineRenderer outer, inner;
        private static Vector3 aimG;
        private static bool haveAim;
        private static Missile rock;
        private static float rockGoneAt = -1f, launchTime;
        private static Vector3 p0G, v0, targetG;
        private const float FlightTime = 16f, OuterR = 120f, InnerR = 35f;

        public static void Begin() { Placing = true; BloomLog.Add("Aim at the ground and left click to drop the hive rock (hold Left Alt for the mouse). Right click or Esc cancels."); }
        public static void Cancel() { Placing = false; if (rock == null) HideRing(); }

        public static void Tick()
        {
            if (ring != null) ring.transform.position = targetG + Datum.originPosition;
            if (Placing)
            {
                if (Input.GetMouseButtonDown(1) || Input.GetKeyDown(KeyCode.Escape)) { Cancel(); return; }
                haveAim = Aim(out aimG);
                if (haveAim) { targetG = aimG; ShowRing(aimG); }
                if (haveAim && Input.GetMouseButtonDown(0) && !BloomMenu.MouseOverWindow()) { Placing = false; Drop(aimG); }
            }
            Guide();
            if (rock == null && rockGoneAt < 0f && ring != null && !Placing && launchTime > 0f) rockGoneAt = Time.time;
            if (rockGoneAt > 0f && Time.time > rockGoneAt + 4f) { HideRing(); HideMapZone(); rockGoneAt = -1f; launchTime = 0f; }
        }

        // Test tool hooks (HudTest).
        internal static Vector3 TestTarget()
        {
            Unit src = BloomOwner();
            Vector3 a = src != null ? src.transform.position - Datum.originPosition : Vector3.zero;
            Vector3 b = a;
            if (Targets.ForcedHQ != null)
            {
                int ti = Targets.Nearest(a, 1e7f, null);
                if (ti >= 0) b = Targets.Entries[ti].Pos;
            }
            Vector3 d = b - a; d.y = 0f;
            Vector3 g = a + (d.sqrMagnitude > 1f ? d.normalized * Mathf.Min(1500f, d.magnitude * 0.5f) : new Vector3(1200f, 0f, 0f));
            Vector3 o = Datum.originPosition;
            if (Physics.Raycast(new Vector3(g.x + o.x, 4000f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 8000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) g.y = h.point.y - o.y;
            return g;
        }
        internal static void TestPlace(Vector3 g) { targetG = g; aimG = g; ShowRing(g); }
        internal static Vector3 TestRingCentre() => targetG;
        internal static void TestDrop() { Drop(aimG); }
        internal static string TestState() => rock == null ? $"gone (ring {(ring != null && ring.activeSelf ? "up" : "down")})" : $"at ({(rock.transform.position - Datum.originPosition).x:0},{(rock.transform.position - Datum.originPosition).y:0},{(rock.transform.position - Datum.originPosition).z:0}) target ({targetG.x:0},{targetG.y:0},{targetG.z:0})";

        private static bool Aim(out Vector3 g)
        {
            g = Vector3.zero;
            Camera cam = Camera.main;
            CameraStateManager csm = SceneSingleton<CameraStateManager>.i;
            if (csm != null && csm.mainCamera != null) cam = csm.mainCamera;
            if (cam == null) return false;
            Ray r = Cursor.visible ? cam.ScreenPointToRay(Input.mousePosition) : new Ray(cam.transform.position, cam.transform.forward);
            if (!Physics.Raycast(r, out RaycastHit h, 40000f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore)) return false;
            g = h.point - Datum.originPosition;
            return true;
        }

        private static void Drop(Vector3 target)
        {
            if (NetworkManagerNuclearOption.i == null || !NetworkManagerNuclearOption.i.Server.Active) return;
            if (Encyclopedia.i == null || !Encyclopedia.i.TryGetPrefab("Bloom_HiveBoulder", out GameObject prefab)) { BloomLog.Add("Bloom_HiveBoulder not found: The Bloom mod must be installed", true); HideRing(); return; }
            Unit owner = BloomOwner();
            // With the Bloom on its own side (or no Bloom unit in a stock mission), TheBloom.dll throws the rock
            // for that side with no owner unit; the hive takes its side from the rock.
            bool third = Targets.FindThird() != null || owner == null;
            if (third && throwMethod == null) { throwMethod = HarmonyLib.AccessTools.Method(HarmonyLib.AccessTools.TypeByName("TheBloom.ThirdSide"), "Throw"); }
            if (third && throwMethod == null)
            {
                if (owner == null) { BloomLog.Add("No Bloom unit on the map to own the hive rock", true); HideRing(); return; }
                third = false;
            }
            // Comes in from the side of the Bloom's own ground, high and steep, so it can be seen and shot at.
            Vector3 from = owner != null ? owner.transform.position - Datum.originPosition - target : new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)); from.y = 0f;
            from = from.sqrMagnitude > 1f ? from.normalized : Vector3.forward;
            p0G = target + from * 900f + Vector3.up * 1600f;
            targetG = target;
            float g = -Physics.gravity.y;
            v0 = (target - p0G) / FlightTime + Vector3.up * (0.5f * g * FlightTime);
            try
            {
                Vector3 local = p0G + Datum.originPosition;
                if (third)
                {
                    rock = throwMethod.Invoke(null, new object[] { prefab, local, Quaternion.LookRotation(v0), v0 }) as Missile;
                    if (rock == null) { BloomLog.Add("Hive rock could not be thrown for the Bloom side", true); HideRing(); return; }
                }
                else rock = NetworkSceneSingleton<Spawner>.i.SpawnMissile(prefab, local, Quaternion.LookRotation(v0), v0, null, owner);
                launchTime = Time.time;
                rockGoneAt = -1f;
                BloomLog.Add($"Hive rock dropped, lands at ({target.x:0},{target.z:0}) in {FlightTime:0} s");
                // The ground ring is only for aiming. Once the rock is coming, warn like the game warns of a nuke:
                // a zone on the map, in purple, and a line in the game messages (Nick 12-28 17:01).
                HideRing();
                ShowMapZone(target);
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Hive rock drop failed: " + ex.Message); HideRing(); }
        }

        /// <summary>Keeps the rock on its planned fall, against drag and wind, until it hits.</summary>
        private static void Guide()
        {
            if (rock == null || launchTime <= 0f) return;
            if (rock.disabled) { rock = null; return; }
            float t = Time.time - launchTime;
            if (t > FlightTime + 15f)
            {
                // Never hit anything we know of (fell in water, stuck): forget it so expansion carries on.
                SwarmPlugin.Log.LogInfo($"Hive rock still about {t:0} s after launch at ({(rock.transform.position - Datum.originPosition).x:0},{(rock.transform.position - Datum.originPosition).y:0},{(rock.transform.position - Datum.originPosition).z:0}); letting it go");
                rock = null;
                return;
            }
            Vector3 g = Physics.gravity;
            Vector3 want = p0G + v0 * t + 0.5f * g * t * t;
            Vector3 vel = v0 + g * t;
            Rigidbody rb = rock.rb;
            if (rb == null) return;
            Vector3 cur = rock.transform.position - Datum.originPosition;
            rb.linearVelocity = vel + (want - cur) * 1.5f;
        }

        public static bool RockInFlight => rock != null;

        /// <summary>Mission expansion: a hive flings a rock to g, with the same warning ring.</summary>
        public static bool AutoDrop(Vector3 g, Unit from)
        {
            if (rock != null || Placing) return false;
            aimG = g; targetG = g;
            ShowRing(g);
            preferOwner = from;
            Drop(g);
            preferOwner = null;
            return rock != null;
        }

        private static Unit preferOwner;
        private static System.Reflection.MethodInfo throwMethod;

        private static Unit BloomOwner()
        {
            if (preferOwner != null && !preferOwner.disabled) return preferOwner;
            Unit best = null;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.definition == null || u.definition.jsonKey == null) continue;
                string k = u.definition.jsonKey;
                if (!k.StartsWith("Bloom_") || k == "Bloom_HiveBoulder") continue;
                if (u is Building) return u;
                if (best == null) best = u;
            }
            return best;
        }

        private static void ShowRing(Vector3 centre)
        {
            if (ring == null)
            {
                ring = new GameObject("Bloom hive rock warning");
                Object.DontDestroyOnLoad(ring);
                Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? SwarmRenderer.FindLit();
                var m = new Material(sh) { name = "BloomWarning" };
                Color purple = new Color(0.5f, 0.08f, 0.9f, 1f);
                m.SetColor("_BaseColor", purple); m.color = purple;
                m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", purple * 1.3f);
                outer = MakeLine(ring, m, 12f);
                inner = MakeLine(ring, m, 6f);
            }
            ring.SetActive(true);
            ring.transform.position = centre + Datum.originPosition;
            Circle(outer, centre, OuterR);
            Circle(inner, centre, InnerR);
        }

        private static LineRenderer MakeLine(GameObject parent, Material m, float width)
        {
            var go = new GameObject("ring");
            go.transform.SetParent(parent.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.positionCount = 64;
            lr.widthMultiplier = width;
            lr.sharedMaterial = m;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        private static float nextRingRays;

        private static void Circle(LineRenderer lr, Vector3 centre, float r)
        {
            if (Time.time < nextRingRays && lr == inner) return;
            if (lr == inner) nextRingRays = Time.time + 0.1f;
            Vector3 o = Datum.originPosition;
            for (int k = 0; k < 64; k++)
            {
                float a = k / 64f * Mathf.PI * 2f;
                Vector3 g = centre + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                float y = centre.y;
                if (Physics.Raycast(new Vector3(g.x + o.x, centre.y + 600f + o.y, g.z + o.z), Vector3.down, out RaycastHit h, 1500f, 1 << PhysicsLayers.Statics, QueryTriggerInteraction.Ignore))
                    y = h.point.y - o.y;
                lr.SetPosition(k, new Vector3(g.x - centre.x, y - centre.y + 2.5f, g.z - centre.z));
            }
        }

        private static GameObject mapZone;
        // Radius drawn on the map: the hive and its first creep, and large enough to read at map scale.
        // Nick 20:47: the same circle as a 1.5 kt nuke. The game draws a nuke zone at 2 x 13 x yield^(1/3), yield
        // 1,500,000 kg: 2,975 m.
        private const float MapZoneRadius = 2975f;

        private static void ShowMapZone(Vector3 g)
        {
            HideMapZone();
            try
            {
                DynamicMap map = SceneSingleton<DynamicMap>.i;
                if (map != null && GameAssets.i != null && GameAssets.i.exclusionZoneDisplay != null && map.iconLayer != null)
                {
                    mapZone = Object.Instantiate(GameAssets.i.exclusionZoneDisplay, map.iconLayer.transform);
                    mapZone.transform.localPosition = new Vector3(g.x, g.z, 0f) * map.mapDisplayFactor;
                    mapZone.transform.localScale = Vector3.one * (MapZoneRadius * map.mapDisplayFactor);
                    Color purple = new Color(0.62f, 0.2f, 1f);
                    foreach (UnityEngine.UI.Graphic gr in mapZone.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) { purple.a = gr.color.a; gr.color = purple; }
                    foreach (SpriteRenderer sr in mapZone.GetComponentsInChildren<SpriteRenderer>(true)) { purple.a = sr.color.a; sr.color = purple; }
                }
                GameplayUI ui = SceneSingleton<GameplayUI>.i;
                if (ui != null) ui.GameMessage("Bloom hive rock incoming, impact zone marked on the map!");
                if (GameAssets.i != null && GameAssets.i.radioStatic != null) SoundManager.PlayInterfaceOneShot(GameAssets.i.radioStatic);
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Hive rock map warning failed: " + ex.Message); }
        }

        private static void HideMapZone() { if (mapZone != null) Object.Destroy(mapZone); mapZone = null; }

        private static void HideRing() { if (ring != null) ring.SetActive(false); }
    }
}
