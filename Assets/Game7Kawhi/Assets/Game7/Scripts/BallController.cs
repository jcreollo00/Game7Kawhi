using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Scripted ball: inbound pass, four dribbles, fadeaway release, and the four rim bounces before it drops.
    /// Fully deterministic from the Director's time, so you can freeze, slow down or restart at any moment.
    /// </summary>
    public class BallController : MonoBehaviour
    {
        [Header("Shot")]
        public float flightTime = 1.05f;
        [Tooltip("Height of each hop off the rim (meters). The 4th hop is the one that falls in.")]
        public float[] hopHeights = { 0.55f, 0.32f, 0.18f, 0.05f };
        public float dribblePeriod = 0.6f;

        [Header("Bullet-time visuals")]
        public bool showArcWhenSlow = true;
        public Color arcColor = new Color(1f, 0.85f, 0.2f);

        [NonSerialized] public List<float> rimTimes = new List<float>();
        [NonSerialized] public List<float> dribbleTimes = new List<float>();
        [NonSerialized] public List<float> floorTimes = new List<float>();
        [NonSerialized] public float tMake = 99f;
        [NonSerialized] public Vector3[] rimPoints = new Vector3[0];

        public Vector3 LocalPos { get; private set; }
        public float GatherTime => tGather;

        struct Seg
        {
            public float t0, t1;
            public Vector3 p0, v0;
            public Vector3 At(float t) { float u = t - t0; return p0 + v0 * u + 0.5f * G * u * u; }
        }

        static readonly Vector3 G = new Vector3(0, -9.81f, 0);

        Game7Director d;
        PlayerFigure shooter, inbounder;
        readonly List<Seg> segs = new List<Seg>();
        Seg passSeg;
        float tGather;
        Vector3 releasePt, restPoint, rollVel;
        float restTime;
        bool built;

        Transform ballT;
        TrailRenderer trail;
        LineRenderer arc;
        readonly List<TextMesh> bounceLabels = new List<TextMesh>();
        Transform cam;

        void Start()
        {
            d = Game7Director.I;
            Game7Cast cast = FindFirstObjectByType<Game7Cast>();
            if (cast != null) { shooter = cast.shooter; inbounder = cast.inbounder; }
            MakeVisuals();
            if (d != null && shooter != null && inbounder != null) Build();
            else Debug.LogWarning("Game7: ball needs a Director plus a shooter and inbounder in the Cast.");
        }

        // ---------- trajectory ----------
        static Seg FromDuration(Vector3 a, Vector3 b, float t0, float dur)
        {
            Vector3 v = (b - a - 0.5f * G * dur * dur) / dur;
            return new Seg { t0 = t0, t1 = t0 + dur, p0 = a, v0 = v };
        }

        static float HopDuration(Vector3 a, Vector3 b, float h)
        {
            float up = Mathf.Sqrt(2f * h / 9.81f);
            float down = Mathf.Sqrt(2f * Mathf.Max(0.001f, h + a.y - b.y) / 9.81f);
            return up + down;
        }

        Vector3 Fwd(PlayerFigure f, float t)
        {
            Vector3 a = PlayerFigure.EvalPath(f.spec.path, t);
            Vector3 v = PlayerFigure.EvalPath(f.spec.path, t + 0.08f) - a;
            v.y = 0;
            if (v.sqrMagnitude < 1e-4f) { v = ArenaBuilder.ShotHoop - a; v.y = 0; }
            return v.normalized;
        }

        Vector3 Hand(PlayerFigure f, float t)
        {
            Vector3 fw = Fwd(f, t);
            Vector3 right = Vector3.Cross(Vector3.up, fw);
            return PlayerFigure.EvalPath(f.spec.path, t) + fw * 0.35f + right * 0.25f;
        }

        Vector3 ToHoop(Vector3 from)
        {
            Vector3 v = ArenaBuilder.ShotHoop - from;
            v.y = 0;
            return v.normalized;
        }

        Vector3 ReleaseAt(float t)
        {
            Vector3 root = shooter.EvalRoot(t);
            return root + Vector3.up * (shooter.spec.height + 0.35f) + ToHoop(root) * 0.3f;
        }

        public void Build()
        {
            segs.Clear(); rimTimes.Clear(); dribbleTimes.Clear(); floorTimes.Clear();

            float tCatch = d.tCatch;
            int dribbles = Mathf.Max(1, Mathf.FloorToInt((d.tGatherTarget - tCatch) / dribblePeriod));
            tGather = tCatch + dribbles * dribblePeriod;
            for (int k = 0; k < dribbles; k++) dribbleTimes.Add(tCatch + dribblePeriod * (k + 0.5f));

            Vector3 catchPt = Hand(shooter, tCatch);
            catchPt.y = 1.05f;
            Vector3 inb = PlayerFigure.EvalPath(inbounder.spec.path, d.tPass);
            Vector3 passStart = inb + Vector3.up * 2.15f + (catchPt - inb).normalized * 0.25f;
            passStart.y = inb.y + 2.15f;
            passSeg = FromDuration(passStart, catchPt, d.tPass, tCatch - d.tPass);

            releasePt = ReleaseAt(d.tRelease);
            Vector3 C = ArenaBuilder.ShotHoop;
            Vector3 dd = C - releasePt; dd.y = 0; dd.Normalize();
            Vector3 pp = Vector3.Cross(Vector3.up, dd);
            float cy = ArenaBuilder.RimH + 0.13f;
            Vector3[] pts =
            {
                C - dd * 0.21f,
                C + dd * 0.19f + pp * 0.07f,
                C - pp * 0.19f + dd * 0.03f,
                C + pp * 0.09f
            };
            for (int i = 0; i < pts.Length; i++) pts[i].y = cy;
            rimPoints = pts;

            float t = d.tRelease;
            segs.Add(FromDuration(releasePt, pts[0], t, flightTime));
            t += flightTime;
            rimTimes.Add(t);
            for (int i = 0; i < 3; i++)
            {
                float dur = HopDuration(pts[i], pts[i + 1], hopHeights[Mathf.Min(i, hopHeights.Length - 1)]);
                segs.Add(FromDuration(pts[i], pts[i + 1], t, dur));
                t += dur;
                rimTimes.Add(t);
            }

            Vector3 floorPt = C + dd * 0.15f;
            floorPt.y = 0.12f;
            float lastHop = hopHeights.Length > 3 ? hopHeights[3] : 0.05f;
            float dDur = HopDuration(pts[3], floorPt, lastHop);
            Seg drop = FromDuration(pts[3], floorPt, t, dDur);
            segs.Add(drop);
            float vy = drop.v0.y;
            float dy = pts[3].y - ArenaBuilder.RimH;
            tMake = t + (vy + Mathf.Sqrt(vy * vy + 2f * 9.81f * dy)) / 9.81f;
            t += dDur;
            floorTimes.Add(t);

            Vector3 vIn = drop.v0 + G * dDur;
            Vector3 p = floorPt;
            Vector3 vh = new Vector3(vIn.x, 0, vIn.z) * 0.6f;
            float vyOut = -vIn.y * 0.55f;
            for (int k = 0; k < 7 && vyOut > 0.35f; k++)
            {
                float dur = 2f * vyOut / 9.81f;
                segs.Add(new Seg { t0 = t, t1 = t + dur, p0 = p, v0 = new Vector3(vh.x, vyOut, vh.z) });
                p += vh * dur;
                t += dur;
                floorTimes.Add(t);
                vyOut *= 0.55f;
                vh *= 0.75f;
            }
            restPoint = p;
            restTime = t;
            rollVel = vh;

            // bullet-time arc
            if (arc != null)
            {
                int n = 70;
                arc.positionCount = n;
                for (int i = 0; i < n; i++) arc.SetPosition(i, Eval(Mathf.Lerp(d.tRelease, tMake, i / (n - 1f))));
            }
            for (int i = 0; i < bounceLabels.Count && i < rimPoints.Length; i++)
                bounceLabels[i].transform.localPosition = rimPoints[i] + Vector3.up * 0.28f;

            built = true;
        }

        public Vector3 Eval(float t)
        {
            if (t < d.tPass)
            {
                Vector3 inb = PlayerFigure.EvalPath(inbounder.spec.path, t);
                return passSeg.p0 + (inb - PlayerFigure.EvalPath(inbounder.spec.path, d.tPass));
            }
            if (t < d.tCatch) return passSeg.At(t);
            if (t < tGather)
            {
                Vector3 h = Hand(shooter, t);
                h.y = 0.12f + 0.93f * Mathf.Abs(Mathf.Cos(Mathf.PI * (t - d.tCatch) / dribblePeriod));
                return h;
            }
            if (t < d.tRelease)
            {
                Vector3 a = Hand(shooter, tGather);
                a.y = 1.05f;
                float u = Mathf.SmoothStep(0f, 1f, (t - tGather) / Mathf.Max(0.01f, d.tRelease - tGather));
                Vector3 root = shooter.EvalRoot(t);
                Vector3 pocket = root + Vector3.up * (shooter.spec.height * 0.62f) + ToHoop(root) * 0.3f;
                if (u < 0.5f) return Vector3.Lerp(a, pocket, u * 2f);
                return Vector3.Lerp(pocket, ReleaseAt(t), (u - 0.5f) * 2f);
            }
            for (int i = 0; i < segs.Count; i++)
                if (t < segs[i].t1) return segs[i].At(t);
            float r = t - restTime;
            return restPoint + rollVel * ((1f - Mathf.Exp(-r * 1.5f)) / 1.5f);
        }

        public bool HolderIs(PlayerFigure f, float t)
        {
            if (!built) return false;
            return (f == shooter && t >= d.tCatch && t < d.tRelease) || (f == inbounder && t < d.tPass);
        }

        public void OnRestart()
        {
            if (trail != null) trail.Clear();
        }

        // ---------- visuals ----------
        void MakeVisuals()
        {
            GameObject b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            b.name = "Basketball";
            Destroy(b.GetComponent<Collider>());
            ballT = b.transform;
            ballT.SetParent(transform, false);
            ballT.localScale = Vector3.one * 0.24f;
            b.GetComponent<Renderer>().sharedMaterial = Game7Assets.Lit(new Color(0.85f, 0.38f, 0.12f), 0.3f);

            // seams so you can see the backspin
            MeshKit k = new MeshKit();
            k.Torus(Vector3.zero, 0.502f, 0.012f, 32, 4);
            Mesh seam = k.ToMesh("Seam");
            Material black = Game7Assets.Lit(new Color(0.05f, 0.05f, 0.05f));
            for (int i = 0; i < 2; i++)
            {
                GameObject s = new GameObject("Seam");
                s.transform.SetParent(ballT, false);
                s.transform.localRotation = i == 0 ? Quaternion.identity : Quaternion.Euler(90, 0, 0);
                s.AddComponent<MeshFilter>().sharedMesh = seam;
                s.AddComponent<MeshRenderer>().sharedMaterial = black;
            }

            trail = b.AddComponent<TrailRenderer>();
            trail.time = 0.5f;
            trail.widthMultiplier = 0.16f;
            trail.widthCurve = AnimationCurve.Linear(0, 1, 1, 0);
            trail.sharedMaterial = Game7Assets.Unlit(new Color(1f, 0.6f, 0.2f));
            trail.emitting = false;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            GameObject arcGO = new GameObject("Shot Arc");
            arcGO.transform.SetParent(transform, false);
            arc = arcGO.AddComponent<LineRenderer>();
            arc.useWorldSpace = false;
            arc.widthMultiplier = 0.025f;
            arc.sharedMaterial = Game7Assets.Unlit(arcColor);
            arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arc.enabled = false;

            for (int i = 0; i < 4; i++)
            {
                TextMesh tm = Game7Assets.Text(transform, (i + 1).ToString(), Vector3.zero, 0.16f, new Color(1f, 0.9f, 0.3f));
                tm.gameObject.SetActive(false);
                bounceLabels.Add(tm);
            }
        }

        void LateUpdate()
        {
            if (!built) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            float T = d.T;
            LocalPos = Eval(T);
            ballT.localPosition = LocalPos;

            // spin: backspin in flight, roll while dribbling
            Vector3 dir = ToHoop(releasePt);
            Vector3 axis = Vector3.Cross(Vector3.up, dir);
            float spin = T >= d.tRelease ? -(T - d.tRelease) * 900f : T * 500f;
            ballT.localRotation = Quaternion.AngleAxis(spin, axis);

            bool slow = !d.Waiting && (d.Paused || d.SpeedSetting < 0.99f);
            bool inFlight = T > d.tRelease && T < tMake + 0.3f;
            trail.emitting = inFlight && slow && !d.Paused;

            float scale = transform.lossyScale.x;
            bool showArc = showArcWhenSlow && slow && T > d.tRelease - 0.6f && T < tMake + 2f;
            arc.enabled = showArc;
            arc.widthMultiplier = 0.025f * scale;
            trail.widthMultiplier = 0.16f * scale;

            for (int i = 0; i < bounceLabels.Count; i++)
            {
                bool on = d.Paused && !d.Waiting && i < rimTimes.Count && T >= rimTimes[i] - 0.001f;
                if (bounceLabels[i].gameObject.activeSelf != on) bounceLabels[i].gameObject.SetActive(on);
                if (on && cam != null)
                    bounceLabels[i].transform.rotation = Quaternion.LookRotation(bounceLabels[i].transform.position - cam.position);
            }
        }
    }
}
