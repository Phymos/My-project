using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The attacking AI's work on the walls (M3): one foot regiment boards the siege tower, goes over its bridge
    /// and clears the wall it lands on, then comes down into the town; once inside, one regiment goes up the
    /// enemy's stairs after the archers still shooting from his walls. The rest of the attack: RunAiTeam.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>A boarder or wall clearer with no enemy up on the wall this near (cells) comes down into the town.</summary>
        private const float WallClearRadius = 15f;
        /// <summary>The boarders: foot regiments at least this strong.</summary>
        private const int BoarderMinMen = 20;
        /// <summary>An enemy this near (cells) a boarder still waiting at the tower: it fights first.</summary>
        private const float BoarderGuard = 8f;
        /// <summary>The wall clearer goes for archers on walls this near (cells).</summary>
        private const float WallClearReach = 60f;

        private readonly int[] _aiBoarder = { -1, -1 };
        private readonly bool[] _aiBoardDone = new bool[2];
        private readonly int[] _aiClearer = { -1, -1 };

        /// <summary>A job on the walls for this regiment (boarding the tower, clearing a wall): true if it has one.</summary>
        private bool AiWallTask(int team, Regiment r)
        {
            if (r.Type == UnitType.Cavalry) return false;
            if (_aiBoarder[team] >= 0 && Regiments[_aiBoarder[team]].Alive == 0) _aiBoarder[team] = -1;
            if (_aiClearer[team] >= 0 && Regiments[_aiClearer[team]].Alive == 0) _aiClearer[team] = -1;
            if (_aiBoarder[team] < 0 && !_aiBoardDone[team]) _aiBoarder[team] = PickBoarder(team);
            if (r.Id == _aiBoarder[team]) return Boarder(team, r);
            if (r.Id == _aiClearer[team]) return Clearer(team, r);

            // inside the town and archers still on the walls near: up the stairs after them
            if (_aiClearer[team] < 0 && TownSide != null && TownSide[CellOf(r.Centroid)])
            {
                var e = EnemyNear(team, r.Centroid, WallClearReach, true);
                if (e != null && e.GarrisonOn >= 0 && CmdCan(r, e.Centroid) && OrderGarrison(r, Structures[e.GarrisonOn], e.Centroid))
                {
                    CmdUse(r, e.Centroid);
                    _aiClearer[team] = r.Id;
                    return true;
                }
            }
            return false;
        }

        /// <summary>The smallest foot regiment strong enough to take a wall (the main body stays whole).</summary>
        private int PickBoarder(int team)
        {
            bool tower = false;
            foreach (var t in Regiments) if (t.Team == team && t.Type == UnitType.SiegeTower && t.Alive > 0) tower = true;
            if (!tower) { _aiBoardDone[team] = true; return -1; }
            Regiment pick = null;
            foreach (var r in Regiments)
            {
                if (r.Team != team || r.Guard || r.Alive < BoarderMinMen || (r.Type != UnitType.Shield && r.Type != UnitType.Spear) || r.Parent >= 0 || OnFeint(r)) continue;
                bool better = pick == null || (r.Type == UnitType.Shield && pick.Type != UnitType.Shield) ||
                              (r.Type == pick.Type && r.Alive < pick.Alive);
                if (better) pick = r;
            }
            if (pick == null) _aiBoardDone[team] = true;
            return pick != null ? pick.Id : -1;
        }

        private bool Boarder(int team, Regiment r)
        {
            Regiment tower = null;
            foreach (var t in Regiments)
                if (t.Team == team && t.Type == UnitType.SiegeTower && (t.Alive > 0 || t.Docked)) { tower = t; break; }
            if (r.Climbed) return HoldOrComeDown(team, r, ref _aiBoarder[team], true);
            if (r.GarrisonOn >= 0) return true; // climbing the tower
            if (tower == null) { _aiBoarder[team] = -1; _aiBoardDone[team] = true; return false; }
            // attacked while waiting at the tower: fight first (the order to board is given again afterwards)
            var near = NearestReachableEnemy(r);
            if (near != null && math.distance(near.Centroid, r.Centroid) < BoarderGuard) return false;
            if (r.BoardTower != tower.Id)
            {
                if (!CmdCan(r, tower.Centroid)) return true; // its turn comes (WarSim.Command)
                if (!OrderBoardTower(r, tower)) { _aiBoarder[team] = -1; _aiBoardDone[team] = true; return false; }
                CmdUse(r, tower.Centroid);
            }
            return true;
        }

        private bool Clearer(int team, Regiment r)
        {
            if (r.Climbed) return HoldOrComeDown(team, r, ref _aiClearer[team], false);
            if (r.GarrisonOn >= 0) return true; // on the way up the stairs
            _aiClearer[team] = -1; // the order was lost (a fight, the stairs gone)
            return false;
        }

        /// <summary>Men up on a wall move their places towards `toward` (the free ones nearest it); they walk there along the wall walk.</summary>
        private void AdvanceOnWall(Regiment r, float2 toward)
        {
            r.WallAt = toward;
            ReleaseSlots(r);
            var free = new System.Collections.Generic.List<(Structure s, int k, float d)>();
            foreach (var s in Structures)
            {
                if (s.Kind == HordeSimulator.Map.Fortification.Gate) continue;
                for (int k = 0; k < s.Slots.Length; k++)
                {
                    if (s.SlotOwner[k] >= 0 || _wallWalk[CellOf(s.Slots[k])] == 0) continue;
                    float d = math.distance(s.Slots[k], toward);
                    if (d < 45f) free.Add((s, k, d));
                }
            }
            free.Sort((a, b) => a.d.CompareTo(b.d));
            var men = new System.Collections.Generic.List<int>();
            foreach (int i in r.Members) if (Alive[i] == 1 && OnWall[i] == 1) men.Add(i);
            men.Sort((a, b) => math.distancesq(Pos[a], toward).CompareTo(math.distancesq(Pos[b], toward)));
            for (int q = 0; q < men.Count && q < free.Count; q++)
            {
                var (s, k, _) = free[q];
                s.SlotOwner[k] = r.Id;
                Slot[men[q]] = s.Slots[k];
            }
        }

        /// <summary>Up on the enemy's wall: fight while his men are up there near; then down the stairs into the town.</summary>
        private bool HoldOrComeDown(int team, Regiment r, ref int slot, bool boarder)
        {
            var e = EnemyNear(team, r.Centroid, WallClearRadius, true);
            if (e != null)
            {
                // along the wall walk at them (their places beside the enemy's)
                if (math.distance(r.WallAt, e.Centroid) > 3f) AdvanceOnWall(r, e.Centroid);
                return true;
            }
            if (!Cmd(r, r.WallAt)) return true; // down when it has a command to spare (WarSim.Command)
            slot = -1;
            if (boarder) _aiBoardDone[team] = true;
            var at = r.WallAt;
            if (TownSide != null && TownStairs(at, out var down)) OrderMove(r, down, r.Facing);
            else OrderHold(r);
            return true;
        }
    }
}
