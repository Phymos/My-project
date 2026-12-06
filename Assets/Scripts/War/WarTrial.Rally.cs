using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// The player's rally point (WarSim.Rally): T puts it under the cursor (T on it again takes it away); a tall
    /// banner in the side's colour marks it, with its name over it. Broken regiments run there, pull themselves
    /// together sooner and stand there.
    /// </summary>
    public partial class WarTrial
    {
        private Mesh _cubeMesh;
        private Material _poleMat, _rallyFlagMat;

        /// <summary>T: the rally point under the cursor; on the one already there: gone.</summary>
        private void RallyKey()
        {
            var mouse = Mouse.current;
            if (mouse == null || !GroundPoint(mouse.position.ReadValue(), out var p))
            {
                Toast("Toplanma noktası: imleci yere getirip T'ye bas");
                return;
            }
            if (_sim.RallyPoint(_player, out var at) && math.distance(at, p) < 6f)
            {
                _sim.ClearRallyPoint(_player);
                Toast("Toplanma noktası kaldırıldı: kaçanlar yine geldikleri yere koşar");
                return;
            }
            _sim.SetRallyPoint(_player, p);
            Toast("Toplanma noktası kondu: kaçan bölükler buraya koşar, burada daha çabuk toparlanır");
        }

        /// <summary>The banner on its pole.</summary>
        private void DrawRally()
        {
            if (_sim == null || !_sim.RallyPoint(_player, out var at)) return;
            if (_cubeMesh == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _cubeMesh = go.GetComponent<MeshFilter>().sharedMesh;
                Destroy(go);
            }
            if (_poleMat == null) _poleMat = Instanced(MaterialFactory.Unlit(new Color(0.28f, 0.2f, 0.12f)));
            if (_rallyFlagMat == null) _rallyFlagMat = Instanced(MaterialFactory.Unlit(TeamColor[_player] * 1.15f));
            var pole = new RenderParams(_poleMat) { shadowCastingMode = ShadowCastingMode.On };
            var flag = new RenderParams(_rallyFlagMat) { shadowCastingMode = ShadowCastingMode.On };
            const float H = 7f;
            Graphics.RenderMesh(pole, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(at.x, H * 0.5f, at.y), Quaternion.identity, new Vector3(0.22f, H, 0.22f)));
            // the cloth, stirring a little
            float wave = Mathf.Sin(Time.time * 2.2f) * 6f;
            var rot = Quaternion.Euler(0f, wave, 0f);
            Graphics.RenderMesh(flag, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(at.x, H - 1.1f, at.y) + rot * new Vector3(1.4f, 0f, 0f), rot, new Vector3(2.8f, 1.8f, 0.08f)));
            // the cross-bar and a stone at its foot
            Graphics.RenderMesh(pole, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(at.x, H - 0.15f, at.y) + rot * new Vector3(1.4f, 0f, 0f), rot, new Vector3(3f, 0.14f, 0.14f)));
            Graphics.RenderMesh(pole, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(new Vector3(at.x, 0.2f, at.y), Quaternion.Euler(0f, 30f, 0f), new Vector3(1f, 0.4f, 1f)));
        }

        /// <summary>Its name over it.</summary>
        private void RallyLabel(Camera cam)
        {
            if (cam == null || !_sim.RallyPoint(_player, out var at)) return;
            var s = cam.WorldToScreenPoint(_worldOff + new Vector3(at.x, 8.5f, at.y));
            if (s.z <= 0f) return;
            var rect = new Rect(s.x / _gui - 70f, (Screen.height - s.y) / _gui - 10f, 140f, 20f);
            _banner.normal.background = _player == 0 ? _blueTex : _redTex;
            GUI.Box(rect, "Toplanma noktası", _banner);
            _banner.normal.background = null;
        }
    }
}
