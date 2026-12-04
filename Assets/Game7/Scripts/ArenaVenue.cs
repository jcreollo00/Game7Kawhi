using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>
    /// The look of the Scotiabank Arena as of 2019, from reference photos:
    ///  - maple court, red paint, wide red apron with TORONTO lettering, charcoal floor
    ///  - black-seat 100 level, gold 200 club level, lit suite ring, steep 300 level in alternating
    ///    gold / maroon sections; light stair aisles and dark tunnel openings
    ///  - two LED ribbon rings, a big 4-sided center-hung video board showing a live broadcast camera
    ///  - steel roof trusses with light rigs, blue championship-year banners and red division banners
    /// No team or sponsor logos are reproduced.
    /// </summary>
    public partial class ArenaBuilder
    {
        [Header("Scotiabank look")]
        public Color courtRed = new Color(0.58f, 0.02f, 0.05f);
        public Color floorCharcoal = new Color(0.10f, 0.10f, 0.11f);
        public Color seatBlack = new Color(0.07f, 0.07f, 0.08f);
        public Color seatGold = new Color(0.72f, 0.47f, 0.12f);
        public Color seatMaroon = new Color(0.28f, 0.08f, 0.07f);
        public Color concrete = new Color(0.17f, 0.17f, 0.18f);
        public Color stairs = new Color(0.5f, 0.5f, 0.5f);
        public float apronWidth = 1.5f;
        [Tooltip("Show a live broadcast view on the video board (costs a second, small camera render).")]
        public bool liveVideoBoard = true;

        [Header("Arena lighting (bright court, darker bowl)")]
        [Tooltip("The court spotlights hang ~33 m up and URP lights fall off with distance squared, " +
                 "so they need a big number to actually light the floor.")]
        public float courtLightIntensity = 900f;
        [Range(10f, 90f)] public float courtLightAngle = 58f;
        [Tooltip("Ambient light at runtime (0 = black). Lower = darker stands and more focus on the court.")]
        [Range(0f, 1f)] public float ambientBrightness = 0.2f;
        [Tooltip("Intensity of the scene's main directional light at runtime (it lights the stands as much as the court).")]
        [Range(0f, 2f)] public float overheadLightIntensity = 0.45f;
        [Tooltip("Turn off to keep the scene's own lighting settings.")]
        public bool applyArenaLighting = true;

        /// <summary>Darker bowl, brighter floor. Uses absolute values so it never compounds between Play sessions.</summary>
        void ApplyArenaLighting()
        {
            if (!applyArenaLighting) return;
            float b = ambientBrightness;
            if (RenderSettings.ambientMode == AmbientMode.Trilight || RenderSettings.ambientMode == AmbientMode.Flat)
            {
                RenderSettings.ambientSkyColor = new Color(b, b, b * 1.1f);
                RenderSettings.ambientEquatorColor = new Color(b * 0.8f, b * 0.76f, b * 0.76f);
                RenderSettings.ambientGroundColor = new Color(b * 0.85f, b * 0.62f, b * 0.45f);
                RenderSettings.ambientLight = RenderSettings.ambientSkyColor;
            }
            Light sun = RenderSettings.sun;
            if (sun == null)
                foreach (Light l in FindObjectsByType<Light>())
                    if (l.type == LightType.Directional) { sun = l; break; }
            if (sun != null) sun.intensity = overheadLightIntensity;
        }

        Camera broadcastCam;
        RenderTexture broadcastRT;
        Vector3 camLook;
        readonly List<Light> courtLights = new List<Light>();

        static readonly float[] LongAisles = { -10.5f, -3.5f, 3.5f, 10.5f };
        static readonly float[] EndAisles = { 0f };
        static readonly float[] CornerAisles = { 22.5f, 67.5f };

        // ================= aisles, tunnels, sections =================
        static void Corner(Vector3 p, out float theta, out float radius)
        {
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR;
            float dx = Mathf.Abs(p.x) - cx, dz = Mathf.Abs(p.z) - cz;
            radius = Mathf.Sqrt(dx * dx + dz * dz);
            theta = Mathf.Atan2(dz, dx) * Mathf.Rad2Deg;
        }

        /// <summary>True where a stair aisle runs (no seats there).</summary>
        public static bool InAisle(Vector3 p, float halfWidth = 0.6f)
        {
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR;
            if (Mathf.Abs(p.x) <= cx) { foreach (float a in LongAisles) if (Mathf.Abs(p.x - a) < halfWidth) return true; return false; }
            if (Mathf.Abs(p.z) <= cz) { foreach (float a in EndAisles) if (Mathf.Abs(p.z - a) < halfWidth) return true; return false; }
            Corner(p, out float th, out float rad);
            foreach (float a in CornerAisles) if (Mathf.Abs(th - a) * Mathf.Deg2Rad * rad < halfWidth) return true;
            return false;
        }

        /// <summary>True inside a tunnel (vomitory) opening in the lower bowl.</summary>
        public static bool InTunnel(Vector3 p, int row)
        {
            if (row < 9 || row > 15) return false;
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR;
            if (Mathf.Abs(p.x) <= cx) return Mathf.Abs(Mathf.Abs(p.x) - 7f) < 1.3f;
            if (Mathf.Abs(p.z) <= cz) return false;
            Corner(p, out float th, out float rad);
            return Mathf.Abs(th - 45f) * Mathf.Deg2Rad * rad < 1.3f;
        }

        public static bool SeatBlocked(Vector3 p, int row) { return InAisle(p) || InTunnel(p, row); }

        static int SectionIndex(Vector3 p)
        {
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR;
            if (Mathf.Abs(p.x) <= cx) return Mathf.FloorToInt((p.x + 14f) / 7f) + (p.z > 0 ? 0 : 10);
            if (Mathf.Abs(p.z) <= cz) return (p.x > 0 ? 20 : 24) + (p.z > 0 ? 1 : 0);
            Corner(p, out float th, out float rad);
            int quad = (p.x > 0 ? 0 : 2) + (p.z > 0 ? 0 : 1);
            return 30 + quad * 3 + Mathf.Clamp(Mathf.FloorToInt(th / 30f), 0, 2);
        }

        Color SeatColor(int row, Vector3 p)
        {
            Row r = Rows()[row];
            if (r.club) return seatGold;
            if (!r.upper) return seatBlack;
            return SectionIndex(p) % 2 == 0 ? seatGold : seatMaroon;
        }

        // ================= ring geometry =================
        /// <summary>Ring with the straight sides subdivided (same point count for every offset).</summary>
        public static List<Vector3> RingFine(float offset, float y, int segPerCorner = 12, float step = 1.4f)
        {
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR, R = CornerR + offset;
            int[] sx = { 1, -1, -1, 1 };
            int[] sz = { 1, 1, -1, -1 };
            List<Vector3> pts = new List<Vector3>();
            for (int k = 0; k < 4; k++)
            {
                for (int j = 0; j <= segPerCorner; j++)
                {
                    float a = (k * 90f + 90f * j / segPerCorner) * Mathf.Deg2Rad;
                    pts.Add(new Vector3(sx[k] * cx + R * Mathf.Cos(a), y, sz[k] * cz + R * Mathf.Sin(a)));
                }
                // straight edge to the next corner
                int k2 = (k + 1) % 4;
                float a0 = (k * 90f + 90f) * Mathf.Deg2Rad;
                Vector3 from = new Vector3(sx[k] * cx + R * Mathf.Cos(a0), y, sz[k] * cz + R * Mathf.Sin(a0));
                Vector3 to = new Vector3(sx[k2] * cx + R * Mathf.Cos(a0), y, sz[k2] * cz + R * Mathf.Sin(a0));
                int n = Mathf.Max(1, Mathf.CeilToInt((to - from).magnitude / step));
                for (int i = 1; i < n; i++) pts.Add(Vector3.Lerp(from, to, i / (float)n));
            }
            return pts;
        }

        /// <summary>Vertical band around the bowl with UVs (u = meters / uScale), facing the court.</summary>
        static Mesh Band(string name, float offset, float y0, float y1, float uScale)
        {
            List<Vector3> lo = RingFine(offset, y0), hi = RingFine(offset, y1);
            List<Vector3> v = new List<Vector3>();
            List<Vector2> uv = new List<Vector2>();
            List<int> t = new List<int>();
            float u = 0f;
            int n = lo.Count;
            for (int i = 0; i <= n; i++)
            {
                int k = i % n;
                if (i > 0) u += (lo[k] - lo[i - 1]).magnitude / uScale;
                v.Add(lo[k]); uv.Add(new Vector2(u, 0));
                v.Add(hi[k]); uv.Add(new Vector2(u, 1));
            }
            for (int i = 0; i < n; i++)
            {
                int a = i * 2, b = a + 1, c = a + 3, d = a + 2;
                t.Add(a); t.Add(b); t.Add(c); t.Add(a); t.Add(c); t.Add(d);   // one side
                t.Add(a); t.Add(c); t.Add(b); t.Add(a); t.Add(d); t.Add(c);   // other side
            }
            Mesh m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        // ================= textures =================
        static Texture2D WoodTexture()
        {
            int W = 512, H = 256;                       // one tile = 4 m x 2 m
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "Maple", wrapMode = TextureWrapMode.Repeat, anisoLevel = 4 };
            Color32[] px = new Color32[W * H];
            System.Random r = new System.Random(7);
            float plank = 0.057f;                       // 2.25 in strips
            int planks = Mathf.CeilToInt(2f / plank);
            float[] offs = new float[planks], lens = new float[planks];
            for (int j = 0; j < planks; j++) { offs[j] = (float)r.NextDouble() * 2f; lens[j] = 0.9f + (float)r.NextDouble() * 0.9f; }
            for (int y = 0; y < H; y++)
            {
                float vm = y / (float)H * 2f;
                int j = Mathf.Min(planks - 1, (int)(vm / plank));
                float inPlank = (vm - j * plank) / plank;
                for (int x = 0; x < W; x++)
                {
                    float um = x / (float)W * 4f;
                    float pos = um + offs[j];
                    int board = Mathf.FloorToInt(pos / lens[j]);
                    float along = pos - board * lens[j];
                    int h = (board * 73856093) ^ (j * 19349663);
                    float tone = 0.9f + ((h & 255) / 255f) * 0.16f;
                    float grain = 0.025f * Mathf.Sin(um * 55f + (h & 63)) + 0.015f * Mathf.Sin(um * 170f + j);
                    float k = tone + grain;
                    if (inPlank < 0.06f || along < 0.006f) k *= 0.8f;
                    Color c = new Color(0.86f * k, 0.70f * k, 0.50f * k);
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        static Texture2D RibbonTexture()
        {
            int W = 512, H = 16;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "Ribbon", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point };
            Color32[] px = new Color32[W * H];
            System.Random r = new System.Random(19);
            Color[] palette =
            {
                new Color(0.85f, 0.05f, 0.1f), new Color(0.95f, 0.95f, 0.95f), new Color(0.05f, 0.05f, 0.06f),
                new Color(0.1f, 0.65f, 0.3f), new Color(0.1f, 0.35f, 0.85f), new Color(0.95f, 0.6f, 0.1f)
            };
            int x0 = 0;
            while (x0 < W)
            {
                int w = 24 + r.Next(48);
                Color bg = palette[r.Next(palette.Length)];
                Color fg = palette[r.Next(palette.Length)];
                int pattern = r.Next(3);
                for (int x = x0; x < Mathf.Min(W, x0 + w); x++)
                    for (int y = 0; y < H; y++)
                    {
                        bool dot = pattern == 0 ? (y > 4 && y < 12 && ((x / 3) % 3 != 0) && ((x - x0) % 12 < 9))
                                 : pattern == 1 ? (y == 7 || y == 8)
                                 : ((x - x0) < 4);
                        px[y * W + x] = dot ? fg : bg;
                    }
                x0 += w;
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        static Texture2D SuiteTexture()
        {
            int W = 64, H = 32;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "Suites", wrapMode = TextureWrapMode.Repeat };
            Color32[] px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    bool frame = x % 16 < 2 || y < 3 || y > 27;
                    float warm = 0.75f + 0.25f * Mathf.Sin(x * 0.3f);
                    px[y * W + x] = frame ? new Color(0.04f, 0.04f, 0.05f) : new Color(0.95f * warm, 0.72f * warm, 0.45f * warm);
                }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        Material MakeRibbonMaterial()
        {
            Material m = Game7Assets.UnlitUnique(Color.white);
            Texture2D t = RibbonTexture();
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
            m.mainTexture = t;
            return m;
        }

        static Material Textured(Material baseMat, Texture tex, Vector2 tiling)
        {
            Material m = new Material(baseMat);
            if (m.HasProperty("_BaseMap")) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", tiling); }
            m.mainTexture = tex;
            m.mainTextureScale = tiling;
            return m;
        }

        // ================= floor + court =================
        GameObject Floor()
        {
            GameObject f = Box("Floor", new Vector3(0, -0.05f, 0),
                new Vector3(2 * (HalfL + Margin) + 4, 0.1f, 2 * (HalfW + Margin) + 4), Game7Assets.Lit(floorCharcoal, 0.3f), true);
            f.GetComponent<Renderer>().receiveShadows = true;

            Material red = Game7Assets.Lit(courtRed, 0.65f);
            GameObject apronGO = Box("Red Apron", new Vector3(0, -0.006f, 0),
                new Vector3(2 * (HalfL + apronWidth), 0.012f, 2 * (HalfW + apronWidth)), red);
            apronGO.GetComponent<Renderer>().receiveShadows = true;

            Material maple = Textured(Game7Assets.Lit(Color.white, 0.62f), WoodTexture(), new Vector2(2 * HalfL / 4f, 2 * HalfW / 2f));
            GameObject court = Box("Court (maple)", new Vector3(0, -0.004f, 0), new Vector3(2 * HalfL, 0.012f, 2 * HalfW), maple);
            court.GetComponent<Renderer>().receiveShadows = true;

            for (int s = -1; s <= 1; s += 2)
                Box("Paint", new Vector3(s * (HalfL - 5.79f * 0.5f), -0.003f, 0), new Vector3(5.79f, 0.012f, 4.88f), red);

            // center court (original design in team colors, no team logo)
            GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Center Circle Fill";
            Destroy(disc.GetComponent<Collider>());
            disc.transform.SetParent(transform, false);
            disc.transform.localPosition = new Vector3(0, -0.0005f, 0);
            disc.transform.localScale = new Vector3(3.6f, 0.0035f, 3.6f);
            disc.GetComponent<Renderer>().sharedMaterial = red;
            disc.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            MeshKit ring = new MeshKit();
            ring.Strip(MeshKit.Circle(new Vector3(0, 0.0045f, 0), 1.72f, 0, 360, 72), 0.16f, Vector3.up, false);
            ring.Strip(MeshKit.Circle(new Vector3(0, 0.0045f, 0), 1.48f, 0, 360, 72), 0.05f, Vector3.up, false);
            MeshObj("Center Circle Ring", ring.ToMesh("CenterRing"), Game7Assets.Unlit(new Color(0.04f, 0.04f, 0.05f)));
            Color chalk = new Color(0.96f, 0.96f, 0.96f);
            TextMesh cc1 = Game7Assets.Text(transform, "TORONTO", new Vector3(0, 0.007f, 0.18f), 0.62f, chalk);
            cc1.transform.localRotation = Quaternion.Euler(90, 0, 0);
            TextMesh cc2 = Game7Assets.Text(transform, "GAME 7", new Vector3(0, 0.007f, -0.5f), 0.34f, chalk);
            cc2.transform.localRotation = Quaternion.Euler(90, 0, 0);

            // TORONTO lettering on the apron
            Color ink = new Color(0.04f, 0.04f, 0.05f);
            float side = HalfW + apronWidth * 0.5f;
            TextMesh t1 = Game7Assets.Text(transform, "TORONTO", new Vector3(0, 0.012f, -side), 0.95f, ink);
            t1.transform.localRotation = Quaternion.Euler(90, 0, 0);
            TextMesh t2 = Game7Assets.Text(transform, "TORONTO", new Vector3(0, 0.012f, side), 0.95f, ink);
            t2.transform.localRotation = Quaternion.Euler(90, 180, 0);
            float end = HalfL + apronWidth * 0.5f;
            TextMesh t3 = Game7Assets.Text(transform, "TORONTO", new Vector3(end, 0.012f, 0), 0.8f, ink);
            t3.transform.localRotation = Quaternion.Euler(90, -90, 0);
            TextMesh t4 = Game7Assets.Text(transform, "TORONTO", new Vector3(-end, 0.012f, 0), 0.8f, ink);
            t4.transform.localRotation = Quaternion.Euler(90, 90, 0);
            return f;
        }

        void CourtLines()
        {
            MeshKit k = new MeshKit();
            float y = 0.005f, w = 0.05f;
            Vector3 up = Vector3.up;
            k.Strip(new List<Vector3> { new Vector3(-HalfL, y, -HalfW), new Vector3(-HalfL, y, HalfW),
                                        new Vector3(HalfL, y, HalfW), new Vector3(HalfL, y, -HalfW) }, w, up, true);
            float ax = HalfL + apronWidth, az = HalfW + apronWidth;
            k.Strip(new List<Vector3> { new Vector3(-ax, y, -az), new Vector3(-ax, y, az),
                                        new Vector3(ax, y, az), new Vector3(ax, y, -az) }, 0.09f, up, true);
            k.Segment(new Vector3(0, y, -HalfW), new Vector3(0, y, HalfW), w, up);
            k.Strip(MeshKit.Circle(new Vector3(0, y, 0), 1.83f, 0, 360, 48), w, up, false);
            k.Strip(MeshKit.Circle(new Vector3(0, y, 0), 0.61f, 0, 360, 32), w, up, false);

            for (int s = -1; s <= 1; s += 2)
            {
                float hoopX = s * (HalfL - HoopFromBaseline);
                float ftX = s * (HalfL - 5.79f);
                k.Strip(new List<Vector3> { new Vector3(s * HalfL, y, -2.44f), new Vector3(ftX, y, -2.44f),
                                            new Vector3(ftX, y, 2.44f), new Vector3(s * HalfL, y, 2.44f) }, w, up, false);
                k.Strip(MeshKit.Circle(new Vector3(ftX, y, 0), 1.83f, 0, 360, 40), w, up, false);
                float alpha = Mathf.Asin(6.71f / 7.24f) * Mathf.Rad2Deg;
                float meetX = hoopX - s * 7.24f * Mathf.Cos(alpha * Mathf.Deg2Rad);
                k.Segment(new Vector3(s * HalfL, y, 6.71f), new Vector3(meetX, y, 6.71f), w, up);
                k.Segment(new Vector3(s * HalfL, y, -6.71f), new Vector3(meetX, y, -6.71f), w, up);
                List<Vector3> arc = new List<Vector3>();
                for (int i = 0; i <= 40; i++)
                {
                    float a = Mathf.Deg2Rad * Mathf.Lerp(-alpha, alpha, i / 40f);
                    arc.Add(new Vector3(hoopX - s * 7.24f * Mathf.Cos(a), y, 7.24f * Mathf.Sin(a)));
                }
                k.Strip(arc, w, up, false);
                List<Vector3> ra = new List<Vector3>();
                for (int i = 0; i <= 20; i++)
                {
                    float a = Mathf.Deg2Rad * Mathf.Lerp(-90, 90, i / 20f);
                    ra.Add(new Vector3(hoopX - s * 1.22f * Mathf.Cos(a), y, 1.22f * Mathf.Sin(a)));
                }
                k.Strip(ra, w, up, false);
                // lane hash marks
                for (int m = 0; m < 4; m++)
                {
                    float hx = s * (HalfL - 2.13f - m * 0.91f);
                    k.Segment(new Vector3(hx, y, 2.44f), new Vector3(hx, y, 2.6f), 0.05f, up);
                    k.Segment(new Vector3(hx, y, -2.44f), new Vector3(hx, y, -2.6f), 0.05f, up);
                }
            }
            MeshObj("Court Lines", k.ToMesh("CourtLines"), Game7Assets.Unlit(new Color(0.05f, 0.05f, 0.06f)));
        }

        // ================= seating bowl =================
        GameObject[] Bowl()
        {
            List<Row> rows = Rows();
            MeshKit conc = new MeshKit(), stair = new MeshKit(), tunnel = new MeshKit();
            Dictionary<Color, MeshKit> seats = new Dictionary<Color, MeshKit>();
            float prevH = 0f;
            for (int i = 0; i < rows.Count; i++)
            {
                Row r = rows[i];
                List<Vector3> inner = RingFine(r.start, r.height);
                List<Vector3> low = RingFine(r.start, prevH);
                List<Vector3> outer = RingFine(r.start + r.depth, r.height);
                int n = inner.Count;
                for (int j = 0; j < n; j++)
                {
                    int j2 = (j + 1) % n;
                    Vector3 mid = (inner[j] + inner[j2] + outer[j] + outer[j2]) * 0.25f;
                    bool tun = InTunnel(mid, i);
                    bool aisle = !r.concourse && InAisle(mid, 0.55f);
                    MeshKit tread = tun ? tunnel : aisle ? stair : conc;
                    tread.Quad(inner[j], inner[j2], outer[j2], outer[j]);
                    (tun ? tunnel : conc).Quad(low[j], low[j2], inner[j2], inner[j]);
                    if (r.concourse || aisle || tun) continue;

                    Color c = SeatColor(i, mid);
                    if (!seats.TryGetValue(c, out MeshKit sk)) { sk = new MeshKit(); seats[c] = sk; }
                    Vector3 d0 = (outer[j] - inner[j]), d1 = (outer[j2] - inner[j2]);
                    Vector3 up = Vector3.up;
                    // seat pan
                    Vector3 p0 = inner[j] + d0 * 0.3f + up * 0.42f, p1 = inner[j2] + d1 * 0.3f + up * 0.42f;
                    Vector3 p2 = inner[j2] + d1 * 0.72f + up * 0.42f, p3 = inner[j] + d0 * 0.72f + up * 0.42f;
                    sk.Quad(p0, p1, p2, p3);
                    // seat back
                    Vector3 b0 = inner[j] + d0 * 0.74f + up * 0.4f, b1 = inner[j2] + d1 * 0.74f + up * 0.4f;
                    Vector3 b2 = inner[j2] + d1 * 0.86f + up * 0.9f, b3 = inner[j] + d0 * 0.86f + up * 0.9f;
                    sk.Quad(b0, b1, b2, b3);
                }
                prevH = r.height;
            }
            Row last = rows[rows.Count - 1];
            List<Vector3> wb = RingFine(last.start + last.depth, last.height);
            List<Vector3> wt = RingFine(last.start + last.depth, RoofH);
            for (int j = 0; j < wb.Count; j++)
            {
                int j2 = (j + 1) % wb.Count;
                conc.Quad(wb[j], wb[j2], wt[j2], wt[j]);
            }

            GameObject c0 = MeshObj("Bowl Concrete", conc.ToMesh("BowlConcrete"), Game7Assets.Lit(concrete, 0.1f), true);
            MeshObj("Bowl Stairs", stair.ToMesh("BowlStairs"), Game7Assets.Lit(stairs, 0.1f), true);
            MeshObj("Bowl Tunnels", tunnel.ToMesh("BowlTunnels"), Game7Assets.Unlit(new Color(0.015f, 0.015f, 0.02f)), true);
            foreach (KeyValuePair<Color, MeshKit> kv in seats)
                MeshObj("Seats", kv.Value.ToMesh("Seats"), Game7Assets.Lit(kv.Key, 0.25f));

            // LED ribbons: club fascia and the 300-level fascia
            Row club0 = rows[ClubRow(0)];
            Row suites = rows[SuiteRing];
            Row up0 = rows[UpperRow(0)];
            MeshObj("LED Ribbon (club)", Band("RibbonClub", club0.start - 0.03f, rows[LowerRows].height + 0.2f, club0.height - 0.15f, 3f), ribbonMat);
            MeshObj("LED Ribbon (300 level)", Band("RibbonUpper", up0.start - 0.03f, up0.height - 1.0f, up0.height - 0.15f, 3f), ribbonMat);
            Material suiteMat = Textured(Game7Assets.UnlitUnique(Color.white), SuiteTexture(), Vector2.one);
            MeshObj("Suite Windows", Band("Suites", up0.start - 0.02f, suites.height + 0.25f, suites.height + 2.4f, 2.6f), suiteMat);
            return new[] { c0, null };
        }

        // ================= roof, trusses, banners, lights =================
        void Roof()
        {
            float X = 64f, Z = 56f;
            MeshKit k = new MeshKit();
            k.Quad(new Vector3(-X, RoofH, -Z), new Vector3(-X, RoofH, Z), new Vector3(X, RoofH, Z), new Vector3(X, RoofH, -Z));
            roofGO = MeshObj("Roof", k.ToMesh("Roof"), Game7Assets.Unlit(new Color(0.03f, 0.035f, 0.045f)));
            Transform rt = roofGO.transform;

            // steel trusses spanning the short axis, with diagonal webs, plus purlins
            MeshKit steel = new MeshKit();
            float top = RoofH - 0.4f, bot = RoofH - 2.6f;
            for (float x = -56f; x <= 56.1f; x += 7f)
            {
                steel.Box(new Vector3(x, top, 0), new Vector3(0.35f, 0.35f, 2 * 50f), Quaternion.identity);
                steel.Box(new Vector3(x, bot, 0), new Vector3(0.35f, 0.35f, 2 * 50f), Quaternion.identity);
                for (float z = -49f; z < 49f; z += 2.8f)
                {
                    Vector3 a = new Vector3(x, bot, z), b = new Vector3(x, top, z + 1.4f);
                    Vector3 c = new Vector3(x, bot, z + 2.8f);
                    AddStrut(steel, a, b, 0.14f);
                    AddStrut(steel, b, c, 0.14f);
                }
            }
            for (float z = -42f; z <= 42.1f; z += 14f)
                steel.Box(new Vector3(0, bot, z), new Vector3(2 * 57f, 0.25f, 0.25f), Quaternion.identity);
            // catwalk ring around the video board
            steel.Box(new Vector3(0, RoofH - 6f, 7f), new Vector3(18f, 0.15f, 1.2f), Quaternion.identity);
            steel.Box(new Vector3(0, RoofH - 6f, -7f), new Vector3(18f, 0.15f, 1.2f), Quaternion.identity);
            steel.Box(new Vector3(9f, RoofH - 6f, 0), new Vector3(1.2f, 0.15f, 15f), Quaternion.identity);
            steel.Box(new Vector3(-9f, RoofH - 6f, 0), new Vector3(1.2f, 0.15f, 15f), Quaternion.identity);
            MeshObj("Roof Trusses", steel.ToMesh("Trusses"), Game7Assets.Lit(new Color(0.22f, 0.23f, 0.25f), 0.35f), false, rt);

            // light rigs and speaker clusters
            MeshKit lamps = new MeshKit(), spk = new MeshKit();
            for (float x = -21f; x <= 21.1f; x += 7f)
                for (float z = -12f; z <= 12.1f; z += 4f)
                    lamps.Box(new Vector3(x, bot - 0.3f, z), new Vector3(0.5f, 0.15f, 0.5f), Quaternion.identity);
            for (int i = 0; i < 8; i++)
            {
                float a = i * 45f * Mathf.Deg2Rad;
                spk.Box(new Vector3(Mathf.Cos(a) * 11f, RoofH - 9f, Mathf.Sin(a) * 9f), new Vector3(1.2f, 2.6f, 1.2f), Quaternion.Euler(0, -i * 45f, 0));
            }
            MeshObj("Light Rigs", lamps.ToMesh("Lamps"), Game7Assets.Unlit(new Color(1f, 0.97f, 0.88f)), false, rt);
            MeshObj("Speaker Clusters", spk.ToMesh("Speakers"), Game7Assets.Lit(new Color(0.04f, 0.04f, 0.05f), 0.2f), false, rt);

            // court lights (bright court, darker bowl like the photos)
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    GameObject lg = new GameObject("Court Light");
                    lg.transform.SetParent(rt, false);
                    lg.transform.localPosition = new Vector3(sx * 9f, bot - 0.5f, sz * 5f);
                    lg.transform.LookAt(lg.transform.parent.TransformPoint(new Vector3(sx * 6f, 0, sz * 2.5f)));
                    Light l = lg.AddComponent<Light>();
                    l.type = LightType.Spot;
                    l.spotAngle = courtLightAngle;
                    l.range = 60f;
                    l.intensity = courtLightIntensity;
                    l.color = new Color(1f, 0.97f, 0.92f);
                    l.shadows = LightShadows.None;
                    courtLights.Add(l);
                }

            // championship banners (years only, no logos)
            int[] cups = { 1918, 1922, 1932, 1942, 1945, 1947, 1948, 1949, 1951, 1962, 1963, 1964, 1967 };
            Material blue = Game7Assets.Lit(new Color(0.02f, 0.18f, 0.5f), 0.2f);
            Material red = Game7Assets.Lit(new Color(0.72f, 0.05f, 0.08f), 0.2f);
            for (int i = 0; i < cups.Length; i++)
            {
                float z = -15.6f + i * 2.6f;
                Vector3 pos = new Vector3(-44f, RoofH - 6.5f, z);
                Box("Banner " + cups[i], pos, new Vector3(0.05f, 5.2f, 2.1f), blue, false, false, rt);
                TextMesh tm = Game7Assets.Text(rt, cups[i] + "\n\nCHAMPIONS", pos + new Vector3(0.04f, 0.8f, 0), 0.42f, Color.white);
                tm.transform.localRotation = Quaternion.Euler(0, -90, 0);
                tm.characterSize *= 0.8f;
            }
            int[] division = { 2007, 2014, 2015, 2016, 2018 };
            for (int i = 0; i < division.Length; i++)
            {
                float x = -8.4f + i * 4.2f;
                Vector3 pos = new Vector3(x, RoofH - 7f, 40f);
                Box("Division Banner " + division[i], pos, new Vector3(2.4f, 6f, 0.05f), red, false, false, rt);
                TextMesh tm = Game7Assets.Text(rt, "ATLANTIC\nDIVISION\nCHAMPIONS\n\n" + division[i], pos + new Vector3(0, 0.6f, -0.04f), 0.38f, Color.white);
                tm.characterSize *= 0.75f;
            }
        }

        static void AddStrut(MeshKit k, Vector3 a, Vector3 b, float w)
        {
            Vector3 d = b - a;
            k.Box((a + b) * 0.5f, new Vector3(w, d.magnitude, w), Quaternion.FromToRotation(Vector3.up, d));
        }

        // ================= center-hung video board =================
        void Jumbotron()
        {
            Transform j = new GameObject("Video Board").transform;
            j.SetParent(transform, false);
            j.localPosition = new Vector3(0, 21f, 0);
            Material frame = Game7Assets.Lit(new Color(0.03f, 0.03f, 0.035f), 0.4f);

            // long screens face the sidelines (most of the seats), short ones face the baselines
            Box("Body", Vector3.zero, new Vector3(11.4f, 6.6f, 7.6f), frame, false, false, j);
            Material screen = Game7Assets.Unlit(new Color(0.02f, 0.03f, 0.06f));
            if (liveVideoBoard) screen = MakeBroadcastScreen(j);
            AddScreen(j, screen, new Vector3(0, 0.3f, -3.82f), 0f, new Vector2(11f, 6f));
            AddScreen(j, screen, new Vector3(0, 0.3f, 3.82f), 180f, new Vector2(11f, 6f));
            AddScreen(j, screen, new Vector3(5.72f, 0.3f, 0), -90f, new Vector2(7.2f, 6f));
            AddScreen(j, screen, new Vector3(-5.72f, 0.3f, 0), 90f, new Vector2(7.2f, 6f));
            AddScoreBug(j, new Vector3(0, 0.3f, -3.82f), 0f, new Vector2(11f, 6f));
            AddScoreBug(j, new Vector3(0, 0.3f, 3.82f), 180f, new Vector2(11f, 6f));
            AddScoreBug(j, new Vector3(5.72f, 0.3f, 0), -90f, new Vector2(7.2f, 6f));
            AddScoreBug(j, new Vector3(-5.72f, 0.3f, 0), 90f, new Vector2(7.2f, 6f));

            // score ring under the screens, crown on top, small underbelly
            Box("Score Ring", new Vector3(0, -3.75f, 0), new Vector3(11.7f, 1.3f, 7.9f), frame, false, false, j);
            Box("Score Ring LED", new Vector3(0, -3.2f, 0), new Vector3(11.75f, 0.22f, 7.95f), ribbonMat, false, false, j);
            Box("Crown", new Vector3(0, 3.75f, 0), new Vector3(11f, 0.9f, 7.2f), frame, false, false, j);
            Box("Crown LED", new Vector3(0, 3.75f, 0), new Vector3(11.05f, 0.5f, 7.25f), ribbonMat, false, false, j);
            Box("Underbelly", new Vector3(0, -5.3f, 0), new Vector3(6.2f, 1.8f, 4.2f), frame, false, false, j);
            AddScreen(j, screen, new Vector3(0, -5.3f, -2.12f), 0f, new Vector2(5.9f, 1.6f));
            AddScreen(j, screen, new Vector3(0, -5.3f, 2.12f), 180f, new Vector2(5.9f, 1.6f));

            AddJumboText(j, new Vector3(0, -3.75f, -3.97f), 0, 0.55f);
            AddJumboText(j, new Vector3(0, -3.75f, 3.97f), 180, 0.55f);
            AddJumboText(j, new Vector3(5.87f, -3.75f, 0), -90, 0.4f);
            AddJumboText(j, new Vector3(-5.87f, -3.75f, 0), 90, 0.4f);

            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Cable", new Vector3(sx * 3f, (RoofH - 21f) * 0.5f + 3.3f, sz * 4.5f), new Vector3(0.05f, RoofH - 24f, 0.05f),
                        Game7Assets.Unlit(Color.black), false, false, j);
        }

        void AddScreen(Transform parent, Material m, Vector3 pos, float yRot, Vector2 size)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Screen";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.localPosition = pos;
            q.transform.localRotation = Quaternion.Euler(0, yRot, 0);
            q.transform.localScale = new Vector3(size.x, size.y, 1f);
            Renderer r = q.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ---- TV-style score bug on each big screen, plus a "RAPTORS WIN" banner after the final horn ----
        readonly List<TextMesh> bugTor = new List<TextMesh>(), bugPhi = new List<TextMesh>(), bugClock = new List<TextMesh>();
        readonly List<GameObject> winBanners = new List<GameObject>();
        Material bannerMat;
        bool bannerShown;

        void AddScoreBug(Transform board, Vector3 pos, float yRot, Vector2 size)
        {
            Transform t = new GameObject("Score Bug").transform;
            t.SetParent(board, false);
            t.localPosition = pos;
            t.localRotation = Quaternion.Euler(0, yRot, 0);
            float W = size.x, H = size.y;
            float k = Mathf.Clamp(W / 11f, 0.7f, 1f);        // narrower end screens get slightly smaller type

            Material red = Game7Assets.Unlit(new Color(0.75f, 0.04f, 0.1f));
            Material navy = Game7Assets.Unlit(new Color(0.02f, 0.2f, 0.55f));
            Material black = Game7Assets.Unlit(new Color(0.02f, 0.02f, 0.025f));
            Material white = Game7Assets.Unlit(new Color(0.95f, 0.95f, 0.95f));

            // bottom bar: [ RAPTORS 90 ][ 76ERS 90 ][ 4TH 4.2 ]
            float bw = W * 0.86f, bh = 0.85f * k, y = -H * 0.5f + 0.2f + bh * 0.5f;
            float[] widths = { 0.36f, 0.36f, 0.28f };
            Material[] mats = { red, navy, black };
            float x = -bw * 0.5f;
            for (int i = 0; i < 3; i++)
            {
                float cw = bw * widths[i];
                Panel(t, new Vector3(x + cw * 0.5f, y, -0.015f), new Vector2(cw, bh), mats[i]);
                TextMesh tm = Game7Assets.Text(t, "", new Vector3(x + cw * 0.5f, y, -0.03f), 0.5f * k, Color.white);
                (i == 0 ? bugTor : i == 1 ? bugPhi : bugClock).Add(tm);
                x += cw;
            }
            Panel(t, new Vector3(0, y + bh * 0.5f + 0.03f, -0.016f), new Vector2(bw, 0.06f), white);   // thin trim line

            // win banner across the top (hidden until the ball drops)
            if (bannerMat == null) bannerMat = Game7Assets.UnlitUnique(new Color(0.75f, 0.04f, 0.1f));
            GameObject banner = new GameObject("Win Banner");
            banner.transform.SetParent(t, false);
            float bny = H * 0.5f - 0.95f * k;
            Panel(banner.transform, new Vector3(0, bny, -0.015f), new Vector2(W * 0.92f, 1.55f * k), bannerMat);
            Game7Assets.Text(banner.transform, "RAPTORS WIN 92-90", new Vector3(0, bny + 0.25f * k, -0.03f), 0.68f * k, Color.white);
            Game7Assets.Text(banner.transform, "SERIES 4-3  ·  EAST FINALS NEXT", new Vector3(0, bny - 0.42f * k, -0.03f), 0.34f * k,
                new Color(1f, 0.92f, 0.75f));
            banner.SetActive(false);
            winBanners.Add(banner);
        }

        void Panel(Transform parent, Vector3 pos, Vector2 size, Material m)
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Panel";
            Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(parent, false);
            q.transform.localPosition = pos;
            q.transform.localScale = new Vector3(size.x, size.y, 1f);
            Renderer r = q.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        void UpdateScoreBug(Game7Director d, bool made, float clock)
        {
            string tor = "RAPTORS  " + (made ? "92" : "90");
            string phi = "76ERS  90";
            string clk = clock > 0.0001f ? "4TH  " + clock.ToString("0.0") : (made ? "FINAL" : "4TH  0.0");
            foreach (TextMesh tm in bugTor) tm.text = tor;
            foreach (TextMesh tm in bugPhi) tm.text = phi;
            foreach (TextMesh tm in bugClock) tm.text = clk;

            bool show = made && !d.Waiting;
            if (show != bannerShown)
            {
                foreach (GameObject b in winBanners) b.SetActive(show);
                bannerShown = show;
            }
        }

        void PulseBanner(Game7Director d)
        {
            if (!bannerShown || bannerMat == null) return;
            float u = 0.5f + 0.5f * Mathf.Sin(d.AnimTime * 5f);
            Game7Assets.Tint(bannerMat, Color.Lerp(new Color(0.6f, 0.02f, 0.08f), new Color(0.95f, 0.1f, 0.16f), u));
        }

        void AddJumboText(Transform j, Vector3 pos, float yRot, float size)
        {
            TextMesh tm = Game7Assets.Text(j, "TOR 90   4TH 4.2   PHI 90", pos, size, Color.white);
            tm.transform.localRotation = Quaternion.Euler(0, yRot, 0);
            jumbo.Add(tm);
        }

        Material MakeBroadcastScreen(Transform board)
        {
            broadcastRT = new RenderTexture(512, 288, 16) { name = "Broadcast" };
            GameObject camGO = new GameObject("Broadcast Camera");
            camGO.transform.SetParent(transform, false);
            camGO.transform.localPosition = new Vector3(-2f, 14f, -23.5f);
            broadcastCam = camGO.AddComponent<Camera>();
            broadcastCam.targetTexture = broadcastRT;
            broadcastCam.stereoTargetEye = StereoTargetEyeMask.None;
            broadcastCam.fieldOfView = 24f;
            broadcastCam.nearClipPlane = 0.3f;
            broadcastCam.farClipPlane = 200f;
            broadcastCam.depth = -10;
            broadcastCam.clearFlags = CameraClearFlags.SolidColor;
            broadcastCam.backgroundColor = Color.black;
            broadcastCam.cullingMask &= ~(1 << CrowdRenderer.CharacterLayer);   // block fans only in the feed (cheaper)
            camLook = new Vector3(6f, 1.5f, -2f);
            Material m = Game7Assets.UnlitUnique(Color.white);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", broadcastRT);
            m.mainTexture = broadcastRT;
            return m;
        }

        void UpdateBroadcastCamera(Game7Director d)
        {
            if (broadcastCam == null) return;
            // render the feed at ~1/3 frame rate to save headset performance
            broadcastCam.enabled = Time.frameCount % 3 == 0;
            Vector3 target = d.Ball != null ? d.Ball.LocalPos : new Vector3(6f, 1.5f, -2f);
            target.y = Mathf.Lerp(1.2f, target.y, 0.35f);
            // once the ball drops, the director cuts to Kawhi and the mob
            if (d.Ball != null && d.T > d.Ball.tMake + 0.4f && Game7Cast.I != null && Game7Cast.I.shooter != null)
                target = Game7Cast.I.shooter.transform.localPosition + Vector3.up * 1.3f;
            camLook = Vector3.Lerp(camLook, target, 1f - Mathf.Exp(-3f * Time.deltaTime));
            Transform ct = broadcastCam.transform;
            ct.localPosition = new Vector3(Mathf.Clamp(camLook.x * 0.6f, -10f, 10f), 14f, -23.5f);
            ct.LookAt(transform.TransformPoint(camLook));
            float s = transform.lossyScale.x;
            broadcastCam.nearClipPlane = 0.3f * s;
            broadcastCam.farClipPlane = 200f * s;
        }

        // ================= benches + table =================
        void Benches()
        {
            Material dark = Game7Assets.Lit(new Color(0.06f, 0.06f, 0.07f), 0.3f);
            float z = -(HalfW + 2.0f);
            for (int s = -1; s <= 1; s += 2)
            {
                Box(s > 0 ? "Raptors Bench" : "76ers Bench", new Vector3(s * 5.25f, 0.25f, z), new Vector3(6.5f, 0.5f, 0.55f), dark, true);
                Box("Bench Backs", new Vector3(s * 5.25f, 0.65f, z - 0.25f), new Vector3(6.5f, 0.5f, 0.08f), dark);
            }
            Box("Scorer's Table", new Vector3(0, 0.45f, -(HalfW + 1.9f)), new Vector3(5.5f, 0.9f, 0.7f), dark, true);
            Box("Table LED", new Vector3(0, 0.5f, -(HalfW + 1.53f)), new Vector3(5.4f, 0.6f, 0.02f), ribbonMat);
        }
    }
}
