using System.Collections.Generic;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Hidden stock units that stand in for a flock or a ground pack, so the game's
    /// detection, HUD, turrets, missiles and AI pilots can see and lock the swarm.
    /// Carriers are invisible, have no colliders, take no damage, never fire and are
    /// moved by the plugin. They are removed when their flock or pack dies.
    /// </summary>
    internal static class Carriers
    {
        private static readonly HashSet<Unit> all = new HashSet<Unit>();
        public static readonly Dictionary<Unit, Pack> ByPack = new Dictionary<Unit, Pack>();

        public static bool Is(Unit u) => u != null && all.Contains(u);
        public static int Count => all.Count;

        public static void Register(Unit u) { if (u != null) all.Add(u); }
        public static void Unregister(Unit u) { if (u != null) { all.Remove(u); ByPack.Remove(u); hideSets.Remove(u.GetInstanceID()); } }

        private static void PruneHideSets()
        {
            var keep = new HashSet<int>();
            foreach (Unit u in all) if (u != null) keep.Add(u.GetInstanceID());
            var drop = new List<int>();
            foreach (int k in hideSets.Keys) if (!keep.Contains(k)) drop.Add(k);
            foreach (int k in drop) hideSets.Remove(k);
        }

        private sealed class HideSet
        {
            public Rigidbody[] Bodies;
            public Collider[] Colliders;
            public Renderer[] Renderers;
            public AudioSource[] Audio;
            public ParticleSystem[] Particles;
            public Light[] Lights;
            public TrailRenderer[] Trails;
            public float Rescan;
        }

        // Component lists per stand-in. Hide runs every frame for a new carrier's first 5 s and every 2 s after,
        // and walking the hierarchy eight times each call added up with 90 carriers swapping at the cap.
        private static readonly Dictionary<int, HideSet> hideSets = new Dictionary<int, HideSet>();

        /// <summary>Makes a unit invisible, silent and inert. Safe to repeat.</summary>
        public static void Hide(Unit a, List<Rigidbody> bodies)
        {
            int id = a.GetInstanceID();
            float now = Time.time;
            if (!hideSets.TryGetValue(id, out HideSet h) || now > h.Rescan)
            {
                if (h == null)
                {
                    if (hideSets.Count > 600) PruneHideSets();
                    h = new HideSet();
                    hideSets[id] = h;
                }
                h.Rescan = now + 10f;
                h.Bodies = a.GetComponentsInChildren<Rigidbody>(true);
                h.Colliders = a.GetComponentsInChildren<Collider>(true);
                h.Renderers = a.GetComponentsInChildren<Renderer>(true);
                h.Audio = a.GetComponentsInChildren<AudioSource>(true);
                h.Particles = a.GetComponentsInChildren<ParticleSystem>(true);
                h.Lights = a.GetComponentsInChildren<Light>(true);
                h.Trails = a.GetComponentsInChildren<TrailRenderer>(true);
            }
            bodies.Clear();
            foreach (Rigidbody rb in h.Bodies) if (rb != null) bodies.Add(rb);
            foreach (Rigidbody rb in bodies) { rb.isKinematic = true; rb.useGravity = false; rb.detectCollisions = false; }
            // A ground carrier's own vehicle code would still run its ground job and set velocities on the
            // kinematic body: 2-3 Unity warnings a frame in stress80k and work for nothing. It is moved by hand.
            if (a is GroundVehicle gv && gv.enabled) gv.enabled = false;
            foreach (Collider c in h.Colliders) if (c != null && c.enabled) c.enabled = false;
            foreach (Renderer r in h.Renderers) if (r != null && (r.enabled || !r.forceRenderingOff)) { r.enabled = false; r.forceRenderingOff = true; }
            foreach (AudioSource s in h.Audio) if (s != null) s.mute = true;
            foreach (ParticleSystem ps in h.Particles) if (ps != null && ps.isPlaying) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            foreach (Light l in h.Lights) if (l != null && l.enabled) l.enabled = false;
            foreach (TrailRenderer t in h.Trails) if (t != null && t.enabled) t.enabled = false;
            if (a is Aircraft ac && ac.pilots != null)
                foreach (Pilot p in ac.pilots)
                    if (p != null && p.currentState != null) p.SwitchState(null);
        }

        /// <summary>
        /// Moves a hidden stand-in, its rigidbodies too: the game reads positions from bodies, and parts that are not
        /// children of the root stayed where the carrier was born. Spectating a flock took the camera there, far off
        /// and under the ground (Nick 12-28 22:32).
        /// </summary>
        public static void Place(Unit u, List<Rigidbody> bodies, Vector3 pos, Quaternion rot)
        {
            Transform root = u.transform;
            root.SetPositionAndRotation(pos, rot);
            if (bodies == null) return;
            foreach (Rigidbody rb in bodies)
            {
                if (rb == null) continue;
                Transform t = rb.transform;
                if (t != root && !t.IsChildOf(root)) t.SetPositionAndRotation(pos, rot);
                rb.position = t.position;
                rb.rotation = t.rotation;
            }
        }

        /// <summary>
        /// Takes a carrier off every side's list of lased units before it goes. The laser pods refresh that list four
        /// times a second, and a laser missile launched in between would look up the position of a removed carrier.
        /// </summary>
        private static void ClearLaser(Unit u)
        {
            foreach (FactionHQ hq in FactionRegistry.GetAllHQs())
                for (int i = 0; hq != null && i < 64 && hq.IsTargetLased(u); i++) hq.UpdateLasedState(u, false);
        }

        public static void Destroy(Unit u)
        {
            if (u == null) return;
            AIStandIns.OnDestroy(u);
            Unregister(u);
            ClearLaser(u);
            try
            {
                var nm = NuclearOption.Networking.NetworkManagerNuclearOption.i;
                if (nm != null && nm.Server.Active) nm.ServerObjectManager.Destroy(u.Identity, true);
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogWarning("Carrier removal failed: " + ex.Message); }
        }

        // ---- Ground packs ----

        private static UnitDefinition packDef;
        private static bool packDefMissing;

        /// <summary>Finds a unit definition by key, also among definitions hidden from the encyclopedia lists.</summary>
        public static UnitDefinition FindByKey(string key)
        {
            if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition d) && d != null && d.unitPrefab != null) return d;
            foreach (UnitDefinition u in Resources.FindObjectsOfTypeAll<UnitDefinition>())
                if (u != null && u.jsonKey == key && u.unitPrefab != null) return u;
            return null;
        }

        private static UnitDefinition PackDefinition()
        {
            if (packDef != null || packDefMissing) return packDef;
            if (Settings.PreferBloomCarriers.Value)
            {
                packDef = FindByKey("Bloom_PackCarrier");
                if (packDef != null) { SwarmPlugin.Log.LogInfo("Pack carrier: Bloom_PackCarrier"); return packDef; }
            }
            string key = Settings.PackCarrierVehicle.Value;
            if (Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out UnitDefinition d) && d != null && d.unitPrefab != null)
                packDef = d;
            else
            {
                packDefMissing = true;
                BloomLog.Add($"Pack carrier vehicle {key} not found: defenders cannot lock ground packs", true);
            }
            return packDef;
        }

        public static void SpawnForPack(Pack p)
        {
            if (p.Carrier != null || p.Members.Count == 0) return;
            UnitDefinition def = PackDefinition();
            if (def == null) return;
            FactionHQ hq = Flocks.BloomHQ();
            if (hq == null) return;
            try
            {
                Spawner sp = NetworkSceneSingleton<Spawner>.i;
                Vector3 pos = p.Centroid;
                GroundVehicle v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(pos), Quaternion.identity, Vector3.zero, hq,
                    "Bloom Pack " + p.Id, 0.5f, true, null);
                if (v == null) return;
                p.Carrier = v;
                Register(v);
                ByPack[v] = p;
                p.Bodies = new List<Rigidbody>();
                Hide(v, p.Bodies);
                p.NextHide = Time.time + 1f;
                p.CarrierBorn = Time.time;
            }
            catch (System.Exception ex)
            {
                SwarmPlugin.Log.LogError("Pack carrier spawn failed: " + ex.Message);
                packDefMissing = true;
            }
        }

        /// <summary>A hidden stand-in that is not a pack's (egg fields): registered, hidden, placed by its owner.</summary>
        public static Unit SpawnStandIn(Vector3 mapPos, string name, List<Rigidbody> bodies)
        {
            UnitDefinition def = PackDefinition();
            FactionHQ hq = Flocks.BloomHQ();
            if (def == null || hq == null) return null;
            try
            {
                Spawner sp = NetworkSceneSingleton<Spawner>.i;
                GroundVehicle v = sp.SpawnVehicle(def.unitPrefab, new GlobalPosition(mapPos), Quaternion.identity, Vector3.zero, hq, name, 0.5f, true, null);
                if (v == null) return null;
                Register(v);
                Hide(v, bodies);
                return v;
            }
            catch (System.Exception ex) { SwarmPlugin.Log.LogError("Stand-in spawn failed: " + ex.Message); return null; }
        }

        /// <summary>A hidden, still stand-in of the pack carrier type (living bridges' lock point). Null if none can be made.</summary>
        public static Unit SpawnStandIn(string name, Vector3 globalPos, List<Rigidbody> bodies)
        {
            UnitDefinition def = PackDefinition();
            if (def == null) return null;
            FactionHQ hq = Flocks.BloomHQ();
            if (hq == null) return null;
            try
            {
                GroundVehicle v = NetworkSceneSingleton<Spawner>.i.SpawnVehicle(def.unitPrefab, new GlobalPosition(globalPos), Quaternion.identity, Vector3.zero, hq, name, 0.5f, true, null);
                if (v == null) return null;
                Register(v);
                Hide(v, bodies);
                return v;
            }
            catch (System.Exception ex)
            {
                SwarmPlugin.Log.LogError("Stand-in spawn failed: " + ex.Message);
                return null;
            }
        }

        private static int quickLosses;

        public static void MovePackCarrier(Pack p, float now)
        {
            Unit c = p.Carrier;
            if (c == null) return;
            if (c.disabled)
            {
                Unregister(c); p.Carrier = null;
                // Lost straight after spawning (not to a fight): wait a while before trying again instead of looping.
                if (now - p.CarrierBorn < 10f) { p.CarrierBorn = now + 30f; if (quickLosses++ < 10) SwarmPlugin.Log.LogInfo($"Pack {p.Id} carrier lost {now - p.CarrierBorn + 30f:0.0} s after spawn; retry in 30 s"); }
                return;
            }
            if (now < p.CarrierBorn + 5f || now > p.NextHide)
            {
                p.NextHide = now + 2f;
                Hide(c, p.Bodies);
            }
            Vector3 fwd = p.Heading.sqrMagnitude > 0.01f ? p.Heading : Vector3.forward;
            // The knot is found a few times a second, but the lock point eases toward it relative to the moving pack:
            // snapping it made the targeting camera and HUD aim jump around (Nick 12-27).
            if (now >= p.NextAim)
            {
                p.NextAim = now + 0.5f;
                Vector3 goal = DensestSpot(p) - p.Centroid;
                // Stay with the current knot unless the new one is clearly elsewhere.
                if ((goal - p.AimOffsetGoal).sqrMagnitude > 15f * 15f || p.AimOffsetGoal == Vector3.zero) p.AimOffsetGoal = goal;
            }
            // Under attack by an AI aircraft, the lock point creeps instead of sliding, so the run it lined up stays good.
            bool attacked = AIStandIns.On && AIStandIns.Targeted(c);
            p.AimOffset = Vector3.MoveTowards(p.AimOffset, p.AimOffsetGoal, (attacked ? 1.5f : 6f) * Time.deltaTime);
            Vector3 lastAim = p.AimPoint;
            p.AimPoint = p.Centroid + p.AimOffset;
            Place(c, p.Bodies, p.AimPoint + Datum.originPosition + Vector3.up * 0.5f, Quaternion.LookRotation(fwd, Vector3.up));
            // The game's AI leads shots and bomb drops with the target body's velocity. A stand-in moved by hand reads
            // zero, so its body is made a non-kinematic, gravity-free, collision-free body carrying the pack's speed.
            Rigidbody rb = c.rb;
            if (rb != null && AIStandIns.On)
            {
                float dt = Time.deltaTime;
                Vector3 v = dt > 0f && lastAim != Vector3.zero ? (p.AimPoint - lastAim) / dt : Vector3.zero;
                if (v.sqrMagnitude > 40f * 40f) v = Vector3.zero; // a jump (merge, first frame), not walking
                if (rb.isKinematic) { rb.isKinematic = false; rb.useGravity = false; rb.detectCollisions = false; }
                p.CarrierVel = Vector3.Lerp(p.CarrierVel, v, Mathf.Clamp01(dt * 2f));
                rb.linearVelocity = p.CarrierVel;
                rb.angularVelocity = Vector3.zero;
            }
            else if (rb != null && !rb.isKinematic) rb.isKinematic = true;
        }

        /// <summary>
        /// Where a lock on this pack should point: the creature with the most others close around it. The centroid of a
        /// pack strung along a bending road can be open ground with no creature on it (Nick 12-27: laser-guided bombs hit
        /// the middle of packs, not the creatures).
        /// </summary>
        private static Vector3 DensestSpot(Pack p)
        {
            List<int> m = p.Members;
            int n = m.Count;
            if (n == 0) return p.Centroid;
            int samples = Mathf.Min(n, 24), stride = Mathf.Max(1, n / samples);
            int best = -1, bestCount = -1;
            for (int s = 0; s < n; s += stride)
            {
                int i = m[s];
                if (!Swarm.IsAlive(i)) continue;
                Vector3 a = Swarm.Pos[i];
                int count = 0;
                for (int k = 0; k < n; k += 2)
                {
                    Vector3 d = Swarm.Pos[m[k]] - a;
                    if (d.x * d.x + d.z * d.z < 144f) count++;
                }
                if (count > bestCount) { bestCount = count; best = i; }
            }
            if (best < 0) return p.Centroid;
            // Average of the knot itself, so the spot sits among the creatures rather than on one at its edge.
            Vector3 c = Swarm.Pos[best], sum = Vector3.zero; int ns = 0;
            for (int k = 0; k < n; k++)
            {
                Vector3 q = Swarm.Pos[m[k]], d = q - c;
                if (d.x * d.x + d.z * d.z < 144f) { sum += q; ns++; }
            }
            return ns > 0 ? sum / ns : c;
        }

        public static void Clear()
        {
            foreach (Unit u in new List<Unit>(all)) Destroy(u);
            all.Clear();
            ByPack.Clear();
            packDef = null;
            packDefMissing = false;
        }
    }
}
