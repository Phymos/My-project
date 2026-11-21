using HordeSimulator.Map;
using HordeSimulator.Presentation;
using NUnit.Framework;

namespace HordeSimulator.Tests
{
    /// <summary>Crisp ground masks: the 0.5 contour sits on the real edge and thin roads survive.</summary>
    public class TerrainSdfTests
    {
        private const int N = 32;

        private static byte[] Strip(int x0, int x1, CellType type)
        {
            var t = new byte[N * N];
            for (int z = 0; z < N; z++)
            for (int x = x0; x < x1; x++)
                t[z * N + x] = (byte)type;
            return t;
        }

        [Test]
        public void RoadStrip_InsideAboveHalf_OutsideBelow()
        {
            var m = TerrainSdf.Build(Strip(10, 18, CellType.Road), N);
            int row = 16 * N;
            Assert.Greater(m[row + 14].b, 200, "middle of the road");
            Assert.Greater(m[row + 10].b, 127, "first road pixel");
            Assert.Less(m[row + 9].b, 128, "first pixel next to the road");
            Assert.Less(m[row + 4].b, 30, "far from the road");
            Assert.AreEqual(0, m[row + 14].g, "no water anywhere");
        }

        [Test]
        public void TwoPixelPath_IsNotBlurredAway()
        {
            var m = TerrainSdf.Build(Strip(15, 17, CellType.Bridge), N);
            int row = 16 * N;
            Assert.Greater(m[row + 15].a, 127);
            Assert.Greater(m[row + 16].a, 127);
        }

        [Test]
        public void Buildings_StandOnPlainGround()
        {
            var m = TerrainSdf.Build(Strip(0, N, CellType.Building), N);
            Assert.Less(m[5 * N + 5].r, 128);
            Assert.Less(m[5 * N + 5].g, 128);
            Assert.Less(m[5 * N + 5].b, 128);
            Assert.Less(m[5 * N + 5].a, 128);
        }
    }
}
