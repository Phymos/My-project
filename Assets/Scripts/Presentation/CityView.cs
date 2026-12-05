using System.Collections.Generic;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Block-style city: every building's cells are split into row runs, equal runs of consecutive rows
    /// are merged into rectangles and every rectangle becomes a box HeightMeters / 2.5 cells tall.
    /// Meshes use 32-bit indices, one material per building kind, at most <see cref="MaxVerticesPerMesh"/>
    /// vertices each. The whole map is drawn in full-map cells under a root shifted by −WindowMin
    /// (grid == world coordinates). Runs are also cut at the window border, so every box is either inside
    /// the current wave's window or outside it; outside boxes use a darkened material (the ground outside
    /// is darkened flat by <see cref="GroundOverlayView"/>). No tall geometry: nothing darkens the window.
    /// Rebuilt when the city changes or MapState.Version changes (once per wave).
    /// The castle plaza (footprint + margin) stays empty, matching the simulation's terrain.
    /// </summary>
    public class CityView : MonoBehaviour
    {
        public const int MaxVerticesPerMesh = 200_000;
        private const int VerticesPerBox = 20; // top + 4 sides, flat normals, no bottom
        private const float MinHeightCells = 0.6f;
        private const int Shades = 4;
        private static readonly float[] ShadeFactor = { 1f, 0.94f, 1.05f, 0.89f };

        /// <summary>Outside-window buildings: kind color times this.</summary>
        public const float OutsideBrightness = 0.38f;

        private GameObject _root;
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private CityMap _builtCity;
        private Vector2Int _builtSite;
        private int _seenVersion = int.MinValue;
        private int _seenLayout = int.MinValue;
        /// <summary>Full-map cells drawn by CastleView instead (defended buildings, see CityDefensePlanner).</summary>
        private readonly HashSet<int> _defended = new HashSet<int>();
        private GameObject _sceneGround;
        private bool _sceneGroundLooked;

        private struct Box
        {
            public int Building;
            public bool Inside;        // inside the current window
            public int X0, X1, Z0, Z1; // full-map cells, max exclusive
        }

        /// <summary>Buildings not drawn (burnt or blown up in the fire trial); bump HiddenVersion after a change.</summary>
        public static readonly HashSet<int> Hidden = new HashSet<int>();
        public static int HiddenVersion;
        /// <summary>How tall the houses are drawn (1 = as built). The battle lowers them when zoomed out so the walls and the men stand out.</summary>
        public static float HeightScale = 1f;
        private int _seenHidden = -1;

        private void LateUpdate()
        {
            if (!HordeBridge.IsReady) return;
            HordeBridge.Sync();
            var map = HordeBridge.MapState;
            var city = HordeBridge.CurrentCity;
            bool show = map.HasCity == 1 && city != null && city.Cells != null;

            SetSceneGround(!show);
            if (!show)
            {
                if (_root != null) _root.SetActive(false);
                return;
            }

            int layout = HordeBridge.Castle.LayoutVersion;
            if (_builtCity != city || _builtSite != HordeBridge.CurrentSite || _root == null || map.Version != _seenVersion ||
                layout != _seenLayout || HiddenVersion != _seenHidden)
            {
                _seenLayout = layout;
                _seenHidden = HiddenVersion;
                var window = new RectInt(map.WindowMin.x, map.WindowMin.y, map.WindowSize, map.WindowSize);
                Build(city, HordeBridge.CurrentSite, window);
                _seenVersion = map.Version;
                _root.transform.position = new Vector3(-map.WindowMin.x, 0f, -map.WindowMin.y);
            }
            _root.SetActive(true);
            var sc = _root.transform.localScale;
            if (Mathf.Abs(sc.y - HeightScale) > 1e-3f) _root.transform.localScale = new Vector3(1f, HeightScale, 1f);
        }

        /// <summary>Hides the prototype scene's ground plane while a city (with its own terrain) is shown.</summary>
        private void SetSceneGround(bool visible)
        {
            if (!_sceneGroundLooked)
            {
                _sceneGround = GameObject.Find("Ground");
                _sceneGroundLooked = true;
            }
            if (_sceneGround != null && _sceneGround.activeSelf != visible) _sceneGround.SetActive(visible);
        }

        // ------------------------------------------------------------------ build

        private void Build(CityMap city, Vector2Int site, RectInt window)
        {
            Clear();
            _builtCity = city;
            _builtSite = site;

            _root = new GameObject("City");
            _defended.Clear();
            if (HordeBridge.CityDefenseActive)
            {
                var cells = HordeBridge.SegmentCells;
                int w = Mathf.Max(1, HordeBridge.Grid.GridWidth);
                foreach (var c in cells)
                    _defended.Add((c.Index / w + window.yMin) * city.Size + c.Index % w + window.xMin);
            }
            float metersPerCell = city.MetersPerCell > 0f ? city.MetersPerCell : CityMapService.MetersPerCell;
            int kinds = System.Enum.GetValues(typeof(BuildingKind)).Length;

            // 1) buildings with a clean single-ring footprint: real polygons (smooth edges)
            var plaza = GroundOverlayView.PlazaRect(site);
            var defendedIds = new HashSet<int>();
            if (HordeBridge.CityDefenseActive)
                foreach (var st in CityDefensePlanner.LastPlan.Structures)
                    if (st.BuildingId >= 0) defendedIds.Add(st.BuildingId);
            var districtIds = HordeBridge.CityDefenseActive && !TrialMode.Active ? CityDefensePlanner.LastPlan.DistrictBuildings : null;
            if (TrialMode.Active) defendedIds.Clear(); // the fire trial shows the plain city (shelters are ordinary houses)
            foreach (int h in Hidden) defendedIds.Add(h);
            var polygonDrawn = BuildPolygons(city, window, plaza, defendedIds, districtIds, metersPerCell, kinds);

            // 2) everything else (multi-ring footprints, failed triangulations): merged cell boxes as before
            if (TrialMode.Active) _defended.Clear();
            foreach (int i in AllCellsOf(city, polygonDrawn)) _defended.Add(i);
            if (Hidden.Count > 0) foreach (int i in AllCellsOf(city, Hidden)) _defended.Add(i);
            var boxes = MergeBoxes(city, plaza, window, _defended);
            // groups[kind * 3 + (district ? 2 : inside ? 0 : 1)]
            var groups = new List<Box>[kinds * 3];
            var district = HordeBridge.CityDefenseActive && !TrialMode.Active ? CityDefensePlanner.LastPlan.DistrictBuildings : null;
            for (int g = 0; g < groups.Length; g++) groups[g] = new List<Box>();
            foreach (var b in boxes)
            {
                var info = b.Building >= 0 && b.Building < city.Buildings.Count ? city.Buildings[b.Building] : null;
                int kind = Mathf.Clamp(info != null ? (int)info.Kind : (int)BuildingKind.Other, 0, kinds - 1);
                bool inDistrict = b.Inside && district != null && district.Contains(b.Building);
                groups[kind * 3 + (inDistrict ? 2 : b.Inside ? 0 : 1)].Add(b);
            }

            for (int g = 0; g < groups.Length; g++)
                if (groups[g].Count > 0)
                    BuildGroup(city, (BuildingKind)(g / 3), g % 3 != 1, g % 3 == 2, groups[g], metersPerCell);
        }

        /// <summary>
        /// Row runs of the same building (and the same side of the window border) merged across
        /// consecutive rows into rectangles; plaza cells are skipped. Dense cities have ~40k building
        /// cells, far fewer rectangles.
        /// </summary>
        private static List<Box> MergeBoxes(CityMap city, RectInt plaza, RectInt window, HashSet<int> skip)
        {
            int s = city.Size;
            var boxes = new List<Box>();
            var prev = new Dictionary<long, int>();
            var cur = new Dictionary<long, int>();
            for (int z = 0; z < s; z++)
            {
                cur.Clear();
                int x = 0;
                while (x < s)
                {
                    int b = BuildingAt(city, x, z, plaza, skip, out bool isBuilding);
                    if (!isBuilding) { x++; continue; }
                    bool inside = TrialMode.Active || window.Contains(new Vector2Int(x, z)); // a trial uses the whole map
                    int x0 = x;
                    x++;
                    while (x < s)
                    {
                        int nb = BuildingAt(city, x, z, plaza, skip, out bool nIs);
                        if (!nIs || nb != b || window.Contains(new Vector2Int(x, z)) != inside) break;
                        x++;
                    }
                    // the key has no inside bit: a run can only change side across the window's z border,
                    // where the Box.Inside comparison below starts a new box

                    long key = ((long)(b + 1) << 32) | ((long)x0 << 16) | (long)x;
                    if (prev.TryGetValue(key, out int r) && boxes[r].Z1 == z && boxes[r].Inside == inside)
                    {
                        var box = boxes[r];
                        box.Z1 = z + 1;
                        boxes[r] = box;
                        cur[key] = r;
                    }
                    else
                    {
                        boxes.Add(new Box { Building = b, Inside = inside, X0 = x0, X1 = x, Z0 = z, Z1 = z + 1 });
                        cur[key] = boxes.Count - 1;
                    }
                }
                var t = prev;
                prev = cur;
                cur = t;
            }
            return boxes;
        }

        private static int BuildingAt(CityMap city, int x, int z, RectInt plaza, HashSet<int> skip, out bool isBuilding)
        {
            int i = z * city.Size + x;
            isBuilding = city.Cells[i] == (byte)CellType.Building && !plaza.Contains(new Vector2Int(x, z)) &&
                         (skip.Count == 0 || !skip.Contains(i));
            if (!isBuilding) return -1;
            return city.BuildingByCell != null && i < city.BuildingByCell.Length ? city.BuildingByCell[i] : -1;
        }

        /// <summary>
        /// Draws every building with an OSM footprint (courtyards included) as an extruded polygon, grouped by
        /// colour (kind / inside the window / in the safe zone). Returns the ids drawn this way.
        /// </summary>
        private HashSet<int> BuildPolygons(CityMap city, RectInt window, RectInt plaza, HashSet<int> skipIds,
            HashSet<int> districtIds, float metersPerCell, int kinds)
        {
            var drawn = new HashSet<int>();
            var groups = new Dictionary<int, (List<Vector3> v, List<Vector3> n, List<int> i)>();
            var roofs = new Dictionary<int, (List<Vector3> v, List<Vector3> n, List<int> i)>();
            for (int b = 0; b < city.Buildings.Count; b++)
            {
                var info = city.Buildings[b];
                if (info.Shape == null || info.Shape.Count == 0 || skipIds.Contains(b)) continue;
                var c = info.Bounds.center;
                var cell = new Vector2Int((int)c.x, (int)c.y);
                if (plaza.width > 0 && plaza.Contains(cell)) continue;
                bool inside = TrialMode.Active || window.Contains(cell);
                bool district = inside && districtIds != null && districtIds.Contains(b);
                int kind = Mathf.Clamp((int)info.Kind, 0, kinds - 1);
                // four shades per colour (from the OSM id): neighbours with shared walls stay two buildings
                int shade = (int)((ulong)info.OsmId * 2654435761UL >> 7) & (Shades - 1);
                int key = (kind * 3 + (district ? 2 : inside ? 0 : 1)) * Shades + shade;
                if (!groups.TryGetValue(key, out var g))
                    groups[key] = g = (new List<Vector3>(), new List<Vector3>(), new List<int>());
                if (g.v.Count + PolygonMesh.VertexCount(info.Shape) > MaxVerticesPerMesh)
                {
                    FlushPolygonGroup(key, g, kinds);
                    groups[key] = g = (new List<Vector3>(), new List<Vector3>(), new List<int>());
                }
                float h = HeightCells(info, metersPerCell);
                if (!PolygonMesh.AddPrism(g.v, g.n, g.i, info.Shape, h, Vector2.zero)) continue;
                drawn.Add(b);
                if (!inside || district) continue;
                // a roof of its own colour on top (tiles, slate, tar): the town reads as roofs, not blocks
                int roofKey = RoofKind(info.Kind) * Shades + shade;
                if (!roofs.TryGetValue(roofKey, out var rg))
                    roofs[roofKey] = rg = (new List<Vector3>(), new List<Vector3>(), new List<int>());
                if (rg.v.Count + PolygonMesh.VertexCount(info.Shape) > MaxVerticesPerMesh)
                {
                    FlushRoofGroup(roofKey, rg);
                    roofs[roofKey] = rg = (new List<Vector3>(), new List<Vector3>(), new List<int>());
                }
                int first = rg.v.Count;
                if (!PolygonMesh.AddPrism(rg.v, rg.n, rg.i, info.Shape, RoofThickness, Vector2.zero)) continue;
                for (int k = first; k < rg.v.Count; k++) { var p = rg.v[k]; p.y += h; rg.v[k] = p; }
            }
            foreach (var kv in groups) FlushPolygonGroup(kv.Key, kv.Value, kinds);
            foreach (var kv in roofs) FlushRoofGroup(kv.Key, kv.Value);
            return drawn;
        }

        private const float RoofThickness = 0.28f;

        /// <summary>0 tiles (houses, shops), 1 slate (churches), 2 tar / sheet (works).</summary>
        private static int RoofKind(BuildingKind kind) =>
            kind == BuildingKind.Religious ? 1 : kind == BuildingKind.Industrial ? 2 : 0;

        private static readonly Color[] RoofColors =
        {
            new Color(0.62f, 0.31f, 0.22f), // clay tiles
            new Color(0.40f, 0.43f, 0.48f), // slate
            new Color(0.42f, 0.39f, 0.36f)  // tar and sheet
        };

        private void FlushRoofGroup(int key, (List<Vector3> v, List<Vector3> n, List<int> i) g)
        {
            if (g.v.Count == 0) return;
            int shade = key % Shades;
            var color = RoofColors[key / Shades] * ShadeFactor[shade];
            color.a = 1f;
            var mesh = new Mesh { name = $"CityRoof_{key}_{_meshes.Count}", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(g.v);
            mesh.SetNormals(g.n);
            mesh.SetIndices(g.i, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            var go = new GameObject(mesh.name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = MaterialFactory.Lit(color, 0.1f);
            r.shadowCastingMode = ShadowCastingMode.On;
        }

        private void FlushPolygonGroup(int key, (List<Vector3> v, List<Vector3> n, List<int> i) g, int kinds)
        {
            if (g.v.Count == 0) return;
            int shade = key % Shades;
            key /= Shades;
            var kind = (BuildingKind)(key / 3);
            bool district = key % 3 == 2, inside = key % 3 != 1;
            var color = KindColor(kind);
            if (district) color = Color.Lerp(color, new Color(0.58f, 0.68f, 0.86f), 0.4f); // defended quarter: blue-washed blocks
            if (!inside) color = new Color(0.56f, 0.49f, 0.41f);
            color *= ShadeFactor[shade];
            color.a = 1f;

            var mesh = new Mesh { name = $"CityPoly_{kind}_{key % 3}_{_meshes.Count}", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(g.v);
            mesh.SetNormals(g.n);
            mesh.SetIndices(g.i, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            _meshes.Add(mesh);
            var go = new GameObject(mesh.name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = MaterialFactory.Lit(color, 0.1f);
            r.shadowCastingMode = ShadowCastingMode.On;
        }

        private static IEnumerable<int> AllCellsOf(CityMap city, HashSet<int> buildings)
        {
            if (buildings.Count == 0 || city.BuildingByCell == null) yield break;
            for (int i = 0; i < city.BuildingByCell.Length; i++)
                if (city.BuildingByCell[i] >= 0 && buildings.Contains(city.BuildingByCell[i])) yield return i;
        }

        /// <summary>Drawn height (cells) of a building; CastleView uses it too, so defended buildings match their street.</summary>
        public static float HeightCells(BuildingInfo info, float metersPerCell) =>
            HeightCells(info != null && info.HeightMeters > 0f ? info.HeightMeters : BuildingKinds.DefaultHeight, metersPerCell);

        public static float HeightCells(float meters, float metersPerCell)
        {
            if (meters <= 0f) meters = BuildingKinds.DefaultHeight;
            // compressed heights: a calm, readable top-down city (towers don't hide the streets)
            return Mathf.Clamp(meters / metersPerCell * 0.45f, MinHeightCells, 6f);
        }

        private void BuildGroup(CityMap city, BuildingKind kind, bool inside, bool district, List<Box> boxes, float metersPerCell)
        {
            var color = KindColor(kind);
            if (district) color = Color.Lerp(color, new Color(0.58f, 0.68f, 0.86f), 0.4f); // defended quarter: blue-washed blocks
            if (!inside) color = new Color(0.56f, 0.49f, 0.41f);
            var material = MaterialFactory.Lit(color, 0.1f);
            int maxBoxes = MaxVerticesPerMesh / VerticesPerBox;
            int chunk = 0;
            for (int start = 0; start < boxes.Count; start += maxBoxes)
            {
                int end = Mathf.Min(boxes.Count, start + maxBoxes);
                var verts = new List<Vector3>((end - start) * VerticesPerBox);
                var normals = new List<Vector3>((end - start) * VerticesPerBox);
                var indices = new List<int>((end - start) * 30);
                for (int i = start; i < end; i++)
                {
                    var b = boxes[i];
                    var info = b.Building >= 0 && b.Building < city.Buildings.Count ? city.Buildings[b.Building] : null;
                    AddBox(verts, normals, indices, b.X0, b.Z0, b.X1, b.Z1, HeightCells(info, metersPerCell));
                }

                var mesh = new Mesh { name = $"City_{kind}_{(inside ? "in" : "out")}_{chunk}", indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetIndices(indices, MeshTopology.Triangles, 0);
                mesh.RecalculateBounds();
                _meshes.Add(mesh);

                var go = new GameObject(mesh.name);
                go.transform.SetParent(_root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.On;
                chunk++;
            }
        }

        private static void AddBox(List<Vector3> v, List<Vector3> n, List<int> idx, float x0, float z0, float x1, float z1, float h)
        {
            // top
            Quad(v, n, idx, Vector3.up,
                new Vector3(x0, h, z0), new Vector3(x0, h, z1), new Vector3(x1, h, z1), new Vector3(x1, h, z0));
            // south (-z)
            Quad(v, n, idx, Vector3.back,
                new Vector3(x0, 0, z0), new Vector3(x0, h, z0), new Vector3(x1, h, z0), new Vector3(x1, 0, z0));
            // north (+z)
            Quad(v, n, idx, Vector3.forward,
                new Vector3(x1, 0, z1), new Vector3(x1, h, z1), new Vector3(x0, h, z1), new Vector3(x0, 0, z1));
            // west (-x)
            Quad(v, n, idx, Vector3.left,
                new Vector3(x0, 0, z1), new Vector3(x0, h, z1), new Vector3(x0, h, z0), new Vector3(x0, 0, z0));
            // east (+x)
            Quad(v, n, idx, Vector3.right,
                new Vector3(x1, 0, z0), new Vector3(x1, h, z0), new Vector3(x1, h, z1), new Vector3(x1, 0, z1));
        }

        /// <summary>a-b-c-d clockwise seen from outside (Unity front faces are clockwise).</summary>
        private static void Quad(List<Vector3> v, List<Vector3> n, List<int> idx, Vector3 normal,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            n.Add(normal); n.Add(normal); n.Add(normal); n.Add(normal);
            idx.Add(i); idx.Add(i + 1); idx.Add(i + 2);
            idx.Add(i); idx.Add(i + 2); idx.Add(i + 3);
        }

        /// <summary>Building colors vary slightly by kind.</summary>
        /// <summary>One calm beige for every building (kind only nudges it a little).</summary>
        public static Color KindColor(BuildingKind kind) => kind switch
        {
            BuildingKind.Religious => new Color(0.84f, 0.74f, 0.58f),
            BuildingKind.Industrial => new Color(0.64f, 0.58f, 0.52f),
            BuildingKind.Commercial => new Color(0.74f, 0.64f, 0.52f),
            _ => new Color(0.78f, 0.67f, 0.54f)
        };

        // ------------------------------------------------------------------ cleanup

        private void Clear()
        {
            foreach (var m in _meshes) if (m != null) Destroy(m);
            _meshes.Clear();
            if (_root != null) Destroy(_root);
            _root = null;
            _builtCity = null;
        }

        private void OnDestroy()
        {
            Clear();
            if (_sceneGround != null) _sceneGround.SetActive(true);
        }
    }
}
