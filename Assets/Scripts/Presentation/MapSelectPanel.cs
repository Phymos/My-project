using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Map selection screen (IMGUI, Turkish), drawn by <see cref="HordeHUD"/> in the MapSelect phase:
    /// bundled cities, place search (Nominatim, max 5 results), latitude / longitude fields, download with
    /// progress / error text, a 320 px preview with the wave-1 window and the whole area framed, the
    /// suitability verdict, "Bu şehirde başla" and "Boş arazide oyna".
    /// Network and parsing run asynchronously (continuations come back on Unity's main thread); the
    /// simulation is only touched through <see cref="HordeBridge"/>.
    /// </summary>
    public class MapSelectPanel : MonoBehaviour
    {
        public const string Attribution = "© OpenStreetMap katkıcıları";
        public const string SearchErrorTr = "Arama yapılamadı (ağ bağlantısını kontrol et). Hazır şehirlerden birini deneyebilirsin.";
        public const string GenericErrorTr = "Harita hazırlanamadı. Hazır şehirlerden birini deneyebilirsin.";
        private const int PreviewPixels = 320;
        private const int MaxResults = 5;

        private CityMapService _service;
        private Geocoder _geocoder;
        private IReadOnlyList<BundledMapEntry> _bundled = Array.Empty<BundledMapEntry>();
        private string _bundledError;

        private string _search = "";
        private List<GeocodeResult> _results = new List<GeocodeResult>();
        private string _latText = "";
        private string _lonText = "";

        private bool _busy;
        private string _progress = "";
        private string _error = "";
        private int _op;
        private CancellationTokenSource _cts;

        private CityMap _map;
        private string _mapName = "";
        private SuitabilityResult _suitability;
        private int _seed;
        private bool _checked;
        private Texture2D _preview;

        private GUIStyle _label, _small, _title, _button, _big, _warn, _ok, _field, _centerSmall;
        private Texture2D _white;

        /// <summary>Called by <see cref="HordeGameRoot"/>: the service (cache + Overpass client) to load maps with.</summary>
        public void Init(CityMapService service)
        {
            _service = service;
        }

        private void Awake()
        {
            try
            {
                _bundled = BundledMaps.List();
            }
            catch (Exception e)
            {
                Debug.LogWarning("Hazır şehir listesi okunamadı: " + e);
                _bundledError = "Hazır şehir listesi okunamadı.";
            }
        }

        // ------------------------------------------------------------------ parsing

        /// <summary>
        /// Parses a coordinate typed with either a comma or a dot as the decimal separator
        /// (InvariantCulture after normalizing). Never throws; false when invalid or outside [min, max].
        /// </summary>
        public static bool TryParseCoordinate(string text, double min, double max, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim().Replace(',', '.');
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            if (double.IsNaN(value) || double.IsInfinity(value)) return false;
            return value >= min && value <= max;
        }

        // ------------------------------------------------------------------ async work

        private CancellationToken BeginOp(out int op)
        {
            // cancel (not dispose) the previous request: its awaits may still touch the token
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            op = ++_op;
            _busy = true;
            _error = "";
            return _cts.Token;
        }

        private void EndOp(int op)
        {
            if (op != _op) return;
            _busy = false;
            _progress = "";
        }

        private async void Search()
        {
            string text = _search;
            if (string.IsNullOrWhiteSpace(text)) return;
            var ct = BeginOp(out int op);
            _progress = "Aranıyor...";
            _results = new List<GeocodeResult>();
            try
            {
                if (_geocoder == null) _geocoder = new Geocoder();
                var found = await _geocoder.SearchAsync(text, ct);
                if (op != _op) return;
                if (found.Count > MaxResults) found.RemoveRange(MaxResults, found.Count - MaxResults);
                _results = found;
                if (found.Count == 0) _error = "Sonuç bulunamadı.";
            }
            catch (OperationCanceledException)
            {
                // a newer request replaced this one
            }
            catch (Exception e)
            {
                Debug.LogWarning("Yer arama başarısız: " + e);
                if (op == _op) _error = SearchErrorTr;
            }
            finally
            {
                EndOp(op);
            }
        }

        private async void Load(MapRequest request, string name)
        {
            if (_service == null)
            {
                _error = GenericErrorTr;
                return;
            }
            var ct = BeginOp(out int op);
            _progress = "Hazırlanıyor...";
            _checked = false;
            _map = null;
            _mapName = name;
            int window = MapBuildSystem.WindowSize(HordeBridge.IsReady ? HordeBridge.Config : GameConfig.Default, 1,
                CityMapService.MapSize);
            var progress = new Progress<string>(p => { if (op == _op) _progress = p; });
            try
            {
                var result = await _service.LoadAsync(request, progress, ct);
                if (op != _op) return;
                if (!result.Ok || result.Map == null)
                {
                    _error = string.IsNullOrEmpty(result.ErrorTr) ? GenericErrorTr : result.ErrorTr;
                    return;
                }

                _progress = "Uygunluk denetleniyor...";
                var map = result.Map;
                int win = Mathf.Min(window, map.Size);
                var config = HordeBridge.IsReady ? HordeBridge.Config : GameConfig.Default;
                var verdict = await Task.Run(() => MapSuitability.Check(map, win), ct);
                if (op != _op) return;
                // what the defense AI would build in wave 1 (the real build runs again when the wave starts)
                int seed = UnityEngine.Random.Range(1, int.MaxValue / 2);
                var plan = verdict.Ok ? await Task.Run(() => PreviewPlan(map, win, config, seed), ct) : null;
                if (op != _op) return;

                _map = map;
                _seed = seed;
                _suitability = verdict;
                _checked = true;
                BuildPreview(map, win, verdict, plan);
            }
            catch (OperationCanceledException)
            {
                // replaced by a newer request
            }
            catch (Exception e)
            {
                Debug.LogWarning("Harita yüklenemedi: " + e);
                if (op == _op) _error = GenericErrorTr;
            }
            finally
            {
                EndOp(op);
            }
        }

        private void LoadFromFields()
        {
            if (!TryParseCoordinate(_latText, -85, 85, out double lat) ||
                !TryParseCoordinate(_lonText, -180, 180, out double lon)) return;
            Load(new MapRequest { Lat = lat, Lon = lon },
                $"{lat.ToString("0.0000", CultureInfo.InvariantCulture)}, {lon.ToString("0.0000", CultureInfo.InvariantCulture)}");
        }

        private void StartCity()
        {
            if (_map == null || !_checked || !_suitability.Ok) return;
            if (!HordeBridge.LoadCity(_map, _suitability.Site, _seed))
                _error = "Harita başlatılamadı (oyun harita seçiminde değil).";
        }

        private void StartEmpty()
        {
            if (!HordeBridge.LoadEmptyMap())
                _error = "Boş arazi başlatılamadı (oyun harita seçiminde değil).";
        }

        // ------------------------------------------------------------------ preview

        /// <summary>Wave-1 defense plan on the centered window (same input the ECS build uses).</summary>
        private static DefensePlan PreviewPlan(CityMap map, int window, GameConfig config, int seed)
        {
            int w0 = (map.Size - window) / 2;
            var t = new byte[window * window];
            var ids = new int[window * window];
            for (int z = 0; z < window; z++)
            for (int x = 0; x < window; x++)
            {
                int m = (z + w0) * map.Size + x + w0;
                t[z * window + x] = map.Cells[m];
                ids[z * window + x] = map.BuildingByCell != null ? map.BuildingByCell[m] : -1;
            }
            var heights = new float[map.Buildings.Count];
            for (int i = 0; i < heights.Length; i++) heights[i] = map.Buildings[i].HeightMeters;
            return CityDefensePlanner.Plan(t, ids, heights, window, window, 1, config, null,
                CityDefensePlanner.RunSeed(seed, 1));
        }

        private void BuildPreview(CityMap map, int window, in SuitabilityResult verdict, DefensePlan plan)
        {
            if (_preview == null)
            {
                _preview = new Texture2D(PreviewPixels, PreviewPixels, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    name = "MapPreview"
                };
            }

            var pixels = new Color32[PreviewPixels * PreviewPixels];
            float k = map.Size / (float)PreviewPixels;
            int w0 = (map.Size - window) / 2;
            // defended structures of the wave-1 plan, in full-map cells
            var defended = new Dictionary<int, SegmentKind>();
            if (plan != null)
                foreach (var st in plan.Structures)
                    foreach (int c in st.Cells)
                        defended[(c / window + w0) * map.Size + c % window + w0] = st.Kind;
            for (int py = 0; py < PreviewPixels; py++)
            for (int px = 0; px < PreviewPixels; px++)
            {
                int x = Mathf.Min(map.Size - 1, (int)(px * k));
                int z = Mathf.Min(map.Size - 1, (int)(py * k));
                var t = map.Get(x, z);
                var color = GroundOverlayView.ColorOf(t);
                if (defended.TryGetValue(z * map.Size + x, out var kind))
                    color = kind == SegmentKind.SafeZone ? new Color32(255, 210, 45, 255)
                        : kind == SegmentKind.Garrison ? new Color32(160, 110, 230, 255)
                        : new Color32(190, 240, 255, 255);
                pixels[py * PreviewPixels + px] = color;
            }

            // whole area (white) and the wave-1 window (yellow)
            Frame(pixels, 0, 0, PreviewPixels - 1, PreviewPixels - 1, new Color32(255, 255, 255, 255));
            int f0 = Mathf.RoundToInt(w0 / k), f1 = Mathf.RoundToInt((w0 + window) / k) - 1;
            Frame(pixels, f0, f0, f1, f1, new Color32(200, 200, 200, 255));
            if (plan != null && !plan.IsEmpty && plan.DistrictMask != null)
            {
                // the districts' real shape (streets + buildings), tinted cyan
                int mw = plan.MaskWidth, mh = plan.DistrictMask.Length / Mathf.Max(1, mw);
                var tint = new Color32(90, 220, 255, 255);
                for (int z = 0; z < mh; z++)
                for (int x = 0; x < mw; x++)
                {
                    if (!plan.DistrictMask[z * mw + x]) continue;
                    int px = Mathf.FloorToInt((x + w0) / k), pz = Mathf.FloorToInt((z + w0) / k);
                    if (px < 0 || pz < 0 || px >= PreviewPixels || pz >= PreviewPixels) continue;
                    int pi = pz * PreviewPixels + px;
                    pixels[pi] = Color32.Lerp(pixels[pi], tint, 0.55f);
                }
            }
            _preview.SetPixels32(pixels);
            _preview.Apply(false);
        }

        private static void Frame(Color32[] p, int x0, int y0, int x1, int y1, Color32 c)
        {
            for (int x = x0; x <= x1; x++) { SetPixel(p, x, y0, c); SetPixel(p, x, y1, c); }
            for (int y = y0; y <= y1; y++) { SetPixel(p, x0, y, c); SetPixel(p, x1, y, c); }
        }

        private static void SetPixel(Color32[] p, int x, int y, Color32 c)
        {
            if (x < 0 || y < 0 || x >= PreviewPixels || y >= PreviewPixels) return;
            p[y * PreviewPixels + x] = c;
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Draws the panel centered in a (w x h) GUI area (HUD scale already applied). Returns its rect.</summary>
        public Rect Draw(float w, float h)
        {
            EnsureStyles();
            var r = new Rect(w * 0.5f - 560, Mathf.Max(64, h * 0.5f - 400), 1120, 800);
            var old = GUI.color;
            GUI.color = new Color(0.05f, 0.06f, 0.09f, 0.9f);
            GUI.DrawTexture(r, _white);
            GUI.color = old;

            GUI.Label(new Rect(r.x + 20, r.y + 12, 600, 34), "Harita Seç: gerçek bir şehre saldır", _title);

            // ---------------- left column
            float x = r.x + 20, y = r.y + 58, cw = 560;
            GUI.Label(new Rect(x, y, cw, 24), "Hazır şehirler", _label);
            y += 28;
            if (!string.IsNullOrEmpty(_bundledError)) { GUI.Label(new Rect(x, y, cw, 22), _bundledError, _warn); y += 26; }
            GUI.enabled = !_busy;
            for (int i = 0; i < _bundled.Count; i++)
            {
                var e = _bundled[i];
                var br = new Rect(x + (i % 2) * (cw / 2 + 4), y + (i / 2) * 42, cw / 2 - 4, 36);
                if (GUI.Button(br, e.NameTr, _button)) Load(new MapRequest { BundledId = e.Id, Lat = e.Lat, Lon = e.Lon }, e.NameTr);
            }
            GUI.enabled = true;
            y += ((_bundled.Count + 1) / 2) * 42 + 12;

            GUI.Label(new Rect(x, y, cw, 24), "Yer ara", _label);
            y += 28;
            _search = GUI.TextField(new Rect(x, y, cw - 110, 32), _search ?? "", 120, _field);
            GUI.enabled = !_busy && !string.IsNullOrWhiteSpace(_search);
            if (GUI.Button(new Rect(x + cw - 100, y, 100, 32), "Ara", _button)) Search();
            GUI.enabled = true;
            y += 38;
            for (int i = 0; i < _results.Count && i < MaxResults; i++)
            {
                var res = _results[i];
                string name = res.DisplayName.Length > 70 ? res.DisplayName.Substring(0, 67) + "..." : res.DisplayName;
                GUI.enabled = !_busy;
                if (GUI.Button(new Rect(x, y, cw, 28), name, ResultStyle()))
                {
                    _latText = res.Lat.ToString("0.0000", CultureInfo.InvariantCulture);
                    _lonText = res.Lon.ToString("0.0000", CultureInfo.InvariantCulture);
                    Load(new MapRequest { Lat = res.Lat, Lon = res.Lon }, name);
                }
                GUI.enabled = true;
                y += 31;
            }
            y += 8;

            GUI.Label(new Rect(x, y, 120, 28), "Enlem", _label);
            _latText = GUI.TextField(new Rect(x + 90, y, 180, 30), _latText ?? "", 24, _field);
            GUI.Label(new Rect(x + 290, y, 120, 28), "Boylam", _label);
            _lonText = GUI.TextField(new Rect(x + 380, y, 180, 30), _lonText ?? "", 24, _field);
            y += 34;
            bool latOk = TryParseCoordinate(_latText, -85, 85, out _);
            bool lonOk = TryParseCoordinate(_lonText, -180, 180, out _);
            bool latBad = !string.IsNullOrWhiteSpace(_latText) && !latOk;
            bool lonBad = !string.IsNullOrWhiteSpace(_lonText) && !lonOk;
            if (latBad || lonBad)
            {
                string which = latBad && lonBad ? "Enlem ve boylam" : latBad ? "Enlem" : "Boylam";
                GUI.Label(new Rect(x, y, cw, 22),
                    $"{which} geçersiz: sayı gir (ör. 41,03 ya da 41.03; enlem −85…85, boylam −180…180).", _warn);
            }
            y += 26;
            GUI.enabled = !_busy && latOk && lonOk;
            if (GUI.Button(new Rect(x, y, 260, 40), "Haritayı indir", _button)) LoadFromFields();
            GUI.enabled = true;
            y += 50;

            if (_busy && !string.IsNullOrEmpty(_progress))
                GUI.Label(new Rect(x, y, cw, 24), _progress, _label);
            else if (!string.IsNullOrEmpty(_error))
                GUI.Label(new Rect(x, y, cw, 64), _error, _warn);

            // ---------------- right column: preview + verdict
            float px = r.x + 610, py = r.y + 58, ps = 400;
            GUI.Label(new Rect(px, py, ps, 24), _map != null ? _mapName : "Önizleme", _label);
            py += 28;
            var pr = new Rect(px, py, ps, ps);
            if (_preview != null && _map != null)
                GUI.DrawTexture(pr, _preview, ScaleMode.StretchToFill, false);
            else
            {
                old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.06f);
                GUI.DrawTexture(pr, _white);
                GUI.color = old;
                GUI.Label(pr, _busy ? _progress : "Bir şehir seç ya da koordinat gir", _centerSmall);
            }
            py += ps + 8;
            GUI.Label(new Rect(px, py, ps + 100, 20), "Beyaz: tüm alan · Gri: 1. tur · Camgöbeği: güvenli bölge · Sarı: sığınak · Mor: okçu · Açık mavi: barikat", _small);
            py += 26;
            if (_map != null && _checked)
                GUI.Label(new Rect(px, py, ps + 100, 48), _suitability.Ok ? "Uygun ✓" : _suitability.ReasonTr,
                    _suitability.Ok ? _ok : _warn);

            // ---------------- bottom
            float by = r.yMax - 74;
            GUI.enabled = !_busy && _map != null && _checked && _suitability.Ok;
            if (GUI.Button(new Rect(r.x + 20, by, 360, 54), "Bu şehirde başla", _big)) StartCity();
            GUI.enabled = !_busy;
            if (GUI.Button(new Rect(r.x + 400, by, 300, 54), "Boş arazide oyna", _big)) StartEmpty();
            GUI.enabled = true;
            GUI.Label(new Rect(r.xMax - 300, r.yMax - 30, 290, 24), Attribution, RightSmall());
            return r;
        }

        private GUIStyle _resultStyle, _rightSmall;

        private GUIStyle ResultStyle()
        {
            if (_resultStyle == null)
                _resultStyle = new GUIStyle(_button) { fontSize = 13, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            return _resultStyle;
        }

        private GUIStyle RightSmall()
        {
            if (_rightSmall == null) _rightSmall = new GUIStyle(_small) { alignment = TextAnchor.MiddleRight, wordWrap = false };
            return _rightSmall;
        }

        private void EnsureStyles()
        {
            if (_label != null) return;
            _white = Texture2D.whiteTexture;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 17, normal = { textColor = Color.white }, wordWrap = false };
            _small = new GUIStyle(_label) { fontSize = 13, normal = { textColor = new Color(0.8f, 0.82f, 0.88f) }, wordWrap = true };
            _title = new GUIStyle(_label) { fontSize = 22, fontStyle = FontStyle.Bold };
            _big = new GUIStyle(GUI.skin.button) { fontSize = 22, fontStyle = FontStyle.Bold };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 16 };
            _warn = new GUIStyle(_label) { fontSize = 15, wordWrap = true, normal = { textColor = new Color(1f, 0.38f, 0.32f) } };
            _ok = new GUIStyle(_label) { fontSize = 20, fontStyle = FontStyle.Bold, normal = { textColor = new Color(0.45f, 1f, 0.5f) } };
            _field = new GUIStyle(GUI.skin.textField) { fontSize = 16, alignment = TextAnchor.MiddleLeft };
            _centerSmall = new GUIStyle(_small) { alignment = TextAnchor.MiddleCenter };
        }


        private void OnDestroy()
        {
            _cts?.Cancel();
            _cts = null;
            _op++;
            if (_preview != null) Destroy(_preview);
        }
    }
}
