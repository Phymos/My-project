using System.Collections.Generic;
using HordeSimulator.ECS;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Prototype HUD (IMGUI, same approach as PerformanceHUD). All game logic goes through
    /// <see cref="HordeBridge"/> commands, so this can be swapped for uGUI / UI Toolkit later
    /// without touching the simulation.
    ///
    /// Keys: Space pause · 1/2/3 speed (1x/2x/4x) · Z X C V B abilities · H heatmap ·
    ///       Esc cancel targeting · F frame castle · WASD/QE/wheel camera
    /// </summary>
    public class HordeHUD : MonoBehaviour
    {
        private static readonly AbilityType[] AbilityOrder =
        {
            AbilityType.AcidSpit, AbilityType.FrenzyRush, AbilityType.DecoySwarm,
            AbilityType.Carapace, AbilityType.CorpseDetonation,
            AbilityType.Tunnel, AbilityType.Blackout, AbilityType.FearWave
        };
        private static readonly Key[] AbilityKeys = { Key.Z, Key.X, Key.C, Key.V, Key.B, Key.N, Key.M, Key.Comma };

        private GUIStyle _label, _title, _small, _button, _box, _big;
        private Texture2D _white;
        private readonly List<Rect> _panels = new List<Rect>();
        private AbilityType _targeting = AbilityType.None;
        private static readonly int[] BrushSizes = { 2, 4, 7 };
        private static readonly string[] BrushNames = { "Küçük", "Orta", "Büyük" };
        private static int _brush = 4;
        /// <summary>Current spawn brush radius in cells (GroundOverlayView draws the cursor ring with it).</summary>
        public static int BrushRadius => _brush;
        private bool _painting;
        private Vector2Int _lastPaintCell = new Vector2Int(int.MinValue, int.MinValue);
        private Transform _targetPreview;
        private readonly BuildingInspector _inspector = new BuildingInspector();
        private GUIStyle _inspectTitle;

        // big moment (a shelter falls): a banner and a short slow motion
        private string _bannerTitle, _bannerSub;
        private float _bannerAt = -100f, _slowUntil;
        private GUIStyle _bannerStyle, _bannerSubStyle;
        private const float BannerSeconds = 2.8f, SlowSeconds = 0.8f, SlowFactor = 0.25f;

        private void OnEnable() => FxView.BigMoment += OnBigMoment;
        private void OnDisable() => FxView.BigMoment -= OnBigMoment;

        private void OnBigMoment(string title, string sub)
        {
            _bannerTitle = title;
            _bannerSub = sub;
            _bannerAt = Time.unscaledTime;
            _slowUntil = Time.unscaledTime + SlowSeconds;
        }

        /// <summary>Slow motion on top of the chosen speed while it lasts (battle only, not while paused).</summary>
        private void UpdateSlowMotion(in GameState game)
        {
            if (_slowUntil <= 0f) return;
            bool battle = game.Phase == GamePhase.Battle;
            if (Time.unscaledTime < _slowUntil && battle)
            {
                if (!_paused) Time.timeScale = _speed * SlowFactor;
                return;
            }
            _slowUntil = 0f;
            Time.timeScale = battle ? (_paused ? 0f : _speed) : 1f;
        }

        private void DrawBanner(float w, float h)
        {
            float age = Time.unscaledTime - _bannerAt;
            if (age < 0f || age > BannerSeconds || string.IsNullOrEmpty(_bannerTitle)) return;
            float a = Mathf.Clamp01(age / 0.15f) * Mathf.Clamp01((BannerSeconds - age) / 0.8f);
            if (_bannerStyle == null)
            {
                _bannerStyle = new GUIStyle(_label) { fontSize = 58, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                _bannerSubStyle = new GUIStyle(_label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            }
            float scale = 1f + 0.08f * (1f - Mathf.Clamp01(age / 0.3f)); // a small punch-in
            var old = GUI.color;
            var oldMatrix = GUI.matrix;
            var pivot = new Vector2(w * 0.5f, h * 0.3f);
            GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), pivot * _scale);
            GUI.color = new Color(0f, 0f, 0f, 0.55f * a);
            GUI.DrawTexture(new Rect(0, h * 0.3f - 52, w, 104), _white);
            GUI.color = new Color(0f, 0f, 0f, 0.8f * a);
            GUI.Label(new Rect(3, h * 0.3f - 42 + 3, w, 64), _bannerTitle, _bannerStyle);
            GUI.color = new Color(1f, 0.92f, 0.55f, a);
            GUI.Label(new Rect(0, h * 0.3f - 42, w, 64), _bannerTitle, _bannerStyle);
            GUI.color = new Color(1f, 1f, 1f, 0.9f * a);
            GUI.Label(new Rect(0, h * 0.3f + 20, w, 28), _bannerSub, _bannerSubStyle);
            GUI.matrix = oldMatrix;
            GUI.color = old;
        }
        private float _speed = 1f;
        private bool _paused;
        private bool _noSubScene;
        private bool _showUpgrades;
        private float _scale = 1f;
        private MapSelectPanel _mapPanel;
        private GUIStyle _attribution;

        // ------------------------------------------------------------------ input (Update)

        private void Update()
        {
            if (!HordeBridge.IsReady || TrialMode.Active) return;
            HordeBridge.Sync();
            var game = HordeBridge.Game;
            var kb = Keyboard.current;

            _inspector.Refresh();
            UpdateSlowMotion(game);
            if (game.Phase == GamePhase.MapSelect) _inspector.Clear();
            if (kb != null && kb.escapeKey.wasPressedThisFrame && _targeting == AbilityType.None) _inspector.Clear();

            if (game.Phase == GamePhase.Battle && kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame) SetPaused(!_paused);
                if (kb.digit1Key.wasPressedThisFrame) SetSpeed(1f);
                if (kb.digit2Key.wasPressedThisFrame) SetSpeed(2f);
                if (kb.digit3Key.wasPressedThisFrame) SetSpeed(4f);
                for (int i = 0; i < AbilityKeys.Length; i++)
                    if (kb[AbilityKeys[i]].wasPressedThisFrame) BeginTargeting(AbilityOrder[i]);
                if (kb.escapeKey.wasPressedThisFrame) _targeting = AbilityType.None;
            }
            else
            {
                _targeting = AbilityType.None;
                _paused = false;
                _speed = 1f;
            }

            // a stroke released outside the game view never gets an OnGUI MouseUp: finish it here
            var mouse = Mouse.current;
            if (_painting && (mouse == null || !mouse.leftButton.isPressed))
            {
                _painting = false;
                _lastPaintCell = new Vector2Int(int.MinValue, int.MinValue);
                if (game.Phase == GamePhase.Preparation) HordeBridge.Send(GameCommandType.ApplySpawnPaint);
            }

            UpdateTargetPreview(game);
        }

        private void SetSpeed(float speed)
        {
            _speed = speed;
            _paused = false;
            Time.timeScale = speed;
        }

        private void SetPaused(bool paused)
        {
            _paused = paused;
            Time.timeScale = paused ? 0f : _speed;
        }

        private void BeginTargeting(AbilityType type)
        {
            if (HordeBridge.GetCharge(type).Charges <= 0) return;
            _targeting = _targeting == type ? AbilityType.None : type;
        }

        private void UpdateTargetPreview(in GameState game)
        {
            if (_targetPreview == null)
            {
                var go = MaterialFactory.Primitive(PrimitiveType.Cylinder, "TargetPreview", null,
                    MaterialFactory.Transparent(new Color(0.3f, 1f, 0.6f, 0.25f), additive: true));
                _targetPreview = go.transform;
            }

            bool show = _targeting != AbilityType.None && game.Phase == GamePhase.Battle &&
                        StrategyCameraController.MouseGroundPoint(Camera.main, out _);
            _targetPreview.gameObject.SetActive(show);
            if (!show) return;

            StrategyCameraController.MouseGroundPoint(Camera.main, out var p);
            float r = AbilityCatalog.Radius(_targeting);
            _targetPreview.position = new Vector3(p.x, 0.1f, p.z);
            _targetPreview.localScale = new Vector3(r * 2f, 0.01f, r * 2f);
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (TrialMode.Active) return;
            EnsureStyles();
            _scale = Mathf.Max(0.75f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(_scale, _scale, 1f));
            float w = Screen.width / _scale;
            float h = Screen.height / _scale;
            _panels.Clear();

            if (!HordeBridge.IsReady)
            {
                CenterLabel(new Rect(0, h * 0.45f, w, 40), "SubScene yükleniyor…", _title);
                // Play pressed in a scene without the game's SubScene: say which scene to open
                if (Time.frameCount % 30 == 0) _noSubScene = FindAnyObjectByType<Unity.Scenes.SubScene>() == null;
                if (_noSubScene)
                    CenterLabel(new Rect(0, h * 0.45f + 44, w, 30),
                        "Bu sahnede SubScene yok. Play'i durdurup Assets/Scenes/SampleScene'i açın.", _label);
                DrawAttribution(w, h);
                return;
            }
            HordeBridge.Sync();
            var game = HordeBridge.Game;

            // text fields only exist on the selection screen: drop a stale focus so hotkeys work in play
            if (game.Phase != GamePhase.MapSelect && GUIUtility.keyboardControl != 0) GUIUtility.keyboardControl = 0;

            DrawTopBar(game, w);
            DrawSegmentBars(game);

            switch (game.Phase)
            {
                case GamePhase.MapSelect: DrawMapSelect(w, h); break;
                case GamePhase.Preparation: DrawPreparation(game, w, h); break;
                case GamePhase.Battle: DrawBattle(game, w, h); break;
                case GamePhase.Victory:
                case GamePhase.Defeat:
                case GamePhase.RoundOver: DrawResult(game, w, h); break;
            }

            DrawChangeMap(game);
            DrawInspector();
            DrawLog(w, h, game);
            DrawBanner(w, h);
            DrawAttribution(w, h);
            HandleGroundClick(game);
        }

        /// <summary>OSM licence: the attribution stays visible in a corner in every phase.</summary>
        private void DrawAttribution(float w, float h)
        {
            if (_attribution == null)
                _attribution = new GUIStyle(_small) { alignment = TextAnchor.LowerRight, wordWrap = false };
            var r = new Rect(w - 316, h - 26, 300, 20);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(w - 232, h - 26, 220, 20), _white);
            GUI.color = old;
            GUI.Label(r, MapSelectPanel.Attribution, _attribution);
            _panels.Add(new Rect(w - 232, h - 26, 220, 20)); // clicking the credit never sets a spawn point
        }

        /// <summary>"Harita değiştir": back to the selection screen (Preparation / Victory / Defeat).</summary>
        private void DrawChangeMap(in GameState game)
        {
            if (game.Phase != GamePhase.Preparation && game.Phase != GamePhase.Victory && game.Phase != GamePhase.Defeat &&
                game.Phase != GamePhase.RoundOver)
                return;
            var r = new Rect(16, 64, 190, 36);
            _panels.Add(r);
            if (GUI.Button(r, "Harita değiştir", _button))
            {
                _showUpgrades = false;
                HordeBridge.ChangeMap();
            }
        }

        private void DrawTopBar(in GameState game, float w)
        {
            var r = new Rect(w * 0.5f - 420, 8, 840, 46);
            Panel(r);
            string phase = game.Phase switch
            {
                GamePhase.MapSelect => "HARİTA SEÇİMİ",
                GamePhase.Preparation => "HAZIRLIK",
                GamePhase.Battle => "KUŞATMA",
                GamePhase.Victory => "ZAFER",
                GamePhase.Defeat => "YENİLGİ",
                GamePhase.RoundOver => "TUR BİTTİ",
                _ => "…"
            };
            var cfg = HordeBridge.Config;
            float remain = Mathf.Max(0f, cfg.BattleTimeLimit - game.BattleTime);
            bool siege = game.HasCivilians == 1;
            string round = siege ? $"Tur {game.Wave}/{cfg.MaxRounds}" : $"Dalga {game.Wave}";
            string army = siege && game.Wave <= cfg.ArmyRound
                ? (game.Wave == cfg.ArmyRound ? "  ·  Ordu bu turun sonunda geliyor!" : $"  ·  Ordu {cfg.ArmyRound - game.Wave + 1} tur sonra")
                : "";
            string text = $"Run {game.Run}  ·  {round}  ·  {phase}  ·  Sürü {game.UnitsAlive:N0}/{game.UnitsSpawned:N0}" +
                          (siege ? $"  ·  Vatandaş {game.CiviliansAlive:N0} ({game.CiviliansSheltered:N0} sığınakta" + (game.CiviliansEscaped > 0 ? $", {game.CiviliansEscaped:N0} kaçtı)" : ")") : "") +
                          (game.Phase == GamePhase.Battle && !siege ? $"  ·  Kalan süre {remain:0}s" : "") + army +
                          $"  ·  Biyokütle {HordeMeta.Data.Biomass:0}";
            CenterLabel(new Rect(r.x, r.y + 10, r.width, 28), text, _label);
        }

        private void DrawPreparation(in GameState game, float w, float h)
        {
            // ---- left: horde setup ----
            var r = new Rect(16, h - 430, 470, 414);
            Panel(r);
            var cfg0 = HordeBridge.Config;
            GUI.Label(new Rect(r.x + 14, r.y + 10, 400, 30), "Sürü Hazırlığı", _title);
            GUI.Label(new Rect(r.x + 14, r.y + 44, 440, 24), $"Akın Puanı: {game.RaidPoints}   (tur başına hak satın al, bekleme süresi yok)", _small);

            GUI.Label(new Rect(r.x + 14, r.y + 70, 440, 24), "Sol tık + sürükle: sürünün çıkış alanını boya", _label);
            int painted = HordeBridge.SpawnPaint.Length;
            int budget = GameFlowSystem.SpawnPaintBudget(game, cfg0);
            GUI.Label(new Rect(r.x + 14, r.y + 94, 440, 22),
                game.SpawnPainted == 1 || painted > 0
                    ? $"Boyalı alan: {painted} / {budget} hücre" + (painted >= budget ? "  (dolu, Temizle ile baştan boya)" : "")
                    : $"Çıkış: varsayılan, kaleye en uzak yer ({game.SpawnPoint.x:0}, {game.SpawnPoint.y:0})", _small);
            GUI.Label(new Rect(r.x + 14, r.y + 120, 60, 22), "Fırça:", _small);
            for (int i = 0; i < BrushSizes.Length; i++)
            {
                var br = new Rect(r.x + 64 + i * 62, r.y + 116, 56, 26);
                if (Toggle(br, _brush == BrushSizes[i], BrushNames[i])) _brush = BrushSizes[i];
            }
            if (GUI.Button(new Rect(r.x + 264, r.y + 116, 96, 26), "Temizle", _button))
                HordeBridge.Send(GameCommandType.ResetSpawnPoint);

            float y = r.y + 146;
            var cfg = HordeBridge.Config;
            foreach (var type in AbilityOrder)
            {
                var c = HordeBridge.GetCharge(type);
                GUI.Label(new Rect(r.x + 14, y + 4, 230, 24), $"{AbilityName(type)}  ({c.Cost} AP)", _label);
                GUI.Label(new Rect(r.x + 14, y + 26, 300, 20), AbilityHint(type), _small);
                GUI.enabled = c.Bought > 0;
                if (GUI.Button(new Rect(r.x + 300, y + 6, 36, 30), "–", _button)) HordeBridge.Send(GameCommandType.SellCharge, (int)type);
                GUI.enabled = true;
                CenterLabel(new Rect(r.x + 338, y + 8, 50, 26), $"{c.Charges}/{cfg.MaxChargesPerAbility}", _label);
                GUI.enabled = game.RaidPoints >= c.Cost && c.Charges < cfg.MaxChargesPerAbility;
                if (GUI.Button(new Rect(r.x + 392, y + 6, 36, 30), "+", _button)) HordeBridge.Send(GameCommandType.BuyCharge, (int)type);
                GUI.enabled = true;
                y += 52;
            }

            // ---- right: castle intel ----
            DrawCastleIntel(new Rect(w - 396, 70, 380, 250), showLog: false);

            // ---- start button ----
            var start = new Rect(w * 0.5f - 170, h - 96, 340, 64);
            _panels.Add(start);
            if (GUI.Button(start, "KUŞATMAYI BAŞLAT", _big)) HordeBridge.Send(GameCommandType.StartBattle);

            var ramps = new Rect(w * 0.5f - 170, h - 132, 340, 28);
            _panels.Add(ramps);
            bool on2 = HordeMeta.Data.CorpseRamps;
            bool next = GUI.Toggle(ramps, on2, " Deneysel: ceset yığını rampa olsun");
            if (next != on2)
            {
                HordeMeta.Data.CorpseRamps = next;
                HordeMeta.Save();
                HordeBridge.SetCorpseRamps(next);
            }

            var edge = new Rect(w * 0.5f - 170, h - 164, 380, 28);
            _panels.Add(edge);
            bool edgeOn = cfg.SpawnRule == SpawnRule.Edge;
            bool edgeNext = GUI.Toggle(edge, edgeOn, " Deneysel: sadece harita kenarından çıkış");
            if (edgeNext != edgeOn) HordeBridge.SetSpawnRule(edgeNext ? SpawnRule.Edge : SpawnRule.FreePoint);
        }

        private void DrawCastleIntel(Rect r, bool showLog)
        {
            var plan = CityDefensePlanner.LastPlan;
            if (plan != null) r.height += 20 * plan.Reasons.Count + 10;
            r.height += 26 * Mathf.Max(0, HordeBridge.DefenseCharges.Length - 4);
            Panel(r);
            GUI.Label(new Rect(r.x + 14, r.y + 10, 340, 30), plan != null ? "Şehir Savunması" : "Kale Komutanı", _title);

            var charges = HordeBridge.DefenseCharges;
            float y = r.y + 46;
            for (int i = 0; i < charges.Length; i++)
            {
                var c = charges[i];
                string pips = new string('●', Mathf.Max(0, c.Charges)) + new string('○', Mathf.Max(0, c.Used));
                GUI.Label(new Rect(r.x + 14, y, 220, 24), DefenseName(c.Type), _label);
                GUI.Label(new Rect(r.x + 230, y, 140, 24), pips.Length > 0 ? pips : "—", _label);
                y += 26;
            }

            var towers = HordeBridge.Towers;
            int active = 0;
            for (int i = 0; i < towers.Length; i++) if (towers[i].Active == 1) active++;
            GUI.Label(new Rect(r.x + 14, y + 4, 350, 24), $"Okçu kuleleri: {active}/{towers.Length}", _label);

            var segments = HordeBridge.Segments;
            int citadel = HordeBridge.Castle.CitadelSegment;
            if (plan != null)
            {
                int alive = 0, total = 0;
                for (int i = 0; i < segments.Length; i++)
                    if (segments[i].Kind == SegmentKind.SafeZone) { total++; if (segments[i].Destroyed == 0) alive++; }
                GUI.Label(new Rect(r.x + 14, y + 30, 360, 24),
                    HordeBridge.Game.HasCivilians == 1
                        ? $"Hedef: tüm vatandaşlar · Sığınak {alive}/{total} ayakta"
                        : $"Sığınaklar: {alive}/{total} ayakta", _label);
                float ry = y + 56;
                foreach (var reason in plan.Reasons)
                {
                    GUI.Label(new Rect(r.x + 14, ry, r.width - 28, 20), "• " + reason, _small);
                    ry += 20;
                }
                return;
            }
            if (citadel >= 0 && citadel < segments.Length)
            {
                var cs = segments[citadel];
                GUI.Label(new Rect(r.x + 14, y + 30, 120, 24), "Citadel", _label);
                Bar(new Rect(r.x + 110, y + 36, 250, 14), cs.HealthFraction, new Color(0.75f, 0.45f, 0.95f));
            }

            var mem = HordeBridge.CastleMemory.BreachesBySide;
            if (mem.x + mem.y + mem.z + mem.w > 0)
                GUI.Label(new Rect(r.x + 14, y + 56, 360, 22),
                    $"Hafıza (güçlendirilen yönler): Ön {mem.x} · Sol {mem.y} · Sağ {mem.z} · Arka {mem.w}", _small);
        }

        private void DrawBattle(in GameState game, float w, float h)
        {
            // ---- speed controls ----
            var sp = new Rect(w - 300, 64, 284, 44);
            Panel(sp);
            if (Toggle(new Rect(sp.x + 8, sp.y + 7, 60, 30), _paused, "||")) SetPaused(!_paused);
            if (Toggle(new Rect(sp.x + 74, sp.y + 7, 60, 30), !_paused && _speed == 1f, "1x")) SetSpeed(1f);
            if (Toggle(new Rect(sp.x + 140, sp.y + 7, 60, 30), !_paused && _speed == 2f, "2x")) SetSpeed(2f);
            if (Toggle(new Rect(sp.x + 206, sp.y + 7, 70, 30), !_paused && _speed == 4f, "4x")) SetSpeed(4f);

            DrawCastleIntel(new Rect(w - 396, 116, 380, 250), showLog: true);

            // ---- ability cards ----
            float gap = 10, cardH = 92;
            float cardW = Mathf.Min(150f, (w - 40f) / AbilityOrder.Length - gap);
            float total = AbilityOrder.Length * cardW + (AbilityOrder.Length - 1) * gap;
            float x = w * 0.5f - total * 0.5f;
            float y = h - cardH - 16;
            for (int i = 0; i < AbilityOrder.Length; i++)
            {
                var type = AbilityOrder[i];
                var c = HordeBridge.GetCharge(type);
                var rect = new Rect(x + i * (cardW + gap), y, cardW, cardH);
                _panels.Add(rect);

                bool selected = _targeting == type;
                GUI.enabled = c.Charges > 0;
                if (GUI.Button(rect, "", _button)) BeginTargeting(type);
                GUI.enabled = true;
                if (selected) Outline(rect, new Color(0.3f, 1f, 0.6f));

                GUI.Label(new Rect(rect.x + 8, rect.y + 6, cardW - 16, 24), $"[{AbilityKeys[i]}] {AbilityName(type)}", _label);
                GUI.Label(new Rect(rect.x + 8, rect.y + 34, cardW - 16, 40), AbilityHint(type), _small);
                CenterLabel(new Rect(rect.x, rect.y + cardH - 26, cardW, 22),
                    c.Charges > 0 ? $"{c.Charges} hak" : "tükendi", _label);
            }

            var sur = new Rect(16, h - 52, 150, 36);
            _panels.Add(sur);
            if (GUI.Button(sur, "Geri çekil", _button)) HordeBridge.Send(GameCommandType.Surrender);

            if (_targeting != AbilityType.None)
                CenterLabel(new Rect(0, y - 34, w, 26), $"{AbilityName(_targeting)}: hedef için zemine tıkla · Esc iptal", _label);
            if (_paused)
                CenterLabel(new Rect(0, h * 0.42f, w, 50), "DURAKLATILDI", _big);
        }

        /// <summary>MapSelect phase: the selection screen (own component, see <see cref="MapSelectPanel"/>).</summary>
        private void DrawMapSelect(float w, float h)
        {
            if (_mapPanel == null) _mapPanel = GetComponent<MapSelectPanel>();
            if (_mapPanel != null)
            {
                _panels.Add(_mapPanel.Draw(w, h));
                return;
            }
            // no panel component (HUD used without HordeGameRoot): keep the game playable
            var r = new Rect(w * 0.5f - 200, h * 0.5f - 40, 400, 80);
            _panels.Add(r);
            if (GUI.Button(r, "Boş arazide oyna", _big)) HordeBridge.LoadEmptyMap();
        }

        private void DrawResult(in GameState game, float w, float h)
        {
            bool victory = game.Phase == GamePhase.Victory;
            bool roundOver = game.Phase == GamePhase.RoundOver;
            bool siege = game.HasCivilians == 1;
            var cfg = HordeBridge.Config;
            var r = new Rect(w * 0.5f - 330, h * 0.5f - 270, 660, _showUpgrades ? 560 : 330);
            Panel(r);
            string title = siege
                ? (victory ? "ŞEHİR DÜŞTÜ!" : roundOver ? $"TUR {game.Wave}/{cfg.MaxRounds} BİTTİ" : "ŞEHİR KURTULDU")
                : (victory ? "CITADEL DÜŞTÜ!" : "KALE DAYANDI");
            CenterLabel(new Rect(r.x, r.y + 16, r.width, 50), title, _big);

            var castle = HordeBridge.Castle;
            string outcome;
            if (siege && victory) outcome = $"{game.Wave}. turda düştü. Erken bitirmek daha çok biyokütle getirir.";
            else if (roundOver) outcome = $"Hasar kalıcı. Hayatta kalan {game.CarriedUnits:N0} birim sonraki tura katılır; savunma yarı onarılır." +
                                          (game.Wave + 1 == cfg.ArmyRound ? " Ordu bir sonraki turun sonunda geliyor!" : "");
            else if (siege) outcome = $"{cfg.MaxRounds} turda düşmedi. Kuşatma bitti, yeniden dene.";
            else outcome = victory ? "Kale bir sonraki dalga için kendini yeniden kuruyor ve güçleniyor." :
                                     "Run bitti. Biyokütle kalıcıdır: sürüyü geliştir ve yeniden dene.";
            string stats =
                $"Süre: {game.BattleTime:0}s     Kaybedilen birim: {game.UnitsKilled:N0}/{game.UnitsSpawned:N0}\n" +
                (siege ? $"Yakalanan vatandaş: {game.CiviliansCaught:N0}     Kalan: {game.CiviliansAlive:N0}" +
                         (game.CiviliansEscaped > 0 ? $"     Kaçan: {game.CiviliansEscaped:N0}" : "")
                       : $"Yıkılan sur parçası: {castle.SegmentsDestroyed}") +
                $"     Kazanılan biyokütle: +{game.BiomassEarned:0}\n" + outcome;
            GUI.Label(new Rect(r.x + 30, r.y + 80, r.width - 60, 90), stats, _label);

            string next = roundOver ? $"Tur {game.Wave + 1} →" : siege && victory ? "Yeni şehir seç" : victory ? $"Dalga {game.Wave + 1} →" : "Yeni Run";
            if (GUI.Button(new Rect(r.x + 30, r.y + 186, 290, 50), next, _big))
            {
                HordeGameRoot.Instance?.RefreshUpgrades();
                _showUpgrades = false;
                HordeBridge.Send(GameCommandType.Continue);
            }
            if (GUI.Button(new Rect(r.x + 340, r.y + 186, 290, 50), _showUpgrades ? "Geliştirmeleri gizle" : "Sürüyü geliştir", _big))
                _showUpgrades = !_showUpgrades;

            GUI.Label(new Rect(r.x + 30, r.y + 250, r.width - 60, 26),
                $"Biyokütle: {HordeMeta.Data.Biomass:0}     En iyi dalga: {HordeMeta.Data.BestWave}", _label);

            if (!_showUpgrades) return;

            float y = r.y + 290;
            for (int i = 0; i < HordeMeta.UpgradeCount; i++)
            {
                var id = (UpgradeId)i;
                int lvl = HordeMeta.Level(id);
                GUI.Label(new Rect(r.x + 30, y, 260, 24), $"{HordeMeta.Name(id)}  Sv {lvl}/{HordeMeta.MaxLevel}", _label);
                GUI.Label(new Rect(r.x + 30, y + 22, 300, 20), HordeMeta.Describe(id), _small);
                GUI.enabled = HordeMeta.CanBuy(id);
                string label = lvl >= HordeMeta.MaxLevel ? "MAKS" : $"Al ({HordeMeta.Cost(id)})";
                if (GUI.Button(new Rect(r.x + 470, y + 4, 160, 34), label, _button))
                {
                    HordeMeta.Buy(id);
                    HordeGameRoot.Instance?.RefreshUpgrades();
                }
                GUI.enabled = true;
                y += 50;
            }
        }

        private void DrawLog(float w, float h, in GameState game)
        {
            if (FxView.Log.Count == 0) return;
            float y = 380;
            foreach (var line in FxView.Log)
            {
                float age = Time.unscaledTime - line.Time;
                if (age > 8f) continue;
                var c = line.Color;
                c.a = Mathf.Clamp01(1.5f - age / 6f);
                var old = GUI.color;
                GUI.color = c;
                GUI.Label(new Rect(w - 396, y, 380, 24), line.Text, _label);
                GUI.color = old;
                y += 24;
            }
        }

        /// <summary>Small health bars above damaged / attacked segments (readability).</summary>
        private void DrawSegmentBars(in GameState game)
        {
            if (game.Phase != GamePhase.Battle) return;
            var cam = Camera.main;
            if (cam == null) return;
            var segments = HordeBridge.Segments;
            for (int i = 0; i < segments.Length; i++)
            {
                var s = segments[i];
                if (!s.Blocks) continue;
                float frac = s.HealthFraction;
                if (frac > 0.995f && s.AttackersNow == 0) continue;

                var c = s.Center;
                float height = s.Kind == SegmentKind.Citadel ? 11f : s.Kind == SegmentKind.Tower ? 8.5f : 5.5f;
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(c.x, height, c.y));
                if (sp.z <= 0f) continue;
                float gx = sp.x / _scale;
                float gy = (Screen.height - sp.y) / _scale;
                float bw = s.Kind == SegmentKind.Citadel ? 90 : 40;
                Bar(new Rect(gx - bw * 0.5f, gy, bw, 6), frac,
                    Color.Lerp(new Color(1f, 0.25f, 0.2f), new Color(0.4f, 1f, 0.4f), frac));
            }
        }

        private void HandleGroundClick(in GameState game)
        {
            var e = Event.current;

            // Preparation: left-drag paints where the horde emerges (each cell validated by the simulation);
            // the horde moves when the stroke ends
            if (game.Phase == GamePhase.Preparation)
            {
                if (e.button != 0) return;
                if (e.type == EventType.MouseUp || (e.rawType == EventType.MouseUp && _painting))
                {
                    if (_painting) HordeBridge.Send(GameCommandType.ApplySpawnPaint);
                    _painting = false;
                    _lastPaintCell = new Vector2Int(int.MinValue, int.MinValue);
                    return;
                }
                if (e.type == EventType.MouseDown)
                {
                    foreach (var p in _panels) if (p.Contains(e.mousePosition)) return;
                    if (TryInspect()) { e.Use(); return; }
                    _inspector.Clear();
                    _painting = true;
                }
                if (!_painting || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag)) return;
                if (StrategyCameraController.MouseGroundPoint(Camera.main, out var paintPoint))
                {
                    var cell = new Vector2Int(Mathf.FloorToInt(paintPoint.x), Mathf.FloorToInt(paintPoint.z));
                    if (cell != _lastPaintCell)
                    {
                        _lastPaintCell = cell;
                        HordeBridge.Send(GameCommandType.PaintSpawn, _brush, paintPoint);
                    }
                    e.Use();
                }
                return;
            }
            if (_painting) { _painting = false; }
            if (e.type != EventType.MouseDown) return;

            // no ability in hand: a left click inspects the building under the mouse (or closes the panel)
            if (_targeting == AbilityType.None && e.button == 0 && game.Phase != GamePhase.MapSelect)
            {
                foreach (var p in _panels) if (p.Contains(e.mousePosition)) return;
                if (!TryInspect()) _inspector.Clear();
                return;
            }

            if (_targeting == AbilityType.None || game.Phase != GamePhase.Battle) return;

            if (e.button == 1) { _targeting = AbilityType.None; e.Use(); return; }
            if (e.button != 0) return;

            Vector2 guiPos = e.mousePosition;
            foreach (var p in _panels) if (p.Contains(guiPos)) return;

            if (StrategyCameraController.MouseGroundPoint(Camera.main, out var point))
            {
                HordeBridge.Send(GameCommandType.UseAbility, (int)_targeting, point);
                var remaining = HordeBridge.GetCharge(_targeting).Charges - 1;
                if (remaining <= 0) _targeting = AbilityType.None;
                e.Use();
            }
        }

        private void OnDestroy() => _inspector.Destroy();

        private bool TryInspect()
        {
            var mouse = Mouse.current;
            if (mouse == null || !BuildingInspector.Pick(Camera.main, mouse.position.ReadValue(), out int building)) return false;
            _inspector.Select(building);
            return true;
        }

        /// <summary>Clicked building: name, type, height, and its part in the defense (civilians inside, archers, health).</summary>
        private void DrawInspector()
        {
            if (_inspector.Selected < 0) return;
            var city = HordeBridge.CurrentCity;
            if (city == null || _inspector.Selected >= city.Buildings.Count) { _inspector.Clear(); return; }
            var lines = BuildingInspector.Describe(city, _inspector.Selected, out string title);
            if (_inspectTitle == null) _inspectTitle = new GUIStyle(_label) { fontSize = 18, fontStyle = FontStyle.Bold, wordWrap = true };

            const float W = 340f;
            float titleH = Mathf.Max(28f, _inspectTitle.CalcHeight(new GUIContent(title), W - 64f));
            var r = new Rect(16, 110, W, 22 + titleH + lines.Count * 24 + 10);
            Panel(r);
            GUI.Label(new Rect(r.x + 14, r.y + 10, W - 64, titleH), title, _inspectTitle);
            if (GUI.Button(new Rect(r.xMax - 40, r.y + 8, 30, 28), "×", _button)) _inspector.Clear();
            float y = r.y + 16 + titleH;
            foreach (var (label, value) in lines)
            {
                GUI.Label(new Rect(r.x + 14, y, 110, 24), label, _small);
                GUI.Label(new Rect(r.x + 124, y, W - 136, 24), value, _label);
                y += 24;
            }
        }

        // ------------------------------------------------------------------ text

        public static string AbilityName(AbilityType t) => t switch
        {
            AbilityType.AcidSpit => "Asit Tükürüğü",
            AbilityType.FrenzyRush => "Kuduz Hücum",
            AbilityType.DecoySwarm => "Sahte Akın",
            AbilityType.Carapace => "Zırh Kabuğu",
            AbilityType.CorpseDetonation => "Ceset Patlatma",
            AbilityType.Tunnel => "Tünel",
            AbilityType.Blackout => "Karartma",
            AbilityType.FearWave => "Korku Dalgası",
            _ => t.ToString()
        };

        public static string AbilityHint(AbilityType t) => t switch
        {
            AbilityType.AcidSpit => "Duvarı 4 sn eritir",
            AbilityType.FrenzyRush => "Alandakiler 4 sn 2x hız",
            AbilityType.DecoySwarm => "Sürünün %30'u 8 sn oraya akar",
            AbilityType.Carapace => "Alandakilere kalkan",
            AbilityType.CorpseDetonation => "Cesetleri patlatıp surlara vurur",
            AbilityType.Tunnel => "Sürünün %15'i hedefte çıkar",
            AbilityType.Blackout => "Alandaki okçu/asker 6 sn kör",
            AbilityType.FearWave => "Alandaki siviller 5 sn donar",
            _ => ""
        };

        public static string DefenseName(DefenseAbilityType t) => t switch
        {
            DefenseAbilityType.Catapult => "Mancınık Salvosu",
            DefenseAbilityType.BoilingOil => "Kaynar Katran",
            DefenseAbilityType.FieldRepair => "Acil Tamirat",
            DefenseAbilityType.Sortie => "Hurra Saldırısı",
            DefenseAbilityType.AirBomb => "Hava Bombası",
            DefenseAbilityType.FireBomb => "Alev Bombardımanı",
            DefenseAbilityType.Artillery => "Topçu Barajı",
            DefenseAbilityType.Paratroopers => "Paraşütçüler",
            DefenseAbilityType.ArmedPolice => "Silahlı Polis",
            DefenseAbilityType.Helicopters => "Helikopterler",
            DefenseAbilityType.Gunboats => "Hücumbotları",
            _ => t.ToString()
        };

        // ------------------------------------------------------------------ IMGUI helpers

        private void EnsureStyles()
        {
            if (_label != null) return;
            _white = Texture2D.whiteTexture;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 17, normal = { textColor = Color.white }, wordWrap = false };
            _small = new GUIStyle(_label) { fontSize = 13, normal = { textColor = new Color(0.8f, 0.82f, 0.88f) }, wordWrap = true };
            _title = new GUIStyle(_label) { fontSize = 22, fontStyle = FontStyle.Bold };
            _big = new GUIStyle(GUI.skin.button) { fontSize = 22, fontStyle = FontStyle.Bold };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 16 };
            _box = new GUIStyle(GUI.skin.box);
        }

        private void Panel(Rect r)
        {
            _panels.Add(r);
            var old = GUI.color;
            GUI.color = new Color(0.05f, 0.06f, 0.09f, 0.82f);
            GUI.DrawTexture(r, _white);
            GUI.color = old;
        }

        private void Outline(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 3), _white);
            GUI.DrawTexture(new Rect(r.x, r.yMax - 3, r.width, 3), _white);
            GUI.DrawTexture(new Rect(r.x, r.y, 3, r.height), _white);
            GUI.DrawTexture(new Rect(r.xMax - 3, r.y, 3, r.height), _white);
            GUI.color = old;
        }

        private void Bar(Rect r, float fraction, Color color)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(r, _white);
            GUI.color = color;
            GUI.DrawTexture(new Rect(r.x + 1, r.y + 1, (r.width - 2) * Mathf.Clamp01(fraction), r.height - 2), _white);
            GUI.color = old;
        }

        private bool Toggle(Rect r, bool on, string text)
        {
            var old = GUI.backgroundColor;
            GUI.backgroundColor = on ? new Color(0.4f, 1f, 0.6f) : Color.white;
            bool clicked = GUI.Button(r, text, _button);
            GUI.backgroundColor = old;
            return clicked;
        }

        private static void CenterLabel(Rect r, string text, GUIStyle style)
        {
            var s = new GUIStyle(style) { alignment = TextAnchor.MiddleCenter };
            GUI.Label(r, text, s);
        }
    }
}
