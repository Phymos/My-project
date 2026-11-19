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
    /// (grid == world coordinates), and four translucent dark boxes cover everything outside the
    /// current wave's window. Rebuilt when the city changes, re-placed when MapState.Version changes.
    /// The castle plaza (footprint + margin) stays empty, matching the simulation's terrain.
    /// </summary>
    public class CityView : MonoBehaviour
    {
        public const int MaxVerticesPerMesh = 200_000;
        private const int VerticesPerBox = 20; // top + 4 sides, flat normals, no bottom
        private const float MinHeightCells = 0.6f;

        private GameObject _root;
        private readonly GameObject[] _shade = new GameObject[4];
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private CityMap _builtCity;
        private Vector2Int _builtSite;
        private int _seenVersion = int.MinValue;
        private float _maxHeight = 2f;
        private GameObject _sceneGround;
        private bool _sceneGroundLooked;

        private struct Box
        {
            public int Building;
            public int X0, X1, Z0, Z1; // full-map cells, max exclusive
        }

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

            if (_builtCity != city || _builtSite != HordeBridge.CurrentSite || _root == null)
            {
                Build(city, HordeBridge.CurrentSite);
                _seenVersion = int.MinValue;
            }
            _root.SetActive(true);

            if (map.Version != _seenVersion)
            {
                _seenVersion = map.Version;
                Place(city, map);
            }
        }

        // ------------------------------------------------------------------ placement

        private void Place(CityMap city, in MapState map)
        {
            _root.transform.position = new Vector3(-map.WindowMin.x, 0f, -map.WindowMin.y);

            int s = city.Size;
            int wx0 = Mathf.Clamp(map.WindowMin.x, 0, s), wz0 = Mathf.Clamp(map.WindowMin.y, 0, s);
            int wx1 = Mathf.Clamp(map.WindowMin.x + map.WindowSize, 0, s), wz1 = Mathf.Clamp(map.WindowMin.y + map.WindowSize, 0, s);
            float h = _maxHeight + 1f;
            SetShade(0, 0, 0, wx0, s, h);        // west
            SetShade(1, wx1, 0, s, s, h);        // east
            SetShade(2, wx0, 0, wx1, wz0, h);    // south
            SetShade(3, wx0, wz1, wx1, s, h);    // north
        }

        private void SetShade(int i, int x0, int z0, int x1, int z1, float height)
        {
            var go = _shade[i];
            bool any = x1 > x0 && z1 > z0;
            go.SetActive(any);
            if (!any) return;
            go.transform.localPosition = new Vector3((x0 + x1) * 0.5f, height * 0.5f, (z0 + z1) * 0.5f);
            go.transform.localScale = new Vector3(x1 - x0, height, z1 - z0);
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

        private void Build(CityMap city, Vector2Int site)
        {
            Clear();
            _builtCity = city;
            _builtSite = site;

            _root = new GameObject("City");
            var boxes = MergeBoxes(city, GroundOverlayView.PlazaRect(site));

            float metersPerCell = city.MetersPerCell > 0f ? city.MetersPerCell : CityMapService.MetersPerCell;
            int kinds = System.Enum.GetValues(typeof(BuildingKind)).Length;
            var byKind = new List<Box>[kinds];
            for (int k = 0; k < kinds; k++) byKind[k] = new List<Box>();
            _maxHeight = 2f;
            foreach (var b in boxes)
            {
                var info = b.Building >= 0 && b.Building < city.Buildings.Count ? city.Buildings[b.Building] : null;
                int kind = info != null ? (int)info.Kind : (int)BuildingKind.Other;
                byKind[Mathf.Clamp(kind, 0, kinds - 1)].Add(b);
                _maxHeight = Mathf.Max(_maxHeight, HeightCells(info, metersPerCell));
            }

            for (int k = 0; k < kinds; k++)
                if (byKind[k].Count > 0)
                    BuildKind(city, (BuildingKind)k, byKind[k], metersPerCell);

            var shadeMat = MaterialFactory.Transparent(new Color(0.02f, 0.03f, 0.06f, 0.6f));
            for (int i = 0; i < 4; i++)
                _shade[i] = MaterialFactory.Primitive(PrimitiveType.Cube, "OutsideWindow" + i, _root.transform, shadeMat);
        }

        /// <summary>
        /// Row runs of the same building merged across consecutive rows into rectangles
        /// (plaza cells are skipped). Dense cities have ~40k building cells, far fewer rectangles.
        /// </summary>
        private static List<Box> MergeBoxes(CityMap city, RectInt plaza)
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
                    int b = BuildingAt(city, x, z, plaza, out bool isBuilding);
                    if (!isBuilding) { x++; continue; }
                    int x0 = x;
                    x++;
                    while (x < s)
                    {
                        int nb = BuildingAt(city, x, z, plaza, out bool nIs);
                        if (!nIs || nb != b) break;
                        x++;
                    }

                    long key = ((long)(b + 1) << 32) | ((long)x0 << 16) | (long)x;
                    if (prev.TryGetValue(key, out int r) && boxes[r].Z1 == z)
                    {
                        var box = boxes[r];
                        box.Z1 = z + 1;
                        boxes[r] = box;
                        cur[key] = r;
                    }
                    else
                    {
                        boxes.Add(new Box { Building = b, X0 = x0, X1 = x, Z0 = z, Z1 = z + 1 });
                        cur[key] = boxes.Count - 1;
                    }
                }
                var t = prev;
                prev = cur;
                cur = t;
            }
            return boxes;
        }

        private static int BuildingAt(CityMap city, int x, int z, RectInt plaza, out bool isBuilding)
        {
            int i = z * city.Size + x;
            isBuilding = city.Cells[i] == (byte)CellType.Building && !plaza.Contains(new Vector2Int(x, z));
            if (!isBuilding) return -1;
            return city.BuildingByCell != null && i < city.BuildingByCell.Length ? city.BuildingByCell[i] : -1;
        }

        private static float HeightCells(BuildingInfo info, float metersPerCell)
        {
            float meters = info != null && info.HeightMeters > 0f ? info.HeightMeters : BuildingKinds.DefaultHeight;
            return Mathf.Max(MinHeightCells, meters / metersPerCell);
        }

        private void BuildKind(CityMap city, BuildingKind kind, List<Box> boxes, float metersPerCell)
        {
            var material = MaterialFactory.Lit(KindColor(kind), 0.1f);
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

                var mesh = new Mesh { name = $"City_{kind}_{chunk}", indexFormat = IndexFormat.UInt32 };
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
        public static Color KindColor(BuildingKind kind) => kind switch
        {
            BuildingKind.Residential => new Color(0.80f, 0.72f, 0.62f),
            BuildingKind.Commercial => new Color(0.66f, 0.69f, 0.74f),
            BuildingKind.Religious => new Color(0.90f, 0.86f, 0.74f),
            BuildingKind.School => new Color(0.82f, 0.64f, 0.50f),
            BuildingKind.Hospital => new Color(0.88f, 0.88f, 0.90f),
            BuildingKind.Industrial => new Color(0.60f, 0.58f, 0.54f),
            _ => new Color(0.74f, 0.71f, 0.66f)
        };

        // ------------------------------------------------------------------ cleanup

        private void Clear()
        {
            foreach (var m in _meshes) if (m != null) Destroy(m);
            _meshes.Clear();
            if (_root != null) Destroy(_root);
            _root = null;
            for (int i = 0; i < 4; i++) _shade[i] = null;
            _builtCity = null;
        }

        private void OnDestroy()
        {
            Clear();
            if (_sceneGround != null) _sceneGround.SetActive(true);
        }
    }
}
