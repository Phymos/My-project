using System.Collections.Generic;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The town watch: a thin line of men along the walls from the start, every few places, in a handful of
    /// regiments (one per stretch of the ring, so their distance fields stay few). Real soldiers: they fight what
    /// climbs the wall, die and are counted; the defending AI leaves them where they stand (Regiment.Watch).
    /// </summary>
    public partial class WarSim
    {
        private readonly List<(int index, float2 facing, List<(int st, int slot)> places)> _watchPending =
            new List<(int, float2, List<(int, int)>)>();

        /// <summary>
        /// Before Build: a watch regiment of `team` standing on these wall places (structure id, place index), its
        /// men up there from the first step. `anchor` is open ground inside below them (where they come down to).
        /// </summary>
        public void AddWatch(int team, UnitType type, IList<(int st, int slot)> places, float2 anchor, float2 facing)
        {
            if (places.Count == 0) return;
            AddRegiment(team, type, places.Count, anchor, facing, 8);
            _watchPending.Add((_pending.Count - 1, math.normalizesafe(facing, new float2(0f, 1f)), new List<(int, int)>(places)));
        }

        /// <summary>After the walls' places exist: each watchman to his own.</summary>
        private void PlaceWatches()
        {
            foreach (var (index, facing, places) in _watchPending)
            {
                var r = Regiments[index];
                r.Watch = true;
                r.GarrisonOn = places[0].st;
                r.WallAt = r.Anchor;
                r.Climbed = true;
                r.Facing = r.TargetFacing = facing;
                for (int k = 0; k < places.Count && k < r.Members.Length; k++)
                {
                    int i = r.Members[k];
                    var (sid, slot) = places[k];
                    var st = Structures[sid];
                    st.SlotOwner[slot] = r.Id;
                    Pos[i] = Slot[i] = st.Slots[slot];
                    Vel[i] = 0f;
                    OnWall[i] = 1;
                    Free[i] = 0;
                }
            }
            _watchPending.Clear();
        }
    }
}
