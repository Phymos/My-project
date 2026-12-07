using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>
    /// The long siege on screen (WarSim.SiegeDays): the choice before the battle (a preset or the custom panel), the
    /// day's clock in the left panel, and the night: what the day came to, the night's work to choose (crews, odds),
    /// "Sabah olsun"; in the morning what the night brought.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>The long siege picked on the start screen (null: a single battle). Kept between battles.</summary>
        private static SiegeSettings _siegeSetup;
        private static int _siegePreset = -1; // -1 off, 0..2 the presets
        private bool _siegeCustom;
        private readonly List<string> _nightOrders = new List<string>();
        private int _seenMorning = -1;
        private float _newsUntil;

        /// <summary>The siege choice on the start screen (under the start button).</summary>
        private void SiegeSetupPanel()
        {
            string[] names = { "Tek savaş", "Kısa kuşatma", "Klasik kuşatma", "Uzun kuşatma" };
            if (GUI.Button(new Rect(16f, 192f, 190f, 30f), names[_siegePreset + 1] + " ▸", _button))
            {
                _siegePreset = _siegePreset >= 2 ? -1 : _siegePreset + 1;
                _siegeSetup = _siegePreset < 0 ? null : SiegeSettings.Presets()[_siegePreset];
            }
            if (_siegeSetup == null) return;
            if (GUI.Button(new Rect(212f, 192f, 90f, 30f), _siegeCustom ? "Kapat" : "Ayarla", _button)) _siegeCustom = !_siegeCustom;
            var s = _siegeSetup;
            var info = new Rect(16f, 228f, 320f, _siegeCustom ? 250f : 70f);
            GUI.Box(info, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(info.x + 12f, info.y + 8f, info.width - 24f, info.height - 16f));
            GUILayout.Label($"<size=13>{s.Days} gün × {s.DayLength / 60f:0.#} dk · erzak şehir {s.TownFood:0.#} / ordugâh {s.CampFood:0.#} gece · " +
                            (s.Relief ? $"yardım {s.ReliefDay}. gün" : "yardım yok") + "</size>", _label);
            if (_siegeCustom)
            {
                s.Days = Stepper("Gün", s.Days, 1, 1, 7);
                s.DayLength = Stepper("Gündüz (sn)", (int)s.DayLength, 60, 180, 900);
                s.TownFood = Stepper("Şehrin erzakı", (int)s.TownFood, 1, 0, 8);
                s.CampFood = Stepper("Ordugâhın erzakı", (int)s.CampFood, 1, 1, 8);
                GUILayout.BeginHorizontal();
                s.Relief = GUILayout.Toggle(s.Relief, " Yardım ordusu");
                GUILayout.EndHorizontal();
                if (s.Relief) s.ReliefDay = Stepper("Yardımın günü", s.ReliefDay, 1, 1, s.Days);
                s.ReliefDay = math.min(s.ReliefDay, s.Days);
                s.Name = "Özel";
            }
            GUILayout.EndArea();
        }

        private int Stepper(string label, int v, int step, int min, int max)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label($"<size=13>{label}</size>", _label, GUILayout.Width(150f));
            if (GUILayout.Button("-", GUILayout.Width(26f))) v -= step;
            GUILayout.Label($"<size=13><b>{v}</b></size>", _label, GUILayout.Width(50f));
            if (GUILayout.Button("+", GUILayout.Width(26f))) v += step;
            GUILayout.EndHorizontal();
            return math.clamp(v, min, max);
        }

        /// <summary>Begin: the siege's settings and the relief army go in before Build.</summary>
        private void SetupSiegeDays(bool forts)
        {
            if (_siegeSetup == null || !forts || _sim.Structures.Count == 0) return;
            _sim.Siege = _siegeSetup.Copy();
            if (_sim.Siege.Relief) _sim.AddReliefArmy(0, (int)(SiegeAttackers * _sim.Siege.ReliefShare), new float2(_w * 0.5f, _w * 0.5f));
            _nightOrders.Clear();
            _seenMorning = -1;
        }

        /// <summary>The day's line in the left panel.</summary>
        private string SiegeDayLine()
        {
            if (_sim == null || !_sim.SiegeDays) return null;
            var s = _sim.Siege;
            int town = _sim.TownTeam;
            string clock = _sim.Night ? "<b>GECE</b>" : $"güneş batışına {Mathf.FloorToInt(_sim.DayLeft / 60f)}:{Mathf.FloorToInt(_sim.DayLeft % 60f):00}";
            string relief = !s.Relief ? "yardım yok" : _sim.ReliefCame ? "yardım geldi" :
                _player == town ? $"yardım {_sim.ReliefDay}. gün" : "yardım: söylenti var";
            return $"<b>{_sim.Day}. gün / {s.Days}</b> · {clock}\nErzak: şehir {_sim.Food[town]:0.#} · ordugâh {_sim.Food[1 - town]:0.#} gece · {relief}";
        }

        /// <summary>Each frame: the morning's rebuild and the night screen.</summary>
        private void SiegeDaysGui(float sw, float sh)
        {
            if (_sim == null || !_sim.SiegeDays) return;
            if (_seenMorning != _sim.MorningVersion)
            {
                if (_seenMorning >= 0)
                {
                    BuildStoneMesh();
                    foreach (var st in _sim.Structures)
                        if (st.Kind == Map.Fortification.Gate && _gateDoors.TryGetValue(st.Id, out var go) && go != null) go.SetActive(!st.Broken);
                    _newsUntil = Time.unscaledTime + 25f;
                }
                _seenMorning = _sim.MorningVersion;
            }
            if (_sim.Night && !_over) NightScreen(sw, sh);
            else if (Time.unscaledTime < _newsUntil && _sim.News.Count > 0) MorningNews(sw);
        }

        private void NightScreen(float sw, float sh)
        {
            int team = _player;
            bool town = team == _sim.TownTeam;
            var r = new Rect(sw * 0.5f - 300f, math.max(330f, sh * 0.5f - 200f), 600f, 520f); // (below the alerts)
            Remember(r);
            GUI.Box(r, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(r.x + 18f, r.y + 12f, r.width - 36f, r.height - 24f));
            GUILayout.Label($"{_sim.Day}. gece", _big);
            GUILayout.Label($"<size=14>{_sim.DayEndWhy}</size>", _label);
            GUILayout.Label($"<size=14>Kayıplar şimdiye dek: Mavi {_sim.Losses[0]}, Kırmızı {_sim.Losses[1]} · açık gedik: {_sim.OpenBreaches()}</size>", _label);
            int crews = _sim.Siege.Crews - WarSim.CrewsOf(_nightOrders);
            GUILayout.Space(6f);
            GUILayout.Label($"<b>{(town ? "Şehrin" : "Ordugâhın")} gece işleri</b> · boş ekip: {crews}/{_sim.Siege.Crews}", _label);
            foreach (var a in WarSim.NightActions)
            {
                if (a.Town != town) continue;
                bool can = a.Available(_sim, team);
                bool on = _nightOrders.Contains(a.Id);
                float odds = a.Odds(_sim, team, null);
                string cost = a.Crews == 0 ? "ekip istemez" : $"{a.Crews} ekip";
                string chance = odds < 1f ? $" · başarı %{Mathf.RoundToInt(odds * 100f)}" : "";
                GUI.enabled = can && (on || a.Crews <= crews);
                GUILayout.BeginHorizontal();
                bool now = GUILayout.Toggle(on, $" <b>{a.Name}</b>", GUILayout.Width(210f));
                GUILayout.Label($"<size=12>{a.Help} ({cost}{chance}){(can ? "" : " — bu gece yapılamaz")}</size>", _label);
                GUILayout.EndHorizontal();
                GUI.enabled = true;
                if (now != on) { if (now) _nightOrders.Add(a.Id); else _nightOrders.Remove(a.Id); }
            }
            GUILayout.FlexibleSpace();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("YZ seçsin", GUILayout.Height(36f), GUILayout.Width(140f)))
            {
                _nightOrders.Clear();
                _nightOrders.AddRange(_sim.NightAi(team));
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Sabah olsun", _button, GUILayout.Height(40f), GUILayout.Width(200f))) EndNight();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        /// <summary>The player's night orders in, the AI's chosen by the sim; then morning.</summary>
        private void EndNight()
        {
            var mine = new List<string>(_nightOrders);
            int town = _sim.TownTeam;
            bool playerTown = _player == town;
            // a side not run by the AI keeps the player's orders; an AI side (or the other side) its night AI
            _sim.Morning(playerTown && !_sim.AiTeam[town] ? mine : null, !playerTown && !_sim.AiTeam[1 - town] ? mine : null);
            _nightOrders.Clear();
            if (_sim.Over(out _winner)) _over = true;
        }

        private void AutoNight()
        {
            if (_sim.SiegeDays && _sim.Night && !_over && _sim.AiTeam[0] && _sim.AiTeam[1]) EndNight();
        }

        /// <summary>Dev: the siege preset for the next battle (-1: a single battle).</summary>
        public static void DevSiege(int preset, float dayLength = -1f)
        {
            _siegePreset = math.clamp(preset, -1, 2);
            _siegeSetup = _siegePreset < 0 ? null : SiegeSettings.Presets()[_siegePreset];
            if (_siegeSetup != null && dayLength > 0f) _siegeSetup.DayLength = dayLength;
        }

        private void MorningNews(float sw)
        {
            var lines = new List<string>();
            foreach (var n in _sim.News)
                if (n.Team < 0 || n.Team == _player) lines.Add((n.Bad ? "<color=#ff9a8a>• " : "• ") + n.Text + (n.Bad ? "</color>" : ""));
            if (lines.Count == 0) return;
            var r = new Rect(sw - 572f, 220f, 560f, 44f + lines.Count * 26f); // (under the town panel, clear of the alerts)
            Remember(r);
            GUI.Box(r, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(r.x + 14f, r.y + 8f, r.width - 28f, r.height - 16f));
            GUILayout.Label($"<b>Gece olanlar</b>", _label);
            foreach (var l in lines) GUILayout.Label($"<size=14>{l}</size>", _label);
            GUILayout.EndArea();
        }
    }
}
