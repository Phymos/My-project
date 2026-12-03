using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>What a civilian is doing.</summary>
    public enum CivState : byte
    {
        Dead = 0,
        Waiting = 1,     // in the street, not yet off to a shelter (the battle has just begun)
        ToShelter = 2,   // walking (or running) to the nearest shelter
        Sheltered = 3,   // inside a shelter: not drawn, counted
        ToJob = 4,       // a worker on the way to a job
        Working = 5,     // a worker at the job
        Armed = 6,       // taken up arms: a militiaman now (a soldier of the battle, see WarSim.Militia)
        Fleeing = 7      // no shelter he can reach: panicked, running from the enemy (back to ToShelter if a way opens)
    }

    /// <summary>
    /// The townsfolk (M2-4): a crowd of their own beside the soldiers, nobody commands them. They make for the
    /// shelters (churches and big stone buildings), run from the enemy, block the streets (soldiers are slowed
    /// in a crowd) and die to the enemy's blades (a massacre: resistance hardens, see WarSim.Militia). Workers
    /// leave the shelters for the jobs the player marks (WarSim.Works). Numbers: CivilianRules.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>A building the townsfolk hide in.</summary>
        public class Shelter
        {
            public int Id;
            public string Name;
            public float2 Center;
            public int[] Doors;       // walkable cells next to the building
            public int Inside;        // civilians in it now
            public int AbleInside;    // of them, able-bodied men (unarmed)
            public int Capacity = int.MaxValue; // how many it holds; the rest crowd at its doors
            public bool Fallen;       // the enemy took its doors: nobody goes in any more
        }

        public readonly List<Shelter> Shelters = new List<Shelter>();
        /// <summary>The side the townsfolk belong to (they work and take up arms for it).</summary>
        public int CivilianTeam { get; private set; }
        public int CivCount { get; private set; }
        public NativeArray<float2> CivPos;
        public NativeArray<byte> CivStates;      // CivState
        public bool[] CivAble;                   // able-bodied man (can be armed)
        public int[] CivShelter;                 // the shelter he is in (Sheltered), else -1
        /// <summary>Unarmed townsfolk killed by the enemy (the massacre).</summary>
        public int Massacred { get; private set; }
        public readonly List<float2> CivCorpses = new List<float2>();
        /// <summary>Changes whenever ground opens or closes (a gate breaks, a breach, a barricade): paths are planned again.</summary>
        public int WalkVersion { get; private set; }

        private NativeArray<float2> _civNewPos;
        private NativeArray<float> _civSpeed;
        private NativeArray<int> _civJob;        // job slot of a worker (ToJob / Working), else -1
        private NativeArray<byte> _civFlags;     // out of the move job: 1 killed, 2 danger near, 4 at the goal
        private NativeArray<int> _civHead, _civNext;
        private NativeArray<byte> _civDensity;   // civilians per cell (read by the soldiers' move job)
        private NativeArray<int> _shelterField;  // steps to the nearest open shelter door
        private NativeArray<int> _fleeField;     // steps from the nearest enemy soldier (the panicked run up it)
        private float _fleeTimer;
        private NativeArray<byte> _danger;       // per 8 x 8 block: an enemy soldier in it
        private NativeArray<int> _starts;        // field sources (scratch)
        private int[] _doorShelter;              // per cell: the shelter whose door it is (-1)
        private float[] _civDelay;
        private int _civWalkVersion = -1;
        private float _overrunTimer;
        private List<int> _civPendingCells;
        private int _civPendingCount;
        private int _dangerW, _dangerH;
        private const int DangerBlock = 8;

        /// <summary>Townsfolk of `team` (before Build), spread over the given walkable cells.</summary>
        public void AddCivilians(int team, IList<int> cells, int count)
        {
            if (_built) throw new System.InvalidOperationException("AddCivilians after Build");
            CivilianTeam = team;
            _civPendingCells = new List<int>(cells);
            _civPendingCount = cells.Count == 0 ? 0 : count;
            MilitiaReserve = (int)math.round(_civPendingCount * CivilianRules.AbleShare);
        }

        /// <summary>A shelter (before Build): a building, its centre and the walkable cells at its doors.</summary>
        public Shelter AddShelter(string name, float2 center, IList<int> doors, int capacity = int.MaxValue)
        {
            if (_built) throw new System.InvalidOperationException("AddShelter after Build");
            var s = new Shelter { Id = Shelters.Count, Name = name, Center = center, Doors = new List<int>(doors).ToArray(), Capacity = capacity };
            Shelters.Add(s);
            return s;
        }

        // ---- counts for the view
        public int CivAlive { get; private set; }       // unarmed, alive (outside + sheltered + working)
        public int CivSheltered { get; private set; }
        public int CivWorking { get; private set; }     // on the way to a job or at it
        public int CivFleeing { get; private set; }     // panicked, no shelter to reach

        private void BuildCivilians()
        {
            int n = _civPendingCount;
            CivCount = n;
            int m = math.max(1, n);
            CivPos = new NativeArray<float2>(m, Allocator.Persistent);
            _civNewPos = new NativeArray<float2>(m, Allocator.Persistent);
            CivStates = new NativeArray<byte>(m, Allocator.Persistent);
            _civSpeed = new NativeArray<float>(m, Allocator.Persistent);
            _civJob = new NativeArray<int>(m, Allocator.Persistent);
            _civFlags = new NativeArray<byte>(m, Allocator.Persistent);
            _civNext = new NativeArray<int>(m, Allocator.Persistent);
            _civHead = new NativeArray<int>(W * H, Allocator.Persistent);
            _civDensity = new NativeArray<byte>(W * H, Allocator.Persistent);
            _shelterField = new NativeArray<int>(W * H, Allocator.Persistent);
            _fleeField = new NativeArray<int>(W * H, Allocator.Persistent);
            for (int c = 0; c < W * H; c++) _fleeField[c] = int.MaxValue;
            _starts = new NativeArray<int>(W * H, Allocator.Persistent);
            _dangerW = (W + DangerBlock - 1) / DangerBlock;
            _dangerH = (H + DangerBlock - 1) / DangerBlock;
            _danger = new NativeArray<byte>(_dangerW * _dangerH, Allocator.Persistent);
            CivAble = new bool[m];
            CivShelter = new int[m];
            _civDelay = new float[m];
            _doorShelter = new int[W * H];
            for (int c = 0; c < _doorShelter.Length; c++) _doorShelter[c] = -1;
            foreach (var s in Shelters)
                foreach (int d in s.Doors)
                    if (d >= 0 && d < W * H && _doorShelter[d] < 0) _doorShelter[d] = s.Id;

            var rng = new Random(0xC1F1u);
            for (int i = 0; i < n; i++)
            {
                int cell = _civPendingCells[rng.NextInt(_civPendingCells.Count)];
                CivPos[i] = new float2(cell % W + rng.NextFloat(0.2f, 0.8f), cell / W + rng.NextFloat(0.2f, 0.8f));
                CivStates[i] = (byte)CivState.Waiting;
                _civSpeed[i] = rng.NextFloat(CivilianRules.SpeedMin, CivilianRules.SpeedMax);
                _civJob[i] = -1;
                CivShelter[i] = -1;
                CivAble[i] = i < MilitiaReserve; // the spots are random, so the first ones will do
                _civDelay[i] = rng.NextFloat(0f, CivilianRules.StartDelayMax);
            }
            _civPendingCells = null;
            RebuildShelterField();
            CountCivilians();
        }

        private void DisposeCivilians()
        {
            if (!CivPos.IsCreated) return;
            CivPos.Dispose(); _civNewPos.Dispose(); CivStates.Dispose(); _civSpeed.Dispose(); _civJob.Dispose();
            _civFlags.Dispose(); _civNext.Dispose(); _civHead.Dispose(); _civDensity.Dispose(); _shelterField.Dispose();
            _fleeField.Dispose(); _starts.Dispose(); _danger.Dispose();
        }

        /// <summary>Steps from each cell to the nearest door of a shelter still standing.</summary>
        private void RebuildShelterField()
        {
            int k = 0;
            foreach (var s in Shelters)
            {
                if (s.Fallen) continue;
                foreach (int d in s.Doors)
                    if (d >= 0 && d < W * H && _walk[d] == 1) _starts[k++] = d;
            }
            RunMultiField(_shelterField, 0, k);
        }

        /// <summary>Breadth-first steps from the first `starts` cells of _starts into field[offset ..].</summary>
        private void RunMultiField(NativeArray<int> field, int offset, int starts)
        {
            new MultiFieldJob { Walk = _walk, Out = field, Queue = _queue, Starts = _starts, StartCount = starts, Offset = offset, W = W, H = H }.Run();
        }

        public bool IsVisibleCivilian(int i) => i >= 0 && i < CivCount && IsOut((CivState)CivStates[i]);
        private static bool IsOut(CivState s) => s == CivState.Waiting || s == CivState.ToShelter || s == CivState.ToJob || s == CivState.Working || s == CivState.Fleeing;

        /// <summary>Steps from the nearest enemy soldier on the ground (the panicked run away up this map).</summary>
        private void RebuildFleeField()
        {
            int k = 0;
            for (int i = 0; i < Count; i++)
            {
                if (Alive[i] == 0 || Team[i] == CivilianTeam || OnWall[i] == 1) continue;
                int x = (int)math.floor(Pos[i].x), z = (int)math.floor(Pos[i].y);
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                int c = z * W + x;
                if (_walk[c] == 1) _starts[k++] = c;
            }
            RunMultiField(_fleeField, 0, k);
        }

        private void StepCivilians(float dt)
        {
            if (CivCount == 0) return;
            if (_civWalkVersion != WalkVersion)
            {
                _civWalkVersion = WalkVersion;
                RebuildShelterField();
                RebuildJobFields();
            }
            // where the enemy is (coarse): a block with an enemy soldier on the ground in it
            for (int k = 0; k < _danger.Length; k++) _danger[k] = 0;
            for (int i = 0; i < Count; i++)
            {
                if (Alive[i] == 0 || Team[i] == CivilianTeam) continue;
                int bx = math.clamp((int)(Pos[i].x / DangerBlock), 0, _dangerW - 1), bz = math.clamp((int)(Pos[i].y / DangerBlock), 0, _dangerH - 1);
                _danger[bz * _dangerW + bx] = 1;
            }
            // the crowd's own grid (and how thick it is in each cell, for the soldiers)
            for (int c = 0; c < W * H; c++) { _civHead[c] = -1; _civDensity[c] = 0; }
            for (int i = 0; i < CivCount; i++)
            {
                _civNext[i] = -1;
                if (!IsOut((CivState)CivStates[i])) continue;
                int x = math.clamp((int)math.floor(CivPos[i].x), 0, W - 1), z = math.clamp((int)math.floor(CivPos[i].y), 0, H - 1);
                int c = z * W + x;
                _civNext[i] = _civHead[c];
                _civHead[c] = i;
                if (_civDensity[c] < 255) _civDensity[c]++;
            }
            new BuildGridJob { Pos = Pos, Alive = Alive, Head = _head, Next = _next, W = W, H = H }.Run();
            if (CivFleeing > 0 && (_fleeTimer -= dt) <= 0f)
            {
                _fleeTimer = CivilianRules.FleeReplan;
                RebuildFleeField();
            }
            new CivMoveJob
            {
                Pos = CivPos, State = CivStates, Speed = _civSpeed, Job = _civJob, Head = _civHead, Next = _civNext,
                SPos = Pos, STeam = Team, SAlive = Alive, SOnWall = OnWall, SHead = _head, SNext = _next,
                Walk = _walk, ShelterField = _shelterField, FleeField = _fleeField, JobFields = _jobFields, Danger = _danger,
                DangerW = _dangerW, DangerH = _dangerH, Team = (byte)CivilianTeam, W = W, H = H, Dt = dt,
                WanderTick = (uint)(Time / CivilianRules.WanderTurn),
                Seed = (uint)(Time * 1000f) * 2246822519u + 7u, NewPos = _civNewPos, Flags = _civFlags
            }.Schedule(CivCount, 64).Complete();
            CivPos.CopyFrom(_civNewPos);

            for (int i = 0; i < CivCount; i++)
            {
                var s = (CivState)CivStates[i];
                if (!IsOut(s)) continue;
                byte f = _civFlags[i];
                if ((f & 1) != 0)
                {
                    if (s == CivState.ToJob || s == CivState.Working) WorkerGone(i);
                    CivStates[i] = (byte)CivState.Dead;
                    Massacred++;
                    CivCorpses.Add(CivPos[i]);
                    continue;
                }
                bool danger = (f & 2) != 0, there = (f & 4) != 0;
                switch (s)
                {
                    case CivState.Waiting:
                        if ((_civDelay[i] -= dt) <= 0f || danger) CivStates[i] = (byte)CivState.ToShelter;
                        break;
                    case CivState.ToShelter:
                        if (there) Enter(i);
                        else if (ShelterSteps(i) == int.MaxValue) Panic(i); // no shelter he can get to
                        break;
                    case CivState.Fleeing:
                        if (ShelterSteps(i) != int.MaxValue) CivStates[i] = (byte)CivState.ToShelter; // a way opened
                        break;
                    case CivState.ToJob:
                    case CivState.Working:
                        if (danger || !JobStillOpen(_civJob[i])) { WorkerGone(i); CivStates[i] = (byte)CivState.ToShelter; }
                        else CivStates[i] = (byte)(there ? CivState.Working : CivState.ToJob);
                        break;
                }
            }
            if ((_overrunTimer -= dt) <= 0f)
            {
                _overrunTimer = 1f;
                CheckOverrun();
            }
            CountCivilians();
        }

        private int ShelterSteps(int i)
        {
            int x = math.clamp((int)math.floor(CivPos[i].x), 0, W - 1), z = math.clamp((int)math.floor(CivPos[i].y), 0, H - 1);
            return _shelterField[z * W + x];
        }

        private void Panic(int i)
        {
            if (CivFleeing == 0) _fleeTimer = 0f; // the first to panic: draw the run-away map at once
            CivStates[i] = (byte)CivState.Fleeing;
            CivFleeing++;
        }

        /// <summary>A civilian at a shelter door goes in.</summary>
        private void Enter(int i)
        {
            int x = (int)math.floor(CivPos[i].x), z = (int)math.floor(CivPos[i].y);
            int sid = x >= 0 && z >= 0 && x < W && z < H ? _doorShelter[z * W + x] : -1;
            if (sid < 0 || Shelters[sid].Fallen) sid = NearestShelter(CivPos[i]);
            if (sid < 0) return;
            var s = Shelters[sid];
            if (s.Inside >= s.Capacity) return; // full: he stays in the crowd at the door
            CivStates[i] = (byte)CivState.Sheltered;
            CivShelter[i] = sid;
            s.Inside++;
            if (CivAble[i]) s.AbleInside++;
        }

        /// <summary>A civilian leaves his shelter (to work, or because it fell) at one of its doors.</summary>
        private void LeaveShelter(int i, CivState to)
        {
            int sid = CivShelter[i];
            if (sid >= 0)
            {
                var s = Shelters[sid];
                s.Inside--;
                if (CivAble[i]) s.AbleInside--;
                if (s.Doors.Length > 0)
                {
                    int d = s.Doors[(i * 7919) % s.Doors.Length];
                    CivPos[i] = new float2(d % W + 0.3f + (i % 5) * 0.1f, d / W + 0.3f + (i % 3) * 0.2f);
                }
            }
            CivShelter[i] = -1;
            CivStates[i] = (byte)to;
        }

        private int NearestShelter(float2 p)
        {
            int best = -1;
            float bd = float.MaxValue;
            foreach (var s in Shelters)
            {
                if (s.Fallen) continue;
                float d = math.distancesq(s.Center, p);
                if (d < bd) { bd = d; best = s.Id; }
            }
            return best;
        }

        /// <summary>Enemies at a shelter's doors and none of ours near: it falls, its people run for another.</summary>
        private void CheckOverrun()
        {
            bool fell = false;
            foreach (var s in Shelters)
            {
                if (s.Fallen || s.Doors.Length == 0) continue;
                int enemies = 0, friends = 0;
                foreach (int d in s.Doors)
                {
                    var at = new float2(d % W + 0.5f, d / W + 0.5f);
                    enemies += SoldiersNear(at, CivilianRules.OverrunReach, false);
                    if (enemies >= CivilianRules.OverrunEnemies) break;
                }
                if (enemies < CivilianRules.OverrunEnemies) continue;
                foreach (int d in s.Doors)
                {
                    friends += SoldiersNear(new float2(d % W + 0.5f, d / W + 0.5f), CivilianRules.DefendReach, true);
                    if (friends > 0) break;
                }
                if (friends > 0) continue;
                s.Fallen = true;
                fell = true;
                for (int i = 0; i < CivCount; i++)
                    if (CivStates[i] == (byte)CivState.Sheltered && CivShelter[i] == s.Id) LeaveShelter(i, CivState.ToShelter);
                s.Inside = s.AbleInside = 0;
            }
            if (fell) RebuildShelterField();
        }

        /// <summary>Soldiers on the ground within `radius` of p: of the townsfolk's side, or of the enemy.</summary>
        private int SoldiersNear(float2 p, float radius, bool ours)
        {
            int n = 0;
            int r = (int)math.ceil(radius);
            int cx = (int)math.floor(p.x), cz = (int)math.floor(p.y);
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                for (int j = _head[z * W + x]; j >= 0; j = _next[j])
                {
                    if (Alive[j] == 0 || OnWall[j] == 1 || (Team[j] == CivilianTeam) != ours) continue;
                    if (math.distancesq(Pos[j], p) <= radius * radius) n++;
                }
            }
            return n;
        }

        private void CountCivilians()
        {
            int alive = 0, sheltered = 0, working = 0, fleeing = 0;
            for (int i = 0; i < CivCount; i++)
            {
                var s = (CivState)CivStates[i];
                if (s == CivState.Dead || s == CivState.Armed) continue;
                alive++;
                if (s == CivState.Sheltered) sheltered++;
                else if (s == CivState.ToJob || s == CivState.Working) working++;
                else if (s == CivState.Fleeing) fleeing++;
            }
            CivFleeing = fleeing;
            CivAlive = alive;
            CivSheltered = sheltered;
            CivWorking = working;
        }

        // ============================================================ jobs (Burst)

        /// <summary>Breadth-first distance (steps) from several cells at once.</summary>
        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct MultiFieldJob : IJob
        {
            [ReadOnly] public NativeArray<byte> Walk;
            [ReadOnly] public NativeArray<int> Starts;
            [NativeDisableContainerSafetyRestriction] public NativeArray<int> Out;
            public NativeArray<int> Queue;
            public int StartCount, Offset, W, H;

            public void Execute()
            {
                int n = W * H;
                for (int i = 0; i < n; i++) Out[Offset + i] = int.MaxValue;
                int head = 0, tail = 0;
                for (int k = 0; k < StartCount; k++)
                {
                    int c = Starts[k];
                    if (Out[Offset + c] == 0) continue;
                    Out[Offset + c] = 0;
                    Queue[tail++] = c;
                }
                while (head < tail)
                {
                    int c = Queue[head++];
                    int d = Out[Offset + c] + 1;
                    int x = c % W, z = c / W;
                    if (x + 1 < W) Try(c + 1, d, ref tail);
                    if (x > 0) Try(c - 1, d, ref tail);
                    if (z + 1 < H) Try(c + W, d, ref tail);
                    if (z > 0) Try(c - W, d, ref tail);
                }
            }

            private void Try(int c, int d, ref int tail)
            {
                if (Walk[c] == 0 || Out[Offset + c] <= d) return;
                Out[Offset + c] = d;
                Queue[tail++] = c;
            }
        }

        /// <summary>
        /// Each civilian in the street: down the field to the shelter or the job; out of the soldiers' way and out of
        /// each other's; running when an enemy is near; killed (maybe) by an enemy blade in reach.
        /// </summary>
        [BurstCompile(DisableSafetyChecks = true)] // hot loops, tested headless: no bounds checks even in the editor
        private struct CivMoveJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float2> Pos;
            [ReadOnly] public NativeArray<byte> State;
            [ReadOnly] public NativeArray<float> Speed;
            [ReadOnly] public NativeArray<int> Job, Head, Next;
            [ReadOnly] public NativeArray<float2> SPos;
            [ReadOnly] public NativeArray<byte> STeam, SAlive, SOnWall;
            [ReadOnly] public NativeArray<int> SHead, SNext;
            [ReadOnly] public NativeArray<byte> Walk, Danger;
            [ReadOnly] public NativeArray<int> ShelterField, FleeField;
            [ReadOnly] [NativeDisableContainerSafetyRestriction] public NativeArray<int> JobFields;
            public int DangerW, DangerH, W, H;
            public byte Team;
            public float Dt;
            public uint Seed, WanderTick;
            public NativeArray<float2> NewPos;
            public NativeArray<byte> Flags;

            private bool Open(float2 p)
            {
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                return x >= 0 && z >= 0 && x < W && z < H && Walk[z * W + x] == 1;
            }

            public void Execute(int i)
            {
                var pos = Pos[i];
                NewPos[i] = pos;
                Flags[i] = 0;
                var s = (CivState)State[i];
                if (s != CivState.Waiting && s != CivState.ToShelter && s != CivState.ToJob && s != CivState.Working && s != CivState.Fleeing) return;
                byte flags = 0;
                int cx = math.clamp((int)math.floor(pos.x), 0, W - 1), cz = math.clamp((int)math.floor(pos.y), 0, H - 1);

                // danger: an enemy in a block within the panic radius
                int r = (int)math.ceil(CivilianRules.PanicRadius / DangerBlock);
                int bx0 = cx / DangerBlock, bz0 = cz / DangerBlock;
                for (int dz = -r; dz <= r && flags == 0; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    int bx = bx0 + dx, bz = bz0 + dz;
                    if (bx < 0 || bz < 0 || bx >= DangerW || bz >= DangerH || Danger[bz * DangerW + bx] == 0) continue;
                    // the nearest point of that block within the radius?
                    float nx = math.clamp(pos.x, bx * DangerBlock, bx * DangerBlock + DangerBlock);
                    float nz = math.clamp(pos.y, bz * DangerBlock, bz * DangerBlock + DangerBlock);
                    if (math.distancesq(new float2(nx, nz), pos) <= CivilianRules.PanicRadius * CivilianRules.PanicRadius) { flags |= 2; break; }
                }

                // soldiers: blades in reach (the enemy's) and bodies to step aside from (anyone's)
                float2 push = 0f;
                int blades = 0;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= W || z >= H) continue;
                    for (int j = SHead[z * W + x]; j >= 0; j = SNext[j])
                    {
                        if (SAlive[j] == 0 || SOnWall[j] == 1) continue;
                        var d = pos - SPos[j];
                        float d2 = math.lengthsq(d);
                        if (STeam[j] != Team && d2 < CivilianRules.KillReach * CivilianRules.KillReach) blades++;
                        const float rr = CivilianRules.Radius + 0.2f;
                        if (d2 < rr * rr && d2 > 1e-8f)
                        {
                            float dist = math.sqrt(d2);
                            push += d / dist * (rr - dist) * 0.9f; // a civilian gives way to a soldier
                        }
                    }
                    for (int j = Head[z * W + x]; j >= 0; j = Next[j])
                    {
                        if (j == i) continue;
                        var d = pos - Pos[j];
                        float d2 = math.lengthsq(d);
                        const float rr = CivilianRules.Radius * 2f;
                        if (d2 < rr * rr && d2 > 1e-8f)
                        {
                            float dist = math.sqrt(d2);
                            push += d / dist * (rr - dist) * 0.5f;
                        }
                    }
                }
                if (blades > 0)
                {
                    var rng = new Random((Seed ^ (uint)(i * 7919 + 1)) | 1u);
                    if (rng.NextFloat() < 1f - math.exp(-CivilianRules.KillRate * blades * Dt)) { Flags[i] = 1; return; }
                }

                // where to: the shelter's field, the job's, or nowhere (waiting / at work)
                float2 want = 0f;
                if (s == CivState.ToShelter || s == CivState.ToJob || s == CivState.Working)
                {
                    int baseIdx = -1;
                    if (s == CivState.ToShelter) baseIdx = -2;
                    else if (Job[i] >= 0) baseIdx = Job[i] * W * H;
                    int v = Field(baseIdx, cz * W + cx);
                    int reach = s == CivState.ToShelter ? 0 : CivilianRules.WorkReachSteps;
                    if (v <= reach) flags |= 4;
                    else if (v != int.MaxValue) want = FieldDir(baseIdx, pos, cx, cz);
                }
                if (s == CivState.Fleeing) want = FleeDir(pos, cx, cz);
                if (s == CivState.Waiting)
                {
                    // not yet off to a shelter: milling about the streets, a new way every few seconds
                    var wr = new Random(((uint)i * 9781u + WanderTick * 6271u) | 1u);
                    float a = wr.NextFloat(0f, 6.2831853f);
                    want = new float2(math.cos(a), math.sin(a)) * (wr.NextFloat() < 0.35f ? 0f : CivilianRules.WanderMul);
                }
                float spd = Speed[i] * (s == CivState.Fleeing ? CivilianRules.FleeMul : (flags & 2) != 0 ? CivilianRules.RunMul : 1f);
                float pl = math.length(push);
                if (pl > 0.1f) push *= 0.1f / pl;
                var np = pos + want * spd * Dt + push;
                if (!Open(pos))
                {
                    // the ground closed under him (a barricade went up, a gate shut): out to the nearest open cell
                    float bestD = float.MaxValue;
                    float2 exit = pos;
                    for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var c = new float2(cx + dx + 0.5f, cz + dz + 0.5f);
                        if (!Open(c)) continue;
                        float d2 = math.distancesq(c, pos);
                        if (d2 < bestD) { bestD = d2; exit = c; }
                    }
                    np = pos + math.normalizesafe(exit - pos) * math.max(0.05f, spd * Dt);
                }
                else if (!Open(np))
                {
                    var xOnly = new float2(np.x, pos.y);
                    var zOnly = new float2(pos.x, np.y);
                    np = Open(xOnly) ? xOnly : Open(zOnly) ? zOnly : pos;
                }
                NewPos[i] = np;
                Flags[i] = flags;
            }

            /// <summary>Up the run-away map: to the open neighbour farthest from any enemy (a jitter breaks the ties).</summary>
            private float2 FleeDir(float2 p, int x, int z)
            {
                int here = FleeField[z * W + x];
                if (here == int.MaxValue) return 0f; // no enemy can reach him here: he cowers
                long best = here;
                int bx = -1, bz = -1;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H || Walk[nz * W + nx] == 0) continue;
                    if (dx != 0 && dz != 0 && (Walk[z * W + nx] == 0 || Walk[nz * W + x] == 0)) continue;
                    int v = FleeField[nz * W + nx];
                    long lv = v == int.MaxValue ? long.MaxValue : v;
                    if (lv > best) { best = lv; bx = nx; bz = nz; }
                }
                if (bx < 0) return 0f; // cornered
                return math.normalizesafe(new float2(bx + 0.5f, bz + 0.5f) - p);
            }

            private int Field(int baseIdx, int c) => baseIdx == -2 ? ShelterField[c] : baseIdx < 0 ? int.MaxValue : JobFields[baseIdx + c];

            private float2 FieldDir(int baseIdx, float2 p, int x, int z)
            {
                int best = Field(baseIdx, z * W + x), bx = -1, bz = -1;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dz == 0) continue;
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    if (dx != 0 && dz != 0 && (Walk[z * W + nx] == 0 || Walk[nz * W + x] == 0)) continue;
                    int v = Field(baseIdx, nz * W + nx);
                    if (v < best) { best = v; bx = nx; bz = nz; }
                }
                if (bx < 0) return 0f;
                return math.normalizesafe(new float2(bx + 0.5f, bz + 0.5f) - p);
            }
        }
    }
}
