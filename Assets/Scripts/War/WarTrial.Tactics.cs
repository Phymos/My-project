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
    /// The player's hands in the battle (2026-12-06): the commander and his guard (C picks them, V his rallying
    /// cry), the timed actions (Z "fire now", X boiling oil, T sortie, R barricade; rules: WarSim.Tactics) and the
    /// alerts: what needs looking at (a regiment wavering, the gate battered, a breach...) in a short list under the
    /// news, a click (or J) takes the camera there.
    /// </summary>
    public partial class WarTrial
    {
        private struct Shown { public Alert A; public float Until; }
        private readonly List<Shown> _alertList = new List<Shown>();
        private const int AlertRows = 5;
        private const float AlertKeep = 14f;

        private struct OilStain { public float2 At; public float T0; }
        private readonly List<OilStain> _oil = new List<OilStain>();
        private Mesh _discMesh;
        private Material _oilMat, _steamMat;

        /// <summary>The ability key (2026-12-06, Yavuz: one key for every special move, what it does depends on what is picked).</summary>
        private const string AbilityKey = "R";

        /// <summary>The keys of the commander, the special moves and the alerts (called from HandleInput).</summary>
        private void TacticsKeys(Keyboard kb)
        {
            if (kb.cKey.wasPressedThisFrame) PickCommander();
            if (kb.rKey.wasPressedThisFrame) Ability(true);
            if (kb.jKey.wasPressedThisFrame && _alertList.Count > 0) LookAt(_alertList[_alertList.Count - 1].A.Pos);
        }

        /// <summary>
        /// The special move (R, or the button): each picked regiment does its own: archers "fire now", the commander's
        /// guard his rallying cry, foot and horse out through the gate under the cursor (a sortie) or foot a barricade
        /// across the street under it. Nothing picked and the cursor on one of our gates: boiling oil.
        /// `atCursor` false (the button): only the moves that need no place.
        /// </summary>
        private void Ability(bool atCursor)
        {
            var sel = Selected();
            var gate = atCursor ? GateAtCursor(out _) : null;
            var said = new List<string>();
            string why = null;
            if (sel.Count == 0)
            {
                if (gate != null) Toast(_sim.PourOil(_player, gate, out var w) ? "Kaynar yağ!" : w);
                else Toast("Bir bölük seç (ya da imleci kendi kapına getir: kaynar yağ)");
                return;
            }
            // archers: fire now
            int fired = 0;
            foreach (var r in sel)
                if (r.Type == UnitType.Archer) { if (_sim.Volley(r, out var w)) fired++; else why = w; }
            if (fired > 0) said.Add(fired == 1 ? "Okçular: ateş!" : $"{fired} okçu bölüğü: ateş!");
            // the guard: the commander's cry
            if (sel.Exists(r => r.Guard))
            {
                if (_sim.RallyCry(_player, out var w)) said.Add("Komutan haykırıyor: toparlanın!");
                else why = w;
            }
            // the fighting men: a sortie at a gate, a barricade in a street
            var fighters = sel.FindAll(r => !r.Guard && r.Type != UnitType.Archer && !UnitStats.IsEngine(r.Type));
            if (fighters.Count > 0 && atCursor)
            {
                if (gate != null)
                {
                    PrepareOrder();
                    if (_sim.Sortie(_player, gate, fighters, out var w)) said.Add("Kapı açılıyor: çıkış!");
                    else why = w;
                }
                else
                {
                    Regiment by = null;
                    foreach (var r in fighters)
                        if (r.Type != UnitType.Cavalry && (by == null || r.Alive > by.Alive)) by = r;
                    var mouse = Mouse.current;
                    if (by == null) why ??= "Süvari barikat kuramaz (imleci kendi kapına getir: çıkış)";
                    else if (mouse != null && GroundPoint(mouse.position.ReadValue(), out var p))
                    {
                        PrepareOrder();
                        if (_sim.OrderBarricade(by, p, out var w) != null) said.Add("Askerler barikat kuruyor…");
                        else why = w;
                    }
                }
            }
            if (fighters.Count > 0 && !atCursor) why ??= $"Çıkış ya da barikat: imleci kendi kapına ya da bir sokağa getirip {AbilityKey}'ye bas";
            Toast(said.Count > 0 ? string.Join("  ", said) : why ?? "Bu bölüğün özel hamlesi yok");
        }

        /// <summary>What the move would do for the picked regiments (the button's label), and whether it is ready.</summary>
        private string AbilityLabel()
        {
            var sel = Selected();
            if (sel.Count == 0) return $"Hamle [{AbilityKey}]";
            foreach (var r in sel)
                if (r.Guard)
                {
                    float w = _sim.RallyReady[_player] - _sim.Time;
                    return w > 0f ? $"Haykırış {w:0} sn" : $"Haykır [{AbilityKey}]";
                }
            foreach (var r in sel)
                if (r.Type == UnitType.Archer)
                {
                    float w = r.VolleyReady - _sim.Time;
                    return w > 0f ? $"Ateş {w:0} sn" : $"Ateş [{AbilityKey}]";
                }
            return $"Çıkış/Barikat [{AbilityKey}]";
        }

        /// <summary>C: the commander's guard picked and the camera on him (again: the camera lets go).</summary>
        private void PickCommander()
        {
            int c = _sim.CommanderOf(_player);
            if (c < 0) { Toast("Komutanın yok (bir askeri seç, K)"); _followCommander = false; return; }
            var g = _sim.Regiments[_sim.Reg[c]];
            if (_followCommander && g.Selected) { _followCommander = false; return; }
            ClearSelection();
            SelectRegiment(g);
            _followCommander = true;
        }

        /// <summary>The player's own gate nearest the cursor (within 8 cells).</summary>
        private WarSim.Structure GateAtCursor(out bool any)
        {
            any = false;
            var mouse = Mouse.current;
            if (mouse == null || !GroundPoint(mouse.position.ReadValue(), out var p)) return null;
            WarSim.Structure best = null;
            float bd = 8f * 8f;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate || st.Inner) continue;
                float d = math.distancesq(st.Center, p);
                if (d < bd) { bd = d; best = st; }
            }
            any = best != null;
            return best;
        }

        private void LookAt(float2 p)
        {
            _followCommander = false;
            var cam = FindAnyObjectByType<StrategyCameraController>();
            if (cam != null) cam.LookAt(_worldOff + new Vector3(p.x, 0f, p.y));
        }

        /// <summary>Each frame: the new alerts into the list (and the news line), the oil poured into stains.</summary>
        private void TakeAlerts()
        {
            foreach (var a in _sim.TakeAlerts())
            {
                bool mine = a.Team == _player;
                bool deed = a.Kind == AlertKind.Oil || a.Kind == AlertKind.Volley || a.Kind == AlertKind.Rally ||
                            a.Kind == AlertKind.Barricade || a.Kind == AlertKind.Sortie;
                var shown = a;
                if (!mine)
                {
                    // the enemy's trouble is news too, but only the big things
                    if (a.Kind == AlertKind.Broke) shown.Text = "Düşman " + a.Text.Substring(0, 1).ToLowerInvariant() + a.Text.Substring(1);
                    else if (a.Kind == AlertKind.CommanderFell) shown.Text = "Düşman komutanı düştü!";
                    else if (a.Kind == AlertKind.Oil) shown.Text = "Düşman kaynar yağ döktü";
                    else continue;
                }
                if (deed && mine && a.Kind != AlertKind.Oil && a.Kind != AlertKind.Rally) continue; // the key's own message said it
                _alertList.Add(new Shown { A = shown, Until = Time.unscaledTime + AlertKeep });
                bool crisis = a.Kind == AlertKind.GateBroken || a.Kind == AlertKind.Breach || a.Kind == AlertKind.EnemyOnWall ||
                              a.Kind == AlertKind.CommanderFell || a.Kind == AlertKind.GateLow || (mine && a.Kind == AlertKind.Broke);
                if (crisis || a.Kind == AlertKind.Oil || a.Kind == AlertKind.Rally) Toast(shown.Text);
            }
            _alertList.RemoveAll(s => Time.unscaledTime > s.Until);
            while (_alertList.Count > AlertRows) _alertList.RemoveAt(0);
            foreach (var p in _sim.TakeOil()) _oil.Add(new OilStain { At = p, T0 = _sim.Time });
            _oil.RemoveAll(o => _sim.Time - o.T0 > 12f);
        }

        /// <summary>The alerts under the news line: newest at the bottom, a click takes the camera there.</summary>
        private void AlertsPanel(float sw)
        {
            if (_alertList.Count == 0) return;
            float y = 108f;
            for (int k = 0; k < _alertList.Count; k++)
            {
                var a = _alertList[k].A;
                var rect = new Rect(sw * 0.5f - 200f, y, 400f, 24f);
                bool bad = a.Team == _player && (a.Kind == AlertKind.Wavering || a.Kind == AlertKind.Broke || a.Kind == AlertKind.GateBattered ||
                           a.Kind == AlertKind.GateLow || a.Kind == AlertKind.GateBroken || a.Kind == AlertKind.Breach ||
                           a.Kind == AlertKind.EnemyOnWall || a.Kind == AlertKind.CommanderFell);
                _banner.normal.background = bad ? _redTex : _blueTex;
                int m = Mathf.FloorToInt(a.Time / 60f), s = Mathf.FloorToInt(a.Time % 60f);
                if (GUI.Button(rect, $"{a.Text}   <size=11>{m}:{s:00}</size>", _banner)) LookAt(a.Pos);
                Remember(rect);
                y += 26f;
            }
        }

        /// <summary>The commander's wait and the special move, a line in the left panel.</summary>
        private string TacticsLine()
        {
            float rally = math.max(0f, _sim.RallyReady[_player] - _sim.Time);
            string r = _sim.CommanderOf(_player) < 0 ? "<color=#a0a0a0>komutan yok</color>" : rally > 0f ? $"haykırış {rally:0} sn" : "<b>haykırış hazır</b>";
            return $"<size=13>Komutan: {r} (C: göster) · <b>{AbilityKey}: özel hamle</b> · J: son uyarı</size>";
        }

        /// <summary>Boiling oil: a dark spreading stain under the gate and a little steam rising from it, fading.</summary>
        private void DrawOil()
        {
            if (_oil.Count == 0) return;
            if (_discMesh == null) _discMesh = Disc(20);
            if (_oilMat == null) _oilMat = Instanced(MaterialFactory.Unlit(new Color(0.22f, 0.14f, 0.06f)));
            if (_steamMat == null) _steamMat = Instanced(MaterialFactory.Unlit(new Color(0.92f, 0.9f, 0.86f)));
            var rp = new RenderParams(_oilMat) { shadowCastingMode = ShadowCastingMode.Off };
            var rs = new RenderParams(_steamMat) { shadowCastingMode = ShadowCastingMode.Off };
            foreach (var o in _oil)
            {
                float t = _sim.Time - o.T0;
                float grow = Mathf.Clamp01(t / 0.8f), fade = 1f - Mathf.Clamp01((t - 8f) / 4f);
                float rad = WarSim.OilReach * grow * (0.6f + 0.4f * fade);
                Graphics.RenderMesh(rp, _discMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(o.At.x, 0.03f, o.At.y), Quaternion.identity, new Vector3(rad, 1f, rad)));
                // steam: a few puffs rising and thinning (the first seconds)
                if (t > 5f) continue;
                for (int k = 0; k < 7; k++)
                {
                    float u = (t * 0.6f + k * 0.13f) % 1f;
                    float ang = k * 2.4f, d = 0.8f + (k % 3) * 0.9f;
                    var at = new Vector3(o.At.x + Mathf.Cos(ang) * d, 0.2f + u * 2.5f, o.At.y + Mathf.Sin(ang) * d);
                    float sz = 0.35f * (1f - u) * (1f - t / 5f);
                    Graphics.RenderMesh(rs, _discMesh, 0, _toWorld * Matrix4x4.TRS(at, Quaternion.Euler(90f * u, ang * 30f, 0f), new Vector3(sz, 1f, sz)));
                }
            }
        }

        /// <summary>A flat disc of radius 1 on the ground plane (both faces).</summary>
        private static Mesh Disc(int n)
        {
            var v = new Vector3[n + 1];
            var tri = new int[n * 6];
            v[0] = Vector3.zero;
            for (int k = 0; k < n; k++)
            {
                float a = k * Mathf.PI * 2f / n;
                v[k + 1] = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                int b = k + 1, c = (k + 1) % n + 1;
                tri[k * 6] = 0; tri[k * 6 + 1] = c; tri[k * 6 + 2] = b;
                tri[k * 6 + 3] = 0; tri[k * 6 + 4] = b; tri[k * 6 + 5] = c;
            }
            var m = new Mesh { name = "Disc", vertices = v, triangles = tri };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
