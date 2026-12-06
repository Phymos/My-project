using System.Collections.Generic;
using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// What the siege does to things, drawn (2026-12-06, Yavuz; looks only): wall and tower cells hit by stones
    /// show it (cracks on their open faces, stones fallen at their foot, more the worse they are), and an engine
    /// whose crew is gone burns where it stood (a sally at the catapults), then smoulders.
    /// </summary>
    public partial class WarTrial
    {
        private Material _crackMat, _rubbleMat, _rubbleDarkMat, _fireMat, _emberMat, _smokeMat, _wreckMat;
        private readonly List<Matrix4x4> _crackM = new List<Matrix4x4>(), _rubbleM = new List<Matrix4x4>(), _rubbleDarkM = new List<Matrix4x4>();
        private readonly Dictionary<int, float> _wreckSince = new Dictionary<int, float>();
        private static readonly int2[] Sides = { new int2(1, 0), new int2(-1, 0), new int2(0, 1), new int2(0, -1) };

        private void SiegeworkMaterials()
        {
            if (_crackMat != null) return;
            if (_cubeMesh == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _cubeMesh = go.GetComponent<MeshFilter>().sharedMesh;
                Destroy(go);
            }
            if (_ballMesh == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _ballMesh = go.GetComponent<MeshFilter>().sharedMesh;
                Destroy(go);
            }
            _crackMat = Instanced(MaterialFactory.Unlit(new Color(0.16f, 0.13f, 0.11f)));
            _rubbleMat = Instanced(MaterialFactory.Unlit(new Color(0.62f, 0.59f, 0.54f)));
            _rubbleDarkMat = Instanced(MaterialFactory.Unlit(new Color(0.45f, 0.42f, 0.38f)));
            _fireMat = Instanced(MaterialFactory.Unlit(new Color(1f, 0.55f, 0.12f)));
            _emberMat = Instanced(MaterialFactory.Unlit(new Color(1f, 0.85f, 0.3f)));
            _smokeMat = Instanced(MaterialFactory.Unlit(new Color(0.3f, 0.29f, 0.28f)));
            _wreckMat = Instanced(MaterialFactory.Unlit(new Color(0.17f, 0.13f, 0.1f)));
        }

        /// <summary>Stone damage on the walls: cracks on the open faces, fallen stones at the foot.</summary>
        private void DrawWallDamage()
        {
            if (_sim == null || _sim.DamagedCells.Count == 0) return;
            SiegeworkMaterials();
            _crackM.Clear();
            _rubbleM.Clear();
            _rubbleDarkM.Clear();
            foreach (int c in _sim.DamagedCells)
            {
                if (_sim.IsBreached(c)) continue; // a heap of rubble already (WarTrial.Debris)
                float left = _sim.WallLeft(c);
                if (left > 0.92f) continue;
                float hurt = 1f - left;                                  // 0..1
                var mid = new float2(c % _w + 0.5f, c / _w + 0.5f);
                float h = _sim.WallHeight(mid);
                if (h <= 0f) continue;
                var rnd = new Unity.Mathematics.Random((uint)(c * 7919 + 17) | 1u);
                int cracks = hurt > 0.6f ? 3 : hurt > 0.3f ? 2 : 1;
                foreach (var sd in Sides)
                {
                    var n = mid + (float2)sd;
                    if (_sim.WallHeight(n) > 0f) continue; // a face against more wall: not seen
                    var dir = new Vector3(sd.x, 0f, sd.y);
                    var along = new Vector3(-sd.y, 0f, sd.x);
                    var face = new Vector3(mid.x, 0f, mid.y) + dir * 0.505f;
                    var look = Quaternion.LookRotation(dir);
                    // the face knocked about: a patch of broken stone showing (darker, wider and taller the worse)
                    float pw = 0.55f + 0.4f * hurt, ph = h * (0.22f + 0.5f * hurt);
                    _rubbleDarkM.Add(_toWorld * Matrix4x4.TRS(face + along * rnd.NextFloat(-0.15f, 0.15f) + Vector3.up * (h - ph * 0.5f - 0.1f), look, new Vector3(pw, ph, 0.04f)));
                    // cracks: dark jagged lines down the face, longer the worse
                    for (int k = 0; k < cracks; k++)
                    {
                        float len = h * rnd.NextFloat(0.3f, 0.45f + 0.4f * hurt);
                        float top = h - rnd.NextFloat(0f, 0.25f) * h;
                        float x = rnd.NextFloat(-0.35f, 0.35f);
                        float lean = rnd.NextFloat(-28f, 28f);
                        // two segments with a kink
                        var a = face + dir * 0.012f + along * x + Vector3.up * (top - len * 0.25f);
                        _crackM.Add(_toWorld * Matrix4x4.TRS(a, look * Quaternion.Euler(0f, 0f, lean), new Vector3(0.1f + 0.08f * hurt, len * 0.5f, 0.03f)));
                        var b = a + along * (Mathf.Sin(lean * Mathf.Deg2Rad) * len * 0.25f) - Vector3.up * len * 0.45f;
                        _crackM.Add(_toWorld * Matrix4x4.TRS(b, look * Quaternion.Euler(0f, 0f, -lean * 0.7f), new Vector3(0.09f + 0.07f * hurt, len * 0.45f, 0.03f)));
                    }
                    // a bite out of the top edge once it is badly hurt
                    if (hurt > 0.45f)
                        _crackM.Add(_toWorld * Matrix4x4.TRS(face + along * rnd.NextFloat(-0.3f, 0.3f) + Vector3.up * (h - 0.12f), look,
                                                             new Vector3(0.35f + 0.3f * hurt, 0.26f, 0.05f)));
                    // stones fallen at the foot of the face
                    int stones = 2 + (int)(hurt * 9f);
                    for (int k = 0; k < stones; k++)
                    {
                        float s = rnd.NextFloat(0.18f, 0.32f + 0.25f * hurt);
                        var p = face + dir * rnd.NextFloat(0.15f, 0.6f + 1.2f * hurt) + along * rnd.NextFloat(-0.6f, 0.6f);
                        p.y = s * 0.4f;
                        var m = _toWorld * Matrix4x4.TRS(p, Quaternion.Euler(rnd.NextFloat(0f, 40f), rnd.NextFloat(0f, 360f), rnd.NextFloat(0f, 40f)),
                                                         new Vector3(s, s * 0.75f, s * rnd.NextFloat(0.8f, 1.3f)));
                        (k % 3 == 0 ? _rubbleDarkM : _rubbleM).Add(m);
                    }
                }
            }
            Instances(_crackMat, _crackM, false);
            Instances(_rubbleMat, _rubbleM, true);
            Instances(_rubbleDarkMat, _rubbleDarkM, true);
        }

        private void Instances(Material mat, List<Matrix4x4> list, bool shadows)
        {
            if (list.Count == 0) return;
            var rp = new RenderParams(mat) { shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off };
            for (int i = 0; i < list.Count; i += 1023)
                Graphics.RenderMeshInstanced(rp, _cubeMesh, 0, list, math.min(1023, list.Count - i), i);
        }

        /// <summary>Engines with no crew left: a charred wreck, burning for a while, then smouldering.</summary>
        private void DrawWreckage()
        {
            if (_sim == null) return;
            SiegeworkMaterials();
            var wreck = new RenderParams(_wreckMat) { shadowCastingMode = ShadowCastingMode.On };
            var fire = new RenderParams(_fireMat) { shadowCastingMode = ShadowCastingMode.Off };
            var ember = new RenderParams(_emberMat) { shadowCastingMode = ShadowCastingMode.Off };
            var smoke = new RenderParams(_smokeMat) { shadowCastingMode = ShadowCastingMode.Off };
            foreach (var r in _sim.Regiments)
            {
                if (r.Alive > 0 || r.Initial == 0) continue;
                bool catapult = r.Type == UnitType.Catapult, ram = r.Type == UnitType.Ram;
                if (!catapult && !ram && !(r.Type == UnitType.SiegeTower && !r.Docked)) continue;
                if (!_wreckSince.TryGetValue(r.Id, out var since)) _wreckSince[r.Id] = since = _sim.Time;
                float t = _sim.Time - since;
                var f = new Vector3(r.Facing.x, 0f, r.Facing.y);
                var rot = Quaternion.LookRotation(f);
                var at = new Vector3(r.Anchor.x, 0f, r.Anchor.y);
                // the charred frame: a sagging beam pile (bigger for a tower)
                float size = r.Type == UnitType.SiegeTower ? 2.2f : 1.3f;
                Graphics.RenderMesh(wreck, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(at + Vector3.up * 0.25f * size, rot * Quaternion.Euler(0f, 0f, 9f), new Vector3(1.6f, 0.5f, 2.2f) * size));
                Graphics.RenderMesh(wreck, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(at + Vector3.up * 0.7f * size, rot * Quaternion.Euler(-35f, 20f, 0f), new Vector3(0.22f, 0.22f, 3f) * size));
                Graphics.RenderMesh(wreck, _cubeMesh, 0, _toWorld * Matrix4x4.TRS(at + Vector3.up * 0.6f * size, rot * Quaternion.Euler(25f, -50f, 10f), new Vector3(0.2f, 0.2f, 2.4f) * size));
                // flames: a minute strong, then dying down to embers over two more
                float burn = t < 60f ? 1f : math.saturate(1f - (t - 60f) / 120f);
                uint seed = (uint)(r.Id * 977 + 3);
                if (burn > 0f)
                    for (int k = 0; k < 10; k++)
                    {
                        float u = (Time.time * 1.3f + k * 0.1f) % 1f;            // each tongue's life
                        float a = k * 2.4f + seed;
                        float d = 0.6f * size * ((k * 37 % 10) / 10f);
                        var p = at + new Vector3(Mathf.Cos(a) * d, 0.3f + u * 1.8f * size * burn, Mathf.Sin(a) * d);
                        float s = (0.7f - 0.55f * u) * size * burn * (0.8f + 0.2f * Mathf.Sin(Time.time * 17f + k));
                        if (s < 0.04f) continue;
                        Graphics.RenderMesh(k % 3 == 0 ? ember : fire, _ballMesh, 0, _toWorld * Matrix4x4.TRS(p, Quaternion.identity, new Vector3(s, s * 1.5f, s)));
                    }
                // smoke: a column leaning with the wind, thinner as the fire dies (gone after ~4 minutes)
                float puff = t < 60f ? 1f : math.saturate(1f - (t - 60f) / 180f);
                if (puff <= 0f) continue;
                for (int k = 0; k < 14; k++)
                {
                    float u = (Time.time * 0.22f + k / 14f) % 1f;
                    var p = at + new Vector3(u * 3.5f + Mathf.Sin(k * 1.7f) * 0.5f, 1.5f + u * 11f * size * 0.6f, u * 1.5f + Mathf.Cos(k * 2.3f) * 0.5f);
                    float s = (0.6f + 2.2f * u) * (1f - u * u) * puff * size * 0.8f;
                    if (s < 0.05f) continue;
                    Graphics.RenderMesh(smoke, _ballMesh, 0, _toWorld * Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * s));
                }
            }
        }
    }
}
