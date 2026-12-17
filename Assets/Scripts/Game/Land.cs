using UnityEngine;

namespace Sloboda.Game
{
    /// <summary>The shape of the land expanded to 8200x8200m for Supiy floodplain and settlements.</summary>
    public static class Land
    {
        public const float Size = 8200f, HalfSize = Size * 0.5f; // 4100m
        public const float MinX = -HalfSize, MinZ = -HalfSize, Base = -6f, Range = 60f;
        public const float RiverZ = 46f, WaterY = -.45f;
        private static readonly Vector3 LegacySpawn = new(0f, .2f, -16f);

        public static Vector3 Spawn
        {
            get
            {
                Vector3 p = UsivkaWorld.ToNew(LegacySpawn);
                p.y = UsivkaWorld.GroundY(p.x, p.z) + LegacySpawn.y;
                return p;
            }
        }

        public static readonly Vector3 Camp = UsivkaWorld.ToNew(new Vector3(265f, 0f, -272f));

        /// <summary>Walkable area expanded to 8200x8200m (X: -4100..4100, Z: -4100..4100).</summary>
        public static readonly Rect Bounds = Rect.MinMaxRect(-HalfSize, -HalfSize, HalfSize, HalfSize);

        public static readonly Vector2[][] Paths =
        {
            P(0, -30, 0, 38), P(0, -2, 32, 1.5f), P(0, -13, 18, -13.5f, 36, -23), P(0, 2, -16.5f, 1.8f, -16.8f, -8.5f, -36, -9.5f, -36, -14), P(0, 10, 212, 10), P(-18, -20, -16, -18, 0, -18),
            P(-14, -37, -3, -32, 0, -28), P(26, 28.5f, 18, 28, 14, 10), P(-26, 32.5f, -14, 27, 0, 26), P(56, -19, 46, -6, 46, 10), P(136, -18, 136, 10),
            P(212, 10, 228, -60, 238, -150, 262, -262), P(-33, -9.5f, -33.3f, 9.2f, -80, 9.2f),
        };
        static Vector2[] P(params float[] c)
        {
            var r = new Vector2[c.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = new Vector2(c[i * 2], c[i * 2 + 1]);
            return r;
        }

        static float Noise(float x, float z, float f, float o = 0) => Mathf.PerlinNoise(x * f + 300 + o, z * f + 700 + o);
        static float Smooth(float a, float b, float v) { float t = Mathf.Clamp01((v - a) / (b - a)); return t * t * (3 - 2 * t); }

        public static float PathDistance(float x, float z)
        {
            var p = new Vector2(x, z);
            float best = 999;
            foreach (var line in Paths)
                for (int i = 1; i < line.Length; i++)
                {
                    Vector2 a = line[i - 1], ab = line[i] - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                    best = Mathf.Min(best, (p - a - ab * t).magnitude);
                }
            return best;
        }

        public static float Height(float x, float z) => UsivkaWorld.GroundY(x, z);

        internal static float LegacyHeight(float x, float z)
        {
            float wild = Smooth(105, 135, x) * (1 - Smooth(22, 36, z));
            float h = wild * (Noise(x, z, .022f) * 4.5f - 1.2f + Noise(x, z, .08f, 50) * .8f);
            foreach (var (hx, hz, r, top) in new[] { (158f, -78f, 15f, 4f), (215f, -148f, 19f, 5.5f), (182f, -225f, 16f, 4f) })
                h += top * Mathf.Exp(-((x - hx) * (x - hx) + (z - hz) * (z - hz)) / (r * r));
            h *= Smooth(2.5f, 10, PathDistance(x, z)) * .85f + .15f * wild;
            h *= Smooth(9, 18, Vector2.Distance(new(x, z), new(136, -24)));
            h *= Smooth(12, 24, Vector2.Distance(new(x, z), new(Camp.x, Camp.z)));
            // rim of hills around the playable land
            float edge = Mathf.Max(Bounds.xMin - x, x - Bounds.xMax, Bounds.yMin - z, z - Bounds.yMax);
            // ...but the river still flows out between them
            float d = Mathf.Abs(z + Mathf.Sin(x * .03f) * .8f - RiverZ);
            h += Smooth(-4, 90, edge) * (8 + Noise(x, z, .016f, 9) * 30) * Smooth(9, 45, d);
            h += Smooth(60, 150, z) * (3 + Noise(x, z, .018f, 90) * 22);
            // river bed
            h -= (1 - Smooth(4.5f, 10.5f, d)) * 2.4f;
            return h;
        }
    }
}