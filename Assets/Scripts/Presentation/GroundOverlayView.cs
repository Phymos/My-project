using HordeSimulator.ECS;
using HordeSimulator.Map;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Ground layers:
    ///  * terrain: the whole city (CityMap cells, castle plaza cleared) painted by cell type, shifted by
    ///    −WindowMin like the city buildings, cells outside the wave's window darkened (flat, so nothing
    ///    darkens the window itself); repainted when MapState.Version changes; hidden on the empty battlefield;
    ///  * overlay (grid sized, rebuilt when the grid resizes): corpse piles (always), pressure heatmap
    ///    (toggle with H) and, in Preparation, the spawn mask (allowed = green, forbidden walkable = red)
    ///    plus the brush-painted spawn cells and the brush ring under the cursor;
    ///  * a beacon on the point the horde actually stands on during Preparation.
    /// </summary>
    public class GroundOverlayView : MonoBehaviour
    {
        public float refreshInterval = 0.2f;
        public bool showHeatmap;
        public int corpseFullAt = 40;

        // old-map palette (tarih boyunca kuşatma): parchment, blank roads outlined in ink, washed parks and water
        public static readonly Color32 GroundColor = new Color32(222, 204, 166, 255);
        public static readonly Color32 RoadColor = new Color32(240, 228, 198, 255);
        public static readonly Color32 GreenColor = new Color32(184, 186, 128, 255);
        public static readonly Color32 WaterColor = new Color32(156, 180, 170, 255);
        public static readonly Color32 BridgeColor = new Color32(206, 182, 140, 255);
        public static readonly Color32 BuildingBaseColor = new Color32(36, 48, 62, 255);

        private static readonly Color32 MaskAllowed = new Color32(60, 210, 120, 22);
        private static readonly Color32 MaskForbidden = new Color32(225, 70, 60, 32);
        private static readonly Color32 PreviewOk = new Color32(255, 255, 255, 230);
        private static readonly Color32 PreviewBad = new Color32(255, 90, 60, 230);
        private static readonly Color32 Painted = new Color32(255, 214, 60, 200);

        // overlay (window sized)
        private Texture2D _texture;
        private Material _material;
        private Color32[] _pixels;
        private Color32[] _basePixels; // last full paint, without the cursor outline
        private GameObject _quad;
        private float _timer;
        private int2 _lastCursorCell = new int2(int.MinValue);

        // terrain (full city)
        private Texture2D _terrainTexture;
        private Material _terrainMaterial;
        private Texture2D _terrainTint; // crisp ground: safe district + window brightness per cell
        private CityMap _maskCity;      // crisp ground: masks built for this city / plaza
        private RectInt _maskPlaza;

        // crisp ground: where the horde is now (R, smoothed) and where it has been (G, kept for the whole city)
        private Texture2D _hordeTexture;
        private float[] _mass, _trail;
        private byte[] _hordeBytes;
        private CityMap _hordeCity;
        /// <summary>Trail gained per second by a cell with units in it (full after ~1.5 s of a crowd, ~6 s of a few units).</summary>
        public float trailPerSecond = 0.18f;
        private GameObject _terrainQuad;
        private CityMap _terrainCity;
        private Vector2Int _terrainSite;
        private int _terrainVersion = int.MinValue;
        private int _terrainLayout = int.MinValue;

        // spawn beacon
        private Transform _beacon;

        private bool _fireHidden;

        private void LateUpdate()
        {
            // fire trial: plain map (no safe-zone tint, no horde carpet, no spawn overlay)
            if (TrialMode.Active != _fireHidden)
            {
                _fireHidden = TrialMode.Active;
                if (_terrainMaterial != null && _terrainMaterial.HasProperty("_SafeAmount"))
                {
                    _terrainMaterial.SetFloat("_SafeAmount", _fireHidden ? 0f : 0.3f);
                    _terrainMaterial.SetFloat("_MassAmount", _fireHidden ? 0f : 0.85f);
                    _terrainMaterial.SetFloat("_TrailAmount", _fireHidden ? 0f : 0.6f);
                    _terrainMaterial.SetFloat("_WindowDim", _fireHidden ? 0f : 1f);
                }
                if (_quad != null) _quad.SetActive(!_fireHidden);
                if (_beacon != null) _beacon.gameObject.SetActive(!_fireHidden);
            }
            if (_fireHidden) return;
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame &&
                !StrategyCameraController.HotkeysBlocked())
            {
                showHeatmap = !showHeatmap;
                _timer = 0f;
            }

            if (!HordeBridge.IsReady)
            {
                SetBeacon(false, default);
                return;
            }
            HordeBridge.Sync();
            var game = HordeBridge.Game;
            UpdateTerrain();
            UpdateBeacon(game);

            var data = HordeBridge.Battlefield;
            if (!data.IsCreated) return;

            // in Preparation the cursor outline follows the mouse cell, not the slow refresh timer
            bool prep = game.Phase == GamePhase.Preparation;
            int2 cursor = prep ? CursorCell(data.Width, data.Height) : new int2(int.MinValue);
            bool cursorMoved = math.any(cursor != _lastCursorCell);

            _timer -= Time.unscaledDeltaTime;
            bool full = _timer <= 0f || _texture == null || _texture.width != data.Width || _texture.height != data.Height;
            if (!full && !cursorMoved) return;
            _lastCursorCell = cursor;

            EnsureTexture(data.Width, data.Height);
            if (full)
            {
                _timer = refreshInterval;
                Paint(data, prep);
                System.Array.Copy(_pixels, _basePixels, _pixels.Length);
            }
            else
            {
                System.Array.Copy(_basePixels, _pixels, _pixels.Length); // cursor moved: only the outline changes
            }
            if (prep)
            {
                // brush-painted spawn cells (≤ budget, cheap to redraw on every cursor move)
                var paint = HordeBridge.SpawnPaint;
                int n = data.Width * data.Height;
                for (int i = 0; i < paint.Length; i++)
                {
                    int idx = paint[i].Index;
                    if (idx >= 0 && idx < n) _pixels[idx] = Painted;
                }
                if (cursor.x >= 0)
                {
                    bool ok = HordeBridge.TryGetFlow(out var flow) && flow.Length == n &&
                              SpawnRules.IsAllowed(cursor, data.Width, data.Height, HordeBridge.Grid.TargetCell, HordeBridge.Config, flow, HordeBridge.Grid.ProtectHalf, HordeBridge.Grid.SecondProtect);
                    PaintRing(cursor, HordeHUD.BrushRadius, data.Width, data.Height, ok ? PreviewOk : PreviewBad);
                }
            }
            _texture.SetPixels32(_pixels);
            _texture.Apply(false);
        }

        // ------------------------------------------------------------------ overlay

        private void Paint(in BattlefieldData data, bool prep)
        {
            int width = data.Width, height = data.Height;
            int n = width * height;
            var cfg = HordeBridge.Config;
            var grid = HordeBridge.Grid;
            bool haveFlow = HordeBridge.TryGetFlow(out var flow) && flow.Length == n;
            bool mask = prep && haveFlow;

            for (int i = 0; i < n; i++)
            {
                Color32 c = new Color32(0, 0, 0, 0);
                if (mask)
                {
                    var f = flow[i];
                    if (f.IsWalkable == 1 && f.Distance < float.MaxValue)
                    {
                        var cell = new int2(i % width, i / width);
                        c = SpawnRules.IsAllowed(cell, width, height, grid.TargetCell, cfg, flow, grid.ProtectHalf, grid.SecondProtect) ? MaskAllowed : MaskForbidden;
                    }
                    else if (f.IsWalkable == 1)
                    {
                        c = MaskForbidden; // walkable but cut off from the castle
                    }
                }

                int corpses = data.Corpses[i];
                if (corpses > 0)
                {
                    float k = Mathf.Clamp01(corpses / (float)corpseFullAt);
                    c = new Color32((byte)(70 + 90 * k), (byte)(10 + 10 * k), (byte)(14 + 6 * k), (byte)(90 + 150 * k));
                }
                if (showHeatmap)
                {
                    int d = data.DensityPrev[i];
                    if (d > 0)
                    {
                        float k = Mathf.Clamp01(d / 12f);
                        var heat = Color32.Lerp(new Color32(255, 200, 0, 60), new Color32(255, 30, 0, 200), k);
                        c = c.a > heat.a ? c : heat;
                    }
                    if (data.Attackers[i] > 0) c = new Color32(255, 255, 255, 220);
                }
                _pixels[i] = c;
            }
        }

        private void PaintRing(int2 center, float radius, int width, int height, Color32 color)
        {
            int steps = math.max(12, (int)(radius * 8f));
            for (int s = 0; s < steps; s++)
            {
                float a = s * 2f * math.PI / steps;
                int x = center.x + (int)math.round(math.cos(a) * radius);
                int z = center.y + (int)math.round(math.sin(a) * radius);
                if (x >= 0 && z >= 0 && x < width && z < height) _pixels[z * width + x] = color;
            }
            if (center.x >= 0 && center.y >= 0 && center.x < width && center.y < height)
                _pixels[center.y * width + center.x] = color;
        }

        private static int2 CursorCell(int width, int height)
        {
            if (!StrategyCameraController.MouseGroundPoint(Camera.main, out var p)) return new int2(int.MinValue);
            var grid = HordeBridge.Grid;
            float cs = grid.CellSize > 0f ? grid.CellSize : 1f;
            var cell = new int2((int)math.floor((p.x - grid.GridOrigin.x) / cs), (int)math.floor((p.z - grid.GridOrigin.z) / cs));
            if (cell.x < 0 || cell.y < 0 || cell.x >= width || cell.y >= height) return new int2(int.MinValue);
            return cell;
        }

        private void EnsureTexture(int width, int height)
        {
            if (_texture != null && _texture.width == width && _texture.height == height) return;

            // grid resizes every wave on a city: free the old texture / material before replacing them
            if (_texture != null) Destroy(_texture);
            if (_material != null) Destroy(_material);

            _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                name = "GroundOverlay"
            };
            _pixels = new Color32[width * height];
            _basePixels = new Color32[width * height];

            if (_quad == null)
            {
                _quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _quad.name = "GroundOverlay";
                Destroy(_quad.GetComponent<Collider>());
                _quad.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            var grid = HordeBridge.Grid;
            float w = width * grid.CellSize;
            float h = height * grid.CellSize;
            _quad.transform.position = new Vector3(grid.GridOrigin.x + w * 0.5f, 0.03f, grid.GridOrigin.z + h * 0.5f);
            _quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            _quad.transform.localScale = new Vector3(w, h, 1f);

            _material = MaterialFactory.Instance(MaterialFactory.Transparent(Color.white));
            _material.name = "GroundOverlay";
            SetTexture(_material, _texture);
            _quad.GetComponent<Renderer>().sharedMaterial = _material;
        }

        // ------------------------------------------------------------------ terrain

        private void UpdateTerrain()
        {
            var map = HordeBridge.MapState;
            var city = HordeBridge.CurrentCity;
            bool show = map.HasCity == 1 && city != null && city.Cells != null;
            if (!show)
            {
                if (_terrainQuad != null) _terrainQuad.SetActive(false);
                return;
            }

            int layout = HordeBridge.Castle.LayoutVersion; // the safe zone moves when the AI re-plans
            if (_terrainCity != city || _terrainSite != HordeBridge.CurrentSite || _terrainTexture == null ||
                map.Version != _terrainVersion || layout != _terrainLayout)
            {
                var window = new RectInt(map.WindowMin.x, map.WindowMin.y, map.WindowSize, map.WindowSize);
                BuildTerrain(city, HordeBridge.CurrentSite, window);
                _terrainVersion = map.Version;
                _terrainLayout = layout;
            }

            _terrainQuad.SetActive(true);
            if (GroundShader != null) UpdateHorde(city, map);
            float s = city.Size;
            _terrainQuad.transform.position = new Vector3(s * 0.5f - map.WindowMin.x, 0.01f, s * 0.5f - map.WindowMin.y);
        }

        private static Shader _groundShader;
        private static bool _groundShaderLoaded;

        /// <summary>Crisp ground shader (Resources/HordeCityGround); null when missing or unsupported (old texture then).</summary>
        private static Shader GroundShader
        {
            get
            {
                if (!_groundShaderLoaded)
                {
                    _groundShaderLoaded = true;
                    _groundShader = Resources.Load<Shader>("HordeCityGround");
                    if (_groundShader != null && !_groundShader.isSupported) _groundShader = null;
                }
                return _groundShader;
            }
        }

        private void BuildTerrain(CityMap city, Vector2Int site, RectInt window)
        {
            _terrainCity = city;
            _terrainSite = site;
            int size = city.Size;
            // fine terrain (4x) when available: smooth road / water / park edges; buildings are meshes on top
            bool fine = city.Detail != null && city.DetailScale > 1 && city.Detail.Length == size * size * city.DetailScale * city.DetailScale;
            int scale = fine ? city.DetailScale : 1;
            int texSize = size * scale;

            if (_terrainQuad == null)
            {
                _terrainQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _terrainQuad.name = "CityTerrain";
                Destroy(_terrainQuad.GetComponent<Collider>());
                var r = _terrainQuad.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = true;
                _terrainQuad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                if (GroundShader != null) _terrainMaterial = new Material(GroundShader);
                else _terrainMaterial = MaterialFactory.Instance(MaterialFactory.Unlit(Color.white));
                _terrainMaterial.name = "CityTerrain";
                r.sharedMaterial = _terrainMaterial;
            }
            _terrainQuad.transform.localScale = new Vector3(size, size, 1f);

            var plaza = PlazaRect(site);
            if (GroundShader != null) BuildCrispTerrain(city, window, plaza, fine, scale, texSize);
            else BuildPixelTerrain(city, window, plaza, fine, scale, texSize);
        }

        /// <summary>
        /// Distance-field masks (fine resolution) + a per-cell tint (safe district, darker outside the wave's
        /// window), drawn by HordeSimulator/CityGround: sharp edges at any zoom, building shadows on the ground.
        /// </summary>
        private void BuildCrispTerrain(CityMap city, RectInt window, RectInt plaza, bool fine, int scale, int texSize)
        {
            // the masks only change with the city (and the castle plaza); the tint below changes every wave
            if (_maskCity != city || _maskPlaza != plaza || _terrainTexture == null || _terrainTexture.width != texSize)
            {
                BuildMasks(city, plaza, fine, scale, texSize);
                _maskCity = city;
                _maskPlaza = plaza;
            }
            TintAndBind(city, window);
        }

        private void BuildMasks(CityMap city, RectInt plaza, bool fine, int scale, int texSize)
        {
            int size = city.Size;
            var types = new byte[texSize * texSize];
            for (int z = 0; z < texSize; z++)
            for (int x = 0; x < texSize; x++)
            {
                int i = z * texSize + x;
                var cell = new Vector2Int(x / scale, z / scale);
                byte t = fine ? city.Detail[i] : city.Cells[cell.y * size + cell.x];
                if (plaza.Contains(cell)) t = (byte)CellType.Ground;
                types[i] = t;
            }
            var masks = TerrainSdf.Build(types, texSize);
            if (_terrainTexture == null || _terrainTexture.width != texSize)
            {
                if (_terrainTexture != null) Destroy(_terrainTexture);
                // linear: the distance values must not be gamma corrected
                _terrainTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false, true)
                {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 4, name = "CityTerrainMasks"
                };
            }
            _terrainTexture.SetPixels32(masks);
            _terrainTexture.Apply(false);
        }

        private void TintAndBind(CityMap city, RectInt window)
        {
            int size = city.Size;
            var plan = CityDefensePlanner.LastPlan;
            var tint = new Color32[size * size];
            byte outside = (byte)Mathf.RoundToInt(255f * CityView.OutsideBrightness);
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                bool district = plan != null && plan.InDistrict(x - window.xMin, z - window.yMin);
                bool inside = window.Contains(new Vector2Int(x, z));
                tint[z * size + x] = new Color32(district ? (byte)255 : (byte)0, inside ? (byte)255 : outside, 0, 255);
            }
            if (_terrainTint == null || _terrainTint.width != size)
            {
                if (_terrainTint != null) Destroy(_terrainTint);
                // sRGB like the old darkened pixels: brightness 0.38 means the same as before
                _terrainTint = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "CityTerrainTint"
                };
            }
            _terrainTint.SetPixels32(tint);
            _terrainTint.Apply(false);

            var m = _terrainMaterial;
            m.SetTexture("_MaskTex", _terrainTexture);
            m.SetTexture("_TintTex", _terrainTint);
            m.SetColor("_GroundColor", GroundColor);
            m.SetColor("_GreenColor", GreenColor);
            m.SetColor("_WaterColor", WaterColor);
            m.SetColor("_RoadColor", RoadColor);
            m.SetColor("_BridgeColor", BridgeColor);
            m.SetColor("_SafeColor", new Color32(96, 128, 186, 255));
            m.SetFloat("_SafeAmount", 0.3f);
            m.SetColor("_HordeColor", new Color32(150, 28, 22, 255));
            m.SetColor("_TrailColor", new Color32(214, 150, 128, 255));
            m.SetFloat("_CellCount", city.Size);
            var paper = Resources.Load<Texture2D>("HordePaper");
            if (paper != null)
            {
                m.SetTexture("_PaperTex", paper);
                Shader.SetGlobalTexture("_HordePaperGlobal", paper); // buildings print on the same paper
            }
            var stains = Resources.Load<Texture2D>("HordeParchment");
            if (stains != null) m.SetTexture("_StainTex", stains);
        }

        /// <summary>
        /// The horde on the ground: a smoothed density carpet under the units (crowds read as one living mass)
        /// and a trail that stays where they have walked, so the city slowly turns the horde's colour.
        /// Full-map cells like the tint; the trail is kept for the whole siege and cleared with a new city.
        /// </summary>
        private void UpdateHorde(CityMap city, in MapState map)
        {
            int size = city.Size, n = size * size;
            if (_hordeCity != city || _mass == null || _mass.Length != n)
            {
                _hordeCity = city;
                _mass = new float[n];
                _trail = new float[n];
                _hordeBytes = new byte[n * 4];
                if (_hordeTexture != null) Destroy(_hordeTexture);
                _hordeTexture = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
                {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "CityHorde"
                };
                _terrainMaterial.SetTexture("_HordeTex", _hordeTexture);
            }

            var data = HordeBridge.Battlefield;
            if (!data.IsCreated) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return; // paused: nothing moves
            float follow = 1f - Mathf.Exp(-dt * 10f);
            bool battle = HordeBridge.Game.Phase == GamePhase.Battle; // standing around in Preparation leaves no mark
            for (int f = 0; f < n; f++) _mass[f] *= 1f - follow; // everywhere: no ghosts when the window moves
            int w = data.Width, h = data.Height;
            var density = data.Density;
            for (int z = 0; z < h; z++)
            {
                int fz = z + map.WindowMin.y;
                if (fz < 0 || fz >= size) continue;
                for (int x = 0; x < w; x++)
                {
                    int fx = x + map.WindowMin.x;
                    if (fx < 0 || fx >= size) continue;
                    int units = density[z * w + x];
                    if (units <= 0) continue;
                    int f = fz * size + fx;
                    _mass[f] += Mathf.Clamp01(units / 5f) * follow;
                    if (battle) _trail[f] = Mathf.Min(1f, _trail[f] + trailPerSecond * Mathf.Min(units, 6) * dt);
                }
            }
            for (int f = 0, b = 0; f < n; f++, b += 4)
            {
                _hordeBytes[b] = (byte)(_mass[f] * 255f);
                _hordeBytes[b + 1] = (byte)(_trail[f] * 255f);
            }
            _hordeTexture.SetPixelData(_hordeBytes, 0);
            _hordeTexture.Apply(false);
        }

        /// <summary>Fallback without the shader: one colour per pixel (blurs when the camera comes close).</summary>
        private void BuildPixelTerrain(CityMap city, RectInt window, RectInt plaza, bool fine, int scale, int texSize)
        {
            int size = city.Size;
            if (_terrainTexture == null || _terrainTexture.width != texSize || _terrainTexture.height != texSize)
            {
                if (_terrainTexture != null) Destroy(_terrainTexture);
                _terrainTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    anisoLevel = 4,
                    name = "CityTerrain"
                };
            }

            var plan = CityDefensePlanner.LastPlan;
            var pixels = new Color32[texSize * texSize];
            var safeTint = new Color32(70, 130, 185, 255);
            for (int z = 0; z < texSize; z++)
            for (int x = 0; x < texSize; x++)
            {
                int i = z * texSize + x;
                var cell = new Vector2Int(x / scale, z / scale);
                var t = (CellType)(fine ? city.Detail[i] : city.Cells[cell.y * size + cell.x]);
                if (plaza.Contains(cell)) t = CellType.Ground;
                // under the building meshes the ground just continues (no dark halo around polygons)
                if (fine && t == CellType.Building) t = CellType.Ground;
                var c = ColorOf(t);
                if (plan != null && t != CellType.Water && plan.InDistrict(cell.x - window.xMin, cell.y - window.yMin))
                    c = Color32.Lerp(c, safeTint, 0.35f); // the safe zone glows a little
                pixels[i] = window.Contains(cell) ? c : Darken(c, CityView.OutsideBrightness);
            }
            _terrainTexture.SetPixels32(pixels);
            _terrainTexture.Apply(false);
            SetTexture(_terrainMaterial, _terrainTexture);
        }

        /// <summary>Castle footprint + plaza margin around the site (full-map cells, max exclusive): cleared to Ground.</summary>
        public static RectInt PlazaRect(Vector2Int site)
        {
            if (HordeBridge.CityDefenseActive) return new RectInt(0, 0, 0, 0); // city defense: no castle, no plaza
            var rel = CastleLayout.FootprintRelative;
            int m = MapSuitability.PlazaMargin;
            return new RectInt(site.x + rel.xMin - m, site.y + rel.yMin - m, rel.width + 2 * m, rel.height + 2 * m);
        }

        public static Color32 Darken(Color32 c, float k) =>
            new Color32((byte)(c.r * k), (byte)(c.g * k), (byte)(c.b * k), c.a);

        public static Color32 ColorOf(CellType t) => t switch
        {
            CellType.Road => RoadColor,
            CellType.Green => GreenColor,
            CellType.Water => WaterColor,
            CellType.Bridge => BridgeColor,
            CellType.Building => BuildingBaseColor,
            _ => GroundColor
        };

        private static void SetTexture(Material m, Texture t)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
            m.mainTexture = t;
        }

        // ------------------------------------------------------------------ spawn beacon

        private void UpdateBeacon(in GameState game)
        {
            bool show = game.Phase == GamePhase.Preparation && game.UnitsSpawned > 0 && game.RequestSpawn == 0;
            SetBeacon(show, game.SpawnPoint);
        }

        private void SetBeacon(bool show, float2 point)
        {
            if (_beacon == null)
            {
                if (!show) return;
                var go = MaterialFactory.Primitive(PrimitiveType.Cylinder, "SpawnBeacon", null,
                    MaterialFactory.Transparent(new Color(1f, 0.85f, 0.2f, 0.45f), additive: true));
                _beacon = go.transform;
                var ring = MaterialFactory.Primitive(PrimitiveType.Cylinder, "SpawnBeaconRing", _beacon,
                    MaterialFactory.Transparent(new Color(1f, 0.85f, 0.2f, 0.35f), additive: true));
                // child of a (0.8, 7, 0.8) pillar: a flat 6 m wide disc at the foot
                ring.transform.localScale = new Vector3(6f / 0.8f, 0.02f / 7f, 6f / 0.8f);
                ring.transform.localPosition = new Vector3(0f, -1f, 0f);
            }
            _beacon.gameObject.SetActive(show);
            if (!show) return;
            _beacon.localScale = new Vector3(0.8f, 7f, 0.8f);
            _beacon.position = new Vector3(point.x, 7f, point.y);
        }

        private void OnDestroy()
        {
            if (_quad != null) Destroy(_quad);
            if (_texture != null) Destroy(_texture);
            if (_material != null) Destroy(_material);
            if (_terrainQuad != null) Destroy(_terrainQuad);
            if (_terrainTexture != null) Destroy(_terrainTexture);
            if (_terrainMaterial != null) Destroy(_terrainMaterial);
            if (_terrainTint != null) Destroy(_terrainTint);
            if (_hordeTexture != null) Destroy(_hordeTexture);
            if (_beacon != null) Destroy(_beacon.gameObject);
        }
    }
}
