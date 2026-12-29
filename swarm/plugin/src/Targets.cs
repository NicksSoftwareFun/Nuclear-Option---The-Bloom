using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace TheBloom.Swarm
{
    internal enum TargetKind : byte
    {
        Vehicle,
        Building,
        Container,
        Pilot,
        Aircraft,
    }

    internal sealed class TargetEntry
    {
        public bool Active;
        public Unit Unit;
        public GroundVehicle Vehicle;
        public TargetKind Kind;
        public Vector3 Pos;       // global
        public Vector3 Fwd;
        public Vector3 Right;
        public Vector3 Vel;
        public float Speed;
        public float HalfLength;
        public float HalfWidth;
        public float Radius;
        public float ArmorTier;
        public float ClawFactor;
        public UnitPart Part;
        public int SlotCount;
        public int[] SlotOwner = new int[0];
        public int Clingers;
        public float DamageAccum;
        public float DamageDealt;
        public int Waiters;        // creatures in the second ring this frame (counted by Director)
        public bool Seen;
    }

    /// <summary>
    /// Units the swarm can attack, kept with stable indices so creatures can hold
    /// a reference to the one they cling to. Membership refreshes twice a second,
    /// positions every frame.
    /// </summary>
    internal static class Targets
    {
        public static readonly List<TargetEntry> Entries = new List<TargetEntry>();
        public static readonly Dictionary<GroundVehicle, float> SlowFactor = new Dictionary<GroundVehicle, float>();
        public static FactionHQ TargetHQ;
        /// <summary>Set by the demo: the faction the Bloom attacks, ahead of the config and the local player.</summary>
        public static FactionHQ ForcedHQ;
        public static string TargetName = "none";

        /// <summary>
        /// Three-way battles (TheBloom.dll ThirdSide, modelling thread 12-28): when the Bloom has its own HQ and the
        /// hives belong to it, every unit of every other HQ is a target. Otherwise the Bloom attacks TargetHQ only.
        /// </summary>
        public static FactionHQ ThirdHQ;
        public static bool ThreeWay;
        private static System.Reflection.MethodInfo thirdFind, thirdMake;
        private static bool thirdLooked;

        private static void LookThird()
        {
            if (thirdLooked) return;
            thirdLooked = true;
            System.Type t = AccessTools.TypeByName("TheBloom.ThirdSide");
            if (t == null) return;
            thirdFind = AccessTools.Method(t, "Find");
            thirdMake = AccessTools.Method(t, "Make");
            SwarmPlugin.Log.LogInfo("ThirdSide found in TheBloom.dll: three-way battles supported");
        }

        public static FactionHQ FindThird()
        {
            LookThird();
            try { return thirdFind != null ? thirdFind.Invoke(null, null) as FactionHQ : null; } catch { return null; }
        }

        /// <summary>Creates the Bloom's own side during a running mission (host only); null when unavailable.</summary>
        public static FactionHQ MakeThird()
        {
            LookThird();
            try { return thirdMake != null ? thirdMake.Invoke(null, null) as FactionHQ : null; } catch { return null; }
        }

        /// <summary>True when units of this HQ are the Bloom's enemies.</summary>
        public static bool IsEnemyHQ(FactionHQ hq)
        {
            if (hq == null) return false;
            if (ThreeWay) return hq != ThirdHQ;
            return hq == TargetHQ;
        }

        private static void RefreshThird()
        {
            ThirdHQ = FindThird();
            FactionHQ hives = Waves.BloomHQ;
            ThreeWay = ThirdHQ != null && (hives == null || hives == ThirdHQ);
        }

        private static readonly Dictionary<Unit, int> lookup = new Dictionary<Unit, int>();
        private static readonly Stack<int> freeEntries = new Stack<int>();
        private static float nextRefresh;
        private static float nextDamage;

        private static readonly AccessTools.FieldRef<UnitPart, bool> criticalPartRef =
            AccessTools.FieldRefAccess<UnitPart, bool>("criticalPart");

        public static int ActiveCount
        {
            get
            {
                int n = 0;
                foreach (var e in Entries) if (e.Active) n++;
                return n;
            }
        }

        public static void Clear()
        {
            Entries.Clear();
            lookup.Clear();
            freeEntries.Clear();
            SlowFactor.Clear();
            TargetHQ = null;
            ForcedHQ = null;
            ThirdHQ = null;
            ThreeWay = false;
            nextRefresh = 0f;
        }

        private static FactionHQ ResolveHQ()
        {
            if (ForcedHQ != null) return ForcedHQ;
            string name = Settings.TargetFaction.Value;
            if (!string.IsNullOrEmpty(name)) return FactionRegistry.HqFromName(name);
            if (GameManager.GetLocalHQ(out FactionHQ hq) && hq != null) return hq;
            // Spectating with no faction: attack whichever faction has the most units.
            var counts = new Dictionary<FactionHQ, int>();
            FactionHQ best = null;
            int bestCount = 0;
            foreach (Unit u in UnitRegistry.allUnits)
            {
                if (u == null || u.disabled || u.NetworkHQ == null || u.NetworkHQ == ThirdHQ || Carriers.Is(u)) continue;
                counts.TryGetValue(u.NetworkHQ, out int c);
                counts[u.NetworkHQ] = ++c;
                if (c > bestCount) { bestCount = c; best = u.NetworkHQ; }
            }
            return best;
        }

        /// <summary>Nick's rule: bunkers and hardened hangars are immune to the swarm.</summary>
        private static bool Hardened(UnitDefinition d)
        {
            string k = ((d.jsonKey ?? "") + " " + (d.unitName ?? "")).ToLowerInvariant();
            return k.Contains("bunker") || k.Contains("harden") || k.Contains("shelter") || k.Contains("underground") || k.Contains("pillbox");
        }

        /// <summary>Soft buildings and ordinary hangars can be clawed; bunkers, shelters and underground hangars cannot.</summary>
        private static bool Attackable(UnitDefinition d)
        {
            if (Hardened(d)) return false;
            if ((d.jsonKey ?? "").StartsWith("hangar_")) return true;
            return d.armorTier <= Settings.MaxClawArmorTier.Value;
        }

        private static bool IsValid(Unit u, out TargetKind kind)
        {
            kind = TargetKind.Vehicle;
            if (u == null || u.disabled) return false;
            if (!IsEnemyHQ(u.NetworkHQ) || Carriers.Is(u)) return false;
            Vector3 gp = u.transform.position - Datum.originPosition;
            // Air too thin to breathe is safe from the Bloom.
            if (gp.y > 6000f) return false;
            switch (u)
            {
                case GroundVehicle _:
                    kind = TargetKind.Vehicle;
                    return true;
                case Building _:
                    kind = TargetKind.Building;
                    return u.definition != null && Attackable(u.definition);
                case Container _:
                    kind = TargetKind.Container;
                    return true;
                case PilotDismounted _:
                    // Pilots on foot are left alone: claws could not kill them and packs circled one for minutes
                    // (playtest 12-28 22:48, "Pilot Rank 5").
                    kind = TargetKind.Pilot;
                    return false;
                case Aircraft _:
                    kind = TargetKind.Aircraft;
                    // Landed, taxiing or parked aircraft only.
                    return u.radarAlt < 4f && u.speed < 60f;
                default:
                    return false;
            }
        }

        private static bool typesLogged;

        public static void Tick(float dt)
        {
            if (!typesLogged && Encyclopedia.i != null && Encyclopedia.i.buildings != null)
            {
                typesLogged = true;
                var sb = new System.Text.StringBuilder("Building types (key tier, * = swarm ignores):");
                foreach (BuildingDefinition b in Encyclopedia.i.buildings)
                    if (b != null) sb.Append(' ').Append(b.jsonKey).Append(' ').Append(b.armorTier.ToString("0.#"))
                                   .Append(!Attackable(b) ? "*" : "").Append(';');
                SwarmPlugin.Log.LogInfo(sb.ToString());
            }
            if (Time.time >= nextRefresh)
            {
                nextRefresh = Time.time + 0.5f;
                Refresh();
            }

            Vector3 origin = Datum.originPosition;
            SlowFactor.Clear();
            float slowPer = Settings.SlowPerClinger.Value;
            float slowFloor = Settings.SlowFloor.Value;
            float dps = Settings.ClawDamagePerSecond.Value;

            for (int k = 0; k < Entries.Count; k++)
            {
                TargetEntry e = Entries[k];
                if (!e.Active) continue;
                if (e.Unit == null || e.Unit.disabled)
                {
                    Remove(k);
                    continue;
                }
                Transform t = e.Unit.transform;
                Vector3 np = t.position - origin;
                if (dt > 0f) e.Vel = Vector3.Lerp(e.Vel, (np - e.Pos) / dt, 0.3f);
                e.Pos = np;
                Vector3 f = t.forward; f.y = 0f;
                e.Fwd = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
                e.Right = new Vector3(e.Fwd.z, 0f, -e.Fwd.x);
                e.Speed = new Vector3(e.Vel.x, 0f, e.Vel.z).magnitude;

                int waiters = Mathf.Min(e.Waiters, e.SlotCount * 3);
                e.Waiters = 0;
                if (e.Clingers > 0 || waiters > 0)
                {
                    e.DamageAccum += (e.Clingers + waiters * Settings.WaiterDamageShare.Value) * dps * e.ClawFactor * dt;
                    if (e.Vehicle != null)
                        SlowFactor[e.Vehicle] = Mathf.Max(slowFloor, 1f - slowPer * e.Clingers);
                }
            }

            if (Time.time >= nextDamage)
            {
                nextDamage = Time.time + 0.5f;
                ApplyClawDamage();
            }
        }

        public static void Refresh()
        {
            RefreshThird();
            TargetHQ = ResolveHQ();
            TargetName = TargetHQ != null && TargetHQ.faction != null ? TargetHQ.faction.factionName : "none";
            foreach (var e in Entries) e.Seen = false;

            if (TargetHQ != null || ThreeWay)
            {
                List<Unit> all = UnitRegistry.allUnits;
                for (int i = 0; i < all.Count; i++)
                {
                    Unit u = all[i];
                    if (!IsValid(u, out TargetKind kind)) continue;
                    if (lookup.TryGetValue(u, out int idx))
                    {
                        Entries[idx].Seen = true;
                        continue;
                    }
                    Add(u, kind);
                }
            }

            for (int k = 0; k < Entries.Count; k++)
            {
                if (Entries[k].Active && !Entries[k].Seen) Remove(k);
            }
        }

        private static void Add(Unit u, TargetKind kind)
        {
            int idx;
            TargetEntry e;
            if (freeEntries.Count > 0)
            {
                idx = freeEntries.Pop();
                e = Entries[idx];
            }
            else
            {
                idx = Entries.Count;
                e = new TargetEntry();
                Entries.Add(e);
            }

            UnitDefinition def = u.definition;
            float len = def != null ? def.length : 0f;
            float wid = def != null ? def.width : 0f;
            if (len <= 0.1f || wid <= 0.1f)
            {
                float r0 = Mathf.Max(1f, u.maxRadius);
                len = r0 * 1.6f;
                wid = r0 * 1.0f;
            }
            if (kind == TargetKind.Pilot) { len = 0.6f; wid = 0.6f; }

            e.Active = true;
            e.Seen = true;
            e.Unit = u;
            e.Vehicle = u as GroundVehicle;
            e.Kind = kind;
            e.Pos = u.transform.position - Datum.originPosition;
            e.Vel = Vector3.zero;
            e.HalfLength = len * 0.5f;
            e.HalfWidth = wid * 0.5f;
            e.Radius = Mathf.Sqrt(e.HalfLength * e.HalfLength + e.HalfWidth * e.HalfWidth);
            e.ArmorTier = def != null ? def.armorTier : 0f;
            e.ClawFactor = 1f / (1f + Mathf.Max(0f, e.ArmorTier) * Settings.ClawArmorScale.Value);
            e.Part = PickPart(u);
            e.Clingers = 0;
            e.DamageAccum = 0f;
            e.DamageDealt = 0f;

            float r = Swarm.Radius;
            float a = e.HalfWidth + r * ClingGap, b = e.HalfLength + r * ClingGap;
            float perimeter = 4f * (a + b);
            e.SlotCount = Mathf.Clamp(Mathf.FloorToInt(perimeter / (2.04f * r)), 3, 64);
            if (e.SlotOwner.Length < e.SlotCount) e.SlotOwner = new int[e.SlotCount];
            for (int s = 0; s < e.SlotOwner.Length; s++) e.SlotOwner[s] = -1;

            lookup[u] = idx;
        }

        private static UnitPart PickPart(Unit u)
        {
            List<UnitPart> parts = u.partLookup;
            if (parts == null || parts.Count == 0) return null;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] != null && criticalPartRef(parts[i])) return parts[i];
            }
            return parts[0];
        }

        private static void Remove(int k)
        {
            TargetEntry e = Entries[k];
            if (!e.Active) return;
            // Let go of everything that was clinging to it.
            for (int s = 0; s < e.SlotOwner.Length; s++)
            {
                int c = e.SlotOwner[s];
                if (c >= 0 && Swarm.State[c] == CreatureState.Clinging && Swarm.ClingTarget[c] == k)
                {
                    Swarm.State[c] = CreatureState.Moving;
                    Swarm.ClingTarget[c] = -1;
                    Swarm.ClingSlot[c] = -1;
                }
                e.SlotOwner[s] = -1;
            }
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (Swarm.ClingTarget[i] == k) { Swarm.ClingTarget[i] = -1; Swarm.ClingSlot[i] = -1; }
            }
            // A destroyed Unity object still hashes by instance id, so this also works after destruction.
            if (!ReferenceEquals(e.Unit, null)) lookup.Remove(e.Unit);
            e.Active = false;
            e.Unit = null;
            e.Vehicle = null;
            e.Part = null;
            e.Clingers = 0;
            freeEntries.Push(k);
            Director.OnTargetLost(k);
        }

        /// <summary>The stand-in of a pack fighting this target, so kills by claws are credited to the Bloom.</summary>
        private static PersistentID Attacker(int k)
        {
            PersistentID any = PersistentID.None;
            foreach (Pack p in Director.Packs)
            {
                if (p.Carrier == null || p.Dead) continue;
                if (p.Target == k) return p.Carrier.persistentID;
                if (any == PersistentID.None) any = p.Carrier.persistentID;
            }
            return any;
        }

        private static void ApplyClawDamage()
        {
            bool server = NetworkManagerNuclearOption.i != null && NetworkManagerNuclearOption.i.Server.Active;
            for (int k = 0; k < Entries.Count; k++)
            {
                TargetEntry e = Entries[k];
                if (!e.Active || e.DamageAccum <= 0f) continue;
                float dmg = e.DamageAccum;
                e.DamageAccum = 0f;
                if (!server || e.Part == null) continue;
                e.DamageDealt += dmg;
                // Claws count as impact damage, which skips armour. Armour tier already scaled it.
                e.Part.TakeDamage(0f, 0f, 1f, 0f, dmg, Attacker(k));
            }
        }

        // Creatures are long and face inward, so their heads reach over the hull at r: stand them a little further out
        // (Nick's rule: around vehicles on the ground, never on top).
        private const float ClingGap = 1.5f;

        public static Vector3 SlotPosition(TargetEntry e, int slot, float y)
        {
            float r = Swarm.Radius;
            float a = e.HalfWidth + r * ClingGap, b = e.HalfLength + r * ClingGap;
            float perimeter = 4f * (a + b);
            float u = (slot + 0.5f) / e.SlotCount * perimeter;
            float x, z;
            if (u < 2f * a) { x = -a + u; z = b; }
            else if ((u -= 2f * a) < 2f * b) { x = a; z = b - u; }
            else if ((u -= 2f * b) < 2f * a) { x = a - u; z = -b; }
            else { u -= 2f * a; x = -a; z = -b + u; }
            Vector3 p = e.Pos + e.Right * x + e.Fwd * z;
            p.y = y;
            return p;
        }

        /// <summary>Claims the free slot nearest to a creature. Returns -1 if the target is full.</summary>
        public static int ClaimSlot(int targetIdx, int creature)
        {
            TargetEntry e = Entries[targetIdx];
            Vector3 cp = Swarm.Pos[creature];
            int best = -1;
            float bestD = float.MaxValue;
            for (int s = 0; s < e.SlotCount; s++)
            {
                if (e.SlotOwner[s] >= 0) continue;
                float d = (SlotPosition(e, s, cp.y) - cp).sqrMagnitude;
                if (d < bestD) { bestD = d; best = s; }
            }
            if (best >= 0) e.SlotOwner[best] = creature;
            return best;
        }

        public static void ReleaseSlot(int targetIdx, int slot)
        {
            if (targetIdx < 0 || targetIdx >= Entries.Count) return;
            TargetEntry e = Entries[targetIdx];
            if (slot >= 0 && slot < e.SlotOwner.Length) e.SlotOwner[slot] = -1;
        }

        /// <summary>Nearest valid target to a point, or -1.</summary>
        public static int Nearest(Vector3 gpos, float maxRange, HashSet<int> skip)
        {
            int best = -1;
            float bestD = maxRange * maxRange;
            for (int k = 0; k < Entries.Count; k++)
            {
                TargetEntry e = Entries[k];
                if (!e.Active) continue;
                if (skip != null && skip.Contains(k)) continue;
                float dx = e.Pos.x - gpos.x, dz = e.Pos.z - gpos.z;
                float d = dx * dx + dz * dz;
                if (d < bestD) { bestD = d; best = k; }
            }
            return best;
        }

        /// <summary>
        /// Pushes creatures out of target footprints, and crushes the ones under a
        /// vehicle moving faster than CrushSpeed.
        /// </summary>
        private static bool[] crushFlags = new bool[256];

        /// <summary>Main thread: which footprints crush creatures this step (Unity object checks stay off worker threads).</summary>
        public static void PrepareFootprints()
        {
            if (crushFlags.Length < Entries.Count) crushFlags = new bool[Entries.Count * 2];
            for (int k = 0; k < Entries.Count; k++)
            {
                TargetEntry e = Entries[k];
                crushFlags[k] = e.Vehicle != null && e.Speed > CrushSpeedFor(e);
            }
        }

        /// <summary>Mass of a vehicle from its unit definition (vanilla and modded alike), kg.</summary>
        private static float Mass(TargetEntry e)
        {
            UnitDefinition d = e.Unit != null ? e.Unit.definition : null;
            float m = d != null && d.mass > 1f ? d.mass : (e.Unit != null && e.Unit.rb != null && e.Unit.rb.mass > 1f ? e.Unit.rb.mass : Settings.CrushRefMass.Value);
            if (d != null && loggedMass.Add(d))
                SwarmPlugin.Log.LogInfo($"Crush: {d.unitName} mass {m:0} kg (definition {d.mass:0}, body {(e.Unit.rb != null ? e.Unit.rb.mass : 0f):0}) crushes above {Settings.CrushSpeed.Value * Mathf.Clamp(Settings.CrushRefMass.Value / Mathf.Max(1f, m), 0.4f, 4f):0.0} m/s");
            return m;
        }
        private static readonly HashSet<UnitDefinition> loggedMass = new HashSet<UnitDefinition>();

        /// <summary>Heavier vehicles crush at lower speed (Nick 12-29 19:59): CrushSpeed x reference mass / mass, 0.4x to 4x.</summary>
        public static float CrushSpeedFor(TargetEntry e)
        {
            float f = Mathf.Clamp(Settings.CrushRefMass.Value / Mathf.Max(1f, Mass(e)), 0.4f, 4f);
            return Settings.CrushSpeed.Value * f;
        }

        /// <summary>
        /// Main thread: a creature crushed by entry k takes some of the vehicle's speed (momentum shared with the body),
        /// so a vehicle ploughing a swarm slows below its crush speed and then only pushes through.
        /// </summary>
        public static void CrushSlow(int k)
        {
            if (k < 0 || k >= Entries.Count) return;
            TargetEntry e = Entries[k];
            if (e.Vehicle == null || e.Unit == null) return;
            Rigidbody rb = e.Unit.rb;
            if (rb == null || rb.isKinematic) return;
            float m = Mass(e);
            float keep = m / (m + Mathf.Max(0f, Settings.CrushCreatureMass.Value));
            Vector3 v = rb.linearVelocity;
            rb.linearVelocity = new Vector3(v.x * keep, v.y, v.z * keep);
            e.Speed *= keep;
        }

        /// <summary>
        /// Pushes creatures out of vehicle and building footprints. With crushed given (worker thread),
        /// creatures run over are listed for the main thread instead of killed here.
        /// </summary>
        public static void PushOutOfFootprints(Vector3[] p, float r, List<int> crushed = null, List<int> crushedBy = null)
        {
            if (!Swarm.HasBounds) return;
            bool[] flags = crushFlags;
            int count = Mathf.Min(Entries.Count, flags.Length);
            Vector3 bmin = Swarm.BoundsMin, bmax = Swarm.BoundsMax;
            for (int k = 0; k < count; k++)
            {
                TargetEntry e = Entries[k];
                if (!e.Active || e.Kind == TargetKind.Pilot) continue;
                float reach = e.Radius + r + 1f * Swarm.SizeScale;
                if (e.Pos.x + reach < bmin.x - 20f || e.Pos.x - reach > bmax.x + 20f) continue;
                if (e.Pos.z + reach < bmin.z - 20f || e.Pos.z - reach > bmax.z + 20f) continue;
                if (SpatialHash.CellsFor(reach) > 4000) continue;

                bool crushing = flags[k];
                float a = e.HalfWidth + r * ClingGap, b = e.HalfLength + r * ClingGap;
                int n = SpatialHash.Query(e.Pos, reach);
                int[] buf = SpatialHash.QueryBuffer;
                for (int q = 0; q < n; q++)
                {
                    int i = buf[q];
                    if (Swarm.State[i] != CreatureState.Moving) continue;
                    Vector3 d = p[i] - e.Pos;
                    float lx = d.x * e.Right.x + d.z * e.Right.z;
                    float lz = d.x * e.Fwd.x + d.z * e.Fwd.z;
                    float px = a - Mathf.Abs(lx), pz = b - Mathf.Abs(lz);
                    if (px <= 0f || pz <= 0f) continue;
                    if (crushing && Mathf.Abs(lx) < e.HalfWidth && Mathf.Abs(lz) < e.HalfLength)
                    {
                        if (crushed != null) { crushed.Add(i); crushedBy?.Add(k); continue; }
                        CrushSlow(k);
                        Swarm.KilledByCrush++;
                        BloomFx.GroundGoo(p[i] + Datum.originPosition, Vector3.zero, Swarm.SizeScale * 0.6f);
                        Swarm.Kill(i);
                        continue;
                    }
                    if (px < pz)
                    {
                        float s = lx >= 0f ? px : -px;
                        p[i].x += e.Right.x * s;
                        p[i].z += e.Right.z * s;
                    }
                    else
                    {
                        float s = lz >= 0f ? pz : -pz;
                        p[i].x += e.Fwd.x * s;
                        p[i].z += e.Fwd.z * s;
                    }
                }
            }
        }

        public static void CountClingers()
        {
            for (int k = 0; k < Entries.Count; k++) Entries[k].Clingers = 0;
            for (int i = 0; i < Swarm.HighWater; i++)
            {
                if (Swarm.State[i] != CreatureState.Clinging) continue;
                int t = Swarm.ClingTarget[i];
                if (t >= 0 && t < Entries.Count && Entries[t].Active) Entries[t].Clingers++;
            }
        }
    }
}
