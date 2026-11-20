using System.IO;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Presentation root. Created automatically after the first scene loads (no scene edits needed),
    /// adds the view modules, pushes saved upgrades into ECS and banks battle results.
    /// Put one in the scene yourself to configure it; the auto-bootstrap then does nothing.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class HordeGameRoot : MonoBehaviour
    {
        [Tooltip("Hide the static 'Castle' GameObject from the old prototype scene; CastleView draws the real castle.")]
        public bool hideLegacyCastle = true;

        public static HordeGameRoot Instance { get; private set; }

        /// <summary>Loads city maps for the selection screen: bundled → disk cache → Overpass.</summary>
        public CityMapService MapService { get; private set; }

        private bool _upgradesPushed;
        private GamePhase _lastPhase = GamePhase.Boot;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoCreate()
        {
            if (FindAnyObjectByType<HordeGameRoot>() != null) return;
            var go = new GameObject("HordeGame");
            go.AddComponent<HordeGameRoot>();
        }

        private void Awake()
        {
            Instance = this;
            HordeMeta.Load();

            MapService = new CityMapService(new OsmClient(),
                new GeoCache(Path.Combine(Application.persistentDataPath, "maps")));

            AddIfMissing<CityView>();
            AddIfMissing<CastleView>();
            AddIfMissing<CivilianView>();
            AddIfMissing<FxView>();
            AddIfMissing<GroundOverlayView>();
            AddIfMissing<MapSelectPanel>();
            GetComponent<MapSelectPanel>().Init(MapService);
            AddIfMissing<HordeHUD>();

            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.07f, 0.11f, 0.17f);
            }
            if (cam != null && cam.GetComponent<StrategyCameraController>() == null)
                cam.gameObject.AddComponent<StrategyCameraController>();

            if (hideLegacyCastle)
            {
                var legacy = GameObject.Find("Castle");
                if (legacy != null) legacy.SetActive(false);
            }
        }

        private void AddIfMissing<T>() where T : Component
        {
            if (GetComponent<T>() == null) gameObject.AddComponent<T>();
        }

        private void Update()
        {
            if (!HordeBridge.IsReady) return;
            HordeBridge.Sync();

            if (!_upgradesPushed)
            {
                HordeBridge.SetUpgrades(HordeMeta.ToUpgrades());
                HordeBridge.SetCorpseRamps(HordeMeta.Data.CorpseRamps);
                _upgradesPushed = true;
            }

            var game = HordeBridge.Game;

            // bank biomass once per finished battle
            if ((game.Phase == GamePhase.Victory || game.Phase == GamePhase.Defeat) && game.ResultBanked == 0)
            {
                HordeMeta.BankResult(game);
                HordeBridge.MarkResultBanked();
            }

            // time scale only runs during battle; preparation is a frozen planning screen for the horde
            if (game.Phase != _lastPhase)
            {
                if (game.Phase != GamePhase.Battle) Time.timeScale = 1f;
                _lastPhase = game.Phase;
            }
        }

        /// <summary>Re-sends upgrades (after buying one) so the next spawn uses them.</summary>
        public void RefreshUpgrades()
        {
            HordeBridge.SetUpgrades(HordeMeta.ToUpgrades());
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Time.timeScale = 1f;
        }
    }
}
