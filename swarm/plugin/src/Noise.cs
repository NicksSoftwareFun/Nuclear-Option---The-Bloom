namespace TheBloom.Swarm
{
    /// <summary>Smooth value noise in 0..1, plain C#: Mathf.PerlinNoise is a Unity call, too slow for
    /// tens of thousands of creep cells a second.</summary>
    internal static class Noise
    {
        private static float H(int x, int z)
        {
            uint h = (uint)x * 374761393u + (uint)z * 668265263u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
        }

        public static float At(float x, float z)
        {
            int x0 = (int)System.Math.Floor(x), z0 = (int)System.Math.Floor(z);
            float tx = x - x0, tz = z - z0;
            tx = tx * tx * (3f - 2f * tx); tz = tz * tz * (3f - 2f * tz);
            float a = H(x0, z0), b = H(x0 + 1, z0), c = H(x0, z0 + 1), d = H(x0 + 1, z0 + 1);
            return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * tz;
        }
    }
}
