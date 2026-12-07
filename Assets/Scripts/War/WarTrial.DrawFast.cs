using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// Drawing tens of thousands of soldiers: one pass over them into a bucket per side and look (not a pass per
    /// look), only those the camera can see (its footprint on the ground), without shadows when a crowd is in
    /// view; the fallen built once (they do not move) and culled the same way. Numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>More soldiers than this in view: they cast no shadows (the shadow pass would draw them all again).</summary>
        private const int ShadowSoldierLimit = 4000;
        /// <summary>Cells around the camera's footprint still drawn (men at the edge of the screen, their height).</summary>
        private const float ViewMargin = 8f;
        /// <summary>The farthest (cells) a camera ray counts when it does not reach the ground (looking at the horizon).</summary>
        private const float ViewFar = 900f;
        /// <summary>Most simulation steps a frame; past it the battle slows down instead of the frame rate collapsing.</summary>
        private const int MaxStepsPerFrame = 3;
        /// <summary>
        /// Soldiers and townsfolk are drawn larger than life (the simulation is not) so a crowd reads as a crowd from
        /// afar: up close (camera at LowFrom) FigureNear, about 2.1 m, so a street and its houses look their size;
        /// pulled back (LowFull) FigureFar, about 3 m, as the houses sink (2026-12-05, Yavuz: the men were too tall,
        /// 1.5 everywhere).
        /// </summary>
        private const float FigureNear = 1.1f, FigureFar = 1.6f;

        private float FigureScale => _farCam == null ? FigureNear
            : math.lerp(FigureNear, FigureFar, math.saturate((_farCam.distance - LowFrom) / (LowFull - LowFrom)));

        private Matrix4x4[][] _bucket;
        private int[] _bucketCount;
        private WarSim _corpseSim;
        private int _corpseSeen;
        private readonly List<Matrix4x4>[] _corpseMat = { new List<Matrix4x4>(), new List<Matrix4x4>() };
        private readonly List<float2>[] _corpsePos = { new List<float2>(), new List<float2>() };
        private Matrix4x4[] _corpseBatch = new Matrix4x4[1024];

        /// <summary>The part of the map (cells) the camera sees, a margin around it; the whole map without a camera.</summary>
        private void ViewRect(out float2 lo, out float2 hi)
        {
            lo = 0f;
            hi = new float2(_w, _w);
            var cam = Camera.main;
            if (cam == null) return;
            var mn = new float2(float.MaxValue);
            var mx = new float2(float.MinValue);
            var corners = new[] { new Vector3(0f, 0f), new Vector3(1f, 0f), new Vector3(0f, 1f), new Vector3(1f, 1f), new Vector3(0.5f, 0.5f) };
            foreach (var v in corners)
            {
                var ray = cam.ViewportPointToRay(v);
                Vector3 hit;
                if (ray.direction.y < -1e-4f)
                {
                    float t = -ray.origin.y / ray.direction.y;
                    hit = ray.origin + ray.direction * math.min(t, ViewFar);
                }
                else hit = ray.origin + ray.direction * ViewFar;
                var m = new float2(hit.x - _worldOff.x, hit.z - _worldOff.z);
                mn = math.min(mn, m);
                mx = math.max(mx, m);
            }
            // the camera's own spot too (looking steeply down from above it)
            var c = new float2(cam.transform.position.x - _worldOff.x, cam.transform.position.z - _worldOff.z);
            mn = math.min(mn, c);
            mx = math.max(mx, c);
            lo = mn - ViewMargin;
            hi = mx + ViewMargin;
        }

        /// <summary>All the soldiers in view, one pass, a bucket per side and look; instanced draws per bucket.</summary>
        private void DrawSoldiers(RenderParams rp, float now)
        {
            int looks = SoldierMeshes.Looks;
            int n = _sim.Count;
            if (_bucket == null || _bucket.Length != 2 * looks || _bucket[0].Length < n)
            {
                _bucket = new Matrix4x4[2 * looks][];
                for (int b = 0; b < _bucket.Length; b++) _bucket[b] = new Matrix4x4[math.max(1, n)];
                _bucketCount = new int[2 * looks];
            }
            for (int b = 0; b < _bucketCount.Length; b++) _bucketCount[b] = 0;
            ViewRect(out var lo, out var hi);
            var pos = _sim.Pos;
            var vel = _sim.Vel;
            var alive = _sim.Alive;
            var teamOf = _sim.Team;
            var typeOf = _sim.Type;
            var regOf = _sim.Reg;
            var free = _sim.Free;
            var onWall = _sim.OnWall;
            var attackCd = _sim.AttackCd;
            int shown = 0;
            for (int i = 0; i < n; i++)
            {
                if (alive[i] == 0) continue;
                var p = pos[i];
                if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y) continue; // off screen
                var type = (UnitType)typeOf[i];
                if (UnitStats.IsEngine(type)) continue; // crews are under the shed / inside the tower / at the winch
                var reg = _sim.Regiments[regOf[i]];
                if (!InSight(reg)) continue; // out of our sight (WarTrial.Fog)
                bool fighting = free[i] == 1 || reg.Engaged;
                var look = type == UnitType.Shield ? SoldierMeshes.Look.Shield
                    : type == UnitType.Archer ? SoldierMeshes.Look.Archer
                    : type == UnitType.Cavalry ? SoldierMeshes.Look.Cavalry
                    : type == UnitType.Militia ? SoldierMeshes.Look.Militia
                    : (reg.Order == RegimentOrder.Hold || fighting ? SoldierMeshes.Look.SpearLevel : SoldierMeshes.Look.SpearUp);
                var v = vel[i];
                float speed = math.length(v);
                var f = speed > 0.55f ? v / speed : reg.Facing;
                float flight = _sim.FlightHeight(i); // on the stairs up (or down) the wall
                if (flight >= 0f) f = _sim.FlightFacing(i);
                else if (reg.Wavering && speed <= 0.55f)
                {
                    // wavering: the men look back over their shoulders, now one way, now the other (the sign to see)
                    float a = Mathf.Sin(now * 1.3f + i * 2.3f);
                    a = Mathf.Sign(a) * Mathf.Pow(Mathf.Abs(a), 0.4f) * 1.9f; // most of the time turned well away
                    float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                    f = new float2(f.x * ca - f.y * sa, f.x * sa + f.y * ca);
                }
                var fwd = new Vector3(f.x, 0f, f.y);
                // a step's bob while walking, a short lunge when striking
                bool horse = type == UnitType.Cavalry;
                float y = speed > 0.3f ? Mathf.Abs(Mathf.Sin(now * (horse ? 7f : 10f) + i * 1.7f)) * (horse ? 0.05f : 0.03f) : 0f;
                if (onWall[i] == 1) y = _sim.WallHeight(p);
                else if (flight >= 0f) y = flight;
                else { float bh = _sim.BridgeHeight(p); if (bh > 0f) y += bh; }
                float lunge = fighting && attackCd[i] > UnitStats.For(type).AttackCooldown * 0.75f ? 0.07f : 0f;
                var at = new Vector3(p.x + _worldOff.x, y, p.y + _worldOff.z) + fwd * lunge;
                int b = teamOf[i] * looks + (int)look;
                _bucket[b][_bucketCount[b]++] = Matrix4x4.TRS(at, Quaternion.LookRotation(fwd), Vector3.one * FigureScale);
                shown++;
            }
            var rpMen = rp;
            if (shown > ShadowSoldierLimit) rpMen.shadowCastingMode = ShadowCastingMode.Off;
            for (int b = 0; b < _bucket.Length; b++)
            {
                int count = _bucketCount[b];
                for (int start = 0; start < count; start += 1023)
                    Graphics.RenderMeshInstanced(rpMen, _soldierMesh[b / looks, b % looks], 0, _bucket[b], math.min(1023, count - start), start);
            }
        }

        /// <summary>The fallen: their matrices made once as they fall, drawn when in view.</summary>
        private void DrawCorpses()
        {
            if (_corpseSim != _sim)
            {
                _corpseSim = _sim;
                _corpseSeen = 0;
                for (int t = 0; t < 2; t++) { _corpseMat[t].Clear(); _corpsePos[t].Clear(); }
            }
            var all = _sim.Corpses;
            for (; _corpseSeen < all.Count; _corpseSeen++)
            {
                var c = all[_corpseSeen];
                float ang = (_corpseSeen * 137.5f) % 360f;
                _corpseMat[c.team].Add(Matrix4x4.TRS(new Vector3(c.pos.x + _worldOff.x, 0f, c.pos.y + _worldOff.z), Quaternion.Euler(0f, ang, 0f), Vector3.one * FigureScale));
                _corpsePos[c.team].Add(c.pos);
            }
            ViewRect(out var lo, out var hi);
            var rpDead = new RenderParams(_soldierMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            for (int t = 0; t < 2; t++)
            {
                var mesh = _soldierMesh[t, (int)SoldierMeshes.Look.Fallen];
                var mats = _corpseMat[t];
                var ps = _corpsePos[t];
                int k = 0;
                for (int i = 0; i < mats.Count; i++)
                {
                    var p = ps[i];
                    if (p.x < lo.x || p.y < lo.y || p.x > hi.x || p.y > hi.y) continue;
                    _corpseBatch[k++] = mats[i];
                    if (k == 1023) { Graphics.RenderMeshInstanced(rpDead, mesh, 0, _corpseBatch, k); k = 0; }
                }
                if (k > 0) Graphics.RenderMeshInstanced(rpDead, mesh, 0, _corpseBatch, k);
            }
        }
    }
}
