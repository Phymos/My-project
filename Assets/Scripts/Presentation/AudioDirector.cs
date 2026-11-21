using HordeSimulator.ECS;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// The game's sound: the horde's rumble grows with its size (battle only, silent while paused), and the
    /// simulation's fx events get one-shots placed in the world (booms, collapses, gunfire, arrow volleys) plus
    /// a dark stinger on a big moment. Gunfire and arrows are rate limited so a big fight stays a texture, not
    /// noise. Every clip can be replaced by a file in Resources/Audio with the same name (horde_loop, explosion,
    /// thud, collapse, gunshot, arrows, stinger); until then <see cref="SoundSynth"/> makes them. K mutes.
    /// </summary>
    public class AudioDirector : MonoBehaviour
    {
        [Range(0f, 1f)] public float masterVolume = 0.8f;

        private AudioClip _horde, _boom, _thud, _collapse, _shot, _arrows, _stinger;
        private AudioSource _loop, _ui;
        private AudioSource[] _pool;
        private int _next;
        private float _shotBudget = 6f, _arrowBudget = 3f;
        private bool _muted;

        private void Start()
        {
            if (FindAnyObjectByType<AudioListener>() == null && Camera.main != null)
                Camera.main.gameObject.AddComponent<AudioListener>();

            _horde = Load("horde_loop") ?? SoundSynth.HordeLoop();
            _boom = Load("explosion") ?? SoundSynth.Boom("explosion", 2.2f, 75f, 26f, 1);
            _thud = Load("thud") ?? SoundSynth.Boom("thud", 0.9f, 110f, 45f, 2);
            _collapse = Load("collapse") ?? SoundSynth.Crumble();
            _shot = Load("gunshot") ?? SoundSynth.Shot();
            _arrows = Load("arrows") ?? SoundSynth.Whoosh();
            _stinger = Load("stinger") ?? SoundSynth.Stinger();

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

            FxView.Played += OnFx;
            FxView.BigMoment += OnBigMoment;
        }

        private void OnDestroy()
        {
            FxView.Played -= OnFx;
            FxView.BigMoment -= OnBigMoment;
        }

        private static AudioClip Load(string name) => Resources.Load<AudioClip>("Audio/" + name);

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
            _arrowBudget = Mathf.Min(3f, _arrowBudget + dt * 3f);

            // the horde: louder and a little lower as it grows (log: 100 units is already a crowd)
            float target = 0f, pitch = 1f;
            if (HordeBridge.IsReady)
            {
                var game = HordeBridge.Game;
                float units = Mathf.Max(1, game.UnitsAlive);
                float size = Mathf.Clamp01(Mathf.Log10(units) / 4.3f);
                if (game.Phase == GamePhase.Battle && Time.timeScale > 0f) target = 0.12f + 0.5f * size;
                else if (game.Phase == GamePhase.Preparation && game.UnitsAlive > 0) target = 0.06f;
                pitch = Mathf.Lerp(1.05f, 0.85f, size) * Mathf.Lerp(0.8f, 1f, Mathf.Clamp01(Time.timeScale)); // slow motion drops it
            }
            float master = _muted ? 0f : masterVolume;
            _loop.volume = Mathf.MoveTowards(_loop.volume, target * master, dt * 0.6f);
            _loop.pitch = Mathf.MoveTowards(_loop.pitch, pitch, dt * 0.5f);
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
                    Play(_arrows, at, 0.6f, 0.5f);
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
                        Play(_arrows, at, 0.22f, Random.Range(0.9f, 1.25f));
                    }
                    break;
            }
        }

        private void OnBigMoment(string title, string sub)
        {
            if (_ui == null || _muted) return;
            _ui.PlayOneShot(_stinger, 0.7f * masterVolume);
        }

        private void Play(AudioClip clip, Vector3 at, float volume, float pitch)
        {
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
