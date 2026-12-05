using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Getting onto the walls as an attacker: boarding a siege tower (foot wait behind it; once its bridge is
    /// down they climb it and line the wall walk where it lands) and the town side of the walls (the enemy's
    /// stairs are inside his walls: once through, any wall can be climbed by them). Also the attackers' wait at
    /// the start (AttackHold), so the town has time to man its walls.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>The attacking AI does nothing until this time (s): the defenders get ready.</summary>
        public float AttackHold;

        /// <summary>Per cell: inside the town's walls (null: any side). Enemy walls are climbed only from stairs inside.</summary>
        public bool[] TownSide;

        /// <summary>Behind the tower this far (cells) the boarders wait.</summary>
        private const float BoardBehind = 3f;
        private float _boardTimer;

        /// <summary>Foot board one of their own siege towers: they wait behind it, and climb over its bridge onto the wall once it is down.</summary>
        public bool OrderBoardTower(Regiment r, Regiment tower)
        {
            if (r == null || r.Routing || tower == null || tower.Type != UnitType.SiegeTower || tower.Team != r.Team || tower.Alive == 0 ||
                UnitStats.IsEngine(r.Type) || r.Type == UnitType.Cavalry) return false;
            OrderMove(r, BoardingSpot(tower), tower.Facing);
            r.BoardTower = tower.Id;
            return true;
        }

        private float2 BoardingSpot(Regiment tower) => SnapWalkable(tower.Anchor - tower.Facing * BoardBehind);

        private void StepBoarding(float dt)
        {
            if ((_boardTimer -= dt) > 0f) return;
            _boardTimer = 0.5f;
            foreach (var r in Regiments)
            {
                if (r.BoardTower < 0 || r.Alive == 0) continue;
                var tower = Regiments[r.BoardTower];
                if (tower.Alive == 0 && !tower.Docked) { r.BoardTower = -1; continue; }
                if (r.GarrisonOn >= 0) continue; // on the way up (or up already)
                int id = r.BoardTower;
                var spot = BoardingSpot(tower);
                if (!tower.Docked || tower.SiegeOn < 0)
                {
                    // the tower is still rolling up: keep behind it
                    if (math.distance(r.Destination, spot) > 4f) { OrderMove(r, spot, tower.Facing); r.BoardTower = id; }
                    continue;
                }
                // the bridge is down: up the tower to where it lands on the wall
                var st = Structures[tower.SiegeOn];
                var landing = BridgeLanding(tower, st);
                OrderMove(r, spot, tower.Facing, -1, true);
                r.BoardTower = id;
                r.GarrisonOn = st.Id;
                r.WallAt = landing;
                st.Garrison = r.Id;
            }
        }

        /// <summary>The middle of the bridge's cells that lie on the wall (where the boarders step off).</summary>
        private float2 BridgeLanding(Regiment tower, Structure st)
        {
            float2 sum = 0f;
            int n = 0;
            foreach (int c in tower.Bridge)
            {
                if (StructureAt(c) != st) continue;
                sum += new float2(c % W + 0.5f, c / W + 0.5f);
                n++;
            }
            return n > 0 ? sum / n : st.Center;
        }
    }
}
