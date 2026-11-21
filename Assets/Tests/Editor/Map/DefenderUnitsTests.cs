using HordeSimulator.ECS;
using HordeSimulator.Map;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace HordeSimulator.Tests
{
    /// <summary>Mobile defender units (İş 4d): where they may stand and when the commander calls them.</summary>
    public class DefenderUnitsTests
    {
        private const int W = 100, H = 100;
        private World _world;
        private Entity _holder;

        private DynamicBuffer<DefenderElement> Units => _world.EntityManager.GetBuffer<DefenderElement>(_holder);

        [SetUp]
        public void SetUp()
        {
            _world = new World("defenders");
            _holder = _world.EntityManager.CreateEntity();
            _world.EntityManager.AddBuffer<DefenderElement>(_holder);
            _world.EntityManager.AddBuffer<DefenseCharge>(_holder);
        }

        [TearDown]
        public void TearDown() => _world.Dispose();

        /// <summary>Roads everywhere, a river at z 60..69, a building block at x 20..29 z 20..29.</summary>
        private static NativeArray<byte> Terrain()
        {
            var t = new NativeArray<byte>(W * H, Allocator.Temp);
            for (int z = 0; z < H; z++)
            for (int x = 0; x < W; x++)
            {
                var c = CellType.Road;
                if (z >= 60 && z < 70) c = CellType.Water;
                else if (x >= 20 && x < 30 && z >= 20 && z < 30) c = CellType.Building;
                t[z * W + x] = (byte)c;
            }
            return t;
        }

        private static NativeArray<int> NoSegments()
        {
            var a = new NativeArray<int>(W * H, Allocator.Temp);
            for (int i = 0; i < a.Length; i++) a[i] = -1;
            return a;
        }

        private static void Crowd(NativeArray<int> d, int cx, int cz, int half, int perCell)
        {
            for (int z = cz - half; z <= cz + half; z++)
            for (int x = cx - half; x <= cx + half; x++)
                d[z * W + x] += perCell;
        }

        [Test]
        public void Paratroopers_LandOnStreets_NotOnRoofsOrWater()
        {
            var t = Terrain();
            int n = DefenderUnits.Spawn(DefenderKind.Soldier, new float2(25, 25), 100, 12f, 10f, true, t, NoSegments(), W, H, Units);
            Assert.Greater(n, 80);
            foreach (var u in Units)
            {
                var c = (int2)math.floor(u.Position);
                var cell = (CellType)t[c.y * W + c.x];
                Assert.AreEqual(CellType.Road, cell);
                Assert.AreEqual(1, u.Drop);
            }
        }

        [Test]
        public void Boats_StayOnWater_HelicoptersGoAnywhere()
        {
            var t = Terrain();
            DefenderUnits.Spawn(DefenderKind.Boat, new float2(50, 58), 2, 3f, 0f, false, t, NoSegments(), W, H, Units);
            Assert.AreEqual(2, Units.Length);
            foreach (var u in Units)
                Assert.AreEqual((byte)CellType.Water, t[(int)u.Position.y * W + (int)u.Position.x]);
            Assert.IsFalse(DefenderUnits.CanStand(DefenderKind.Boat, t, NoSegments(), W, H, new int2(50, 50)));
            Assert.IsTrue(DefenderUnits.CanStand(DefenderKind.Helicopter, t, NoSegments(), W, H, new int2(25, 25)));
            Assert.IsFalse(DefenderUnits.CanStand(DefenderKind.Soldier, t, NoSegments(), W, H, new int2(25, 25)));
        }

        [Test]
        public void ShelterUnderAttack_ArmsItsCivilians()
        {
            var d = new NativeArray<int>(W * H, Allocator.Temp);
            Crowd(d, 40, 40, 2, 2);
            var shelter = new WallSegment
            {
                Kind = SegmentKind.SafeZone, Min = new int2(42, 42), Max = new int2(48, 48),
                Health = 100, MaxHealth = 100, AttackersNow = 6, Occupants = 30
            };
            var segs = new NativeArray<WallSegment>(new[] { shelter }, Allocator.Temp);
            var strikes = new NativeList<PendingStrike>(2, Allocator.Temp);
            var type = DefenderUnits.Decide(d, W, H, Terrain(), segs, new int4(1, 1, 0, 0), strikes);
            Assert.AreEqual(DefenseAbilityType.ArmedPolice, type);

            int n = DefenderUnits.Execute(strikes[0], segs, Terrain(), NoSegments(), W, H, Units);
            Assert.AreEqual(10, n, "a third of the 30 sheltered civilians take up arms");
            Assert.AreEqual(DefenderKind.Police, Units[0].Kind);
            Assert.Greater(Units[0].Leash, 0f);
        }

        [Test]
        public void Paratroopers_DropBetweenTheBreachAndTheShelter()
        {
            var d = new NativeArray<int>(W * H, Allocator.Temp);
            Crowd(d, 80, 40, 3, 2); // 98 units pouring through the breach
            var shelter = new WallSegment { Kind = SegmentKind.SafeZone, Min = new int2(40, 38), Max = new int2(44, 42), Health = 100, MaxHealth = 100 };
            var breach = new WallSegment { Kind = SegmentKind.Barricade, Min = new int2(79, 39), Max = new int2(81, 41), Destroyed = 1, MaxHealth = 100 };
            var segs = new NativeArray<WallSegment>(new[] { shelter, breach }, Allocator.Temp);
            var strikes = new NativeList<PendingStrike>(2, Allocator.Temp);
            var type = DefenderUnits.Decide(d, W, H, Terrain(), segs, new int4(1, 1, 0, 0), strikes);
            Assert.AreEqual(DefenseAbilityType.Paratroopers, type, "no shelter is hit yet: no police, troops for the breach");
            float x = strikes[0].Center.x;
            Assert.Greater(x, 43f);
            Assert.Less(x, 80f, "between the breach and the civilians");
        }

        [Test]
        public void Helicopters_ForTheMass_Boats_ForTheShore()
        {
            var t = Terrain();
            var d = new NativeArray<int>(W * H, Allocator.Temp);
            Crowd(d, 50, 54, 4, 3); // 243 units walking along the river bank
            var segs = new NativeArray<WallSegment>(0, Allocator.Temp);
            var strikes = new NativeList<PendingStrike>(2, Allocator.Temp);
            Assert.AreEqual(DefenseAbilityType.Helicopters, DefenderUnits.Decide(d, W, H, t, segs, new int4(0, 0, 1, 1), strikes));

            strikes.Clear();
            Assert.AreEqual(DefenseAbilityType.Gunboats, DefenderUnits.Decide(d, W, H, t, segs, new int4(0, 0, 0, 1), strikes));
            var w = (int2)math.floor(strikes[0].Center);
            Assert.AreEqual((byte)CellType.Water, t[w.y * W + w.x]);

            strikes.Clear();
            var far = new NativeArray<int>(W * H, Allocator.Temp);
            Crowd(far, 50, 20, 4, 2);
            Assert.AreEqual(DefenseAbilityType.None, DefenderUnits.Decide(far, W, H, t, segs, new int4(0, 0, 0, 1), strikes),
                "no boats for a crowd far from the water");
        }

        [Test]
        public void CityCharges_UnitsUnlockByRound_BoatsOnlyWithWater()
        {
            var buf = _world.EntityManager.GetBuffer<DefenseCharge>(_holder);
            CastleLayout.FillDefenseCharges(1, buf, city: true, water: true);
            Assert.AreEqual(0, Charges(buf, DefenseAbilityType.Paratroopers));
            CastleLayout.FillDefenseCharges(5, buf, city: true, water: false, armyRound: 4);
            Assert.AreEqual(2, Charges(buf, DefenseAbilityType.Paratroopers));
            Assert.AreEqual(2, Charges(buf, DefenseAbilityType.Helicopters));
            Assert.AreEqual(1, Charges(buf, DefenseAbilityType.ArmedPolice));
            Assert.AreEqual(0, Charges(buf, DefenseAbilityType.Gunboats));
            CastleLayout.FillDefenseCharges(4, buf, city: true, water: true, armyRound: 4);
            Assert.AreEqual(2, Charges(buf, DefenseAbilityType.Gunboats));
            Assert.AreEqual(1, Charges(buf, DefenseAbilityType.Helicopters));
        }

        private static int Charges(DynamicBuffer<DefenseCharge> buf, DefenseAbilityType t)
        {
            foreach (var c in buf) if (c.Type == t) return c.Charges;
            return 0;
        }
    }
}
