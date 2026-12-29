using System;
using System.Threading.Tasks;

namespace TheBloom.Swarm
{
    /// <summary>
    /// Splits a loop over creatures into chunks run on worker threads. Bodies must only touch
    /// per-creature data and plain managed state; no Unity API calls (those only work on the main thread).
    /// </summary>
    internal static class Par
    {
        public static readonly int Workers = Math.Max(1, Math.Min(Environment.ProcessorCount - 1, 12));
        /// <summary>Frame counter kept by the plugin, safe to read from worker threads.</summary>
        public static int Frame;

        /// <summary>cfg Performance/WorkerThreads: how many threads one loop may use (0 = all).</summary>
        public static ParallelOptions Options = new ParallelOptions();
        /// <summary>cfg Performance/WorkersYield: loops run below normal priority so the game's own jobs go first.</summary>
        public static bool LowPriority;
        /// <summary>Managed id of Unity's main thread (never lowered).</summary>
        public static int MainThread = -1;
        public static void SetThreads(int n) { Options = new ParallelOptions { MaxDegreeOfParallelism = n > 0 ? n : -1 }; }

        public static void For(int count, int minChunk, Action<int, int> body)
        {
            if (count <= 0) return;
            int chunks = Math.Min(Workers * 3, Math.Max(1, count / Math.Max(1, minChunk)));
            if (chunks <= 1) { body(0, count); return; }
            int size = (count + chunks - 1) / chunks;
            bool low = LowPriority;
            Parallel.For(0, chunks, Options, c =>
            {
                int a = c * size, b = Math.Min(count, a + size);
                if (a >= b) return;
                if (!low) { body(a, b); return; }
                // Pool threads are shared with the game and other mods, so the priority is put back after each chunk.
                System.Threading.Thread th = System.Threading.Thread.CurrentThread;
                System.Threading.ThreadPriority was = th.Priority;
                bool changed = false;
                if (was != System.Threading.ThreadPriority.BelowNormal && th.ManagedThreadId != MainThread)
                {
                    try { th.Priority = System.Threading.ThreadPriority.BelowNormal; changed = true; } catch { }
                }
                try { body(a, b); }
                finally { if (changed) { try { th.Priority = was; } catch { } } }
            });
        }
    }
}
