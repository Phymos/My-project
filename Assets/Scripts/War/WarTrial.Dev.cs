#if UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>
    /// Editor-only automation of the battle trial, for looking at it without a person at the keys: load a bundled
    /// city, start the trial (both sides on the AI if asked), point the camera and save screenshots, dump the
    /// regiments. Driven from editor scripts (unity-mcp): WarTrial.DevRun(...) in play mode, then poll DevStatus.
    /// Not in builds.
    /// </summary>
    public partial class WarTrial
    {
        public static string DevStatus = "idle";
        /// <summary>No panels or banners on screen (for screenshots).</summary>
        public static bool DevHideGui;
        private static WarDevDriver _dev;

        /// <summary>In play mode: load the bundled city `id`, start the trial; both sides AI if `aiBoth`; speed index 0..2.</summary>
        public static void DevRun(string id = "rothenburg", bool aiBoth = true, int speed = 2, bool maximize = true)
        {
            if (maximize) DevMaximize(true);
            if (_dev == null) _dev = new GameObject("WarDev").AddComponent<WarDevDriver>();
            _dev.Begin(id, aiBoth, speed);
        }

        /// <summary>Queue a screenshot: the camera looking at a map point (cells) from `distance`, `pitch` and `yaw` (degrees).</summary>
        public static void DevShot(string path, float2 focus, float distance, float pitch, float yaw)
        {
            if (_dev == null) _dev = new GameObject("WarDev").AddComponent<WarDevDriver>();
            _dev.Shots.Enqueue((path, focus, distance, pitch, yaw));
        }

        /// <summary>Screenshots with the labels and panels on.</summary>
        public static bool DevShotGui;

        /// <summary>Look at the battle as this side (its fog of war, WarSim.Vision): view only, the AI stays as it is.</summary>
        public static void DevView(int team) { var t = DevTrial; if (t != null) t._player = team; }

        /// <summary>Maximise (or restore) the Game view: the editor's other windows, the Scene view above all, cost a lot of frame time.</summary>
        public static void DevMaximize(bool on)
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<UnityEditor.EditorWindow>())
                if (w.GetType().Name == "GameView") w.maximized = on;
        }

        /// <summary>Pick one regiment and press the special-move button: "its label -> the news it gave".</summary>
        public static string DevAbility(int reg)
        {
            var t = DevTrial;
            if (t == null || t._sim == null) return "no battle";
            t.ClearSelection();
            t.SelectRegiment(t._sim.Regiments[reg]);
            string label = t.AbilityLabel();
            t.Ability(false);
            return $"{label} -> {t._toast} (now {t.AbilityLabel()})";
        }

        /// <summary>Pick our gate at p (as a click there would), then press O and / or R: "what happened".</summary>
        public static string DevGate(float2 p, bool toggle, bool oil)
        {
            var t = DevTrial;
            if (t == null || t._sim == null) return "no battle";
            t.ClearSelection();
            var g = t.OwnGateAt(p);
            if (g == null) return "no gate of ours there";
            t._selGate = g;
            string said = $"gate {g.Id} label '{t.AbilityLabel()}'";
            if (toggle) { t.ToggleGate(); said += $" | O: {t._toast}"; }
            if (oil) { t.Ability(false); said += $" | R: {t._toast}"; }
            return said;
        }

        /// <summary>Fast-forward the battle (as many steps as fit in `realSeconds`, or to its end) and sum it up.</summary>
        public static string DevMeasure(float realSeconds)
        {
            var sim = DevSim;
            if (sim == null) return "no battle";
            float t0 = Time.realtimeSinceStartup;
            int w = -1;
            while (Time.realtimeSinceStartup - t0 < realSeconds && !sim.Over(out w)) sim.Step(1f / 30f);
            bool over = sim.Over(out w);
            var n = new Dictionary<AlertKind, int>();
            foreach (var a in sim.Alerts) n[a.Kind] = (n.TryGetValue(a.Kind, out var c) ? c : 0) + 1;
            int Of(AlertKind k) => n.TryGetValue(k, out var c) ? c : 0;
            int s0 = 0, s1 = 0;
            foreach (var r in sim.Regiments) if (!UnitStats.IsEngine(r.Type)) { if (r.Team == 0) s0 += r.Initial; else s1 += r.Initial; }
            return $"t={sim.Time:0} over={over} winner={w} withdrawn={sim.Withdrawn[0]}/{sim.Withdrawn[1]} men {s0}/{s1} str {sim.Strength[0]}/{sim.Strength[1]} " +
                   $"loss {sim.Losses[0]}/{sim.Losses[1]} wavering {Of(AlertKind.Wavering)} broke {Of(AlertKind.Broke)} rallied {Of(AlertKind.Rallied)} " +
                   $"oil {Of(AlertKind.Oil)} gates {Of(AlertKind.GateBroken)} breach {Of(AlertKind.Breach)} onwall {Of(AlertKind.EnemyOnWall)} yielded {Of(AlertKind.Yielded)}";
        }

        /// <summary>Open / shut the keys window (F1).</summary>
        public static void DevHelp(bool on) { var t = DevTrial; if (t != null) t._showHelp = on; }

        public static WarTrial DevTrial => FindAnyObjectByType<WarTrial>();
        public static WarSim DevSim => DevTrial != null ? DevTrial._sim : null;
        public static float2 DevWorldOff => DevTrial != null ? new float2(DevTrial._worldOff.x, DevTrial._worldOff.z) : 0f;

        /// <summary>A text dump of the battle: time, strengths, each regiment's kind, men, order, place, role.</summary>
        public static string DevDump()
        {
            var t = DevTrial;
            var sim = DevSim;
            if (t == null || sim == null) return "no battle";
            var sb = new StringBuilder();
            sb.AppendLine($"t={sim.Time:0} player={t._player} ai0={sim.AiTeam[0]} ai1={sim.AiTeam[1]} str {sim.Strength[0]}/{sim.Strength[1]} loss {sim.Losses[0]}/{sim.Losses[1]} civ {sim.CivAlive} (shelter {sim.CivSheltered}, massacre {sim.Massacred})");
            var g = sim.DefendedGate(0);
            if (g != null) sb.AppendLine($"main gate {g.Id} at {g.Center} broken={g.Broken} open={g.Open} hp={g.Hp:0}/{g.MaxHp:0}");
            foreach (var r in sim.Regiments)
            {
                if (r.Alive == 0) continue;
                sb.AppendLine($"#{r.Id} t{r.Team} {r.Type} {r.Alive}/{r.Initial} {r.Order} at ({r.Centroid.x:0},{r.Centroid.y:0}) to ({r.Destination.x:0},{r.Destination.y:0}) role={sim.DefenseRoleOf(r) ?? "-"} wall={r.GarrisonOn}{(r.Climbed ? "^" : "")} charge={r.ChargeTarget}{(r.Watch ? " watch" : "")}{(r.Engaged ? " FIGHT" : "")}");
            }
            return sb.ToString();
        }

        internal void DevStartBattle(bool aiBoth, int speed)
        {
            Begin();
            if (_sim == null) return;
            _paused = false;
            _speedIndex = math.clamp(speed, 0, Speeds.Length - 1);
            if (aiBoth) { _sim.AiTeam[0] = true; _sim.AiTeam[1] = true; }
        }

        internal static bool DevCanStart() => CanStart();
    }

    /// <summary>Runs the editor automation across frames (loading is asynchronous, a screenshot needs a rendered frame).</summary>
    internal class WarDevDriver : MonoBehaviour
    {
        public readonly Queue<(string path, float2 focus, float distance, float pitch, float yaw)> Shots =
            new Queue<(string, float2, float, float, float)>();

        private string _id;
        private bool _aiBoth;
        private int _speed;
        private int _stage; // 0 idle, 1 load map, 2 wait for the map, 3 start the trial
        private int _shotFrame;
        private (string path, float2 focus, float distance, float pitch, float yaw) _shot;
        private (Vector3 focus, float distance, float pitch, float yaw, Vector2 min, Vector2 max)? _saved;

        public void Begin(string id, bool aiBoth, int speed)
        {
            _id = id;
            _aiBoth = aiBoth;
            _speed = speed;
            _stage = 1;
            WarTrial.DevStatus = "loading";
        }

        private void Update()
        {
            switch (_stage)
            {
                case 1:
                {
                    if (!HordeBridge.IsReady) return;
                    var panel = FindAnyObjectByType<MapSelectPanel>();
                    if (panel == null) return;
                    BundledMapEntry entry = null;
                    foreach (var e in BundledMaps.List()) if (e.Id == _id) entry = e;
                    if (entry == null) { WarTrial.DevStatus = "no such map " + _id; _stage = 0; return; }
                    var load = typeof(MapSelectPanel).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance);
                    load.Invoke(panel, new object[] { new MapRequest { BundledId = entry.Id, Lat = entry.Lat, Lon = entry.Lon }, entry.NameTr });
                    _stage = 2;
                    WarTrial.DevStatus = "map loading";
                    return;
                }
                case 2:
                {
                    var panel = FindAnyObjectByType<MapSelectPanel>();
                    if (panel == null) return;
                    var checkedField = typeof(MapSelectPanel).GetField("_checked", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (!(bool)checkedField.GetValue(panel)) return;
                    typeof(MapSelectPanel).GetMethod("StartCity", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(panel, null);
                    _stage = 3;
                    WarTrial.DevStatus = "city starting";
                    return;
                }
                case 3:
                {
                    if (!WarTrial.DevCanStart()) return;
                    var t = WarTrial.DevTrial;
                    if (t == null) return;
                    t.DevStartBattle(_aiBoth, _speed);
                    _stage = 0;
                    WarTrial.DevStatus = "battle";
                    return;
                }
            }
            StepShots();
        }

        /// <summary>One shot every few frames: aim the camera, let it render, save the screen, aim it back.</summary>
        private void StepShots()
        {
            var cam = FindAnyObjectByType<StrategyCameraController>();
            if (cam == null) return;
            if (_shotFrame == 0)
            {
                if (Shots.Count == 0) return;
                _shot = Shots.Dequeue();
                _saved = (cam.focus, cam.distance, cam.pitch, cam.yaw, cam.boundsMin, cam.boundsMax);
                var off = WarTrial.DevWorldOff;
                cam.boundsMin = new Vector2(-100000f, -100000f);
                cam.boundsMax = new Vector2(100000f, 100000f);
                cam.focus = new Vector3(_shot.focus.x + off.x, 0f, _shot.focus.y + off.y);
                cam.distance = _shot.distance;
                cam.pitch = _shot.pitch;
                cam.yaw = _shot.yaw;
                _shotFrame = 1;
                return;
            }
            _shotFrame++;
            if (_shotFrame == 2) WarTrial.DevHideGui = !WarTrial.DevShotGui;
            if (_shotFrame == 6) ScreenCapture.CaptureScreenshot(_shot.path, 2);
            if (_shotFrame == 8) WarTrial.DevHideGui = false;
            if (_shotFrame >= 10)
            {
                if (_saved.HasValue)
                {
                    var s = _saved.Value;
                    cam.boundsMin = s.min;
                    cam.boundsMax = s.max;
                }
                _shotFrame = 0;
                WarTrial.DevStatus = "shot " + _shot.path;
            }
        }
    }
}
#endif
