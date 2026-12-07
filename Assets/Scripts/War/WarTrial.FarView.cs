using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// The far view: zoomed out, thousands of little men read as a grain, not as regiments. So as the camera pulls
    /// back each regiment gets a wash of its side's colour on the ground under its men and a banner over it, which
    /// grow stronger the farther out the camera is; up close they are gone and only the men are seen. Only drawing:
    /// the battle itself does not change.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Camera distance (world units) where the far view starts to show, and where it is at full strength.</summary>
        private const float FarFrom = 80f, FarFull = 140f;
        /// <summary>The side of the coloured square under each man at full strength (cells; men stand ~0.5 apart).</summary>
        private const float FarTile = 0.95f;
        /// <summary>Houses drawn lower when zoomed out: full height up to LowFrom, LowTo of it from LowFull.</summary>
        private const float LowFrom = 40f, LowFull = 110f, LowTo = 0.3f;

        private Material[] _farWash;
        private Material[] _farFlag;
        private Material _farPole;
        private StrategyCameraController _farCam;

        private void DrawFarView()
        {
            if (_farCam == null) _farCam = FindAnyObjectByType<StrategyCameraController>();
            if (_farCam == null || _cube == null) return;
            // the houses sink as the camera pulls back: from LowFrom to LowFull they go down to LowTo of their
            // height, so the walls and the men stand out of the town (up close the street is as built)
            CityView.HeightScale = math.lerp(1f, LowTo, math.saturate((_farCam.distance - LowFrom) / (LowFull - LowFrom)));
            float fade = math.saturate((_farCam.distance - FarFrom) / (FarFull - FarFrom));
            if (fade <= 0.01f) return;
            if (_farWash == null)
            {
                _farWash = new Material[2];
                _farFlag = new Material[2];
                for (int t = 0; t < 2; t++)
                {
                    _farWash[t] = MaterialFactory.Instance(MaterialFactory.Unlit(Color.Lerp(TeamColor[t], Color.white, 0.22f)));
                    _farWash[t].enableInstancing = true; // drawn with RenderMeshInstanced
                    _farFlag[t] = MaterialFactory.Instance(MaterialFactory.Lit(Color.Lerp(TeamColor[t], Color.white, 0.12f)));
                }
                _farPole = MaterialFactory.Instance(MaterialFactory.Lit(new Color(0.3f, 0.22f, 0.14f)));
            }
            var rpFlag = new RenderParams[2];
            for (int t = 0; t < 2; t++)
            {
                rpFlag[t] = new RenderParams(_farFlag[t]) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            }
            var rpPole = new RenderParams(_farPole) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            // the banner grows with the distance so it stays about the same size on screen
            float flagH = (2f + _farCam.distance * 0.06f) * fade;
            DrawFarTiles(fade);
            var pos = _sim.Pos;
            var alive = _sim.Alive;
            foreach (var r in _sim.Regiments)
            {
                if (r.Alive == 0 || r.Climbed || r.Watch || !InSight(r)) continue; // the men on the walls stand along them, not in a block
                var f = math.normalizesafe(r.Facing, new float2(0f, 1f));
                var right = new float2(f.y, -f.x);
                var c = r.Centroid;
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                int n = 0;
                foreach (int i in r.Members)
                {
                    if (alive[i] == 0) continue;
                    var d = pos[i] - c;
                    float x = math.dot(d, right), z = math.dot(d, f);
                    x0 = math.min(x0, x);
                    x1 = math.max(x1, x);
                    z0 = math.min(z0, z);
                    z1 = math.max(z1, z);
                    n++;
                }
                if (n == 0) continue;
                var fw = new Vector3(f.x, 0f, f.y);
                var rot = Quaternion.LookRotation(fw);
                // the banner: a pole at the front's middle and a flag across it
                var foot = c + f * z1;
                var top = new Vector3(foot.x, flagH, foot.y);
                Graphics.RenderMesh(rpPole, _cube, 0, _toWorld * Matrix4x4.TRS(new Vector3(foot.x, flagH * 0.5f, foot.y), rot, new Vector3(0.12f, flagH, 0.12f) * math.max(1f, flagH * 0.12f)));
                var side = new Vector3(right.x, 0f, right.y);
                float fl = flagH * 0.42f;
                Graphics.RenderMesh(rpFlag[r.Team], _cube, 0, _toWorld * Matrix4x4.TRS(top - Vector3.up * fl * 0.35f + side * fl * 0.5f, rot, new Vector3(fl, fl * 0.62f, 0.08f * math.max(1f, flagH * 0.12f))));
            }
        }

        private Matrix4x4[][] _farTiles;
        private int[] _farTileCount;

        /// <summary>
        /// A square of the side's colour on the ground under every man (in view, not on a wall), growing with the
        /// distance: the men of a regiment run together into one patch of colour, in the shape they really stand in
        /// (a column round a corner, a crowd in a square), not a box drawn round them.
        /// </summary>
        private void DrawFarTiles(float fade)
        {
            int n = _sim.Count;
            if (_farTiles == null || _farTiles[0].Length < n)
            {
                _farTiles = new[] { new Matrix4x4[math.max(1, n)], new Matrix4x4[math.max(1, n)] };
                _farTileCount = new int[2];
            }
            _farTileCount[0] = _farTileCount[1] = 0;
            ViewRect(out var lo, out var hi);
            var pos = _sim.Pos;
            var alive = _sim.Alive;
            var onWall = _sim.OnWall;
            var team = _sim.Team;
            var type = _sim.Type;
            var size = new Vector3(FarTile * fade, 0.02f, FarTile * fade);
            var rot = Quaternion.identity;
            for (int i = 0; i < n; i++)
            {
                if (alive[i] == 0 || onWall[i] == 1) continue;
                var p = pos[i];
                if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y) continue;
                if (UnitStats.IsEngine((UnitType)type[i])) continue;
                int t = team[i];
                if (t != _player && !InSight(_sim.Regiments[_sim.Reg[i]])) continue; // out of our sight (WarTrial.Fog)
                _farTiles[t][_farTileCount[t]++] = Matrix4x4.TRS(new Vector3(p.x + _worldOff.x, 0.03f, p.y + _worldOff.z), rot, size);
            }
            for (int t = 0; t < 2; t++)
            {
                var rp = new RenderParams(_farWash[t]) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                for (int start = 0; start < _farTileCount[t]; start += 1023)
                    Graphics.RenderMeshInstanced(rp, _cube, 0, _farTiles[t], math.min(1023, _farTileCount[t] - start), start);
            }
        }

        private void DestroyFarView()
        {
            CityView.HeightScale = 1f;
            if (_farWash != null)
                for (int t = 0; t < 2; t++)
                {
                    Destroy(_farWash[t]);
                    Destroy(_farFlag[t]);
                }
            if (_farPole != null) Destroy(_farPole);
            _farWash = null;
            _farFlag = null;
            _farPole = null;
        }
    }
}
