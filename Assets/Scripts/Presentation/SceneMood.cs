using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Daytime "model city" look, set up at runtime (no scene or asset edits):
    ///  * a warm, fairly low sun (long soft shadows) and a sky/ground ambient so shaded walls stay readable;
    ///  * shadow distance follows the strategy camera's zoom (the URP asset's 50 m left most of the city
    ///    without shadows); the asset's value is restored when the game ends;
    ///  * a global post volume on top of the scene's: a little contrast and colour, and a far-distance blur
    ///    that follows the zoom, like a tilt-shift photo of a miniature.
    /// </summary>
    public class SceneMood : MonoBehaviour
    {
        public Color sunColor = new Color(1f, 0.95f, 0.86f);
        public float sunIntensity = 1.5f;
        // from the north-west (upper left on screen): shadows fall towards the camera, the walls we look at are shaded
        public Vector3 sunAngles = new Vector3(40f, 135f, 0f);
        public float shadowStrength = 0.8f;

        public Color skyAmbient = new Color(0.66f, 0.73f, 0.84f);
        public Color equatorAmbient = new Color(0.58f, 0.57f, 0.55f);
        public Color groundAmbient = new Color(0.36f, 0.33f, 0.29f);

        [Tooltip("Far blur starts at this multiple of the camera distance (1 = the focus point).")]
        public float blurStart = 1.15f;
        public float blurEnd = 2.4f;
        public float blurRadius = 1.1f;

        private UniversalRenderPipelineAsset _urp;
        private float _originalShadowDistance = -1f;
        private VolumeProfile _profile;
        private DepthOfField _dof;
        private GameObject _volume;
        private StrategyCameraController _camera;

        private void Start()
        {
            var sun = FindSun();
            if (sun != null)
            {
                sun.color = sunColor;
                sun.intensity = sunIntensity;
                sun.transform.rotation = Quaternion.Euler(sunAngles);
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = shadowStrength;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = skyAmbient;
            RenderSettings.ambientEquatorColor = equatorAmbient;
            RenderSettings.ambientGroundColor = groundAmbient;

            _urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (_urp != null) _originalShadowDistance = _urp.shadowDistance;

            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var color = _profile.Add<ColorAdjustments>();
            // old map: warm, slightly faded print
            color.contrast.Override(8f);
            color.saturation.Override(-12f);
            color.postExposure.Override(0.15f);
            color.colorFilter.Override(new Color(1f, 0.96f, 0.88f));
            var vignette = _profile.Add<Vignette>();
            vignette.color.Override(new Color(0.25f, 0.15f, 0.08f));
            vignette.intensity.Override(0.32f);
            vignette.smoothness.Override(0.5f);
            _dof = _profile.Add<DepthOfField>();
            _dof.mode.Override(DepthOfFieldMode.Gaussian);
            _dof.gaussianMaxRadius.Override(blurRadius);
            _dof.highQualitySampling.Override(true);
            _volume = new GameObject("SceneMoodVolume");
            var v = _volume.AddComponent<Volume>();
            v.isGlobal = true;
            v.priority = 10f;
            v.sharedProfile = _profile;

            var cam = Camera.main;
            if (cam != null)
            {
                var data = cam.GetComponent<UniversalAdditionalCameraData>();
                if (data != null) data.renderPostProcessing = true;
            }
        }

        private void LateUpdate()
        {
            if (_camera == null)
            {
                var cam = Camera.main;
                if (cam != null) _camera = cam.GetComponent<StrategyCameraController>();
                if (_camera == null) return;
            }
            float d = _camera.distance;
            // shadows for everything the camera shows (the far edge of a tilted view is ~2x the distance away)
            if (_urp != null) _urp.shadowDistance = Mathf.Clamp(d * 2.2f + 40f, 60f, 400f);
            if (_dof != null)
            {
                _dof.gaussianStart.Override(d * blurStart);
                _dof.gaussianEnd.Override(d * blurEnd);
            }
        }

        private static Light FindSun()
        {
            if (RenderSettings.sun != null) return RenderSettings.sun;
            foreach (var l in FindObjectsByType<Light>())
                if (l.type == LightType.Directional) return l;
            return null;
        }

        private void OnDestroy()
        {
            // the URP asset is a project file: in the editor a runtime change would stick
            if (_urp != null && _originalShadowDistance > 0f) _urp.shadowDistance = _originalShadowDistance;
            if (_volume != null) Destroy(_volume);
            if (_profile != null) Destroy(_profile);
        }
    }
}
