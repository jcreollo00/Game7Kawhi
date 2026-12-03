using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>
    /// Thousands of low-poly fans drawn with GPU instancing (cheap enough for Quest 3).
    /// They sway, rise as Kawhi drives, freeze during the bounces, and jump when it drops.
    /// </summary>
    public class CrowdRenderer : MonoBehaviour
    {
        public float spacing = 0.62f;
        [Range(0f, 1f)] public float fill = 0.9f;
        public int seed = 7;
        public Transform[] keepClear;
        public float keepClearRadius = 1.1f;

        public Color[] shirtColors =
        {
            new Color(0.78f, 0.07f, 0.12f), new Color(0.78f, 0.07f, 0.12f), new Color(0.08f, 0.08f, 0.09f),
            new Color(0.92f, 0.92f, 0.92f), new Color(0.45f, 0.45f, 0.48f), new Color(0.05f, 0.25f, 0.55f)
        };
        public Color[] skinTones =
        {
            new Color(0.86f, 0.70f, 0.58f), new Color(0.62f, 0.45f, 0.33f), new Color(0.40f, 0.27f, 0.19f)
        };

        class Group
        {
            public Material body, head;
            public readonly List<Matrix4x4> mats = new List<Matrix4x4>();
            public readonly List<float> phase = new List<float>();
            public readonly List<float> amp = new List<float>();
            public Matrix4x4[][] baseChunks, drawChunks;
            public float[][] phaseChunks, ampChunks;
        }

        Mesh person;
        Group[] groups;
        System.Random rng;
        Vector3[] clearPts;
        public int Count { get; private set; }

        void Start()
        {
            person = MakePerson();
            rng = new System.Random(seed);
            groups = new Group[shirtColors.Length * skinTones.Length];
            for (int s = 0; s < shirtColors.Length; s++)
                for (int k = 0; k < skinTones.Length; k++)
                    groups[s * skinTones.Length + k] = new Group
                    {
                        body = Game7Assets.Lit(shirtColors[s] * 0.85f, 0.1f),
                        head = Game7Assets.Lit(skinTones[k], 0.2f)
                    };

            List<Vector3> clear = new List<Vector3>();
            if (keepClear != null)
                foreach (Transform t in keepClear)
                    if (t != null) clear.Add(transform.InverseTransformPoint(t.position));
            clearPts = clear.ToArray();

            List<ArenaBuilder.Row> rows = ArenaBuilder.Rows();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].concourse) continue;
                ArenaBuilder.Row r = rows[i];
                PlaceRow(r.start + r.depth * 0.5f, r.height, 1f, false);
            }
            PlaceRow(-1.4f, 0f, 0.74f, true);   // courtside, seated
            Finish();
        }

        void PlaceRow(float offset, float y, float heightScale, bool courtside)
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
                    Place(a + dir * s, inward, heightScale, courtside);
                    s += spacing;
                }
                carry = s - len;
            }
        }

        void Place(Vector3 p, Vector3 inward, float heightScale, bool courtside)
        {
            if (rng.NextDouble() > fill) return;
            if (courtside && p.z < 0 && Mathf.Abs(p.x) < 9.5f) return;      // benches + scorer's table
            if (courtside && Mathf.Abs(p.z) < 2.2f) return;                   // stanchions
            foreach (Vector3 c in clearPts)
            {
                Vector3 dd = p - c; dd.y = 0;
                if (dd.sqrMagnitude < keepClearRadius * keepClearRadius && Mathf.Abs(p.y - c.y) < 1.5f) return;
            }
            Quaternion rot = Quaternion.LookRotation(inward) * Quaternion.Euler(0, (float)(rng.NextDouble() * 24 - 12), 0);
            float w = 0.9f + (float)rng.NextDouble() * 0.2f;
            float h = (0.9f + (float)rng.NextDouble() * 0.18f) * heightScale;
            Group g = groups[rng.Next(groups.Length)];
            g.mats.Add(Matrix4x4.TRS(p, rot, new Vector3(w, h, w)));
            g.phase.Add((float)(rng.NextDouble() * Mathf.PI * 2));
            g.amp.Add(0.6f + (float)rng.NextDouble() * 0.6f);
            Count++;
        }

        void Finish()
        {
            const int chunk = 1023;
            foreach (Group g in groups)
            {
                int n = g.mats.Count;
                int chunks = (n + chunk - 1) / chunk;
                g.baseChunks = new Matrix4x4[chunks][];
                g.drawChunks = new Matrix4x4[chunks][];
                g.phaseChunks = new float[chunks][];
                g.ampChunks = new float[chunks][];
                for (int c = 0; c < chunks; c++)
                {
                    int len = Mathf.Min(chunk, n - c * chunk);
                    g.baseChunks[c] = g.mats.GetRange(c * chunk, len).ToArray();
                    g.drawChunks[c] = new Matrix4x4[len];
                    g.phaseChunks[c] = g.phase.GetRange(c * chunk, len).ToArray();
                    g.ampChunks[c] = g.amp.GetRange(c * chunk, len).ToArray();
                }
            }
        }

        static Mesh MakePerson()
        {
            MeshKit b = new MeshKit();
            b.Box(new Vector3(0, 0.55f, 0), new Vector3(0.36f, 1.1f, 0.24f), Quaternion.identity);     // legs + hips
            b.Box(new Vector3(0, 1.27f, 0), new Vector3(0.46f, 0.38f, 0.27f), Quaternion.identity);    // torso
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

            foreach (Group g in groups)
            {
                for (int c = 0; c < g.baseChunks.Length; c++)
                {
                    Matrix4x4[] bs = g.baseChunks[c], dr = g.drawChunks[c];
                    float[] ph = g.phaseChunks[c], am = g.ampChunks[c];
                    for (int i = 0; i < bs.Length; i++)
                    {
                        float s = Mathf.Sin(at * (6.5f + am[i] * 2f) + ph[i]);
                        float dy = (s > 0f ? s * jumpAmp * am[i] : 0f) + Mathf.Sin(at * 2.1f + ph[i]) * sway;
                        Matrix4x4 m = bs[i];
                        m.m13 += dy;
                        dr[i] = identity ? m : root * m;
                    }
                    Graphics.DrawMeshInstanced(person, 0, g.body, dr, dr.Length, null, ShadowCastingMode.Off, false, layer);
                    Graphics.DrawMeshInstanced(person, 1, g.head, dr, dr.Length, null, ShadowCastingMode.Off, false, layer);
                }
            }
        }
    }
}
