using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheBloom
{
    // Where Bloom land animals go. They pick the same targets as every other vehicle: the nearest objective, else the nearest enemy on the ground that their side knows of.
    // The game sends all of them there on one line, so a herd turns into a queue. Here each one keeps to a lane of its own on a wide front, wanders a little
    // and closes in at the end. When there is nothing left to hunt they roam around their hive.
    internal class March : MonoBehaviour
    {
        private const float Front = 210f, Close = 500f, Ahead = 420f;
        private static readonly AccessTools.FieldRef<GroundVehicle, bool> navigates = AccessTools.FieldRefAccess<GroundVehicle, bool>("navigateToObjectives"), commanded = AccessTools.FieldRefAccess<GroundVehicle, bool>("commandedDestination"),
            anchored = AccessTools.FieldRefAccess<GroundVehicle, bool>("anchored"), restart = AccessTools.FieldRefAccess<GroundVehicle, bool>("resetStationary");
        private static readonly AccessTools.FieldRef<GroundVehicle, GlobalPosition> destination = AccessTools.FieldRefAccess<GroundVehicle, GlobalPosition>("destination");
        private static readonly AccessTools.FieldRef<GroundVehicle, PathfindingAgent> pathfinder = AccessTools.FieldRefAccess<GroundVehicle, PathfindingAgent>("pathfinder");
        private static readonly AccessTools.FieldRef<GroundVehicle, UnitCommand> command = AccessTools.FieldRefAccess<GroundVehicle, UnitCommand>("unitCommand");

        private GroundVehicle self;
        private bool free, stock, hunting;
        private float lane, seed, nextStroll;
        private Vector3 from, goal, sent, born;

        // Places given by the swarm's hivemind (Order, found by name): an animal with an order marches there instead of to the nearest
        // objective, unless an enemy on the ground is close. Map coordinates.
        private static readonly Dictionary<Unit, Vector3> orders = new Dictionary<Unit, Vector3>();

        public static void Order(Unit u, Vector3 place)
        {
            if (u == null) return;
            if (orders.Count > 400) { var gone = new List<Unit>(); foreach (var kv in orders) if (kv.Key == null || kv.Key.disabled) gone.Add(kv.Key); foreach (var g in gone) orders.Remove(g); }
            orders[u] = place;
        }

        public static void Unorder(Unit u) { if (u != null) orders.Remove(u); }

        internal static March On(GroundVehicle v)
        {
            var m = v.GetComponent<March>();
            if (m != null) return m;
            m = v.gameObject.AddComponent<March>();
            m.self = v;
            m.free = navigates(v);
            navigates(v) = false; // from here on this script gives the directions
            m.lane = Random.Range(-1f, 1f);
            m.seed = Random.value * 100f;
            m.born = v.GlobalPosition().AsVector3();
            return m;
        }

        // all places are in the map's coordinates, because the world origin moves
        internal void Think()
        {
            if (!free || self.disabled || self.NetworkholdPosition || commanded(self) || self.NetworkHQ == null || pathfinder(self).IsOnBridge()) return;
            Vector3 at = self.GlobalPosition().AsVector3(), target;
            if (orders.TryGetValue(self, out var order) && !(self.NetworkHQ.TryGetNearestGroundEnemy(self.GlobalPosition(), out var close) && Flat(close.lastKnownPosition.AsVector3() - at).magnitude < 1500f)) target = order;
            else if (MissionPosition.TryGetClosestPosition(self, out var place)) target = place.AsVector3();
            else if (self.NetworkHQ.TryGetNearestGroundEnemy(self.GlobalPosition(), out var foe)) target = foe.lastKnownPosition.AsVector3();
            else { hunting = false; Roam(at); return; }
            if (!hunting || Flat(target - goal).magnitude > 300f) { hunting = true; stock = false; from = at; }
            goal = target;
            // a living bridge of the swarm over water on the way: drive onto it and straight over
            if (Bridges.Way(at, goal, out var enter, out var exit))
            {
                if (Flat(enter - at).magnitude < 40f) Step(exit);
                else if (Passable(at, enter)) Step(enter);
                else Send(enter, Flat(enter - at).magnitude);
                return;
            }

            Vector3 way = Flat(goal - from), side;
            float whole = way.magnitude, left = Flat(goal - at).magnitude;
            if (left < Close || whole < Close) { Send(goal, left); return; }
            way /= whole;
            side = new Vector3(way.z, 0f, -way.x);
            float next = Mathf.Max(0f, Vector3.Dot(Flat(at - from), way)) + Ahead;
            if (next > whole - 60f) { Send(goal, left); return; }
            // the front opens over the first few hundred metres and closes in front of the target
            float open = Mathf.Clamp01(next / 600f) * Mathf.Clamp01((whole - next) / 700f), drift = (Mathf.PerlinNoise(seed, next / 260f) - 0.5f) * 110f;
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = from + way * next + side * (lane * Front + drift) * open * (1f - 0.5f * i);
                if (Passable(at, p)) { Step(p); return; }
            }
            Send(goal, left); // water or a cliff in the way: the game's own path, with its roads and bridges
        }

        private void Roam(Vector3 at)
        {
            if (Time.time < nextStroll) return;
            nextStroll = Time.time + Random.Range(18f, 40f);
            Vector3 home = Home(self, born);
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = home + Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(140f, 420f);
                if (Passable(at, p)) { Step(p); return; }
            }
        }

        // the nearest living building of its side
        internal static Vector3 Home(Unit self, Vector3 otherwise)
        {
            Vector3 at = self.GlobalPosition().AsVector3();
            float near = float.MaxValue;
            foreach (var u in UnitRegistry.allUnits)
            {
                if (!(u is Building) || u.disabled || u.NetworkHQ != self.NetworkHQ || u.definition == null || !u.definition.jsonKey.StartsWith("Bloom_")) continue;
                Vector3 p = u.GlobalPosition().AsVector3();
                float d = Flat(p - at).sqrMagnitude;
                if (d < near) { near = d; otherwise = p; }
            }
            return otherwise;
        }

        // straight to a place nearby, without a look at the roads
        private void Step(Vector3 p)
        {
            stock = false;
            anchored(self) = false;
            restart(self) = true;
            var g = new GlobalPosition(p);
            destination(self) = g;
            pathfinder(self).Shortcut(g);
        }

        private void Send(Vector3 p, float left)
        {
            if (stock && Flat(p - sent).magnitude < Mathf.Max(left, 20f) * 0.2f) return;
            stock = true;
            sent = p;
            // the pathfinder ignores a place it was given before, so it is never exactly the same one
            Vector2 off = Random.insideUnitCircle.normalized * Mathf.Min(14f, 6f + left * 0.1f);
            command(self).SetDestination(new GlobalPosition(p + new Vector3(off.x, 0f, off.y)), false);
        }

        // dry ground without a cliff between two places
        private static bool Passable(Vector3 a, Vector3 b)
        {
            Vector3 shift = Datum.origin.position;
            float before = float.NaN, step = Flat(b - a).magnitude / 6f;
            for (int i = 0; i <= 6; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, i / 6f) + shift;
                p.y = shift.y + 1500f;
                if (!Ground.Find(p, out var hit) || hit.point.y < Datum.LocalSeaY + 0.5f) return false;
                if (!float.IsNaN(before) && Mathf.Abs(hit.point.y - before) > Mathf.Max(step * 0.6f, 6f)) return false;
                before = hit.point.y;
            }
            return true;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }

    // the swarm plugin's living bridges, looked up by name (the two plugins may be built apart)
    internal static class Bridges
    {
        private static System.Reflection.MethodInfo way;
        private static bool looked;

        internal static bool Way(Vector3 at, Vector3 goal, out Vector3 enter, out Vector3 exit)
        {
            enter = exit = Vector3.zero;
            if (!looked)
            {
                looked = true;
                var t = AccessTools.TypeByName("TheBloom.Swarm.LivingBridges");
                way = t != null ? AccessTools.Method(t, "WayAcross") : null;
            }
            if (way == null) return false;
            var args = new object[] { at, goal, Vector3.zero, Vector3.zero };
            if (!(bool)way.Invoke(null, args)) return false;
            enter = (Vector3)args[2];
            exit = (Vector3)args[3];
            return true;
        }
    }

    // Without a target and without an airbase the game leaves the way of a helicopter pilot empty, which sends it to the corner of the map.
    // A Bloom flyer goes with the herd to the next enemy on the ground, and circles over its hive when there is none.
    [HarmonyPatch(typeof(AIHeloCombatState), "NoTarget")]
    internal static class IdleFlyerPatch
    {
        private static readonly System.Reflection.FieldInfo destination = AccessTools.Field(typeof(AIHeloCombatState), "destination");
        private static readonly System.Collections.Generic.Dictionary<Unit, Way> known = new System.Collections.Generic.Dictionary<Unit, Way>();
        private class Way { public float next; public Vector3 place; public bool prey; }

        private static void Postfix(AIHeloCombatState __instance, Aircraft ___aircraft)
        {
            if (___aircraft == null || ___aircraft.NetworkHQ == null || !Flyer.Is(___aircraft) || Flyer.IsCarrier(___aircraft)) return;
            if (!known.TryGetValue(___aircraft, out var k))
            {
                if (known.Count > 200) known.Clear();
                known[___aircraft] = k = new Way { place = ___aircraft.GlobalPosition().AsVector3() };
            }
            if (Time.time >= k.next)
            {
                k.next = Time.time + 5f;
                k.prey = MissionPosition.TryGetClosestPosition(___aircraft, out var place);
                if (k.prey) k.place = place.AsVector3();
                else if (k.prey = ___aircraft.NetworkHQ.TryGetNearestGroundEnemy(___aircraft.GlobalPosition(), out var foe)) k.place = foe.lastKnownPosition.AsVector3();
                else k.place = March.Home(___aircraft, k.place);
            }
            Vector3 to = k.place + Vector3.up * 120f;
            if (!k.prey) to += Quaternion.Euler(0f, Time.time * 6f + ___aircraft.persistentID.Id % 12 * 30f, 0f) * Vector3.forward * 900f;
            destination.SetValue(__instance, new GlobalPosition(to));
        }
    }

    // the game looks at the way ahead of a vehicle every few seconds, on the server only
    [HarmonyPatch(typeof(GroundVehicle), "CheckObstacles")]
    internal static class MarchPatch
    {
        private static void Prefix(GroundVehicle __instance)
        {
            if (Plugin.InGame && Beast.Of(__instance) != null) March.On(__instance).Think();
        }
    }
}
