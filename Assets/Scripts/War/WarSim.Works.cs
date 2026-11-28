using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Fortification = HordeSimulator.Map.Fortification;

namespace HordeSimulator.War
{
    public enum WorkKind : byte { Barricade = 0, RepairGate = 1, RepairBreach = 2 }

    /// <summary>
    /// The townsfolk's work (M2-4): the player marks a job (a barricade across a street, a gate or a breach to
    /// mend), civilians come out of the nearest shelters and do it, and run back when the enemy comes near.
    /// Barricades block the way (both sides' feet, not arrows) and are hacked down like a gate, only much faster.
    /// The attacker's AI goes round a barricade when the way round is short, else through it. Numbers: CivilianRules.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>A barricade across a street: carts, beams and barrels.</summary>
        public class Barricade
        {
            public int Id;
            public int Team;
            public int[] Cells;
            public float2 Center;
            public float Progress;   // 0..1 while being built
            public bool Built;
            public bool Gone;        // hacked down (or taken away, or the job called off)
            public float Hp;
        }

        /// <summary>A job the townsfolk work at.</summary>
        public class Work
        {
            public int Slot;                  // also the index of its path field
            public WorkKind Kind;
            public int Barricade = -1;        // WorkKind.Barricade
            public int Gate = -1;             // WorkKind.RepairGate: the structure
            public List<int> Cells = new List<int>(); // WorkKind.RepairBreach: breached cells still to wall up
            public float2 Center;
            public float Progress;            // worker-seconds on the current piece
            public int Assigned;              // workers sent to it
            public int AtWork;                // of them, at it now
            public bool Paused;               // the enemy is near
            public bool Done;
        }

        public readonly List<Barricade> Barricades = new List<Barricade>();
        private readonly Work[] _jobs = new Work[CivilianRules.MaxJobs];
        private NativeArray<int> _jobFields;     // per job slot: steps to the work
        private int[] _barricadeAt;              // per cell: barricade id (-1)
        private NativeArray<byte> _walkOpen;     // the ground with every barricade open (the AI's "way through")
        private NativeArray<int> _aiScratch;
        private int _walkOpenVersion = -1;
        private readonly Dictionary<int, int> _aiBarricade = new Dictionary<int, int>(); // regiment -> barricade it goes to break
        private float _assignTimer;
        private readonly List<int> _repairedGatesNow = new List<int>();
        private readonly List<int> _repairedCellsNow = new List<int>();
        private readonly List<int> _barricadesBrokenNow = new List<int>();
        /// <summary>Changes whenever a barricade appears, grows, is finished or goes (the view redraws them).</summary>
        public int WorksVersion { get; private set; }

        /// <summary>The jobs being worked (or waiting for workers).</summary>
        public IEnumerable<Work> Jobs
        {
            get { foreach (var j in _jobs) if (j != null && !j.Done) yield return j; }
        }

        private void BuildWorks()
        {
            _jobFields = new NativeArray<int>(CivilianRules.MaxJobs * W * H, Allocator.Persistent);
            _walkOpen = new NativeArray<byte>(W * H, Allocator.Persistent);
            _aiScratch = new NativeArray<int>(W * H, Allocator.Persistent);
            _barricadeAt = new int[W * H];
            for (int c = 0; c < _barricadeAt.Length; c++) _barricadeAt[c] = -1;
        }

        private void DisposeWorks()
        {
            if (_jobFields.IsCreated) _jobFields.Dispose();
            if (_walkOpen.IsCreated) _walkOpen.Dispose();
            if (_aiScratch.IsCreated) _aiScratch.Dispose();
        }

        public List<int> TakeRepairedGates() { var l = new List<int>(_repairedGatesNow); _repairedGatesNow.Clear(); return l; }
        public List<int> TakeRepairedCells() { var l = new List<int>(_repairedCellsNow); _repairedCellsNow.Clear(); return l; }
        public List<int> TakeBrokenBarricades() { var l = new List<int>(_barricadesBrokenNow); _barricadesBrokenNow.Clear(); return l; }

        /// <summary>Barricades being built right now (they count against the townsfolk who can work).</summary>
        public int BarricadesBuilding
        {
            get { int n = 0; foreach (var b in Barricades) if (!b.Built && !b.Gone) n++; return n; }
        }

        /// <summary>How many barricades the townsfolk can build at once (one per WorkersPerJob civilians).</summary>
        public int BarricadeLimit => CivAlive / CivilianRules.WorkersPerJob;

        // ============================================================ orders (the player)

        /// <summary>
        /// A barricade from a to b (a short line across a street; at most BarricadeMaxCells, cut at the far end).
        /// Not into buildings, onto walls or gates. Null and the reason (Turkish, for the player) if it cannot be.
        /// </summary>
        public Barricade PlanBarricade(float2 a, float2 b, out string why)
        {
            why = null;
            if (CivCount == 0) { why = "Bu şehirde halk yok"; return null; }
            if (Barricades.Count >= CivilianRules.MaxBarricades) { why = "Daha fazla barikat kurulamaz"; return null; }
            if (BarricadesBuilding >= BarricadeLimit) { why = $"Yeterli işçi yok (aynı anda {BarricadeLimit} barikat)"; return null; }
            int slot = FreeJobSlot();
            if (slot < 0) { why = "Halk başka işlerle meşgul"; return null; }
            var cells = new List<int>();
            foreach (int c in Line4(a, b))
            {
                if (cells.Count >= CivilianRules.BarricadeMaxCells) break;
                if (_walk[c] == 0 || StructureAt(c) != null || IsBreached(c) || _barricadeAt[c] >= 0) continue;
                cells.Add(c);
            }
            if (cells.Count == 0) { why = "Buraya barikat kurulamaz (bina, sur ya da kapı)"; return null; }
            float2 center = 0f;
            foreach (int c in cells) center += new float2(c % W + 0.5f, c / W + 0.5f);
            var bar = new Barricade { Id = Barricades.Count, Team = CivilianTeam, Cells = cells.ToArray(), Center = center / cells.Count };
            Barricades.Add(bar);
            foreach (int c in cells) _barricadeAt[c] = bar.Id;
            _structTeam[Structures.Count + bar.Id] = (byte)CivilianTeam;
            StartJob(slot, new Work { Kind = WorkKind.Barricade, Barricade = bar.Id, Center = bar.Center });
            WorksVersion++;
            return bar;
        }

        /// <summary>
        /// Mend what is at p: one of the townsfolk's own gates (damaged or broken), else the breached wall cells there.
        /// Null and the reason if there is nothing to mend or nobody to do it.
        /// </summary>
        public Work PlanRepair(float2 p, out string why)
        {
            why = null;
            if (CivCount == 0) { why = "Bu şehirde halk yok"; return null; }
            Structure gate = null;
            float bd = 3f * 3f;
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Gate || st.Team != CivilianTeam || (!st.Broken && st.Hp >= st.MaxHp)) continue;
                foreach (int c in st.Cells)
                {
                    float d = math.distancesq(new float2(c % W + 0.5f, c / W + 0.5f), p);
                    if (d < bd) { bd = d; gate = st; }
                }
            }
            var breach = new List<int>();
            if (gate == null) breach = BreachAround(p);
            if (gate == null && breach.Count == 0) { why = "Burada onarılacak bir şey yok"; return null; }
            foreach (var j in Jobs)
                if ((gate != null && j.Gate == gate.Id) || (gate == null && j.Kind == WorkKind.RepairBreach && j.Cells.Contains(breach[0])))
                { why = "Burası zaten onarılıyor"; return null; }
            int slot = FreeJobSlot();
            if (slot < 0) { why = "Halk başka işlerle meşgul"; return null; }
            var w = gate != null
                ? new Work { Kind = WorkKind.RepairGate, Gate = gate.Id, Center = gate.Center }
                : new Work { Kind = WorkKind.RepairBreach, Cells = breach, Center = new float2(breach[0] % W + 0.5f, breach[0] / W + 0.5f) };
            StartJob(slot, w);
            return w;
        }

        /// <summary>Takes away the townsfolk's barricade at p (built or not; a job not yet done is called off). False if none.</summary>
        public bool RemoveBarricadeAt(float2 p)
        {
            var b = BarricadeAt(p);
            if (b == null || b.Team != CivilianTeam) return false;
            foreach (var j in Jobs) if (j.Barricade == b.Id) EndJob(j);
            TakeDown(b, false);
            return true;
        }

        /// <summary>The standing (or rising) barricade with a cell within a cell of p.</summary>
        public Barricade BarricadeAt(float2 p)
        {
            int cx = (int)math.floor(p.x), cz = (int)math.floor(p.y);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                int id = _barricadeAt[z * W + x];
                if (id >= 0 && !Barricades[id].Gone) return Barricades[id];
            }
            return null;
        }

        /// <summary>An open cell next to the barricade on this regiment's side (where to hack at it from).</summary>
        public float2 BarricadeAccess(Regiment r, Barricade b)
        {
            float2 best = r.Centroid;
            int bestD = int.MaxValue;
            foreach (int c in b.Cells)
            {
                int x = c % W, z = c / W;
                for (int k = 0; k < 4; k++)
                {
                    int nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = z + (k == 2 ? 1 : k == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int n = nz * W + nx;
                    if (_walk[n] == 0) continue;
                    int d = _form[r.Id * W * H + n];
                    if (d < bestD) { bestD = d; best = new float2(nx + 0.5f, nz + 0.5f); }
                }
            }
            return best;
        }

        /// <summary>The breached cells of the townsfolk's walls nearest p (within 3 cells), touching each other.</summary>
        private List<int> BreachAround(float2 p)
        {
            var l = new List<int>();
            int cx = (int)math.floor(p.x), cz = (int)math.floor(p.y);
            int seed = -1;
            float bd = float.MaxValue;
            for (int dz = -3; dz <= 3; dz++)
            for (int dx = -3; dx <= 3; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= W || z >= H) continue;
                int c = z * W + x;
                if (!IsBreached(c) || !OwnWallCell(c)) continue;
                float d = dx * dx + dz * dz;
                if (d < bd) { bd = d; seed = c; }
            }
            if (seed < 0) return l;
            // grow from the nearest one along the breach
            var queue = new Queue<int>();
            var seen = new HashSet<int> { seed };
            queue.Enqueue(seed);
            while (queue.Count > 0 && l.Count < CivilianRules.BreachCellsPerJob)
            {
                int c = queue.Dequeue();
                l.Add(c);
                int x = c % W, z = c / W;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= W || nz >= H) continue;
                    int n = nz * W + nx;
                    if (seen.Contains(n) || !IsBreached(n) || !OwnWallCell(n)) continue;
                    seen.Add(n);
                    queue.Enqueue(n);
                }
            }
            return l;
        }

        private bool OwnWallCell(int c)
        {
            var st = StructureAt(c);
            return st != null && st.Team == CivilianTeam;
        }

        /// <summary>Cells from a to b, each touching the last by a side (no diagonal gaps to slip through).</summary>
        private List<int> Line4(float2 a, float2 b)
        {
            var l = new List<int>();
            int x = (int)math.floor(a.x), z = (int)math.floor(a.y);
            int x1 = (int)math.floor(b.x), z1 = (int)math.floor(b.y);
            var d = b - a;
            int sx = d.x > 0 ? 1 : -1, sz = d.y > 0 ? 1 : -1;
            float tdx = math.abs(d.x) > 1e-6f ? 1f / math.abs(d.x) : float.MaxValue;
            float tdz = math.abs(d.y) > 1e-6f ? 1f / math.abs(d.y) : float.MaxValue;
            float tx = math.abs(d.x) > 1e-6f ? (sx > 0 ? x + 1 - a.x : a.x - x) * tdx : float.MaxValue;
            float tz = math.abs(d.y) > 1e-6f ? (sz > 0 ? z + 1 - a.y : a.y - z) * tdz : float.MaxValue;
            for (int guard = 0; guard < 64; guard++)
            {
                if (x >= 0 && z >= 0 && x < W && z < H) l.Add(z * W + x);
                if (x == x1 && z == z1) break;
                if (tx < tz) { tx += tdx; x += sx; }
                else { tz += tdz; z += sz; }
            }
            return l;
        }

        // ============================================================ the jobs

        private int FreeJobSlot()
        {
            for (int k = 0; k < _jobs.Length; k++) if (_jobs[k] == null || _jobs[k].Done) return k;
            return -1;
        }

        private void StartJob(int slot, Work w)
        {
            w.Slot = slot;
            _jobs[slot] = w;
            RebuildJobField(slot);
            _assignTimer = 0f; // workers go at once
        }

        private bool JobStillOpen(int slot) => slot >= 0 && slot < _jobs.Length && _jobs[slot] != null && !_jobs[slot].Done;

        /// <summary>A worker leaves his job (danger, death, the job is over).</summary>
        private void WorkerGone(int i)
        {
            int slot = _civJob[i];
            if (slot >= 0 && _jobs[slot] != null) _jobs[slot].Assigned = math.max(0, _jobs[slot].Assigned - 1);
            _civJob[i] = -1;
        }

        private void EndJob(Work w)
        {
            w.Done = true;
            for (int i = 0; i < CivCount; i++)
            {
                if (_civJob[i] != w.Slot) continue;
                _civJob[i] = -1;
                var s = (CivState)CivStates[i];
                if (s == CivState.ToJob || s == CivState.Working) CivStates[i] = (byte)CivState.ToShelter;
            }
            w.Assigned = w.AtWork = 0;
        }

        private void RebuildJobFields()
        {
            for (int k = 0; k < _jobs.Length; k++)
                if (_jobs[k] != null && !_jobs[k].Done) RebuildJobField(k);
        }

        /// <summary>The path field of a job: to the barricade's cells, or to the ground next to the gate / breach.</summary>
        private void RebuildJobField(int slot)
        {
            var w = _jobs[slot];
            int k = 0;
            void Add(int c) { if (c >= 0 && c < W * H && _walk[c] == 1 && k < _starts.Length) _starts[k++] = c; }
            void Around(int c)
            {
                int x = c % W, z = c / W;
                if (x + 1 < W && !IsBreached(c + 1)) Add(c + 1);
                if (x > 0 && !IsBreached(c - 1)) Add(c - 1);
                if (z + 1 < H && !IsBreached(c + W)) Add(c + W);
                if (z > 0 && !IsBreached(c - W)) Add(c - W);
            }
            switch (w.Kind)
            {
                case WorkKind.Barricade: foreach (int c in Barricades[w.Barricade].Cells) Add(c); break;
                case WorkKind.RepairGate: foreach (int c in Structures[w.Gate].Cells) Around(c); break;
                case WorkKind.RepairBreach: foreach (int c in w.Cells) Around(c); break;
            }
            RunMultiField(_jobFields, slot * W * H, k);
        }

        private void StepWorks(float dt)
        {
            if (CivCount == 0) return;
            bool any = false;
            foreach (var w in _jobs)
            {
                if (w == null || w.Done) continue;
                any = true;
                w.Paused = EnemyWithin(w.Center, CivilianRules.JobDanger);
                w.AtWork = 0;
            }
            if (!any) return;
            for (int i = 0; i < CivCount; i++)
                if (CivStates[i] == (byte)CivState.Working && _civJob[i] >= 0) _jobs[_civJob[i]].AtWork++;
            if ((_assignTimer -= dt) <= 0f)
            {
                _assignTimer = 0.5f;
                foreach (var w in _jobs)
                    if (w != null && !w.Done && !w.Paused && w.Assigned < CivilianRules.WorkersPerJob) SendWorkers(w);
            }
            foreach (var w in _jobs)
            {
                if (w == null || w.Done || w.Paused || w.AtWork == 0) continue;
                float work = w.AtWork * dt;
                switch (w.Kind)
                {
                    case WorkKind.Barricade:
                    {
                        var b = Barricades[w.Barricade];
                        w.Progress += work;
                        float p = math.min(1f, w.Progress / CivilianRules.BarricadeWork);
                        if ((int)(p * 10f) != (int)(b.Progress * 10f)) WorksVersion++; // the view redraws it as it rises
                        b.Progress = p;
                        if (p >= 1f) { RaiseBarricade(b); EndJob(w); }
                        break;
                    }
                    case WorkKind.RepairGate:
                    {
                        var g = Structures[w.Gate];
                        g.Hp = math.min(g.MaxHp, g.Hp + CivilianRules.GateRepairPerWorker * work);
                        if (g.Broken && g.Hp >= CivilianRules.GateReclose * g.MaxHp && GateClear(g)) Reclose(g);
                        if (!g.Broken && g.Hp >= g.MaxHp) EndJob(w);
                        break;
                    }
                    case WorkKind.RepairBreach:
                    {
                        w.Progress += work;
                        if (w.Progress >= CivilianRules.BreachCellWork && w.Cells.Count > 0)
                        {
                            w.Progress = 0f;
                            WallUp(w.Cells[0]);
                            w.Cells.RemoveAt(0);
                        }
                        if (w.Cells.Count == 0) EndJob(w);
                        break;
                    }
                }
            }
        }

        /// <summary>Workers for a job: the nearest of the townsfolk who are safe (in a shelter, or in the street nearby).</summary>
        private void SendWorkers(Work w)
        {
            int need = CivilianRules.WorkersPerJob - w.Assigned;
            var pick = new List<(float d, int i)>();
            for (int i = 0; i < CivCount; i++)
            {
                var s = (CivState)CivStates[i];
                float2 at;
                if (s == CivState.Sheltered) at = Shelters[CivShelter[i]].Center;
                else if (s == CivState.Waiting || s == CivState.ToShelter) at = CivPos[i];
                else continue;
                pick.Add((math.distancesq(at, w.Center), i));
            }
            pick.Sort((a, b) => a.d.CompareTo(b.d));
            for (int k = 0; k < pick.Count && need > 0; k++)
            {
                int i = pick[k].i;
                // a worker has to be able to walk there
                if (CivStates[i] == (byte)CivState.Sheltered) LeaveShelter(i, CivState.ToJob);
                else CivStates[i] = (byte)CivState.ToJob;
                if (FieldAtCell(_jobFields, w.Slot, CivPos[i]) == int.MaxValue) { CivStates[i] = (byte)CivState.ToShelter; continue; }
                _civJob[i] = w.Slot;
                w.Assigned++;
                need--;
            }
        }

        private int FieldAtCell(NativeArray<int> field, int slot, float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= W || z >= H) return int.MaxValue;
            return field[slot * W * H + z * W + x];
        }

        /// <summary>An enemy soldier within `radius` (coarse: the blocks of the danger map).</summary>
        private bool EnemyWithin(float2 p, float radius)
        {
            int r = (int)math.ceil(radius / DangerBlock);
            int bx0 = (int)(p.x / DangerBlock), bz0 = (int)(p.y / DangerBlock);
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int bx = bx0 + dx, bz = bz0 + dz;
                if (bx < 0 || bz < 0 || bx >= _dangerW || bz >= _dangerH || _danger[bz * _dangerW + bx] == 0) continue;
                float nx = math.clamp(p.x, bx * DangerBlock, bx * DangerBlock + DangerBlock);
                float nz = math.clamp(p.y, bz * DangerBlock, bz * DangerBlock + DangerBlock);
                if (math.distancesq(new float2(nx, nz), p) <= radius * radius) return true;
            }
            return false;
        }

        // ============================================================ the ground changes

        /// <summary>The barricade is finished: its cells close (whoever stands there steps out).</summary>
        private void RaiseBarricade(Barricade b)
        {
            b.Built = true;
            b.Progress = 1f;
            b.Hp = CivilianRules.BarricadeHp;
            foreach (int c in b.Cells)
            {
                _walk[c] = 0;
                _walkManaged[c] = false;
            }
            GroundChanged();
        }

        /// <summary>A barricade goes (hacked down, or taken away): its cells open.</summary>
        private void TakeDown(Barricade b, bool broken)
        {
            if (b.Gone) return;
            bool wasUp = b.Built;
            b.Gone = true;
            b.Built = false;
            foreach (int c in b.Cells)
            {
                _barricadeAt[c] = -1;
                if (!wasUp) continue;
                _walk[c] = 1;
                _walkManaged[c] = true;
            }
            if (broken) _barricadesBrokenNow.Add(b.Id);
            if (wasUp) GroundChanged();
            else WorksVersion++;
        }

        /// <summary>Nobody standing in the gate's passage (it can shut).</summary>
        private bool GateClear(Structure g)
        {
            foreach (int c in g.Cells)
            {
                int x = c % W, z = c / W;
                for (int j = _head[c]; j >= 0; j = _next[j])
                    if (Alive[j] == 1 && OnWall[j] == 0 && (int)math.floor(Pos[j].x) == x && (int)math.floor(Pos[j].y) == z) return false;
            }
            return true;
        }

        /// <summary>A broken gate is shut again (mended enough).</summary>
        private void Reclose(Structure g)
        {
            g.Broken = false;
            g.Open = g.WantOpen = false;
            foreach (int c in g.Cells)
            {
                _walk[c] = 0;
                _walkManaged[c] = false;
            }
            _repairedGatesNow.Add(g.Id);
            GroundChanged();
        }

        /// <summary>A breached wall cell walled up again: half a wall cell's strength, men can stand on it.</summary>
        private void WallUp(int c)
        {
            if (!IsBreached(c)) return;
            var st = StructureAt(c);
            _breached[c] = false;
            _cellHp[c] = (st != null && st.Kind == Fortification.Tower ? UnitStats.TowerCellHp : UnitStats.WallCellHp) * CivilianRules.BreachRepairHp;
            _walk[c] = 0;
            _walkManaged[c] = false;
            _wallWalk[c] = 1;
            _repairedCellsNow.Add(c);
            GroundChanged();
        }

        /// <summary>Ground opened or closed: every route and field is planned again.</summary>
        private void GroundChanged()
        {
            WalkVersion++;
            WorksVersion++;
            _walkDirty = true;
        }

        /// <summary>The cells next to each standing barricade: soldiers there with nobody to fight hack at it.</summary>
        private void MarkBarricadeAdjacency()
        {
            foreach (var b in Barricades)
            {
                if (!b.Built || b.Gone) continue;
                int id = Structures.Count + b.Id;
                foreach (int c in b.Cells)
                {
                    int x = c % W, z = c / W;
                    MarkAdj(x + 1, z, id); MarkAdj(x - 1, z, id); MarkAdj(x, z + 1, id); MarkAdj(x, z - 1, id);
                }
            }
        }

        /// <summary>Blows at the barricades this step (from the melee job): carts and beams give way quickly.</summary>
        private void HackBarricades(float dt)
        {
            foreach (var b in Barricades)
            {
                if (!b.Built || b.Gone) continue;
                float dmg = _gateDmg[Structures.Count + b.Id];
                if (dmg <= 0f) continue;
                b.Hp -= math.min(dmg * CivilianRules.BarricadeSwordMul, CivilianRules.BarricadeMaxDps * dt);
                if (b.Hp <= 0f) TakeDown(b, true);
            }
        }

        // ============================================================ the attacker's AI

        private bool AnyStandingBarricade(int notTeam)
        {
            foreach (var b in Barricades) if (b.Built && !b.Gone && b.Team != notTeam) return true;
            return false;
        }

        /// <summary>
        /// A barricade between this regiment and the nearest enemy: when the way round is short (DetourFactor), the
        /// usual orders take it; else the regiment marches to the barricade and hacks it down. True = handled here.
        /// </summary>
        private bool AiBreakBarricade(Regiment r)
        {
            if (!AnyStandingBarricade(r.Team)) { _aiBarricade.Remove(r.Id); return false; }
            if (_aiBarricade.TryGetValue(r.Id, out int bid))
            {
                var held = Barricades[bid];
                if (held.Built && !held.Gone)
                {
                    // still standing: keep at it
                    var at = BarricadeAccess(r, held);
                    bool going = (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Hold) && math.distance(r.Destination, at) < 3f;
                    if (!going) OrderMove(r, at, math.normalizesafe(held.Center - at, r.Facing), -1, true);
                    return true;
                }
                _aiBarricade.Remove(r.Id);
            }
            var e = NearestGroundEnemy(r);
            if (e == null) return false;
            var goal = SnapWalkable(e.Centroid);
            int gx = (int)math.floor(goal.x), gz = (int)math.floor(goal.y);
            int ax = (int)math.floor(r.Anchor.x), az = (int)math.floor(r.Anchor.y);
            if (gx < 0 || gz < 0 || gx >= W || gz >= H || ax < 0 || az < 0 || ax >= W || az >= H) return false;
            int dClosed = PathSteps(r, goal);
            if (_walkOpenVersion != WalkVersion)
            {
                _walkOpenVersion = WalkVersion;
                for (int c = 0; c < W * H; c++) _walkOpen[c] = _walk[c];
                foreach (var b in Barricades)
                    if (b.Built && !b.Gone) foreach (int c in b.Cells) _walkOpen[c] = 1;
            }
            new FieldJob { Walk = _walkOpen, Out = _aiScratch, Queue = _queue, Offset = 0, Start = az * W + ax, W = W, H = H }.Run();
            int dOpen = _aiScratch[gz * W + gx];
            if (dOpen == int.MaxValue) return false;
            if (dClosed != int.MaxValue && dClosed <= dOpen * CivilianRules.DetourFactor + CivilianRules.DetourSlack) return false;
            // the way through: from the enemy back down to us; the barricade on it nearest to us
            int cur = gz * W + gx, found = -1;
            for (int guard = 0; guard < W * H && _aiScratch[cur] > 0; guard++)
            {
                int x = cur % W, z = cur / W, v = _aiScratch[cur], next = -1;
                if (x + 1 < W && _aiScratch[cur + 1] == v - 1) next = cur + 1;
                else if (x > 0 && _aiScratch[cur - 1] == v - 1) next = cur - 1;
                else if (z + 1 < H && _aiScratch[cur + W] == v - 1) next = cur + W;
                else if (z > 0 && _aiScratch[cur - W] == v - 1) next = cur - W;
                if (next < 0) break;
                cur = next;
                int b = _barricadeAt[cur];
                if (b >= 0 && Barricades[b].Built && !Barricades[b].Gone && Barricades[b].Team != r.Team) found = b;
            }
            if (found < 0) return false;
            var bar = Barricades[found];
            var access = BarricadeAccess(r, bar);
            if (PathSteps(r, access) == int.MaxValue) return false;
            OrderMove(r, access, math.normalizesafe(bar.Center - access, r.Facing), -1, true);
            _aiBarricade[r.Id] = found;
            return true;
        }
    }
}
