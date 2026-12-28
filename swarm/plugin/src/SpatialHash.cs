using UnityEngine;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Uniform grid hash over creature positions (x/z only). Rebuilt every tick.
    /// </summary>
    internal static class SpatialHash
    {
        private const int TableSize = 262144;
        // Table in use: sized to the creature count at each build (clearing and scanning all
        // 262,144 entries twice a frame cost about 0.7 ms with a few thousand creatures).
        private static int size = TableSize;
        private static int mask = TableSize - 1;

        private static readonly int[] head = new int[TableSize];
        private static readonly int[] next = new int[Swarm.Capacity];
        private static readonly int[] stamp = new int[Swarm.Capacity];
        private static readonly Vector3[] delta = new Vector3[Swarm.Capacity];
        private static int stampValue;
        private static float cell = 1.8f;
        private static float invCell = 1f / 1.8f;

        public static float CellSize => cell;

        public static void Clear()
        {
            for (int i = 0; i < TableSize; i++) head[i] = -1;
        }

        private static int Hash(int ix, int iz) => ((ix * 73856093) ^ (iz * 19349663)) & mask;

        public static int CellX(float x) => Mathf.FloorToInt(x * invCell);

        public static void Build(Vector3[] points, float cellSize)
        {
            cell = Mathf.Max(0.5f, cellSize);
            invCell = 1f / cell;
            float ic = invCell;
            int hw = Swarm.HighWater;
            CreatureState[] st = Swarm.State;
            Par.For(hw, 8192, (a, b) => { for (int k = a; k < b; k++) bucketOf[k] = -1; });
            int want = 4096;
            while (want < hw * 2 && want < TableSize) want <<= 1;
            size = want; mask = want - 1;
            Par.For(size, 16384, (a, b) => { for (int k = a; k < b; k++) head[k] = -1; });
            // Lock-free push onto each cell's list, on worker threads.
            Par.For(hw, 4096, (a, b) =>
            {
                for (int i = a; i < b; i++)
                {
                    if (st[i] != CreatureState.Moving && st[i] != CreatureState.Clinging) continue;
                    int h = Hash((int)System.Math.Floor(points[i].x * ic), (int)System.Math.Floor(points[i].z * ic));
                    bucketOf[i] = h;
                    next[i] = System.Threading.Interlocked.Exchange(ref head[h], i);
                }
            });
        }

        private static readonly int[] bucketOf = new int[Swarm.Capacity];
        private static readonly int[] bucketStart = new int[TableSize + 1];
        private static readonly int[] sortedIdx = new int[Swarm.Capacity];
        private static readonly float[] sx = new float[Swarm.Capacity], sz = new float[Swarm.Capacity];
        private static readonly byte[] sClinging = new byte[Swarm.Capacity];
        private static int sortedCount;
        private static readonly int[] RingX = { 0, 1, -1, 0, 0, 1, -1, 1, -1 };
        private static readonly int[] RingZ = { 0, 0, 0, 1, -1, 1, 1, -1, -1 };

        /// <summary>
        /// Lays the creatures of the last Build out by grid cell, so the spacing passes read neighbours from
        /// consecutive memory instead of chasing a linked list across 100,000 entries (separate grew to 9.5 ms
        /// at 88k in stress80k5).
        /// </summary>
        public static void SortByCell()
        {
            int hw = Swarm.HighWater;
            int size = SpatialHash.size;
            System.Array.Clear(bucketStart, 0, size + 1);
            for (int i = 0; i < hw; i++) { int b = bucketOf[i]; if (b >= 0) bucketStart[b + 1]++; }
            for (int b = 0; b < size; b++) bucketStart[b + 1] += bucketStart[b];
            sortedCount = bucketStart[size];
            // Fill backwards from each bucket end, which leaves bucketStart[b + 1] at the start of bucket b.
            for (int i = hw - 1; i >= 0; i--)
            {
                int b = bucketOf[i];
                if (b < 0) continue;
                sortedIdx[--bucketStart[b + 1]] = i;
            }
            // bucketStart is now shifted by one: entry b+1 holds the start of b. Shift back.
            System.Array.Copy(bucketStart, 1, bucketStart, 0, size);
            bucketStart[size] = sortedCount;
        }

        /// <summary>One Jacobi pass of sphere separation on the x/z plane, split over worker threads.
        /// Only creatures taking a step this frame move; the rest still push as neighbours.</summary>
        public static void Separate(Vector3[] p, float minDist)
        {
            int n = sortedCount;
            CreatureState[] st = Swarm.State;
            float[] sdt = Swarm.StepDt;
            float minSq = minDist * minDist;
            float ic = invCell;
            // Current positions in cell order.
            Par.For(n, 8192, (a, b) =>
            {
                for (int k = a; k < b; k++)
                {
                    int i = sortedIdx[k];
                    sx[k] = p[i].x; sz[k] = p[i].z;
                    sClinging[k] = st[i] == CreatureState.Clinging ? (byte)1 : (byte)0;
                }
            });
            Par.For(n, 2048, (a, b) =>
            {
                for (int k = a; k < b; k++)
                {
                    int i = sortedIdx[k];
                    if (st[i] != CreatureState.Moving || sdt[i] <= 0f) { delta[i] = Vector3.zero; continue; }
                    float px = sx[k], pz = sz[k];
                    int cx = (int)System.Math.Floor(px * ic), cz = (int)System.Math.Floor(pz * ic);
                    float dx = 0f, dz = 0f;
                    int touching = 0;
                    // Own cell first, then the ring, at most 8 contacts read per cell and 16 in all, so a packed
                    // cell cannot make the push lean to one side.
                    int rot = i & 7; // ring start differs per creature so a crush pushes evenly
                    for (int oc = 0; oc < 9 && touching < 16; oc++)
                    {
                        {
                            int ri = oc == 0 ? 0 : 1 + ((oc - 1 + rot) & 7);
                            int hb = Hash(cx + RingX[ri], cz + RingZ[ri]);
                            int e = bucketStart[hb + 1];
                            int inCell = 0;
                            for (int q = bucketStart[hb]; q < e && inCell < 8; q++)
                            {
                                if (q == k) continue;
                                float ex = px - sx[q], ez = pz - sz[q];
                                float d2 = ex * ex + ez * ez;
                                if (d2 >= minSq) continue;
                                touching++; inCell++;
                                if (d2 < 1e-6f)
                                {
                                    // Exactly on top of each other: split on a stable axis.
                                    dx += (k < q ? 0.5f : -0.5f) * minDist;
                                    continue;
                                }
                                float d = (float)System.Math.Sqrt(d2);
                                // Clinging creatures do not move, so the mover takes the whole correction.
                                float share = sClinging[q] != 0 ? 1f : 0.5f;
                                float kk = (minDist - d) * share / d;
                                dx += ex * kk;
                                dz += ez * kk;
                            }
                        }
                    }
                    delta[i] = new Vector3(dx, 0f, dz);
                }
            });

            int hw = Swarm.HighWater;
            Par.For(hw, 4096, (a, b) =>
            {
                for (int i = a; i < b; i++)
                {
                    if (st[i] != CreatureState.Moving || bucketOf[i] < 0) continue;
                    Vector3 d = delta[i];
                    float m2 = d.x * d.x + d.z * d.z;
                    if (m2 == 0f) continue;
                    // Limit how far one pass can shove a creature, which keeps dense crowds stable.
                    if (m2 > 0.36f) d *= 0.6f / (float)System.Math.Sqrt(m2);
                    p[i].x += d.x;
                    p[i].z += d.z;
                }
            });
        }

        public static readonly int[] QueryBuffer = new int[Swarm.Capacity];

        /// <summary>Fills QueryBuffer with living creatures whose cell touches the circle. Returns the count.</summary>
        public static int Query(Vector3 center, float radius)
        {
            int x0 = Mathf.FloorToInt((center.x - radius) * invCell), x1 = Mathf.FloorToInt((center.x + radius) * invCell);
            int z0 = Mathf.FloorToInt((center.z - radius) * invCell), z1 = Mathf.FloorToInt((center.z + radius) * invCell);
            stampValue++;
            int n = 0;
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    for (int j = head[Hash(x, z)]; j >= 0; j = next[j])
                    {
                        if (stamp[j] == stampValue) continue;
                        stamp[j] = stampValue;
                        QueryBuffer[n++] = j;
                    }
                }
            }
            return n;
        }

        /// <summary>Number of grid cells a circle query would visit.</summary>
        public static long CellsFor(float radius)
        {
            long n = (long)(2f * radius * invCell) + 2;
            return n * n;
        }

        /// <summary>
        /// Segment against creature spheres (centre at body height). Marches the
        /// segment one cell at a time and checks the 3x3 block around each step.
        /// </summary>
        public static int Raycast(Vector3 start, Vector3 seg, float radius, float bodyHeight, out float bestT)
        {
            bestT = 1f;
            int best = -1;
            float len = Mathf.Sqrt(seg.x * seg.x + seg.z * seg.z);
            int steps = Mathf.Max(1, Mathf.CeilToInt(len * invCell));
            if (steps > 200) steps = 200;
            float segLenSq = seg.sqrMagnitude;
            if (segLenSq < 1e-8f) return -1;
            float r2 = radius * radius;
            stampValue++;
            int lastCx = int.MinValue, lastCz = int.MinValue;
            for (int s = 0; s <= steps; s++)
            {
                float t = (float)s / steps;
                int cx = Mathf.FloorToInt((start.x + seg.x * t) * invCell);
                int cz = Mathf.FloorToInt((start.z + seg.z * t) * invCell);
                if (cx == lastCx && cz == lastCz) continue;
                lastCx = cx; lastCz = cz;
                for (int ox = -1; ox <= 1; ox++)
                {
                    for (int oz = -1; oz <= 1; oz++)
                    {
                        for (int j = head[Hash(cx + ox, cz + oz)]; j >= 0; j = next[j])
                        {
                            if (stamp[j] == stampValue) continue;
                            stamp[j] = stampValue;
                            Vector3 c = Swarm.Pos[j];
                            c.y += bodyHeight;
                            // Closest approach of the segment to the sphere centre.
                            Vector3 w = c - start;
                            float tc = Vector3.Dot(w, seg) / segLenSq;
                            if (tc < 0f || tc > 1f) continue;
                            Vector3 closest = start + seg * tc;
                            if ((closest - c).sqrMagnitude > r2) continue;
                            if (tc < bestT)
                            {
                                bestT = tc;
                                best = j;
                            }
                        }
                    }
                }
                // Once something is hit, stop after the cell that holds it.
                if (best >= 0 && t > bestT + 2f * cell / Mathf.Max(len, 0.01f)) break;
            }
            return best;
        }
    }
}
