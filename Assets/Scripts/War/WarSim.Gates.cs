using HordeSimulator.Map;
using Unity.Mathematics;

namespace HordeSimulator.War
{
    /// <summary>
    /// Opening and shutting a gate on purpose (a sortie, letting your own men in or out; O, the gate picked or under the cursor). Either takes
    /// DefenseRules.GateOpenTime; the passage is open ground only while the gate stands fully open, and it cannot
    /// shut on men standing in it. An open gate lets anyone through: the enemy too.
    /// </summary>
    public partial class WarSim
    {
        /// <summary>Open (true) or shut (false) a gate of your own. False if it is not a gate or is broken.</summary>
        public bool OrderGate(Structure st, bool open)
        {
            if (st == null || st.Kind != Fortification.Gate || st.Broken) return false;
            st.WantOpen = open;
            return true;
        }

        /// <summary>The gate stands open from the start (an inner ring's gates: the town on both sides).</summary>
        public void OpenNow(Structure st)
        {
            if (st == null || st.Kind != Fortification.Gate || st.Broken) return;
            st.WantOpen = true;
            st.OpenFrac = 1f;
            if (!st.Open) SetGateOpen(st, true);
        }

        /// <summary>How far open the gate is: 0 shut .. 1 open (for drawing the door).</summary>
        public float GateOpening(Structure st) => st == null ? 0f : st.Broken ? 1f : st.OpenFrac;

        /// <summary>The gate stands open: its passage is walkable.</summary>
        public static bool Passable(Structure st) => st != null && (st.Broken || st.Open);

        private void StepGates(float dt)
        {
            foreach (var st in Structures)
            {
                if (st.Kind != Fortification.Gate) continue;
                if (st.Broken) { st.Open = false; st.WantOpen = false; st.OpenFrac = 1f; continue; }
                float step = dt / DefenseRules.GateOpenTime;
                if (st.WantOpen)
                {
                    if (st.Open) continue;
                    st.OpenFrac = math.min(1f, st.OpenFrac + step);
                    if (st.OpenFrac >= 1f) SetGateOpen(st, true);
                }
                else if (st.Open || st.OpenFrac > 0f)
                {
                    // shutting: the door comes down, but it cannot close on the men standing in the gateway
                    float next = st.OpenFrac - step;
                    if (next <= 0f)
                    {
                        if (st.Open && !GateClear(st)) { st.OpenFrac = 0.05f; continue; }
                        st.OpenFrac = 0f;
                        if (st.Open) SetGateOpen(st, false);
                    }
                    else st.OpenFrac = next;
                }
            }
        }

        private void SetGateOpen(Structure st, bool open)
        {
            st.Open = open;
            foreach (int c in st.Cells)
            {
                _walk[c] = (byte)(open ? 1 : 0);
                _walkManaged[c] = open;
            }
            GroundChanged();
        }
    }
}
