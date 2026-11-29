using HordeSimulator.Map;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.War
{
    /// <summary>
    /// The defence in the battle's view (M3): the scenario's defence plan for the town (the gate the attack
    /// comes to, the town's middle), the gates swinging open and shut, the O key for the player's own gates and
    /// the side the player takes (the attacker or the defender; the other side is the AI). Rules: WarSim.DefenseAi.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>The scenario: hold the gate the attack comes to; the town's middle is the centre of the cells inside the walls.</summary>
        private void SetupDefensePlan(WarSim.Structure gate, bool[] inside)
        {
            float2 c = 0f;
            int n = 0;
            for (int i = 0; i < inside.Length; i++)
                if (inside[i] && _sim.Walkable(i % _w, i / _w)) { c += new float2(i % _w + 0.5f, i / _w + 0.5f); n++; }
            if (n == 0) return;
            _sim.TownSide = inside;
            _sim.DefensePlans[0] = new DefensePlan
            {
                TownCenter = c / n,
                MainGate = gate.Id,
                FollowThreat = true,
                Sorties = true,
                Style = (DefenseStyle)UnityEngine.Random.Range(0, 3) // a different defender each battle
            };
        }

        /// <summary>Right click on your own siege tower with foot selected: they board it (onto the wall once its bridge is down).</summary>
        private bool BoardTowerAt(System.Collections.Generic.List<Regiment> sel, float2 p)
        {
            Regiment tower = null;
            foreach (var r in _sim.Regiments)
                if (r.Team == _player && r.Type == UnitType.SiegeTower && r.Alive > 0 && math.distance(r.Anchor, p) < 3f) { tower = r; break; }
            if (tower == null) return false;
            int n = 0;
            foreach (var r in sel) if (_sim.OrderBoardTower(r, tower)) n++;
            if (n == 0) return false;
            Toast(tower.Docked ? "Kuleye biniyorlar: köprüden sura" : "Kulenin arkasında bekliyorlar; köprü inince sura çıkacaklar");
            return true;
        }

        /// <summary>Right click on an enemy wall with foot: up its stairs from the town side (only once inside).</summary>
        private bool ClimbEnemyWall(System.Collections.Generic.List<Regiment> sel, WarSim.Structure wall, float2 p)
        {
            bool foot = false, any = false;
            foreach (var r in sel)
            {
                if (UnitStats.IsEngine(r.Type)) continue;
                foot = true;
                any |= _sim.OrderGarrison(r, wall, p);
            }
            if (!foot) return false; // engines: the catapult / tower orders below
            if (!any) Toast("Merdivene ulaşılamıyor: önce içeri gir, ya da kuşatma kulesine bin (kuleye sağ tık)");
            sel.RemoveAll(r => !UnitStats.IsEngine(r.Type)); // the engines selected with them still get their orders
            return sel.Count == 0;
        }

        /// <summary>The attackers' wait at the start (counting down in the panel).</summary>
        private string HoldText()
        {
            if (_sim == null || _sim.Time >= _sim.AttackHold) return null;
            int s = Mathf.CeilToInt(_sim.AttackHold - _sim.Time);
            return $"<color=#ffd060>Saldırı {s / 60}:{s % 60:00} sonra başlıyor — sura adam çıkar, hazırlan</color>";
        }

        private string SideName(int team)
        {
            if (_sim == null || _sim.Structures.Count == 0) return "";
            var plan = _sim.DefensePlans[0];
            return team == 0 ? " — savunan" : plan != null ? $" — saldıran (savunan YZ {DefenseRules.NameTr(plan.Style)})" : " — saldıran";
        }

        /// <summary>Doors draw up into the arch as the gate opens and come down as it shuts.</summary>
        private void UpdateGateDoors()
        {
            foreach (var kv in _gateDoors)
            {
                var go = kv.Value;
                if (go == null || !go.activeSelf) continue;
                var st = _sim.Structures[kv.Key];
                if (st.Broken) continue;
                float f = _sim.GateOpening(st);
                go.transform.localPosition = new Vector3(0f, 2.2f * 0.88f * f, 0f); // the door's top stays under the lintel
                go.transform.localScale = new Vector3(1f, 1f - 0.88f * f, 1f);
            }
        }

        /// <summary>O: open (or shut) the player's own gate nearest the cursor.</summary>
        private void ToggleGateUnderCursor()
        {
            var mouse = Mouse.current;
            if (mouse == null || !GroundPoint(mouse.position.ReadValue(), out var p)) return;
            WarSim.Structure best = null;
            float bd = 8f * 8f;
            foreach (var st in _sim.Structures)
            {
                if (st.Kind != Fortification.Gate || st.Team != _player || st.Broken) continue;
                float d = math.distancesq(st.Center, p);
                if (d < bd) { bd = d; best = st; }
            }
            if (best == null) { Toast("Yakında senin sağlam bir kapın yok"); return; }
            bool open = !best.WantOpen;
            _sim.OrderGate(best, open);
            Toast(open ? "Kapı açılıyor…" : "Kapı kapanıyor…");
        }
    }
}
