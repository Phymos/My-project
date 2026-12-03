using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// What makes the siege look full (view only, none of it fights): sentries along every stretch of wall where no
    /// regiment stands (gone when one takes the place or the wall falls), banners on the towers and gates, and the
    /// attackers' camp behind their army: tents, fires, carts and standards. Numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>A sentry every this many wall places (three places a cell).</summary>
        private const int SentryEvery = 4;
        /// <summary>The camp: rows x tents a row, this far apart (cells), this far (cells) behind the attackers' army.</summary>
        private const int CampRows = 6, CampCols = 9;
        private const float CampSpacing = 7f, CampBehind = 38f;

        private struct Sentry
        {
            public WarSim.Structure St;
            public int Slot, Cell;
            public Matrix4x4 M;
        }

        private readonly List<Sentry> _sentries = new List<Sentry>();
        private readonly List<Matrix4x4> _sentryBatch = new List<Matrix4x4>(1023);
        private GameObject _campGo;
        private Mesh _campMesh;

        private static readonly Color Canvas = new Color(0.86f, 0.82f, 0.72f);
        private static readonly Color CanvasDark = new Color(0.7f, 0.65f, 0.55f);
        private static readonly Color Ember = new Color(1f, 0.55f, 0.15f);
        private static readonly Color Ash = new Color(0.32f, 0.3f, 0.28f);
        private static readonly Color Pole = new Color(0.36f, 0.26f, 0.17f);

        private void CreateAmbience()
        {
            BuildSentries();
            BuildCamp();
        }

        private void DestroyAmbience()
        {
            _sentries.Clear();
            if (_campMesh != null) Destroy(_campMesh);
            _campMesh = null;
            _campGo = null; // under the root, destroyed with it
        }

        /// <summary>Every few places along the defenders' walls and towers, facing out of the town.</summary>
        private void BuildSentries()
        {
            _sentries.Clear();
            var plan = _sim.DefensePlans[0];
            foreach (var st in _sim.Structures)
            {
                if (st.Kind == Fortification.Gate || st.Slots == null) continue;
                for (int k = 0; k < st.Slots.Length; k += SentryEvery)
                {
                    var p = st.Slots[k];
                    var away = plan != null ? math.normalizesafe(p - plan.TownCenter, new float2(0f, 1f)) : new float2(0f, 1f);
                    int cell = (int)math.floor(p.y) * _w + (int)math.floor(p.x);
                    var at = new Vector3(p.x + _worldOff.x, st.Height, p.y + _worldOff.z);
                    _sentries.Add(new Sentry { St = st, Slot = k, Cell = cell, M = Matrix4x4.TRS(at, Quaternion.LookRotation(new Vector3(away.x, 0f, away.y)), Vector3.one) });
                }
            }
        }

        /// <summary>The sentries still at their places (a regiment there, or the wall down: not drawn), in view.</summary>
        private void DrawSentries(RenderParams rp)
        {
            if (_sentries.Count == 0) return;
            ViewRect(out var lo, out var hi);
            _sentryBatch.Clear();
            int team = -1;
            foreach (var s in _sentries)
            {
                if (s.St.SlotOwner == null || s.St.SlotOwner[s.Slot] >= 0 || _sim.IsBreached(s.Cell)) continue;
                var p = s.St.Slots[s.Slot];
                if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y) continue;
                team = s.St.Team;
                _sentryBatch.Add(s.M);
                if (_sentryBatch.Count == 1023) { Graphics.RenderMeshInstanced(rp, _soldierMesh[team, (int)SoldierMeshes.Look.SpearUp], 0, _sentryBatch); _sentryBatch.Clear(); }
            }
            if (_sentryBatch.Count > 0) Graphics.RenderMeshInstanced(rp, _soldierMesh[team, (int)SoldierMeshes.Look.SpearUp], 0, _sentryBatch);
        }

        /// <summary>A pole and a cloth of the side's colour (towers, gates, the camp's standards).</summary>
        private static void Flag(SoldierMeshes.Builder b, Vector3 foot, float height, Color colour, float size = 1f)
        {
            b.Box(foot + Vector3.up * height * 0.5f, new Vector3(0.07f, height, 0.07f), Vector3.zero, Pole);
            b.Box(foot + new Vector3(0.36f * size, height - 0.3f * size, 0f), new Vector3(0.7f * size, 0.45f * size, 0.04f), Vector3.zero, colour);
        }

        /// <summary>
        /// The attackers' camp, behind their army on the side away from the gate: rows of tents with a stripe of
        /// their colour, fires between them, carts, a great tent with standards. Only on open ground outside the walls.
        /// </summary>
        private void BuildCamp()
        {
            float2 c = 0f;
            int n = 0;
            foreach (var r in _sim.Regiments) if (r.Team == 1) { c += r.Anchor; n++; }
            if (n == 0) return;
            c /= n;
            var plan = _sim.DefensePlans[0];
            float2 gate = plan != null && plan.MainGate >= 0 && plan.MainGate < _sim.Structures.Count ? _sim.Structures[plan.MainGate].Center : new float2(_w * 0.5f);
            var back = math.normalizesafe(c - gate, new float2(0f, -1f));
            var side = new float2(-back.y, back.x);
            var mid = c + back * CampBehind;
            float yaw = math.degrees(math.atan2(back.x, back.y));
            var stripe = Color.Lerp(TeamColor[1], Canvas, 0.25f);
            var b = new SoldierMeshes.Builder();
            int placed = 0;
            for (int row = 0; row < CampRows; row++)
            for (int col = 0; col < CampCols; col++)
            {
                int h = row * 7919 + col * 104729;
                var p = mid + back * (row * CampSpacing) + side * ((col - (CampCols - 1) * 0.5f) * CampSpacing)
                        + new float2((h % 7 - 3) * 0.3f, (h % 5 - 2) * 0.3f);
                if (!OpenOutside(p, 2)) continue;
                var at = new Vector3(p.x, 0f, p.y);
                bool great = row == CampRows / 2 && col == CampCols / 2;
                if (great) GreatTent(b, at, yaw, stripe);
                else if ((row + col) % 4 == 3) Fire(b, at);
                else if ((row * 3 + col) % 11 == 5) Cart(b, at, yaw + h % 40 - 20);
                else Tent(b, at, yaw + (h % 3 - 1) * 8f, stripe, 1f + (h % 4) * 0.08f);
                placed++;
            }
            if (placed == 0) return;
            _campMesh = b.Build("Camp");
            _campGo = new GameObject("Camp");
            _campGo.transform.SetParent(_root.transform, false);
            _campGo.AddComponent<MeshFilter>().sharedMesh = _campMesh;
            var mr = _campGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _fortMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
        }

        /// <summary>Open ground outside the walls around p (radius in cells).</summary>
        private bool OpenOutside(float2 p, int r)
        {
            for (int dz = -r; dz <= r; dz++)
            for (int dx = -r; dx <= r; dx++)
            {
                int x = (int)math.floor(p.x) + dx, z = (int)math.floor(p.y) + dz;
                if (x < 1 || z < 1 || x >= _w - 1 || z >= _w - 1) return false;
                if (!_sim.Walkable(x, z)) return false;
                if (_sim.TownSide != null && _sim.TownSide[z * _w + x]) return false;
            }
            return true;
        }

        /// <summary>A ridge tent: two sloping sheets of canvas, a coloured stripe along the ridge, a dark doorway.</summary>
        private static void Tent(SoldierMeshes.Builder b, Vector3 at, float yaw, Color stripe, float scale)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            var right = rot * Vector3.right;
            float w = 0.75f * scale, len = 2.4f * scale, hgt = 1.05f * scale;
            b.Box(at + right * w * 0.5f + Vector3.up * hgt * 0.5f, new Vector3(0.06f, hgt * 1.25f, len), new Vector3(0f, yaw, -35f), Canvas);
            b.Box(at - right * w * 0.5f + Vector3.up * hgt * 0.5f, new Vector3(0.06f, hgt * 1.25f, len), new Vector3(0f, yaw, 35f), CanvasDark);
            b.Box(at + Vector3.up * (hgt + 0.02f), new Vector3(0.14f, 0.08f, len * 1.02f), new Vector3(0f, yaw, 0f), stripe);
            b.Box(at + rot * new Vector3(0f, 0.35f * scale, len * 0.5f), new Vector3(0.35f * scale, 0.7f * scale, 0.03f), new Vector3(0f, yaw, 0f), Ash);
        }

        /// <summary>The commander's great tent, square and tall, standards at its corners.</summary>
        private void GreatTent(SoldierMeshes.Builder b, Vector3 at, float yaw, Color stripe)
        {
            b.Box(at + Vector3.up * 1.0f, new Vector3(3.2f, 2.0f, 3.2f), new Vector3(0f, yaw, 0f), Canvas);
            b.Box(at + Vector3.up * 2.25f, new Vector3(2.6f, 0.5f, 2.6f), new Vector3(0f, yaw + 45f, 0f), stripe);
            b.Box(at + Vector3.up * 2.65f, new Vector3(1.4f, 0.35f, 1.4f), new Vector3(0f, yaw, 0f), Canvas);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            foreach (var corner in new[] { new Vector3(2f, 0f, 2f), new Vector3(-2f, 0f, 2f), new Vector3(2f, 0f, -2f), new Vector3(-2f, 0f, -2f) })
                Flag(b, at + rot * corner, 3.6f, TeamColor[1], 1.3f);
        }

        /// <summary>A camp fire: a ring of stones, logs, the embers glowing.</summary>
        private static void Fire(SoldierMeshes.Builder b, Vector3 at)
        {
            for (int k = 0; k < 6; k++)
            {
                float a = k * Mathf.PI / 3f;
                b.Box(at + new Vector3(Mathf.Cos(a) * 0.5f, 0.08f, Mathf.Sin(a) * 0.5f), new Vector3(0.22f, 0.16f, 0.22f), new Vector3(0f, k * 30f, 0f), Ash);
            }
            b.Box(at + Vector3.up * 0.12f, new Vector3(0.7f, 0.1f, 0.12f), new Vector3(0f, 30f, 0f), Pole);
            b.Box(at + Vector3.up * 0.12f, new Vector3(0.7f, 0.1f, 0.12f), new Vector3(0f, -40f, 0f), Pole);
            b.Box(at + Vector3.up * 0.22f, new Vector3(0.38f, 0.22f, 0.38f), new Vector3(0f, 20f, 0f), Ember);
        }

        /// <summary>A supply cart: a bed of planks, two wheels, sacks on it.</summary>
        private static void Cart(SoldierMeshes.Builder b, Vector3 at, float yaw)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            b.Box(at + Vector3.up * 0.55f, new Vector3(1.1f, 0.12f, 2.0f), new Vector3(0f, yaw, 0f), OldWood);
            b.Box(at + rot * new Vector3(0.6f, 0.4f, 0f), new Vector3(0.08f, 0.8f, 0.8f), new Vector3(0f, yaw, 0f), Pole);
            b.Box(at + rot * new Vector3(-0.6f, 0.4f, 0f), new Vector3(0.08f, 0.8f, 0.8f), new Vector3(0f, yaw, 0f), Pole);
            b.Box(at + rot * new Vector3(0f, 0.8f, 0.3f), new Vector3(0.8f, 0.4f, 0.6f), new Vector3(0f, yaw, 0f), Cloth);
            b.Box(at + rot * new Vector3(0f, 0.3f, 1.5f), new Vector3(0.06f, 0.06f, 1.2f), new Vector3(0f, yaw, 0f), Pole); // the shafts
        }
    }
}
