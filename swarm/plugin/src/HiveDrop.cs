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
            if (rockGoneAt > 0f && Time.time > rockGoneAt + 4f) { HideRing(); rockGoneAt = -1f; launchTime = 0f; }
        }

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
            if (owner == null) { BloomLog.Add("No Bloom unit on the map to own the hive rock", true); HideRing(); return; }
            // Comes in from the side of the Bloom's own ground, high and steep, so it can be seen and shot at.
            Vector3 from = owner.transform.position - Datum.originPosition - target; from.y = 0f;
            from = from.sqrMagnitude > 1f ? from.normalized : Vector3.forward;
            p0G = target + from * 900f + Vector3.up * 1600f;
            targetG = target;
            float g = -Physics.gravity.y;
            v0 = (target - p0G) / FlightTime + Vector3.up * (0.5f * g * FlightTime);
            try
            {
                Vector3 local = p0G + Datum.originPosition;
                rock = NetworkSceneSingleton<Spawner>.i.SpawnMissile(prefab, local, Quaternion.LookRotation(v0), v0, null, owner);
                launchTime = Time.time;
                rockGoneAt = -1f;
                BloomLog.Add($"Hive rock dropped, lands at ({target.x:0},{target.z:0}) in {FlightTime:0} s");
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Hive rock drop failed: " + ex.Message); HideRing(); }
        }

        /// <summary>Keeps the rock on its planned fall, against drag and wind, until it hits.</summary>
        private static void Guide()
        {
            if (rock == null || launchTime <= 0f) return;
            if (rock.disabled) { rock = null; return; }
            float t = Time.time - launchTime;
            Vector3 g = Physics.gravity;
            Vector3 want = p0G + v0 * t + 0.5f * g * t * t;
            Vector3 vel = v0 + g * t;
            Rigidbody rb = rock.rb;
            if (rb == null) return;
            Vector3 cur = rock.transform.position - Datum.originPosition;
            rb.linearVelocity = vel + (want - cur) * 1.5f;
        }

        private static Unit BloomOwner()
        {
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
                Color purple = new Color(0.7f, 0.25f, 1f, 1f);
                m.SetColor("_BaseColor", purple); m.color = purple;
                outer = MakeLine(ring, m, 6f);
                inner = MakeLine(ring, m, 3f);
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

        private static void HideRing() { if (ring != null) ring.SetActive(false); }
    }
}
