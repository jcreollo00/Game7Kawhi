using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>
    /// Builds the Scotiabank Arena (2019) when Play starts: court, hoops, seating bowl, suites, roof trusses,
    /// banners, center-hung video board with a live broadcast feed, benches (see ArenaVenue.cs). Also drives the scoreboard, shot clock, red LED and net swish.
    /// Court runs along X. Kawhi's basket is at +X. Units are meters (NBA dimensions).
    /// </summary>
    public partial class ArenaBuilder : MonoBehaviour
    {
        public const float HalfL = 14.325f;          // 94 ft / 2
        public const float HalfW = 7.62f;            // 50 ft / 2
        public const float Margin = 3f;              // floor space between court and first row
        public const float CornerR = 4f;             // rounding of the seating bowl
        public const float RimH = 3.048f;            // 10 ft
        public const float RimR = 0.2286f;           // 18 in diameter
        public const float HoopFromBaseline = 1.575f;
        public const float RoofH = 36f;

        public static Vector3 ShotHoop => new Vector3(HalfL - HoopFromBaseline, RimH, 0f);

        public struct Row { public float start, depth, height; public bool upper, club, concourse; }

        static List<Row> rowsCache;

        // Scotiabank Arena style bowl: 100 level (20 rows, black seats), cross-aisle, 200 club level
        // (6 rows, gold), suite ring, then a steep 300 level (20 rows).
        public const int LowerRows = 20, ClubRows = 6, UpperRows = 20;
        public static int LowerRow(int i) { return Mathf.Clamp(i, 0, LowerRows - 1); }
        public static int ClubRow(int i) { return LowerRows + 1 + Mathf.Clamp(i, 0, ClubRows - 1); }
        public static int SuiteRing => LowerRows + 1 + ClubRows;
        public static int UpperRow(int i) { return SuiteRing + 1 + Mathf.Clamp(i, 0, UpperRows - 1); }

        public static List<Row> Rows()
        {
            if (rowsCache != null) return rowsCache;
            List<Row> rows = new List<Row>();
            for (int i = 0; i < LowerRows; i++) rows.Add(new Row { start = i * 0.85f, depth = 0.85f, height = 0.4f * (i + 1) });
            float s = LowerRows * 0.85f, h = 0.4f * LowerRows;
            rows.Add(new Row { start = s, depth = 1.4f, height = h, concourse = true });               // cross-aisle
            s += 1.4f;
            for (int j = 0; j < ClubRows; j++)
                rows.Add(new Row { start = s + j * 0.85f, depth = 0.85f, height = h + 1.1f + j * 0.5f, club = true });
            s += ClubRows * 0.85f;
            float hClub = h + 1.1f + (ClubRows - 1) * 0.5f;
            rows.Add(new Row { start = s, depth = 3.2f, height = hClub + 0.6f, concourse = true });   // suite ring
            s += 3.2f;
            float hUp = hClub + 4.4f;
            for (int k = 0; k < UpperRows; k++)
                rows.Add(new Row { start = s + k * 0.8f, depth = 0.8f, height = hUp + k * 0.6f, upper = true });
            rowsCache = rows;
            return rows;
        }

        /// <summary>Rounded-rectangle loop around the court, pushed out by 'offset' meters.</summary>
        public static List<Vector3> Ring(float offset, float y, int segPerCorner = 8)
        {
            float cx = HalfL + Margin - CornerR, cz = HalfW + Margin - CornerR, R = CornerR + offset;
            List<Vector3> pts = new List<Vector3>();
            int[] sx = { 1, -1, -1, 1 };
            int[] sz = { 1, 1, -1, -1 };
            for (int k = 0; k < 4; k++)
                for (int j = 0; j <= segPerCorner; j++)
                {
                    float a = (k * 90f + 90f * j / segPerCorner) * Mathf.Deg2Rad;
                    pts.Add(new Vector3(sx[k] * cx + R * Mathf.Cos(a), y, sz[k] * cz + R * Mathf.Sin(a)));
                }
            return pts;
        }

        /// <summary>Middle of a row on a long side (sideSign -1 = bench side, +1 = far side).</summary>
        public static Vector3 SidePoint(int row, float x, float sideSign)
        {
            Row r = Rows()[row];
            return new Vector3(x, r.height, sideSign * (HalfW + Margin + r.start + r.depth * 0.5f));
        }

        /// <summary>Middle of a row behind a baseline (endSign +1 = Kawhi's basket end).</summary>
        public static Vector3 EndPoint(int row, float z, float endSign)
        {
            Row r = Rows()[row];
            return new Vector3(endSign * (HalfL + Margin + r.start + r.depth * 0.5f), r.height, z);
        }

        [Header("Colors")]
        public Color wood = new Color(0.80f, 0.60f, 0.38f);
        public Color apron = new Color(0.13f, 0.13f, 0.15f);
        public Color paint = new Color(0.60f, 0.07f, 0.11f);
        public Color lineColor = Color.white;
        public Color lowerSeats = new Color(0.16f, 0.16f, 0.19f);
        public Color upperSeats = new Color(0.25f, 0.08f, 0.10f);
        public Color roofColor = new Color(0.03f, 0.035f, 0.05f);
        public Color ledColor = new Color(0.85f, 0.06f, 0.12f);

        [Header("What to build (turn parts off when you drop in a premade stadium)")]
        public bool buildFloorAndCourt = true;
        public bool buildHoops = true;
        public bool buildSeatingBowl = true;
        public bool buildRoof = true;
        public bool buildJumbotron = true;
        public bool buildBenches = true;

        [Header("Premade stadium (optional)")]
        [Tooltip("A stadium model/prefab. It is placed inside the arena so it scales with tabletop mode. " +
                 "Line its hoop up with the orange gizmo rings (the ball physics uses those exact rim positions).")]
        public GameObject customVenue;
        public Vector3 venuePosition;
        public Vector3 venueRotation;
        public float venueScale = 1f;
        [Tooltip("Part of the custom venue to hide in tabletop mode (usually its roof).")]
        public string venueRoofChildName = "";

        public static ArenaBuilder I;

        [NonSerialized] public Transform shotNet;
        GameObject roofGO;
        GameObject venueRoof;
        readonly List<TextMesh> jumbo = new List<TextMesh>();
        readonly List<TextMesh> shotClocks = new List<TextMesh>();
        readonly List<GameObject> redLeds = new List<GameObject>();
        readonly List<Collider> colliders = new List<Collider>();
        Material ribbonMat;
        string lastJumbo = "";
        float ribbonScroll;

        void Awake()
        {
            I = this;
            Build();
        }

        void Build()
        {
            ribbonMat = MakeRibbonMaterial();
            GameObject floor = null, venue = null;
            GameObject[] bowl = new GameObject[2];
            if (buildFloorAndCourt) { floor = Floor(); CourtLines(); }
            if (buildHoops) { Hoop(1); Hoop(-1); }
            if (buildSeatingBowl) bowl = Bowl();
            if (buildRoof) Roof();
            if (buildJumbotron) Jumbotron();
            if (buildBenches) Benches();
            if (customVenue != null)
            {
                venue = Instantiate(customVenue, transform);
                venue.name = "Venue (" + customVenue.name + ")";
                venue.transform.localPosition = venuePosition;
                venue.transform.localRotation = Quaternion.Euler(venueRotation);
                venue.transform.localScale *= venueScale;
                foreach (Collider c in venue.GetComponentsInChildren<Collider>()) colliders.Add(c);
                if (!string.IsNullOrEmpty(venueRoofChildName))
                {
                    Transform rt = FindDeep(venue.transform, venueRoofChildName);
                    if (rt != null) venueRoof = rt.gameObject;
                }
            }
            TryAddTeleportAreas(floor, bowl[0], bowl[1], venue);
            ApplyArenaLighting();
        }

        // ---------- helpers ----------
        GameObject Box(string name, Vector3 center, Vector3 size, Material m, bool collider = false,
                       bool shadows = false, Transform parent = null)
        {
            GameObject g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.SetParent(parent != null ? parent : transform, false);
            g.transform.localPosition = center;
            g.transform.localScale = size;
            Renderer r = g.GetComponent<Renderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            Collider c = g.GetComponent<Collider>();
            if (!collider) Destroy(c);
            else colliders.Add(c);
            return g;
        }

        GameObject MeshObj(string name, Mesh mesh, Material m, bool collider = false, Transform parent = null)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent != null ? parent : transform, false);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            if (collider)
            {
                MeshCollider mc = g.AddComponent<MeshCollider>();
                mc.sharedMesh = mesh;
                colliders.Add(mc);
            }
            return g;
        }

        // ---------- hoops ----------
        void Hoop(int s)
        {
            Transform root = new GameObject(s > 0 ? "Hoop (Kawhi's basket)" : "Hoop").transform;
            root.SetParent(transform, false);
            Material dark = Game7Assets.Lit(new Color(0.1f, 0.1f, 0.12f), 0.5f);
            Material orange = Game7Assets.Lit(new Color(1f, 0.38f, 0.05f), 0.5f);
            Material white = Game7Assets.Unlit(Color.white);
            float bx = s * (HalfL - 1.22f);
            Vector3 rim = new Vector3(s * (HalfL - HoopFromBaseline), RimH, 0);

            Box("Stanchion Base", new Vector3(s * (HalfL + 2.0f), 0.55f, 0), new Vector3(1.3f, 1.1f, 1.6f), dark, true, true, root);
            Box("Stanchion Pole", new Vector3(s * (HalfL + 1.75f), 2.2f, 0), new Vector3(0.3f, 2.2f, 0.3f), dark, false, true, root);
            float armLen = 1.75f + 1.22f;
            Box("Arm", new Vector3(s * (HalfL + 1.75f - armLen * 0.5f), 3.55f, 0), new Vector3(armLen, 0.25f, 0.25f), dark, false, true, root);
            GameObject board = Box("Backboard", new Vector3(bx, 3.435f, 0), new Vector3(0.04f, 1.07f, 1.83f),
                Game7Assets.Lit(new Color(0.82f, 0.88f, 0.94f), 0.85f), false, true, root);
            board.GetComponent<Renderer>().receiveShadows = false;

            // board markings
            MeshKit k = new MeshKit();
            float fx = bx - s * 0.025f;
            Vector3 n = new Vector3(-s, 0, 0);
            k.Strip(new List<Vector3> { new Vector3(fx, 2.92f, -0.89f), new Vector3(fx, 3.95f, -0.89f),
                                        new Vector3(fx, 3.95f, 0.89f), new Vector3(fx, 2.92f, 0.89f) }, 0.05f, n, true);
            k.Strip(new List<Vector3> { new Vector3(fx, 3.06f, -0.305f), new Vector3(fx, 3.51f, -0.305f),
                                        new Vector3(fx, 3.51f, 0.305f), new Vector3(fx, 3.06f, 0.305f) }, 0.05f, n, true);
            MeshObj("Board Lines", k.ToMesh("BoardLines"), white, false, root);

            // rim + neck
            MeshKit rk = new MeshKit();
            rk.Torus(Vector3.zero, RimR + 0.01f, 0.01f, 28, 6);
            GameObject rimGO = MeshObj("Rim", rk.ToMesh("Rim"), orange, false, root);
            rimGO.transform.localPosition = rim;
            Box("Rim Neck", new Vector3(s * (HalfL - 1.22f - 0.09f), RimH, 0), new Vector3(0.16f, 0.025f, 0.12f), orange, false, false, root);

            // net (pivot at rim so it can swish)
            MeshKit nk = new MeshKit();
            int strands = 12;
            for (int i = 0; i < strands; i++)
            {
                float a = Mathf.PI * 2f * i / strands;
                Vector3 top = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * RimR;
                for (int dirSign = -1; dirSign <= 1; dirSign += 2)
                {
                    float b = a + dirSign * Mathf.PI / strands;
                    Vector3 bottom = new Vector3(Mathf.Cos(b) * 0.14f, -0.42f, Mathf.Sin(b) * 0.14f);
                    nk.Segment(top, bottom, 0.012f, new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)));
                }
            }
            GameObject net = MeshObj("Net", nk.ToMesh("Net"), white, false, root);
            net.transform.localPosition = rim;
            if (s > 0) shotNet = net.transform;

            // shot clock + red LED
            Box("Shot Clock", new Vector3(bx, 4.25f, 0), new Vector3(0.25f, 0.35f, 0.7f), dark, false, false, root);
            TextMesh sc = Game7Assets.Text(root, "4.2", new Vector3(bx - s * 0.13f, 4.25f, 0), 0.26f, new Color(1f, 0.25f, 0.15f));
            sc.transform.localRotation = Quaternion.Euler(0, 90 * s, 0);
            shotClocks.Add(sc);

            GameObject led = new GameObject("Red LED (time expired)");
            led.transform.SetParent(root, false);
            Material red = Game7Assets.Unlit(new Color(1f, 0.05f, 0.05f));
            float lx = bx - s * 0.03f;
            Box("LED Top", new Vector3(lx, 3.985f, 0), new Vector3(0.02f, 0.04f, 1.87f), red, false, false, led.transform);
            Box("LED Bottom", new Vector3(lx, 2.885f, 0), new Vector3(0.02f, 0.04f, 1.87f), red, false, false, led.transform);
            Box("LED L", new Vector3(lx, 3.435f, -0.935f), new Vector3(0.02f, 1.1f, 0.04f), red, false, false, led.transform);
            Box("LED R", new Vector3(lx, 3.435f, 0.935f), new Vector3(0.02f, 1.1f, 0.04f), red, false, false, led.transform);
            led.SetActive(false);
            redLeds.Add(led);
        }

        // ---------- XR Interaction Toolkit teleport (optional, via reflection) ----------
        void TryAddTeleportAreas(params GameObject[] gos)
        {
            Type t = Type.GetType("UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation.TeleportationArea, Unity.XR.Interaction.Toolkit")
                  ?? Type.GetType("UnityEngine.XR.Interaction.Toolkit.TeleportationArea, Unity.XR.Interaction.Toolkit");
            if (t == null) return;
            foreach (GameObject go in gos)
            {
                if (go == null) continue;
                try
                {
                    Component comp = go.AddComponent(t);
                    SetTeleportLayers(comp, t);
                }
                catch (Exception e) { Debug.LogWarning("Game7: could not add TeleportationArea: " + e.Message); }
            }
        }

        static void SetTeleportLayers(Component comp, Type t)
        {
            try
            {
                PropertyInfo prop = t.GetProperty("interactionLayers");
                if (prop == null) return;
                Type maskType = prop.PropertyType;
                MethodInfo getMask = maskType.GetMethod("GetMask", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string[]) }, null);
                MethodInfo conv = maskType.GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int) }, null);
                if (getMask == null || conv == null) return;
                int bits = (int)getMask.Invoke(null, new object[] { new[] { "Default", "Teleport" } });
                if (bits != 0) prop.SetValue(comp, conv.Invoke(null, new object[] { bits }));
            }
            catch (Exception) { /* keep defaults */ }
        }

        // ---------- runtime ----------
        public void SetRoofVisible(bool on)
        {
            if (roofGO != null) roofGO.SetActive(on);
            if (venueRoof != null) venueRoof.SetActive(on);
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++) { Transform f = FindDeep(t.GetChild(i), name); if (f != null) return f; }
            return null;
        }

        // Shows where the court and the rims are, so a premade stadium can be lined up.
        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.6f, 0.1f);
            Gizmos.DrawWireCube(new Vector3(0, 0.01f, 0), new Vector3(2 * HalfL, 0.02f, 2 * HalfW));
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 c = new Vector3(s * (HalfL - HoopFromBaseline), RimH, 0);
                for (int i = 0; i < 24; i++)
                {
                    float a0 = i / 24f * Mathf.PI * 2f, a1 = (i + 1) / 24f * Mathf.PI * 2f;
                    Gizmos.DrawLine(c + new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)) * RimR, c + new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1)) * RimR);
                }
                Gizmos.DrawWireCube(new Vector3(s * (HalfL - 1.22f), 3.435f, 0), new Vector3(0.04f, 1.07f, 1.83f));
            }
        }

        public void SetCollidersEnabled(bool on)
        {
            foreach (Collider c in colliders) if (c != null) c.enabled = on;
        }

        void LateUpdate()
        {
            Game7Director d = Game7Director.I;
            if (d == null) return;
            float clock = d.Clock;
            bool made = d.Ball != null && d.T >= d.Ball.tMake;
            string top = made ? "TOR 92  PHI 90" : "TOR 90  PHI 90";
            string bottom = clock > 0.0001f ? "4TH  " + clock.ToString("0.0") : (made ? "FINAL" : "4TH  0.0");
            string s = top + "\n" + bottom;
            if (s != lastJumbo)
            {
                foreach (TextMesh tm in jumbo) tm.text = s;
                UpdateScoreBug(d, made, clock);
                string c = clock.ToString("0.0");
                foreach (TextMesh tm in shotClocks) tm.text = c;
                lastJumbo = s;
            }

            bool expired = !d.Waiting && d.T >= d.BuzzerTime;
            foreach (GameObject led in redLeds) if (led.activeSelf != expired) led.SetActive(expired);

            Color rc = made ? Color.Lerp(Color.white, ledColor, Mathf.Abs(Mathf.Sin(d.AnimTime * 6f)) * 0.7f) : Color.white;
            Game7Assets.Tint(ribbonMat, rc);
            ribbonScroll += Time.deltaTime * 0.03f;
            if (ribbonMat != null)
            {
                if (ribbonMat.HasProperty("_BaseMap")) ribbonMat.SetTextureOffset("_BaseMap", new Vector2(ribbonScroll, 0f));
                ribbonMat.mainTextureOffset = new Vector2(ribbonScroll, 0f);
            }
            UpdateBroadcastCamera(d);
            PulseBanner(d);

            if (shotNet != null && d.Ball != null)
            {
                float u = d.T - d.Ball.tMake;
                float k = (u > 0f && u < 1.2f) ? Mathf.Sin(u * 22f) * Mathf.Exp(-u * 3.5f) * 0.35f : 0f;
                shotNet.localScale = new Vector3(1f - k * 0.3f, 1f + k, 1f - k * 0.3f);
            }
        }
    }
}
