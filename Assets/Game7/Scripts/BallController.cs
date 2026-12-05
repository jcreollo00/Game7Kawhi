using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// The basketball, driven by real physics (see BallPhysics):
    ///  - Gasol's inbound pass is a simulated throw (gravity, drag, spin) solved to reach Kawhi's hands
    ///  - every dribble is a physical bounce off the floor (restitution 0.83) back up to his hand
    ///  - the shot is a full simulation: drag, Magnus lift from backspin, and rim / backboard /
    ///    floor collisions with friction. The release velocity and spin were solved so the ball
    ///    touches the rim four times and drops, like the real shot. The solution is baked into
    ///    ShotBake.asset so it plays back identically on the Quest.
    /// Everything is sampled from the Director's time, so freezing, slow motion and restart are exact.
    /// </summary>
    [DefaultExecutionOrder(50)]   // after the players are posed, so the ball can sit in Kawhi's hands
    public class BallController : MonoBehaviour
    {
        [Header("Physics")]
        public BallPhysics.Settings physics = new BallPhysics.Settings();
        public BallPhysics.ShotGoal goal = new BallPhysics.ShotGoal();
        [Tooltip("Solved shot. Re-bake with Game 7 > Bake Ball Physics after changing Kawhi's path, the release time or physics.")]
        public ShotBake bake;
        public int solveSeed = 5;

        [Header("Look")]
        [Tooltip("Optional basketball model. It is scaled to an official ball (24 cm) and replaces the built-in sphere.")]
        public GameObject ballModel;

        [Header("Dribbling")]
        public float dribblePeriod = 0.6f;
        public float handHeight = 1.0f;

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
        public bool UsingBake { get; private set; }

        struct Dribble { public float t0, t1, tHit, v0, vUp; public Vector3 a, b; }

        Game7Director d;
        PlayerFigure shooter, inbounder;
        BallPhysics.Result pass, shot;
        Vector3 passStart, releasePt;
        Quaternion releaseRot = Quaternion.identity;
        float tGather;
        readonly List<Dribble> dribbles = new List<Dribble>();
        bool built;

        Transform ballT;
        TrailRenderer trail;
        LineRenderer arc;
        readonly List<TextMesh> bounceLabels = new List<TextMesh>();
        Transform cam;

        void Start()
        {
            d = Game7Director.I;
            Game7Cast cast = FindAnyObjectByType<Game7Cast>();
            if (cast != null) { shooter = cast.shooter; inbounder = cast.inbounder; }
            MakeVisuals();
            if (d != null && shooter != null && inbounder != null) Build();
            else Debug.LogWarning("Game7: ball needs a Director plus a shooter and inbounder in the Cast.");
        }

        // ---------- helpers shared with the editor baker ----------
        public static Vector3 ReleasePoint(PlayerSpec shooterSpec, float tRelease)
        {
            Vector3 root = PlayerFigure.EvalRoot(shooterSpec, tRelease);
            Vector3 to = ArenaBuilder.ShotHoop - root; to.y = 0;
            return root + Vector3.up * (shooterSpec.height + 0.35f) + to.normalized * 0.3f;
        }

        public static BallPhysics.Hoop ShotHoopPhysics() { return BallPhysics.Hoop.Standard(1f); }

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
            Vector3 p = PlayerFigure.EvalPath(f.spec.path, t) + fw * 0.35f + right * 0.25f;
            p.y = handHeight;
            return p;
        }

        // ---------- build ----------
        public void Build()
        {
            rimTimes.Clear(); dribbleTimes.Clear(); floorTimes.Clear(); dribbles.Clear();
            BallPhysics.Hoop hoop = ShotHoopPhysics();

            // 1) physical dribbles: push down, bounce off the floor, rise back into the hand
            float tCatch = d.tCatch;
            int count = Mathf.Max(1, Mathf.FloorToInt((d.tGatherTarget - tCatch) / dribblePeriod));
            tGather = tCatch + count * dribblePeriod;
            for (int k = 0; k < count; k++)
            {
                float t0 = tCatch + k * dribblePeriod;
                Dribble db = SolveDribble(Hand(shooter, t0), Hand(shooter, t0 + dribblePeriod), t0, dribblePeriod);
                dribbles.Add(db);
                dribbleTimes.Add(db.tHit);
            }

            // 2) simulated inbound pass from Gasol's hands into Kawhi's
            Vector3 catchPt = Hand(shooter, tCatch);
            Vector3 inb = PlayerFigure.EvalPath(inbounder.spec.path, d.tPass);
            Vector3 toCatch = catchPt - inb; toCatch.y = 0;
            passStart = inb + toCatch.normalized * 0.3f + Vector3.up * 2.15f;
            Vector3 passSpin = Vector3.Cross(toCatch.normalized, Vector3.up) * 6f;
            float passT = tCatch - d.tPass;
            Vector3 pv = BallPhysics.SolveThrow(passStart, catchPt, passT, passSpin, hoop, physics);
            pass = BallPhysics.Simulate(passStart, pv, passSpin, d.tPass, passT, hoop, physics, 240f, true);

            // 3) the shot
            releasePt = ReleasePoint(shooter.spec, d.tRelease);
            releaseRot = RollRot(d.tRelease);
            string key = ShotBake.SettingsKey(physics, goal);
            if (bake != null && bake.Matches(releasePt, d.tRelease, key))
            {
                shot = bake.ToResult();
                UsingBake = true;
            }
            else
            {
                Debug.LogWarning("Game7: no matching ShotBake, so solving the shot now (run Game 7 > Bake Ball Physics to save it).");
                shot = SolveShotNow(hoop);
                UsingBake = false;
            }
            rimTimes.AddRange(shot.rimTimes);
            floorTimes.AddRange(shot.floorTimes);
            tMake = shot.made ? shot.makeTime : 99f;

            List<Vector3> rp = new List<Vector3>();
            foreach (float t in shot.rimTimes) rp.Add(shot.PosAt(t));
            rimPoints = rp.ToArray();

            if (arc != null)
            {
                int n = 90;
                float end = tMake < 90f ? tMake + 0.2f : d.tRelease + 3f;
                arc.positionCount = n;
                for (int i = 0; i < n; i++) arc.SetPosition(i, shot.PosAt(Mathf.Lerp(d.tRelease, end, i / (n - 1f))));
            }
            for (int i = 0; i < bounceLabels.Count; i++)
            {
                bool has = i < rimPoints.Length;
                if (has) bounceLabels[i].transform.localPosition = rimPoints[i] + Vector3.up * 0.28f;
            }
            built = true;
        }

        BallPhysics.Result SolveShotNow(BallPhysics.Hoop hoop)
        {
            float duration = Mathf.Max(4f, d.endTime - d.tRelease + 0.5f);
            for (int s = 0; s < 40; s++)
            {
                if (BallPhysics.Solve(releasePt, d.tRelease, hoop, physics, goal, solveSeed + s, 3000, out Vector3 v, out Vector3 w, out int tries))
                    return BallPhysics.Simulate(releasePt, v, w, d.tRelease, duration, hoop, physics, 240f, true);
            }
            Debug.LogWarning("Game7: could not find a 4-bounce solution; using a plain make.");
            Vector3 aim = hoop.rimCenter + Vector3.up * 0.1f;
            Vector3 v0 = BallPhysics.SolveThrow(releasePt, aim, 1.1f, Vector3.zero, hoop, physics);
            return BallPhysics.Simulate(releasePt, v0, Vector3.zero, d.tRelease, duration, hoop, physics, 240f, true);
        }

        Dribble SolveDribble(Vector3 a, Vector3 b, float t0, float period)
        {
            float g = physics.gravity, e = physics.floorBounce, r = BallPhysics.Radius;
            float h0 = a.y - r, h1 = b.y - r;
            float lo = 0f, hi = 25f;
            for (int i = 0; i < 40; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (DribbleTime(mid, h0, h1, g, e) > period) lo = mid; else hi = mid;
            }
            float v0 = hi;
            float tau1 = (-v0 + Mathf.Sqrt(v0 * v0 + 2f * g * h0)) / g;
            float vi = Mathf.Sqrt(v0 * v0 + 2f * g * h0);
            return new Dribble { t0 = t0, t1 = t0 + period, tHit = t0 + tau1, v0 = v0, vUp = e * vi, a = a, b = b };
        }

        static float DribbleTime(float v0, float h0, float h1, float g, float e)
        {
            float tau1 = (-v0 + Mathf.Sqrt(v0 * v0 + 2f * g * h0)) / g;
            float vu = e * Mathf.Sqrt(v0 * v0 + 2f * g * h0);
            float disc = vu * vu - 2f * g * h1;
            if (disc < 0f) return 1e6f;             // can't make it back up to the hand
            return tau1 + (vu - Mathf.Sqrt(disc)) / g;
        }

        Vector3 EvalDribble(Dribble db, float t)
        {
            float u = Mathf.Clamp01((t - db.t0) / (db.t1 - db.t0));
            Vector3 p = Vector3.Lerp(db.a, db.b, u);
            float g = physics.gravity, r = BallPhysics.Radius;
            if (t < db.tHit) { float s = t - db.t0; p.y = db.a.y - db.v0 * s - 0.5f * g * s * s; }
            else { float s = t - db.tHit; p.y = r + db.vUp * s - 0.5f * g * s * s; }
            p.y = Mathf.Max(r, p.y);
            return p;
        }

        Quaternion RollRot(float t)
        {
            if (t < d.tCatch) return pass != null ? pass.RotAt(t) : Quaternion.identity;
            Vector3 fw = Fwd(shooter, t);
            float dist = (t - d.tCatch) * 2.4f;
            return Quaternion.AngleAxis(dist / BallPhysics.Radius * Mathf.Rad2Deg, Vector3.Cross(Vector3.up, fw));
        }

        public Vector3 Eval(float t)
        {
            if (t < d.tPass)
            {
                Vector3 inb = PlayerFigure.EvalPath(inbounder.spec.path, t);
                return passStart + (inb - PlayerFigure.EvalPath(inbounder.spec.path, d.tPass));
            }
            if (t < d.tCatch) return pass.PosAt(t);
            if (t < tGather)
            {
                foreach (Dribble db in dribbles) if (t < db.t1) return EvalDribble(db, t);
            }
            if (t < d.tRelease)
            {
                Vector3 a = Hand(shooter, tGather);
                float u = Mathf.SmoothStep(0f, 1f, (t - tGather) / Mathf.Max(0.01f, d.tRelease - tGather));
                Vector3 root = shooter.EvalRoot(t);
                Vector3 to = ArenaBuilder.ShotHoop - root; to.y = 0;
                Vector3 pocket = root + Vector3.up * (shooter.spec.height * 0.62f) + to.normalized * 0.3f;
                if (u < 0.5f) return Vector3.Lerp(a, pocket, u * 2f);
                return Vector3.Lerp(pocket, ReleasePoint(shooter.spec, t), (u - 0.5f) * 2f);
            }
            return shot.PosAt(t);
        }

        Quaternion EvalRot(float t)
        {
            if (t < d.tRelease) return RollRot(t);
            return shot.RotAt(t) * releaseRot;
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
        static Texture2D BallTexture()
        {
            int W = 512, H = 256;
            Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = "Basketball", wrapMode = TextureWrapMode.Repeat };
            Color32[] px = new Color32[W * H];
            System.Random rng = new System.Random(2019);
            const float seam = 0.022f;
            for (int y = 0; y < H; y++)
            {
                float lat = ((y + 0.5f) / H - 0.5f) * Mathf.PI;
                for (int x = 0; x < W; x++)
                {
                    float lon = (x + 0.5f) / W * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
                    bool isSeam = Mathf.Abs(dir.y) < seam || Mathf.Abs(dir.x) < seam || Mathf.Abs(Mathf.Abs(dir.z) - 0.62f) < seam;
                    float pebble = 0.86f + 0.14f * (float)rng.NextDouble();
                    Color c = isSeam ? new Color(0.06f, 0.05f, 0.04f) : new Color(0.78f * pebble, 0.34f * pebble, 0.11f * pebble);
                    px[y * W + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        void UseBallModel(GameObject sphere)
        {
            GameObject model = Instantiate(ballModel, ballT);
            model.name = "Ball Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one;
            foreach (Collider c in model.GetComponentsInChildren<Collider>()) Destroy(c);
            Renderer[] rs = model.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) { Destroy(model); return; }
            Bounds bb = rs[0].bounds;
            foreach (Renderer r in rs) bb.Encapsulate(r.bounds);
            float size = Mathf.Max(bb.size.x, Mathf.Max(bb.size.y, bb.size.z));
            if (size > 1e-5f) model.transform.localScale = Vector3.one * (BallPhysics.Radius * 2f / size);
            bb = rs[0].bounds;
            foreach (Renderer r in rs) bb.Encapsulate(r.bounds);
            model.transform.position += ballT.position - bb.center;
            foreach (Renderer r in rs) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            sphere.GetComponent<Renderer>().enabled = false;
        }

        void MakeVisuals()
        {
            GameObject b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            b.name = "Basketball";
            Destroy(b.GetComponent<Collider>());
            ballT = b.transform;
            ballT.SetParent(transform, false);
            ballT.localScale = Vector3.one * (BallPhysics.Radius * 2f);
            Material m = new Material(Game7Assets.Lit(Color.white, 0.25f));
            Texture2D tex = BallTexture();
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            m.mainTexture = tex;
            b.GetComponent<Renderer>().sharedMaterial = m;
            if (ballModel != null) UseBallModel(b);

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

            for (int i = 0; i < 6; i++)
            {
                TextMesh tm = Game7Assets.Text(transform, (i + 1).ToString(), Vector3.zero, 0.16f, new Color(1f, 0.9f, 0.3f));
                tm.gameObject.SetActive(false);
                bounceLabels.Add(tm);
            }
        }

        // From the gather to the release the ball rides in Kawhi's hands (his posed arms), then hands back to
        // the solved flight exactly at the release point, so the shot physics and bounces are unchanged.
        Vector3 HandBlend(float T, Vector3 p)
        {
            if (shooter == null || ballT.parent == null || T < tGather - 0.1f || T >= d.tRelease) return p;
            if (!shooter.TryBallInHands(out Vector3 world)) return p;
            float w = Mathf.Clamp01((T - (tGather - 0.1f)) / 0.15f)
                    * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(d.tRelease - 0.12f, d.tRelease, T)));
            return Vector3.Lerp(p, ballT.parent.InverseTransformPoint(world), w);
        }

        void LateUpdate()
        {
            if (!built) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;
            float T = d.T;
            LocalPos = HandBlend(T, Eval(T));
            ballT.localPosition = LocalPos;
            ballT.localRotation = EvalRot(T);

            bool slow = !d.Waiting && (d.Paused || d.SpeedSetting < 0.99f);
            bool inFlight = T > d.tRelease && T < tMake + 0.3f;
            trail.emitting = inFlight && slow && !d.Paused;

            float scale = transform.lossyScale.x;
            arc.enabled = showArcWhenSlow && slow && T > d.tRelease - 0.6f && T < tMake + 2f;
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
