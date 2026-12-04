using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.War
{
    /// <summary>
    /// The map editor (F2 in the battle trial): paint trees and bushes, draw fields, take buildings away or bring them
    /// back, rub things out, then save the map's decor (WarTrial.MapDecor). The battle stands still while it is open;
    /// the camera moves as ever (WASD, middle button, wheel). Buildings taken away become open ground from the next
    /// start (Yeniden).
    /// </summary>
    public partial class WarTrial
    {
        private enum EditTool { Tree, Bush, Field, Building, Erase }

        private bool _editing;
        private EditTool _tool = EditTool.Tree;
        private float _brush = 6f;          // brush radius (cells)
        private float _brushDensity = 0.5f; // trees per 10 cells² a stroke
        private byte _crop;
        private bool _dragging;
        private float2 _dragFrom;
        private float _paintTimer;
        private bool _decorDirty;
        private Unity.Mathematics.Random _editRng = new Unity.Mathematics.Random(0xED17u);
        private static readonly string[] ToolNames = { "Ağaç", "Çalı", "Tarla", "Bina", "Silgi" };
        private static readonly string[] CropNames = { "Buğday", "Yeşil ekin", "Sürülmüş" };

        /// <summary>F2 opens and shuts the editor; while it is open it takes the mouse. True if it handled this frame.</summary>
        private bool EditorInput()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f2Key.wasPressedThisFrame && !StrategyCameraController.HotkeysBlocked()) ToggleEditor();
            if (!_editing) return false;
            var mouse = Mouse.current;
            if (mouse == null) return true;
            var mp = mouse.position.ReadValue();
            bool overPanel = OverGui(mp);
            bool onGround = GroundPoint(mp, out var p);
            if (mouse.leftButton.wasPressedThisFrame && !overPanel && onGround)
            {
                _dragging = true;
                _dragFrom = p;
                _paintTimer = 0f;
                if (_tool == EditTool.Building) ToggleBuildingAt(p);
            }
            if (_dragging && mouse.leftButton.isPressed && onGround && (_tool == EditTool.Tree || _tool == EditTool.Bush || _tool == EditTool.Erase))
            {
                if ((_paintTimer -= Time.unscaledDeltaTime) <= 0f)
                {
                    _paintTimer = 0.12f;
                    if (_tool == EditTool.Erase) EraseAt(p);
                    else Paint(p, _tool == EditTool.Tree ? (byte)0 : (byte)1);
                }
            }
            if (_dragging && mouse.leftButton.wasReleasedThisFrame)
            {
                _dragging = false;
                if (_tool == EditTool.Field && onGround && math.all(math.abs(p - _dragFrom) > 1.5f))
                {
                    EnsureDecor();
                    _decor.fields.Add(new DecorField { x0 = _dragFrom.x, z0 = _dragFrom.y, x1 = p.x, z1 = p.y, crop = _crop });
                    _decorDirty = true;
                }
            }
            if (_tool == EditTool.Field && _dragging && onGround) ShowFieldOutline(_dragFrom, p);
            else if (_dragLine != null && _dragLine.enabled && _tool == EditTool.Field) _dragLine.enabled = false;
            if (_decorDirty)
            {
                _decorDirty = false;
                RebuildSceneryMesh();
            }
            return true;
        }

        private void ToggleEditor()
        {
            _editing = !_editing;
            _dragging = false;
            if (_editing) { _paused = true; Toast("Harita düzenleyici açık (F2 kapatır). Savaş durdu."); }
            else Toast("Harita düzenleyici kapandı. Kaydetmeyi unutma.");
        }

        /// <summary>Editing starts from what is on the map now (the generated country, if there is no decor yet).</summary>
        private void EnsureDecor()
        {
            if (_decor != null) return;
            _decor = new MapDecor();
            if (_sceneryAuto != null) _decor.props.AddRange(_sceneryAuto);
        }

        private void Paint(float2 at, byte kind)
        {
            EnsureDecor();
            float area = math.PI * _brush * _brush;
            int count = math.max(1, (int)(area / 10f * _brushDensity * (kind == 0 ? 1f : 1.5f)));
            for (int k = 0; k < count; k++)
            {
                var p = at + _editRng.NextFloat2Direction() * math.sqrt(_editRng.NextFloat()) * _brush;
                if (!_sim.Walkable(p)) continue; // not on houses, walls or water
                // not too close to another one
                bool crowded = false;
                foreach (var q in _decor.props)
                    if (math.distancesq(new float2(q.x, q.z), p) < (kind == 0 ? 2.2f : 1.2f)) { crowded = true; break; }
                if (crowded) continue;
                _decor.props.Add(new DecorProp
                {
                    kind = kind, x = p.x, z = p.y, yaw = _editRng.NextFloat(0f, 90f),
                    scale = kind == 0 ? _editRng.NextFloat(0.85f, 1.45f) : _editRng.NextFloat(0.7f, 1.2f)
                });
            }
            _decorDirty = true;
        }

        private void EraseAt(float2 at)
        {
            EnsureDecor();
            int before = _decor.props.Count + _decor.fields.Count;
            _decor.props.RemoveAll(q => math.distancesq(new float2(q.x, q.z), at) < _brush * _brush);
            _decor.fields.RemoveAll(f => at.x >= math.min(f.x0, f.x1) && at.x <= math.max(f.x0, f.x1) && at.y >= math.min(f.z0, f.z1) && at.y <= math.max(f.z0, f.z1));
            if (_decor.props.Count + _decor.fields.Count != before) _decorDirty = true;
        }

        /// <summary>A click on a building: take it away (or bring it back). Its ground opens at the next start.</summary>
        private void ToggleBuildingAt(float2 p)
        {
            int x = (int)math.floor(p.x), z = (int)math.floor(p.y);
            if (x < 0 || z < 0 || x >= _w || z >= _w || _city.BuildingByCell == null) return;
            int b = _city.BuildingByCell[z * _w + x];
            if (b < 0 || b >= _city.Buildings.Count || _city.Buildings[b].Fortification != HordeSimulator.Map.Fortification.None) return;
            EnsureDecor();
            long id = _city.Buildings[b].OsmId;
            bool hiddenNow = CityView.Hidden.Contains(b);
            _decor.hidden.Remove(id);
            _decor.shown.Remove(id);
            if (hiddenNow) { CityView.Hidden.Remove(b); _decor.shown.Add(id); }
            else { CityView.Hidden.Add(b); _decor.hidden.Add(id); }
            CityView.HiddenVersion++;
            Toast(hiddenNow ? "Bina geri geldi" : "Bina kaldırıldı (yeri sonraki başlangıçta açık arazi olur)");
        }

        private void ShowFieldOutline(float2 a, float2 b)
        {
            if (_dragLine == null) return;
            _dragLine.enabled = true;
            _dragLine.positionCount = 5;
            _dragLine.SetPosition(0, new Vector3(a.x, 0.3f, a.y));
            _dragLine.SetPosition(1, new Vector3(b.x, 0.3f, a.y));
            _dragLine.SetPosition(2, new Vector3(b.x, 0.3f, b.y));
            _dragLine.SetPosition(3, new Vector3(a.x, 0.3f, b.y));
            _dragLine.SetPosition(4, new Vector3(a.x, 0.3f, a.y));
        }

        /// <summary>The editor's panel: tools, brush, crop, and the file buttons.</summary>
        private void EditorPanel(float sw)
        {
            if (!_editing) return;
            var r = new Rect(sw - 300f, 150f, 288f, 380f);
            Remember(r);
            GUI.Box(r, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(r.x + 12f, r.y + 10f, r.width - 24f, r.height - 20f));
            GUILayout.Label("<b>HARİTA DÜZENLEYİCİ</b>  (F2)", _label);
            GUILayout.Label($"Harita: {_decorId}{(_decor == null ? "  (otomatik kır)" : "")}", _label);
            _tool = (EditTool)GUILayout.SelectionGrid((int)_tool, ToolNames, 3, _button);
            GUILayout.Space(4f);
            if (_tool == EditTool.Tree || _tool == EditTool.Bush || _tool == EditTool.Erase)
            {
                GUILayout.Label($"Fırça: {_brush:0} hücre", _label);
                _brush = GUILayout.HorizontalSlider(_brush, 1f, 25f);
                if (_tool != EditTool.Erase)
                {
                    GUILayout.Label($"Sıklık: {_brushDensity:0.0}", _label);
                    _brushDensity = GUILayout.HorizontalSlider(_brushDensity, 0.1f, 2f);
                }
            }
            if (_tool == EditTool.Field)
            {
                GUILayout.Label("Sürükle: tarla çiz", _label);
                _crop = (byte)GUILayout.SelectionGrid(_crop, CropNames, 3, _button);
            }
            if (_tool == EditTool.Building) GUILayout.Label("Tıkla: binayı kaldır / geri getir", _label);
            GUILayout.Space(6f);
            if (_decor != null) GUILayout.Label($"{_decor.props.Count} ağaç/çalı, {_decor.fields.Count} tarla, {_decor.hidden.Count} kaldırılan bina", _label);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Kaydet", _button)) Toast(SaveDecor() ? $"Kaydedildi: {_decorId}.decor.json" : "Kaydedilemedi");
            if (GUILayout.Button("Otomatik doldur", _button))
            {
                EnsureDecor();
                foreach (var pr in GenerateProps()) _decor.props.Add(pr);
                _decorDirty = true;
            }
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Ağaç ve tarlaları temizle", _button))
            {
                EnsureDecor();
                _decor.props.Clear();
                _decor.fields.Clear();
                _decorDirty = true;
            }
            GUILayout.EndArea();
        }
    }
}
