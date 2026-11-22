using System.Collections.Generic;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// "Yangın denemesi": a self-contained prototype of the "great fires of history" idea, played on the
    /// loaded city in Preparation. A fire starts in one house and jumps from building to building
    /// (wind, distance, what the building is made of, embers carried downwind); the people of the
    /// quarter wake up and run for the edge of the map through the streets, jamming, pushing and being
    /// crushed in narrow places; the player has a few powder kegs to blow up houses and cut a firebreak.
    /// The ECS game is untouched: the horde is cleared while the trial runs and the other views hide.
    /// </summary>
    public class FireTrial : MonoBehaviour
    {
        public static bool Active { get; private set; }

        [Header("Fire")]
        public float spreadPerSecond = 0.4f;     // ignition chance / s from a full fire to a touching house
        public float emberPerSecond = 0.12f;      // chance / s that a big fire throws embers downwind
        public int startCharges = 3;
        public int maxCharges = 5;
        public float chargeEvery = 40f;
        [Header("People")]
        public int people = 2600;
        public float alarmDistance = 16f;         // cells from a burning house: wakes up and runs
        public int cellCapacity = 9;              // people per cell before others queue
        public int crushDensity = 12;             // at or above: people are crushed
        public float timeLimit = 420f;

        private const byte Intact = 0, Burning = 1, Burnt = 2, Demolished = 3;
        private const byte Calm = 0, Fleeing = 1, Escaped = 2, DeadFire = 3, DeadCrush = 4;

        // ---- city
        private CityMap _city;
        private Vector2Int _wmin;
        private int _w;                      // window size (cells), world = window cell coordinates
        private readonly List<int> _ids = new List<int>();   // buildings in the window
        private byte[] _state;               // per building id
        private float[] _t, _dur, _flam;
        private Vector2[] _center;           // window coordinates
        private List<(int other, float d)>[] _near;
        private List<int>[] _cells;          // window cell indices of each building
        private bool[] _walk;                // window cells people can stand on
        private int[] _fireDist, _escape, _density;
        private readonly Queue<int> _queue = new Queue<int>();

        // ---- people
        private Vector2[] _pos, _vel;
        private float[] _speed, _burn, _crush, _wander, _wake;
        private byte[] _pState;
        private uint[] _seed;

        // ---- run
        private float _time, _fieldTimer, _fireTimer, _hiddenTimer, _chargeTimer;
        private int _charges, _burning, _burnt, _demolished, _escaped, _deadFire, _deadCrush;
        private bool _paused, _over, _hiddenDirty;
        private int _speedIndex;
        private static readonly float[] Speeds = { 1f, 2f, 4f };
        private float _windAngle, _windBase, _windStrength;
        private Vector2 _wind;
        private System.Random _rng;

        // ---- visuals
        private GameObject _root;
        private readonly Dictionary<int, Renderer> _flames = new Dictionary<int, Renderer>();
        private Material _flameMat, _charMat, _rubbleMat;
        private MaterialPropertyBlock _mpb;
        private ParticleSystem _fire, _smoke;
        private CollapseEffects _collapse;
        private Mesh _dot;
        private Material _calmMat, _fleeMat, _deadMat;
        private readonly List<Matrix4x4> _batch = new List<Matrix4x4>(1023);
        private Texture2D _glow;
        private byte[] _glowBytes;
        private Light _sun;
        private Color _sunColor, _ambSky, _ambEq, _ambGround;
        private float _sunIntensity;
        private float _gui = 1f;
        private readonly List<Rect> _guiRects = new List<Rect>();
        private GUIStyle _box, _label, _big, _button;

        // ================================================================== lifecycle

        private void Update()
        {
            if (!Active)
            {
                if (_root != null) Stop();
                var kb = Keyboard.current;
                if (kb != null && kb.yKey.wasPressedThisFrame && !StrategyCameraController.HotkeysBlocked() && HordeBridge.IsReady && !TrialMode.Active &&
                    HordeBridge.MapState.HasCity == 1 && HordeBridge.CurrentCity != null && HordeBridge.Game.Phase == GamePhase.Preparation)
                    Begin();
                return;
            }
            if (!HordeBridge.IsReady || HordeBridge.CurrentCity != _city || HordeBridge.Game.Phase != GamePhase.Preparation)
            {
                Stop();
                return;
            }
            HandleInput();
            if (!_paused && !_over)
            {
                float dt = Mathf.Min(Time.deltaTime, 0.1f) * Speeds[_speedIndex];
                while (dt > 0f)
                {
                    float step = Mathf.Min(dt, 0.05f);
                    Simulate(step);
                    dt -= step;
                }
            }
            DrawPeople();
            UpdateFlames();
            if (_hiddenDirty && (_hiddenTimer -= Time.deltaTime) <= 0f)
            {
                CityView.HiddenVersion++;
                _hiddenDirty = false;
                _hiddenTimer = 1f;
            }
        }

        public void Begin()
        {
            _city = HordeBridge.CurrentCity;
            var map = HordeBridge.MapState;
            if (_city == null || map.HasCity == 0) return;
            _wmin = new Vector2Int(map.WindowMin.x, map.WindowMin.y);
            _w = map.WindowSize;
            Active = true;
            HordeBridge.ClearHorde();
            CityView.Hidden.Clear();
            CityView.HiddenVersion++;
            _rng = new System.Random(System.Environment.TickCount);
            BuildCity();
            BuildPeople();
            CreateVisuals();
            Night(true);

            _time = 0f; _fieldTimer = 0f; _fireTimer = 0f; _chargeTimer = chargeEvery;
            _charges = startCharges;
            _burning = _burnt = _demolished = _escaped = _deadFire = _deadCrush = 0;
            _paused = false; _over = false; _speedIndex = 0;
            _windBase = (float)_rng.NextDouble() * Mathf.PI * 2f;
            UpdateWind();
            Ignite(PickStart());
            UpdateFields();
        }

        /// <summary>Runs the simulation forward (tests and previews).</summary>
        public void Advance(float seconds)
        {
            while (Active && !_over && seconds > 0f)
            {
                float step = Mathf.Min(seconds, 0.05f);
                Simulate(step);
                seconds -= step;
            }
            if (_hiddenDirty) { CityView.HiddenVersion++; _hiddenDirty = false; }
        }

        public string Report() =>
            $"t={_time:0} burning={_burning} burnt={_burnt} demolished={_demolished} escaped={_escaped} deadFire={_deadFire} deadCrush={_deadCrush} over={_over}";

        private void Stop()
        {
            Active = false;
            if (_root != null) Destroy(_root);
            _root = null;
            _flames.Clear();
            foreach (var m in new[] { _flameMat, _charMat, _rubbleMat, _calmMat, _fleeMat, _deadMat })
                if (m != null) Destroy(m);
            if (_glow != null) Destroy(_glow);
            _glow = null;
            CityView.Hidden.Clear();
            CityView.HiddenVersion++;
            Night(false);
            if (HordeBridge.IsReady && HordeBridge.Game.Phase == GamePhase.Preparation)
                HordeBridge.Send(GameCommandType.ResetSpawnPoint); // the horde comes back
        }

        private void OnDestroy()
        {
            if (Active) Stop();
        }

        // ================================================================== city model

        private void BuildCity()
        {
            int nb = _city.Buildings.Count;
            _state = new byte[nb];
            _t = new float[nb];
            _dur = new float[nb];
            _flam = new float[nb];
            _center = new Vector2[nb];
            _near = new List<(int, float)>[nb];
            _cells = new List<int>[nb];
            _ids.Clear();
            int n = _w * _w;
            _walk = new bool[n];
            _fireDist = new int[n];
            _escape = new int[n];
            _density = new int[n];

            for (int z = 0; z < _w; z++)
            for (int x = 0; x < _w; x++)
            {
                int fx = x + _wmin.x, fz = z + _wmin.y;
                if (!_city.InBounds(fx, fz)) continue;
                int fi = fz * _city.Size + fx;
                var type = (CellType)_city.Cells[fi];
                _walk[z * _w + x] = CellTypes.IsWalkable(type);
                if (type != CellType.Building || _city.BuildingByCell == null) continue;
                int b = _city.BuildingByCell[fi];
                if (b < 0 || b >= nb) continue;
                if (_cells[b] == null)
                {
                    _cells[b] = new List<int>();
                    _ids.Add(b);
                }
                _cells[b].Add(z * _w + x);
            }

            foreach (int b in _ids)
            {
                var info = _city.Buildings[b];
                var sum = Vector2.zero;
                foreach (int c in _cells[b]) sum += new Vector2(c % _w + 0.5f, c / _w + 0.5f);
                _center[b] = sum / _cells[b].Count;
                // 17th-century city: almost everything is timber, stone churches burn slowly
                _flam[b] = info.Kind switch
                {
                    BuildingKind.Religious => 0.35f,
                    BuildingKind.Hospital => 0.6f,
                    BuildingKind.School => 0.7f,
                    BuildingKind.Industrial => 1.35f,
                    BuildingKind.Other => 0.9f,
                    _ => 1f
                };
                _dur[b] = Mathf.Clamp(28f + 3f * Mathf.Sqrt(_cells[b].Count) + info.Levels * 3f, 25f, 90f);
            }

            // neighbours: other buildings within 3 cells of any of its cells (closest distance kept)
            var best = new Dictionary<int, float>();
            foreach (int b in _ids)
            {
                best.Clear();
                foreach (int c in _cells[b])
                {
                    int cx = c % _w, cz = c / _w;
                    for (int dz = -3; dz <= 3; dz++)
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        int x = cx + dx, z = cz + dz;
                        if (x < 0 || z < 0 || x >= _w || z >= _w) continue;
                        int fi = (z + _wmin.y) * _city.Size + x + _wmin.x;
                        int o = _city.BuildingByCell[fi];
                        if (o < 0 || o == b || o >= _cells.Length || _cells[o] == null) continue;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (!best.TryGetValue(o, out float old) || d < old) best[o] = d;
                    }
                }
                _near[b] = new List<(int, float)>(best.Count);
                foreach (var kv in best) _near[b].Add((kv.Key, kv.Value));
            }
        }

        /// <summary>An ordinary house a quarter of the window upwind of the centre, with many neighbours.</summary>
        private int PickStart()
        {
            var aim = new Vector2(_w * 0.5f, _w * 0.5f) - _wind * (_w * 0.22f);
            int pick = -1;
            float bestScore = float.MaxValue;
            foreach (int b in _ids)
            {
                if (_city.Buildings[b].Kind != BuildingKind.Residential && _city.Buildings[b].Kind != BuildingKind.Other) continue;
                if (_near[b].Count < 4) continue;
                float s = (_center[b] - aim).sqrMagnitude - _near[b].Count * 4f;
                if (s < bestScore) { bestScore = s; pick = b; }
            }
            return pick >= 0 ? pick : (_ids.Count > 0 ? _ids[_ids.Count / 2] : -1);
        }

        // ================================================================== people

        private void BuildPeople()
        {
            _pos = new Vector2[people];
            _vel = new Vector2[people];
            _speed = new float[people];
            _burn = new float[people];
            _crush = new float[people];
            _wander = new float[people];
            _wake = new float[people];
            _pState = new byte[people];
            _seed = new uint[people];
            var spots = new List<int>();
            for (int i = 0; i < _walk.Length; i++) if (_walk[i]) spots.Add(i);
            for (int p = 0; p < people; p++)
            {
                int cell = -1;
                // most people are at home: on the street in front of a random house
                if (_ids.Count > 0 && _rng.NextDouble() < 0.8)
                {
                    var r = _city.Buildings[_ids[_rng.Next(_ids.Count)]].NearestRoadCell;
                    int x = r.x - _wmin.x + _rng.Next(-1, 2), z = r.y - _wmin.y + _rng.Next(-1, 2);
                    if (r.x >= 0 && x >= 0 && z >= 0 && x < _w && z < _w && _walk[z * _w + x]) cell = z * _w + x;
                }
                if (cell < 0 && spots.Count > 0) cell = spots[_rng.Next(spots.Count)];
                if (cell < 0) cell = 0;
                _pos[p] = new Vector2(cell % _w + (float)_rng.NextDouble(), cell / _w + (float)_rng.NextDouble());
                _speed[p] = 1.0f + (float)_rng.NextDouble() * 0.7f; // cells (2.5 m) per second, carrying their things
                _seed[p] = (uint)_rng.Next() | 1u;
                _wander[p] = (float)_rng.NextDouble() * Mathf.PI * 2f;
                _wake[p] = -1f;
            }
        }

        // ================================================================== simulation

        private void Simulate(float dt)
        {
            _time += dt;
            UpdateWind();
            if ((_fieldTimer -= dt) <= 0f)
            {
                UpdateFields();
                _fieldTimer = 0.5f;
            }
            if ((_chargeTimer -= dt) <= 0f)
            {
                _chargeTimer = chargeEvery;
                if (_charges < maxCharges) _charges++;
            }
            if ((_fireTimer -= dt) <= 0f)
            {
                SimulateFire(0.2f);
                _fireTimer += 0.2f;
            }
            SimulatePeople(dt);

            bool anyFleeing = false;
            for (int p = 0; p < people && !anyFleeing; p++) anyFleeing = _pState[p] == Fleeing;
            if ((_burning == 0 && !anyFleeing) || _time >= timeLimit) _over = true;
        }

        private void UpdateWind()
        {
            _windAngle = _windBase + (Mathf.PerlinNoise(_time * 0.012f, 3.1f) - 0.5f) * 1.8f;
            _windStrength = 0.45f + 0.55f * Mathf.PerlinNoise(7.7f, _time * 0.03f);
            _wind = new Vector2(Mathf.Cos(_windAngle), Mathf.Sin(_windAngle));
        }

        private float Intensity(int b) => Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(_t[b] / _dur[b])), 0.6f);

        private void SimulateFire(float dt)
        {
            int count = _ids.Count;
            for (int k = 0; k < count; k++)
            {
                int b = _ids[k];
                if (_state[b] != Burning) continue;
                _t[b] += dt;
                if (_t[b] >= _dur[b])
                {
                    BurnOut(b);
                    continue;
                }
                float heat = Intensity(b);
                foreach (var (o, d) in _near[b])
                {
                    if (_state[o] != Intact) continue;
                    float falloff = d <= 1.5f ? 1f : d <= 2.5f ? 0.5f : 0.18f;
                    var dir = (_center[o] - _center[b]).normalized;
                    float c = Vector2.Dot(dir, _wind);
                    float windF = Mathf.Max(0.15f, 1f + 1.6f * _windStrength * Mathf.Max(0f, c) - 0.7f * _windStrength * Mathf.Max(0f, -c));
                    float p = spreadPerSecond * heat * _flam[o] * falloff * windF * dt;
                    if (_rng.NextDouble() < p) Ignite(o);
                }
                // embers: a big fire throws sparks over the street, downwind
                if (heat > 0.6f && _rng.NextDouble() < emberPerSecond * _windStrength * dt)
                {
                    var perp = new Vector2(-_wind.y, _wind.x);
                    var at = _center[b] + _wind * (5f + (float)_rng.NextDouble() * 9f) + perp * ((float)_rng.NextDouble() * 6f - 3f);
                    int o = BuildingAtWindow(at);
                    if (o >= 0 && _state[o] == Intact && _rng.NextDouble() < _flam[o] * 0.6f) Ignite(o);
                }
            }
        }

        private void Ignite(int b)
        {
            if (b < 0 || _state[b] != Intact) return;
            _state[b] = Burning;
            _t[b] = 0f;
            _burning++;
            CreateFlame(b);
        }

        private void BurnOut(int b)
        {
            _state[b] = Burnt;
            _burning--;
            _burnt++;
            if (_flames.TryGetValue(b, out var r))
            {
                Destroy(r.gameObject);
                _flames.Remove(b);
            }
            Hide(b);
            CreateRuin(b, _charMat, 0.3f);
            foreach (int c in _cells[b]) _walk[c] = true; // the ashes can be crossed
        }

        private void Demolish(int b)
        {
            if (b < 0 || _cells == null || b >= _cells.Length || _cells[b] == null || _state[b] != Intact || _charges <= 0) return;
            _charges--;
            _state[b] = Demolished;
            _demolished++;
            Hide(b);
            CreateRuin(b, _rubbleMat, 0.35f);
            foreach (int c in _cells[b]) _walk[c] = true;
            var info = _city.Buildings[b];
            var at = new Vector3(_center[b].x, 0f, _center[b].y);
            if (_collapse != null)
            {
                _collapse.Blast(at, 4f);
                _collapse.Collapse(at, new Vector2(info.Bounds.width, info.Bounds.height), new Color(0.6f, 0.5f, 0.4f), 1f);
            }
            StrategyCameraController.Shake(0.35f);
            _fieldTimer = 0f;
        }

        private void Hide(int b)
        {
            CityView.Hidden.Add(b);
            _hiddenDirty = true;
        }

        private int BuildingAtWindow(Vector2 p)
        {
            int x = Mathf.FloorToInt(p.x), z = Mathf.FloorToInt(p.y);
            if (x < 0 || z < 0 || x >= _w || z >= _w) return -1;
            int b = _city.BuildingByCell[(z + _wmin.y) * _city.Size + x + _wmin.x];
            return b >= 0 && b < _cells.Length && _cells[b] != null ? b : -1;
        }

        /// <summary>Distance (cells) to the nearest burning house, and the way out avoiding the fire.</summary>
        private void UpdateFields()
        {
            int n = _w * _w;
            for (int i = 0; i < n; i++) _fireDist[i] = int.MaxValue;
            _queue.Clear();
            foreach (int b in _ids)
                if (_state[b] == Burning)
                    foreach (int c in _cells[b]) { _fireDist[c] = 0; _queue.Enqueue(c); }
            while (_queue.Count > 0)
            {
                int c = _queue.Dequeue();
                int d = _fireDist[c];
                if (d >= 40) continue;
                int x = c % _w, z = c / _w;
                Relax(x + 1, z, d); Relax(x - 1, z, d); Relax(x, z + 1, d); Relax(x, z - 1, d);
            }

            UpdateGlow();
            for (int i = 0; i < n; i++) _escape[i] = int.MaxValue;
            for (int i = 0; i < _w; i++)
            {
                Seed(i, 0); Seed(i, _w - 1); Seed(0, i); Seed(_w - 1, i);
            }
            while (_queue.Count > 0)
            {
                int c = _queue.Dequeue();
                int d = _escape[c];
                int x = c % _w, z = c / _w;
                Spread(x + 1, z, d); Spread(x - 1, z, d); Spread(x, z + 1, d); Spread(x, z - 1, d);
            }
        }

        private void Relax(int x, int z, int d)
        {
            if (x < 0 || z < 0 || x >= _w || z >= _w) return;
            int i = z * _w + x;
            if (_fireDist[i] <= d + 1) return;
            _fireDist[i] = d + 1;
            _queue.Enqueue(i);
        }

        private bool Open(int i) => _walk[i] && _fireDist[i] > 1;

        private void Seed(int x, int z)
        {
            int i = z * _w + x;
            if (!Open(i) || _escape[i] == 0) return;
            _escape[i] = 0;
            _queue.Enqueue(i);
        }

        private void Spread(int x, int z, int d)
        {
            if (x < 0 || z < 0 || x >= _w || z >= _w) return;
            int i = z * _w + x;
            if (!Open(i) || _escape[i] <= d + 1) return;
            _escape[i] = d + 1;
            _queue.Enqueue(i);
        }

        private void SimulatePeople(float dt)
        {
            System.Array.Clear(_density, 0, _density.Length);
            for (int p = 0; p < people; p++)
                if (_pState[p] <= Fleeing) _density[Cell(_pos[p])]++;

            float ease = Mathf.Min(1f, dt * 6f);
            for (int p = 0; p < people; p++)
            {
                byte st = _pState[p];
                if (st > Fleeing) continue;
                var pos = _pos[p];
                int cell = Cell(pos);
                int cx = cell % _w, cz = cell / _w;
                int fire = _fireDist[cell];

                // asleep: a fire close by wakes them (after a moment to grab their things); later the church
                // bells wake the whole quarter
                if (st == Calm)
                {
                    if (fire < alarmDistance && _wake[p] < 0f) _wake[p] = _time + 3f + (_seed[p] % 13u);
                    if ((_wake[p] >= 0f && _time >= _wake[p]) || _time > 150f + (_seed[p] % 120u)) st = _pState[p] = Fleeing;
                }

                Vector2 dir;
                float speed;
                if (st == Calm)
                {
                    // asleep / pottering about: a slow random walk
                    _wander[p] += ((_seed[p] = _seed[p] * 1664525u + 1013904223u) >> 16) / 65536f * 0.6f - 0.3f;
                    dir = new Vector2(Mathf.Cos(_wander[p]), Mathf.Sin(_wander[p]));
                    speed = 0.35f;
                }
                else
                {
                    dir = Vector2.zero;
                    int e = _escape[cell];
                    if (e == 0)
                    {
                        _pState[p] = Escaped;
                        _escaped++;
                        continue;
                    }
                    if (e != int.MaxValue)
                    {
                        int bestE = e, next = -1;
                        for (int dz = -1; dz <= 1; dz++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dz == 0) continue;
                            int x = cx + dx, z = cz + dz;
                            if (x < 0 || z < 0 || x >= _w || z >= _w) continue;
                            if (dx != 0 && dz != 0 && (!_walk[cz * _w + x] || !_walk[z * _w + cx])) continue;
                            int j = z * _w + x;
                            if (_escape[j] < bestE) { bestE = _escape[j]; next = j; }
                        }
                        if (next >= 0) dir = (new Vector2(next % _w + 0.5f, next / _w + 0.5f) - pos).normalized;
                    }
                    else if (fire != int.MaxValue)
                    {
                        // trapped: just away from the fire
                        dir = new Vector2(FireAt(cx - 1, cz) - FireAt(cx + 1, cz), FireAt(cx, cz - 1) - FireAt(cx, cz + 1)) * -1f;
                        dir = dir.sqrMagnitude > 0f ? dir.normalized : Vector2.zero;
                    }
                    int own = _density[cell];
                    speed = _speed[p] * Mathf.Clamp(1f - (own - 4) / 10f, 0.25f, 1f);
                    // pushing: away from fuller neighbour cells, a nudge to a random side in a packed one
                    var push = new Vector2(Dens(cx - 1, cz) - Dens(cx + 1, cz), Dens(cx, cz - 1) - Dens(cx, cz + 1)) * 0.06f;
                    if (own > 4)
                    {
                        float a = (_seed[p] & 0xFFFF) / 65535f * Mathf.PI * 2f;
                        push += new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.25f;
                    }
                    dir += Vector2.ClampMagnitude(push, 0.7f);
                }

                _vel[p] += (dir * speed - _vel[p]) * ease;
                var np = pos + _vel[p] * dt;
                if (!CanStand(np, cell))
                {
                    var xOnly = new Vector2(np.x, pos.y);
                    var zOnly = new Vector2(pos.x, np.y);
                    if (CanStand(xOnly, cell)) np = xOnly;
                    else if (CanStand(zOnly, cell)) np = zOnly;
                    else { np = pos; _vel[p] *= 0.3f; if (st == Calm) _wander[p] += Mathf.PI * 0.5f; }
                }
                _pos[p] = np;

                // dangers: next to a burning house, or crushed in a packed street
                int nc = Cell(np);
                if (_fireDist[nc] <= 1) _burn[p] += dt;
                else _burn[p] = Mathf.Max(0f, _burn[p] - dt * 0.5f);
                int dens = _density[nc];
                if (dens >= crushDensity) _crush[p] += dt * (dens - crushDensity + 1) * 0.35f;
                else _crush[p] = Mathf.Max(0f, _crush[p] - dt);
                if (_burn[p] > 2.5f) { _pState[p] = DeadFire; _deadFire++; }
                else if (_crush[p] > 3f) { _pState[p] = DeadCrush; _deadCrush++; }
            }
        }

        private int Cell(Vector2 p)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(p.x), 0, _w - 1), z = Mathf.Clamp(Mathf.FloorToInt(p.y), 0, _w - 1);
            return z * _w + x;
        }

        private int Dens(int x, int z) => x < 0 || z < 0 || x >= _w || z >= _w || !_walk[z * _w + x] ? cellCapacity : _density[z * _w + x];

        private int FireAt(int x, int z)
        {
            if (x < 0 || z < 0 || x >= _w || z >= _w) return 40;
            return Mathf.Min(_fireDist[z * _w + x], 40);
        }

        /// <summary>Walkable, and a packed cell (above capacity) only takes people from a fuller one.</summary>
        private bool CanStand(Vector2 p, int from)
        {
            if (p.x < 0f || p.y < 0f || p.x >= _w || p.y >= _w) return false;
            int i = Cell(p);
            if (!_walk[i]) return false;
            if (i == from) return true;
            return _density[i] < cellCapacity || _density[i] < _density[from];
        }

        // ================================================================== input

        private void HandleInput()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame) _paused = !_paused;
                if (kb.escapeKey.wasPressedThisFrame) { Stop(); return; }
            }
            var mouse = Mouse.current;
            if (mouse == null || !mouse.leftButton.wasPressedThisFrame || _over) return;
            var mp = mouse.position.ReadValue();
            var guiPoint = new Vector2(mp.x, Screen.height - mp.y);
            foreach (var r in _guiRects) if (r.Contains(guiPoint)) return;
            if (BuildingInspector.Pick(Camera.main, mp, out int b)) Demolish(b);
        }

        // ================================================================== visuals

        private void CreateVisuals()
        {
            _root = new GameObject("FireTrial");
            _root.transform.position = Vector3.zero;
            _mpb = new MaterialPropertyBlock();
            _flameMat = MaterialFactory.Instance(MaterialFactory.Unlit(new Color(1f, 0.5f, 0.1f)));
            _charMat = MaterialFactory.Instance(MaterialFactory.Lit(new Color(0.2f, 0.16f, 0.13f)));
            _rubbleMat = MaterialFactory.Instance(MaterialFactory.Lit(new Color(0.62f, 0.54f, 0.44f)));
            _collapse = FindAnyObjectByType<CollapseEffects>();

            _fire = CreateParticles("Flames", additive: true, max: 8000);
            _smoke = CreateParticles("Smoke", additive: false, max: 6000);

            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _dot = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
            _calmMat = Instanced(new Color(0.92f, 0.88f, 0.76f));   // asleep / at home: pale dots
            _fleeMat = Instanced(new Color(1f, 0.74f, 0.25f));     // running: lantern yellow
            _deadMat = Instanced(new Color(0.35f, 0.04f, 0.03f));

            // firelight on the night streets (read by the ground and building shaders)
            _glow = new Texture2D(_w, _w, TextureFormat.R8, false, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _glowBytes = new byte[_w * _w];
            Shader.SetGlobalTexture("_HordeFireTex", _glow);
            Shader.SetGlobalVector("_HordeFireParams", new Vector4(1f / _w, 0f, 0f, 0f));
        }

        private void UpdateGlow()
        {
            if (_glow == null) return;
            for (int i = 0; i < _glowBytes.Length; i++)
            {
                int d = _fireDist[i];
                float h = d == 0 ? 1f : d < 16 ? Mathf.Exp(-d / 3.2f) : 0f;
                _glowBytes[i] = (byte)(h * 255f);
            }
            _glow.SetPixelData(_glowBytes, 0);
            _glow.Apply(false);
        }

        private static Material Instanced(Color c)
        {
            var m = MaterialFactory.Instance(MaterialFactory.Unlit(c));
            m.enableInstancing = true;
            return m;
        }

        private ParticleSystem CreateParticles(string name, bool additive, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = additive
                ? new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.2f))
                : new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.5f, 1f, 2.2f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            if (additive)
                g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.9f, 0.5f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.08f), 0.5f), new GradientColorKey(new Color(0.6f, 0.1f, 0.02f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
            else
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.8f, 0.15f), new GradientAlphaKey(0.4f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            var baseMat = Resources.Load<Material>("FxDust");
            var mat = baseMat != null ? new Material(baseMat) : MaterialFactory.Instance(MaterialFactory.Transparent(Color.white));
            if (additive)
            {
                MaterialFactory.MakeTransparent(mat, true);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha); // fade with alpha
            }
            var dot = CollapseEffects.SoftDot();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", dot);
            mat.mainTexture = dot;
            r.sharedMaterial = mat;
            ps.Play();
            return ps;
        }

        private Mesh PrismMesh(int b, float height, float grow)
        {
            var info = _city.Buildings[b];
            List<Vector2[]> rings = info.Shape;
            if (rings == null || rings.Count == 0)
            {
                var bd = info.Bounds;
                rings = new List<Vector2[]> { new[] { new Vector2(bd.xMin, bd.yMin), new Vector2(bd.xMax, bd.yMin), new Vector2(bd.xMax, bd.yMax), new Vector2(bd.xMin, bd.yMax) } };
            }
            var c = _center[b] + new Vector2(_wmin.x, _wmin.y); // full-map coordinates
            var scaled = new List<Vector2[]>(rings.Count);
            foreach (var ring in rings)
            {
                var s = new Vector2[ring.Length];
                for (int i = 0; i < ring.Length; i++) s[i] = c + (ring[i] - c) * grow - new Vector2(_wmin.x, _wmin.y);
                scaled.Add(s);
            }
            var v = new List<Vector3>();
            var nrm = new List<Vector3>();
            var idx = new List<int>();
            if (!PolygonMesh.AddPrism(v, nrm, idx, scaled, height, Vector2.zero)) return null;
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(v);
            mesh.SetNormals(nrm);
            mesh.SetTriangles(idx, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private float Height(int b) => CityView.HeightCells(_city.Buildings[b], _city.MetersPerCell);

        private void CreateFlame(int b)
        {
            var mesh = PrismMesh(b, Height(b) + 0.06f, 1.03f);
            if (mesh == null) return;
            var go = new GameObject("Burning");
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _flameMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            _flames[b] = r;
        }

        private void CreateRuin(int b, Material mat, float heightShare)
        {
            var mesh = PrismMesh(b, Mathf.Max(0.25f, Height(b) * heightShare), 1f);
            if (mesh == null) return;
            var go = new GameObject("Ruin");
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private void UpdateFlames()
        {
            if (_root == null) return;
            float t = Time.time;
            float dt = _paused || _over ? 0f : Time.deltaTime * Speeds[_speedIndex];
            var wind3 = new Vector3(_wind.x, 0f, _wind.y) * _windStrength;
            foreach (var kv in _flames)
            {
                int b = kv.Key;
                float heat = Intensity(b);
                float flicker = 0.75f + 0.25f * Mathf.PerlinNoise(t * 6f, b * 0.37f);
                var col = Color.Lerp(new Color(0.35f, 0.05f, 0.02f), new Color(1f, 0.55f, 0.12f), heat * flicker);
                _mpb.SetColor("_BaseColor", col);
                kv.Value.SetPropertyBlock(_mpb);
                if (dt <= 0f) continue;

                var bd = _city.Buildings[b].Bounds;
                float area = Mathf.Max(1f, _cells[b].Count);
                float h = Height(b);
                int flames = Poisson(heat * Mathf.Sqrt(area) * 9f * dt);
                for (int k = 0; k < flames; k++)
                {
                    var at = new Vector3(bd.xMin - _wmin.x + Random.value * bd.width, h + Random.value * 0.5f, bd.yMin - _wmin.y + Random.value * bd.height);
                    _fire.Emit(new ParticleSystem.EmitParams
                    {
                        position = at,
                        velocity = Vector3.up * Random.Range(2f, 4.5f) + wind3 * 1.5f,
                        startSize = Random.Range(1.2f, 2.8f) * (0.6f + heat),
                        startLifetime = Random.Range(0.5f, 1.1f),
                        startColor = Color.white
                    }, 1);
                }
                int puffs = Poisson(heat * Mathf.Sqrt(area) * 2.2f * dt);
                for (int k = 0; k < puffs; k++)
                {
                    var at = new Vector3(bd.xMin - _wmin.x + Random.value * bd.width, h + 1f, bd.yMin - _wmin.y + Random.value * bd.height);
                    float g = Random.Range(0.1f, 0.22f);
                    _smoke.Emit(new ParticleSystem.EmitParams
                    {
                        position = at,
                        velocity = Vector3.up * Random.Range(1.2f, 2.4f) + wind3 * 3.5f,
                        startSize = Random.Range(4f, 8f),
                        startLifetime = Random.Range(4f, 7f),
                        startColor = new Color(g, g * 0.95f, g * 0.9f, 0.75f)
                    }, 1);
                }
            }
        }

        private static int Poisson(float mean)
        {
            int n = (int)mean;
            if (Random.value < mean - n) n++;
            return n;
        }

        private void DrawPeople()
        {
            if (_dot == null || _pos == null) return;
            Draw(Calm, _calmMat, 0.5f, 0.3f);
            Draw(Fleeing, _fleeMat, 0.55f, 0.32f);
            Draw(DeadFire, _deadMat, 0.45f, 0.06f);
            Draw(DeadCrush, _deadMat, 0.45f, 0.06f);
        }

        private void Draw(byte which, Material mat, float size, float y)
        {
            var rp = new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            var s = new Vector3(size, size * 0.6f, size);
            _batch.Clear();
            for (int p = 0; p < people; p++)
            {
                if (_pState[p] != which) continue;
                _batch.Add(Matrix4x4.TRS(new Vector3(_pos[p].x, y, _pos[p].y), Quaternion.identity, s));
                if (_batch.Count == 1023)
                {
                    Graphics.RenderMeshInstanced(rp, _dot, 0, _batch);
                    _batch.Clear();
                }
            }
            if (_batch.Count > 0) Graphics.RenderMeshInstanced(rp, _dot, 0, _batch);
        }

        /// <summary>The fire of 1666 broke out at one in the morning: a dark blue night lit by the flames.</summary>
        private void Night(bool on)
        {
            if (on)
            {
                _sun = RenderSettings.sun;
                if (_sun == null)
                    foreach (var l in FindObjectsByType<Light>())
                        if (l.type == LightType.Directional) { _sun = l; break; }
                if (_sun != null)
                {
                    _sunColor = _sun.color;
                    _sunIntensity = _sun.intensity;
                    _sun.color = new Color(0.55f, 0.62f, 0.95f);
                    _sun.intensity = 0.35f;
                }
                _ambSky = RenderSettings.ambientSkyColor;
                _ambEq = RenderSettings.ambientEquatorColor;
                _ambGround = RenderSettings.ambientGroundColor;
                RenderSettings.ambientSkyColor = new Color(0.22f, 0.26f, 0.42f);
                RenderSettings.ambientEquatorColor = new Color(0.18f, 0.19f, 0.27f);
                RenderSettings.ambientGroundColor = new Color(0.1f, 0.09f, 0.1f);
                Shader.SetGlobalFloat("_HordeNight", 1f);
            }
            else
            {
                Shader.SetGlobalFloat("_HordeNight", 0f);
                if (_sun == null) return;
                _sun.color = _sunColor;
                _sun.intensity = _sunIntensity;
                RenderSettings.ambientSkyColor = _ambSky;
                RenderSettings.ambientEquatorColor = _ambEq;
                RenderSettings.ambientGroundColor = _ambGround;
                _sun = null;
            }
        }

        // ================================================================== GUI

        private void EnsureStyles()
        {
            if (_box != null) return;
            _box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, padding = new RectOffset(14, 14, 10, 10) };
            var bg = new Texture2D(1, 1);
            bg.SetPixel(0, 0, new Color(0.1f, 0.07f, 0.05f, 0.82f));
            bg.Apply();
            _box.normal.background = bg;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true, wordWrap = true };
            _label.normal.textColor = new Color(0.95f, 0.9f, 0.8f);
            _big = new GUIStyle(_label) { fontSize = 24, fontStyle = FontStyle.Bold };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold };
        }

        private void OnGUI()
        {
            if (!HordeBridge.IsReady) return;
            GUI.depth = -10; // above the HUD
            EnsureStyles();
            _gui = Mathf.Max(0.75f, Screen.height / 1080f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(_gui, _gui, 1f));
            _guiRects.Clear();
            float sw = Screen.width / _gui;

            if (!Active)
            {
                var map = HordeBridge.MapState;
                if (map.HasCity == 1 && HordeBridge.CurrentCity != null && HordeBridge.Game.Phase == GamePhase.Preparation && !TrialMode.Active)
                {
                    // under the HUD's "Harita değiştir" button (top left)
                    var r = new Rect(16f, 108f, 190f, 36f);
                    if (GUI.Button(r, "Yangın denemesi [Y]", _button)) Begin();
                }
                return;
            }

            // ---- left panel: the fire and the people
            int alive = 0, fleeing = 0;
            for (int p = 0; p < people; p++)
            {
                if (_pState[p] <= Fleeing) alive++;
                if (_pState[p] == Fleeing) fleeing++;
            }
            int total = Mathf.Max(1, _ids.Count);
            var panel = new Rect(12f, 12f, 330f, 300f);
            Remember(panel);
            GUI.Box(panel, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(panel.x + 14f, panel.y + 10f, panel.width - 28f, panel.height - 20f));
            GUILayout.Label("BÜYÜK YANGIN", _big);
            GUILayout.Label($"Saat: {FormatTime(_time)}   {(_paused ? "<b>DURAKLADI</b>" : $"Hız ×{Speeds[_speedIndex]:0}")}", _label);
            GUILayout.Space(6f);
            GUILayout.Label($"<color=#ff9a40>Yanan: {_burning}</color>   Yandı: {_burnt}   Yıkıldı: {_demolished}", _label);
            GUILayout.Label($"Ayakta kalan: {total - _burnt - _demolished}/{total} bina", _label);
            GUILayout.Space(6f);
            GUILayout.Label($"Kurtuldu: <color=#9be08a>{_escaped}</color>   Şehirde: {alive} (kaçan {fleeing})", _label);
            GUILayout.Label($"Öldü: <color=#ff6a5a>{_deadFire + _deadCrush}</color>  (yanarak {_deadFire}, ezilerek {_deadCrush})", _label);
            GUILayout.Space(6f);
            GUILayout.Label($"<b>Barut fıçısı: {_charges}</b>  (+1: {Mathf.CeilToInt(_chargeTimer)} sn)", _label);
            GUILayout.Label("Binaya sol tık: havaya uçur (yangın kesici). Boşluk: duraklat.", _label);
            GUILayout.EndArea();

            // ---- wind arrow (screen direction of the wind)
            var cam = Camera.main;
            if (cam != null)
            {
                var c0 = new Vector3(_w * 0.5f, 0f, _w * 0.5f);
                var s0 = cam.WorldToScreenPoint(c0);
                var s1 = cam.WorldToScreenPoint(c0 + new Vector3(_wind.x, 0f, _wind.y) * 10f);
                float ang = Mathf.Atan2(-(s1.y - s0.y), s1.x - s0.x) * Mathf.Rad2Deg;
                var wr = new Rect(sw - 160f, 12f, 148f, 110f);
                Remember(wr);
                GUI.Box(wr, GUIContent.none, _box);
                GUI.Label(new Rect(wr.x + 14f, wr.y + 8f, 120f, 24f), $"Rüzgâr {(_windStrength > 0.75f ? "sert" : _windStrength > 0.55f ? "orta" : "hafif")}", _label);
                var pivot = new Vector2(wr.x + wr.width * 0.5f, wr.y + 70f);
                var m = GUI.matrix;
                GUIUtility.RotateAroundPivot(ang, pivot * _gui);
                GUI.Label(new Rect(pivot.x - 30f, pivot.y - 22f, 60f, 44f), "→", new GUIStyle(_big) { fontSize = 40, alignment = TextAnchor.MiddleCenter });
                GUI.matrix = m;
            }

            // ---- bottom buttons
            float bw = 130f, by = Screen.height / _gui - 54f;
            var bar = new Rect(sw * 0.5f - (bw * 4f + 30f) * 0.5f, by, bw * 4f + 30f, 42f);
            Remember(bar);
            if (GUI.Button(new Rect(bar.x, by, bw, 42f), _paused ? "Devam" : "Duraklat", _button)) _paused = !_paused;
            if (GUI.Button(new Rect(bar.x + bw + 10f, by, bw, 42f), $"Hız ×{Speeds[(_speedIndex + 1) % Speeds.Length]:0}", _button))
                _speedIndex = (_speedIndex + 1) % Speeds.Length;
            if (GUI.Button(new Rect(bar.x + (bw + 10f) * 2f, by, bw, 42f), "Yeniden", _button)) { Stop(); Begin(); return; }
            if (GUI.Button(new Rect(bar.x + (bw + 10f) * 3f, by, bw, 42f), "Çık", _button)) { Stop(); return; }

            // ---- result
            if (_over)
            {
                int saved = total - _burnt - _demolished;
                float peopleShare = (float)_escaped / Mathf.Max(1, people);
                float cityShare = (float)saved / total;
                int stars = (peopleShare > 0.9f ? 1 : 0) + (peopleShare > 0.75f ? 1 : 0) + (cityShare > 0.7f ? 1 : 0);
                var rr = new Rect(sw * 0.5f - 220f, Screen.height / _gui * 0.5f - 110f, 440f, 200f);
                Remember(rr);
                GUI.Box(rr, GUIContent.none, _box);
                GUILayout.BeginArea(new Rect(rr.x + 16f, rr.y + 12f, rr.width - 32f, rr.height - 24f));
                GUILayout.Label(_time >= timeLimit ? "Şafak söktü" : "Yangın söndü", _big);
                GUILayout.Label($"{new string('★', stars)}{new string('☆', 3 - stars)}", _big);
                GUILayout.Label($"Halkın %{peopleShare * 100f:0}'i kurtuldu, {_deadFire + _deadCrush} kişi öldü.", _label);
                GUILayout.Label($"Şehrin %{cityShare * 100f:0}'i ayakta ({_burnt} bina yandı, {_demolished} bina yıkıldı).", _label);
                GUILayout.EndArea();
            }
        }

        private void Remember(Rect r) => _guiRects.Add(new Rect(r.x * _gui, r.y * _gui, r.width * _gui, r.height * _gui));

        private static string FormatTime(float seconds)
        {
            // one real second = one minute of the night, from 01:00
            int minutes = 60 + (int)seconds;
            return $"{minutes / 60 % 24:00}:{minutes % 60:00}";
        }
    }
}
