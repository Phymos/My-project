using System.Collections.Generic;
using HordeSimulator.ECS;
using Unity.Collections;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Turns FxEvents from the simulation into short-lived visuals (arrow lines, expanding rings)
    /// and a readable event log for the HUD ("Komutan katran döktü").
    /// </summary>
    public class FxView : MonoBehaviour
    {
        public struct LogLine
        {
            public string Text;
            public Color Color;
            public float Time;
        }

        private class Ring
        {
            public Transform T;
            public Material M;
            public Color C;
            public float Age, Life, From, To;
        }

        private class Shot
        {
            public LineRenderer L;
            public float Age, Life;
        }

        public static readonly List<LogLine> Log = new List<LogLine>();

        /// <summary>A moment worth stopping for (a shelter falls): big title and subtitle for the HUD's banner.</summary>
        public static event System.Action<string, string> BigMoment;

        /// <summary>Every fx event as it is shown (sound listens here).</summary>
        public static event System.Action<FxEvent> Played;

        private CollapseEffects _collapse;
        private const int MaxLog = 7;

        private readonly List<Ring> _rings = new List<Ring>();
        private readonly List<Shot> _shots = new List<Shot>();
        private Transform _root;
        private NativeList<FxEvent> _events;
        private Material _lineMaterial;

        private void Start()
        {
            _root = new GameObject("FxView").transform;
            _events = new NativeList<FxEvent>(64, Allocator.Persistent);
            _lineMaterial = MaterialFactory.Transparent(new Color(1f, 0.85f, 0.45f, 0.9f), additive: true);
            _collapse = new GameObject("CollapseEffects").AddComponent<CollapseEffects>();
            _collapse.transform.SetParent(_root, false);
            Log.Clear();
        }

        private void OnDestroy()
        {
            if (_events.IsCreated) _events.Dispose();
            if (_root != null) Destroy(_root.gameObject);
        }

        private void LateUpdate()
        {
            if (HordeBridge.IsReady)
            {
                HordeBridge.Sync();
                _events.Clear();
                HordeBridge.DrainFx(_events);
                for (int i = 0; i < _events.Length; i++) Handle(_events[i]);
            }

            float dt = Time.deltaTime;
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var r = _rings[i];
                if (!r.T.gameObject.activeSelf) continue;
                r.Age += dt;
                float k = Mathf.Clamp01(r.Age / r.Life);
                float size = Mathf.Lerp(r.From, r.To, 1f - (1f - k) * (1f - k));
                r.T.localScale = new Vector3(size * 2f, 0.01f, size * 2f);
                var c = r.C;
                c.a *= 1f - k;
                MaterialFactory.SetColor(r.M, c);
                if (k >= 1f) r.T.gameObject.SetActive(false);
            }

            for (int i = 0; i < _shots.Count; i++)
            {
                var s = _shots[i];
                if (!s.L.gameObject.activeSelf) continue;
                s.Age += dt;
                if (s.Age >= s.Life) s.L.gameObject.SetActive(false);
            }
        }

        private void Handle(in FxEvent e)
        {
            Played?.Invoke(e);
            Vector3 at = e.From;
            switch (e.Type)
            {
                case FxType.TowerShot:
                    SpawnShot(e.From, e.To);
                    SpawnRing(e.To, new Color(1f, 0.8f, 0.4f, 0.6f), 0.2f, e.Radius, 0.25f);
                    break;
                case FxType.CatapultImpact:
                    SpawnRing(at, new Color(1f, 0.35f, 0.15f, 0.9f), 0.5f, e.Radius * 1.3f, 0.7f);
                    _collapse.Blast(at, e.Radius);
                    StrategyCameraController.Shake(0.2f);
                    AddLog("Mancınık taşı düştü!", new Color(1f, 0.45f, 0.35f));
                    break;
                case FxType.OilPour:
                    SpawnRing(at, new Color(1f, 0.6f, 0.1f, 0.7f), 0.3f, e.Radius, 0.6f);
                    AddLog("Komutan kaynar katran döktü", new Color(1f, 0.65f, 0.2f));
                    break;
                case FxType.AirBomb:
                    SpawnRing(at, new Color(1f, 0.25f, 0.1f, 0.95f), 0.5f, e.Radius * 1.6f, 0.9f);
                    SpawnRing(at, new Color(1f, 0.85f, 0.4f, 0.8f), 0.3f, e.Radius * 0.8f, 0.5f);
                    _collapse.Blast(at, e.Radius);
                    StrategyCameraController.Shake(0.35f);
                    AddLog("Hava bombası düştü!", new Color(1f, 0.4f, 0.3f));
                    break;
                case FxType.FireBomb:
                    SpawnRing(at, new Color(1f, 0.45f, 0.05f, 0.85f), 0.5f, e.Radius * 1.2f, 0.8f);
                    AddLog("Alev bombardımanı! Sokak yanıyor", new Color(1f, 0.55f, 0.15f));
                    break;
                case FxType.ArtilleryShell:
                    SpawnRing(at, new Color(0.95f, 0.35f, 0.55f, 0.9f), 0.4f, e.Radius * 1.4f, 0.6f);
                    _collapse.Blast(at, e.Radius * 0.8f);
                    StrategyCameraController.Shake(0.12f);
                    if (e.To.y > 0.5f) AddLog("Topçu barajı başladı!", new Color(1f, 0.45f, 0.65f));
                    break;
                case FxType.Repair:
                    SpawnRing(at, new Color(0.3f, 1f, 0.45f, 0.7f), 0.5f, e.Radius * 1.5f, 0.8f);
                    AddLog("Kale duvarı tamir ediyor", new Color(0.45f, 1f, 0.55f));
                    break;
                case FxType.SortieHorn:
                    SpawnRing(at, new Color(1f, 0.9f, 0.25f, 0.8f), 1f, 8f, 1.2f);
                    AddLog("Borazan! Şövalyeler kapıdan çıktı", new Color(1f, 0.9f, 0.35f));
                    break;
                case FxType.SegmentDestroyed:
                    SpawnRing(at, new Color(0.75f, 0.7f, 0.6f, 0.8f), 1f, 6f, 1.0f);
                    var kind = (SegmentKind)(int)e.To.y;
                    Collapse(at, new Vector2(e.To.x, e.To.z), kind);
                    AddLog(kind == SegmentKind.Citadel ? "CITADEL YIKILDI!"
                        : kind == SegmentKind.SafeZone ? "SIĞINAK YIKILDI!"
                        : kind == SegmentKind.Garrison ? "Okçulu bina yıkıldı"
                        : kind == SegmentKind.Barricade ? "Barikat kırıldı — sokak açıldı"
                        : "Sur yıkıldı — gedik açıldı!",
                        new Color(1f, 1f, 0.6f));
                    break;
                case FxType.AcidSplash:
                    SpawnRing(at, new Color(0.6f, 1f, 0.2f, 0.8f), 0.5f, e.Radius, 0.6f);
                    break;
                case FxType.CorpseBlast:
                    SpawnRing(at, new Color(1f, 0.2f, 0.3f, 0.9f), 0.5f, e.Radius * 1.4f, 0.7f);
                    StrategyCameraController.Shake(0.15f);
                    break;
                case FxType.Frenzy:
                    SpawnRing(at, new Color(1f, 0.45f, 0.1f, 0.6f), 1f, e.Radius, 0.5f);
                    break;
                case FxType.Carapace:
                    SpawnRing(at, new Color(0.35f, 0.65f, 1f, 0.6f), 1f, e.Radius, 0.5f);
                    break;
                case FxType.Decoy:
                    SpawnRing(at, new Color(0.75f, 0.3f, 1f, 0.7f), 0.5f, 6f, 0.8f);
                    break;
                case FxType.RampFormed:
                    SpawnRing(at, new Color(0.7f, 0.2f, 0.25f, 0.8f), 0.5f, 5f, 0.9f);
                    AddLog("Ceset yığını rampa oldu — sur aşılıyor!", new Color(1f, 0.4f, 0.45f));
                    break;
                case FxType.Gunfire:
                    SpawnShot(e.From, e.To, bullet: true);
                    break;
                case FxType.Paradrop:
                    SpawnRing(at, new Color(0.55f, 0.75f, 0.35f, 0.8f), 1f, 9f, 1.2f);
                    AddLog($"Paraşütçüler iniyor! ({(int)e.Radius} asker)", new Color(0.7f, 0.9f, 0.45f));
                    break;
                case FxType.PoliceArmed:
                    SpawnRing(at, new Color(0.3f, 0.45f, 1f, 0.8f), 0.5f, 5f, 0.8f);
                    AddLog($"Vatandaşlar silahlandı: {(int)e.Radius} polis", new Color(0.45f, 0.6f, 1f));
                    break;
                case FxType.HelicoptersIn:
                    AddLog("Helikopterler geldi!", new Color(0.85f, 0.9f, 1f));
                    break;
                case FxType.GunboatsIn:
                    SpawnRing(at, new Color(0.3f, 0.7f, 1f, 0.8f), 0.5f, 5f, 0.8f);
                    AddLog("Hücumbotlar suya indi!", new Color(0.45f, 0.8f, 1f));
                    break;
                case FxType.ArmyArrived:
                    AddLog($"ORDU GELDİ: {(int)e.Radius} asker sığınak ve barikatlarda", new Color(0.75f, 0.95f, 0.5f));
                    break;
                case FxType.Tunnel:
                    SpawnRing(at, new Color(0.55f, 0.4f, 0.25f, 0.9f), 0.3f, e.Radius * 2f, 0.9f);
                    AddLog("Tünel açıldı! Sürü barikatların arkasından çıktı", new Color(0.85f, 0.65f, 0.4f));
                    break;
                case FxType.Blackout:
                    SpawnRing(at, new Color(0.15f, 0.1f, 0.3f, 0.9f), 1f, e.Radius, 0.8f);
                    AddLog("Karartma: okçular göremiyor", new Color(0.6f, 0.55f, 0.9f));
                    break;
                case FxType.FearWave:
                    SpawnRing(at, new Color(0.7f, 0.2f, 0.9f, 0.85f), 1f, e.Radius * 1.2f, 1f);
                    AddLog("Korku dalgası: siviller dondu", new Color(0.8f, 0.45f, 1f));
                    break;
                case FxType.SpawnRejected:
                    SpawnRing(at, new Color(1f, 0.25f, 0.2f, 0.8f), 0.5f, e.Radius * 1.5f, 0.6f);
                    AddLog("Buradan çıkılamaz", new Color(1f, 0.4f, 0.35f));
                    break;
            }
        }

        /// <summary>A structure came down: dust, debris and a shake sized by what it was; a shelter is a big moment.</summary>
        private void Collapse(Vector3 at, Vector2 size, SegmentKind kind)
        {
            switch (kind)
            {
                case SegmentKind.SafeZone:
                    _collapse.Collapse(at, size, new Color(0.9f, 0.84f, 0.74f), 1f);
                    StrategyCameraController.Shake(0.75f);
                    BigMoment?.Invoke("SIĞINAK DÜŞTÜ", "Vatandaşlar sokağa döküldü");
                    break;
                case SegmentKind.Garrison:
                    _collapse.Collapse(at, size, new Color(0.88f, 0.82f, 0.72f), 0.8f);
                    StrategyCameraController.Shake(0.45f);
                    break;
                case SegmentKind.Citadel:
                    _collapse.Collapse(at, size, new Color(0.7f, 0.68f, 0.64f), 1f);
                    StrategyCameraController.Shake(0.9f);
                    BigMoment?.Invoke("CITADEL YIKILDI", "Kale düştü");
                    break;
                case SegmentKind.Barricade:
                    _collapse.Collapse(at, size, new Color(0.5f, 0.42f, 0.33f), 0.45f);
                    StrategyCameraController.Shake(0.25f);
                    break;
                default:
                    _collapse.Collapse(at, size, new Color(0.62f, 0.6f, 0.56f), 0.7f);
                    StrategyCameraController.Shake(0.4f);
                    break;
            }
        }

        public static void AddLog(string text, Color color)
        {
            Log.Insert(0, new LogLine { Text = text, Color = color, Time = Time.unscaledTime });
            if (Log.Count > MaxLog) Log.RemoveAt(Log.Count - 1);
        }

        private void SpawnRing(Vector3 at, Color color, float from, float to, float life)
        {
            Ring r = null;
            foreach (var x in _rings) if (!x.T.gameObject.activeSelf) { r = x; break; }
            if (r == null)
            {
                var go = MaterialFactory.Primitive(PrimitiveType.Cylinder, "Ring", _root,
                    MaterialFactory.Instance(MaterialFactory.Transparent(color, additive: true)));
                r = new Ring { T = go.transform, M = go.GetComponent<Renderer>().sharedMaterial };
                _rings.Add(r);
            }
            r.T.gameObject.SetActive(true);
            r.T.position = new Vector3(at.x, 0.08f, at.z);
            r.C = color;
            r.Age = 0f;
            r.Life = life;
            r.From = from;
            r.To = to;
            MaterialFactory.SetColor(r.M, color);
            r.T.localScale = new Vector3(from * 2f, 0.01f, from * 2f);
        }

        private void SpawnShot(Vector3 from, Vector3 to, bool bullet = false)
        {
            Shot s = null;
            foreach (var x in _shots) if (!x.L.gameObject.activeSelf) { s = x; break; }
            if (s == null)
            {
                var go = new GameObject("Shot");
                go.transform.SetParent(_root, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = _lineMaterial;
                lr.positionCount = 3;
                lr.startWidth = 0.12f;
                lr.endWidth = 0.05f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                s = new Shot { L = lr };
                _shots.Add(s);
            }
            s.L.gameObject.SetActive(true);
            var mid = (from + to) * 0.5f + (bullet ? Vector3.zero : Vector3.up * 3f); // arrow arc, bullets fly straight
            s.L.SetPosition(0, from);
            s.L.SetPosition(1, mid);
            s.L.SetPosition(2, to);
            s.L.startWidth = bullet ? 0.06f : 0.12f;
            s.L.endWidth = bullet ? 0.03f : 0.05f;
            s.Age = 0f;
            s.Life = bullet ? 0.08f : 0.18f;
        }
    }
}
