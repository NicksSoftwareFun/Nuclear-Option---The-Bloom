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

        public static void For(int count, int minChunk, Action<int, int> body)
        {
            if (count <= 0) return;
            int chunks = Math.Min(Workers * 3, Math.Max(1, count / Math.Max(1, minChunk)));
            if (chunks <= 1) { body(0, count); return; }
            int size = (count + chunks - 1) / chunks;
            Parallel.For(0, chunks, c =>
            {
                int a = c * size, b = Math.Min(count, a + size);
                if (a < b) body(a, b);
            });
        }
    }
}
