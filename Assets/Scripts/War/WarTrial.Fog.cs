using HordeSimulator.Map;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>
    /// The fog of war on screen (WarSim.Vision): enemy regiments out of our sight are not drawn; a faded banner
    /// with a question mark stands where one was last seen, for two minutes.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Dev: everything seen (the old battle).</summary>
        public static bool DevNoFog;
        /// <summary>Seconds a regiment's last-seen banner stays.</summary>
        private const float GhostFor = 120f;

        private void SetupFog(bool[] walk)
        {
            _sim.Fog = !DevNoFog;
            // the houses block sight (those cleared away out in the country are open ground: walkable)
            var opaque = new bool[_w * _w];
            for (int i = 0; i < opaque.Length; i++)
                opaque[i] = !walk[i] && (CellType)_city.Cells[i] == CellType.Building;
            _sim.Opaque = opaque;
        }

        /// <summary>Trees this near (cells) are counted for a cell; this many make it a wood (lone trees do not hide anyone).</summary>
        private const int WoodReach = 3, WoodTrees = 3;

        /// <summary>The woods of the country (the decor's trees, or the generated ones) as cover for the sim.</summary>
        private void SetupCover()
        {
            var props = _decor != null ? _decor.props : _sceneryAuto;
            if (props == null || _sim == null) return;
            var trees = new int[_w * _w];
            foreach (var pr in props)
            {
                if (pr.kind != 0) continue;
                int x = Mathf.FloorToInt(pr.x), z = Mathf.FloorToInt(pr.z);
                if (x >= 0 && z >= 0 && x < _w && z < _w) trees[z * _w + x]++;
            }
            var cover = new bool[_w * _w];
            int woods = 0;
            for (int z = 0; z < _w; z++)
            for (int x = 0; x < _w; x++)
            {
                int n = 0;
                for (int dz = -WoodReach; dz <= WoodReach && n < WoodTrees; dz++)
                for (int dx = -WoodReach; dx <= WoodReach; dx++)
                {
                    int xx = x + dx, zz = z + dz;
                    if (xx < 0 || zz < 0 || xx >= _w || zz >= _w) continue;
                    n += trees[zz * _w + xx];
                }
                if (n >= WoodTrees) { cover[z * _w + x] = true; woods++; }
            }
            _sim.Cover = woods > 0 ? cover : null;
        }

        // ---- the unseen ground shaded on the map (2026-12-07, Yavuz: "show where we cannot see, half see-through")

        /// <summary>Cells per square of the sight map; seconds between its updates; how strongly unseen ground is shaded (0..1).</summary>
        private const int FogBlock = 2;
        private const float FogEvery = 0.5f, FogShade = 1f;
        private static readonly int FogTexId = Shader.PropertyToID("_HordeFogTex"), FogParamsId = Shader.PropertyToID("_HordeFogParams");
        private byte[] _fogMap;
        private Texture2D _fogTex;
        private float _fogNext = -1f;
        private int _fogTeam = -1;

        /// <summary>
        /// The ground our side does not see now is drawn darker and greyer (the ground, houses and walls shaders
        /// read it: HordeCityGround, HordeInkLit); the map stays readable under it.
        /// </summary>
        private void UpdateFogMap()
        {
            if (_sim == null || !_sim.Fog) { ClearFogMap(); return; }
            if (Time.unscaledTime < _fogNext && _fogTeam == _player) return;
            _fogNext = Time.unscaledTime + FogEvery;
            _fogTeam = _player;
            int mw = (_w + FogBlock - 1) / FogBlock;
            if (_fogMap == null || _fogMap.Length != mw * mw) _fogMap = new byte[mw * mw];
            if (_fogTex == null || _fogTex.width != mw)
            {
                if (_fogTex != null) Destroy(_fogTex);
                _fogTex = new Texture2D(mw, mw, TextureFormat.R8, false, true)
                {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, name = "WarFog"
                };
            }
            _sim.SightMap(_player, _fogMap, FogBlock);
            for (int i = 0; i < _fogMap.Length; i++) _fogMap[i] = _fogMap[i] != 0 ? (byte)255 : (byte)0;
            _fogTex.SetPixelData(_fogMap, 0);
            _fogTex.Apply(false);
            Shader.SetGlobalTexture(FogTexId, _fogTex);
            // world to cell: + the window corner; to the texture: / its span in cells
            Shader.SetGlobalVector(FogParamsId, new Vector4(1f / (mw * FogBlock), _wmin.x, _wmin.y, FogShade));
        }

        private void ClearFogMap()
        {
            Shader.SetGlobalVector(FogParamsId, Vector4.zero);
            if (_fogTex != null) Destroy(_fogTex);
            _fogTex = null;
            _fogMap = null;
            _fogTeam = -1;
        }

        /// <summary>Do we see it? (Ours: always.)</summary>
        private bool InSight(Regiment r) => r.Team == _player || _sim.Sees(_player, r);

        /// <summary>Where an enemy regiment out of sight was last seen: its kind, a question mark, how long ago.</summary>
        private void GhostBanner(Camera cam, Regiment r)
        {
            if (!_sim.LastSeen(_player, r, out var at, out var when)) return;
            float ago = _sim.Time - when;
            if (ago > GhostFor) return;
            var s = cam.WorldToScreenPoint(_worldOff + new Vector3(at.x, 3f, at.y));
            if (s.z <= 0f) return;
            var rect = Unclutter(new Rect(s.x / _gui - 52f, (Screen.height - s.y) / _gui - 12f, 104f, 22f));
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.75f, 0.3f, ago / GhostFor));
            _banner.normal.background = r.Team == 0 ? _blueTex : _redTex;
            GUI.Box(rect, $"{UnitStats.ShortTr(r.Type)} ? · {Mathf.FloorToInt(ago)} sn", _banner);
            GUI.color = old;
            Remember(rect);
        }
    }
}
