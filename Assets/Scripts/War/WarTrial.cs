using System.Collections.Generic;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// "Savaş denemesi" (M1 of the medieval siege direction): two armies of regiments on the loaded city,
    /// the player commands one of them, a simple AI (optional) the other. Opened from the city's
    /// Preparation screen like the fire trial; the zombie game's views hide meanwhile.
    ///
    /// Controls: left click / drag = select regiments, right click = march there, right drag = draw the
    /// front line (width and facing), Ctrl + right drag = march along the drawn route, right click on an
    /// enemy = attack it, H hold, Space pause. The middle mouse button pans the camera.
    /// Developer keys: F9 commands the other side, F10 switches the opponent AI.
    /// </summary>
    public partial class WarTrial : MonoBehaviour
    {
        public static bool Active { get; private set; }

        /// <summary>The running battle (previews and tests); null when the trial is off.</summary>
        public WarSim Sim => _sim;
        public bool Paused { get => _paused; set => _paused = value; }

        private WarSim _sim;
        private CityMap _city;
        private Vector2Int _wmin;
        private int _w;
        private Matrix4x4 _toWorld = Matrix4x4.identity;  // sim (map cells) -> world (window shifted)
        private Vector3 _worldOff;
        private readonly Dictionary<int, GameObject> _gateDoors = new Dictionary<int, GameObject>();
        private Mesh _fortMesh;
        private Material _fortMat;
        private int _player;            // team the player commands
        private bool _aiOn = true;
        private bool _paused;
        private int _speedIndex;
        private static readonly float[] Speeds = { 1f, 2f, 4f };
        private bool _over;
        private int _winner = -1;

        // input
        private bool _leftDown, _rightDown;
        private Vector2 _leftStartScreen;
        private float2 _rightStartWorld;
        private Vector2 _rightStartScreen;
        private bool _pathMode;
        private readonly List<float2> _path = new List<float2>();
        private LineRenderer _pathLine;

        // visuals
        private GameObject _root;
        private Mesh _cube;
        private readonly Mesh[,] _soldierMesh = new Mesh[2, SoldierMeshes.Looks];
        private readonly Mesh[] _ramShed = new Mesh[2];
        private Mesh _ramLog;
        private readonly Mesh[] _towerMesh = new Mesh[2];
        private readonly Mesh[] _catapultMesh = new Mesh[2];
        private Mesh _bridgeMesh, _armMesh, _stoneMesh, _starMesh;
        private bool _followCommander;
        private string _toast;
        private float _toastUntil;
        private int _commanderSeen = -1;
        private GameObject _wallsGo;
        private Material _soldierMat;
        private Material _arrowMat, _selMat;
        private readonly HashSet<int> _soldierSel = new HashSet<int>(); // men picked one by one (not whole regiments)
        private float _lastClickTime = -1f;
        private int _lastClickRegiment = -1;
        private readonly List<Matrix4x4> _batch = new List<Matrix4x4>(1023);
        private LineRenderer _dragLine;
        private readonly List<LineRenderer> _orderLines = new List<LineRenderer>();
        private float _gui = 1f;
        private readonly List<Rect> _guiRects = new List<Rect>();
        private GUIStyle _box, _label, _big, _button, _banner;
        private Texture2D _bgTex, _blueTex, _redTex, _selTex;

        // ================================================================== lifecycle

        private void Update()
        {
            if (!Active)
            {
                if (_root != null) Stop();
                var kb = Keyboard.current;
                if (kb != null && kb.uKey.wasPressedThisFrame && CanStart()) Begin();
                return;
            }
            if (!HordeBridge.IsReady || HordeBridge.CurrentCity != _city || HordeBridge.Game.Phase != GamePhase.Preparation)
            {
                Stop();
                return;
            }
            HandleInput();
            // (a side that sounded the retreat is still seen marching off after the end)
            if (!_paused && (!_over || _sim.Withdrawn[0] || _sim.Withdrawn[1]))
            {
                float dt = Mathf.Min(Time.deltaTime, 0.05f) * Speeds[_speedIndex];
                // a few steps a frame at most: when the battle is too big for the speed asked, it runs slower
                // rather than each slow frame asking for even more steps (and the frame rate collapsing)
                for (int k = 0; dt > 1e-4f && k < MaxStepsPerFrame; k++)
                {
                    float step = Mathf.Min(dt, 1f / 30f);
                    _sim.Step(step);
                    dt -= step;
                }
                if (_sim.Over(out _winner)) _over = true;
                AutoNight(); // both sides on the AI: no one to choose the night's work (WarTrial.SiegeDays)
                GatesBroken();
                StonesLanded();
                WorksChanged();
                UpdateGateDoors();
                StepDebris(Mathf.Min(Time.deltaTime, 0.05f) * Speeds[_speedIndex]);
                TakeAlerts(); // (a commander's fall is one of them: WarSim.Leadership)
            }
            UpdateFogMap(); // the unseen ground shaded (WarTrial.Fog)
            Draw();
        }

        private void LateUpdate()
        {
            if (!Active || _sim == null || !_followCommander) return;
            int c = _sim.Commander[_player];
            if (c < 0 || _sim.Alive[c] == 0) { _followCommander = false; return; }
            var cam = FindAnyObjectByType<StrategyCameraController>();
            var p = _sim.Pos[c];
            if (cam != null) cam.LookAt(_worldOff + new Vector3(p.x, 0f, p.y));
        }

        /// <summary>A commander falls: everybody hears of it (once).</summary>
        private void WatchCommanders()
        {
            for (int t = 0; t < 2; t++)
            {
                int c = _sim.Commander[t];
                if (c < 0 || _sim.Alive[c] == 1) continue;
                if (t == _player && _commanderSeen == c) continue;
                string who = Names.Of(c, t);
                int kills = _sim.Kills[c];
                Toast(t == _player ? $"Komutan {who} düştü ({kills} düşman öldürdü)" : $"Düşman komutanı {who} düştü");
                if (t == _player) _commanderSeen = c;
                _sim.Commander[t] = -1;
            }
        }

        private void Toast(string text)
        {
            _toast = text;
            _toastUntil = Time.unscaledTime + 6f;
        }

        private static bool CanStart() =>
            HordeBridge.IsReady && !TrialMode.Active && HordeBridge.MapState.HasCity == 1 && HordeBridge.CurrentCity != null &&
            HordeBridge.Game.Phase == GamePhase.Preparation && !StrategyCameraController.HotkeysBlocked();

        public void Begin()
        {
            _city = HordeBridge.CurrentCity;
            var map = HordeBridge.MapState;
            if (_city == null || map.HasCity == 0) return;
            // the battle uses the whole city map (a town's walls are larger than the game's window); the
            // sim is in map cells, drawing shifts by the window corner like the city view does
            _wmin = new Vector2Int(map.WindowMin.x, map.WindowMin.y);
            _w = _city.Size;
            _toWorld = Matrix4x4.Translate(new Vector3(-_wmin.x, 0f, -_wmin.y));
            _worldOff = new Vector3(-_wmin.x, 0f, -_wmin.y);
            Active = true;
            HordeBridge.ClearHorde();
            // the walls, towers and gates are drawn by the battle (they change), not by the city view
            CityView.Hidden.Clear();
            for (int b = 0; b < _city.Buildings.Count; b++)
                if (_city.Buildings[b].Fortification != Fortification.None) CityView.Hidden.Add(b);
            // a walled town: the modern buildings out in the country go, their ground open fields (WarTrial.Countryside)
            LoadDecor();
            var cleared = ClearCountryside();
            StrategyCameraController.RightButtonPans = false;

            var walk = new bool[_w * _w];
            bool forts = _city.Fort != null;
            for (int i = 0; i < walk.Length; i++)
                walk[i] = (CellTypes.IsWalkable((CellType)_city.Cells[i]) || (cleared != null && cleared[i])) && (!forts || _city.Fort[i] == 0);
            // the narrowest alleys a little wider (WarTrial.Alleys)
            var widened = WidenAlleys(walk);
            if (widened != null) for (int i = 0; i < walk.Length; i++) walk[i] |= widened[i];
            CityView.HiddenVersion++; // redraw the plain city (no safe-zone colours, the cut houses)
            _sim = new WarSim(walk, _w, _w);
            _sim.BattleSeed = (uint)System.Environment.TickCount | 1u; // each battle its own (whether and where the AI feints)
            SetupFog(walk); // each side sees only what it can (WarTrial.Fog)
            if (forts) AddFortifications();
            Deploy(walk);
            if (forts && _sim.Structures.Count > 0) SetupCivilians(walk);
            SetupSiegeDays(forts); // a long siege: its settings, the relief army (WarTrial.SiegeDays)
            // no watch along the walls any more: the walls start empty, the player mans them (2026-12-06)
            _sim.Build();
            _sim.BeginSiegeDays(); // (nothing in a single battle)
            // each commander with a guard of his own (the player moves him like a regiment: C)
            _sim.FormGuard(0);
            _sim.FormGuard(1);
            if (_sim.Structures.Count > 0) _sim.AttackHold = DefenseRules.AttackHold;
            OpenInnerGates(walk);
            // the town's men take up their posts at once (the gate manned, the reserve back); the ones meant for the
            // walls stand below them, by the stairs: the player sends them up
            if (_sim.ArrangeDefense(0, false)) Toast("Surlar boş: okçuları ve mızraklıları seç, sura sağ tıkla; merdivenlerden çıkarlar");
            _player = 0;
            _aiOn = true;
            _sim.AiTeam[1] = true;
            _sim.AiTeam[0] = false;
            _paused = true; // start paused: look, then give orders
            _over = false;
            _winner = -1;
            _speedIndex = 0;
            CreateVisuals();
            FrameArmies();
        }

        /// <summary>
        /// Starts the camera on the front: between the defended gate and the attackers (or between the armies), close
        /// enough that the regiments read as crowds, not dots. The zoom-out is capped (ViewMax) so the battle never
        /// shrinks into a map of the whole town.
        /// </summary>
        private void FrameArmies()
        {
            var cam = FindAnyObjectByType<StrategyCameraController>();
            if (cam == null) return;
            float2 a = 0f, b = 0f;
            int na = 0, nb = 0;
            foreach (var r in _sim.Regiments)
            {
                if (r.Watch) continue;
                if (r.Team == 0) { a += r.Centroid; na++; }
                else { b += r.Centroid; nb++; }
            }
            if (na == 0 || nb == 0) return;
            a /= na;
            b /= nb;
            var gate = _sim.DefendedGate(0);
            if (gate != null) a = gate.Center;
            _savedMaxView = cam.maxDistance;
            cam.maxDistance = ViewMax;
            float2 mid = math.lerp(a, b, 0.4f);
            cam.Frame(_worldOff + new Vector3(mid.x, 0f, mid.y), math.clamp(math.distance(a, b) * 0.8f, ViewHome.x, ViewHome.y));
        }

        /// <summary>The start view's distance range and the farthest the camera may zoom out in a battle (world units).</summary>
        private static readonly Vector2 ViewHome = new Vector2(55f, 90f);
        private const float ViewMax = 170f;
        private float _savedMaxView = -1f;

        private void Stop()
        {
            Active = false;
            StrategyCameraController.RightButtonPans = true;
            if (_savedMaxView > 0f)
            {
                var cam = FindAnyObjectByType<StrategyCameraController>();
                if (cam != null) cam.maxDistance = _savedMaxView;
                _savedMaxView = -1f;
            }
            _sim?.Dispose();
            _sim = null;
            if (_root != null) Destroy(_root);
            _root = null;
            _orderLines.Clear();
            if (_soldierMat != null) Destroy(_soldierMat);
            DestroyFarView();
            ClearFogMap();
            if (_fortMat != null) Destroy(_fortMat);
            if (_fortMesh != null) Destroy(_fortMesh);
            _gateDoors.Clear();
            _fortInside = null;
            ClearDebris();
            foreach (var m in _soldierMesh) if (m != null) Destroy(m);
            foreach (var m in _ramShed) if (m != null) Destroy(m);
            foreach (var m in _towerMesh) if (m != null) Destroy(m);
            foreach (var m in _catapultMesh) if (m != null) Destroy(m);
            if (_ramLog != null) Destroy(_ramLog);
            if (_bridgeMesh != null) Destroy(_bridgeMesh);
            if (_armMesh != null) Destroy(_armMesh);
            if (_stoneMesh != null) Destroy(_stoneMesh);
            if (_starMesh != null) Destroy(_starMesh);
            DestroyCivilianVisuals();
            DestroyAmbience();
            _followCommander = false;
            _toast = null;
            _commanderSeen = -1;
            _wallsGo = null;
            if (_arrowMat != null) Destroy(_arrowMat);
            if (_selMat != null) Destroy(_selMat);
            RestoreAlleys();
            CityView.Hidden.Clear();
            CityView.HiddenVersion++;
            if (HordeBridge.IsReady && HordeBridge.Game.Phase == GamePhase.Preparation)
                HordeBridge.Send(GameCommandType.ResetSpawnPoint); // the horde comes back
        }

        private void OnDestroy()
        {
            if (Active) Stop();
        }

        // ================================================================== deployment

        /// <summary>
        /// Two armies on the most open ground of the left and right thirds of the window, facing each other:
        /// spears and shields in the front line, archers behind, cavalry on the right wing.
        /// </summary>
        private void Deploy(bool[] walk)
        {
            var open = OpenCounts(walk, 10);
            if (DeploySiege(open)) return;
            // close enough to meet within a minute of marching (~150 m apart)
            var blue = BestOpen(open, 0.3f, 0.45f);
            var red = BestOpen(open, 0.55f, 0.7f);
            var face = math.normalizesafe(red - blue, new float2(1f, 0f));
            PlaceArmy(0, blue, face);
            PlaceArmy(1, red, -face);
        }

        /// <summary>One structure per wall stretch / tower / gate of the city's fortification layer; the defenders (team 0) hold them.</summary>
        private void AddFortifications()
        {
            var cells = new Dictionary<int, List<int>>();
            for (int i = 0; i < _city.FortId.Length; i++)
            {
                int f = _city.FortId[i];
                if (f < 0) continue;
                if (!cells.TryGetValue(f, out var l)) cells[f] = l = new List<int>();
                l.Add(i);
            }
            foreach (var kv in cells)
            {
                var info = _city.Forts[kv.Key];
                float h = info.Kind == Fortification.Tower ? 4f : info.Kind == Fortification.Gate ? 3.2f : 2.8f;
                _sim.AddStructure(info.Kind, kv.Value.ToArray(), 0, h);
            }
        }

        /// <summary>
        /// A siege: the gate with the most open ground on both sides is attacked. The attackers (team 1) form up
        /// outside it, the defenders (team 0) inside; "outside" = away from the middle of the fortifications.
        /// </summary>
        private bool DeploySiege(int[] open)
        {
            if (_sim.Structures.Count == 0) return false;
            var inside = Inside();
            var walk = new bool[_w * _w];
            for (int c = 0; c < walk.Length; c++) walk[c] = _sim.Walkable(c % _w, c / _w);

            // a town gate: open ground inside the ring on one side of its door, open country on the other. The
            // outer gate of a double gate leads into the walled yard between the two (inside, but small)
            float2 townMid = 0f;
            int townN = 0;
            for (int c = 0; c < inside.Length; c++) if (inside[c] && walk[c]) { townMid += new float2(c % _w + 0.5f, c / _w + 0.5f); townN++; }
            townMid = townN > 0 ? townMid / townN : new float2(_w * 0.5f);
            var attackers = ArmyOf(1, true);
            WarSim.Structure best = null;
            float bestScore = 0f;
            float2 bestArray = 0f, bestOut = 0f;
            List<(int cell, int steps)> bestCountry = null, bestTown = null;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate) continue;
                GateSides(st, walk, inside, out var inSeeds, out var outSeeds);
                if (inSeeds.Count == 0 || outSeeds.Count == 0) continue;
                // room for both armies: the open country before the gate and the town's streets behind it
                var country = Region(outSeeds, walk, 200);
                country.RemoveAll(e => inside[e.cell]);
                var town = Region(inSeeds, walk, 160);
                town.RemoveAll(e => !inside[e.cell]);
                int room = math.min(country.Count, town.Count * 2);
                if (room < 1500) continue;
                // the gate whose country has open fields for the attackers' array counts most (not suburbs)
                var outDir = math.normalizesafe(st.Center - townMid, new float2(0f, -1f));
                var at = ArrayPlace(attackers, st.Center, outDir, 85f, 150f, out float fit);
                float score = room * (0.25f + fit * fit);
                if (score <= bestScore) continue;
                bestScore = score;
                best = st;
                bestCountry = country;
                bestTown = town;
                bestArray = at;
                bestOut = outDir;
            }
            if (best == null) return false;
            // each army stays on its own side of the wall: the defenders in the streets behind the gate, the
            // attackers well out in the open country with room to form up and approach
            // the attackers out of a catapult's reach of the walls (80 cells), so the town has time to get ready:
            // one battle array in rows before the gate, out along the way it faces
            PlaceArmy(1, bestArray, -bestOut, true);
            PlaceArmyIn(0, bestTown, open, 8, 160, best.Center);
            SetupDefensePlan(best, inside);
            return true;
        }

        /// <summary>
        /// The cells the walls cut off from the map's edge: a flood from the border over everything but the
        /// fortifications (thickened by a cell to close hairline gaps in the drawing). True = inside the ring;
        /// the wall cells themselves are false.
        /// </summary>
        private bool[] Inside()
        {
            int n = _w * _w;
            var block = new bool[n];
            for (int z = 0; z < _w; z++)
            for (int x = 0; x < _w; x++)
            {
                if (_city.Fort[z * _w + x] == 0) continue;
                for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, nz = z + dz;
                    if (nx >= 0 && nz >= 0 && nx < _w && nz < _w) block[nz * _w + nx] = true;
                }
            }
            var outside = new bool[n];
            var q = new Queue<int>();
            for (int i = 0; i < _w; i++)
            {
                Seed(i);
                Seed((_w - 1) * _w + i);
                Seed(i * _w);
                Seed(i * _w + _w - 1);
            }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int x = c % _w, z = c / _w;
                if (x > 0) Seed(c - 1);
                if (x < _w - 1) Seed(c + 1);
                if (z > 0) Seed(c - _w);
                if (z < _w - 1) Seed(c + _w);
            }
            // the thickened band along the walls takes the side of the nearest ground off it, so the cells right
            // at a wall's foot (and a gate's door) belong to their own side
            var inside = new bool[n];
            var known = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (block[i]) continue;
                inside[i] = !outside[i];
                known[i] = true;
                q.Enqueue(i);
            }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int x = c % _w, z = c / _w;
                if (x > 0) Spread(c, c - 1);
                if (x < _w - 1) Spread(c, c + 1);
                if (z > 0) Spread(c, c - _w);
                if (z < _w - 1) Spread(c, c + _w);
            }
            return inside;

            void Spread(int from, int to)
            {
                if (known[to] || _city.Fort[to] != 0) return;
                known[to] = true;
                inside[to] = inside[from];
                q.Enqueue(to);
            }

            void Seed(int c)
            {
                if (block[c] || outside[c]) return;
                outside[c] = true;
                q.Enqueue(c);
            }
        }

        /// <summary>The open cells touching the gate (edge neighbours), split into the town side and the country side.</summary>
        /// <summary>
        /// The gates of an inner ring of walls (town on both sides) stand open: the defenders must be able to cross
        /// their own town. Only the gates out to the country stay shut. (They can still be shut with O.)
        /// </summary>
        private void OpenInnerGates(bool[] walk)
        {
            var inside = _sim.TownSide;
            if (inside == null) return;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate) continue;
                GateSides(st, walk, inside, out var ins, out var outs);
                if (ins.Count == 0 || outs.Count > 0) continue;
                st.Inner = true;
                _sim.OpenNow(st);
            }
        }

        private void GateSides(WarSim.Structure gate, bool[] walk, bool[] inside, out List<int> inSeeds, out List<int> outSeeds)
        {
            var ins = new List<int>();
            var outs = new List<int>();
            inSeeds = ins;
            outSeeds = outs;
            var seen = new HashSet<int>();
            foreach (int c in gate.Cells)
            {
                int x = c % _w, z = c / _w;
                if (x > 0) Touch(c - 1);
                if (x < _w - 1) Touch(c + 1);
                if (z > 0) Touch(c - _w);
                if (z < _w - 1) Touch(c + _w);
            }

            void Touch(int nc)
            {
                if (!walk[nc] || !seen.Add(nc)) return;
                (inside[nc] ? ins : outs).Add(nc);
            }
        }

        /// <summary>Breadth-first walk over open ground from the seeds, up to maxSteps: (cell, steps).</summary>
        private List<(int cell, int steps)> Region(List<int> seeds, bool[] walk, int maxSteps)
        {
            var dist = new Dictionary<int, int>();
            var q = new Queue<int>();
            foreach (int sd in seeds) { dist[sd] = 0; q.Enqueue(sd); }
            var res = new List<(int, int)>();
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int d = dist[c];
                res.Add((c, d));
                if (d >= maxSteps) continue;
                int x = c % _w, z = c / _w;
                if (x + 1 < _w) Try(c + 1);
                if (x > 0) Try(c - 1);
                if (z + 1 < _w) Try(c + _w);
                if (z > 0) Try(c - _w);
                void Try(int nc)
                {
                    if (!walk[nc] || dist.ContainsKey(nc)) return;
                    dist[nc] = d + 1;
                    q.Enqueue(nc);
                }
            }
            return res;
        }

        /// <summary>The most open cell between minSteps and maxSteps from the gate on that side.</summary>
        private float2 PickOpen(List<(int cell, int steps)> side, int[] open, int minSteps, int maxSteps)
        {
            int best = -1;
            float2 at = 0f;
            foreach (var (c, d) in side)
            {
                if (d < minSteps || d > maxSteps) continue;
                if (open[c] > best) { best = open[c]; at = new float2(c % _w + 0.5f, c / _w + 0.5f); }
            }
            if (best < 0 && side.Count > 0) { var last = side[side.Count - 1].cell; at = new float2(last % _w + 0.5f, last / _w + 0.5f); }
            return at;
        }

        /// <summary>The roomiest open ground in the step band, out in front of the gate (the nearer the way it faces, the better).</summary>
        private float2 PickOpenToward(List<(int cell, int steps)> side, int[] open, int minSteps, int maxSteps, float2 gate, float2 outward)
        {
            float best = -1f;
            float2 at = 0f;
            foreach (var (c, d) in side)
            {
                if (d < minSteps || d > maxSteps) continue;
                var p = new float2(c % _w + 0.5f, c / _w + 0.5f);
                float along = math.dot(math.normalizesafe(p - gate), outward);
                if (along <= 0.3f) continue;
                float score = open[c] * along * along;
                if (score > best) { best = score; at = p; }
            }
            return best < 0f ? PickOpen(side, open, minSteps, maxSteps) : at;
        }

        private int OpenAt(int[] open, float2 p)
        {
            int x = math.clamp((int)p.x, 0, _w - 1), z = math.clamp((int)p.y, 0, _w - 1);
            return open[z * _w + x];
        }

        private float2 BestOpenNear(int[] open, float2 c, int radius)
        {
            int best = -1;
            float2 at = c;
            for (int dz = -radius; dz <= radius; dz++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                int x = (int)c.x + dx, z = (int)c.y + dz;
                if (x < 0 || z < 0 || x >= _w || z >= _w || dx * dx + dz * dz > radius * radius) continue;
                int v = open[z * _w + x];
                if (v > best) { best = v; at = new float2(x + 0.5f, z + 0.5f); }
            }
            return at;
        }

        /// <summary>
        /// An army on one side of a gate: seven roomy spots in that side's ground (minSteps..maxSteps from the gate),
        /// 12+ cells apart; the nearest four take the front line, the next two the archers, the last the horse.
        /// Every regiment faces the gate.
        /// </summary>
        private void PlaceArmyIn(int team, List<(int cell, int steps)> side, int[] open, int minSteps, int maxSteps, float2 gate)
        {
            var army = ArmyOf(team, true);
            // open ground in the step band, the roomiest first, each regiment its own room around it (tighter
            // and nearer if this side has not got that much room)
            var spots = new List<(float2 at, int steps)>();
            for (float squeeze = 1f; squeeze >= 0.4f && spots.Count < army.Count; squeeze -= 0.2f)
            {
                spots.Clear();
                var cand = side.FindAll(e => e.steps >= minSteps && e.steps <= maxSteps);
                cand.Sort((p, q) => open[q.cell].CompareTo(open[p.cell]));
                float room = 0f;
                foreach (var r in army) room = math.max(room, SpotRoom(r));
                room *= squeeze;
                foreach (var (c, d) in cand)
                {
                    var at = new float2(c % _w + 0.5f, c / _w + 0.5f);
                    bool clear = true;
                    foreach (var sp in spots) if (math.distancesq(sp.at, at) < room * room) { clear = false; break; }
                    if (!clear) continue;
                    spots.Add((at, d));
                    if (spots.Count == army.Count) break;
                }
            }
            if (spots.Count < army.Count && minSteps > 45)
            {
                // the country is not that deep here: a little nearer
                PlaceArmyIn(team, side, open, minSteps - 25, maxSteps, gate);
                return;
            }
            if (spots.Count < army.Count)
            {
                // not enough room on this side: rows around the roomiest spot
                float2 c0 = spots.Count > 0 ? spots[0].at : PickOpen(side, open, minSteps, maxSteps);
                PlaceArmy(team, c0, math.normalizesafe(gate - c0), true);
                return;
            }
            spots.Sort((p, q) => p.steps.CompareTo(q.steps)); // the first in the order nearest the gate
            for (int k = 0; k < army.Count; k++)
            {
                var at = _simSnap(spots[k].at);
                _sim.AddRegiment(team, army[k].Type, army[k].Men, at, math.normalizesafe(gate - at, new float2(0, 1)), army[k].Files);
            }
        }

        /// <summary>The army in rows facing `face`: foot in front, then archers and engines, horse behind; centred on c.</summary>
        private void PlaceArmy(int team, float2 c, float2 face, bool siege = false)
        {
            var army = ArmyOf(team, siege);
            var spots = ArrayLayout(army, c, face);
            for (int k = 0; k < army.Count; k++)
                _sim.AddRegiment(team, army[k].Type, army[k].Men, _simSnap(spots[k]), face, army[k].Files);
        }

        /// <summary>
        /// Where each regiment of an army in rows stands: six abreast, each as wide as it is (a few cells between),
        /// the rows going back from c each as deep as its deepest regiment: one close-packed battle line.
        /// </summary>
        private static List<float2> ArrayLayout(List<RegimentSpec> army, float2 c, float2 face)
        {
            var right = new float2(face.y, -face.x);
            const int perRow = 6;
            const float gap = 3f, rowGap = 6f;
            var l = new List<float2>(army.Count);
            float back = 0f;
            for (int start = 0; start < army.Count; start += perRow)
            {
                int end = math.min(army.Count, start + perRow);
                float rowWidth = 0f, depth = 0f;
                for (int k = start; k < end; k++)
                {
                    rowWidth += Width(army[k]) + (k > start ? gap : 0f);
                    depth = math.max(depth, Depth(army[k]));
                }
                float x = -rowWidth * 0.5f;
                for (int k = start; k < end; k++)
                {
                    float w = Width(army[k]);
                    l.Add(c + right * (x + w * 0.5f) - face * back);
                    x += w + gap;
                }
                back += depth + rowGap;
            }
            return l;
        }

        private static float Width(RegimentSpec r) => UnitStats.IsEngine(r.Type) ? 6f : r.Files * UnitStats.For(r.Type).Spacing;
        private static float Depth(RegimentSpec r) => UnitStats.IsEngine(r.Type) ? 6f : math.ceil(r.Men / (float)math.max(1, r.Files)) * UnitStats.For(r.Type).Spacing;

        /// <summary>
        /// Where the attackers' array goes: out from the gate along the way it faces, as far as it fits (at most
        /// `far` cells, not nearer than `near`), with every regiment's place inside the map and on open ground
        /// (a little to either side if straight out does not fit). The first that fits from the far end in.
        /// </summary>
        private float2 ArrayPlace(List<RegimentSpec> army, float2 gate, float2 outward, float near, float far, out float fit)
        {
            var side = new float2(-outward.y, outward.x);
            float2 best = gate + outward * near;
            float bestScore = -1f;
            fit = 0f;
            for (float d = near; d <= far; d += 5f) // as near the walls as fits (out of a catapult's reach)
            foreach (float lat in new[] { 0f, 20f, -20f, 40f, -40f, 60f, -60f })
            {
                var c = gate + outward * d + side * lat;
                var spots = ArrayLayout(army, c, -outward);
                float ok = 0f;
                for (int k = 0; k < spots.Count; k++)
                {
                    var p = spots[k];
                    if (p.x < 8f || p.y < 8f || p.x > _w - 8f || p.y > _w - 8f) { ok = -1f; break; }
                    if (_sim.Walkable(p) && OpenRoom(p, SpotRoom(army[k]) * 0.5f)) ok += 1f; // its whole width, not its middle
                }
                if (ok < 0f) continue;
                float score = ok / spots.Count;
                if (score >= 0.9f) { fit = score; return c; }
                if (score > bestScore) { bestScore = score; best = c; }
            }
            fit = math.max(0f, bestScore);
            return best;
        }

        /// <summary>Open ground within `radius` of p, enough for a regiment to stand (not a lane between houses).</summary>
        private bool OpenRoom(float2 p, float radius = 8f)
        {
            int n = 0, open = 0;
            int r = (int)math.ceil(radius);
            for (int dz = -r; dz <= r; dz += 2)
            for (int dx = -r; dx <= r; dx += 2)
            {
                if (dx * dx + dz * dz > r * r) continue;
                n++;
                if (_sim.Walkable(p + new float2(dx, dz))) open++;
            }
            return open >= n * 0.92f; // a field, not yards between houses
        }

        private float2 _simSnap(float2 p)
        {
            p = math.clamp(p, 2f, _w - 3f);
            return _sim.SnapWalkable(p);
        }

        private int[] OpenCounts(bool[] walk, int r)
        {
            // summed-area table: walkable cells in a (2r+1)^2 square around each cell
            int n = _w + 1;
            var sat = new int[n * n];
            for (int z = 0; z < _w; z++)
            for (int x = 0; x < _w; x++)
                sat[(z + 1) * n + x + 1] = (walk[z * _w + x] ? 1 : 0) + sat[z * n + x + 1] + sat[(z + 1) * n + x] - sat[z * n + x];
            var res = new int[_w * _w];
            for (int z = 0; z < _w; z++)
            for (int x = 0; x < _w; x++)
            {
                int x0 = Mathf.Max(0, x - r), z0 = Mathf.Max(0, z - r), x1 = Mathf.Min(_w, x + r + 1), z1 = Mathf.Min(_w, z + r + 1);
                res[z * _w + x] = sat[z1 * n + x1] - sat[z0 * n + x1] - sat[z1 * n + x0] + sat[z0 * n + x0];
            }
            return res;
        }

        private float2 BestOpen(int[] open, float x0, float x1)
        {
            int best = -1, bi = 0;
            for (int z = (int)(_w * 0.3f); z < (int)(_w * 0.7f); z++)
            for (int x = (int)(_w * x0); x < (int)(_w * x1); x++)
            {
                int v = open[z * _w + x];
                if (v > best) { best = v; bi = z * _w + x; }
            }
            return new float2(bi % _w + 0.5f, bi / _w + 0.5f);
        }

        // ================================================================== input

        private bool OverGui(Vector2 screen)
        {
            var g = new Vector2(screen.x, Screen.height - screen.y);
            foreach (var r in _guiRects) if (r.Contains(g)) return true;
            return false;
        }

        private bool GroundPoint(Vector2 screen, out float2 p)
        {
            p = 0f;
            var cam = Camera.main;
            if (cam == null) return false;
            var ray = cam.ScreenPointToRay(screen);
            if (ray.direction.y > -1e-4f) return false;
            float t = -ray.origin.y / ray.direction.y;
            var hit = ray.GetPoint(t);
            p = new float2(hit.x + _wmin.x, hit.z + _wmin.y); // world -> map cells
            // the walls stand up out of the ground: what the cursor is on is the wall top it meets first, not the
            // ground behind it (clicking a wall walk used to land a few cells beyond it, outside)
            if (_sim != null && _sim.Structures.Count > 0)
            {
                float t0 = (4.5f - ray.origin.y) / ray.direction.y;
                if (t0 < t)
                {
                    float stepT = 0.2f / math.max(0.05f, new Vector2(ray.direction.x, ray.direction.z).magnitude);
                    for (float s = math.max(0f, t0); s < t; s += stepT)
                    {
                        var at = ray.GetPoint(s);
                        var q = new float2(at.x + _wmin.x, at.z + _wmin.y);
                        float h = _sim.WallHeight(q);
                        if (h > 0f && at.y <= h) { p = q; break; }
                    }
                }
            }
            return true;
        }

        private void HandleInput()
        {
            if (EditorInput()) return; // the map editor (F2) has the mouse (WarTrial.MapEditor)
            var kb = Keyboard.current;
            bool blocked = StrategyCameraController.HotkeysBlocked();
            if (kb != null && !blocked)
            {
                if (kb.spaceKey.wasPressedThisFrame) _paused = !_paused;
                if (kb.escapeKey.wasPressedThisFrame) { Stop(); return; }
                if (kb.hKey.wasPressedThisFrame) { PrepareOrder(); ForSelected(r => _sim.OrderHold(r)); }
                if (kb.bKey.wasPressedThisFrame) SplitSelected();
                if (kb.gKey.wasPressedThisFrame) MergeSelected();
                if (kb.kKey.wasPressedThisFrame && _soldierSel.Count == 1)
                {
                    foreach (int i in _soldierSel) _sim.SetCommander(_player, i);
                    foreach (var g in _sim.Regiments) if (g.Team == _player) g.Guard = false;
                    _soldierSel.Clear();
                    _sim.FormGuard(_player); // a guard of a dozen forms round him
                    Toast($"Yeni komutan: {Names.Of(_sim.Commander[_player], _player)}");
                }
                TacticsKeys(kb); // the commander, the timed actions, the alerts (WarTrial.Tactics)
                if (kb.nKey.wasPressedThisFrame) ToggleWorkMode();
                if (kb.oKey.wasPressedThisFrame) ToggleGate();
                // developer keys (testing): command the other side / switch the opponent AI
                if (kb.f1Key.wasPressedThisFrame) _showHelp = !_showHelp;
                if (kb.f9Key.wasPressedThisFrame) SwitchSide();
                if (kb.f10Key.wasPressedThisFrame) { _aiOn = !_aiOn; _sim.AiTeam[1 - _player] = _aiOn; }
            }
            var mouse = Mouse.current;
            if (mouse == null) return;
            var mp = mouse.position.ReadValue();
            bool shift = kb != null && kb.shiftKey.isPressed;

            if (mouse.leftButton.wasPressedThisFrame && !OverGui(mp)) { _leftDown = true; _leftStartScreen = mp; }
            if (mouse.leftButton.wasReleasedThisFrame && _leftDown)
            {
                _leftDown = false;
                if ((mp - _leftStartScreen).magnitude < 8f) ClickSelect(mp, shift);
                else BoxSelect(_leftStartScreen, mp, shift);
            }
            bool ctrl = kb != null && kb.ctrlKey.isPressed;
            if (mouse.rightButton.wasPressedThisFrame && !OverGui(mp) && GroundPoint(mp, out var w0))
            {
                _rightDown = true;
                _rightStartWorld = w0;
                _rightStartScreen = mp;
                _pathMode = ctrl;
                _path.Clear();
                _path.Add(w0);
            }
            if (_rightDown && _pathMode && GroundPoint(mp, out var wp))
            {
                // Ctrl + right drag: the route follows the mouse
                if (math.distance(wp, _path[_path.Count - 1]) >= 2.5f) _path.Add(wp);
                if (_pathLine != null)
                {
                    _pathLine.enabled = _path.Count > 1;
                    _pathLine.positionCount = _path.Count + 1;
                    for (int k = 0; k < _path.Count; k++) _pathLine.SetPosition(k, new Vector3(_path[k].x, 0.3f, _path[k].y));
                    _pathLine.SetPosition(_path.Count, new Vector3(wp.x, 0.3f, wp.y));
                }
                if (mouse.rightButton.wasReleasedThisFrame)
                {
                    _rightDown = false;
                    if (_pathLine != null) _pathLine.enabled = false;
                    if (math.distance(wp, _path[_path.Count - 1]) > 0.5f) _path.Add(wp);
                    if (_path.Count >= 2) OrderRoute(_path);
                    else OrderPoint(wp);
                }
            }
            else if (_rightDown && GroundPoint(mp, out var wNow))
            {
                bool drag = math.distance(wNow, _rightStartWorld) >= 2f;
                if (_dragLine != null)
                {
                    _dragLine.enabled = drag;
                    if (drag)
                    {
                        _dragLine.SetPosition(0, new Vector3(_rightStartWorld.x, 0.3f, _rightStartWorld.y));
                        _dragLine.SetPosition(1, new Vector3(wNow.x, 0.3f, wNow.y));
                    }
                }
                if (mouse.rightButton.wasReleasedThisFrame)
                {
                    _rightDown = false;
                    if (_dragLine != null) _dragLine.enabled = false;
                    if (_workMode && PlayerIsTown)
                    {
                        if (drag) WorkLine(_rightStartWorld, wNow);
                        else WorkClick(wNow);
                    }
                    else if (drag) OrderLine(_rightStartWorld, wNow);
                    else OrderPoint(wNow);
                }
            }
            else if (mouse.rightButton.wasReleasedThisFrame) _rightDown = false;
        }

        private void ForSelected(System.Action<Regiment> a)
        {
            foreach (var r in _sim.Regiments) if (r.Selected && r.Alive > 0 && r.Team == _player) a(r);
        }

        private List<Regiment> Selected()
        {
            var l = new List<Regiment>();
            foreach (var r in _sim.Regiments) if (r.Selected && r.Alive > 0 && r.Team == _player) l.Add(r);
            return l;
        }

        /// <summary>An intact gate of that team with a cell within 2.5 cells of p.</summary>
        private WarSim.Structure GateNear(float2 p, int team)
        {
            WarSim.Structure best = null;
            float bd = 2.5f * 2.5f;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate || st.Broken || st.Team != team) continue;
                foreach (int c in st.Cells)
                {
                    float d = math.distancesq(new float2(c % _w + 0.5f, c / _w + 0.5f), p);
                    if (d < bd) { bd = d; best = st; }
                }
            }
            return best;
        }

        private Regiment RegimentAt(float2 p, int team)
        {
            // nearest soldier of that team within 2 cells, else nearest centroid within 4
            Regiment best = null;
            float bd = 2f * 2f;
            for (int i = 0; i < _sim.Count; i++)
            {
                if (_sim.Alive[i] == 0 || _sim.Team[i] != team) continue;
                float d = math.distancesq(_sim.Pos[i], p);
                if (d < bd) { bd = d; best = _sim.Regiments[_sim.Reg[i]]; }
            }
            if (best != null) return best;
            bd = 4f * 4f;
            foreach (var r in _sim.Regiments)
            {
                if (r.Team != team || r.Alive == 0) continue;
                float d = math.distancesq(r.Centroid, p);
                if (d < bd) { bd = d; best = r; }
            }
            return best;
        }

        private void ClearSelection()
        {
            foreach (var r in _sim.Regiments) r.Selected = false;
            _soldierSel.Clear();
            _selGate = null;
        }

        /// <summary>The regiment a man belongs to for the player: a detachment's own regiment (its parent).</summary>
        private Regiment Root(Regiment r) => r.Parent >= 0 && _sim.Regiments[r.Parent].Alive > 0 ? _sim.Regiments[r.Parent] : r;

        /// <summary>Our man nearest p within 1.2 cells (-1 if none).</summary>
        private int SoldierAt(float2 p)
        {
            int best = -1;
            float bd = 1.2f * 1.2f;
            for (int i = 0; i < _sim.Count; i++)
            {
                if (_sim.Alive[i] == 0 || _sim.Team[i] != _player) continue;
                float d = math.distancesq(_sim.Pos[i], p);
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        /// <summary>
        /// Left click: the man under the cursor; a second click on him (double click) takes his whole regiment.
        /// Shift adds to (or takes out of) what is selected.
        /// </summary>
        private void ClickSelect(Vector2 screen, bool add)
        {
            if (!GroundPoint(screen, out var p)) { if (!add) ClearSelection(); return; }
            int i = SoldierAt(p);
            if (i < 0)
            {
                if (!add) ClearSelection();
                var gate = OwnGateAt(p); // a click on our gate picks it (O opens / shuts, R oil: WarTrial.Tactics)
                if (gate != null) { ClearSelection(); _selShelter = null; _selGate = gate; return; }
                PickShelter(p);
                return;
            }
            _selGate = null;
            _selShelter = null;
            var reg = Root(_sim.Regiments[_sim.Reg[i]]);
            bool dbl = Time.unscaledTime - _lastClickTime < 0.35f && _lastClickRegiment == reg.Id;
            _lastClickTime = Time.unscaledTime;
            _lastClickRegiment = reg.Id;
            if (dbl)
            {
                if (!add) ClearSelection();
                SelectRegiment(reg);
                return;
            }
            if (!add) ClearSelection();
            if (!_soldierSel.Remove(i)) _soldierSel.Add(i);
        }

        /// <summary>A whole regiment, with any detachments of it.</summary>
        private void SelectRegiment(Regiment r)
        {
            r.Selected = true;
            foreach (var g in _sim.Attached(r)) g.Selected = true;
            foreach (int i in r.Members) _soldierSel.Remove(i);
        }

        /// <summary>
        /// Left drag: the men inside the box. Where the box holds (nearly) a whole regiment, that regiment is
        /// selected as such.
        /// </summary>
        private void BoxSelect(Vector2 a, Vector2 b, bool add)
        {
            var cam = Camera.main;
            if (cam == null) return;
            if (!add) ClearSelection();
            var rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            var byRegiment = new Dictionary<int, List<int>>();
            for (int i = 0; i < _sim.Count; i++)
            {
                if (_sim.Alive[i] == 0 || _sim.Team[i] != _player) continue;
                var q = _sim.Pos[i];
                float y = _sim.OnWall[i] == 1 ? _sim.WallHeight(q) : 0.3f;
                var sp = cam.WorldToScreenPoint(_worldOff + new Vector3(q.x, y, q.y));
                if (sp.z <= 0f || !rect.Contains(new Vector2(sp.x, sp.y))) continue;
                int r = _sim.Reg[i];
                if (!byRegiment.TryGetValue(r, out var l)) byRegiment[r] = l = new List<int>();
                l.Add(i);
            }
            foreach (var kv in byRegiment)
            {
                var reg = _sim.Regiments[kv.Key];
                if (kv.Value.Count >= reg.Alive * 0.9f)
                {
                    reg.Selected = true;
                    // a regiment whose detachments are all in the box too is the regiment again
                    var root = Root(reg);
                    if (root != reg && root.Selected) continue;
                }
                else foreach (int i in kv.Value) _soldierSel.Add(i);
            }
            // a parent selected: its detachments go with it
            foreach (var r in _sim.Regiments)
                if (r.Selected && r.Parent < 0)
                    foreach (var g in _sim.Attached(r)) g.Selected = true;
        }

        /// <summary>
        /// Before an order: men picked one by one become detachments of their regiments (they keep belonging to
        /// it); a regiment given an order takes its detachments back first, so all of it obeys.
        /// </summary>
        private void PrepareOrder()
        {
            if (_soldierSel.Count > 0)
            {
                var byRegiment = new Dictionary<int, List<int>>();
                foreach (int i in _soldierSel)
                {
                    if (i < 0 || i >= _sim.Count || _sim.Alive[i] == 0 || _sim.Team[i] != _player) continue;
                    int r = _sim.Reg[i];
                    if (!byRegiment.TryGetValue(r, out var l)) byRegiment[r] = l = new List<int>();
                    l.Add(i);
                }
                _soldierSel.Clear();
                foreach (var kv in byRegiment)
                {
                    var from = _sim.Regiments[kv.Key];
                    if (from.Selected) continue; // the whole of it is ordered anyway
                    var det = kv.Value.Count >= from.Alive ? from : _sim.Detach(from, kv.Value, true);
                    if (det != null) det.Selected = true;
                }
            }
            foreach (var r in _sim.Regiments)
            {
                if (!r.Selected || r.Alive == 0 || r.Team != _player || r.Parent >= 0) continue;
                var kids = _sim.Attached(r);
                if (kids.Count == 0) continue;
                // only if every detachment is selected with it (a detachment picked on its own is ordered alone)
                bool all = true;
                foreach (var g in kids) all &= g.Selected;
                if (all) _sim.Rejoin(r);
            }
        }

        /// <summary>B: every selected regiment splits down the middle of its front; both halves stay selected.</summary>
        private WarSim.Structure NearestFreeStructure(WarSim.Structure near, Regiment r)
        {
            WarSim.Structure best = null;
            float bd = 30f * 30f;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind == Fortification.Gate || st.Team != r.Team) continue;
                if (_sim.FreeSlots(st) == 0) continue;
                float d = math.distancesq(st.Center, near.Center);
                if (d < bd) { bd = d; best = st; }
            }
            return best;
        }

        private void SplitSelected()
        {
            // men picked one by one: a regiment of their own
            if (_soldierSel.Count > 0)
            {
                var byRegiment = new Dictionary<int, List<int>>();
                foreach (int i in _soldierSel)
                {
                    if (i < 0 || i >= _sim.Count || _sim.Alive[i] == 0 || _sim.Team[i] != _player) continue;
                    int r = _sim.Reg[i];
                    if (!byRegiment.TryGetValue(r, out var l)) byRegiment[r] = l = new List<int>();
                    l.Add(i);
                }
                _soldierSel.Clear();
                foreach (var kv in byRegiment)
                {
                    var det = _sim.Detach(_sim.Regiments[kv.Key], kv.Value, false);
                    if (det != null) det.Selected = true;
                }
                return;
            }
            foreach (var r in Selected())
            {
                // a detachment: now a regiment of its own; a regiment: split down the middle of its front
                if (r.Parent >= 0) { r.Parent = -1; continue; }
                var half = _sim.SplitHalf(r);
                if (half != null) half.Selected = true;
            }
        }

        /// <summary>G: selected regiments of the same type become one (into the largest of each type).</summary>
        private void MergeSelected()
        {
            var sel = Selected();
            for (int t = 0; t < UnitStats.Types; t++)
            {
                var group = sel.FindAll(r => (int)r.Type == t);
                if (group.Count < 2) continue;
                var into = _sim.Merge(group);
                if (into != null) into.Selected = true;
            }
        }

        private void OrderPoint(float2 p)
        {
            PrepareOrder();
            var sel = Selected();
            if (sel.Count == 0) return;
            int cell = (int)math.floor(p.y) * _w + (int)math.floor(p.x);
            var structure = p.x >= 0 && p.y >= 0 && p.x < _w && p.y < _w ? _sim.StructureAt(cell) : null;
            if (BoardTowerAt(sel, p)) return;
            if (structure != null && structure.Team != _player && structure.Kind != Fortification.Gate && ClimbEnemyWall(sel, structure, p)) return;
            if (structure != null && structure.Team == _player && structure.Kind != Fortification.Gate)
            {
                // up on the wall / tower: one regiment per stretch, the others take the neighbouring ones
                foreach (var r in sel)
                    if (!_sim.OrderGarrison(r, structure, p))
                        _sim.OrderGarrison(r, NearestFreeStructure(structure, r), p);
                return;
            }
            // catapults throw at whatever enemy is clicked (wall, gate, regiment); towers dock on a clicked wall
            var enemyHere = RegimentAt(p, 1 - _player);
            var enemyWall = structure != null && structure.Team != _player && structure.Kind != Fortification.Gate ? structure : null;
            bool enemyThing = enemyHere != null || enemyWall != null || GateNear(p, 1 - _player) != null;
            if (enemyThing)
            {
                sel.RemoveAll(r =>
                {
                    if (r.Type == UnitType.Catapult)
                        return enemyHere != null ? _sim.OrderBombardRegiment(r, enemyHere.Id) : _sim.OrderBombard(r, p);
                    if (r.Type == UnitType.SiegeTower && enemyWall != null) return _sim.OrderSiegeTower(r, enemyWall, p);
                    return false;
                });
                if (sel.Count == 0) return;
            }
            var enemyGate = GateNear(p, 1 - _player);
            if (enemyGate != null)
            {
                // rams batter it, everyone else hacks at it from its door
                foreach (var r in sel)
                {
                    if (r.Type == UnitType.Ram && _sim.OrderRam(r, enemyGate)) continue;
                    var access = _sim.AccessPoint(r, enemyGate);
                    _sim.OrderMove(r, access, math.normalizesafe(enemyGate.Center - access, r.Facing), -1, true);
                }
                return;
            }
            var enemy = RegimentAt(p, 1 - _player);
            if (enemy != null)
            {
                foreach (var r in sel) _sim.OrderCharge(r, enemy.Id);
                return;
            }
            if (OrderAtBarricade(sel, p)) return;
            // keep the group's shape: side by side across the march direction
            float2 c = 0f;
            foreach (var r in sel) c += r.Centroid;
            c /= sel.Count;
            var face = math.normalizesafe(p - c, sel[0].Facing);
            var right = new float2(face.y, -face.x);
            // order the regiments left-to-right as they stand now (in a street they queue instead: WarSim)
            sel.Sort((x, y) => math.dot(x.Centroid - c, right).CompareTo(math.dot(y.Centroid - c, right)));
            _sim.OrderGroupMove(sel, p, face);
        }

        /// <summary>
        /// Ctrl + right drag: everyone follows the drawn route; at its end they stand side by side across the
        /// last stretch, facing the way the route was going.
        /// </summary>
        private void OrderRoute(List<float2> path)
        {
            PrepareOrder();
            var sel = Selected();
            if (sel.Count == 0) return;
            var end = path[path.Count - 1];
            var face = math.normalizesafe(end - path[math.max(0, path.Count - 2)], sel[0].Facing);
            var right = new float2(face.y, -face.x);
            float total = 0f;
            foreach (var r in sel) total += r.Files * UnitStats.For(r.Type).Spacing + 2f;
            float x0 = -total * 0.5f;
            var pts = new List<float2>();
            foreach (var r in sel)
            {
                float wdt = r.Files * UnitStats.For(r.Type).Spacing + 2f;
                pts.Clear();
                for (int k = 1; k < path.Count - 1; k++) pts.Add(path[k]);
                pts.Add(end + right * (x0 + wdt * 0.5f));
                _sim.OrderPath(r, pts, face);
                x0 += wdt;
            }
        }

        /// <summary>Right drag: the selected regiments share the drawn line (by size), facing away from it.</summary>
        private void OrderLine(float2 a, float2 b)
        {
            PrepareOrder();
            var sel = Selected();
            if (sel.Count == 0) return;
            var dir = b - a;
            float len = math.length(dir);
            dir /= len;
            var face = new float2(-dir.y, dir.x);
            // face the enemy side of the line
            float2 enemyC = 0f;
            int ec = 0;
            foreach (var r in _sim.Regiments) if (r.Team != _player && r.Alive > 0) { enemyC += r.Centroid; ec++; }
            if (ec > 0 && math.dot(enemyC / ec - (a + b) * 0.5f, face) < 0f) face = -face;
            var right = new float2(face.y, -face.x);
            if (math.dot(right, dir) < 0f) { var t = a; a = b; b = t; dir = -dir; }
            sel.Sort((x, y) => math.dot(x.Centroid - a, dir).CompareTo(math.dot(y.Centroid - a, dir)));
            int sum = 0;
            foreach (var r in sel) sum += r.Alive;
            float at = 0f;
            foreach (var r in sel)
            {
                float share = len * r.Alive / math.max(1, sum);
                int files = Mathf.Max(2, Mathf.RoundToInt(share / UnitStats.For(r.Type).Spacing));
                _sim.OrderMove(r, a + dir * (at + share * 0.5f), face, files);
                at += share;
            }
        }

        private void SwitchSide()
        {
            foreach (var r in _sim.Regiments) r.Selected = false;
            _player = 1 - _player;
            _workMode = false;
            _sim.AiTeam[_player] = false;
            _sim.AiTeam[1 - _player] = _aiOn;
        }

        // ================================================================== drawing

        private static readonly Color[] TeamColor = { new Color(0.13f, 0.3f, 0.82f), new Color(0.7f, 0.16f, 0.12f) };

        private void CreateVisuals()
        {
            _root = new GameObject("WarTrial");
            _root.transform.position = _worldOff;
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cube = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            for (int t = 0; t < 2; t++)
                for (int l = 0; l < SoldierMeshes.Looks; l++)
                    _soldierMesh[t, l] = SoldierMeshes.Create((SoldierMeshes.Look)l, TeamColor[t]);
            for (int t = 0; t < 2; t++)
            {
                _ramShed[t] = SoldierMeshes.CreateRamShed(TeamColor[t]);
                _towerMesh[t] = SoldierMeshes.CreateSiegeTower(TeamColor[t]);
                _catapultMesh[t] = SoldierMeshes.CreateCatapultFrame(TeamColor[t]);
            }
            _ramLog = SoldierMeshes.CreateRamLog();
            _bridgeMesh = SoldierMeshes.CreateBridge();
            _armMesh = SoldierMeshes.CreateCatapultArm();
            _stoneMesh = SoldierMeshes.CreateStone();
            _starMesh = SoldierMeshes.CreateStar();
            // one ink material for every soldier: colours come from the meshes, thin outlines (they are small)
            _soldierMat = Instanced(MaterialFactory.Lit(Color.white));
            if (_soldierMat.HasProperty("_UseVertexColor")) _soldierMat.SetFloat("_UseVertexColor", 1f);
            if (_soldierMat.HasProperty("_EdgeAmount")) _soldierMat.SetFloat("_EdgeAmount", 0.35f);
            _fortMat = MaterialFactory.Instance(MaterialFactory.Lit(Color.white));
            if (_fortMat.HasProperty("_UseVertexColor")) _fortMat.SetFloat("_UseVertexColor", 1f);
            _arrowMat = Instanced(MaterialFactory.Unlit(new Color(0.15f, 0.12f, 0.1f)));
            _selMat = Instanced(MaterialFactory.Unlit(new Color(1f, 0.85f, 0.2f)));
            BuildFortMeshes();
            CreateCivilianVisuals();
            CreateAmbience();
            _dragLine = NewLine("FrontLine", new Color(1f, 0.85f, 0.2f), 0.5f);
            _dragLine.enabled = false;
            _pathLine = NewLine("Route", new Color(1f, 0.85f, 0.2f), 0.3f);
            _pathLine.enabled = false;
        }

        private static readonly Color Stone = new Color(0.74f, 0.68f, 0.58f);
        private static readonly Color StoneDark = new Color(0.58f, 0.52f, 0.45f);
        private static readonly Color Roof = new Color(0.55f, 0.27f, 0.2f);
        private static readonly Color DoorWood = new Color(0.4f, 0.27f, 0.16f);

        /// <summary>
        /// Walls and towers as one stone mesh (a block per cell, merlons on every other one, towers taller with a
        /// tiled roof); each gate a wooden door of its own (hidden when it breaks) under a stone lintel.
        /// Drawn with the soldiers' vertex-colour ink material, in map cells under the shifted root.
        /// </summary>
        private void BuildFortMeshes()
        {
            if (_sim.Structures.Count == 0) return;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate) continue;
                var door = new SoldierMeshes.Builder();
                foreach (int c in st.Cells)
                {
                    float x = c % _w + 0.5f, z = c / _w + 0.5f;
                    door.Box(new Vector3(x, 1.1f, z), new Vector3(1.0f, 2.2f, 1.0f), Vector3.zero, DoorWood);
                }
                var go = new GameObject("Gate");
                go.transform.SetParent(_root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = door.Build("GateDoor");
                go.AddComponent<MeshRenderer>().sharedMaterial = _fortMat;
                _gateDoors[st.Id] = go;
            }
            BuildStoneMesh();
        }

        private static readonly Color Rubble = new Color(0.66f, 0.6f, 0.52f);

        /// <summary>
        /// The stone of the walls, towers and gate arches as one mesh; cells knocked down by stones become low
        /// heaps of rubble. Built again whenever a breach opens.
        /// </summary>
        private void BuildStoneMesh()
        {
            var stone = new SoldierMeshes.Builder();
            foreach (var st in _sim.Structures)
            {
                foreach (int c in st.Cells)
                {
                    float x = c % _w + 0.5f, z = c / _w + 0.5f;
                    if (_sim.IsBreached(c))
                    {
                        // a heap of rubble, its blocks scattered a little by the cell
                        int h = c * 7919;
                        stone.Box(new Vector3(x, 0.15f, z), new Vector3(1.05f, 0.3f, 1.05f), Vector3.zero, Rubble);
                        stone.Box(new Vector3(x + (h % 5 - 2) * 0.08f, 0.38f, z + (h % 3 - 1) * 0.12f), new Vector3(0.45f, 0.3f, 0.4f), new Vector3(0f, h % 40, 12f), Stone);
                        stone.Box(new Vector3(x - 0.25f, 0.3f, z + 0.2f), new Vector3(0.3f, 0.25f, 0.35f), new Vector3(15f, h % 60, 0f), StoneDark);
                        continue;
                    }
                    FortCell(stone, st, c, x, z);
                }
                if (st.Kind == Fortification.Tower) TowerRoof(stone, st);
                if (st.Kind == Fortification.Gate && !st.Broken)
                    Flag(stone, new Vector3(st.Center.x, 3.2f + 0.6f, st.Center.y), 1.8f, TeamColor[st.Team], 1.2f); // over the gate
            }
            StairMeshes(stone);
            var old = _fortMesh;
            _fortMesh = stone.Build("Fortifications");
            if (_wallsGo == null)
            {
                _wallsGo = new GameObject("Fortifications");
                _wallsGo.transform.SetParent(_root.transform, false);
                _wallsGo.AddComponent<MeshFilter>();
                _wallsGo.AddComponent<MeshRenderer>().sharedMaterial = _fortMat;
            }
            _wallsGo.GetComponent<MeshFilter>().sharedMesh = _fortMesh;
            if (old != null) Destroy(old);
        }

        private bool[] _fortInside;

        /// <summary>The flights up the walls (WarSim.Stairs): stone steps against the wall's town side, from the ground up to the wall walk.</summary>
        private void StairMeshes(SoldierMeshes.Builder stone)
        {
            const int steps = 8;
            foreach (var s in _sim.Stairs)
            {
                if (_sim.IsBreached((int)math.floor(s.Top.y) * _w + (int)math.floor(s.Top.x))) continue;
                float h = _sim.Structures[s.Struct].Height;
                var run = s.Foot - s.Landing;
                float len = math.length(run);
                var dir = run / math.max(1e-4f, len);
                var outward = math.normalizesafe(s.Landing - s.Top);
                // wide flights (men three abreast) reach into the second row of ground beside the wall
                float width = s.Lanes > 1 ? 1.45f : 0.8f;
                var toWall = outward * (s.Lanes > 1 ? 0.22f : -0.08f);
                float yaw = math.degrees(math.atan2(dir.x, dir.y));
                for (int k = 0; k < steps; k++)
                {
                    float top = h * (1f - (float)k / steps);
                    var c = s.Landing + dir * (len * (k + 0.5f) / steps) + toWall;
                    var col = k % 2 == 0 ? Stone : Color.Lerp(Stone, StoneDark, 0.4f);
                    stone.Box(new Vector3(c.x, top * 0.5f, c.y), new Vector3(width, top, len / steps + 0.02f), new Vector3(0f, yaw, 0f), col);
                }
                // the landing at the top, level with the wall walk
                var l = s.Landing - dir * 0.25f + toWall;
                stone.Box(new Vector3(l.x, h * 0.5f, l.y), new Vector3(width, h, 0.5f), new Vector3(0f, yaw, 0f), StoneDark);
            }
        }

        /// <summary>
        /// One cell of wall, tower or gate: the stone (a little lighter or darker cell by cell, a wider footing),
        /// and on top a parapet along each open side: merlons on the country side, a low rail on the town side.
        /// </summary>
        private void FortCell(SoldierMeshes.Builder stone, WarSim.Structure st, int c, float x, float z)
        {
            _fortInside ??= Inside();
            int hsh = (c * 73856093) ^ (c >> 3) * 19349663;
            float tint = ((hsh >> 4) & 15) / 15f;
            var body = Color.Lerp(st.Kind == Fortification.Wall ? Stone : StoneDark, st.Kind == Fortification.Wall ? StoneDark : Stone, tint * 0.3f);
            float h = st.Height;
            if (st.Kind == Fortification.Gate)
            {
                // the arch over the door, the gatehouse's sides, its parapet
                stone.Box(new Vector3(x, 2.7f, z), new Vector3(1.02f, 1.0f, 1.02f), Vector3.zero, StoneDark);
                h = 3.2f;
            }
            else
            {
                stone.Box(new Vector3(x, h * 0.5f, z), new Vector3(1.02f, h, 1.02f), Vector3.zero, body);
                stone.Box(new Vector3(x, 0.22f, z), new Vector3(1.1f, 0.44f, 1.1f), Vector3.zero, StoneDark); // footing
                stone.Box(new Vector3(x, h - 0.04f, z), new Vector3(1.04f, 0.08f, 1.04f), Vector3.zero, StoneDark); // walk's edge
            }
            int cx = c % _w, cz = c / _w;
            Side(stone, st, cx + 1, cz, x, z, h, 1, 0);
            Side(stone, st, cx - 1, cz, x, z, h, -1, 0);
            Side(stone, st, cx, cz + 1, x, z, h, 0, 1);
            Side(stone, st, cx, cz - 1, x, z, h, 0, -1);
        }

        /// <summary>The parapet on one side of a fortification cell, if that side is open (not more wall).</summary>
        private void Side(SoldierMeshes.Builder stone, WarSim.Structure st, int nx, int nz, float x, float z, float h, int dx, int dz)
        {
            bool inMap = nx >= 0 && nz >= 0 && nx < _w && nz < _w;
            int n = inMap ? nz * _w + nx : -1;
            if (inMap)
            {
                var other = _sim.StructureAt(n);
                // more wall that side: no parapet, unless it is a lower stretch beside a tower
                if (other != null && !(_sim.IsBreached(n)) && !(st.Kind == Fortification.Tower && other.Kind != Fortification.Tower)) return;
            }
            bool town = inMap && _fortInside[n];
            var at = new Vector3(x + dx * 0.44f, h, z + dz * 0.44f);
            var along = new Vector3(math.abs(dz), 0f, math.abs(dx));
            Vector3 Size(float len, float hh, float thick) => new Vector3(dx != 0 ? thick : len, hh, dz != 0 ? thick : len);
            if (town && st.Kind != Fortification.Tower)
            {
                stone.Box(at + Vector3.up * 0.09f, Size(1.02f, 0.18f, 0.12f), Vector3.zero, StoneDark); // the rail on the town side
                return;
            }
            // the country side (and every side of a tower): a breastwork and two merlons a cell
            stone.Box(at + Vector3.up * 0.14f, Size(1.04f, 0.28f, 0.18f), Vector3.zero, Stone);
            stone.Box(at + Vector3.up * 0.44f + along * 0.26f, Size(0.3f, 0.34f, 0.2f), Vector3.zero, Stone);
            stone.Box(at + Vector3.up * 0.44f - along * 0.26f, Size(0.3f, 0.34f, 0.2f), Vector3.zero, Stone);
        }

        /// <summary>A tower's pointed roof of tiles in the middle of its crenellated top.</summary>
        private void TowerRoof(SoldierMeshes.Builder stone, WarSim.Structure st)
        {
            int x0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, z1 = int.MinValue;
            foreach (int c in st.Cells)
            {
                if (_sim.IsBreached(c)) return; // knocked about: no roof
                x0 = math.min(x0, c % _w); x1 = math.max(x1, c % _w);
                z0 = math.min(z0, c / _w); z1 = math.max(z1, c / _w);
            }
            float sx = x1 - x0 + 1f, sz = z1 - z0 + 1f;
            var mid = new Vector3(x0 + sx * 0.5f, st.Height, z0 + sz * 0.5f);
            float w = math.min(sx, sz) * 0.7f;
            float y = st.Height + 0.05f;
            for (int k = 0; k < 5; k++)
            {
                float f = 1f - k / 5f;
                stone.Box(new Vector3(mid.x, y + 0.22f, mid.z), new Vector3(w * f, 0.44f, w * f), Vector3.zero, Color.Lerp(Roof, Roof * 0.8f, k / 5f));
                y += 0.44f;
            }
            stone.Box(new Vector3(mid.x, y + 0.2f, mid.z), new Vector3(0.06f, 0.4f, 0.06f), Vector3.zero, StoneDark); // finial
            Flag(stone, new Vector3(mid.x, y + 0.3f, mid.z), 1.6f, TeamColor[st.Team]); // its banner
        }

        /// <summary>Stones landing: dust and a jolt; a wall cell knocked down: the wall is drawn again.</summary>
        private void StonesLanded()
        {
            var impacts = _sim.TakeImpacts();
            var breaches = _sim.TakeBreaches();
            if (impacts.Count == 0 && breaches.Count == 0) return;
            var fx = FindAnyObjectByType<CollapseEffects>();
            foreach (var p in impacts)
            {
                var at = _worldOff + new Vector3(p.x, 0f, p.y);
                if (fx != null) fx.Blast(at, 1.2f);
                SpawnDebris(p);
            }
            if (impacts.Count > 0) StrategyCameraController.Shake(0.12f);
            if (breaches.Count == 0) return;
            foreach (int c in breaches)
            {
                var at = _worldOff + new Vector3(c % _w + 0.5f, 0f, c / _w + 0.5f);
                if (fx != null) fx.Collapse(at, new Vector2(1.5f, 1.5f), Stone, 1f);
                SpawnBreachDebris(c);
            }
            StrategyCameraController.Shake(0.35f);
            BuildStoneMesh();
        }

        /// <summary>A gate gave way: the door goes, dust and splinters fly, the camera shakes.</summary>
        private void GatesBroken()
        {
            foreach (int id in _sim.TakeBrokenGates())
            {
                if (_gateDoors.TryGetValue(id, out var go) && go != null) go.SetActive(false);
                var st = _sim.Structures[id];
                var at = _worldOff + new Vector3(st.Center.x, 0f, st.Center.y);
                var fx = FindAnyObjectByType<CollapseEffects>();
                if (fx != null)
                {
                    fx.Collapse(at, new Vector2(3f, 3f), DoorWood, 1f);
                    fx.Blast(at, 3f);
                }
                StrategyCameraController.Shake(0.5f);
            }
        }

        private static Material Instanced(Material shared)
        {
            var m = MaterialFactory.Instance(shared);
            m.enableInstancing = true;
            return m;
        }

        private LineRenderer NewLine(string name, Color c, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.useWorldSpace = false; // under the root, which sits at the window shift
            lr.widthMultiplier = width;
            lr.sharedMaterial = MaterialFactory.Unlit(c);
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// <summary>Submits this frame's soldier / arrow meshes (also for previews rendered by hand).</summary>
        public void Draw()
        {
            if (_sim == null || _cube == null || _soldierMat == null) return;
            // soldiers by team and look (spears go down when the line holds or fights)
            float now = Time.time;
            var rp = new RenderParams(_soldierMat) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            DrawWallDamage(); DrawWreckage(); // what the siege does to things (WarTrial.Siegeworks)
            DrawRally(); // the rally point's banner (WarTrial.Rally)
            DrawOil(); // boiling oil poured at a gate (WarTrial.Tactics)
            DrawSoldiers(rp, now); // one pass, only those in view (WarTrial.DrawFast)
            DrawFarView(); // zoomed out: a wash and a banner per regiment (WarTrial.FarView)
            DrawCivilians(rp);
            DrawDebris(rp);
            // rams: the shed over the crew, the log swinging at the door
            foreach (var r in _sim.Regiments)
            {
                if (r.Type != UnitType.Ram || r.Alive == 0 || !InSight(r)) continue;
                var f = new Vector3(r.Facing.x, 0f, r.Facing.y);
                var rot = Quaternion.LookRotation(f);
                // the shed's nose a little behind the front of the crew
                var at = new Vector3(r.Anchor.x, 0f, r.Anchor.y) - f * 1.5f;
                Graphics.RenderMesh(rp, _ramShed[r.Team], 0, _toWorld * Matrix4x4.TRS(at, rot, Vector3.one));
                float swing = r.Ramming ? Mathf.Pow(Mathf.Max(0f, Mathf.Sin(now * 2.2f)), 3f) * 0.55f - 0.15f : -0.2f;
                Graphics.RenderMesh(rp, _ramLog, 0, _toWorld * Matrix4x4.TRS(at + f * swing, rot, Vector3.one));
            }
            // siege towers (bridge down onto the wall when docked) and catapults (the arm swings after a throw)
            foreach (var r in _sim.Regiments)
            {
                if (r.Alive == 0 && !(r.Type == UnitType.SiegeTower && r.Docked)) continue;
                if (r.Alive > 0 && !InSight(r)) continue;
                var f = new Vector3(r.Facing.x, 0f, r.Facing.y);
                var rot = Quaternion.LookRotation(f);
                if (r.Type == UnitType.SiegeTower)
                {
                    var at = new Vector3(r.Anchor.x, 0f, r.Anchor.y) - f * 0.9f;
                    Graphics.RenderMesh(rp, _towerMesh[r.Team], 0, _toWorld * Matrix4x4.TRS(at, rot, Vector3.one));
                    // the bridge: from the tower's top storey over the wall, up when rolling
                    int cells = 0;
                    foreach (int c in r.Bridge) if (math.dot(new float2(c % _w + 0.5f, c / _w + 0.5f) - r.Anchor, r.Facing) > 0f) cells++;
                    float len = math.max(1.2f, cells * 0.5f + 1.2f);
                    var hinge = at + f * 0.9f + Vector3.up * 3.0f;
                    var tilt = r.Docked ? Quaternion.Euler(4f, 0f, 0f) : Quaternion.Euler(-80f, 0f, 0f);
                    Graphics.RenderMesh(rp, _bridgeMesh, 0, _toWorld * Matrix4x4.TRS(hinge, rot * tilt, new Vector3(1f, 1f, len)));
                }
                else if (r.Type == UnitType.Catapult)
                {
                    var at = new Vector3(r.Anchor.x, 0f, r.Anchor.y) - f * 1.2f;
                    Graphics.RenderMesh(rp, _catapultMesh[r.Team], 0, _toWorld * Matrix4x4.TRS(at, rot, Vector3.one));
                    // cocked: long arm down at the back; thrown: it whips over to the front and settles back
                    float u = Mathf.Clamp01(r.SinceShot / 0.6f);
                    float ang = r.SinceShot < 0.6f ? Mathf.Lerp(-150f, -40f, u * u) : Mathf.Lerp(-40f, -150f, Mathf.Clamp01((r.SinceShot - 0.6f) / 4f));
                    Graphics.RenderMesh(rp, _armMesh, 0, _toWorld * Matrix4x4.TRS(at + Vector3.up * 1.8f, rot * Quaternion.Euler(ang, 0f, 0f), Vector3.one));
                }
            }
            foreach (var s in _sim.Stones)
            {
                float u = Mathf.Clamp01(s.T / s.Duration);
                float dist = math.distance(s.From, s.To);
                var p2 = math.lerp(s.From, s.To, u);
                float h = 2.6f + dist * 0.22f * 4f * u * (1f - u) - 2.4f * u;
                Graphics.RenderMesh(rp, _stoneMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(p2.x, h, p2.y), Quaternion.Euler(u * 720f, u * 300f, 0f), Vector3.one));
            }
            // the commander: a small gold star over his head, slowly turning
            {
                int c = _sim.Commander[_player];
                if (c >= 0 && _sim.Alive[c] == 1 && _starMesh != null)
                {
                    var q = _sim.Pos[c];
                    float y = (_sim.OnWall[c] == 1 ? _sim.WallHeight(q) : _sim.BridgeHeight(q)) + 1.15f + Mathf.Sin(now * 2f) * 0.05f;
                    var rpStar = new RenderParams(_soldierMat) { shadowCastingMode = ShadowCastingMode.Off };
                    // always face the camera (readable from above too), a slow sway on its own axis
                    var view = Camera.main != null ? Camera.main.transform.forward : Vector3.forward;
                    var rot = Quaternion.LookRotation(view) * Quaternion.Euler(0f, 0f, Mathf.Sin(now * 1.5f) * 12f);
                    Graphics.RenderMesh(rpStar, _starMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(q.x, y, q.y), rot, Vector3.one * 2.4f));
                }
            }
            // men picked one by one and the men of selected detachments: a small mark at their feet
            if (_selMat != null && (_soldierSel.Count > 0 || AnyDetachmentSelected()))
            {
                var rpSel = new RenderParams(_selMat) { shadowCastingMode = ShadowCastingMode.Off };
                _batch.Clear();
                for (int i = 0; i < _sim.Count; i++)
                {
                    if (_sim.Alive[i] == 0 || _sim.Team[i] != _player) continue;
                    var reg = _sim.Regiments[_sim.Reg[i]];
                    if (!_soldierSel.Contains(i) && !(reg.Selected && reg.Parent >= 0)) continue;
                    var q = _sim.Pos[i];
                    float y = (_sim.OnWall[i] == 1 ? _sim.WallHeight(q) : _sim.BridgeHeight(q)) + 0.03f;
                    _batch.Add(_toWorld * Matrix4x4.TRS(new Vector3(q.x, y, q.y), Quaternion.identity, new Vector3(0.32f, 0.02f, 0.32f)));
                    if (_batch.Count == 1023) { Graphics.RenderMeshInstanced(rpSel, _cube, 0, _batch); _batch.Clear(); }
                }
                if (_batch.Count > 0) Graphics.RenderMeshInstanced(rpSel, _cube, 0, _batch);
            }
            // the fallen (built once, drawn when in view)
            DrawCorpses();
            // arrows in flight
            {
                var rpArrow = new RenderParams(_arrowMat) { shadowCastingMode = ShadowCastingMode.Off };
                _batch.Clear();
                foreach (var a in _sim.Arrows)
                {
                    float u = Mathf.Clamp01(a.T / a.Duration);
                    float dist = math.distance(a.From, a.To);
                    float arc = dist * 0.18f;
                    var p = math.lerp(a.From, a.To, u);
                    float h = 1.2f + 4f * arc * u * (1f - u);
                    float dh = 4f * arc * (1f - 2f * u) / math.max(0.1f, dist);
                    var d = math.normalizesafe(a.To - a.From);
                    var dir = new Vector3(d.x, dh, d.y);
                    _batch.Add(_toWorld * Matrix4x4.TRS(new Vector3(p.x, h, p.y), Quaternion.LookRotation(dir), new Vector3(0.04f, 0.04f, 0.5f)));
                    if (_batch.Count == 1023) { Graphics.RenderMeshInstanced(rpArrow, _cube, 0, _batch); _batch.Clear(); }
                }
                if (_batch.Count > 0) Graphics.RenderMeshInstanced(rpArrow, _cube, 0, _batch);
            }
            // selected regiments: a marker at the target front and a line to it
            int line = 0;
            foreach (var r in _sim.Regiments)
            {
                if (!r.Selected || r.Alive == 0 || r.Team != _player) continue;
                if (r.Order == RegimentOrder.Move || r.Order == RegimentOrder.Retreat)
                {
                    var end = r.Waypoints.Count > 0 ? r.Waypoints[r.Waypoints.Count - 1] : r.Target;
                    var right = new float2(r.TargetFacing.y, -r.TargetFacing.x);
                    float half = r.Files * UnitStats.For(r.Type).Spacing * 0.5f;
                    var lr = OrderLine(line++);
                    lr.positionCount = 2;
                    lr.SetPosition(0, new Vector3(end.x - right.x * half, 0.25f, end.y - right.y * half));
                    lr.SetPosition(1, new Vector3(end.x + right.x * half, 0.25f, end.y + right.y * half));
                    // the route still to walk
                    var route = OrderLine(line++);
                    route.positionCount = 2 + r.Waypoints.Count;
                    route.SetPosition(0, new Vector3(r.Anchor.x, 0.22f, r.Anchor.y));
                    route.SetPosition(1, new Vector3(r.Target.x, 0.22f, r.Target.y));
                    for (int k = 0; k < r.Waypoints.Count; k++) route.SetPosition(2 + k, new Vector3(r.Waypoints[k].x, 0.22f, r.Waypoints[k].y));
                }
            }
            for (int k = line; k < _orderLines.Count; k++) _orderLines[k].enabled = false;
        }

        private static int First(HashSet<int> set)
        {
            foreach (int i in set) return i;
            return -1;
        }

        private bool AnyDetachmentSelected()
        {
            foreach (var r in _sim.Regiments) if (r.Selected && r.Parent >= 0 && r.Alive > 0) return true;
            return false;
        }

        private LineRenderer OrderLine(int k)
        {
            while (_orderLines.Count <= k) _orderLines.Add(NewLine("Order", new Color(0.95f, 0.8f, 0.25f), 0.25f));
            _orderLines[k].enabled = true;
            return _orderLines[k];
        }

        // ================================================================== GUI

        private static Texture2D Solid(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        private void EnsureStyles()
        {
            if (_box != null) return;
            _bgTex = Solid(new Color(0.12f, 0.09f, 0.06f, 0.85f));
            _blueTex = Solid(new Color(0.16f, 0.27f, 0.55f, 0.92f));
            _redTex = Solid(new Color(0.58f, 0.14f, 0.1f, 0.92f));
            _selTex = Solid(new Color(0.85f, 0.68f, 0.12f, 0.95f));
            _box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, padding = new RectOffset(14, 14, 10, 10) };
            _box.normal.background = _bgTex;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true, wordWrap = true };
            _label.normal.textColor = new Color(0.95f, 0.9f, 0.8f);
            _big = new GUIStyle(_label) { fontSize = 24, fontStyle = FontStyle.Bold };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 15, fontStyle = FontStyle.Bold };
            _banner = new GUIStyle(GUI.skin.box) { fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, padding = new RectOffset(4, 4, 2, 2) };
            _banner.normal.textColor = Color.white;
        }

        private readonly List<Rect> _bannerRects = new List<Rect>();
        private bool _showHelp;

        /// <summary>Every key and click, one to a line (F1 or the panel's button): the panel had no room for them.</summary>
        private const string HelpText = "Sol tık: asker seç · Çift tık / etikete tık: bölüğü seç · Sol sürükle: kutudaki askerler (bölüğün çoğu kutudaysa bölük) · Sağ tık: yürü · Sağ sürükle: cephe çiz · Ctrl + sağ sürükle: rota çiz · Düşmana sağ tık: saldır · Düşman kapısına sağ tık: kapıya yüklen (koçbaşı döver) · Kule seçiliyken düşman suruna sağ tık: yanaş, köprü indir · Piyade seçiliyken kendi kulene sağ tık: kuleye bin (köprü inince sura çıkar) · İçerideyken düşman suruna sağ tık: merdivenden çık · Mancınık seçiliyken düşmana / sura sağ tık: taş at · H dur · B: seçili askerleri ayrı bölük yap / bölüğü ikiye böl · G birleştir · K: seçili askeri komutan yap · C: komutanı seç ve izle · R: özel hamle (okçu: hemen ateş · komutan muhafızı: haykırış · piyade, imleç sokakta: barikat · seçili kendi kapın: kaynar yağ) · T: imleçteki yere toplanma noktası (kaçan bölükler oraya koşar, orada çabuk toparlanır; üstüne yine T: kaldır) · J: son uyarıya git · F2: harita düzenleyici · Kendi kapına tık: kapıyı seç · O: seçili (ya da imleçteki) kapını aç / kapat (10 sn; kapanana dek açık sayılır) · N: barikat / onarım (sağ sürükle barikat, sağ tık onar) · Sığınağa tık: halkı silahlandır · Orta tuş: kamera";

        private void HelpWindow(float sw, float sh)
        {
            if (!_showHelp) return;
            var lines = HelpText.Split(new[] { " · " }, System.StringSplitOptions.None);
            var r = new Rect(sw * 0.5f - 470f, sh * 0.5f - 290f, 940f, 580f);
            Remember(r);
            GUI.Box(r, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(r.x + 16f, r.y + 12f, r.width - 32f, r.height - 24f));
            GUILayout.Label("Tuşlar ve kontroller", _big);
            GUILayout.BeginHorizontal();
            int half = (lines.Length + 1) / 2;
            for (int col = 0; col < 2; col++)
            {
                GUILayout.BeginVertical(GUILayout.Width(440f));
                for (int k = col * half; k < math.min(lines.Length, (col + 1) * half); k++) GUILayout.Label("<size=13>• " + lines[k] + "</size>", _label);
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Kapat [F1]", GUILayout.Width(160f))) _showHelp = false;
            GUILayout.EndArea();
        }

        /// <summary>A regiment's banner moved up, clear of the ones already drawn this frame (with its morale bar).</summary>
        private Rect Unclutter(Rect rect)
        {
            for (int tries = 0; tries < 8; tries++)
            {
                bool moved = false;
                foreach (var o in _bannerRects)
                {
                    var hit = new Rect(o.x - 2f, o.y - 2f, o.width + 4f, o.height + 8f); // (the bar under it)
                    if (!hit.Overlaps(rect)) continue;
                    rect.y = o.y - rect.height - 7f;
                    moved = true;
                }
                if (!moved) break;
            }
            _bannerRects.Add(rect);
            return rect;
        }

        private void Remember(Rect r) => _guiRects.Add(new Rect(r.x * _gui, r.y * _gui, r.width * _gui, r.height * _gui));

        private void OnGUI()
        {
            if (!HordeBridge.IsReady) return;
#if UNITY_EDITOR
            if (DevHideGui) return; // screenshots without the panels
#endif
            GUI.depth = -10;
            EnsureStyles();
            _gui = Mathf.Max(0.75f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(_gui, _gui, 1f));
            float sw = Screen.width / _gui, sh = Screen.height / _gui;

            if (!Active)
            {
                if (CanStart() || (HordeBridge.IsReady && !TrialMode.Active && HordeBridge.MapState.HasCity == 1 &&
                                   HordeBridge.CurrentCity != null && HordeBridge.Game.Phase == GamePhase.Preparation))
                {
                    if (GUI.Button(new Rect(16f, 150f, 190f, 36f), "Savaş denemesi [U]", _button)) Begin();
                    SiegeSetupPanel(); // a single battle or a long siege (WarTrial.SiegeDays)
                }
                return;
            }
            _guiRects.Clear();

            // banners over the regiments (click = select)
            var cam = Camera.main;
            _bannerRects.Clear();
            if (cam != null)
            {
                foreach (var r in _sim.Regiments)
                {
                    if (r.Alive == 0 || Root(r) != r) continue; // a detachment is shown with its regiment
                    if (r.Watch && !r.Selected) continue;        // the town watch along the walls: no banner (there are many)
                    if (!InSight(r)) { GhostBanner(cam, r); continue; } // out of sight: where it was last seen (WarTrial.Fog)
                    var s = cam.WorldToScreenPoint(_worldOff + new Vector3(r.Centroid.x, 3f, r.Centroid.y));
                    if (s.z <= 0f) continue;
                    int outside = 0;
                    foreach (var g in _sim.Attached(r)) outside += g.Alive;
                    float wid = outside > 0 ? 96f : 68f;
                    var rect = new Rect(s.x / _gui - wid * 0.5f, (Screen.height - s.y) / _gui - 12f, wid, 22f);
                    _banner.normal.background = r.Selected ? _selTex : r.Team == 0 ? _blueTex : _redTex;
                    string mark = r.Order == RegimentOrder.Charge ? "»" : r.Order == RegimentOrder.Retreat ? "«" : r.Engaged ? " !" : "";
                    string extra = outside > 0 ? $" (+{outside})" : "";
                    if (r.Routing) { mark = " KAÇIYOR"; rect.width = wid = 112f; rect.x = s.x / _gui - wid * 0.5f; }
                    else if (r.Wavering) { mark = " <color=#ffd84a>SALLANIYOR</color>"; rect.width = wid = 156f; rect.x = s.x / _gui - wid * 0.5f; }
                    if (r.Guard) { extra = " ★" + extra; }
                    rect = Unclutter(rect); // not over another banner (2026-12-06: a crowd's banners piled up)
                    // morale: a bar under the banner, green (steady) through yellow to red (about to break)
                    if (!UnitStats.IsEngine(r.Type))
                    {
                        var old = GUI.color;
                        GUI.color = new Color(0f, 0f, 0f, 0.55f);
                        GUI.DrawTexture(new Rect(rect.x, rect.yMax, wid, 4f), Texture2D.whiteTexture);
                        float m = Mathf.Clamp01(r.Morale);
                        GUI.color = m > 0.5f ? Color.Lerp(Color.yellow, Color.green, (m - 0.5f) * 2f) : Color.Lerp(Color.red, Color.yellow, m * 2f);
                        GUI.DrawTexture(new Rect(rect.x, rect.yMax, wid * m, 4f), Texture2D.whiteTexture);
                        GUI.color = old;
                    }
                    if (GUI.Button(rect, $"{UnitStats.ShortTr(r.Type)} {r.Alive}{extra}{mark}", _banner) && r.Team == _player)
                    {
                        bool add = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
                        if (!add) ClearSelection();
                        if (add && r.Selected) { r.Selected = false; foreach (var g in _sim.Attached(r)) g.Selected = false; }
                        else SelectRegiment(r);
                    }
                    Remember(rect);
                }
            }

            // gates under attack
            if (cam != null)
                foreach (var st in _sim.Structures)
                {
                    if (st.Kind != Fortification.Gate || st.Broken || st.Hp >= st.MaxHp) continue;
                    var s = cam.WorldToScreenPoint(_worldOff + new Vector3(st.Center.x, st.Height + 1f, st.Center.y));
                    if (s.z <= 0f) continue;
                    var rect = new Rect(s.x / _gui - 45f, (Screen.height - s.y) / _gui - 12f, 90f, 22f);
                    _banner.normal.background = _redTex;
                    GUI.Box(rect, $"Kapı %{Mathf.CeilToInt(st.Hp / st.MaxHp * 100f)}", _banner);
                }

            RallyLabel(cam); // (WarTrial.Rally)
            GateBars(cam); // a gate opening / shutting, or the picked one (WarTrial.Tactics)
            CivilianLabels(cam);
            CivilianPanel(sw);
            EditorPanel(sw);

            // left panel
            string dayLine = SiegeDayLine();
            var panel = new Rect(12f, 12f, 380f, dayLine != null ? 330f : 280f);
            Remember(panel);
            GUI.Box(panel, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(panel.x + 14f, panel.y + 10f, panel.width - 28f, panel.height - 20f));
            GUILayout.Label("SAVAŞ DENEMESİ", _big);
            GUILayout.Label($"{(_paused ? "<b>DURAKLADI</b> (Boşluk)" : $"Hız ×{Speeds[_speedIndex]:0}")}   Süre {Mathf.FloorToInt(_sim.Time / 60f)}:{Mathf.FloorToInt(_sim.Time % 60f):00}", _label);
            GUILayout.Label($"<color=#7fa6ff>Mavi: {_sim.Strength[0]}</color> (kayıp {_sim.Losses[0]})    <color=#ff8a7a>Kırmızı: {_sim.Strength[1]}</color> (kayıp {_sim.Losses[1]})", _label);
            if (dayLine != null) GUILayout.Label(dayLine, _label);
            var hold = HoldText();
            if (hold != null) GUILayout.Label(hold, _label);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Sen: <b>{(_player == 0 ? "Mavi" : "Kırmızı")}</b>{SideName(_player)}{(_aiOn ? "" : "   (rakip YZ kapalı)")}", _label);
            if (GUILayout.Button(_sim.Structures.Count > 0 ? (_player == 0 ? "Saldır" : "Savun") : "Taraf değiştir", GUILayout.Width(110f))) SwitchSide();
            GUILayout.EndHorizontal();
            GUILayout.Label(TacticsLine(), _label);
            GUILayout.Space(4f);
            if (GUILayout.Button(_showHelp ? "Tuşları gizle [F1]" : "Tuşlar ve kontroller [F1]")) _showHelp = !_showHelp;
            GUILayout.EndArea();

            // news (a commander fell, a new one named)
            NewsLine(sw); // (WarTrial.Tactics)
            SiegeDaysGui(sw, sh);
            HelpWindow(sw, sh);
            AlertsPanel(sw);

            // the man picked (or the commander being followed): who he is
            int man = _soldierSel.Count == 1 ? First(_soldierSel) : _followCommander ? _sim.Commander[_player] : -1;
            if (_selGate != null) GateCard();
            else if (man >= 0 && man < _sim.Count)
            {
                var card = new Rect(12f, dayLine != null ? 350f : 300f, 300f, 150f);
                Remember(card);
                GUI.Box(card, GUIContent.none, _box);
                GUILayout.BeginArea(new Rect(card.x + 12f, card.y + 8f, card.width - 24f, card.height - 16f));
                var type = (UnitType)_sim.Type[man];
                bool cmd = _sim.Commander[_sim.Team[man]] == man;
                string title = (cmd ? "★ " : "") + Names.Of(man, _sim.Team[man]) + (_sim.IsVeteran(man) ? "  <color=#ffd060>(Gazi)</color>" : "");
                GUILayout.Label($"<b>{title}</b>", _label);
                GUILayout.Label($"{UnitStats.NameTr(type)}{(cmd ? " · komutan" : "")}", _label);
                if (_sim.Alive[man] == 1)
                    GUILayout.Label($"Can {Mathf.CeilToInt(_sim.Hp[man])} / {Mathf.CeilToInt(UnitStats.For(type).Health * Traits.Health(_sim.TraitsOf[man]))}    Öldürdüğü: {_sim.Kills[man]}", _label);
                else
                    GUILayout.Label($"<color=#ff8a7a>Öldü</color>    Öldürdüğü: {_sim.Kills[man]}", _label);
                var names = new List<string>();
                foreach (var t in Traits.All) if (_sim.TraitsOf[man].HasFlag(t)) names.Add(Traits.NameTr(t));
                GUILayout.Label(names.Count > 0 ? string.Join(", ", names) : "<color=#a0a0a0>sıradan biri</color>", _label);
                if (!cmd && _sim.Team[man] == _player) GUILayout.Label("<size=12>K: komutan yap</size>", _label);
                GUILayout.EndArea();
            }

            // bottom bar
            string[] labels = { AbilityLabel(), "Dur [H]", "Böl [B]", "Birleştir [G]", _paused ? "Devam" : "Duraklat", $"Hız ×{Speeds[(_speedIndex + 1) % Speeds.Length]:0}", "Yeniden", "Çık" };
            float bw = 130f, gap = 8f, total = labels.Length * bw + (labels.Length - 1) * gap;
            float bx = sw * 0.5f - total * 0.5f, by = sh - 54f;
            Remember(new Rect(bx, by, total, 42f));
            for (int k = 0; k < labels.Length; k++)
            {
                if (!GUI.Button(new Rect(bx + k * (bw + gap), by, bw, 42f), labels[k], _button)) continue;
                switch (k)
                {
                    case 0: Ability(false); break; // the special move (R; at the cursor's gate / street only by the key)
                    case 1: PrepareOrder(); ForSelected(r => _sim.OrderHold(r)); break;
                    case 2: SplitSelected(); break;
                    case 3: MergeSelected(); break;
                    case 4: _paused = !_paused; break;
                    case 5: _speedIndex = (_speedIndex + 1) % Speeds.Length; break;
                    case 6: Stop(); Begin(); return;
                    case 7: Stop(); return;
                }
            }

            // drag box
            if (_leftDown && Mouse.current != null)
            {
                var a = _leftStartScreen;
                var b = Mouse.current.position.ReadValue();
                if ((a - b).magnitude >= 8f)
                {
                    var r = Rect.MinMaxRect(Mathf.Min(a.x, b.x) / _gui, (Screen.height - Mathf.Max(a.y, b.y)) / _gui,
                        Mathf.Max(a.x, b.x) / _gui, (Screen.height - Mathf.Min(a.y, b.y)) / _gui);
                    GUI.Box(r, GUIContent.none);
                }
            }

            if (_over)
            {
                var rr = new Rect(sw * 0.5f - 230f, sh * 0.5f - 70f, 460f, 175f);
                Remember(rr);
                GUI.Box(rr, GUIContent.none, _box);
                GUILayout.BeginArea(new Rect(rr.x + 16f, rr.y + 12f, rr.width - 32f, rr.height - 24f));
                GUILayout.Label(_winner == _player ? "Zafer!" : _winner < 0 ? "Berabere" : "Yenilgi", _big);
                if (_sim.SiegeDays && _sim.SiegeEnd.Length > 0) GUILayout.Label(_sim.SiegeEnd, _label);
                else if (_sim.Withdrawn[0] || _sim.Withdrawn[1])
                    GUILayout.Label(_sim.Structures.Count > 0 && _sim.Withdrawn[_sim.Structures[0].Team]
                        ? "Şehir teslim oldu: düşman surların içinde, askerinin çoğu düştü ya da kaçtı."
                        : _sim.Withdrawn[1] ? "Kırmızı ordu saldırıdan vazgeçip çekildi." : "Mavi ordu çekildi.", _label);
                GUILayout.Label($"Kayıplar: Mavi {_sim.Losses[0]}, Kırmızı {_sim.Losses[1]}", _label);
                var town = CivilianResult();
                if (town != null) GUILayout.Label(town, _label);
                GUILayout.EndArea();
            }
        }
    }
}
