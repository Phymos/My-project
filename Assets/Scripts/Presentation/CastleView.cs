using System.Collections.Generic;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Draws the castle from ECS data: one cube per wall segment (height = health), towers,
    /// citadel, falling rubble, sortie knights, commander telegraphs and active damage zones.
    /// Pure view: never writes to the simulation.
    /// </summary>
    public class CastleView : MonoBehaviour
    {
        [Header("Heights")]
        public float wallHeight = 4f;
        public float towerHeight = 7f;
        public float citadelHeight = 9f;

        [Header("Colors")]
        public Color wallColor = new Color(0.36f, 0.38f, 0.43f);
        public Color gateColor = new Color(0.42f, 0.30f, 0.20f);
        public Color towerColor = new Color(0.30f, 0.32f, 0.37f);
        public Color citadelColor = new Color(0.45f, 0.40f, 0.52f);
        public Color damagedColor = new Color(0.55f, 0.22f, 0.18f);
        public Color acidColor = new Color(0.55f, 0.9f, 0.15f);
        public Color repairColor = new Color(0.3f, 1f, 0.45f);
        public Color rampColor = new Color(0.35f, 0.12f, 0.12f);
        public Color safeZoneColor = new Color(0.92f, 0.72f, 0.22f); // gilded, like a marked landmark
        public Color garrisonColor = new Color(0.44f, 0.36f, 0.58f);
        public Color barricadeColor = new Color(0.75f, 0.95f, 1f);

        private class SegmentVisual
        {
            public GameObject Root;
            public Transform Body;
            public Renderer Renderer;
            public Material Material;
            public float BaseHeight;
            public Color BaseColor;
            public bool WasDestroyed;
            public bool WasRamp;
            public Vector3 Size;
        }

        private readonly List<SegmentVisual> _segments = new List<SegmentVisual>();
        private readonly List<GameObject> _archers = new List<GameObject>();
        private readonly List<Mesh> _meshes = new List<Mesh>();
        private GameObject _districtBorder;
        private MeshFilter _borderCore, _borderGlow;
        private Material _borderGlowMaterial;
        // one pool per DefenderKind (knight, soldier, police, boat, helicopter)
        private readonly List<Transform>[] _defenderPools = { new List<Transform>(), new List<Transform>(), new List<Transform>(), new List<Transform>(), new List<Transform>() };
        private readonly int[] _defenderUsed = new int[5];
        private readonly List<Transform> _telegraphOuter = new List<Transform>();
        private readonly List<Transform> _telegraphInner = new List<Transform>();
        private readonly List<Transform> _zoneDiscs = new List<Transform>();
        private Transform _decoyMarker;
        private Transform _blackoutDisc, _fearDisc;
        private Transform _root;
        private int _layoutVersion = -1;

        private void Start()
        {
            _root = new GameObject("CastleView").transform;
        }

        private void LateUpdate()
        {
            if (!HordeBridge.IsReady || _root == null) return;
            if (TrialMode.Active != !_root.gameObject.activeSelf) _root.gameObject.SetActive(!TrialMode.Active);
            if (TrialMode.Active) return;
            HordeBridge.Sync();

            var castle = HordeBridge.Castle;
            if (castle.LayoutVersion != _layoutVersion)
            {
                Rebuild();
                _layoutVersion = castle.LayoutVersion;
            }

            UpdateSegments();
            PulseDistrictBorder();
            UpdateKnights();
            UpdateTelegraphs();
            UpdateZones();
            UpdateDecoy();
            UpdateAreaEffects();
        }

        // ------------------------------------------------------------------ build

        private void Rebuild()
        {
            foreach (var s in _segments)
            {
                if (s.Root != null) Destroy(s.Root);
                if (s.Material != null) Destroy(s.Material);
            }
            foreach (var a in _archers) if (a != null) Destroy(a);
            foreach (var m in _meshes) if (m != null) Destroy(m);
            _meshes.Clear();
            _segments.Clear();
            _archers.Clear();

            var segments = HordeBridge.Segments;
            var cellsBySegment = new Dictionary<int, List<int>>();
            foreach (var sc in HordeBridge.SegmentCells)
            {
                if (!cellsBySegment.TryGetValue(sc.Segment, out var list)) cellsBySegment[sc.Segment] = list = new List<int>();
                list.Add(sc.Index);
            }
            for (int i = 0; i < segments.Length; i++)
            {
                var seg = segments[i];
                var v = new SegmentVisual();
                float w = seg.Max.x - seg.Min.x + 1;
                float d = seg.Max.y - seg.Min.y + 1;

                switch (seg.Kind)
                {
                    case SegmentKind.Gate: v.BaseHeight = wallHeight * 0.85f; v.BaseColor = gateColor; break;
                    case SegmentKind.Tower: v.BaseHeight = towerHeight; v.BaseColor = towerColor; break;
                    case SegmentKind.Citadel: v.BaseHeight = citadelHeight; v.BaseColor = citadelColor; break;
                    default: v.BaseHeight = seg.Side == 4 ? wallHeight * 0.6f : wallHeight; v.BaseColor = wallColor; break;
                }

                v.Root = new GameObject($"Segment_{i}_{seg.Kind}");
                v.Root.transform.SetParent(_root, false);
                var c = seg.Center;
                v.Root.transform.position = new Vector3(c.x, 0f, c.y);

                if (seg.CellList == 1)
                {
                    BuildCellSegment(v, i, seg, cellsBySegment);
                    _segments.Add(v);
                    continue;
                }

                var body = MaterialFactory.Primitive(PrimitiveType.Cube, "Body", v.Root.transform, MaterialFactory.Lit(v.BaseColor));
                v.Body = body.transform;
                v.Renderer = body.GetComponent<Renderer>();
                v.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                v.Material = MaterialFactory.Instance(v.Renderer.sharedMaterial);
                v.Renderer.sharedMaterial = v.Material;
                v.Size = new Vector3(w - 0.05f, v.BaseHeight, d - 0.05f);
                v.Body.localScale = v.Size;
                v.Body.localPosition = new Vector3(0f, v.BaseHeight * 0.5f, 0f);

                if (seg.Kind == SegmentKind.Citadel)
                {
                    var roof = MaterialFactory.Primitive(PrimitiveType.Cube, "Roof", v.Body, MaterialFactory.Lit(new Color(0.55f, 0.2f, 0.25f)));
                    roof.transform.localScale = new Vector3(0.75f, 0.18f, 0.75f);
                    roof.transform.localPosition = new Vector3(0f, 0.58f, 0f);
                }
                if (seg.Kind == SegmentKind.Tower)
                {
                    var crown = MaterialFactory.Primitive(PrimitiveType.Cube, "Crown", v.Body, MaterialFactory.Lit(towerColor * 0.8f));
                    crown.transform.localScale = new Vector3(1.15f, 0.1f, 1.15f);
                    crown.transform.localPosition = new Vector3(0f, 0.5f, 0f);
                }

                _segments.Add(v);
            }

            UpdateDistrictBorder();

            // archer markers on towers that shoot this wave
            var towers = HordeBridge.Towers;
            for (int t = 0; t < towers.Length; t++)
            {
                var tw = towers[t];
                if (tw.Segment < 0 || tw.Segment >= _segments.Count) continue;
                var parent = _segments[tw.Segment];
                var archer = MaterialFactory.Primitive(PrimitiveType.Cylinder, "Archers", parent.Root.transform,
                    MaterialFactory.Unlit(new Color(1f, 0.75f, 0.3f)));
                archer.transform.localScale = new Vector3(1.2f, 0.4f, 1.2f);
                archer.transform.localPosition = new Vector3(0f, parent.BaseHeight + 0.6f, 0f);
                _archers.Add(archer);
            }
        }

        // ------------------------------------------------------------------ update

        private void UpdateSegments()
        {
            var segments = HordeBridge.Segments;
            int count = Mathf.Min(segments.Length, _segments.Count);
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f);

            for (int i = 0; i < count; i++)
            {
                var seg = segments[i];
                var v = _segments[i];

                if (seg.Destroyed == 1)
                {
                    if (!v.WasDestroyed)
                    {
                        v.WasDestroyed = true;
                        if (seg.CellList == 1)
                        {
                            // city structure: collapses into a flat rubble field (walkable, slow)
                            v.Body.localScale = new Vector3(1f, 0.12f, 1f);
                            MaterialFactory.SetColor(v.Material, Color.Lerp(v.BaseColor, new Color(0.25f, 0.22f, 0.2f), 0.7f));
                            SpawnRubble(v);
                            continue;
                        }
                        SpawnRubble(v);
                        v.Body.gameObject.SetActive(false);
                        // a low broken stump stays behind
                        var stump = MaterialFactory.Primitive(PrimitiveType.Cube, "Stump", v.Root.transform, MaterialFactory.Lit(v.BaseColor * 0.6f));
                        stump.transform.localScale = new Vector3(v.Size.x, 0.35f, v.Size.z);
                        stump.transform.localPosition = new Vector3(0f, 0.17f, 0f);
                    }
                    continue;
                }

                float frac = seg.HealthFraction;
                float h = v.BaseHeight * (0.35f + 0.65f * frac);
                if (seg.IsRamp == 1) h = v.BaseHeight * 0.3f;
                v.Body.localScale = new Vector3(v.Size.x, h, v.Size.z);
                v.Body.localPosition = new Vector3(0f, h * 0.5f, 0f);

                Color col = Color.Lerp(damagedColor, v.BaseColor, frac);
                if (seg.IsRamp == 1) col = rampColor;
                if (seg.AcidTime > 0f) col = Color.Lerp(col, acidColor, 0.5f + 0.3f * pulse);
                if (seg.RepairTime > 0f) col = Color.Lerp(col, repairColor, 0.4f + 0.3f * pulse);
                if (seg.HitFlash > 0f) col = Color.Lerp(col, Color.white, 0.25f);
                MaterialFactory.SetColor(v.Material, col);
            }
        }

        /// <summary>
        /// Glowing outline of the AI's fortified districts (city maps only): it follows the district's real
        /// edge (its streets and buildings), a bright core line plus a wide, pulsing additive halo.
        /// </summary>
        private void UpdateDistrictBorder()
        {
            var plan = CityDefensePlanner.LastPlan;
            if (plan == null || plan.DistrictMask == null)
            {
                if (_districtBorder != null) _districtBorder.SetActive(false);
                return;
            }
            if (_districtBorder == null)
            {
                _districtBorder = new GameObject("DistrictBorder");
                _districtBorder.transform.SetParent(_root, false);
                _borderCore = NewBorderLayer("Core", MaterialFactory.Unlit(new Color(0.12f, 0.2f, 0.42f))); // blue ink line
                _borderGlowMaterial = MaterialFactory.Transparent(new Color(0.25f, 0.4f, 0.75f, 0.25f));
                _borderGlow = NewBorderLayer("Glow", _borderGlowMaterial);
            }
            SetBorderMesh(_borderCore, plan, 0.45f, 0.32f);
            SetBorderMesh(_borderGlow, plan, 2.2f, 0.28f);
            _districtBorder.SetActive(true);
        }

        private MeshFilter NewBorderLayer(string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_districtBorder.transform, false);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.AddComponent<MeshFilter>();
        }

        /// <summary>One flat quad (width <paramref name="width"/>) on every cell edge between the district and the outside.</summary>
        private static void SetBorderMesh(MeshFilter filter, DefensePlan plan, float width, float y)
        {
            int w = plan.MaskWidth, h = plan.DistrictMask.Length / Mathf.Max(1, w);
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float hw = width * 0.5f;
            for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!plan.DistrictMask[z * w + x]) continue;
                if (!plan.InDistrict(x, z - 1)) EdgeQuad(verts, tris, new Vector2(x, z), new Vector2(x + 1, z), hw, y);
                if (!plan.InDistrict(x, z + 1)) EdgeQuad(verts, tris, new Vector2(x, z + 1), new Vector2(x + 1, z + 1), hw, y);
                if (!plan.InDistrict(x - 1, z)) EdgeQuad(verts, tris, new Vector2(x, z), new Vector2(x, z + 1), hw, y);
                if (!plan.InDistrict(x + 1, z)) EdgeQuad(verts, tris, new Vector2(x + 1, z), new Vector2(x + 1, z + 1), hw, y);
            }
            var mesh = filter.sharedMesh;
            if (mesh == null)
            {
                mesh = new Mesh { name = "DistrictBorder", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                filter.sharedMesh = mesh;
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>A quad along segment a→b, extended by <paramref name="hw"/> on every side (corners overlap and close).</summary>
        private static void EdgeQuad(List<Vector3> verts, List<int> tris, Vector2 a, Vector2 b, float hw, float y)
        {
            var d = (b - a).normalized;
            var n = new Vector2(-d.y, d.x) * hw;
            a -= d * hw;
            b += d * hw;
            int s = verts.Count;
            verts.Add(new Vector3(a.x - n.x, y, a.y - n.y));
            verts.Add(new Vector3(a.x + n.x, y, a.y + n.y));
            verts.Add(new Vector3(b.x + n.x, y, b.y + n.y));
            verts.Add(new Vector3(b.x - n.x, y, b.y - n.y));
            // facing up for both edge orientations
            bool up = (n.x * d.y - n.y * d.x) < 0f;
            if (up) { tris.Add(s); tris.Add(s + 1); tris.Add(s + 2); tris.Add(s); tris.Add(s + 2); tris.Add(s + 3); }
            else { tris.Add(s); tris.Add(s + 2); tris.Add(s + 1); tris.Add(s); tris.Add(s + 3); tris.Add(s + 2); }
        }

        /// <summary>The halo breathes so the district reads from far away.</summary>
        private void PulseDistrictBorder()
        {
            if (_borderGlowMaterial == null || _districtBorder == null || !_districtBorder.activeSelf) return;
            float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 2.2f);
            MaterialFactory.SetColor(_borderGlowMaterial, new Color(0.25f, 0.4f, 0.75f, Mathf.Lerp(0.12f, 0.3f, p)));
        }

        /// <summary>Irregular city structure: one mesh of unit-height cell boxes (merged per row), scaled in y by health.</summary>
        private void BuildCellSegment(SegmentVisual v, int index, in WallSegment seg, Dictionary<int, List<int>> cellsBySegment)
        {
            float metersPerCell = CityMapService.MetersPerCell;
            float meters = 0f;
            var plan = CityDefensePlanner.LastPlan;
            if (plan != null && index < plan.Structures.Count) meters = plan.Structures[index].HeightMeters;
            switch (seg.Kind)
            {
                // same compressed height as the city around it (CityView), so a defended building doesn't tower over its street
                case SegmentKind.SafeZone: v.BaseColor = safeZoneColor; v.BaseHeight = CityView.HeightCells(meters, metersPerCell); break;
                case SegmentKind.Garrison: v.BaseColor = garrisonColor; v.BaseHeight = CityView.HeightCells(meters, metersPerCell); break;
                default: v.BaseColor = barricadeColor; v.BaseHeight = 1.8f; break;
            }
            v.Size = new Vector3(1f, v.BaseHeight, 1f);

            int w = Mathf.Max(1, HordeBridge.Grid.GridWidth);
            var c = seg.Center;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            // a real building: its smooth OSM footprint (unit height, scaled by health like the rest)
            bool polygon = false;
            var city = HordeBridge.CurrentCity;
            int buildingId = plan != null && index < plan.Structures.Count ? plan.Structures[index].BuildingId : -1;
            if (city != null && buildingId >= 0 && buildingId < city.Buildings.Count)
            {
                var shape = city.Buildings[buildingId].Shape;
                var wmin = HordeBridge.MapState.WindowMin;
                if (shape != null && shape.Count > 0)
                    polygon = PolygonMesh.AddPrism(verts, norms, tris, shape, 1f, new Vector2(-wmin.x - c.x, -wmin.y - c.y));
            }
            if (!polygon && cellsBySegment.TryGetValue(index, out var cells))
            {
                cells.Sort();
                for (int k = 0; k < cells.Count;)
                {
                    int x0 = cells[k] % w, z = cells[k] / w, x1 = x0 + 1;
                    int j = k + 1;
                    while (j < cells.Count && cells[j] == cells[j - 1] + 1 && cells[j] / w == z) { x1++; j++; }
                    AddUnitBox(verts, norms, tris, x0 - c.x, z - c.y, x1 - c.x, z + 1 - c.y);
                    k = j;
                }
            }
            var mesh = new Mesh { name = $"Segment_{index}" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();

            var body = new GameObject("Body");
            body.transform.SetParent(v.Root.transform, false);
            body.AddComponent<MeshFilter>().sharedMesh = mesh;
            v.Renderer = body.AddComponent<MeshRenderer>();
            v.Renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            v.Material = MaterialFactory.Instance(MaterialFactory.Lit(v.BaseColor));
            v.Renderer.sharedMaterial = v.Material;
            v.Body = body.transform;
            v.Body.localScale = new Vector3(1f, v.BaseHeight, 1f);
            v.Body.localPosition = Vector3.zero;
            _meshes.Add(mesh);

            if (seg.Kind == SegmentKind.SafeZone)
            {
                var pole = MaterialFactory.Primitive(PrimitiveType.Cylinder, "Flag", v.Root.transform, MaterialFactory.Unlit(safeZoneColor));
                pole.transform.localScale = new Vector3(0.4f, 4f, 0.4f);
                pole.transform.localPosition = new Vector3(0f, v.BaseHeight + 4f, 0f);
            }
        }

        private static void AddUnitBox(List<Vector3> v, List<Vector3> n, List<int> idx, float x0, float z0, float x1, float z1)
        {
            void Quad(Vector3 normal, Vector3 a, Vector3 b, Vector3 c2, Vector3 d)
            {
                int s = v.Count;
                v.Add(a); v.Add(b); v.Add(c2); v.Add(d);
                for (int k = 0; k < 4; k++) n.Add(normal);
                idx.Add(s); idx.Add(s + 1); idx.Add(s + 2);
                idx.Add(s); idx.Add(s + 2); idx.Add(s + 3);
            }
            Quad(Vector3.up, new Vector3(x0, 1, z0), new Vector3(x0, 1, z1), new Vector3(x1, 1, z1), new Vector3(x1, 1, z0));
            Quad(Vector3.back, new Vector3(x0, 0, z0), new Vector3(x0, 1, z0), new Vector3(x1, 1, z0), new Vector3(x1, 0, z0));
            Quad(Vector3.forward, new Vector3(x1, 0, z1), new Vector3(x1, 1, z1), new Vector3(x0, 1, z1), new Vector3(x0, 0, z1));
            Quad(Vector3.left, new Vector3(x0, 0, z1), new Vector3(x0, 1, z1), new Vector3(x0, 1, z0), new Vector3(x0, 0, z0));
            Quad(Vector3.right, new Vector3(x1, 0, z0), new Vector3(x1, 1, z0), new Vector3(x1, 1, z1), new Vector3(x1, 0, z1));
        }

        private void SpawnRubble(SegmentVisual v)
        {
            var mat = MaterialFactory.Lit(v.BaseColor * 0.8f);
            int pieces = Mathf.Clamp(Mathf.RoundToInt(v.Size.x * v.Size.z * 0.6f), 4, 10);
            for (int p = 0; p < pieces; p++)
            {
                var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
                piece.name = "Rubble";
                piece.GetComponent<Renderer>().sharedMaterial = mat;
                float s = Random.Range(0.5f, 1.2f);
                piece.transform.localScale = new Vector3(s, s * 0.7f, s);
                piece.transform.position = v.Root.transform.position +
                    new Vector3(Random.Range(-v.Size.x, v.Size.x) * 0.4f, v.BaseHeight * Random.Range(0.3f, 0.9f), Random.Range(-v.Size.z, v.Size.z) * 0.4f);
                piece.transform.rotation = Random.rotation;
                var rb = piece.AddComponent<Rigidbody>();
                rb.mass = s * 3f;
                rb.linearVelocity = new Vector3(Random.Range(-3f, 3f), Random.Range(1f, 4f), Random.Range(-3f, 3f));
                rb.angularVelocity = Random.insideUnitSphere * 5f;
                Destroy(piece, 8f);
            }
        }

        private void UpdateKnights()
        {
            var defenders = HordeBridge.Defenders;
            System.Array.Clear(_defenderUsed, 0, _defenderUsed.Length);
            for (int i = 0; i < defenders.Length; i++)
            {
                var d = defenders[i];
                int kind = Mathf.Clamp((int)d.Kind, 0, _defenderPools.Length - 1);
                var pool = _defenderPools[kind];
                int n = _defenderUsed[kind]++;
                if (n >= pool.Count) pool.Add(CreateDefender((DefenderKind)kind));
                var t = pool[n];
                t.gameObject.SetActive(true);

                float y = d.Kind switch
                {
                    DefenderKind.Helicopter => 7f,
                    DefenderKind.Boat => 0.25f,
                    DefenderKind.Knight => 0.9f,
                    _ => 0.6f
                };
                // paratroopers float down during their first seconds
                if (d.Drop == 1 && d.LifeTime < DefenderUnits.DropSeconds)
                    y = Mathf.Lerp(16f, y, d.LifeTime / DefenderUnits.DropSeconds);
                t.position = new Vector3(d.Position.x, y, d.Position.y);
                var to = d.Target - d.Position;
                if (to.x * to.x + to.y * to.y > 0.01f)
                    t.rotation = Quaternion.LookRotation(new Vector3(to.x, 0f, to.y));
                if (d.Kind == DefenderKind.Helicopter && t.childCount > 0)
                    t.GetChild(0).localRotation = Quaternion.Euler(0f, Time.time * 900f % 360f, 0f);
            }
            for (int k = 0; k < _defenderPools.Length; k++)
                for (int i = _defenderUsed[k]; i < _defenderPools[k].Count; i++)
                    _defenderPools[k][i].gameObject.SetActive(false);
        }

        private Transform CreateDefender(DefenderKind kind)
        {
            switch (kind)
            {
                case DefenderKind.Soldier:
                {
                    var g = MaterialFactory.Primitive(PrimitiveType.Capsule, "Soldier", _root, MaterialFactory.Lit(new Color(0.33f, 0.42f, 0.22f), 0.3f));
                    g.transform.localScale = new Vector3(0.55f, 0.6f, 0.55f);
                    return g.transform;
                }
                case DefenderKind.Police:
                {
                    var g = MaterialFactory.Primitive(PrimitiveType.Capsule, "Police", _root, MaterialFactory.Lit(new Color(0.12f, 0.2f, 0.55f), 0.3f));
                    g.transform.localScale = new Vector3(0.5f, 0.6f, 0.5f);
                    var cap = MaterialFactory.Primitive(PrimitiveType.Cube, "Cap", g.transform, MaterialFactory.Unlit(new Color(0.9f, 0.9f, 1f)));
                    cap.transform.localScale = new Vector3(0.9f, 0.2f, 0.9f);
                    cap.transform.localPosition = new Vector3(0f, 1f, 0f);
                    return g.transform;
                }
                case DefenderKind.Boat:
                {
                    var g = MaterialFactory.Primitive(PrimitiveType.Cube, "Gunboat", _root, MaterialFactory.Lit(new Color(0.4f, 0.45f, 0.5f), 0.5f));
                    g.transform.localScale = new Vector3(1.6f, 0.5f, 4f);
                    var cabin = MaterialFactory.Primitive(PrimitiveType.Cube, "Cabin", g.transform, MaterialFactory.Lit(new Color(0.85f, 0.85f, 0.9f), 0.5f));
                    cabin.transform.localScale = new Vector3(0.6f, 1.4f, 0.3f);
                    cabin.transform.localPosition = new Vector3(0f, 1f, -0.1f);
                    return g.transform;
                }
                case DefenderKind.Helicopter:
                {
                    var g = new GameObject("Helicopter");
                    g.transform.SetParent(_root, false);
                    var rotor = MaterialFactory.Primitive(PrimitiveType.Cube, "Rotor", g.transform, MaterialFactory.Unlit(new Color(0.15f, 0.15f, 0.15f)));
                    rotor.transform.localScale = new Vector3(6f, 0.05f, 0.35f);
                    rotor.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                    var body = MaterialFactory.Primitive(PrimitiveType.Capsule, "Body", g.transform, MaterialFactory.Lit(new Color(0.25f, 0.3f, 0.22f), 0.4f));
                    body.transform.localScale = new Vector3(1.2f, 1.1f, 1.2f);
                    body.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    var tail = MaterialFactory.Primitive(PrimitiveType.Cube, "Tail", g.transform, MaterialFactory.Lit(new Color(0.25f, 0.3f, 0.22f), 0.4f));
                    tail.transform.localScale = new Vector3(0.25f, 0.3f, 3f);
                    tail.transform.localPosition = new Vector3(0f, 0.2f, -2f);
                    return g.transform;
                }
                default:
                {
                    var k = MaterialFactory.Primitive(PrimitiveType.Capsule, "Knight", _root, MaterialFactory.Lit(new Color(0.85f, 0.85f, 0.95f), 0.6f));
                    k.transform.localScale = new Vector3(0.9f, 0.9f, 0.9f);
                    var plume = MaterialFactory.Primitive(PrimitiveType.Cube, "Plume", k.transform, MaterialFactory.Unlit(new Color(0.9f, 0.15f, 0.15f)));
                    plume.transform.localScale = new Vector3(0.25f, 0.5f, 0.6f);
                    plume.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                    return k.transform;
                }
            }
        }

        private void UpdateTelegraphs()
        {
            var strikes = HordeBridge.Strikes;
            EnsurePool(_telegraphOuter, strikes.Length, () => Disc("TelegraphOuter", new Color(1f, 0.15f, 0.1f, 0.25f)));
            EnsurePool(_telegraphInner, strikes.Length, () => Disc("TelegraphInner", new Color(1f, 0.3f, 0.1f, 0.45f)));

            for (int i = 0; i < _telegraphOuter.Count; i++)
            {
                bool active = i < strikes.Length;
                _telegraphOuter[i].gameObject.SetActive(active);
                _telegraphInner[i].gameObject.SetActive(active);
                if (!active) continue;

                var s = strikes[i];
                Color tint = StrikeColor(s.Type);
                float progress = s.TotalDelay > 0f ? 1f - Mathf.Clamp01(s.Delay / s.TotalDelay) : 1f;
                var pos = new Vector3(s.Center.x, 0.06f, s.Center.y);

                _telegraphOuter[i].position = pos;
                _telegraphOuter[i].localScale = new Vector3(s.Radius * 2f, 0.01f, s.Radius * 2f);
                SetDiscColor(_telegraphOuter[i], new Color(tint.r, tint.g, tint.b, 0.22f));

                _telegraphInner[i].position = pos + Vector3.up * 0.01f;
                float r = s.Radius * 2f * progress;
                _telegraphInner[i].localScale = new Vector3(r, 0.01f, r);
                SetDiscColor(_telegraphInner[i], new Color(tint.r, tint.g, tint.b, 0.5f));
            }
        }

        private void UpdateZones()
        {
            var zones = HordeBridge.Zones;
            int persistent = 0;
            for (int i = 0; i < zones.Length; i++) if (zones[i].Duration > 0f) persistent++;
            EnsurePool(_zoneDiscs, persistent, () => Disc("OilZone", new Color(0.08f, 0.06f, 0.04f, 0.75f)));

            int n = 0;
            for (int i = 0; i < zones.Length && n < _zoneDiscs.Count; i++)
            {
                var z = zones[i];
                if (z.Duration <= 0f) continue;
                var t = _zoneDiscs[n++];
                t.gameObject.SetActive(true);
                t.position = new Vector3(z.Center.x, 0.04f, z.Center.y);
                t.localScale = new Vector3(z.Radius * 2f, 0.01f, z.Radius * 2f);
                // fire flickers orange, oil stays dark tar
                if (z.Source == (byte)DefenseAbilityType.FireBomb)
                    SetDiscColor(t, new Color(1f, 0.35f + 0.15f * Mathf.Sin(Time.time * 9f + i), 0.05f, 0.55f));
                else
                    SetDiscColor(t, new Color(0.08f, 0.06f, 0.04f, 0.75f));
            }
            for (; n < _zoneDiscs.Count; n++) _zoneDiscs[n].gameObject.SetActive(false);
        }

        /// <summary>Blackout (dark disc) and Fear Wave (pulsing purple disc) while they last.</summary>
        private void UpdateAreaEffects()
        {
            var game = HordeBridge.Game;
            if (_blackoutDisc == null) _blackoutDisc = Disc("BlackoutZone", new Color(0.05f, 0.03f, 0.12f, 0.6f));
            if (_fearDisc == null) _fearDisc = Disc("FearZone", new Color(0.7f, 0.2f, 0.9f, 0.25f));
            bool battle = game.Phase == GamePhase.Battle;

            bool dark = battle && game.BlackoutTime > 0f;
            _blackoutDisc.gameObject.SetActive(dark);
            if (dark)
            {
                float r = AbilityCatalog.BlackoutRadius * 2f;
                _blackoutDisc.position = new Vector3(game.BlackoutCenter.x, 0.08f, game.BlackoutCenter.y);
                _blackoutDisc.localScale = new Vector3(r, 0.01f, r);
            }

            bool fear = battle && game.FearTime > 0f;
            _fearDisc.gameObject.SetActive(fear);
            if (fear)
            {
                float r = AbilityCatalog.FearRadius * 2f * (1f + 0.05f * Mathf.Sin(Time.time * 5f));
                _fearDisc.position = new Vector3(game.FearCenter.x, 0.07f, game.FearCenter.y);
                _fearDisc.localScale = new Vector3(r, 0.01f, r);
            }
        }

        private void UpdateDecoy()
        {
            var game = HordeBridge.Game;
            if (_decoyMarker == null)
            {
                var go = MaterialFactory.Primitive(PrimitiveType.Cylinder, "DecoyMarker", _root,
                    MaterialFactory.Transparent(new Color(0.75f, 0.3f, 1f, 0.5f), additive: true));
                _decoyMarker = go.transform;
            }
            bool active = game.Phase == GamePhase.Battle && game.DecoyTimeLeft > 0f;
            _decoyMarker.gameObject.SetActive(active);
            if (!active) return;
            float pulse = 1f + 0.15f * Mathf.Sin(Time.time * 6f);
            _decoyMarker.position = new Vector3(game.DecoyTarget.x, 3f, game.DecoyTarget.y);
            _decoyMarker.localScale = new Vector3(1.5f * pulse, 3f, 1.5f * pulse);
        }

        // ------------------------------------------------------------------ helpers

        private static Color StrikeColor(DefenseAbilityType type) => type switch
        {
            DefenseAbilityType.Catapult => new Color(1f, 0.15f, 0.1f),
            DefenseAbilityType.BoilingOil => new Color(1f, 0.55f, 0.05f),
            DefenseAbilityType.FieldRepair => new Color(0.3f, 1f, 0.4f),
            DefenseAbilityType.Sortie => new Color(1f, 0.9f, 0.2f),
            DefenseAbilityType.AirBomb => new Color(1f, 0.1f, 0.1f),
            DefenseAbilityType.FireBomb => new Color(1f, 0.4f, 0f),
            DefenseAbilityType.Artillery => new Color(0.95f, 0.25f, 0.6f),
            DefenseAbilityType.Paratroopers => new Color(0.55f, 0.8f, 0.3f),
            DefenseAbilityType.ArmedPolice => new Color(0.3f, 0.45f, 1f),
            DefenseAbilityType.Helicopters => new Color(0.85f, 0.9f, 1f),
            DefenseAbilityType.Gunboats => new Color(0.3f, 0.7f, 1f),
            _ => Color.white
        };

        private Transform Disc(string name, Color color)
        {
            var go = MaterialFactory.Primitive(PrimitiveType.Cylinder, name, _root,
                MaterialFactory.Instance(MaterialFactory.Transparent(color)));
            return go.transform;
        }

        private static void SetDiscColor(Transform disc, Color color)
        {
            var r = disc.GetComponent<Renderer>();
            MaterialFactory.SetColor(r.sharedMaterial, color);
        }

        private static void EnsurePool(List<Transform> pool, int count, System.Func<Transform> create)
        {
            while (pool.Count < count) pool.Add(create());
        }

        private void OnDestroy()
        {
            if (_root != null) Destroy(_root.gameObject);
        }
    }
}
