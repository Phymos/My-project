using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// The country around a walled town, view only: woods and lone trees and bushes (where a smooth noise says),
    /// fields in strips of crop (wheat with haystacks, green barley, ploughed earth) with a hedge on a side or two.
    /// Kept off the roads and water, away from the walls, the armies, the way from the army to the gate and the
    /// camp. One static mesh. Numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>The noise's feature size (cells): how big a wood or a stretch of fields is.</summary>
        private const float SceneryScale = 46f;
        /// <summary>Noise above this: wood; a tree on this share of the spots there.</summary>
        private const float WoodLevel = 0.64f, WoodFill = 0.5f;
        /// <summary>Noise below this: fields (in blocks of FieldSize cells).</summary>
        private const float FieldLevel = 0.42f;
        private const int FieldSize = 14;
        /// <summary>Elsewhere in the open: a lone tree / a bush on this share of the spots.</summary>
        private const float LoneTree = 0.025f, Bush = 0.03f;
        /// <summary>Kept clear: this near (cells) the walls, the regiments, the army's way to the gate, the camp.</summary>
        private const float ClearOfWalls = 7f, ClearOfArmy = 24f, ClearOfCamp = 42f;

        private GameObject _sceneryGo;
        private Mesh _sceneryMesh;
        private float2? _campMid;

        private static readonly Color Leaf = new Color(0.36f, 0.48f, 0.26f);
        private static readonly Color LeafDark = new Color(0.27f, 0.39f, 0.21f);
        private static readonly Color LeafLight = new Color(0.47f, 0.56f, 0.31f);
        private static readonly Color Bark = new Color(0.36f, 0.27f, 0.19f);
        private static readonly Color Wheat = new Color(0.86f, 0.74f, 0.42f);
        private static readonly Color WheatDark = new Color(0.76f, 0.63f, 0.33f);
        private static readonly Color Barley = new Color(0.56f, 0.63f, 0.36f);
        private static readonly Color Earth = new Color(0.55f, 0.43f, 0.31f);
        private static readonly Color EarthDark = new Color(0.47f, 0.36f, 0.26f);
        private static readonly Color Hay = new Color(0.82f, 0.7f, 0.42f);

        private void BuildScenery()
        {
            if (_sim.TownSide == null || _city == null) return;
            var wallDist = WallDistance((int)ClearOfWalls + 1);
            float2 army = 0f;
            int n = 0;
            foreach (var r in _sim.Regiments) if (r.Team == 1) { army += r.Anchor; n++; }
            if (n > 0) army /= n;
            var plan = _sim.DefensePlans[0];
            float2 gate = plan != null && plan.MainGate >= 0 && plan.MainGate < _sim.Structures.Count ? _sim.Structures[plan.MainGate].Center : army;
            var anchors = new List<float2>();
            foreach (var r in _sim.Regiments) anchors.Add(r.Anchor);

            bool Free(float2 p)
            {
                int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
                if (x < 2 || z < 2 || x >= _w - 2 || z >= _w - 2) return false;
                int c = z * _w + x;
                var t = (CellType)_city.Cells[c];
                bool ground = t == CellType.Ground || t == CellType.Green || (t == CellType.Building && _sim.Walkable(x, z)); // a cleared plot too
                if (!ground || _sim.TownSide[c] || wallDist[c] <= ClearOfWalls) return false;
                if (n > 0 && SegmentDistance(p, army, gate) < ClearOfArmy) return false;
                if (_campMid.HasValue && math.distance(p, _campMid.Value) < ClearOfCamp) return false;
                foreach (var a in anchors) if (math.distancesq(a, p) < ClearOfArmy * ClearOfArmy) return false;
                return true;
            }

            var b = new SoldierMeshes.Builder();
            var rng = new Unity.Mathematics.Random(0x5EEDu);
            // fields first (in blocks), then trees and bushes on what is left
            var taken = new HashSet<int>();
            for (int bz = 0; bz < _w / FieldSize; bz++)
            for (int bx = 0; bx < _w / FieldSize; bx++)
            {
                var mid = new float2((bx + 0.5f) * FieldSize, (bz + 0.5f) * FieldSize);
                if (Noise(mid) > FieldLevel) continue;
                float h = FieldSize * 0.42f;
                if (!Free(mid) || !Free(mid + new float2(h, h)) || !Free(mid - new float2(h, h)) || !Free(mid + new float2(h, -h)) || !Free(mid + new float2(-h, h))) continue;
                Field(b, mid, ref rng);
                taken.Add(bz * 10000 + bx);
            }
            for (int z = 0; z < _w; z += 3)
            for (int x = 0; x < _w; x += 3)
            {
                var p = new float2(x + rng.NextFloat(0f, 3f), z + rng.NextFloat(0f, 3f));
                if (taken.Contains((z / FieldSize) * 10000 + x / FieldSize)) continue;
                float noise = Noise(p);
                float roll = rng.NextFloat();
                if (noise > WoodLevel ? roll < WoodFill : roll < LoneTree)
                {
                    if (Free(p)) Tree(b, new Vector3(p.x, 0f, p.y), rng.NextFloat(0.85f, 1.45f), rng.NextFloat(0f, 90f), ref rng);
                }
                else if (roll < LoneTree + Bush && Free(p))
                    Shrub(b, new Vector3(p.x, 0f, p.y), rng.NextFloat(0.7f, 1.2f), rng.NextFloat(0f, 90f));
            }
            if (b.V.Count == 0) return;
            _sceneryMesh = b.Build("Scenery");
            _sceneryGo = new GameObject("Scenery");
            _sceneryGo.transform.SetParent(_root.transform, false);
            _sceneryGo.AddComponent<MeshFilter>().sharedMesh = _sceneryMesh;
            var mr = _sceneryGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _fortMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
        }

        private void DestroyScenery()
        {
            if (_sceneryMesh != null) Destroy(_sceneryMesh);
            _sceneryMesh = null;
            _sceneryGo = null; // under the root, destroyed with it
            _campMid = null;
        }

        /// <summary>Steps (cells) from the fortifications, counted up to `reach` (int.MaxValue beyond).</summary>
        private int[] WallDistance(int reach)
        {
            int cells = _w * _w;
            var dist = new int[cells];
            for (int i = 0; i < cells; i++) dist[i] = int.MaxValue;
            var q = new Queue<int>();
            if (_city.Fort != null)
                for (int i = 0; i < cells; i++) if (_city.Fort[i] != 0) { dist[i] = 0; q.Enqueue(i); }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int d = dist[c] + 1;
                if (d > reach) continue;
                int x = c % _w, z = c / _w;
                if (x > 0 && dist[c - 1] > d) { dist[c - 1] = d; q.Enqueue(c - 1); }
                if (x < _w - 1 && dist[c + 1] > d) { dist[c + 1] = d; q.Enqueue(c + 1); }
                if (z > 0 && dist[c - _w] > d) { dist[c - _w] = d; q.Enqueue(c - _w); }
                if (z < _w - 1 && dist[c + _w] > d) { dist[c + _w] = d; q.Enqueue(c + _w); }
            }
            return dist;
        }

        private static float SegmentDistance(float2 p, float2 a, float2 b)
        {
            var ab = b - a;
            float t = math.saturate(math.dot(p - a, ab) / math.max(1e-4f, math.lengthsq(ab)));
            return math.distance(p, a + ab * t);
        }

        /// <summary>Smooth value noise in 0..1 (two octaves), the same for the same point.</summary>
        private static float Noise(float2 p)
        {
            return 0.7f * Octave(p / SceneryScale, 17u) + 0.3f * Octave(p / (SceneryScale * 0.4f), 91u);

            static float Octave(float2 q, uint seed)
            {
                var i = math.floor(q);
                var f = q - i;
                f = f * f * (3f - 2f * f);
                float a = Hash(i, seed), b = Hash(i + new float2(1f, 0f), seed), c = Hash(i + new float2(0f, 1f), seed), d = Hash(i + new float2(1f, 1f), seed);
                return math.lerp(math.lerp(a, b, f.x), math.lerp(c, d, f.x), f.y);
            }

            static float Hash(float2 i, uint seed)
            {
                uint h = (uint)(int)i.x * 374761393u + (uint)(int)i.y * 668265263u + seed * 2246822519u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return (h ^ (h >> 16)) / (float)uint.MaxValue;
            }
        }

        /// <summary>A broadleaf tree: a trunk, a crown of three turned blocks in two greens.</summary>
        private static void Tree(SoldierMeshes.Builder b, Vector3 at, float s, float yaw, ref Unity.Mathematics.Random rng)
        {
            b.Box(at + Vector3.up * 0.55f * s, new Vector3(0.22f, 1.1f, 0.22f) * s, new Vector3(0f, yaw, 0f), Bark);
            var crown = rng.NextFloat() < 0.5f ? Leaf : LeafDark;
            b.Box(at + Vector3.up * 1.45f * s, new Vector3(1.5f, 1.0f, 1.5f) * s, new Vector3(0f, yaw, 0f), crown);
            b.Box(at + Vector3.up * 1.55f * s, new Vector3(1.25f, 1.05f, 1.25f) * s, new Vector3(0f, yaw + 45f, 0f), crown == Leaf ? LeafDark : Leaf);
            b.Box(at + Vector3.up * 2.15f * s, new Vector3(0.9f, 0.6f, 0.9f) * s, new Vector3(0f, yaw + 20f, 0f), LeafLight);
        }

        /// <summary>A bush: two low turned blocks.</summary>
        private static void Shrub(SoldierMeshes.Builder b, Vector3 at, float s, float yaw)
        {
            b.Box(at + Vector3.up * 0.25f * s, new Vector3(0.9f, 0.5f, 0.8f) * s, new Vector3(0f, yaw, 0f), LeafDark);
            b.Box(at + Vector3.up * 0.4f * s, new Vector3(0.6f, 0.35f, 0.6f) * s, new Vector3(0f, yaw + 40f, 0f), Leaf);
        }

        /// <summary>A field: strips of one crop across a block (turned a little), haystacks on wheat, a hedge on a side or two.</summary>
        private static void Field(SoldierMeshes.Builder b, float2 mid, ref Unity.Mathematics.Random rng)
        {
            float yaw = rng.NextFloat(-25f, 25f);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            float size = FieldSize * 0.97f; // the next field almost touching: a patchwork
            int kind = rng.NextInt(3); // 0 wheat, 1 barley, 2 ploughed
            var a = kind == 0 ? Wheat : kind == 1 ? Barley : Earth;
            var c = kind == 0 ? WheatDark : kind == 1 ? Color.Lerp(Barley, LeafDark, 0.35f) : EarthDark;
            var at = new Vector3(mid.x, 0f, mid.y);
            const int strips = 8;
            for (int k = 0; k < strips; k++)
            {
                float off = (k - (strips - 1) * 0.5f) * size / strips;
                float hgt = kind == 2 ? 0.04f : 0.12f;
                b.Box(at + rot * new Vector3(off, hgt * 0.5f, 0f), new Vector3(size / strips * 0.92f, hgt, size), new Vector3(0f, yaw, 0f), k % 2 == 0 ? a : c);
            }
            if (kind == 0)
                for (int k = 0; k < 3; k++)
                {
                    var p = at + rot * new Vector3(rng.NextFloat(-size * 0.35f, size * 0.35f), 0f, rng.NextFloat(-size * 0.35f, size * 0.35f));
                    b.Box(p + Vector3.up * 0.35f, new Vector3(0.75f, 0.7f, 0.75f), new Vector3(0f, rng.NextFloat(0f, 90f), 0f), Hay);
                    b.Box(p + Vector3.up * 0.8f, new Vector3(0.45f, 0.35f, 0.45f), new Vector3(0f, rng.NextFloat(0f, 90f), 0f), Hay);
                }
            // a hedge along one side, sometimes two
            int sides = rng.NextInt(1, 3);
            for (int k = 0; k < sides; k++)
            {
                var dir = k == 0 ? new Vector3(size * 0.5f + 0.4f, 0f, 0f) : new Vector3(0f, 0f, size * 0.5f + 0.4f);
                var len = k == 0 ? new Vector3(0.5f, 0.55f, size) : new Vector3(size, 0.55f, 0.5f);
                b.Box(at + rot * dir + Vector3.up * 0.27f, len, new Vector3(0f, yaw, 0f), LeafDark);
            }
        }
    }
}
