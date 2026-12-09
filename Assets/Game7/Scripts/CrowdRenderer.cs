using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>
    /// The crowd. Thousands of fans drawn with GPU instancing (cheap enough for Quest 3).
    /// They sway, rise as Kawhi drives, freeze during the bounces, and jump when it drops.
    ///
    /// For teammates:
    ///  - Fan Mesh / Fan Materials: replace the blocky fan with any static mesh (instanced, cheap).
    ///  - Fan Prefabs: real animated fans (e.g. Mixamo characters with a cheering Animator) are
    ///    spawned in the seats closest to the court, up to Max Prefab Fans. Everyone else stays instanced.
    ///  - Premade stadium: add CrowdSection components on its seating sections and untick Use Arena Rows.
    /// </summary>
    public class CrowdRenderer : MonoBehaviour
    {
        [Header("Placement")]
        public bool useArenaRows = true;
        public float spacing = 0.62f;
        [Range(0f, 1f)] public float fill = 0.9f;
        public int seed = 7;
        public Transform[] keepClear;
        public float keepClearRadius = 1.1f;

        [Header("Look of the instanced fans")]
        [Tooltip("Optional static mesh to use instead of the blocky fan (about 1.7 m tall, feet at 0, facing +Z).")]
        public Mesh fanMesh;
        [Tooltip("One material per submesh of Fan Mesh. Leave empty to use the shirt/skin colors below.")]
        public Material[] fanMaterials;
        [Tooltip("Dress everyone (block fans now, animated fans when baked) in Raptors red / white / black.")]
        public bool raptorsColors = true;
        [Tooltip("Color the block fans like the baked characters so the whole crowd matches (used when Raptors Colors is off).")]
        public bool matchCharacterColors = true;
        public Color[] shirtColors =
        {
            new Color(0.78f, 0.07f, 0.12f), new Color(0.78f, 0.07f, 0.12f), new Color(0.08f, 0.08f, 0.09f),
            new Color(0.92f, 0.92f, 0.92f), new Color(0.45f, 0.45f, 0.48f), new Color(0.05f, 0.25f, 0.55f)
        };
        public Color[] skinTones =
        {
            new Color(0.86f, 0.70f, 0.58f), new Color(0.62f, 0.45f, 0.33f), new Color(0.40f, 0.27f, 0.19f)
        };

        [Header("Baked animated characters (Game 7 > Bake Crowd Characters)")]
        public CrowdLibrary characters;
        [Tooltip("Animated characters fill the 100 level and the 200 club level (up to the suites). " +
                 "This caps how many; lower it if the Quest frame rate drops.")]
        public int maxCharacterFans = 6000;
        [Tooltip("The closest fans use the detailed mesh; everyone else uses a very low-poly copy.")]
        public int detailedFans = 600;
        public bool charactersInClubLevel = true;
        [Tooltip("Far fans only use characters whose low-poly mesh is at most this many triangles.")]
        public int maxFarTriangles = 600;
        [Range(0f, 1f)] public float seatedShare = 0.35f;

        [Header("Skinned animated fans (expensive, optional)")]
        public GameObject[] fanPrefabs;
        public int maxPrefabFans = 0;

        [Header("Standalone headset budget (only applies on the Quest itself)")]
        [Tooltip("Max animated fans on Quest 3 / 3S / Pro. The remaining seats get the cheap block fans.")]
        public int questCharacterFans = 450;
        [Tooltip("Max animated fans on Quest 2 (roughly half the GPU of a Quest 3).")]
        public int quest2CharacterFans = 150;
        [Tooltip("On the headset, only use characters whose mesh is at most this many triangles.")]
        public int questMaxCharacterTriangles = 3100;
        [Tooltip("On the headset, skip drawing fans that are behind / beside you.")]
        public bool cullBehindViewer = true;
        [Tooltip("Editor only: use the Quest 3 headset budget in Play mode, to preview what the headset draws.")]
        public bool previewHeadsetBudget = false;

        bool onHeadset, cullNow;
        Camera viewCam, drawCam;
        Vector3 camPos, camFwd;
        const float CullCos = 0.17f;   // ~80 degrees off the view direction (Quest FOV is ~55 deg to the edge)
        const float NearAlways = 4f;   // fans this close always draw

        /// <summary>Quest 2 runs an Adreno 650; Quest 3 / 3S an Adreno 740.</summary>
        public static bool IsQuest2
        {
            get { string g = SystemInfo.graphicsDeviceName; return g != null && g.Contains("650"); }
        }

        bool Visible(float x, float y, float z)
        {
            float dx = x - camPos.x, dy = y + 1f - camPos.y, dz = z - camPos.z;
            float d2 = dx * dx + dy * dy + dz * dz;
            if (d2 < NearAlways * NearAlways) return true;
            return dx * camFwd.x + dy * camFwd.y + dz * camFwd.z > CullCos * Mathf.Sqrt(d2);
        }

        class CharGroup
        {
            public Mesh[] frames;
            public Material[] mats;
            public float length;
            public bool seated, halfRate;
            public readonly List<Matrix4x4> list = new List<Matrix4x4>();
            public readonly List<float> phase = new List<float>(), speed = new List<float>(), amp = new List<float>();
            public Matrix4x4[] bases;
            public float[] ph, sp, am;
            public Matrix4x4[][] buf;
            public int[] cnt;
        }
        List<CharGroup> charGroups = new List<CharGroup>();
        float charClock, lastAnimTime;
        Matrix4x4[] chunkTmp = new Matrix4x4[1023];
        /// <summary>Character fans render on this layer so the scoreboard's broadcast camera can skip them.</summary>
        public const int CharacterLayer = 2;
        public int CharacterCount { get; private set; }

        class Group
        {
            public Material[] mats;
            public readonly List<Matrix4x4> list = new List<Matrix4x4>();
            public readonly List<float> phase = new List<float>();
            public readonly List<float> amp = new List<float>();
            public Matrix4x4[][] baseChunks, drawChunks;
            public float[][] phaseChunks, ampChunks;
        }

        struct Seat { public Vector3 pos, fwd; public float heightScale, courtDist; public bool upper; }

        Mesh person;
        Group[] groups;
        bool teamPick;
        int skinCount = 1;

        // shirts mostly red, pants mostly black, some white
        int PickTeamGroup()
        {
            double t = rng.NextDouble(), l = rng.NextDouble();
            int top = t < 0.5 ? 0 : (t < 0.8 ? 1 : 2);
            int leg = l < 0.6 ? 1 : (l < 0.8 ? 0 : 2);
            int sk = rng.Next(skinCount);
            return (leg * 3 + top) * skinCount + sk;
        }
        System.Random rng;
        Vector3[] clearPts;
        public int Count { get; private set; }
        public int PrefabCount { get; private set; }

        void Start()
        {
            rng = new System.Random(seed);
            onHeadset = Application.isMobilePlatform || (Application.isEditor && previewHeadsetBudget);
            if (onHeadset)
            {
                int cap = IsQuest2 ? quest2CharacterFans : questCharacterFans;
                maxCharacterFans = Mathf.Min(maxCharacterFans, cap);
                detailedFans = Mathf.Min(detailedFans, maxCharacterFans);
                Debug.Log("Game7: headset crowd budget " + maxCharacterFans + " animated fans (" + SystemInfo.graphicsDeviceName + ").");
            }
            person = fanMesh != null ? fanMesh : MakePerson();

            if (raptorsColors && fanMesh == null)
            {
                person = MakePerson3();
                Color red = new Color(0.78f, 0.05f, 0.11f), black = new Color(0.08f, 0.08f, 0.09f), white = new Color(0.92f, 0.92f, 0.92f);
                Color[] palette = { red, black, white };
                Color[] skins = { new Color(0.80f, 0.62f, 0.50f), new Color(0.42f, 0.29f, 0.21f) };
                groups = new Group[3 * 3 * skins.Length];
                for (int leg = 0; leg < 3; leg++)
                    for (int top = 0; top < 3; top++)
                        for (int sk = 0; sk < skins.Length; sk++)
                            groups[(leg * 3 + top) * skins.Length + sk] = new Group
                            {
                                mats = new[] { Game7Assets.Lit(palette[leg], 0.15f), Game7Assets.Lit(palette[top], 0.15f), Game7Assets.Lit(skins[sk], 0.2f) }
                            };
                teamPick = true;
                skinCount = skins.Length;
            }
            else if (matchCharacterColors && fanMesh == null && characters != null && characters.variants.Count > 0)
            {
                // block fans wear the same colorways as the animated characters (legs / torso / head)
                person = MakePerson3();
                groups = new Group[characters.variants.Count];
                for (int i = 0; i < groups.Length; i++)
                {
                    CrowdLibrary.Variant v = characters.variants[i];
                    groups[i] = new Group { mats = new[] { Game7Assets.Lit(Boost(v.legsColor), 0.15f), Game7Assets.Lit(Boost(v.torsoColor), 0.15f), Game7Assets.Lit(Boost(v.headColor), 0.2f) } };
                }
            }
            else if (fanMesh != null && fanMaterials != null && fanMaterials.Length > 0)
            {
                foreach (Material m in fanMaterials) if (m != null) m.enableInstancing = true;
                groups = new[] { new Group { mats = fanMaterials } };
            }
            else
            {
                groups = new Group[shirtColors.Length * skinTones.Length];
                for (int s = 0; s < shirtColors.Length; s++)
                    for (int k = 0; k < skinTones.Length; k++)
                    {
                        Material body = Game7Assets.Lit(shirtColors[s] * 0.85f, 0.1f);
                        Material head = Game7Assets.Lit(skinTones[k], 0.2f);
                        groups[s * skinTones.Length + k] = new Group { mats = person.subMeshCount > 1 ? new[] { body, head } : new[] { body } };
                    }
            }

            List<Vector3> clear = new List<Vector3>();
            if (keepClear != null)
                foreach (Transform t in keepClear)
                    if (t != null) clear.Add(transform.InverseTransformPoint(t.position));
            clearPts = clear.ToArray();

            // gather seats
            List<Seat> seats = new List<Seat>();
            if (useArenaRows)
            {
                List<ArenaBuilder.Row> rows = ArenaBuilder.Rows();
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].concourse) continue;
                    ArenaBuilder.Row r = rows[i];
                    RowSeats(r.start + r.depth * 0.5f, r.height, 1f, false, seats, i);
                }
                RowSeats(-1.0f, 0f, 0.74f, true, seats, -1);
            }
            List<Vector3> sp = new List<Vector3>(), sf = new List<Vector3>();
            foreach (CrowdSection sec in FindObjectsByType<CrowdSection>())
            {
                sp.Clear(); sf.Clear();
                sec.GetSeats(sp, sf);
                for (int i = 0; i < sp.Count; i++)
                {
                    if (rng.NextDouble() > sec.fill) continue;
                    Vector3 lp = transform.InverseTransformPoint(sp[i]);
                    Vector3 lf = transform.InverseTransformDirection(sf[i]); lf.y = 0;
                    if (Clear(lp)) seats.Add(new Seat { pos = lp, fwd = lf.normalized, heightScale = sec.heightScale, courtDist = CourtDist(lp), upper = CourtDist(lp) > 30f });
                }
            }

            // closest seats first, shuffled a little so special fans spread around the whole court
            HashSet<int> taken = new HashSet<int>();
            List<int> order = new List<int>();
            for (int i = 0; i < seats.Count; i++) order.Add(i);
            float[] key = new float[seats.Count];
            for (int i = 0; i < seats.Count; i++) key[i] = seats[i].courtDist + (float)rng.NextDouble() * 6f;
            order.Sort((a, b) => key[a].CompareTo(key[b]));
            int next = 0;

            // 1) skinned prefab fans (expensive)
            if (fanPrefabs != null && fanPrefabs.Length > 0 && maxPrefabFans > 0)
            {
                for (; next < order.Count && PrefabCount < maxPrefabFans; next++)
                {
                    Seat s = seats[order[next]];
                    GameObject prefab = fanPrefabs[rng.Next(fanPrefabs.Length)];
                    if (prefab == null) continue;
                    GameObject fan = Instantiate(prefab, transform);
                    fan.transform.localPosition = s.pos;
                    fan.transform.localRotation = Quaternion.LookRotation(s.fwd) * Quaternion.Euler(0, (float)(rng.NextDouble() * 20 - 10), 0);
                    foreach (Collider c in fan.GetComponentsInChildren<Collider>()) Destroy(c);
                    Animator an = fan.GetComponentInChildren<Animator>();
                    if (an != null && an.runtimeAnimatorController != null)
                    {
                        an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        an.applyRootMotion = false;
                        an.speed = 0.85f + (float)rng.NextDouble() * 0.3f;
                        an.Rebind();
                        an.Update((float)rng.NextDouble() * 3f);
                    }
                    taken.Add(order[next]);
                    PrefabCount++;
                }
            }

            // 2) baked character fans (GPU instanced flipbooks)
            if (characters != null && characters.variants.Count > 0 && maxCharacterFans > 0)
            {
                Dictionary<long, CharGroup> byKey = new Dictionary<long, CharGroup>();
                // far seats only use characters whose low-poly version really is light
                List<int> farOk = new List<int>();
                for (int vi = 0; vi < characters.variants.Count; vi++)
                {
                    int worst = 0;
                    foreach (CrowdLibrary.Anim an in characters.variants[vi].anims)
                        if (an.lowFrames != null && an.lowFrames.Length > 0 && an.lowFrames[0] != null)
                            worst = Mathf.Max(worst, TriCount(an.lowFrames[0]));
                        else worst = int.MaxValue;
                    if (worst <= maxFarTriangles) farOk.Add(vi);
                }
                // on the headset everyone uses the lighter characters
                List<int> cheapOk = new List<int>();
                if (onHeadset)
                    for (int vi = 0; vi < characters.variants.Count; vi++)
                    {
                        int worst = 0;
                        foreach (CrowdLibrary.Anim an in characters.variants[vi].anims)
                            if (an.frames != null && an.frames.Length > 0 && an.frames[0] != null)
                                worst = Mathf.Max(worst, TriCount(an.frames[0]));
                        if (worst > 0 && worst <= questMaxCharacterTriangles) cheapOk.Add(vi);
                    }
                for (; next < order.Count && CharacterCount < maxCharacterFans; next++)
                {
                    Seat s = seats[order[next]];
                    if (s.upper) continue;                     // nosebleeds keep the block fans
                    bool detailed = CharacterCount < detailedFans;
                    int vi = cheapOk.Count > 0 ? cheapOk[rng.Next(cheapOk.Count)]
                           : (!detailed && farOk.Count > 0) ? farOk[rng.Next(farOk.Count)] : rng.Next(characters.variants.Count);
                    CrowdLibrary.Variant v = characters.variants[vi];
                    if (v.anims.Count == 0 || v.materials == null || v.materials.Length == 0) continue;
                    bool wantSeated = s.heightScale < 0.9f || rng.NextDouble() < seatedShare;
                    int ai = -1;
                    for (int a = 0; a < v.anims.Count; a++) if (v.anims[a].seated == wantSeated) { ai = a; break; }
                    if (ai < 0) ai = 0;
                    CrowdLibrary.Anim an = v.anims[ai];
                    if (an.frames == null || an.frames.Length == 0) continue;
                    bool low = !detailed && an.lowFrames != null && an.lowFrames.Length == an.frames.Length && an.lowFrames[0] != null;
                    long k = ((long)vi << 16) | ((long)ai << 1) | (low ? 1L : 0L);
                    if (!byKey.TryGetValue(k, out CharGroup g))
                    {
                        g = new CharGroup { frames = low ? an.lowFrames : an.frames, mats = v.materials, length = Mathf.Max(0.1f, an.length), seated = an.seated, halfRate = low };
                        byKey[k] = g;
                        charGroups.Add(g);
                    }
                    Quaternion rot = Quaternion.LookRotation(s.fwd) * Quaternion.Euler(0, (float)(rng.NextDouble() * 20 - 10), 0);
                    float sc = v.scale * (0.94f + (float)rng.NextDouble() * 0.12f);
                    g.list.Add(Matrix4x4.TRS(s.pos, rot, Vector3.one * sc));
                    g.phase.Add((float)rng.NextDouble());
                    g.speed.Add(0.85f + (float)rng.NextDouble() * 0.3f);
                    g.amp.Add(0.5f + (float)rng.NextDouble() * 0.5f);
                    taken.Add(order[next]);
                    CharacterCount++;
                }
                foreach (CharGroup g in charGroups)
                {
                    int n = g.list.Count, f = g.frames.Length;
                    g.bases = g.list.ToArray(); g.ph = g.phase.ToArray(); g.sp = g.speed.ToArray(); g.am = g.amp.ToArray();
                    g.buf = new Matrix4x4[f][];
                    for (int i = 0; i < f; i++) g.buf[i] = new Matrix4x4[n];
                    g.cnt = new int[f];
                }
            }

            for (int i = 0; i < seats.Count; i++)
            {
                if (taken.Contains(i)) continue;
                Seat s = seats[i];
                Quaternion rot = Quaternion.LookRotation(s.fwd) * Quaternion.Euler(0, (float)(rng.NextDouble() * 24 - 12), 0);
                float w = 0.9f + (float)rng.NextDouble() * 0.2f;
                float h = (0.9f + (float)rng.NextDouble() * 0.18f) * s.heightScale;
                Group g = groups[teamPick ? PickTeamGroup() : rng.Next(groups.Length)];
                g.list.Add(Matrix4x4.TRS(s.pos, rot, new Vector3(w, h, w)));
                g.phase.Add((float)(rng.NextDouble() * Mathf.PI * 2));
                g.amp.Add(0.6f + (float)rng.NextDouble() * 0.6f);
                Count++;
            }
            Finish();
        }

        void DrawCharacters(Game7Director d, float at, float energy, Matrix4x4 root, bool identity, int layer)
        {
            if (charGroups.Count == 0) return;
            float dAt = at - lastAnimTime;
            lastAnimTime = at;
            if (dAt < 0f || dAt > 0.5f) dAt = 0f;
            charClock += dAt * Mathf.Lerp(0.35f, 1.15f, energy);       // they slow down (hold their breath) during the bounces
            float jump = Mathf.Lerp(0f, 0.18f, Mathf.InverseLerp(0.6f, 1f, energy));

            foreach (CharGroup g in charGroups)
            {
                int frames = g.frames.Length;
                for (int f = 0; f < frames; f++) g.cnt[f] = 0;
                for (int i = 0; i < g.bases.Length; i++)
                {
                    float u = charClock * g.sp[i] / g.length + g.ph[i];
                    int f = (int)((u - Mathf.Floor(u)) * frames);
                    if (f >= frames) f = frames - 1;
                    if (g.halfRate) f -= f % 2;                // low-poly fans share every other pose
                    Matrix4x4 m = g.bases[i];
                    if (!g.seated && jump > 0f)
                    {
                        float s = Mathf.Sin(at * 7.5f + g.ph[i] * 6.28f);
                        if (s > 0f) m.m13 += s * jump * g.am[i];
                    }
                    Matrix4x4 w = identity ? m : root * m;
                    if (cullNow && !Visible(w.m03, w.m13, w.m23)) continue;
                    g.buf[f][g.cnt[f]++] = w;
                }
                for (int f = 0; f < frames; f++)
                {
                    int n = g.cnt[f];
                    if (n == 0 || g.frames[f] == null) continue;
                    Mesh mesh = g.frames[f];
                    int subs = Mathf.Min(mesh.subMeshCount, g.mats.Length);
                    for (int start = 0; start < n; start += 1023)
                    {
                        int len = Mathf.Min(1023, n - start);
                        Matrix4x4[] arr = g.buf[f];
                        if (start > 0) { System.Array.Copy(g.buf[f], start, chunkTmp, 0, len); arr = chunkTmp; }
                        for (int sm = 0; sm < subs; sm++)
                            if (g.mats[sm] != null)
                                Graphics.DrawMeshInstanced(mesh, sm, g.mats[sm], arr, len, null, ShadowCastingMode.Off, false, layer, drawCam);
                    }
                }
            }
        }

        static int TriCount(Mesh m)
        {
            int t = 0;
            for (int i = 0; i < m.subMeshCount; i++) t += (int)m.GetIndexCount(i) / 3;
            return t;
        }

        static float CourtDist(Vector3 p)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(p.x) - ArenaBuilder.HalfL);
            float dz = Mathf.Max(0f, Mathf.Abs(p.z) - ArenaBuilder.HalfW);
            return Mathf.Sqrt(dx * dx + dz * dz) + p.y;
        }

        bool Clear(Vector3 p)
        {
            foreach (Vector3 c in clearPts)
            {
                Vector3 dd = p - c; dd.y = 0;
                if (dd.sqrMagnitude < keepClearRadius * keepClearRadius && Mathf.Abs(p.y - c.y) < 1.5f) return false;
            }
            return true;
        }

        void RowSeats(float offset, float y, float heightScale, bool courtside, List<Seat> seats, int row)
        {
            List<Vector3> ring = ArenaBuilder.Ring(offset, y, 16);
            int n = ring.Count;
            float carry = (float)rng.NextDouble() * spacing;
            for (int k = 0; k < n; k++)
            {
                Vector3 a = ring[k], b = ring[(k + 1) % n];
                Vector3 seg = b - a;
                float len = seg.magnitude;
                if (len < 1e-4f) continue;
                Vector3 dir = seg / len;
                Vector3 inward = new Vector3(-dir.z, 0, dir.x);
                float s = carry;
                while (s < len)
                {
                    Vector3 p = a + dir * s;
                    s += spacing;
                    if (rng.NextDouble() > fill) continue;
                    if (courtside && p.z < 0 && Mathf.Abs(p.x) < 9.5f) continue;      // benches + scorer's table
                    if (courtside && Mathf.Abs(p.z) < 2.2f) continue;                   // stanchions
                    if (row >= 0 && ArenaBuilder.SeatBlocked(p, row)) continue;
                    if (!Clear(p)) continue;
                    bool up = row >= 0 && (ArenaBuilder.Rows()[row].upper || (!charactersInClubLevel && ArenaBuilder.Rows()[row].club));
                    seats.Add(new Seat { pos = p, fwd = inward, heightScale = heightScale, courtDist = CourtDist(p), upper = up });
                }
                carry = s - len;
            }
        }

        void Finish()
        {
            const int chunk = 1023;
            foreach (Group g in groups)
            {
                int n = g.list.Count;
                int chunks = (n + chunk - 1) / chunk;
                g.baseChunks = new Matrix4x4[chunks][];
                g.drawChunks = new Matrix4x4[chunks][];
                g.phaseChunks = new float[chunks][];
                g.ampChunks = new float[chunks][];
                for (int c = 0; c < chunks; c++)
                {
                    int len = Mathf.Min(chunk, n - c * chunk);
                    g.baseChunks[c] = g.list.GetRange(c * chunk, len).ToArray();
                    g.drawChunks[c] = new Matrix4x4[len];
                    g.phaseChunks[c] = g.phase.GetRange(c * chunk, len).ToArray();
                    g.ampChunks[c] = g.amp.GetRange(c * chunk, len).ToArray();
                }
            }
        }

        /// <summary>Block fan with three parts: legs, torso, head (one submesh each).</summary>
        [Range(0.5f, 2f)] public float blockColorBoost = 1.2f;

        Color Boost(Color c)
        {
            Color.RGBToHSV(c, out float h, out float sat, out float val);
            Color o = Color.HSVToRGB(h, Mathf.Clamp01(sat * 1.15f), Mathf.Clamp01(val * blockColorBoost));
            o.a = 1f;
            return o;
        }

        static Mesh MakePerson3()
        {
            MeshKit legs = new MeshKit(), torso = new MeshKit(), head = new MeshKit();
            legs.Box(new Vector3(-0.09f, 0.42f, 0), new Vector3(0.16f, 0.84f, 0.2f), Quaternion.identity);
            legs.Box(new Vector3(0.09f, 0.42f, 0), new Vector3(0.16f, 0.84f, 0.2f), Quaternion.identity);
            torso.Box(new Vector3(0, 1.12f, 0), new Vector3(0.44f, 0.6f, 0.26f), Quaternion.identity);
            torso.Box(new Vector3(-0.27f, 1.08f, 0), new Vector3(0.1f, 0.5f, 0.12f), Quaternion.identity);
            torso.Box(new Vector3(0.27f, 1.08f, 0), new Vector3(0.1f, 0.5f, 0.12f), Quaternion.identity);
            head.Box(new Vector3(0, 1.56f, 0.01f), new Vector3(0.22f, 0.26f, 0.24f), Quaternion.identity);
            Mesh m = new Mesh { name = "Fan3" };
            List<Vector3> verts = new List<Vector3>(legs.v);
            verts.AddRange(torso.v);
            verts.AddRange(head.v);
            m.SetVertices(verts);
            m.subMeshCount = 3;
            m.SetTriangles(legs.t, 0);
            List<int> t1 = new List<int>(); foreach (int i in torso.t) t1.Add(i + legs.v.Count);
            m.SetTriangles(t1, 1);
            List<int> t2 = new List<int>(); foreach (int i in head.t) t2.Add(i + legs.v.Count + torso.v.Count);
            m.SetTriangles(t2, 2);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Mesh MakePerson()
        {
            MeshKit b = new MeshKit();
            b.Box(new Vector3(0, 0.55f, 0), new Vector3(0.36f, 1.1f, 0.24f), Quaternion.identity);
            b.Box(new Vector3(0, 1.27f, 0), new Vector3(0.46f, 0.38f, 0.27f), Quaternion.identity);
            MeshKit h = new MeshKit();
            h.Box(new Vector3(0, 1.59f, 0.01f), new Vector3(0.2f, 0.24f, 0.22f), Quaternion.identity);
            Mesh m = new Mesh { name = "Fan" };
            List<Vector3> verts = new List<Vector3>(b.v);
            verts.AddRange(h.v);
            m.SetVertices(verts);
            m.subMeshCount = 2;
            m.SetTriangles(b.t, 0);
            List<int> ht = new List<int>(h.t.Count);
            foreach (int i in h.t) ht.Add(i + b.v.Count);
            m.SetTriangles(ht, 1);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        void LateUpdate()
        {
            if (groups == null) return;
            Game7Director d = Game7Director.I;
            float at = d != null ? d.AnimTime : Time.time;
            float energy = d != null ? d.CrowdEnergy() : 0.4f;
            float jumpAmp = Mathf.Lerp(0f, 0.42f, Mathf.InverseLerp(0.55f, 1f, energy));
            float sway = 0.01f + 0.02f * energy;

            Matrix4x4 root = transform.localToWorldMatrix;
            bool identity = root.isIdentity;
            int layer = gameObject.layer;
            int subs = person.subMeshCount;

            // On the headset: only draw what's in front of you, and only for the headset camera.
            cullNow = false;
            drawCam = null;
            if (onHeadset && cullBehindViewer)
            {
                if (viewCam == null || !viewCam.isActiveAndEnabled) viewCam = Camera.main;
                if (viewCam != null)
                {
                    Transform ct = viewCam.transform;
                    camPos = ct.position;
                    camFwd = ct.forward;
                    cullNow = true;
                    drawCam = viewCam;
                }
            }

            DrawCharacters(d, at, energy, root, identity, CharacterLayer);

            foreach (Group g in groups)
            {
                for (int c = 0; c < g.baseChunks.Length; c++)
                {
                    Matrix4x4[] bs = g.baseChunks[c], dr = g.drawChunks[c];
                    float[] ph = g.phaseChunks[c], am = g.ampChunks[c];
                    int n = 0;
                    for (int i = 0; i < bs.Length; i++)
                    {
                        Matrix4x4 m = bs[i];
                        if (cullNow && !Visible(m.m03, m.m13, m.m23) && identity) continue;
                        float s = Mathf.Sin(at * (6.5f + am[i] * 2f) + ph[i]);
                        float dy = (s > 0f ? s * jumpAmp * am[i] : 0f) + Mathf.Sin(at * 2.1f + ph[i]) * sway;
                        m.m13 += dy;
                        Matrix4x4 w = identity ? m : root * m;
                        if (cullNow && !identity && !Visible(w.m03, w.m13, w.m23)) continue;
                        dr[n++] = w;
                    }
                    if (n == 0) continue;
                    for (int sm = 0; sm < subs && sm < g.mats.Length; sm++)
                        if (g.mats[sm] != null)
                            Graphics.DrawMeshInstanced(person, sm, g.mats[sm], dr, n, null, ShadowCastingMode.Off, false, layer, drawCam);
                }
            }
        }
    }
}
