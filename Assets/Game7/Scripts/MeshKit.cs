using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game7
{
    /// <summary>Tiny helper for building procedural meshes (boxes, quads, line strips, tori).</summary>
    public class MeshKit
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<int> t = new List<int>();

        /// <summary>Quad a-b-c-d. Two-sided by default so winding never matters.</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool twoSided = true)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
            if (!twoSided) return;
            i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.Add(i); t.Add(i + 2); t.Add(i + 1);
            t.Add(i); t.Add(i + 3); t.Add(i + 2);
        }

        // One outward-facing face. cross(V, U) must equal the face normal.
        void Face(Vector3 c, Vector3 U, Vector3 V)
        {
            int i = v.Count;
            v.Add(c - U - V); v.Add(c - U + V); v.Add(c + U + V); v.Add(c + U - V);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        /// <summary>Closed box with outward faces (single-sided, cheap).</summary>
        public void Box(Vector3 center, Vector3 size, Quaternion rot)
        {
            Vector3 hx = rot * new Vector3(size.x * 0.5f, 0, 0);
            Vector3 hy = rot * new Vector3(0, size.y * 0.5f, 0);
            Vector3 hz = rot * new Vector3(0, 0, size.z * 0.5f);
            Face(center + hy, hx, hz);   // +y
            Face(center - hy, hz, hx);   // -y
            Face(center + hx, hz, hy);   // +x
            Face(center - hx, hy, hz);   // -x
            Face(center + hz, hy, hx);   // +z
            Face(center - hz, hx, hy);   // -z
        }

        /// <summary>A flat ribbon from a to b, lying in the plane whose normal is n.</summary>
        public void Segment(Vector3 a, Vector3 b, float width, Vector3 n)
        {
            Vector3 dir = b - a;
            if (dir.sqrMagnitude < 1e-8f) return;
            Vector3 side = Vector3.Cross(dir.normalized, n).normalized * (width * 0.5f);
            Quad(a - side, a + side, b + side, b - side);
        }

        public void Strip(IList<Vector3> pts, float width, Vector3 n, bool closed)
        {
            int count = pts.Count;
            int segs = closed ? count : count - 1;
            for (int i = 0; i < segs; i++) Segment(pts[i], pts[(i + 1) % count], width, n);
        }

        public void Torus(Vector3 center, float R, float r, int seg, int side)
        {
            for (int i = 0; i < seg; i++)
            for (int j = 0; j < side; j++)
            {
                Quad(TP(center, R, r, i, j, seg, side), TP(center, R, r, i + 1, j, seg, side),
                     TP(center, R, r, i + 1, j + 1, seg, side), TP(center, R, r, i, j + 1, seg, side));
            }
        }

        static Vector3 TP(Vector3 c, float R, float r, int i, int j, int seg, int side)
        {
            float a = Mathf.PI * 2f * i / seg;
            float b = Mathf.PI * 2f * j / side;
            Vector3 dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            return c + dir * (R + Mathf.Cos(b) * r) + Vector3.up * (Mathf.Sin(b) * r);
        }

        public static List<Vector3> Circle(Vector3 c, float radius, float a0Deg, float a1Deg, int seg)
        {
            List<Vector3> pts = new List<Vector3>();
            for (int i = 0; i <= seg; i++)
            {
                float a = Mathf.Deg2Rad * Mathf.Lerp(a0Deg, a1Deg, i / (float)seg);
                pts.Add(c + new Vector3(Mathf.Cos(a) * radius, 0, Mathf.Sin(a) * radius));
            }
            return pts;
        }

        public Mesh ToMesh(string name)
        {
            Mesh m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
