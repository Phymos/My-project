using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// The big moments' particles: a dust cloud that rolls out of a collapsing building and chunks of debris
    /// that fly, fall and bounce on the street. Two pooled particle systems (world space), bursts sized by the
    /// footprint. Materials come from Resources (FxDust / FxDebris, URP particle shaders kept in builds);
    /// without them simple runtime materials are used.
    /// </summary>
    public class CollapseEffects : MonoBehaviour
    {
        private ParticleSystem _dust, _debris;
        private static Texture2D _softDot;

        private void Awake() => Ensure();

        private void Ensure()
        {
            if (_dust == null) _dust = CreateDust();
            if (_debris == null) _debris = CreateDebris();
        }

        /// <summary>A building / barricade came down: footprint size in cells, strength 0..1.</summary>
        public void Collapse(Vector3 at, Vector2 size, Color debrisColor, float strength)
        {
            Ensure();
            float area = Mathf.Max(1f, size.x * size.y);
            var shape = _dust.shape;
            // both boxes are turned to emit upwards (local z = world up): footprint is local x / y
            shape.scale = new Vector3(Mathf.Max(1f, size.x), Mathf.Max(1f, size.y), Mathf.Lerp(1f, 4f, strength));
            _dust.transform.position = new Vector3(at.x, Mathf.Lerp(0.5f, 2f, strength), at.z);
            var p = new ParticleSystem.EmitParams { applyShapeToPosition = true };
            _dust.Emit(p, Mathf.Clamp((int)(area * 4.5f * strength), 30, 420));

            var dshape = _debris.shape;
            dshape.scale = shape.scale;
            _debris.transform.position = new Vector3(at.x, Mathf.Lerp(0.8f, 2.5f, strength), at.z);
            var dp = new ParticleSystem.EmitParams { applyShapeToPosition = true, startColor = debrisColor };
            _debris.Emit(dp, Mathf.Clamp((int)(area * 1.6f * strength), 10, 160));
        }

        /// <summary>An explosion in the street (bombs, shells): a puff of dust and a few stones.</summary>
        public void Blast(Vector3 at, float radius)
        {
            Ensure();
            var shape = _dust.shape;
            shape.scale = new Vector3(radius, radius, 0.3f);
            _dust.transform.position = new Vector3(at.x, 0.3f, at.z);
            _dust.Emit(new ParticleSystem.EmitParams { applyShapeToPosition = true }, Mathf.Clamp((int)(radius * 8f), 12, 60));
            var dshape = _debris.shape;
            dshape.scale = shape.scale;
            _debris.transform.position = new Vector3(at.x, 0.5f, at.z);
            _debris.Emit(new ParticleSystem.EmitParams { applyShapeToPosition = true, startColor = new Color(0.45f, 0.42f, 0.38f) },
                Mathf.Clamp((int)(radius * 2f), 4, 16));
        }

        private ParticleSystem CreateDust()
        {
            var go = new GameObject("FxDust");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true; // kept playing with emission off: bursts come only from Emit
            main.maxParticles = 3000;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(3f, 7f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.66f, 0.62f, 0.56f, 0.9f), new Color(0.52f, 0.49f, 0.45f, 0.8f));
            main.gravityModifier = -0.03f; // the cloud lifts a little
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.randomDirectionAmount = 0.8f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var vel = ps.limitVelocityOverLifetime;
            vel.enabled = true;
            vel.limit = 3.5f;
            vel.dampen = 0.25f; // rolls out, then hangs in the air
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.6f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var mat = Resources.Load<Material>("FxDust");
            mat = mat != null ? new Material(mat) : MaterialFactory.Instance(MaterialFactory.Transparent(new Color(0.75f, 0.7f, 0.64f, 0.6f)));
            var dot = SoftDot();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", dot);
            mat.mainTexture = dot;
            r.sharedMaterial = mat;
            ps.Play();
            return ps;
        }

        private ParticleSystem CreateDebris()
        {
            var go = new GameObject("FxDebris");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true; // kept playing with emission off: bursts come only from Emit
            main.maxParticles = 1500;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 11f);
            main.startSize3D = false;
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 2.2f;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.randomDirectionAmount = 0.35f;
            shape.rotation = new Vector3(-90f, 0f, 0f); // box emits along +z: point it up
            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            rot.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
            var collision = ps.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.Planes;
            var floor = new GameObject("FxFloor").transform;
            floor.SetParent(transform, false);
            floor.position = Vector3.zero;
            collision.SetPlane(0, floor);
            collision.bounce = 0.25f;
            collision.dampen = 0.5f;
            collision.lifetimeLoss = 0f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Mesh;
            r.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            r.receiveShadows = true;
            var mat = Resources.Load<Material>("FxDebris");
            r.sharedMaterial = mat != null ? mat : MaterialFactory.Lit(new Color(0.85f, 0.8f, 0.72f));
            ps.Play();
            return ps;
        }

        /// <summary>Soft round dot (generated once) for the dust billboards.</summary>
        internal static Texture2D SoftDot()
        {
            if (_softDot != null) return _softDot;
            const int N = 64;
            _softDot = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "SoftDot" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            _softDot.SetPixels32(px);
            _softDot.Apply(false);
            return _softDot;
        }
    }
}
