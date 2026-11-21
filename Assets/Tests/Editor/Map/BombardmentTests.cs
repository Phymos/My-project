using HordeSimulator.ECS;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>City bombardments (İş 4c): targeting and human-like timing.</summary>
    public class BombardmentTests
    {
        private const int W = 120, H = 120;

        private static NativeArray<int> Density() => new NativeArray<int>(W * H, Allocator.Temp);

        private static void Crowd(NativeArray<int> d, int cx, int cz, int half, int perCell)
        {
            for (int z = cz - half; z <= cz + half; z++)
            for (int x = cx - half; x <= cx + half; x++)
                d[z * W + x] += perCell;
        }

        private static WallSegment Seg(SegmentKind kind, int2 min, int2 max, int attackers)
        {
            return new WallSegment { Kind = kind, Min = min, Max = max, Health = 100, MaxHealth = 100, AttackersNow = attackers };
        }

        private static DefenseAbilityType Run(NativeArray<int> d, WallSegment[] segs, int3 charges,
            out NativeList<PendingStrike> strikes)
        {
            var s = new NativeArray<WallSegment>(segs, Allocator.Temp);
            var z = new NativeArray<DamageZone>(0, Allocator.Temp);
            strikes = new NativeList<PendingStrike>(8, Allocator.Temp);
            return Bombardment.Decide(d, W, H, s, z, charges, strikes);
        }

        [Test]
        public void Bomb_HitsTheDensestClump_NotTheFirstUnits()
        {
            var d = Density();
            Crowd(d, 20, 20, 1, 2);    // a few scouts (18)
            Crowd(d, 80, 70, 2, 3);    // the clump (75)
            var type = Run(d, new WallSegment[0], new int3(2, 0, 0), out var strikes);
            Assert.AreEqual(DefenseAbilityType.AirBomb, type);
            Assert.AreEqual(1, strikes.Length);
            Assert.Less(math.distance(strikes[0].Center, new float2(80.5f, 70.5f)), 3f);
            Assert.Greater(strikes[0].Delay, 1f, "telegraphed: the ring shows before the hit");
        }

        [Test]
        public void Bomb_IsNotWastedOnAFewUnits()
        {
            var d = Density();
            Crowd(d, 50, 50, 1, 3); // 27 units
            Assert.AreEqual(DefenseAbilityType.None, Run(d, new WallSegment[0], new int3(2, 0, 0), out _));
        }

        [Test]
        public void LastCharge_IsSaved_UntilAShelterIsHit()
        {
            var d = Density();
            Crowd(d, 50, 50, 2, 2); // 50 units: enough normally, not for the last bomb
            Assert.AreEqual(DefenseAbilityType.AirBomb, Run(d, new WallSegment[0], new int3(2, 0, 0), out _));
            Assert.AreEqual(DefenseAbilityType.None, Run(d, new WallSegment[0], new int3(1, 0, 0), out _));

            var shelter = Seg(SegmentKind.SafeZone, new int2(60, 60), new int2(66, 66), 5);
            Assert.AreEqual(DefenseAbilityType.AirBomb, Run(d, new[] { shelter }, new int3(1, 0, 0), out _),
                "civilians in danger: the commander spends its last bomb");
        }

        [Test]
        public void Artillery_IsForTheMainMass_AndIsABarrage()
        {
            var d = Density();
            Crowd(d, 60, 60, 6, 2); // 338 units spread out
            var type = Run(d, new WallSegment[0], new int3(1, 0, 1), out var strikes);
            Assert.AreEqual(DefenseAbilityType.Artillery, type);
            Assert.AreEqual(Bombardment.ArtilleryShells, strikes.Length);
            for (int k = 1; k < strikes.Length; k++)
                Assert.Greater(strikes[k].Delay, strikes[k - 1].Delay, "shells land one after another");
            foreach (var s in strikes)
                Assert.Less(math.distance(s.Center, new float2(60.5f, 60.5f)), Bombardment.ArtillerySpread);
        }

        [Test]
        public void Fire_BurnsTheCrowdStuckAtABarricade()
        {
            var d = Density();
            Crowd(d, 40, 34, 1, 3); // 27 units pressing the barricade from the south
            var barricade = Seg(SegmentKind.Barricade, new int2(39, 36), new int2(41, 37), 12);
            var type = Run(d, new[] { barricade }, new int3(0, 1, 0), out var strikes);
            Assert.AreEqual(DefenseAbilityType.FireBomb, type);
            Assert.Less(math.distance(strikes[0].Center, new float2(40.5f, 34.5f)), 3f);

            barricade.AttackersNow = 2;
            Assert.AreEqual(DefenseAbilityType.None, Run(d, new[] { barricade }, new int3(0, 1, 0), out _),
                "two units poking a barricade are not worth a fire bombardment");
        }

        [Test]
        public void CityRounds_GetBombardments_CastleDoesNot()
        {
            using var world = new Unity.Entities.World("charges");
            var e = world.EntityManager.CreateEntity();
            var buf = world.EntityManager.AddBuffer<DefenseCharge>(e);
            CastleLayout.FillDefenseCharges(1, buf, city: true);
            Assert.AreEqual(1, Charges(buf, DefenseAbilityType.AirBomb));
            Assert.AreEqual(0, Charges(buf, DefenseAbilityType.Artillery));
            Assert.AreEqual(0, Charges(buf, DefenseAbilityType.Catapult));

            CastleLayout.FillDefenseCharges(6, buf, city: true);
            Assert.AreEqual(3, Charges(buf, DefenseAbilityType.AirBomb));
            Assert.AreEqual(2, Charges(buf, DefenseAbilityType.FireBomb));
            Assert.AreEqual(2, Charges(buf, DefenseAbilityType.Artillery));

            CastleLayout.FillDefenseCharges(6, buf);
            Assert.AreEqual(0, Charges(buf, DefenseAbilityType.AirBomb));
        }

        private static int Charges(Unity.Entities.DynamicBuffer<DefenseCharge> buf, DefenseAbilityType t)
        {
            foreach (var c in buf) if (c.Type == t) return c.Charges;
            return 0;
        }
    }
}
