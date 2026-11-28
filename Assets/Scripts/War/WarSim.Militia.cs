using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// The townsfolk under arms and their resistance (M2-4). The player arms a shelter: half its able-bodied men
    /// come out of its door as a militia band (a regiment of the battle, half a soldier each). Their places in the
    /// soldier arrays are set aside at Build (one per able-bodied man). A massacre of the unarmed hardens the
    /// defence: the side strikes harder (TeamAttackMul; the morale system will add to and take from it later).
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Soldier places set aside for townsfolk who take up arms.</summary>
        public int MilitiaReserve { get; private set; }
        private int _reserveStart, _reserveNext;

        /// <summary>Each side's strike multiplier (resistance now; morale later).</summary>
        public readonly float[] TeamAttackMul = { 1f, 1f };

        /// <summary>0..1: how hard the massacre has made the townsfolk's side (1 - e^(-massacred / scale)).</summary>
        public float Resistance { get; private set; }

        /// <summary>Townsfolk who took up arms so far.</summary>
        public int MilitiaRaised => _reserveNext - _reserveStart;

        /// <summary>Militiamen who fell (they count as civilian losses, not as a massacre).</summary>
        public int MilitiaLost
        {
            get
            {
                int n = 0;
                for (int i = _reserveStart; i < _reserveNext; i++) if (Alive[i] == 0) n++;
                return n;
            }
        }

        /// <summary>Townsfolk lost: the massacred and the fallen militia.</summary>
        public int CivilianLosses => Massacred + MilitiaLost;

        private void ReserveMilitia(int at)
        {
            _reserveStart = _reserveNext = at;
            for (int i = at; i < at + MilitiaReserve; i++)
            {
                Team[i] = (byte)CivilianTeam;
                Type[i] = (byte)UnitType.Militia;
                Alive[i] = 0;
                Reg[i] = 0;
                Hp[i] = 0f;
            }
        }

        /// <summary>How many men arming this shelter would call out now (0 = too few).</summary>
        public int MilitiaAvailable(Shelter s)
        {
            if (s == null || s.Fallen) return 0;
            int n = (int)(s.AbleInside * CivilianRules.ArmShare);
            n = math.min(n, _reserveStart + MilitiaReserve - _reserveNext);
            return n < CivilianRules.MinMilitia ? 0 : n;
        }

        /// <summary>
        /// Arms the shelter: half its able-bodied men come out of a door as a militia band, holding there.
        /// Null and the reason (Turkish, for the player) if it cannot.
        /// </summary>
        public Regiment ArmShelter(Shelter s, out string why)
        {
            why = null;
            if (s == null || s.Fallen) { why = "Bu sığınak düştü"; return null; }
            int n = MilitiaAvailable(s);
            if (n == 0) { why = "Silah tutacak yeterli erkek yok"; return null; }
            if (Regiments.Count >= _capacity) { why = "Daha fazla bölük kurulamaz"; return null; }
            // the door to come out of: the one with the most open ground in front of it
            int door = -1, room = -1;
            foreach (int d in s.Doors)
            {
                if (_walk[d] == 0) continue;
                int open = 0;
                for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                    if (Walkable(d % W + dx, d / W + dz)) open++;
                if (open > room) { room = open; door = d; }
            }
            if (door < 0) { why = "Sığınağın kapısı kapalı"; return null; }
            var anchor = new float2(door % W + 0.5f, door / W + 0.5f);
            var facing = math.normalizesafe(anchor - s.Center, new float2(0f, 1f));

            var members = new int[n];
            int k = 0;
            for (int c = 0; c < CivCount && k < n; c++)
            {
                if (CivStates[c] != (byte)CivState.Sheltered || CivShelter[c] != s.Id || !CivAble[c]) continue;
                CivStates[c] = (byte)CivState.Armed;
                CivShelter[c] = -1;
                s.Inside--;
                s.AbleInside--;
                members[k++] = _reserveNext++;
            }
            int files = math.clamp((int)math.round(math.sqrt(n * 2f)), 2, 20);
            var r = new Regiment
            {
                Id = Regiments.Count, Team = CivilianTeam, Type = UnitType.Militia, Members = members, Alive = n, Initial = n,
                Anchor = anchor, Target = anchor, Facing = facing, TargetFacing = facing, Files = files, FilesNow = files,
                Home = anchor, Order = RegimentOrder.Hold
            };
            Regiments.Add(r);
            var st = UnitStats.For(UnitType.Militia);
            foreach (int i in members)
            {
                Alive[i] = 1;
                Reg[i] = r.Id;
                Free[i] = 0;
                OnWall[i] = 0;
                Hp[i] = st.Health * Traits.Health(TraitsOf[i]);
                AttackCd[i] = _rng.NextFloat(0f, st.AttackCooldown);
                Pos[i] = SnapWalkable(anchor + _rng.NextFloat2(-0.6f, 0.6f));
                Vel[i] = 0f;
            }
            _slotOrder[r.Id] = (int[])members.Clone();
            _regContact[r.Id] = 0;
            _formCell[r.Id] = -1;
            SetFieldTo(r, anchor);
            BuildFormField(r);
            FitFiles(r);
            AssignSlots(r);
            Recount();
            CountCivilians();
            return r;
        }

        private void UpdateResistance()
        {
            if (CivCount == 0) return;
            Resistance = 1f - math.exp(-Massacred / CivilianRules.ResistanceScale);
            TeamAttackMul[CivilianTeam] = 1f + CivilianRules.ResistanceAttack * Resistance;
        }
    }
}
