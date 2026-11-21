using HordeSimulator.Map;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Ground masks as signed distance fields: one channel per layer (R green, G water, B road, A bridge),
    /// 0.5 on the layer's edge, above inside, below outside, ±<see cref="Range"/> pixels encoded.
    /// Sampled bilinearly and cut at 0.5 by the CityGround shader, the edges stay sharp and smooth at
    /// any zoom instead of a blurred staircase (the same trick as distance-field fonts).
    /// </summary>
    public static class TerrainSdf
    {
        /// <summary>Pixels of distance encoded on each side of an edge.</summary>
        public const float Range = 4f;

        /// <summary>Channel of a cell type, -1 = plain ground (buildings stand on ground).</summary>
        public static int Layer(CellType t) => t switch
        {
            CellType.Green => 0,
            CellType.Water => 1,
            CellType.Road => 2,
            CellType.Bridge => 3,
            _ => -1
        };

        /// <summary><paramref name="types"/>: n·n CellType bytes, row-major (z * n + x). Burst: ~0.1 s for a 1280² city.</summary>
        public static Color32[] Build(byte[] types, int n)
        {
            var input = new NativeArray<byte>(types, Allocator.TempJob);
            var output = new NativeArray<Color32>(n * n, Allocator.TempJob);
            new SdfJob { Types = input, Result = output, N = n }.Run();
            var result = output.ToArray();
            input.Dispose();
            output.Dispose();
            return result;
        }

        [BurstCompile(DisableSafetyChecks = true)] // plain array walks, all indices in range
        private struct SdfJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Types;
            public NativeArray<Color32> Result;
            public int N;

            public void Execute()
            {
                int n = N, count = n * n;
                var inside = new NativeArray<bool>(count, Allocator.Temp);
                var toInside = new NativeArray<float>(count, Allocator.Temp);
                var toOutside = new NativeArray<float>(count, Allocator.Temp);
                var s = new NativeArray<float>(count, Allocator.Temp);
                var tmp = new NativeArray<float>(count, Allocator.Temp);
                for (int layer = 0; layer < 4; layer++)
                {
                    bool any = false;
                    for (int i = 0; i < count; i++)
                    {
                        inside[i] = Layer((CellType)Types[i]) == layer;
                        any |= inside[i];
                    }
                    if (!any)
                    {
                        for (int i = 0; i < count; i++) { var c = Result[i]; Set(ref c, layer, 0); Result[i] = c; }
                        continue;
                    }
                    Distance(inside, true, n, toInside);
                    Distance(inside, false, n, toOutside);
                    // pixel centres: the edge lies half a pixel from the last inside pixel
                    for (int i = 0; i < count; i++)
                        s[i] = inside[i] ? toOutside[i] - 0.5f : 0.5f - toInside[i];
                    Blur(s, tmp, n); // rounds the staircase into smooth lines
                    for (int i = 0; i < count; i++)
                    {
                        float v = math.saturate(0.5f + s[i] / (2f * Range));
                        var c = Result[i];
                        Set(ref c, layer, (byte)math.round(v * 255f));
                        Result[i] = c;
                    }
                }
            }
        }

        private static void Set(ref Color32 c, int layer, byte v)
        {
            switch (layer)
            {
                case 0: c.r = v; break;
                case 1: c.g = v; break;
                case 2: c.b = v; break;
                default: c.a = v; break;
            }
        }

        /// <summary>Chamfer distance (1, √2) from every pixel to the nearest pixel whose mask equals <paramref name="target"/>; capped.</summary>
        private static void Distance(NativeArray<bool> mask, bool target, int n, NativeArray<float> d)
        {
            const float Diag = 1.41421356f;
            float cap = Range * 2f + 2f;
            for (int i = 0; i < d.Length; i++) d[i] = mask[i] == target ? 0f : cap;
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                float v = d[i];
                if (v == 0f) continue;
                if (x > 0) v = math.min(v, d[i - 1] + 1f);
                if (z > 0)
                {
                    v = math.min(v, d[i - n] + 1f);
                    if (x > 0) v = math.min(v, d[i - n - 1] + Diag);
                    if (x < n - 1) v = math.min(v, d[i - n + 1] + Diag);
                }
                d[i] = v;
            }
            for (int z = n - 1; z >= 0; z--)
            for (int x = n - 1; x >= 0; x--)
            {
                int i = z * n + x;
                float v = d[i];
                if (v == 0f) continue;
                if (x < n - 1) v = math.min(v, d[i + 1] + 1f);
                if (z < n - 1)
                {
                    v = math.min(v, d[i + n] + 1f);
                    if (x < n - 1) v = math.min(v, d[i + n + 1] + Diag);
                    if (x > 0) v = math.min(v, d[i + n - 1] + Diag);
                }
                d[i] = v;
            }
        }

        /// <summary>3×3 box blur (separable, clamped at the border), in place.</summary>
        private static void Blur(NativeArray<float> s, NativeArray<float> tmp, int n)
        {
            for (int z = 0; z < n; z++)
            {
                int row = z * n;
                for (int x = 0; x < n; x++)
                {
                    float a = s[row + math.max(0, x - 1)], b = s[row + x], c = s[row + math.min(n - 1, x + 1)];
                    tmp[row + x] = (a + b + c) * (1f / 3f);
                }
            }
            for (int z = 0; z < n; z++)
            {
                int up = math.max(0, z - 1) * n, mid = z * n, down = math.min(n - 1, z + 1) * n;
                for (int x = 0; x < n; x++)
                    s[mid + x] = (tmp[up + x] + tmp[mid + x] + tmp[down + x]) * (1f / 3f);
            }
        }
    }
}
