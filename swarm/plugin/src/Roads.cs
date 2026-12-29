using System.Collections.Generic;
using RoadPathfinding;
using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>A route as a polyline in global coordinates, with arc length lookup.</summary>
    internal sealed class Route
    {
        public readonly List<Vector3> Points = new List<Vector3>();
        public readonly List<bool> Bridge = new List<bool>();
        public readonly List<float> Cum = new List<float>();
        public readonly List<Road> Roads = new List<Road>();
        public float Length;

        public void Add(Vector3 p, bool bridge)
        {
            if (Points.Count > 0)
            {
                Vector3 last = Points[Points.Count - 1];
                float d = Flat(p - last);
                if (d < 0.5f) return;
                Length += d;
            }
            Points.Add(p);
            Bridge.Add(bridge);
            Cum.Add(Length);
        }

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        private int Segment(float s)
        {
            int lo = 0, hi = Cum.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (Cum[mid] <= s) lo = mid; else hi = mid;
            }
            return lo;
        }

        public Vector3 PointAt(float s, out Vector3 tangent, out bool bridge)
        {
            int n = Points.Count;
            if (n == 0) { tangent = Vector3.forward; bridge = false; return Vector3.zero; }
            if (n == 1) { tangent = Vector3.forward; bridge = Bridge[0]; return Points[0]; }
            s = Mathf.Clamp(s, 0f, Length);
            int i = Segment(s);
            if (i >= n - 1) i = n - 2;
            Vector3 a = Points[i], b = Points[i + 1];
            float segLen = Cum[i + 1] - Cum[i];
            float t = segLen > 1e-4f ? (s - Cum[i]) / segLen : 0f;
            Vector3 d = b - a; d.y = 0f;
            tangent = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            bridge = Bridge[i] && Bridge[i + 1];
            return Vector3.Lerp(a, b, t);
        }
    }

    /// <summary>
    /// Shortest paths over the map's road network. Each pack routed over a road
    /// adds RoutePenalty to that road's cost, so later packs fan out onto parallel
    /// roads instead of queueing behind the first one.
    /// </summary>
    internal static class Roads
    {
        private const float MaxRoadJoinDistance = 1500f;

        private static RoadNetwork network;
        private static readonly Dictionary<Node, int> index = new Dictionary<Node, int>();
        private static readonly List<Node> nodes = new List<Node>();
        private static readonly Dictionary<Road, int> usage = new Dictionary<Road, int>();
        private static float[] dist = new float[0];
        private static int[] prevNode = new int[0];
        private static Road[] prevRoad = new Road[0];
        private static bool[] done = new bool[0];

        public static int NodeCount => nodes.Count;

        public static void Reset()
        {
            network = null;
            index.Clear();
            nodes.Clear();
            usage.Clear();
        }

        // Bridge deck segments (global), for keeping creatures on decks where the deck collider has gaps.
        private static readonly List<Vector3> deckA = new List<Vector3>(), deckB = new List<Vector3>();
        private static RoadNetwork deckNet;

        /// <summary>Elevated roads that are not flagged as bridges (viaducts), global points.</summary>
        public static readonly List<Vector3[]> ExtraDecks = new List<Vector3[]>();

        /// <summary>Forget the cached decks (a bridge was destroyed).</summary>
        public static void ResetDecks() => deckNet = null;

        public static void AddDeck(Vector3[] line)
        {
            ExtraDecks.Add(line);
            deckNet = null;
        }

        /// <summary>Takes away a deck added with AddDeck (a living bridge lost a body).</summary>
        public static void RemoveDeck(Vector3[] line)
        {
            if (ExtraDecks.Remove(line)) deckNet = null;
        }
        private static readonly Dictionary<long, List<int>> deckCells = new Dictionary<long, List<int>>();
        private static long Cell(float x, float z) => ((long)Mathf.FloorToInt(x / 50f) << 32) ^ (uint)Mathf.FloorToInt(z / 50f);

        private static int deckCheckFrame = -1;
        private static RoadNetwork frameNet;

        /// <summary>Main thread, once a frame before worker threads use the deck lookups.</summary>
        public static void Prepare() => DeckHeight(Vector3.zero, out _);

        public static bool DeckHeight(Vector3 g, out float deckY)
        {
            deckY = 0f;
            // The level lookup is a Unity call: once a frame is enough (this runs for every creature).
            if (deckCheckFrame != Par.Frame)
            {
                LevelInfo li = LevelInfo.i;
                frameNet = li != null ? li.roadNetwork : null;
                deckCheckFrame = Par.Frame;
            }
            RoadNetwork net = frameNet;
            if (net == null || net.roads == null) return false;
            if (!ReferenceEquals(net, deckNet))
            {
                deckNet = net;
                deckA.Clear(); deckB.Clear();
                foreach (Road r in net.roads)
                {
                    if (r == null || r.points == null || !r.IsBridge() || r.length >= 100000f) continue;
                    for (int k = 0; k + 1 < r.points.Count; k++) { deckA.Add(r.points[k].AsVector3()); deckB.Add(r.points[k + 1].AsVector3()); }
                }
                foreach (Vector3[] line in ExtraDecks)
                    for (int k = 0; k + 1 < line.Length; k++) { deckA.Add(line[k]); deckB.Add(line[k + 1]); }
                deckCells.Clear();
                for (int k = 0; k < deckA.Count; k++)
                {
                    float len = Vector3.Distance(deckA[k], deckB[k]);
                    int steps = Mathf.Max(1, Mathf.CeilToInt(len / 25f));
                    for (int q = 0; q <= steps; q++)
                    {
                        Vector3 p = Vector3.Lerp(deckA[k], deckB[k], q / (float)steps);
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                long ck = Cell(p.x + dx * 50f, p.z + dz * 50f);
                                if (!deckCells.TryGetValue(ck, out List<int> l)) deckCells[ck] = l = new List<int>();
                                if (l.Count == 0 || l[l.Count - 1] != k) if (!l.Contains(k)) l.Add(k);
                            }
                    }
                }
            }
            long key = Cell(g.x, g.z);
            if (!deckCells.TryGetValue(key, out List<int> segs)) return false;
            float best = 9f * 9f;
            bool found = false;
            foreach (int k in segs)
            {
                Vector3 a = deckA[k], b = deckB[k];
                float abx = b.x - a.x, abz = b.z - a.z;
                float len2 = abx * abx + abz * abz;
                float t = len2 > 0.01f ? Mathf.Clamp01(((g.x - a.x) * abx + (g.z - a.z) * abz) / len2) : 0f;
                float px = a.x + abx * t - g.x, pz = a.z + abz * t - g.z;
                float d2 = px * px + pz * pz;
                if (d2 < best) { best = d2; deckY = Mathf.Lerp(a.y, b.y, t); found = true; }
            }
            return found;
        }

        /// <summary>
        /// If g is on a bridge deck (within 12 m of a deck centre line and within 4 m of its height),
        /// pulls it back so it is at most halfWidth from the centre line. Returns true if it moved.
        /// </summary>
        public static bool ClampToDeck(ref Vector3 g, float y, float halfWidth) => ClampToDeck(ref g, y, halfWidth, out _);

        /// <summary>As above; along is the deck's direction at that point (flat, unit length) when clamped.</summary>
        public static bool ClampToDeck(ref Vector3 g, float y, float halfWidth, out Vector3 along)
        {
            along = Vector3.zero;
            if (deckCells.Count == 0) return false; // built by Prepare / DeckHeight on the main thread
            long key = Cell(g.x, g.z);
            if (!deckCells.TryGetValue(key, out List<int> segs)) return false;
            float best = 12f * 12f;
            int bk = -1;
            float bt = 0f;
            foreach (int k in segs)
            {
                Vector3 a = deckA[k], b = deckB[k];
                float abx = b.x - a.x, abz = b.z - a.z;
                float len2 = abx * abx + abz * abz;
                float t = len2 > 0.01f ? Mathf.Clamp01(((g.x - a.x) * abx + (g.z - a.z) * abz) / len2) : 0f;
                float px = a.x + abx * t - g.x, pz = a.z + abz * t - g.z;
                float d2 = px * px + pz * pz;
                if (d2 < best) { best = d2; bk = k; bt = t; }
            }
            if (bk < 0) return false;
            Vector3 c = Vector3.Lerp(deckA[bk], deckB[bk], bt);
            if (Mathf.Abs(y - c.y) > 4f) return false; // under the bridge, not on it
            float d = Mathf.Sqrt(best);
            if (d <= halfWidth) return false;
            float f = halfWidth / d;
            Vector3 ab = deckB[bk] - deckA[bk]; ab.y = 0f;
            along = ab.sqrMagnitude > 0.01f ? ab.normalized : Vector3.zero;
            g.x = c.x + (g.x - c.x) * f;
            g.z = c.z + (g.z - c.z) * f;
            return true;
        }

        /// <summary>True when a creature at g stands on (or at the edge of) a bridge deck.</summary>
        public static bool NearDeck(Vector3 g)
        {
            if (deckCells.Count == 0) return false;
            if (!deckCells.TryGetValue(Cell(g.x, g.z), out List<int> segs)) return false;
            foreach (int k in segs)
            {
                Vector3 a = deckA[k], b = deckB[k];
                float abx = b.x - a.x, abz = b.z - a.z;
                float len2 = abx * abx + abz * abz;
                float t = len2 > 0.01f ? Mathf.Clamp01(((g.x - a.x) * abx + (g.z - a.z) * abz) / len2) : 0f;
                float px = a.x + abx * t - g.x, pz = a.z + abz * t - g.z;
                if (px * px + pz * pz < 14f * 14f && Mathf.Abs(g.y - (a.y + (b.y - a.y) * t)) < 4f) return true;
            }
            return false;
        }

        private static bool Ready()
        {
            LevelInfo li = LevelInfo.i;
            RoadNetwork net = li != null ? li.roadNetwork : null;
            if (net == null || net.nodes == null || net.nodes.Count == 0) return false;
            if (!ReferenceEquals(net, network) || nodes.Count != net.nodes.Count)
            {
                network = net;
                index.Clear();
                nodes.Clear();
                usage.Clear();
                foreach (Node n in net.nodes)
                {
                    if (n == null || index.ContainsKey(n)) continue;
                    index[n] = nodes.Count;
                    nodes.Add(n);
                }
                int c = nodes.Count;
                dist = new float[c];
                prevNode = new int[c];
                prevRoad = new Road[c];
                done = new bool[c];
            }
            return nodes.Count > 0;
        }

        public static void Use(Route r, int amount)
        {
            if (r == null) return;
            foreach (Road road in r.Roads)
            {
                usage.TryGetValue(road, out int u);
                u += amount;
                if (u <= 0) usage.Remove(road); else usage[road] = u;
            }
        }

        private static int NearestNode(Vector3 g, out float d)
        {
            d = float.MaxValue;
            int best = -1;
            for (int i = 0; i < nodes.Count; i++)
            {
                GlobalPosition p = nodes[i].position;
                float dx = p.x - g.x, dz = p.z - g.z;
                float dd = dx * dx + dz * dz;
                if (dd < d) { d = dd; best = i; }
            }
            d = Mathf.Sqrt(d);
            return best;
        }

        /// <summary>Builds a road route from start to goal, or a straight one if roads do not help.</summary>
        public static Route Build(Vector3 start, Vector3 goal)
        {
            var route = new Route();
            float direct = Vector3.Distance(new Vector3(start.x, 0f, start.z), new Vector3(goal.x, 0f, goal.z));
            if (direct < 350f || !Ready())
            {
                bool deck = DeckHeight(start, out _) && DeckHeight(goal, out _);
                route.Add(start, deck);
                route.Add(goal, deck);
                return route;
            }

            int a = NearestNode(start, out float da);
            int b = NearestNode(goal, out float db);
            if (a < 0 || b < 0 || a == b || da > MaxRoadJoinDistance || db > MaxRoadJoinDistance || da + db > direct)
            {
                bool deck = DeckHeight(start, out _) && DeckHeight(goal, out _);
                route.Add(start, deck);
                route.Add(goal, deck);
                return route;
            }

            if (!Dijkstra(a, b))
            {
                bool deck = DeckHeight(start, out _) && DeckHeight(goal, out _);
                route.Add(start, deck);
                route.Add(goal, deck);
                return route;
            }

            // Walk back from the goal node, then emit road points start to goal.
            var chain = new List<int>();
            var chainRoads = new List<Road>();
            for (int n = b; n != a; n = prevNode[n])
            {
                chain.Add(n);
                chainRoads.Add(prevRoad[n]);
                if (chain.Count > nodes.Count) break;
            }
            chain.Reverse();
            chainRoads.Reverse();

            route.Add(start, false);
            int from = a;
            for (int k = 0; k < chain.Count; k++)
            {
                Road road = chainRoads[k];
                if (road == null || road.points == null || road.points.Count == 0) { from = chain[k]; continue; }
                bool bridge = road.IsBridge();
                Vector3 fromPos = nodes[from].position.AsVector3();
                Vector3 first = road.points[0].AsVector3();
                Vector3 last = road.points[road.points.Count - 1].AsVector3();
                bool forward = (first - fromPos).sqrMagnitude <= (last - fromPos).sqrMagnitude;
                int cnt = road.points.Count;
                for (int q = 0; q < cnt; q++)
                {
                    Vector3 p = road.points[forward ? q : cnt - 1 - q].AsVector3();
                    route.Add(p, bridge);
                }
                route.Roads.Add(road);
                from = chain[k];
            }
            route.Add(goal, false);
            return Trim(route, start, goal);
        }

        /// <summary>
        /// Joins the road at the point nearest the pack and leaves it at the point nearest the goal. Before this a
        /// route ran back to the junction behind a pack already on the road, along the whole road segment past it
        /// again, and the pack turned round every time it was re-planned (Nick 12-28 22:31: packs kept turning back).
        /// </summary>
        private static Route Trim(Route r, Vector3 start, Vector3 goal)
        {
            int n = r.Points.Count;
            if (n < 4) return r;
            int a = 1, b = n - 2;
            float best = float.MaxValue;
            for (int k = 1; k < n - 1 && r.Cum[k] < 5000f; k++)
            {
                Vector3 v = r.Points[k] - start; float d = v.x * v.x + v.z * v.z;
                if (d < best) { best = d; a = k; }
            }
            best = float.MaxValue;
            for (int k = n - 2; k >= a && r.Length - r.Cum[k] < 5000f; k--)
            {
                Vector3 v = r.Points[k] - goal; float d = v.x * v.x + v.z * v.z;
                if (d < best) { best = d; b = k; }
            }
            if (a == 1 && b == n - 2) return r;
            var t = new Route();
            t.Add(start, false);
            for (int k = a; k <= b; k++) t.Add(r.Points[k], r.Bridge[k]);
            t.Add(goal, false);
            t.Roads.AddRange(r.Roads);
            return t;
        }

        private static bool Dijkstra(int src, int dst)
        {
            int c = nodes.Count;
            for (int i = 0; i < c; i++)
            {
                dist[i] = float.MaxValue;
                prevNode[i] = -1;
                prevRoad[i] = null;
                done[i] = false;
            }
            float penalty = Settings.RoutePenalty.Value;
            var heap = new MinHeap(256);
            dist[src] = 0f;
            heap.Push(src, 0f);
            while (heap.Count > 0)
            {
                heap.Pop(out int u, out float du);
                if (done[u]) continue;
                done[u] = true;
                if (u == dst) return true;
                foreach (var kv in nodes[u].connectionsLookup)
                {
                    Road road = kv.Key;
                    Node vn = kv.Value;
                    if (road == null || vn == null || !index.TryGetValue(vn, out int v) || done[v]) continue;
                    // A destroyed bridge already carries a huge length.
                    if (road.length >= 1e5f) continue;
                    usage.TryGetValue(road, out int used);
                    float w = Mathf.Max(1f, road.length) * (1f + penalty * used);
                    float nd = du + w;
                    if (nd < dist[v])
                    {
                        dist[v] = nd;
                        prevNode[v] = u;
                        prevRoad[v] = road;
                        heap.Push(v, nd);
                    }
                }
            }
            return false;
        }

        private sealed class MinHeap
        {
            private int[] items;
            private float[] keys;
            public int Count;

            public MinHeap(int cap)
            {
                items = new int[cap];
                keys = new float[cap];
            }

            public void Push(int item, float key)
            {
                if (Count == items.Length)
                {
                    System.Array.Resize(ref items, Count * 2);
                    System.Array.Resize(ref keys, Count * 2);
                }
                int i = Count++;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (keys[p] <= key) break;
                    items[i] = items[p]; keys[i] = keys[p];
                    i = p;
                }
                items[i] = item; keys[i] = key;
            }

            public void Pop(out int item, out float key)
            {
                item = items[0]; key = keys[0];
                int lastItem = items[--Count];
                float lastKey = keys[Count];
                int i = 0;
                while (true)
                {
                    int l = 2 * i + 1;
                    if (l >= Count) break;
                    int r = l + 1;
                    int m = (r < Count && keys[r] < keys[l]) ? r : l;
                    if (keys[m] >= lastKey) break;
                    items[i] = items[m]; keys[i] = keys[m];
                    i = m;
                }
                if (Count > 0) { items[i] = lastItem; keys[i] = lastKey; }
            }
        }
    }
}
