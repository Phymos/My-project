using System.Collections.Generic;
using HordeSimulator.Map;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// What makes the siege look full. The town watch: real men along every stretch of wall from the start (a few
    /// regiments, one per sector of the ring; WarSim.Watch). Banners on towers and gates (drawn with the walls). The
    /// attackers' camp behind their army, view only: ridge tents, a round pavilion with standards, fires with a pot
    /// on a tripod, carts, barrels and spear racks. Numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>A watchman every this many wall places (three places a cell).</summary>
        private const int WatchEvery = 8;
        /// <summary>The ring of walls is watched by this many regiments (by direction from the town's middle).</summary>
        private const int WatchSectors = 8;
        /// <summary>The camp: rows x tents a row, this far apart (cells), this far (cells) behind the attackers' army.</summary>
        private const int CampRows = 6, CampCols = 9;
        private const float CampSpacing = 7f, CampBehind = 38f;

        private GameObject _campGo;
        private Mesh _campMesh;

        private static readonly Color Canvas = new Color(0.86f, 0.82f, 0.72f);
        private static readonly Color CanvasDark = new Color(0.74f, 0.69f, 0.58f);
        private static readonly Color Ember = new Color(1f, 0.55f, 0.15f);
        private static readonly Color Ash = new Color(0.32f, 0.3f, 0.28f);
        private static readonly Color Pole = new Color(0.36f, 0.26f, 0.17f);
        private static readonly Color Iron = new Color(0.22f, 0.22f, 0.24f);

        // ================================================================== the watch

        /// <summary>
        /// Before Build: every few places along the defenders' walls and towers, grouped by direction from the town's
        /// middle into a few regiments of spearmen, each facing out over its stretch.
        /// </summary>
        private void SetupWatch()
        {
            var plan = _sim.DefensePlans[0];
            var sectors = new List<(int st, int slot)>[WatchSectors];
            var sums = new float2[WatchSectors];
            for (int k = 0; k < WatchSectors; k++) sectors[k] = new List<(int, int)>();
            foreach (var st in _sim.Structures)
            {
                if (st.Team != 0 || st.Kind == Fortification.Gate || st.Slots == null) continue;
                for (int k = 0; k < st.Slots.Length; k += WatchEvery)
                {
                    var d = st.Slots[k] - plan.TownCenter;
                    float a = math.atan2(d.y, d.x) + math.PI;
                    int sec = math.clamp((int)(a / (2f * math.PI) * WatchSectors), 0, WatchSectors - 1);
                    sectors[sec].Add((st.Id, k));
                    sums[sec] += st.Slots[k];
                }
            }
            for (int s = 0; s < WatchSectors; s++)
            {
                if (sectors[s].Count == 0) continue;
                var mid = sums[s] / sectors[s].Count;
                var inward = math.normalizesafe(plan.TownCenter - mid, new float2(0f, 1f));
                // on the town side of the wall (snapped to any open ground it could stand outside a gate, and its
                // men would come down from the wall there, among the enemy)
                var anchor = _sim.SnapInTown(mid + inward * 6f);
                _sim.AddWatch(0, UnitType.Spear, sectors[s], anchor, -inward);
            }
        }

        // ================================================================== the camp

        private void CreateAmbience()
        {
            BuildCamp();
            BuildScenery(); // the country around (WarTrial.Scenery), kept clear of the camp
            SetupCover();   // its woods hide men (WarTrial.Fog)
        }

        private void DestroyAmbience()
        {
            if (_campMesh != null) Destroy(_campMesh);
            _campMesh = null;
            DestroyScenery();
            _campGo = null; // under the root, destroyed with it
        }

        /// <summary>A pole and a cloth of the side's colour (towers, gates, the camp's standards).</summary>
        private static void Flag(SoldierMeshes.Builder b, Vector3 foot, float height, Color colour, float size = 1f)
        {
            b.Box(foot + Vector3.up * height * 0.5f, new Vector3(0.07f, height, 0.07f), Vector3.zero, Pole);
            b.Box(foot + new Vector3(0.36f * size, height - 0.3f * size, 0f), new Vector3(0.7f * size, 0.45f * size, 0.04f), Vector3.zero, colour);
            b.Box(foot + new Vector3(0.72f * size, height - 0.42f * size, 0f), new Vector3(0.16f * size, 0.2f * size, 0.04f), new Vector3(0f, 0f, 20f), colour); // the tail
        }

        /// <summary>
        /// The attackers' camp, behind their army on the side away from the gate: rows of tents with a stripe of
        /// their colour, fires between them, carts and stores, the commander's pavilion in the middle. Only on
        /// open ground outside the walls.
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
            // behind the army if there is room (not off the map), else beside it
            var mid = c + back * CampBehind;
            int bestRoom = -1;
            foreach (var cand in new[] { c + back * CampBehind, c + side * 90f, c - side * 90f, c + back * CampBehind * 0.5f + side * 60f, c + back * CampBehind * 0.5f - side * 60f })
            {
                int room = 0;
                for (int row = 0; row < CampRows; row++)
                for (int col = 0; col < CampCols; col++)
                    if (OpenOutside(cand + back * (row * CampSpacing) + side * ((col - (CampCols - 1) * 0.5f) * CampSpacing), 2)) room++;
                if (room > bestRoom) { bestRoom = room; mid = cand; }
            }
            float yaw = math.degrees(math.atan2(back.x, back.y));
            _campMid = mid + back * (CampRows - 1) * CampSpacing * 0.5f; // the scenery keeps off it
            var stripe = Color.Lerp(TeamColor[1], Canvas, 0.25f);
            var b = new SoldierMeshes.Builder();
            int placed = 0;
            for (int row = 0; row < CampRows; row++)
            for (int col = 0; col < CampCols; col++)
            {
                int h = row * 7919 + col * 104729;
                var p = mid + back * (row * CampSpacing) + side * ((col - (CampCols - 1) * 0.5f) * CampSpacing)
                        + new float2((h % 7 - 3) * 0.3f, (h % 5 - 2) * 0.3f);
                bool great = row == CampRows / 2 && col == CampCols / 2;
                if (!OpenOutside(p, great ? 4 : 2)) continue;
                var at = new Vector3(p.x, 0f, p.y);
                float y = yaw + (h % 3 - 1) * 8f;
                if (great) Pavilion(b, at, yaw, stripe);
                else if ((row + col) % 4 == 3) Fire(b, at, h);
                else if ((row * 3 + col) % 11 == 5) Cart(b, at, yaw + h % 40 - 20);
                else
                {
                    Tent(b, at, y, stripe, 1f + (h % 4) * 0.08f);
                    // what stands about the tents: barrels, a rack of spears
                    var rot = Quaternion.Euler(0f, y, 0f);
                    if (h % 5 == 1) Barrels(b, at + rot * new Vector3(1.4f, 0f, 0.6f), h);
                    else if (h % 5 == 3) SpearRack(b, at + rot * new Vector3(-1.5f, 0f, -0.4f), y + 90f);
                }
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

        /// <summary>Open ground outside the walls around p (radius in cells), and no regiment standing there.</summary>
        private bool OpenOutside(float2 p, int r)
        {
            foreach (var reg in _sim.Regiments)
                if (reg.Alive > 0 && math.distancesq(reg.Anchor, p) < 18f * 18f) return false;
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

        /// <summary>
        /// A ridge tent: two sheets of canvas leaning in to the ridge (an A, not a V), triangular ends stepped in
        /// three, the ridge pole out past them with a stripe of the side's colour, an open door, guy ropes and pegs.
        /// </summary>
        private static void Tent(SoldierMeshes.Builder b, Vector3 at, float yaw, Color stripe, float scale)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            const float lean = 35f;
            float sheet = 1.3f * scale, len = 2.4f * scale;
            float half = Mathf.Sin(lean * Mathf.Deg2Rad) * sheet * 0.5f;  // how far out each sheet's middle sits
            float ridge = Mathf.Cos(lean * Mathf.Deg2Rad) * sheet;        // the ridge's height
            // a sheet's top leans towards the middle: the right one turns +z, the left one -z
            b.Box(at + rot * new Vector3(half, ridge * 0.5f, 0f), new Vector3(0.05f, sheet, len), new Vector3(0f, yaw, lean), Canvas);
            b.Box(at + rot * new Vector3(-half, ridge * 0.5f, 0f), new Vector3(0.05f, sheet, len), new Vector3(0f, yaw, -lean), CanvasDark);
            // the ends: a triangle in thin steps each (the front one has the door open in it)
            const int steps = 8;
            for (int e = -1; e <= 1; e += 2)
            for (int k = 0; k < steps; k++)
            {
                float hgt = ridge * (k + 0.5f) / steps;
                float wid = 2f * half * 2f * (1f - (k + 0.5f) / steps);
                var col = e > 0 && k < 3 ? Ash : CanvasDark; // the dark doorway at the bottom of the front
                b.Box(at + rot * new Vector3(0f, hgt, e * len * 0.5f), new Vector3(wid, ridge / steps + 0.01f, 0.04f), new Vector3(0f, yaw, 0f), col);
            }
            b.Box(at + rot * new Vector3(0f, ridge + 0.03f, 0f), new Vector3(0.07f, 0.07f, len + 0.4f * scale), new Vector3(0f, yaw, 0f), Pole);
            b.Box(at + rot * new Vector3(0f, ridge + 0.05f, 0f), new Vector3(0.16f, 0.05f, len * 0.98f), new Vector3(0f, yaw, 0f), stripe);
            // guy ropes from the ridge's ends down to pegs, and the pegs
            for (int e = -1; e <= 1; e += 2)
            {
                var top = new Vector3(0f, ridge, e * (len * 0.5f + 0.2f * scale));
                var peg = new Vector3(0f, 0.05f, e * (len * 0.5f + 1.0f * scale));
                var mid = (top + peg) * 0.5f;
                float l = (top - peg).magnitude;
                float tilt = Mathf.Atan2(top.y - peg.y, Mathf.Abs(top.z - peg.z)) * Mathf.Rad2Deg;
                b.Box(at + rot * mid, new Vector3(0.02f, 0.02f, l), new Vector3(e * tilt, yaw, 0f), Pole);
                b.Box(at + rot * peg, new Vector3(0.08f, 0.14f, 0.08f), new Vector3(0f, yaw, 0f), Pole);
            }
        }

        /// <summary>
        /// The commander's pavilion: a round wall of panels in canvas and the side's colour by turns, a cone of a
        /// roof stepped up in rings, a scalloped valance at the eaves, the pole through the top with a banner, and
        /// two great standards before the door.
        /// </summary>
        private static void Pavilion(SoldierMeshes.Builder b, Vector3 at, float yaw, Color stripe)
        {
            const int panels = 14;
            const float radius = 2.2f, wall = 2.0f;
            for (int k = 0; k < panels; k++)
            {
                float a = (k + 0.5f) / panels * 360f;
                var dir = Quaternion.Euler(0f, a + yaw, 0f);
                var col = k % 2 == 0 ? Canvas : stripe;
                if (k == 0) col = Ash; // the door
                b.Box(at + dir * new Vector3(0f, wall * 0.5f, radius), new Vector3(2f * Mathf.PI * radius / panels + 0.04f, wall, 0.06f), new Vector3(0f, a + yaw, 0f), col);
                // the valance: a little scallop under the eave on every panel
                b.Box(at + dir * new Vector3(0f, wall - 0.05f, radius + 0.06f), new Vector3(0.55f, 0.22f, 0.04f), new Vector3(0f, a + yaw, 0f), TeamColor[1]);
            }
            // the roof: a cone of thin octagon rings, each a little smaller and higher (eaves out past the wall)
            const int rings = 14;
            for (int k = 0; k < rings; k++)
            {
                float f = 1.05f - k / (float)rings;
                float y = wall + 0.08f + k * 0.13f;
                var col = k == 0 ? TeamColor[1] : Canvas;
                for (int q = 0; q < 2; q++)
                    b.Box(at + Vector3.up * y, new Vector3(radius * 2.2f * f, 0.15f, radius * 2.2f * f * 0.42f), new Vector3(0f, yaw + q * 90f, 0f), col);
                for (int q = 0; q < 2; q++)
                    b.Box(at + Vector3.up * y, new Vector3(radius * 2.2f * f, 0.15f, radius * 2.2f * f * 0.42f), new Vector3(0f, yaw + 45f + q * 90f, 0f), col);
            }
            Flag(b, at + Vector3.up * (wall + 0.08f + rings * 0.13f - 0.1f), 1.6f, TeamColor[1], 1.1f);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Flag(b, at + rot * new Vector3(1.4f, 0f, radius + 1.4f), 4.2f, TeamColor[1], 1.5f);
            Flag(b, at + rot * new Vector3(-1.4f, 0f, radius + 1.4f), 4.2f, TeamColor[1], 1.5f);
        }

        /// <summary>A camp fire: logs leaning together over the embers in a ring of stones, a pot hung from a tripod, logs to sit on.</summary>
        private static void Fire(SoldierMeshes.Builder b, Vector3 at, int h)
        {
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f;
                b.Box(at + new Vector3(Mathf.Cos(a) * 0.55f, 0.07f, Mathf.Sin(a) * 0.55f), new Vector3(0.2f, 0.14f, 0.2f), new Vector3(0f, k * 37f, 0f), Ash);
            }
            b.Box(at + Vector3.up * 0.1f, new Vector3(0.6f, 0.12f, 0.6f), new Vector3(0f, 20f, 0f), Ember);
            for (int k = 0; k < 4; k++)
            {
                // a log leaning in to the middle: its top over the fire
                float a = k * 90f + 20f;
                var dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                var lean = Quaternion.AngleAxis(-28f, Vector3.Cross(Vector3.up, dir)) * Quaternion.Euler(0f, a, 0f);
                b.Box(at + dir * 0.18f + Vector3.up * 0.3f, new Vector3(0.09f, 0.7f, 0.09f), lean.eulerAngles, Pole);
            }
            // the tripod and the pot
            for (int k = 0; k < 3; k++)
            {
                float a = k * 120f;
                var dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                var lean = Quaternion.AngleAxis(-18f, Vector3.Cross(Vector3.up, dir)) * Quaternion.Euler(0f, a, 0f);
                b.Box(at + dir * 0.35f + Vector3.up * 0.6f, new Vector3(0.05f, 1.25f, 0.05f), lean.eulerAngles, Pole);
            }
            b.Box(at + Vector3.up * 0.62f, new Vector3(0.3f, 0.24f, 0.3f), new Vector3(0f, 45f, 0f), Iron);
            // logs to sit on, two of them
            float s = h % 90;
            b.Box(at + Quaternion.Euler(0f, s, 0f) * new Vector3(1.3f, 0.12f, 0f), new Vector3(0.25f, 0.24f, 1.1f), new Vector3(0f, s, 0f), Pole);
            b.Box(at + Quaternion.Euler(0f, s + 140f, 0f) * new Vector3(1.3f, 0.12f, 0f), new Vector3(0.25f, 0.24f, 1.1f), new Vector3(0f, s + 140f, 0f), Pole);
        }

        /// <summary>A supply cart: a bed with side boards, two spoked wheels on an axle, shafts, barrels and sacks on it.</summary>
        private static void Cart(SoldierMeshes.Builder b, Vector3 at, float yaw)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            b.Box(at + rot * new Vector3(0f, 0.6f, 0f), new Vector3(1.1f, 0.1f, 2.0f), new Vector3(0f, yaw, 0f), OldWood);
            b.Box(at + rot * new Vector3(0.55f, 0.78f, 0f), new Vector3(0.05f, 0.3f, 2.0f), new Vector3(0f, yaw, 0f), FreshWood);
            b.Box(at + rot * new Vector3(-0.55f, 0.78f, 0f), new Vector3(0.05f, 0.3f, 2.0f), new Vector3(0f, yaw, 0f), FreshWood);
            b.Box(at + rot * new Vector3(0f, 0.42f, -0.2f), new Vector3(1.5f, 0.07f, 0.07f), new Vector3(0f, yaw, 0f), Pole); // the axle
            for (int e = -1; e <= 1; e += 2)
            {
                var hub = at + rot * new Vector3(e * 0.68f, 0.42f, -0.2f);
                for (int k = 0; k < 4; k++) // spokes and the rim, a cross of boards turned about the axle
                    b.Box(hub, new Vector3(0.05f, 0.84f, 0.1f), new Vector3(k * 45f, yaw, 0f), k % 2 == 0 ? OldWood : Pole);
                b.Box(hub, new Vector3(0.09f, 0.14f, 0.14f), new Vector3(0f, yaw, 0f), Iron);
            }
            b.Box(at + rot * new Vector3(0.25f, 0.34f, 1.6f), new Vector3(0.06f, 0.06f, 1.4f), new Vector3(-12f, yaw, 0f), Pole); // the shafts
            b.Box(at + rot * new Vector3(-0.25f, 0.34f, 1.6f), new Vector3(0.06f, 0.06f, 1.4f), new Vector3(-12f, yaw, 0f), Pole);
            Barrel(b, at + rot * new Vector3(0.25f, 0.65f, -0.5f), 0.55f);
            Barrel(b, at + rot * new Vector3(-0.25f, 0.65f, -0.5f), 0.55f);
            b.Box(at + rot * new Vector3(0f, 0.82f, 0.45f), new Vector3(0.8f, 0.36f, 0.7f), new Vector3(0f, yaw + 8f, 0f), Cloth);
        }

        /// <summary>A barrel standing: a few turned boards make it round, iron hoops.</summary>
        private static void Barrel(SoldierMeshes.Builder b, Vector3 foot, float height)
        {
            for (int k = 0; k < 3; k++)
                b.Box(foot + Vector3.up * height * 0.5f, new Vector3(0.36f, height, 0.36f), new Vector3(0f, k * 30f, 0f), k == 1 ? FreshWood : OldWood);
            b.Box(foot + Vector3.up * height * 0.25f, new Vector3(0.4f, 0.04f, 0.4f), new Vector3(0f, 15f, 0f), Iron);
            b.Box(foot + Vector3.up * height * 0.75f, new Vector3(0.4f, 0.04f, 0.4f), new Vector3(0f, 15f, 0f), Iron);
        }

        private static void Barrels(SoldierMeshes.Builder b, Vector3 at, int h)
        {
            Barrel(b, at, 0.6f);
            Barrel(b, at + new Vector3(0.42f, 0f, 0.1f), 0.6f);
            Barrel(b, at + new Vector3(0.2f, 0f, -0.38f), 0.6f);
            if (h % 2 == 0) Barrel(b, at + new Vector3(0.2f, 0.6f, -0.1f), 0.6f);
        }

        /// <summary>A rack of spears: two trestles, a bar, the spears leaning on it.</summary>
        private static void SpearRack(SoldierMeshes.Builder b, Vector3 at, float yaw)
        {
            var rot = Quaternion.Euler(0f, yaw, 0f);
            b.Box(at + rot * new Vector3(-0.8f, 0.45f, 0f), new Vector3(0.07f, 0.9f, 0.07f), new Vector3(0f, yaw, 0f), Pole);
            b.Box(at + rot * new Vector3(0.8f, 0.45f, 0f), new Vector3(0.07f, 0.9f, 0.07f), new Vector3(0f, yaw, 0f), Pole);
            b.Box(at + rot * new Vector3(0f, 0.88f, 0f), new Vector3(1.7f, 0.06f, 0.06f), new Vector3(0f, yaw, 0f), Pole);
            for (int k = 0; k < 6; k++)
            {
                var foot = new Vector3(-0.7f + k * 0.28f, 0.95f, 0.28f);
                b.Box(at + rot * foot, new Vector3(0.035f, 1.9f, 0.035f), new Vector3(-14f, yaw, 0f), Pole);
                b.Box(at + rot * (foot + new Vector3(0f, 0.95f, -0.23f)), new Vector3(0.06f, 0.16f, 0.03f), new Vector3(-14f, yaw, 0f), Iron); // the head
            }
        }
    }
}
