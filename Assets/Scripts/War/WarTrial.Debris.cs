using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>
    /// Bits knocked off by catapult stones (view only, they hurt nobody for now): a stone striking a wall, a tower
    /// or a house breaks a few blocks off its top, they fall, bounce once and lie where they land. Past
    /// MaxDebris lying pieces the oldest are cleared away; fewer stay for good.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Most pieces lying about at once; past it the oldest go.</summary>
        private const int MaxDebris = 700;
        /// <summary>Pieces a stone breaks off each cell it strikes (min, max).</summary>
        private const int DebrisPerHitMin = 2, DebrisPerHitMax = 4;
        /// <summary>A wall cell coming down sheds this many.</summary>
        private const int DebrisPerBreach = 9;
        /// <summary>Gravity (cells / s²; a cell is 2.5 m).</summary>
        private const float DebrisGravity = 6f;

        private enum DebrisKind { Stone, Plaster, Tile }

        private struct Piece
        {
            public Vector3 Pos, Vel, Axis;
            public float Angle, Spin, Size;
            public DebrisKind Kind;
            public bool Resting;
            public int Bounces;
        }

        private readonly List<Piece> _debris = new List<Piece>();
        private Mesh[] _debrisMesh;
        private System.Random _debrisRng = new System.Random(7);

        private void EnsureDebrisMeshes()
        {
            if (_debrisMesh != null) return;
            _debrisMesh = new Mesh[3];
            var cols = new[] { Stone, new Color(0.82f, 0.74f, 0.62f), new Color(0.62f, 0.31f, 0.22f) };
            for (int k = 0; k < 3; k++)
            {
                var b = new SoldierMeshes.Builder();
                if (k == (int)DebrisKind.Tile) b.Box(Vector3.zero, new Vector3(1f, 0.35f, 0.8f), Vector3.zero, cols[k]);
                else
                {
                    b.Box(Vector3.zero, new Vector3(1f, 0.8f, 0.9f), Vector3.zero, cols[k]);
                    b.Box(new Vector3(0.25f, 0.3f, 0.1f), new Vector3(0.5f, 0.4f, 0.5f), new Vector3(20f, 35f, 10f), cols[k] * 0.9f);
                }
                _debrisMesh[k] = b.Build("Debris" + k);
            }
        }

        private void ClearDebris()
        {
            _debris.Clear();
            if (_debrisMesh != null) foreach (var m in _debrisMesh) if (m != null) Destroy(m);
            _debrisMesh = null;
        }

        private float Rand(float a, float b) => a + (float)_debrisRng.NextDouble() * (b - a);

        /// <summary>A stone came down at p: the walls, towers and houses it struck shed a few bits.</summary>
        private void SpawnDebris(float2 p)
        {
            int cx = (int)math.floor(p.x), cz = (int)math.floor(p.y);
            int struck = 0;
            for (int dz = -1; dz <= 1 && struck < 3; dz++)
            for (int dx = -1; dx <= 1 && struck < 3; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x < 0 || z < 0 || x >= _w || z >= _w) continue;
                int c = z * _w + x;
                var cell = new float2(x + 0.5f, z + 0.5f);
                if (math.distance(cell, p) > 1.6f) continue;
                if (!TopOf(c, out float top, out var kind)) continue;
                struck++;
                int n = _debrisRng.Next(DebrisPerHitMin, DebrisPerHitMax + 1);
                for (int k = 0; k < n; k++)
                {
                    var pk = kind;
                    if (kind == DebrisKind.Plaster && k % 2 == 0) pk = DebrisKind.Tile; // a house loses tiles and plaster
                    Throw(cell, p, top, pk, 1f);
                }
            }
        }

        /// <summary>A wall cell came down: a heap of blocks tumbles off it.</summary>
        private void SpawnBreachDebris(int c)
        {
            var cell = new float2(c % _w + 0.5f, c / _w + 0.5f);
            var st = _sim.StructureAt(c);
            float top = st != null ? st.Height : 2.8f;
            for (int k = 0; k < DebrisPerBreach; k++)
                Throw(cell, cell + new float2(Rand(-1f, 1f), Rand(-1f, 1f)), top * Rand(0.3f, 1f), DebrisKind.Stone, 1.3f);
        }

        /// <summary>The top of whatever stands on this cell (a fortification or a house) and what it is made of.</summary>
        private bool TopOf(int c, out float top, out DebrisKind kind)
        {
            top = 0f;
            kind = DebrisKind.Stone;
            var st = _sim.StructureAt(c);
            if (st != null)
            {
                if (_sim.IsBreached(c)) return false;
                top = st.Kind == Fortification.Gate ? 3.2f : st.Height;
                return true;
            }
            if (_city == null || _city.Cells[c] != (byte)CellType.Building) return false;
            int b = _city.BuildingByCell != null ? _city.BuildingByCell[c] : -1;
            var info = b >= 0 && b < _city.Buildings.Count ? _city.Buildings[b] : null;
            float mpc = _city.MetersPerCell > 0f ? _city.MetersPerCell : CityMapService.MetersPerCell;
            top = CityView.HeightCells(info, mpc) * CityView.HeightScale; // as drawn (lowered when zoomed out)
            kind = DebrisKind.Plaster;
            return true;
        }

        /// <summary>A piece flies off the cell's top edge on the side the stone came down, away from the blow.</summary>
        private void Throw(float2 cell, float2 blow, float top, DebrisKind kind, float force)
        {
            var away = math.normalizesafe(cell - blow, new float2(Rand(-1f, 1f), Rand(-1f, 1f)));
            if (math.lengthsq(cell - blow) < 0.04f) away = math.normalizesafe(new float2(Rand(-1f, 1f), Rand(-1f, 1f)), new float2(1f, 0f));
            // off the near edge (towards the blow) so it falls beside the wall, not into it
            var from = cell - away * 0.5f + new float2(Rand(-0.35f, 0.35f), Rand(-0.35f, 0.35f));
            var dir = -away; // knocked back the way the stone came
            if (_debrisRng.NextDouble() < 0.35) dir = away;
            float speed = Rand(0.8f, 2.2f) * force;
            var axis = new Vector3(Rand(-1f, 1f), Rand(-1f, 1f), Rand(-1f, 1f));
            _debris.Add(new Piece
            {
                Pos = new Vector3(from.x, top + Rand(0f, 0.3f), from.y),
                Vel = new Vector3(dir.x * speed, Rand(0.8f, 2.4f) * force, dir.y * speed),
                Axis = axis.sqrMagnitude > 1e-4f ? axis.normalized : Vector3.up,
                Angle = Rand(0f, 360f),
                Spin = Rand(200f, 600f),
                Size = kind == DebrisKind.Tile ? Rand(0.14f, 0.24f) : Rand(0.12f, 0.3f),
                Kind = kind
            });
            // too many lying about: the oldest are cleared away (falling ones are never cut)
            if (_debris.Count > MaxDebris)
            {
                int drop = _debris.Count - MaxDebris;
                for (int i = 0; i < _debris.Count && drop > 0;)
                {
                    if (_debris[i].Resting) { _debris.RemoveAt(i); drop--; }
                    else i++;
                }
            }
        }

        private void StepDebris(float dt)
        {
            if (dt <= 0f) return;
            for (int i = 0; i < _debris.Count; i++)
            {
                var p = _debris[i];
                if (p.Resting) continue;
                p.Vel.y -= DebrisGravity * dt;
                p.Pos += p.Vel * dt;
                p.Angle += p.Spin * dt;
                float floor = p.Size * 0.3f;
                if (p.Pos.y <= floor)
                {
                    p.Pos.y = floor;
                    if (p.Bounces < 1 && p.Vel.y < -1.5f)
                    {
                        p.Bounces++;
                        p.Vel = new Vector3(p.Vel.x * 0.4f, -p.Vel.y * 0.3f, p.Vel.z * 0.4f);
                        p.Spin *= 0.4f;
                    }
                    else
                    {
                        p.Resting = true;
                        p.Vel = Vector3.zero;
                    }
                }
                _debris[i] = p;
            }
        }

        private readonly List<Matrix4x4>[] _debrisBatch = { new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>() };

        private void DrawDebris(RenderParams rp)
        {
            if (_debris.Count == 0) return;
            EnsureDebrisMeshes();
            foreach (var b in _debrisBatch) b.Clear();
            foreach (var p in _debris)
            {
                var batch = _debrisBatch[(int)p.Kind];
                batch.Add(_toWorld * Matrix4x4.TRS(p.Pos, Quaternion.AngleAxis(p.Angle, p.Axis), Vector3.one * p.Size));
                if (batch.Count == 1023)
                {
                    Graphics.RenderMeshInstanced(rp, _debrisMesh[(int)p.Kind], 0, batch);
                    batch.Clear();
                }
            }
            for (int k = 0; k < 3; k++)
                if (_debrisBatch[k].Count > 0) Graphics.RenderMeshInstanced(rp, _debrisMesh[k], 0, _debrisBatch[k]);
        }
    }
}
