using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Holds the base materials created by the "Game 7" menu and hands out tinted copies at runtime.
    /// Also has small helpers for world-space text.
    /// </summary>
    public class Game7Assets : MonoBehaviour
    {
        public Material litBase;
        public Material unlitBase;
        public Material textBase;
        public Material fadeBase;

        static Game7Assets inst;
        static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();
        static Font font;
        static Material textMat;

        public static Game7Assets I
        {
            get
            {
                if (inst == null) inst = FindAnyObjectByType<Game7Assets>();
                return inst;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { inst = null; cache.Clear(); textMat = null; }

        void Awake()
        {
            inst = this;
            cache.Clear();
            textMat = null;
        }

        static Material BaseMat(bool lit)
        {
            Game7Assets a = I;
            Material b = null;
            if (a != null) b = lit ? a.litBase : a.unlitBase;
            if (b == null)
            {
                Shader sh = Shader.Find(lit ? "Universal Render Pipeline/Lit" : "Universal Render Pipeline/Unlit");
                if (sh == null) sh = Shader.Find("Standard");
                b = new Material(sh);
            }
            return b;
        }

        static void SetColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        public static Material Lit(Color c, float smoothness = 0.25f)
        {
            string key = "L" + ColorUtility.ToHtmlStringRGBA(c) + smoothness.ToString("0.00");
            if (cache.TryGetValue(key, out Material m) && m != null) return m;
            m = new Material(BaseMat(true));
            SetColor(m, c);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            m.enableInstancing = true;
            cache[key] = m;
            return m;
        }

        public static Material Unlit(Color c)
        {
            string key = "U" + ColorUtility.ToHtmlStringRGBA(c);
            if (cache.TryGetValue(key, out Material m) && m != null) return m;
            m = new Material(BaseMat(false));
            SetColor(m, c);
            m.enableInstancing = true;
            cache[key] = m;
            return m;
        }

        /// <summary>A fresh (not shared) unlit material, for things whose color animates.</summary>
        public static Material UnlitUnique(Color c)
        {
            Material m = new Material(BaseMat(false));
            SetColor(m, c);
            return m;
        }

        public static void Tint(Material m, Color c) { if (m != null) SetColor(m, c); }

        public static Material Fade()
        {
            Game7Assets a = I;
            Material b = (a != null) ? a.fadeBase : null;
            if (b == null)
            {
                Shader sh = Shader.Find("Game7/Fade");
                if (sh != null) b = new Material(sh);
            }
            return b != null ? new Material(b) : UnlitUnique(Color.black);
        }

        public static Font DefaultFont
        {
            get
            {
                if (font == null)
                {
                    font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                    Font.textureRebuilt += OnFontRebuilt;
                }
                return font;
            }
        }

        static void OnFontRebuilt(Font f)
        {
            if (f == font && textMat != null) textMat.mainTexture = f.material.mainTexture;
        }

        public static Material TextMaterial()
        {
            if (textMat == null)
            {
                Game7Assets a = I;
                if (a != null && a.textBase != null) textMat = new Material(a.textBase);
                else
                {
                    Shader sh = Shader.Find("Game7/Text");
                    textMat = sh != null ? new Material(sh) : new Material(DefaultFont.material);
                }
                textMat.mainTexture = DefaultFont.material.mainTexture;
            }
            return textMat;
        }

        /// <summary>Creates a TextMesh. lineHeight is in meters (local units).</summary>
        public static TextMesh Text(Transform parent, string s, Vector3 localPos, float lineHeight, Color color,
                                    TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            GameObject go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.font = DefaultFont;
            tm.fontSize = 64;
            tm.characterSize = lineHeight * 10f / 64f;
            tm.anchor = anchor;
            bool left = anchor == TextAnchor.UpperLeft || anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.LowerLeft;
            tm.alignment = left ? TextAlignment.Left : TextAlignment.Center;
            tm.richText = false;
            tm.color = color;
            tm.text = s;
            MeshRenderer r = go.GetComponent<MeshRenderer>();
            if (r == null) r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = TextMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return tm;
        }
    }
}
