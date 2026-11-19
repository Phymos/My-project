using HordeSimulator.ECS;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// A grid-sized texture laid on the ground showing the corpse pile (always) and the
    /// pressure heatmap (toggle with H). Corpses stay readable from far away, which the
    /// design note asked for ("yığın seviyesi göstergesi").
    /// </summary>
    public class GroundOverlayView : MonoBehaviour
    {
        public float refreshInterval = 0.2f;
        public bool showHeatmap;
        public int corpseFullAt = 40;

        private Texture2D _texture;
        private Color32[] _pixels;
        private GameObject _quad;
        private float _timer;

        private void LateUpdate()
        {
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
                showHeatmap = !showHeatmap;

            if (!HordeBridge.IsReady) return;
            _timer -= Time.unscaledDeltaTime;
            if (_timer > 0f) return;
            _timer = refreshInterval;

            HordeBridge.Sync();
            var data = HordeBridge.Battlefield;
            if (!data.IsCreated) return;
            EnsureTexture(data.Width, data.Height);

            int n = data.Width * data.Height;
            for (int i = 0; i < n; i++)
            {
                Color32 c = new Color32(0, 0, 0, 0);
                int corpses = data.Corpses[i];
                if (corpses > 0)
                {
                    float k = Mathf.Clamp01(corpses / (float)corpseFullAt);
                    c = new Color32((byte)(70 + 90 * k), (byte)(10 + 10 * k), (byte)(14 + 6 * k), (byte)(90 + 150 * k));
                }
                if (showHeatmap)
                {
                    int d = data.DensityPrev[i];
                    if (d > 0)
                    {
                        float k = Mathf.Clamp01(d / 12f);
                        var heat = Color32.Lerp(new Color32(255, 200, 0, 60), new Color32(255, 30, 0, 200), k);
                        c = c.a > heat.a ? c : heat;
                    }
                    if (data.Attackers[i] > 0) c = new Color32(255, 255, 255, 220);
                }
                _pixels[i] = c;
            }
            _texture.SetPixels32(_pixels);
            _texture.Apply(false);
        }

        private void EnsureTexture(int width, int height)
        {
            if (_texture != null && _texture.width == width && _texture.height == height) return;

            _texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            _pixels = new Color32[width * height];

            if (_quad == null)
            {
                _quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _quad.name = "GroundOverlay";
                Destroy(_quad.GetComponent<Collider>());
                _quad.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            var grid = HordeBridge.Grid;
            float w = width * grid.CellSize;
            float h = height * grid.CellSize;
            _quad.transform.position = new Vector3(grid.GridOrigin.x + w * 0.5f, 0.02f, grid.GridOrigin.z + h * 0.5f);
            _quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            _quad.transform.localScale = new Vector3(w, h, 1f);

            var mat = MaterialFactory.Instance(MaterialFactory.Transparent(Color.white));
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", _texture);
            mat.mainTexture = _texture;
            _quad.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private void OnDestroy()
        {
            if (_quad != null) Destroy(_quad);
            if (_texture != null) Destroy(_texture);
        }
    }
}
