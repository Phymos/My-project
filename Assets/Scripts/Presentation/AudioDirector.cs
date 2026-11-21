using HordeSimulator.ECS;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// The game's sound: the horde's rumble grows with its size (battle only, silent while paused), and the
    /// simulation's fx events get one-shots placed in the world (booms, collapses, gunfire, arrow volleys) plus
    /// a dark stinger on a big moment. Gunfire and arrows are rate limited so a big fight stays a texture, not
    /// noise. Clips come from Resources/Audio: "explosion_1", "explosion_2"… are variations of one sound, one is
    /// picked at random each time (roles: horde_loop, explosion, thud, collapse, gunshot, arrows, stinger, growl);
    /// a role with no file falls back to <see cref="SoundSynth"/>. Growls are the horde's voices: called from where
    /// the crowd is, pitched down, more often the bigger it gets. K mutes.
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        [Range(0f, 1f)] public float masterVolume = 0.8f;

        private AudioClip _horde;
        private AudioClip[] _boom, _thud, _collapse, _shot, _arrows, _stinger, _growl;
        private AudioSource[] _voices;
        private float _growlTimer;
        private AudioSource _loop, _ui;
        private AudioSource[] _pool;
        private int _next;
        private float _shotBudget = 6f, _arrowBudget = 1f;
        private bool _muted;

        private void Start()
        {
            if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null)
                Camera.main.gameObject.AddComponent<AudioListener>();

            var files = Resources.LoadAll<AudioClip>("Audio");
            AudioClip[] Role(string role, System.Func<AudioClip> synth)
            {
                var list = new System.Collections.Generic.List<AudioClip>();
                foreach (var c in files)
                    if (c.name == role || (c.name.StartsWith(role + "_") && int.TryParse(c.name.Substring(role.Length + 1), out _)))
                        list.Add(c);
                if (list.Count == 0 && synth != null) list.Add(synth());
                return list.ToArray();
            }
            var loop = Role("horde_loop", () => SoundSynth.HordeLoop());
            _horde = loop[0];
            _boom = Role("explosion", () => SoundSynth.Boom("explosion", 2.2f, 75f, 26f, 1));
            _thud = Role("thud", () => SoundSynth.Boom("thud", 0.9f, 110f, 45f, 2));
            _collapse = Role("collapse", () => SoundSynth.Crumble());
            _shot = Role("gunshot", () => SoundSynth.Shot());
            _arrows = Role("arrows", () => SoundSynth.Whoosh());
            _stinger = Role("stinger", () => SoundSynth.Stinger());
            _growl = Role("growl", null); // no synthetic voices: without files the horde only rumbles

            _loop = gameObject.AddComponent<AudioSource>();
            _loop.clip = _horde;
            _loop.loop = true;
            _loop.volume = 0f;
            _loop.spatialBlend = 0f;
            _loop.playOnAwake = false;
            _loop.Play();

            _ui = gameObject.AddComponent<AudioSource>(); // 2D: stingers
            _ui.playOnAwake = false;
            _ui.spatialBlend = 0f;

            _pool = new AudioSource[16];
            for (int i = 0; i < _pool.Length; i++)
            {
                var go = new GameObject("Sfx" + i);
                go.transform.SetParent(transform, false);
                var a = go.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.spatialBlend = 0.55f; // placed in the city, but a far boom is still heard
                a.rolloffMode = AudioRolloffMode.Logarithmic;
                a.minDistance = 90f;    // the strategy camera sits 20..140 m away
                a.maxDistance = 600f;
                a.dopplerLevel = 0f;
                _pool[i] = a;
            }

            _voices = new AudioSource[6];
            for (int i = 0; i < _voices.Length; i++)
            {
                var go = new GameObject("Voice" + i);
                go.transform.SetParent(transform, false);
                var a = go.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.spatialBlend = 0.7f;
                a.rolloffMode = AudioRolloffMode.Logarithmic;
                a.minDistance = 70f;
                a.maxDistance = 500f;
                a.dopplerLevel = 0f;
                _voices[i] = a;
            }

            FxView.Played += OnFx;
            FxView.BigMoment += OnBigMoment;
        }

        private void OnDestroy()
        {
            FxView.Played -= OnFx;
            FxView.BigMoment -= OnBigMoment;
        }

        private static AudioClip Pick(AudioClip[] clips) => clips == null || clips.Length == 0 ? null : clips[Random.Range(0, clips.Length)];

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.kKey.wasPressedThisFrame && !StrategyCameraController.HotkeysBlocked())
            {
                _muted = !_muted;
                FxView.AddLog(_muted ? "Ses kapalı (K)" : "Ses açık (K)", new Color(0.8f, 0.85f, 0.9f));
            }

            float dt = Time.unscaledDeltaTime;
            _shotBudget = Mathf.Min(6f, _shotBudget + dt * 10f);
            _arrowBudget = Mathf.Min(1f, _arrowBudget + dt * 0.5f); // a volley now and then, not a constant hiss

            // the horde: louder and a little lower as it grows (log: 100 units is already a crowd)
            float target = 0f, pitch = 1f;
            if (HordeBridge.IsReady)
            {
                var game = HordeBridge.Game;
                float units = Mathf.Max(1, game.UnitsAlive);
                float size = Mathf.Clamp01(Mathf.Log10(units) / 4.3f);
                // a bed under the growls, not the main sound; silent in preparation
                if (game.Phase == GamePhase.Battle && Time.timeScale > 0f) target = 0.04f + 0.18f * size;
                pitch = Mathf.Lerp(1.05f, 0.85f, size) * Mathf.Lerp(0.8f, 1f, Mathf.Clamp01(Time.timeScale)); // slow motion drops it
            }
            float master = _muted ? 0f : masterVolume;
            _loop.volume = Mathf.MoveTowards(_loop.volume, target * master, dt * 0.6f);
            _loop.pitch = Mathf.MoveTowards(_loop.pitch, pitch, dt * 0.5f);
            UpdateGrowls(dt);
        }

        /// <summary>The horde's voices: a growl from a crowded cell now and then, more often for a bigger horde.</summary>
        private void UpdateGrowls(float dt)
        {
            if (_growl == null || _growl.Length == 0 || _muted || !HordeBridge.IsReady) return;
            var game = HordeBridge.Game;
            if (game.Phase != GamePhase.Battle || Time.timeScale <= 0f || game.UnitsAlive <= 0) return;
            float size = Mathf.Clamp01(Mathf.Log10(Mathf.Max(1, game.UnitsAlive)) / 4.3f);
            _growlTimer -= dt;
            if (_growlTimer > 0f) return;
            float perSecond = Mathf.Lerp(0.25f, 2.6f, size);
            _growlTimer = Random.Range(0.4f, 1.6f) / perSecond;
            if (!CrowdedCell(out var at)) return;
            AudioSource voice = null;
            foreach (var v in _voices) if (!v.isPlaying) { voice = v; break; }
            if (voice == null) return;
            voice.transform.position = at;
            voice.clip = Pick(_growl);
            voice.pitch = Random.Range(0.55f, 0.85f) * Mathf.Lerp(0.85f, 1f, Mathf.Clamp01(Time.timeScale));
            voice.volume = Random.Range(0.18f, 0.38f) * Mathf.Lerp(0.6f, 1f, size) * masterVolume;
            voice.Play();
        }

        /// <summary>A random cell with units in it (a few tries), in world space.</summary>
        private static bool CrowdedCell(out Vector3 at)
        {
            at = default;
            var data = HordeBridge.Battlefield;
            if (!data.IsCreated) return false;
            int n = data.Width * data.Height;
            int best = -1, bestUnits = 0;
            for (int k = 0; k < 24; k++)
            {
                int i = Random.Range(0, n);
                int u = data.Density[i];
                if (u > bestUnits) { bestUnits = u; best = i; }
            }
            if (best < 0) return false;
            at = new Vector3(best % data.Width + 0.5f, 0.5f, best / data.Width + 0.5f);
            return true;
        }

        private void OnFx(FxEvent e)
        {
            Vector3 at = e.From;
            switch (e.Type)
            {
                case FxType.AirBomb:
                    Play(_boom, at, 1f, Random.Range(0.9f, 1.05f));
                    break;
                case FxType.FireBomb:
                    Play(_arrows, at, 0.3f, 0.6f);
                    Play(_boom, at, 0.45f, 0.7f);
                    break;
                case FxType.ArtilleryShell:
                    Play(_thud, at, 0.65f, Random.Range(0.85f, 1.1f));
                    break;
                case FxType.CatapultImpact:
                    Play(_thud, at, 0.75f, Random.Range(0.8f, 0.95f));
                    break;
                case FxType.CorpseBlast:
                    Play(_thud, at, 0.55f, 1.25f);
                    break;
                case FxType.SegmentDestroyed:
                    switch ((SegmentKind)(int)e.To.y)
                    {
                        case SegmentKind.Barricade: Play(_collapse, at, 0.5f, 1.25f); break;
                        case SegmentKind.Garrison: Play(_collapse, at, 0.8f, 1f); break;
                        case SegmentKind.SafeZone:
                        case SegmentKind.Citadel:
                            Play(_collapse, at, 1f, 0.85f);
                            Play(_boom, at, 0.55f, 0.7f);
                            break;
                        default: Play(_collapse, at, 0.75f, 0.95f); break;
                    }
                    break;
                case FxType.Gunfire:
                    if (_shotBudget >= 1f)
                    {
                        _shotBudget -= 1f;
                        Play(_shot, at, 0.3f, Random.Range(0.85f, 1.2f));
                    }
                    break;
                case FxType.TowerShot:
                    if (_arrowBudget >= 1f)
                    {
                        _arrowBudget -= 1f;
                        Play(_arrows, at, 0.1f, Random.Range(1.2f, 1.5f)); // short and high: arrows, not wind
                    }
                    break;
            }
        }

        private void OnBigMoment(string title, string sub)
        {
            if (_ui == null || _muted) return;
            _ui.PlayOneShot(Pick(_stinger), 0.7f * masterVolume);
        }

        private void Play(AudioClip[] clips, Vector3 at, float volume, float pitch)
        {
            var clip = Pick(clips);
            if (clip == null || _muted || masterVolume <= 0f) return;
            var a = Next();
            if (a == null) return;
            a.transform.position = at;
            a.pitch = pitch;
            a.clip = clip;
            a.volume = volume * masterVolume;
            a.Play();
        }

        /// <summary>A free source, else the oldest one (round robin).</summary>
        private AudioSource Next()
        {
            if (_pool == null) return null;
            for (int k = 0; k < _pool.Length; k++)
            {
                var a = _pool[(_next + k) % _pool.Length];
                if (!a.isPlaying) { _next = (_next + k + 1) % _pool.Length; return a; }
            }
            var oldest = _pool[_next];
            _next = (_next + 1) % _pool.Length;
            return oldest;
        }
    }
}
