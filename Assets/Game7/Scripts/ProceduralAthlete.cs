using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>
    /// Builds a smooth, anatomically proportioned basketball player from lofted meshes:
    /// two-segment arms and legs (knees + elbows), muscle shaping, jersey with name and number,
    /// baggy shorts, socks, sneakers, head with hair, ears and optional beard.
    /// </summary>
    public static class ProceduralAthlete
    {
        public struct Look
        {
            public float height;
            public Color skin, hair, jersey, trim, shorts, socks, shoes, numberColor;
            public string lastName;
            public int number;
            public bool beard;
            public float build;        // 0 = lean guard, 1 = big man
        }

        // ---------- mesh helpers ----------
        /// <summary>Tube hanging down from the origin along -Y. Rings are given top to bottom.</summary>
        static Mesh Tube(string name, float length, float[] rx, float[] rz, float[] cz = null, int seg = 14)
        {
            int rings = rx.Length;
            List<Vector3> v = new List<Vector3>();
            List<int> t = new List<int>();
            for (int i = 0; i < rings; i++)
            {
                float y = -length * i / (rings - 1);
                float oz = cz != null ? cz[i] : 0f;
                for (int j = 0; j < seg; j++)
                {
                    float a = Mathf.PI * 2f * j / seg;
                    v.Add(new Vector3(Mathf.Cos(a) * rx[i], y, Mathf.Sin(a) * rz[i] + oz));
                }
            }
            for (int i = 0; i < rings - 1; i++)
                for (int j = 0; j < seg; j++)
                {
                    int a = i * seg + j, b = i * seg + (j + 1) % seg, c = (i + 1) * seg + (j + 1) % seg, d = (i + 1) * seg + j;
                    t.Add(a); t.Add(b); t.Add(c);
                    t.Add(a); t.Add(c); t.Add(d);
                }
            int top = v.Count; v.Add(new Vector3(0, 0, cz != null ? cz[0] : 0f));
            int bot = v.Count; v.Add(new Vector3(0, -length, cz != null ? cz[rings - 1] : 0f));
            for (int j = 0; j < seg; j++)
            {
                int j2 = (j + 1) % seg;
                t.Add(top); t.Add(j2); t.Add(j);
                int lb = (rings - 1) * seg;
                t.Add(bot); t.Add(lb + j); t.Add(lb + j2);
            }
            Mesh m = new Mesh { name = name };
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static GameObject Part(string name, Transform parent, Mesh mesh, Material mat, Vector3 pos, Vector3 euler, bool shadows = true)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = Quaternion.Euler(euler);
            g.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer r = g.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return g;
        }

        static Transform Joint(string name, Transform parent, Vector3 worldOffsetFromParent)
        {
            Transform t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = worldOffsetFromParent;
            return t;
        }

        static float[] S(float k, params float[] v) { for (int i = 0; i < v.Length; i++) v[i] *= k; return v; }

        // ---------- builder ----------
        public static AthleteRig Build(Transform root, Look lk)
        {
            float H = lk.height;
            float k = H / 2.0f;                         // proportions authored for a 2.00 m player
            float bulk = Mathf.Lerp(0.92f, 1.12f, lk.build);

            Material skin = Game7Assets.Lit(lk.skin, 0.38f);
            Material hair = Game7Assets.Lit(lk.hair, 0.15f);
            Material jersey = Game7Assets.Lit(lk.jersey, 0.3f);
            Material trim = Game7Assets.Lit(lk.trim, 0.3f);
            Material shorts = Game7Assets.Lit(lk.shorts, 0.3f);
            Material socks = Game7Assets.Lit(lk.socks, 0.1f);
            Material shoes = Game7Assets.Lit(lk.shoes, 0.55f);
            Material sole = Game7Assets.Lit(new Color(0.93f, 0.93f, 0.93f), 0.2f);
            Material dark = Game7Assets.Lit(new Color(0.06f, 0.05f, 0.05f), 0.6f);

            float ankleH = 0.09f * k;
            float shinL = 0.47f * k, thighL = 0.49f * k;
            float hipH = ankleH + shinL + thighL;       // ~1.05 m for a 2 m player
            float hipW = 0.095f * k * bulk;
            float shoulderW = 0.215f * k * bulk;
            float upperArmL = 0.33f * k, foreArmL = 0.29f * k;
            float torsoL = 0.53f * k;                   // hip joint -> base of neck

            AthleteRig r = new AthleteRig { root = root };

            // skeleton (rest pose: legs straight down, arms hanging slightly out)
            r.hips = Joint("Hips", root, new Vector3(0, hipH, 0));
            r.spine = Joint("Spine", r.hips, new Vector3(0, 0.12f * k, 0));
            r.chest = Joint("Chest", r.spine, new Vector3(0, 0.2f * k, 0));
            Transform neck = Joint("Neck", r.chest, new Vector3(0, torsoL - 0.32f * k, 0));
            r.head = Joint("Head", neck, new Vector3(0, 0.08f * k, 0.01f));

            r.upperLegL = Joint("UpperLeg L", r.hips, new Vector3(-hipW, 0, 0));
            r.upperLegR = Joint("UpperLeg R", r.hips, new Vector3(hipW, 0, 0));
            r.lowerLegL = Joint("LowerLeg L", r.upperLegL, new Vector3(0, -thighL, 0));
            r.lowerLegR = Joint("LowerLeg R", r.upperLegR, new Vector3(0, -thighL, 0));
            r.footL = Joint("Foot L", r.lowerLegL, new Vector3(0, -shinL, 0));
            r.footR = Joint("Foot R", r.lowerLegR, new Vector3(0, -shinL, 0));
            Transform toeL = Joint("Toe L", r.footL, new Vector3(0, -ankleH * 0.6f, 0.2f * k));
            Transform toeR = Joint("Toe R", r.footR, new Vector3(0, -ankleH * 0.6f, 0.2f * k));

            float shoulderY = torsoL - 0.32f * k - 0.035f * k;
            r.upperArmL = Joint("UpperArm L", r.chest, new Vector3(-shoulderW, shoulderY, 0));
            r.upperArmR = Joint("UpperArm R", r.chest, new Vector3(shoulderW, shoulderY, 0));
            Vector3 armDirL = new Vector3(-0.2f, -1f, 0f).normalized, armDirR = new Vector3(0.2f, -1f, 0f).normalized;
            r.lowerArmL = Joint("LowerArm L", r.upperArmL, armDirL * upperArmL);
            r.lowerArmR = Joint("LowerArm R", r.upperArmR, armDirR * upperArmL);
            Transform handL = Joint("Hand L", r.lowerArmL, armDirL * foreArmL);
            Transform handR = Joint("Hand R", r.lowerArmR, armDirR * foreArmL);

            // ---------- meshes ----------
            // legs
            Mesh thighSkin = Tube("Thigh", thighL, S(k * bulk, 0.085f, 0.09f, 0.085f, 0.075f, 0.062f, 0.055f), S(k * bulk, 0.085f, 0.095f, 0.09f, 0.08f, 0.065f, 0.058f));
            Mesh shortsLeg = Tube("ShortsLeg", thighL * 0.82f, S(k * bulk, 0.115f, 0.118f, 0.115f, 0.11f), S(k * bulk, 0.12f, 0.122f, 0.12f, 0.115f));
            Mesh shinSkin = Tube("Shin", shinL, S(k * bulk, 0.058f, 0.06f, 0.062f, 0.055f, 0.045f, 0.04f, 0.036f),
                                                S(k * bulk, 0.06f, 0.07f, 0.074f, 0.062f, 0.048f, 0.042f, 0.038f),
                                                S(k, 0f, -0.012f, -0.018f, -0.01f, -0.004f, 0f, 0f));
            Mesh sock = Tube("Sock", shinL * 0.32f, S(k, 0.046f, 0.044f, 0.044f), S(k, 0.05f, 0.047f, 0.047f));
            Mesh shoe = Tube("Shoe", 0.32f * k, S(k, 0.045f, 0.055f, 0.058f, 0.056f, 0.05f, 0.03f), S(k, 0.06f, 0.062f, 0.058f, 0.05f, 0.042f, 0.03f), null, 12);
            Mesh soleM = Tube("Sole", 0.33f * k, S(k, 0.047f, 0.058f, 0.06f, 0.058f, 0.052f, 0.032f), S(k, 0.012f, 0.012f, 0.012f, 0.012f, 0.012f, 0.01f), null, 12);
            foreach (int side in new[] { -1, 1 })
            {
                Transform up = side < 0 ? r.upperLegL : r.upperLegR;
                Transform lo = side < 0 ? r.lowerLegL : r.lowerLegR;
                Transform ft = side < 0 ? r.footL : r.footR;
                Part("Thigh", up, thighSkin, skin, Vector3.zero, Vector3.zero);
                Part("Shorts Leg", up, shortsLeg, shorts, new Vector3(0, 0.03f * k, 0), Vector3.zero);
                Part("Shin", lo, shinSkin, skin, Vector3.zero, Vector3.zero);
                Part("Knee", lo, Tube("Knee", 0.08f * k, S(k * bulk, 0.03f, 0.062f, 0.058f, 0.03f), S(k * bulk, 0.03f, 0.068f, 0.062f, 0.03f)), skin, new Vector3(0, 0.035f * k, 0.004f), Vector3.zero);
                Part("Sock", lo, sock, socks, new Vector3(0, -shinL * 0.68f, 0), Vector3.zero);
                // shoe points forward (+Z): rotate a -Y tube by -90 degrees around X
                Part("Shoe", ft, shoe, shoes, new Vector3(0, -ankleH * 0.35f, -0.08f * k), new Vector3(-90, 0, 0));
                Part("Sole", ft, soleM, sole, new Vector3(0, -ankleH + 0.012f * k, -0.085f * k), new Vector3(-90, 0, 0));
            }

            // pelvis + shorts body + waistband
            Part("Shorts", r.hips, Tube("ShortsBody", 0.2f * k, S(k * bulk, 0.165f, 0.175f, 0.185f, 0.19f, 0.19f), S(k * bulk, 0.12f, 0.125f, 0.13f, 0.13f, 0.128f)),
                 shorts, new Vector3(0, 0.1f * k, 0), Vector3.zero);
            Part("Waistband", r.hips, Tube("Waistband", 0.035f * k, S(k * bulk, 0.168f, 0.168f), S(k * bulk, 0.123f, 0.123f)), trim, new Vector3(0, 0.115f * k, 0), Vector3.zero);

            // torso (jersey) hangs from the base of the neck down to the hips
            Mesh jerseyM = Tube("Jersey", torsoL + 0.02f * k,
                S(k * bulk, 0.08f, 0.17f, 0.2f, 0.19f, 0.175f, 0.16f, 0.155f, 0.16f, 0.165f),
                S(k * bulk, 0.065f, 0.11f, 0.13f, 0.13f, 0.12f, 0.11f, 0.11f, 0.115f, 0.12f),
                S(k, 0f, 0f, 0.012f, 0.015f, 0.01f, 0.005f, 0f, 0f, 0f));
            Part("Jersey", neck, jerseyM, jersey, new Vector3(0, 0.005f * k, 0), Vector3.zero);
            Part("Neckline", neck, Tube("Neckline", 0.03f * k, S(k * bulk, 0.083f, 0.1f), S(k * bulk, 0.068f, 0.085f)), trim, new Vector3(0, 0.01f * k, 0.003f), Vector3.zero);
            Part("Neck", neck, Tube("NeckSkin", 0.11f * k, S(k * bulk, 0.05f, 0.055f, 0.062f, 0.065f), S(k * bulk, 0.05f, 0.055f, 0.058f, 0.06f)), skin, new Vector3(0, 0.09f * k, 0), Vector3.zero);

            // arms: deltoid, upper arm, forearm, hand
            foreach (int side in new[] { -1, 1 })
            {
                Transform ua = side < 0 ? r.upperArmL : r.upperArmR;
                Transform la = side < 0 ? r.lowerArmL : r.lowerArmR;
                Transform hd = side < 0 ? handL : handR;
                Vector3 dir = side < 0 ? armDirL : armDirR;
                Quaternion along = Quaternion.FromToRotation(Vector3.down, dir);
                Part("Deltoid", ua, Tube("Deltoid", 0.15f * k, S(k * bulk, 0.04f, 0.065f, 0.068f, 0.06f, 0.04f), S(k * bulk, 0.04f, 0.068f, 0.07f, 0.062f, 0.04f)),
                     skin, new Vector3(0, 0.035f * k, 0), along.eulerAngles);
                Part("Armhole Trim", ua, Tube("Armhole", 0.02f * k, S(k * bulk, 0.07f, 0.07f), S(k * bulk, 0.072f, 0.072f)), trim, new Vector3(0, 0.02f * k, 0), along.eulerAngles, false);
                Part("UpperArm", ua, Tube("UpperArm", upperArmL, S(k * bulk, 0.055f, 0.058f, 0.06f, 0.055f, 0.046f, 0.042f), S(k * bulk, 0.055f, 0.062f, 0.064f, 0.058f, 0.048f, 0.042f)),
                     skin, Vector3.zero, along.eulerAngles);
                Part("Forearm", la, Tube("Forearm", foreArmL, S(k * bulk, 0.044f, 0.047f, 0.044f, 0.038f, 0.032f, 0.028f), S(k * bulk, 0.044f, 0.05f, 0.046f, 0.038f, 0.03f, 0.025f)),
                     skin, Vector3.zero, along.eulerAngles);
                Part("Hand", hd, Tube("Hand", 0.2f * k, S(k, 0.03f, 0.042f, 0.047f, 0.045f, 0.035f, 0.015f), S(k, 0.022f, 0.022f, 0.02f, 0.017f, 0.014f, 0.008f)),
                     skin, Vector3.zero, along.eulerAngles);
            }

            // head: skull, face, jaw, hair, ears, nose, optional beard
            Mesh headM = Tube("Head", 0.25f * k,
                S(k, 0.03f, 0.072f, 0.086f, 0.09f, 0.088f, 0.082f, 0.072f, 0.055f, 0.025f),
                S(k, 0.03f, 0.085f, 0.1f, 0.104f, 0.1f, 0.094f, 0.085f, 0.068f, 0.035f),
                S(k, -0.005f, -0.005f, 0f, 0.004f, 0.008f, 0.012f, 0.016f, 0.02f, 0.025f), 16);
            Part("Head", r.head, headM, skin, new Vector3(0, 0.25f * k, 0), Vector3.zero);
            Mesh hairM = Tube("Hair", 0.085f * k, S(k, 0.036f, 0.07f, 0.083f, 0.09f, 0.093f), S(k, 0.04f, 0.085f, 0.1f, 0.106f, 0.108f),
                              S(k, -0.012f, -0.012f, -0.012f, -0.014f, -0.018f), 16);
            Part("Hair", r.head, hairM, hair, new Vector3(0, 0.258f * k, 0f), Vector3.zero);
            Mesh ear = Tube("Ear", 0.06f * k, S(k, 0.008f, 0.014f, 0.013f, 0.008f), S(k, 0.012f, 0.022f, 0.02f, 0.012f), null, 8);
            Part("Ear L", r.head, ear, skin, new Vector3(-0.09f * k, 0.15f * k, -0.005f), Vector3.zero);
            Part("Ear R", r.head, ear, skin, new Vector3(0.09f * k, 0.15f * k, -0.005f), Vector3.zero);
            Part("Nose", r.head, Tube("Nose", 0.05f * k, S(k, 0.008f, 0.012f, 0.017f, 0.015f), S(k, 0.008f, 0.012f, 0.018f, 0.014f), null, 8),
                 skin, new Vector3(0, 0.145f * k, 0.105f * k), new Vector3(-12, 0, 0), false);
            Mesh brow = Tube("Brow", 0.012f * k, S(k, 0.06f, 0.06f), S(k, 0.012f, 0.012f), null, 10);
            Part("Brow", r.head, brow, hair, new Vector3(0, 0.168f * k, 0.096f * k), Vector3.zero, false);
            Mesh eye = Tube("Eye", 0.012f * k, S(k, 0.006f, 0.01f, 0.006f), S(k, 0.004f, 0.006f, 0.004f), null, 8);
            Part("Eye L", r.head, eye, dark, new Vector3(-0.033f * k, 0.162f * k, 0.1f * k), Vector3.zero, false);
            Part("Eye R", r.head, eye, dark, new Vector3(0.033f * k, 0.162f * k, 0.1f * k), Vector3.zero, false);
            if (lk.beard)
            {
                Mesh beard = Tube("Beard", 0.07f * k, S(k, 0.078f, 0.075f, 0.064f, 0.045f, 0.02f), S(k, 0.092f, 0.088f, 0.077f, 0.06f, 0.03f),
                                  S(k, 0.018f, 0.02f, 0.022f, 0.025f, 0.027f), 16);
                Part("Beard", r.head, beard, hair, new Vector3(0, 0.072f * k, 0.002f), Vector3.zero);
            }

            // name + number (front and back)
            string num = lk.number.ToString();
            TextMesh front = Game7Assets.Text(r.chest, num, new Vector3(0, 0.09f * k, 0.143f * k * bulk), 0.17f * k, lk.numberColor);
            front.transform.localRotation = Quaternion.Euler(-4, 180, 0);
            front.name = "Number Front";
            TextMesh back = Game7Assets.Text(r.chest, num, new Vector3(0, 0.05f * k, -0.142f * k * bulk), 0.21f * k, lk.numberColor);
            back.name = "Number Back";
            if (!string.IsNullOrEmpty(lk.lastName))
            {
                TextMesh nm = Game7Assets.Text(r.chest, lk.lastName.ToUpperInvariant(), new Vector3(0, 0.2f * k, -0.137f * k * bulk), 0.05f * k, lk.numberColor);
                nm.name = "Name Back";
            }

            r.CaptureRest(handL, handR, toeL, toeR);
            return r;
        }
    }
}
