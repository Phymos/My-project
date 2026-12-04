using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// The townsfolk in the battle's view (M2-4): who lives in the town and where they hide (set up from the map),
    /// drawing them, their barricades and their work, the work mode (N: right drag = barricade, right click = mend
    /// a gate / breach, or take a barricade away), arming a shelter and the panels. The rules are in WarSim.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Most townsfolk a town gets (performance); fewer in a small one (a civilian per 25 open cells).</summary>
        private const int MaxCivilians = 8000;
        /// <summary>One townsman per this many open cells inside the walls (fewer in a small town).</summary>
        private const int CellsPerCivilian = 8;
        private const int MaxShelters = 8;

        private bool _workMode;
        private WarSim.Shelter _selShelter;
        private Mesh _barricadeMesh;
        private GameObject _barricadeGo;
        private int _worksSeen = -1;
        private float2[] _civFace;
        private float2[] _civLast;

        private static readonly Color FreshWood = new Color(0.72f, 0.56f, 0.36f);
        private static readonly Color OldWood = new Color(0.45f, 0.31f, 0.19f);
        private static readonly Color Cloth = new Color(0.62f, 0.55f, 0.42f);

        private bool PlayerIsTown => _sim != null && _sim.CivCount > 0 && _player == _sim.CivilianTeam;

        // ================================================================== setup

        /// <summary>
        /// The defenders' town: townsfolk in the streets inside the walls, and shelters for them: the churches inside
        /// the ring first, then its largest buildings. Before Build.
        /// </summary>
        private void SetupCivilians(bool[] walk)
        {
            var inside = Inside();
            var cells = new List<int>();
            for (int c = 0; c < walk.Length; c++) if (inside[c] && walk[c]) cells.Add(c);
            if (cells.Count < 200 || _city.BuildingByCell == null) return;
            var religious = new List<int>();
            var big = new List<int>();
            for (int b = 0; b < _city.Buildings.Count; b++)
            {
                var info = _city.Buildings[b];
                if (info.Fortification != Fortification.None || info.CellCount < 12) continue;
                var mid = info.Bounds.center;
                int mc = Mathf.Clamp((int)mid.y, 0, _w - 1) * _w + Mathf.Clamp((int)mid.x, 0, _w - 1);
                if (!inside[mc]) continue;
                if (info.Kind == BuildingKind.Religious) religious.Add(b);
                else if (info.CellCount >= 30) big.Add(b);
            }
            religious.Sort((a, b) => _city.Buildings[b].CellCount.CompareTo(_city.Buildings[a].CellCount));
            big.Sort((a, b) => _city.Buildings[b].CellCount.CompareTo(_city.Buildings[a].CellCount));
            var picked = new List<int>();
            foreach (int b in religious) if (picked.Count < 3) picked.Add(b);
            foreach (int b in big) if (picked.Count < MaxShelters) picked.Add(b);
            foreach (int b in picked)
            {
                var info = _city.Buildings[b];
                var doors = new HashSet<int>();
                float2 center = 0f;
                int n = 0;
                for (int z = info.Bounds.yMin; z < info.Bounds.yMax; z++)
                for (int x = info.Bounds.xMin; x < info.Bounds.xMax; x++)
                {
                    if (x < 0 || z < 0 || x >= _w || z >= _w) continue;
                    int c = z * _w + x;
                    if (_city.BuildingByCell[c] != b) continue;
                    center += new float2(x + 0.5f, z + 0.5f);
                    n++;
                    void Door(int nx, int nz)
                    {
                        if (nx < 0 || nz < 0 || nx >= _w || nz >= _w) return;
                        int d = nz * _w + nx;
                        if (walk[d] && inside[d]) doors.Add(d);
                    }
                    Door(x + 1, z); Door(x - 1, z); Door(x, z + 1); Door(x, z - 1);
                }
                if (n == 0 || doors.Count == 0) continue;
                string name = !string.IsNullOrEmpty(info.Name) ? info.Name : info.Kind == BuildingKind.Religious ? "Kilise" : "Taş yapı";
                _sim.AddShelter(name, center / n, new List<int>(doors), n * CivilianRules.ShelterPerCell);
            }
            _sim.AddCivilians(0, cells, Mathf.Min(MaxCivilians, cells.Count / CellsPerCivilian));
        }

        // ================================================================== drawing

        private void CreateCivilianVisuals()
        {
            _worksSeen = -1;
            _civFace = new float2[math.max(1, _sim.CivCount)];
            _civLast = new float2[math.max(1, _sim.CivCount)];
            for (int i = 0; i < _sim.CivCount; i++) { _civLast[i] = _sim.CivPos[i]; _civFace[i] = new float2(0f, 1f); }
            _barricadeGo = new GameObject("Barricades");
            _barricadeGo.transform.SetParent(_root.transform, false);
            _barricadeGo.AddComponent<MeshFilter>();
            _barricadeGo.AddComponent<MeshRenderer>().sharedMaterial = _fortMat;
        }

        private void DestroyCivilianVisuals()
        {
            if (_barricadeMesh != null) Destroy(_barricadeMesh);
            _barricadeMesh = null;
            _barricadeGo = null;
            _workMode = false;
            _selShelter = null;
        }

        /// <summary>The townsfolk in the street, the dead among them; the barricades (rebuilt when they change).</summary>
        private void DrawCivilians(RenderParams rp)
        {
            if (_sim.CivCount == 0) return;
            int team = _sim.CivilianTeam;
            float now = Time.time;
            _batch.Clear();
            var mesh = _soldierMesh[team, (int)SoldierMeshes.Look.Civilian];
            ViewRect(out var lo, out var hi);
            for (int i = 0; i < _sim.CivCount; i++)
            {
                if (!_sim.IsVisibleCivilian(i)) { _civLast[i] = _sim.CivPos[i]; continue; }
                var p = _sim.CivPos[i];
                if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y) { _civLast[i] = p; continue; } // off screen
                var d = p - _civLast[i];
                bool walking = math.lengthsq(d) > 1e-6f;
                if (walking) _civFace[i] = math.normalize(d);
                _civLast[i] = p;
                var f = _civFace[i];
                float y = walking ? Mathf.Abs(Mathf.Sin(now * 11f + i * 1.3f)) * 0.03f : 0f;
                // at work: bent over it, a bob as they haul and hammer
                if (_sim.CivStates[i] == (byte)CivState.Working) y = Mathf.Abs(Mathf.Sin(now * 6f + i)) * 0.04f;
                _batch.Add(_toWorld * Matrix4x4.TRS(new Vector3(p.x, y, p.y), Quaternion.LookRotation(new Vector3(f.x, 0f, f.y)), Vector3.one * FigureScale));
                if (_batch.Count == 1023) { Graphics.RenderMeshInstanced(rp, mesh, 0, _batch); _batch.Clear(); }
            }
            if (_batch.Count > 0) Graphics.RenderMeshInstanced(rp, mesh, 0, _batch);
            // the dead
            var dead = _soldierMesh[team, (int)SoldierMeshes.Look.CivilianFallen];
            _batch.Clear();
            for (int k = 0; k < _sim.CivCorpses.Count; k++)
            {
                var c = _sim.CivCorpses[k];
                _batch.Add(_toWorld * Matrix4x4.TRS(new Vector3(c.x, 0f, c.y), Quaternion.Euler(0f, (k * 97.3f) % 360f, 0f), Vector3.one));
                if (_batch.Count == 1023) { Graphics.RenderMeshInstanced(rp, dead, 0, _batch); _batch.Clear(); }
            }
            if (_batch.Count > 0) Graphics.RenderMeshInstanced(rp, dead, 0, _batch);
            if (_worksSeen != _sim.WorksVersion) BuildBarricadeMesh();
        }

        /// <summary>
        /// Every barricade as one mesh: a finished one is carts, beams and barrels across the street; one being built
        /// is a low frame of fresh timber rising with the work.
        /// </summary>
        private void BuildBarricadeMesh()
        {
            _worksSeen = _sim.WorksVersion;
            var b = new SoldierMeshes.Builder();
            foreach (var bar in _sim.Barricades)
            {
                if (bar.Gone) continue;
                for (int k = 0; k < bar.Cells.Length; k++)
                {
                    int c = bar.Cells[k];
                    float x = c % _w + 0.5f, z = c / _w + 0.5f;
                    int h = c * 7919;
                    if (bar.Built)
                    {
                        // a cart on its side / a heap of crates, beams laid across, a barrel now and then
                        b.Box(new Vector3(x, 0.3f, z), new Vector3(0.95f, 0.6f, 0.75f), new Vector3(0f, h % 30 - 15, 0f), OldWood);
                        b.Box(new Vector3(x + (h % 3 - 1) * 0.15f, 0.72f, z), new Vector3(0.6f, 0.25f, 0.5f), new Vector3(0f, h % 50, 8f), FreshWood);
                        b.Box(new Vector3(x, 0.55f, z), new Vector3(1.15f, 0.09f, 0.09f), new Vector3(0f, h % 40 - 20, 25f), OldWood); // a beam
                        if (k % 3 == 1) b.Box(new Vector3(x + 0.2f, 0.95f, z - 0.1f), new Vector3(0.28f, 0.34f, 0.28f), Vector3.zero, Cloth); // sacks
                    }
                    else
                    {
                        float p = Mathf.Clamp01(bar.Progress);
                        float ht = 0.08f + 0.6f * p;
                        b.Box(new Vector3(x, ht * 0.5f, z), new Vector3(0.9f, ht, 0.6f), Vector3.zero, Color.Lerp(FreshWood, OldWood, p));
                        b.Box(new Vector3(x - 0.4f, 0.4f, z), new Vector3(0.06f, 0.8f, 0.06f), Vector3.zero, FreshWood); // posts: the line marked out
                    }
                }
            }
            var old = _barricadeMesh;
            _barricadeMesh = b.Build("Barricades");
            if (_barricadeGo != null) _barricadeGo.GetComponent<MeshFilter>().sharedMesh = _barricadeMesh;
            if (old != null) Destroy(old);
        }

        /// <summary>Work done this frame: a gate shut again, a breach walled up, a barricade hacked down.</summary>
        private void WorksChanged()
        {
            foreach (int id in _sim.TakeRepairedGates())
            {
                if (_gateDoors.TryGetValue(id, out var go) && go != null) go.SetActive(true);
                Toast("Halk kapıyı yeniden kapattı");
            }
            if (_sim.TakeRepairedCells().Count > 0) BuildStoneMesh();
            var fx = FindAnyObjectByType<CollapseEffects>();
            foreach (int id in _sim.TakeBrokenBarricades())
            {
                var bar = _sim.Barricades[id];
                var at = _worldOff + new Vector3(bar.Center.x, 0f, bar.Center.y);
                if (fx != null) fx.Collapse(at, new Vector2(2f, 2f), OldWood, 0.8f);
                StrategyCameraController.Shake(0.15f);
            }
        }

        // ================================================================== input

        /// <summary>N: the work mode (the defenders' townsfolk only).</summary>
        private void ToggleWorkMode()
        {
            if (!PlayerIsTown) { _workMode = false; return; }
            _workMode = !_workMode;
            if (_workMode) Toast("İş modu: sağ sürükle = barikat · sağ tık = kapı / gedik onar, barikatı kaldır");
        }

        /// <summary>Work mode, right drag: a barricade along the line.</summary>
        private void WorkLine(float2 a, float2 b)
        {
            var bar = _sim.PlanBarricade(a, b, out string why);
            Toast(bar != null ? $"Barikat kuruluyor ({bar.Cells.Length} hücre)" : why);
        }

        /// <summary>Work mode, right click: take our barricade away, else mend what is there.</summary>
        private void WorkClick(float2 p)
        {
            if (_sim.RemoveBarricadeAt(p)) { Toast("Barikat kaldırıldı"); return; }
            var w = _sim.PlanRepair(p, out string why);
            Toast(w != null ? (w.Kind == WorkKind.RepairGate ? "Kapı onarılıyor" : $"Gedik onarılıyor ({w.Cells.Count} hücre)") : why);
        }

        /// <summary>Right click on an enemy barricade: the selected go to it and hack it down. True if there was one.</summary>
        private bool OrderAtBarricade(List<Regiment> sel, float2 p)
        {
            var bar = _sim.BarricadeAt(p);
            if (bar == null || !bar.Built || bar.Team == _player) return false;
            foreach (var r in sel)
            {
                if (UnitStats.IsEngine(r.Type)) continue;
                var at = _sim.BarricadeAccess(r, bar);
                _sim.OrderMove(r, at, math.normalizesafe(bar.Center - at, r.Facing), -1, true);
            }
            return true;
        }

        /// <summary>A left click on a shelter (its building or a door): it is picked (its panel shows). True if one was hit.</summary>
        private bool PickShelter(float2 p)
        {
            _selShelter = null;
            if (_sim.Shelters.Count == 0 || _city.BuildingByCell == null) return false;
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= _w || z >= _w) return false;
            foreach (var s in _sim.Shelters)
            {
                if (math.distancesq(s.Center, p) > 15f * 15f) continue;
                int b = _city.BuildingByCell[z * _w + x];
                var mid = new int2((int)math.floor(s.Center.x), (int)math.floor(s.Center.y));
                int sb = _city.BuildingByCell[mid.y * _w + mid.x];
                bool hit = (b >= 0 && b == sb) || math.distancesq(s.Center, p) < 3f * 3f;
                if (hit) { _selShelter = s; return true; }
            }
            return false;
        }

        // ================================================================== GUI

        /// <summary>Labels over the shelters (click = pick) and over the jobs (how far along).</summary>
        private void CivilianLabels(Camera cam)
        {
            if (_sim.CivCount == 0 || cam == null) return;
            foreach (var s in _sim.Shelters)
            {
                var sp = cam.WorldToScreenPoint(_worldOff + new Vector3(s.Center.x, 4f, s.Center.y));
                if (sp.z <= 0f) continue;
                var rect = new Rect(sp.x / _gui - 40f, (Screen.height - sp.y) / _gui - 11f, 80f, 20f);
                _banner.normal.background = s == _selShelter ? _selTex : s.Fallen ? _redTex : _bgTex;
                if (GUI.Button(rect, s.Fallen ? "Düştü" : $"Sığınak {s.Inside}", _banner)) _selShelter = s;
                Remember(rect);
            }
            foreach (var j in _sim.Jobs)
            {
                var sp = cam.WorldToScreenPoint(_worldOff + new Vector3(j.Center.x, 2f, j.Center.y));
                if (sp.z <= 0f) continue;
                string what = j.Kind switch
                {
                    WorkKind.Barricade => $"Barikat %{Mathf.FloorToInt(_sim.Barricades[j.Barricade].Progress * 100f)}",
                    WorkKind.RepairGate => $"Kapı onarımı %{Mathf.FloorToInt(_sim.Structures[j.Gate].Hp / _sim.Structures[j.Gate].MaxHp * 100f)}",
                    _ => $"Gedik onarımı ({j.Cells.Count})"
                };
                string state = j.Paused ? " · düşman yakın" : j.AtWork > 0 ? $" · {j.AtWork} işçi" : " · işçi bekleniyor";
                var rect = new Rect(sp.x / _gui - 95f, (Screen.height - sp.y) / _gui - 11f, 190f, 20f);
                _banner.normal.background = j.Paused ? _redTex : _bgTex;
                GUI.Box(rect, what + state, _banner);
            }
        }

        /// <summary>The town's panel (right, top): its people, the resistance, the work mode; the picked shelter.</summary>
        private void CivilianPanel(float sw)
        {
            if (_sim.CivCount == 0) return;
            var panel = new Rect(sw - 332f, 12f, 320f, 172f);
            Remember(panel);
            GUI.Box(panel, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(panel.x + 14f, panel.y + 10f, panel.width - 28f, panel.height - 20f));
            GUILayout.Label("<b>HALK</b>", _label);
            GUILayout.Label($"Yaşayan {_sim.CivAlive}  (sığınakta {_sim.CivSheltered}, işte {_sim.CivWorking}, panikte {_sim.CivFleeing})", _label);
            GUILayout.Label($"Kayıp {_sim.CivilianLosses}  (katliam {_sim.Massacred}, milis {_sim.MilitiaLost}/{_sim.MilitiaRaised})", _label);
            GUILayout.Label($"Direniş %{Mathf.RoundToInt(_sim.Resistance * 100f)}  <size=12>(vuruş ×{_sim.TeamAttackMul[_sim.CivilianTeam]:0.00})</size>", _label);
            if (PlayerIsTown)
            {
                string label = _workMode ? "İş modu AÇIK [N]" : "Barikat / onarım [N]";
                if (GUILayout.Button(label, _button)) ToggleWorkMode();
            }
            GUILayout.EndArea();

            if (_selShelter == null) return;
            var s = _selShelter;
            var box = new Rect(sw - 332f, 192f, 320f, 126f);
            Remember(box);
            GUI.Box(box, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(box.x + 14f, box.y + 10f, box.width - 28f, box.height - 20f));
            GUILayout.Label($"<b>{s.Name}</b>{(s.Fallen ? "  <color=#ff8a7a>düştü</color>" : "")}", _label);
            GUILayout.Label($"İçeride {s.Inside} kişi, {s.AbleInside} sağlam erkek", _label);
            if (PlayerIsTown && !s.Fallen)
            {
                int n = _sim.MilitiaAvailable(s);
                GUI.enabled = n > 0;
                if (GUILayout.Button(n > 0 ? $"Halkı silahlandır ({n} kişi)" : "Silahlandıracak kimse yok", _button))
                {
                    var m = _sim.ArmShelter(s, out string why);
                    if (m != null)
                    {
                        ClearSelection();
                        SelectRegiment(m);
                        Toast($"{m.Alive} kişilik halk milisi {s.Name} önünde toplandı");
                    }
                    else Toast(why);
                }
                GUI.enabled = true;
            }
            GUILayout.EndArea();
        }

        /// <summary>The result screen's line about the townsfolk.</summary>
        private string CivilianResult() =>
            _sim.CivCount == 0 ? null : $"Sivil kaybı: {_sim.CivilianLosses} (katliam {_sim.Massacred}, milis {_sim.MilitiaLost}) · kurtulan {_sim.CivAlive}";
    }
}
