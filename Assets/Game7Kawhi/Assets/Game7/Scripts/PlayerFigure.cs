using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    public enum Team { Toronto, Philadelphia }
    public enum PoseKind { Jump, ArmsUp, Crouch, Celebrate, HeadDown }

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
        public int number;
        public Team team;
        public float height = 2f;
        public Color skin = new Color(0.45f, 0.3f, 0.2f);
        [Tooltip("Keyframes: x = time (s after inbound), y = court X, z = court Z")]
        public List<Vector3> path = new List<Vector3>();
        public List<PoseSpec> poses = new List<PoseSpec>();
        public bool isShooter;
        public bool isInbounder;
    }

    /// <summary>
    /// A simple primitive-built basketball player animated procedurally from a keyframed path + poses.
    /// Everything is evaluated from the Director's time, so bullet time / slow motion just work.
    /// Swap in a Mixamo model later by hiding "Body" and driving an Animator from the same path.
    /// </summary>
    public class PlayerFigure : MonoBehaviour
    {
        public PlayerSpec spec;

        Transform body, hips, torso, head, legL, legR, armL, armR, labelT;
        float hipH;
        Transform cam;

        public void Init(PlayerSpec s)
        {
            spec = s;
            Build();
        }

        // ---------- pure evaluation (used by ball too) ----------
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
                // Catmull-Rom, but hold still when two keys share a position
                if ((p2 - p1).sqrMagnitude < 1e-6f) return p1;
                if ((p1 - p0).sqrMagnitude < 1e-6f) p0 = p1 - (p2 - p1);
                if ((p3 - p2).sqrMagnitude < 1e-6f) p3 = p2 + (p2 - p1);
                float u2 = u * u, u3 = u2 * u;
                return 0.5f * ((2f * p1) + (-p0 + p2) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (-p0 + 3f * p1 - 3f * p2 + p3) * u3);
            }
            return Flat(path[n - 1]);
        }

        static Vector3 Flat(Vector3 k) { return new Vector3(k.y, 0, k.z); }

        public float JumpAt(float t)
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

        public Vector3 EvalRoot(float t) { return EvalPath(spec.path, t) + Vector3.up * JumpAt(t); }

        static float Ramp(PoseSpec p, float t)
        {
            if (t < p.t0 || t > p.t1) return 0f;
            return Mathf.Clamp01(Mathf.Min((t - p.t0) / 0.12f, (p.t1 - t) / 0.12f)) * p.amount;
        }

        // ---------- building ----------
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
            Renderer r = g.GetComponent<Renderer>();
            r.sharedMaterial = m;
        }

        void Build()
        {
            float H = spec.height;
            hipH = 0.48f * H;
            float legLen = hipH;
            float armLen = 0.36f * H;
            float torsoLen = 0.33f * H;

            bool tor = spec.team == Team.Toronto;
            Color jersey = tor ? new Color(0.95f, 0.95f, 0.95f) : new Color(0.04f, 0.27f, 0.62f);
            Color trim = tor ? new Color(0.80f, 0.07f, 0.12f) : new Color(0.95f, 0.95f, 0.97f);
            Material jm = Game7Assets.Lit(jersey, 0.2f);
            Material sk = Game7Assets.Lit(spec.skin, 0.35f);
            Material shoe = Game7Assets.Lit(tor ? new Color(0.08f, 0.08f, 0.08f) : new Color(0.9f, 0.9f, 0.9f), 0.4f);
            Material trimM = Game7Assets.Lit(trim, 0.2f);

            body = Node("Body", transform, Vector3.zero);
            hips = Node("Hips", body, new Vector3(0, hipH, 0));

            legL = Node("Leg L", hips, new Vector3(-0.11f, 0, 0));
            legR = Node("Leg R", hips, new Vector3(0.11f, 0, 0));
            foreach (Transform leg in new[] { legL, legR })
            {
                Part(PrimitiveType.Capsule, leg, new Vector3(0, -legLen * 0.5f, 0), new Vector3(0.15f, legLen * 0.5f, 0.15f), sk);
                Part(PrimitiveType.Cube, leg, new Vector3(0, -legLen + 0.05f, 0.05f), new Vector3(0.13f, 0.1f, 0.3f), shoe);
            }
            Part(PrimitiveType.Cube, hips, new Vector3(0, -0.1f, 0), new Vector3(0.44f, 0.3f, 0.27f), jm);   // shorts
            Part(PrimitiveType.Cube, hips, new Vector3(0, -0.24f, 0), new Vector3(0.45f, 0.03f, 0.28f), trimM);

            torso = Node("Torso", hips, Vector3.zero);
            Part(PrimitiveType.Cube, torso, new Vector3(0, torsoLen * 0.5f + 0.02f, 0), new Vector3(0.46f, torsoLen, 0.25f), jm);
            Part(PrimitiveType.Cube, torso, new Vector3(0, torsoLen + 0.01f, 0), new Vector3(0.3f, 0.04f, 0.26f), trimM);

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
            Part(PrimitiveType.Capsule, head, new Vector3(0, -0.08f, 0), new Vector3(0.12f, 0.08f, 0.12f), sk); // neck

            labelT = Game7Assets.Text(transform, spec.displayName + "  #" + num, new Vector3(0, H + 0.35f, 0), 0.14f,
                new Color(1f, 0.92f, 0.5f)).transform;
            labelT.gameObject.SetActive(false);
        }

        // ---------- animation ----------
        void LateUpdate()
        {
            Game7Director d = Game7Director.I;
            if (d == null || spec == null) return;
            if (cam == null && Camera.main != null) cam = Camera.main.transform;

            float T = d.T;
            BallController ball = d.Ball;
            Vector3 p = EvalPath(spec.path, T);
            Vector3 vel = (EvalPath(spec.path, T + 0.06f) - p) / 0.06f;
            vel.y = 0;
            float spd = vel.magnitude;

            float jump = JumpAt(T), arms = 0, crouch = 0, celeb = 0, headDown = 0;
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
            if (celeb > 0f)
            {
                jump += celeb * Mathf.Abs(Mathf.Sin(T * 6.5f + spec.number)) * 0.28f;
                arms = Mathf.Max(arms, celeb);
            }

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
            if (dir.sqrMagnitude > 1e-4f) transform.localRotation = Quaternion.LookRotation(dir);

            // legs
            float swing = Mathf.Sin(T * 9f + spec.number) * Mathf.Clamp01(spd / 3.5f) * 38f * (1f - crouch);
            legL.localRotation = Quaternion.Euler(swing, 0, 0);
            legR.localRotation = Quaternion.Euler(-swing, 0, 0);

            // crouch: lower hips, shorten legs, lean forward
            float drop = crouch * 0.42f * hipH;
            hips.localPosition = new Vector3(0, hipH - drop, 0);
            float legScale = (hipH - drop) / hipH;
            legL.localScale = legR.localScale = new Vector3(1, legScale, 1);
            torso.localRotation = Quaternion.Euler(crouch * 30f + headDown * 12f, 0, 0);
            head.localRotation = Quaternion.Euler(headDown * 25f - crouch * 20f, 0, 0);

            // arms
            float armSwing = -swing * 0.8f;
            float wave = celeb > 0f ? Mathf.Sin(T * 10f) * 15f * celeb : 0f;
            float restL = armSwing - crouch * 55f;
            float restR = -armSwing - crouch * 55f;
            armL.localRotation = Quaternion.Euler(Mathf.Lerp(restL, -165f + wave, arms), 0, -8f - arms * 10f);
            armR.localRotation = Quaternion.Euler(Mathf.Lerp(restR, -165f - wave, arms), 0, 8f + arms * 10f);

            // name label in bullet time
            bool show = d.Paused && !d.Waiting;
            if (labelT.gameObject.activeSelf != show) labelT.gameObject.SetActive(show);
            if (show && cam != null) labelT.rotation = Quaternion.LookRotation(labelT.position - cam.position);
        }
    }
}
