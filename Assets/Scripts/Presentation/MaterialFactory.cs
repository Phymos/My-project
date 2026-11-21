using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.Presentation
{
    /// <summary>Creates and caches simple URP materials at runtime (no assets needed).</summary>
    public static class MaterialFactory
    {
        private static readonly Dictionary<int, Material> Cache = new Dictionary<int, Material>();
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private static Shader _ink;
        private static bool _inkLoaded;

        // the engraving shader (Resources/HordeInkLit) for everything solid; URP/Lit if it is missing or unsupported
        private static Shader LitShader
        {
            get
            {
                if (!_inkLoaded)
                {
                    _inkLoaded = true;
                    _ink = Resources.Load<Shader>("HordeInkLit");
                    if (_ink != null && !_ink.isSupported) _ink = null;
                }
                return _ink != null ? _ink : Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            }
        }
        private static Shader UnlitShader => Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");

        public static Material Lit(Color color, float smoothness = 0.15f)
        {
            int key = Hash(color, 1);
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LitShader) { name = "Lit_" + ColorUtility.ToHtmlStringRGB(color) };
            SetColor(m, color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            Cache[key] = m;
            return m;
        }

        public static Material Unlit(Color color)
        {
            int key = Hash(color, 2);
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(UnlitShader) { name = "Unlit_" + ColorUtility.ToHtmlStringRGB(color) };
            SetColor(m, color);
            Cache[key] = m;
            return m;
        }

        /// <summary>Transparent unlit (alpha or additive) for telegraphs, zones and overlays.</summary>
        public static Material Transparent(Color color, bool additive = false)
        {
            int key = Hash(color, additive ? 4 : 3);
            if (Cache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(UnlitShader) { name = "Transparent_" + ColorUtility.ToHtmlStringRGBA(color) };
            MakeTransparent(m, additive);
            SetColor(m, color);
            Cache[key] = m;
            return m;
        }

        /// <summary>A unique (not cached) material instance, for objects that change color.</summary>
        public static Material Instance(Material source) => new Material(source);

        public static void MakeTransparent(Material m, bool additive)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)(additive ? BlendMode.One : BlendMode.SrcAlpha));
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_SrcBlendAlpha")) m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            if (m.HasProperty("_DstBlendAlpha")) m.SetFloat("_DstBlendAlpha", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            if (additive) m.EnableKeyword("_BLENDMODE_ADD");
            m.renderQueue = (int)RenderQueue.Transparent;
        }

        public static void SetColor(Material m, Color c)
        {
            if (m.HasProperty(BaseColor)) m.SetColor(BaseColor, c);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, c);
        }

        private static int Hash(Color c, int kind)
        {
            Color32 c32 = c;
            return (c32.r << 24) ^ (c32.g << 16) ^ (c32.b << 8) ^ c32.a ^ (kind * 16777619);
        }

        /// <summary>A primitive without collider, parented and colored.</summary>
        public static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material material)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            go.transform.SetParent(parent, false);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }
    }
}
