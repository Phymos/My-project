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
            _sim.DefensePlans[0] = new DefensePlan
            {
                TownCenter = c / n,
                MainGate = gate.Id,
                FollowThreat = true,
                Sorties = true
            };
        }

        private string SideName(int team)
        {
            if (_sim == null || _sim.Structures.Count == 0) return "";
            return team == 0 ? " — savunan" : " — saldıran";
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
