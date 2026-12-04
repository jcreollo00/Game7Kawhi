using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    public enum Team { Toronto, Philadelphia }
    public enum PoseKind { Jump, ArmsUp, Crouch, Celebrate, HeadDown }
    public enum BodyStyle { Detailed, Simple }

    [Serializable]
    public class PoseSpec
    {
        public PoseKind kind;
        public float t0;
        public float t1;
        public float amount = 1f;
        public PoseSpec() { }
        public PoseSpec(PoseKind k, float a, float b, float amt = 1f) { kind = k; t0 = a; t1 = b; amount = amt; }
    }

    [Serializable]
    public class PlayerSpec
    {
        public string displayName = "Player";
        public string lastName = "";
        public int number;
        public Team team;
        public float height = 2f;
        [Range(0f, 1f)] public float build = 0.5f;
        public Color skin = new Color(0.45f, 0.3f, 0.2f);
        public Color hair = new Color(0.05f, 0.04f, 0.03f);
        public bool beard;

        [Header("Body")]
        public BodyStyle bodyStyle = BodyStyle.Detailed;
        [Tooltip("Optional: a Humanoid model (e.g. Mixamo FBX with Rig = Humanoid). It replaces the built-in body " +
                 "and is posed automatically from the same choreography.")]
        public GameObject modelOverride;

        [Header("Choreography")]
        [Tooltip("Keyframes: x = time (s after inbound), y = court X, z = court Z")]
        public List<Vector3> path = new List<Vector3>();
        public List<PoseSpec> poses = new List<PoseSpec>();
        public bool isShooter;
        public bool isInbounder;
    }

    /// <summary>
    /// One player. The body can be the detailed procedural athlete, the simple blocky figure,
    /// or any Humanoid model. All of them are driven from the Director's time, so bullet time,
    /// slow motion and restart just work.
    /// </summary>
    public class PlayerFigure : MonoBehaviour
    {
        public PlayerSpec spec;

        AthleteRig rig;
        Transform labelT, cam;

        // simple body parts
        Transform hips, torso, head, legL, legR, armL, armR;
        float hipH;

        public void Init(PlayerSpec s)
        {
            spec = s;
            BuildDistanceTable();
            if (s.modelOverride != null) BuildHumanoid();
            if (rig == null && s.bodyStyle == BodyStyle.Detailed) BuildDetailed();
            if (rig == null) BuildSimple();
            labelT = Game7Assets.Text(transform, spec.displayName + "  #" + spec.number, new Vector3(0, spec.height + 0.35f, 0), 0.14f,
                new Color(1f, 0.92f, 0.5f)).transform;
            labelT.gameObject.SetActive(false);
        }

        // ---------- pure evaluation (also used by the ball) ----------
        public static Vector3 EvalPath(List<Vector3> path, float t)
        {
            if (path == null || path.Count == 0) return Vector3.zero;
            if (t <= path[0].x) return new Vector3(path[0].y, 0, path[0].z);
            int n = path.Count;
            for (int i = 0; i < n - 1; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                if (t > b.x) continue;
                float u = (b.x - a.x) > 1e-4f ? (t - a.x) / (b.x - a.x) : 1f;
                Vector3 p0 = Flat(path[Mathf.Max(0, i - 1)]);
                Vector3 p1 = Flat(a), p2 = Flat(b);
                Vector3 p3 = Flat(path[Mathf.Min(n - 1, i + 2)]);
                if ((p2 - p1).sqrMagnitude < 1e-6f) return p1;
                if ((p1 - p0).sqrMagnitude < 1e-6f) p0 = p1 - (p2 - p1);
                if ((p3 - p2).sqrMagnitude < 1e-6f) p3 = p2 + (p2 - p1);
                float u2 = u * u, u3 = u2 * u;
                return 0.5f * ((2f * p1) + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
            }
            return Flat(path[n - 1]);
        }

        static Vector3 Flat(Vector3 k) { return new Vector3(k.y, 0, k.z); }

        public float JumpAt(float t) { return JumpAt(spec, t); }

        public static float JumpAt(PlayerSpec spec, float t)
        {
            float j = 0f;
            foreach (PoseSpec p in spec.poses)
            {
                if (p.kind != PoseKind.Jump || t < p.t0 || t > p.t1 || p.t1 <= p.t0) continue;
                float u = (t - p.t0) / (p.t1 - p.t0);
                j += p.amount * 4f * u * (1f - u);
            }
            return j;
        }

        public Vector3 EvalRoot(float t) { return EvalRoot(spec, t); }
        public static Vector3 EvalRoot(PlayerSpec s, float t) { return EvalPath(s.path, t) + Vector3.up * JumpAt(s, t); }

        static float Ramp(PoseSpec p, float t)
        {
            if (t < p.t0 || t > p.t1) return 0f;
            return Smooth01(Mathf.Min((t - p.t0) / 0.15f, (p.t1 - t) / 0.15f)) * p.amount;
        }

        // ---------- smoothing helpers ----------
        // Everything here is a pure function of the Director's time T, so slow motion,
        // bullet time and restart stay exact.

        float[] distTable;                 // distance travelled along the path, sampled every DistStep
        float distT0;
        const float DistStep = 1f / 60f;
        float lastT = float.NaN;
        bool hasFacing;

        [Tooltip("How quickly players turn to face their target (higher = snappier).")]
        public float turnRate = 10f;

        static float Smooth01(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

        /// <summary>Smooth 0 -> 1 -> 0 bump over [a, b].</summary>
        static float Bump(float t, float a, float b)
        {
            if (t <= a || t >= b) return 0f;
            return 0.5f - 0.5f * Mathf.Cos((t - a) / (b - a) * Mathf.PI * 2f);
        }

        void BuildDistanceTable()
        {
            distTable = null;
            if (spec.path == null || spec.path.Count == 0) return;
            distT0 = spec.path[0].x;
            float t1 = spec.path[spec.path.Count - 1].x;
            int n = Mathf.Max(2, Mathf.CeilToInt((t1 - distT0) / DistStep) + 1);
            distTable = new float[n];
            Vector3 prev = EvalPath(spec.path, distT0);
            for (int i = 1; i < n; i++)
            {
                Vector3 cur = EvalPath(spec.path, distT0 + i * DistStep);
                distTable[i] = distTable[i - 1] + Vector3.Distance(prev, cur);
                prev = cur;
            }
        }

        float DistanceAt(float t)
        {
            if (distTable == null) return 0f;
            float f = (t - distT0) / DistStep;
            if (f <= 0f) return 0f;
            int i = Mathf.FloorToInt(f);
            if (i >= distTable.Length - 1) return distTable[distTable.Length - 1];
            return Mathf.Lerp(distTable[i], distTable[i + 1], f - i);
        }

        /// <summary>Knee bend around each jump: load before takeoff, absorb on landing.</summary>
        float LegBendAt(float t)
        {
            float b = 0f;
            foreach (PoseSpec p in spec.poses)
            {
                if (p.kind != PoseKind.Jump || p.t1 <= p.t0) continue;
                b = Mathf.Max(b, 0.6f * p.amount * Bump(t, p.t0 - 0.24f, p.t0 + 0.04f));
                b = Mathf.Max(b, 0.5f * p.amount * Bump(t, p.t1 - 0.03f, p.t1 + 0.3f));
            }
            return Mathf.Clamp01(b);
        }

        // ---------- bodies ----------
        void BuildDetailed()
        {
            bool tor = spec.team == Team.Toronto;
            ProceduralAthlete.Look lk = new ProceduralAthlete.Look
            {
                height = spec.height,
                build = spec.build,
                skin = spec.skin,
                hair = spec.hair,
                beard = spec.beard,
                lastName = string.IsNullOrEmpty(spec.lastName) ? LastWord(spec.displayName) : spec.lastName,
                number = spec.number,
                jersey = tor ? new Color(0.95f, 0.95f, 0.95f) : new Color(0.05f, 0.26f, 0.6f),
                shorts = tor ? new Color(0.95f, 0.95f, 0.95f) : new Color(0.05f, 0.26f, 0.6f),
                trim = tor ? new Color(0.78f, 0.06f, 0.12f) : new Color(0.82f, 0.08f, 0.15f),
                numberColor = tor ? new Color(0.78f, 0.06f, 0.12f) : new Color(0.97f, 0.97f, 0.97f),
                socks = tor ? new Color(0.95f, 0.95f, 0.95f) : new Color(0.06f, 0.06f, 0.07f),
                shoes = tor ? new Color(0.92f, 0.92f, 0.92f) : new Color(0.08f, 0.08f, 0.09f),
            };
            Transform body = new GameObject("Body (detailed)").transform;
            body.SetParent(transform, false);
            rig = ProceduralAthlete.Build(body, lk);
        }

        static string LastWord(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] parts = s.Split(' ');
            return parts[parts.Length - 1];
        }

        void BuildHumanoid()
        {
            GameObject model = Instantiate(spec.modelOverride, transform);
            model.name = "Body (" + spec.modelOverride.name + ")";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            Animator anim = model.GetComponentInChildren<Animator>();
            if (anim == null || !anim.isHuman)
            {
                Debug.LogWarning("Game7: model for " + spec.displayName + " is not a Humanoid. Set Rig > Animation Type = Humanoid in its import settings.");
                Destroy(model);
                return;
            }
            Transform headBone = anim.GetBoneTransform(HumanBodyBones.Head);
            float headY = headBone != null ? transform.InverseTransformPoint(headBone.position).y : 0f;
            if (headY > 0.1f) model.transform.localScale *= (spec.height * 0.9f) / headY;   // head bone sits ~90% of standing height
            AthleteRig r = AthleteRig.FromHumanoid(model.transform, anim);
            if (r == null) { Destroy(model); return; }
            anim.enabled = false;
            foreach (Collider c in model.GetComponentsInChildren<Collider>()) Destroy(c);
            rig = r;
        }

        Transform Node(string n, Transform parent, Vector3 pos)
        {
            Transform t = new GameObject(n).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        void Part(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Material m)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            g.name = type.ToString();
            Destroy(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = m;
        }

        void BuildSimple()
        {
            float H = spec.height;
            hipH = 0.48f * H;
            float legLen = hipH, armLen = 0.36f * H, torsoLen = 0.33f * H;
            bool tor = spec.team == Team.Toronto;
            Color jersey = tor ? new Color(0.95f, 0.95f, 0.95f) : new Color(0.04f, 0.27f, 0.62f);
            Color trim = tor ? new Color(0.80f, 0.07f, 0.12f) : new Color(0.95f, 0.95f, 0.97f);
            Material jm = Game7Assets.Lit(jersey, 0.2f), sk = Game7Assets.Lit(spec.skin, 0.35f);
            Material shoe = Game7Assets.Lit(tor ? new Color(0.08f, 0.08f, 0.08f) : new Color(0.9f, 0.9f, 0.9f), 0.4f);
            Material trimM = Game7Assets.Lit(trim, 0.2f);

            Transform body = Node("Body (simple)", transform, Vector3.zero);
            hips = Node("Hips", body, new Vector3(0, hipH, 0));
            legL = Node("Leg L", hips, new Vector3(-0.11f, 0, 0));
            legR = Node("Leg R", hips, new Vector3(0.11f, 0, 0));
            foreach (Transform leg in new[] { legL, legR })
            {
                Part(PrimitiveType.Capsule, leg, new Vector3(0, -legLen * 0.5f, 0), new Vector3(0.15f, legLen * 0.5f, 0.15f), sk);
                Part(PrimitiveType.Cube, leg, new Vector3(0, -legLen + 0.05f, 0.05f), new Vector3(0.13f, 0.1f, 0.3f), shoe);
            }
            Part(PrimitiveType.Cube, hips, new Vector3(0, -0.1f, 0), new Vector3(0.44f, 0.3f, 0.27f), jm);
            torso = Node("Torso", hips, Vector3.zero);
            Part(PrimitiveType.Cube, torso, new Vector3(0, torsoLen * 0.5f + 0.02f, 0), new Vector3(0.46f, torsoLen, 0.25f), jm);
            string num = spec.number.ToString();
            TextMesh front = Game7Assets.Text(torso, num, new Vector3(0, torsoLen * 0.55f, 0.13f), 0.22f, trim);
            front.transform.localRotation = Quaternion.Euler(0, 180, 0);
            Game7Assets.Text(torso, num, new Vector3(0, torsoLen * 0.55f, -0.13f), 0.26f, trim);
            armL = Node("Arm L", torso, new Vector3(-0.29f, torsoLen - 0.02f, 0));
            armR = Node("Arm R", torso, new Vector3(0.29f, torsoLen - 0.02f, 0));
            foreach (Transform arm in new[] { armL, armR })
                Part(PrimitiveType.Capsule, arm, new Vector3(0, -armLen * 0.5f, 0), new Vector3(0.11f, armLen * 0.5f, 0.11f), sk);
            head = Node("Head", torso, new Vector3(0, torsoLen + 0.15f, 0));
            Part(PrimitiveType.Sphere, head, new Vector3(0, 0.03f, 0), new Vector3(0.22f, 0.26f, 0.24f), sk);
            Part(PrimitiveType.Cube, torso, new Vector3(0, torsoLen + 0.01f, 0), new Vector3(0.3f, 0.04f, 0.26f), trimM);
        }

        // ---------- animation ----------
        void LateUpdate()
        {
            Game7Director d = Game7Director.I;
            if (d == null || spec == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;

            float T = d.T;
            float dT = float.IsNaN(lastT) ? -1f : T - lastT;
            lastT = T;
            bool snap = dT < 0f || dT > 0.3f;          // first frame, restart, or a jump in time

            BallController ball = d.Ball;
            Vector3 p = EvalPath(spec.path, T);
            // centred velocity window: no speed pops when crossing path keyframes
            Vector3 vel = (EvalPath(spec.path, T + 0.1f) - EvalPath(spec.path, T - 0.1f)) / 0.2f;
            vel.y = 0;
            float spd = vel.magnitude;

            // stride phase follows distance travelled, so feet don't slide
            float stride = Mathf.Max(1.2f, spec.height * 1.15f);   // meters per full stride (two steps)
            float runPhase = DistanceAt(T) / stride * Mathf.PI * 2f + spec.number;
            float bend = LegBendAt(T);

            float jumpBase = JumpAt(T), jump = jumpBase, arms = 0, crouch = 0, celeb = 0, headDown = 0;
            foreach (PoseSpec ps in spec.poses)
            {
                float w = Ramp(ps, T);
                switch (ps.kind)
                {
                    case PoseKind.ArmsUp: arms = Mathf.Max(arms, w); break;
                    case PoseKind.Crouch: crouch = Mathf.Max(crouch, w); break;
                    case PoseKind.Celebrate: celeb = Mathf.Max(celeb, w); break;
                    case PoseKind.HeadDown: headDown = Mathf.Max(headDown, w); break;
                }
            }
            float hop = 0f;
            if (celeb > 0f) hop = celeb * Mathf.Abs(Mathf.Sin(T * 6.5f + spec.number)) * 0.28f;
            jump += hop;

            transform.localPosition = p + Vector3.up * jump;

            // facing
            Vector3 dir;
            bool holder = ball != null && ball.HolderIs(this, T);
            Vector3 hoop = ArenaBuilder.ShotHoop;
            if (holder && T < ball.GatherTime && spd > 0.4f) dir = vel;
            else if (holder) dir = hoop - p;
            else if (headDown > 0.3f && spd > 0.5f) dir = vel;
            else if (ball != null) dir = ball.LocalPos - p;
            else dir = hoop - p;
            dir.y = 0;
            // ignore targets right on top of us (e.g. the ball in our own hands): that's where facing jitters
            if (dir.sqrMagnitude > 0.04f || (!hasFacing && dir.sqrMagnitude > 1e-4f))
            {
                Quaternion target = Quaternion.LookRotation(dir);
                if (snap || !hasFacing) transform.localRotation = target;
                else if (dT > 0f) transform.localRotation = Quaternion.Slerp(transform.localRotation, target, 1f - Mathf.Exp(-turnRate * dT));
                hasFacing = true;
            }

            float runAmt = Mathf.Clamp01(spd / 3.5f);
            if (rig != null)
            {
                AthleteRig.Pose pose = new AthleteRig.Pose
                {
                    runPhase = runPhase,
                    bend = bend,
                    runAmount = runAmt * (1f - crouch),
                    crouch = crouch,
                    armsUp = arms,
                    celebrate = celeb,
                    headDown = headDown,
                    airborne = Mathf.Clamp01(jumpBase * 4f + hop * 2f),
                    wave = Mathf.Sin(T * 10f) * 20f
                };
                rig.Apply(pose);
            }
            else
            {
                float swing = Mathf.Sin(runPhase) * runAmt * 38f * (1f - crouch);
                legL.localRotation = Quaternion.Euler(swing, 0, 0);
                legR.localRotation = Quaternion.Euler(-swing, 0, 0);
                float bob = runAmt * (1f - crouch) * 0.04f * hipH * (0.5f + 0.5f * Mathf.Cos(2f * runPhase));
                float drop = crouch * 0.42f * hipH + bend * 0.2f * hipH + bob;
                hips.localPosition = new Vector3(0, hipH - drop, 0);
                float legScale = (hipH - drop) / hipH;
                legL.localScale = legR.localScale = new Vector3(1, legScale, 1);
                torso.localRotation = Quaternion.Euler(crouch * 30f + headDown * 12f + bend * 12f + runAmt * 6f, 0, 0);
                head.localRotation = Quaternion.Euler(headDown * 25f - crouch * 20f - bend * 10f - runAmt * 5f, 0, 0);
                float armsW = Mathf.Max(arms, celeb);
                float armSwing = -swing * 0.8f;
                float wave = celeb > 0f ? Mathf.Sin(T * 10f) * 15f * celeb : 0f;
                armL.localRotation = Quaternion.Euler(Mathf.Lerp(armSwing - crouch * 55f, -165f + wave, armsW), 0, -8f - armsW * 10f);
                armR.localRotation = Quaternion.Euler(Mathf.Lerp(-armSwing - crouch * 55f, -165f - wave, armsW), 0, 8f + armsW * 10f);
            }

            bool show = d.Paused && !d.Waiting;
            if (labelT.gameObject.activeSelf != show) labelT.gameObject.SetActive(show);
            if (show && cam != null) labelT.rotation = Quaternion.LookRotation(labelT.position - cam.position);
        }
    }
}
