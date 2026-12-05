using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace Game7
{
    public enum Team { Toronto, Philadelphia }
    // new kinds are appended so poses already saved in the scene keep their meaning
    public enum PoseKind { Jump, ArmsUp, Crouch, Celebrate, HeadDown, Squat, Roar, Mob, HandsOnHead, CoverFace, HandsOnHips }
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

        // humanoid models: optional motion-capture layer (celebrations, sad walk) blended over the procedural pose
        Animator anim;
        Transform[] humanBones;
        Quaternion[] humanRest, clipRot, procRot;
        bool[] isLegBone;
        Vector3 hipsRestLocal, clipHips;
        PlayableGraph graph;
        AnimationClipPlayable[] clipPlayables;
        AnimationClip[] clips;            // 0 = celebrate, 1 = sad walk
        AnimationMixerPlayable mixer;
        bool clipsReady;

        // stride phase follows distance travelled, so walking and running both look right at any speed
        float[] phaseTable;
        float phaseT0;
        const float PhaseDt = 0.02f;

        public void Init(PlayerSpec s)
        {
            spec = s;
            if (s.modelOverride != null) BuildHumanoid();
            if (rig == null && s.bodyStyle == BodyStyle.Detailed) BuildDetailed();
            if (rig == null) BuildSimple();
            BuildPhaseTable();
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

        float shotPhase;   // 0 gather, 1 set point, 2 release (see AthleteRig.ShotArm)

        /// <summary>Where the ball sits while the shooter holds it: between both hands at the gather,
        /// then on the shooting hand at the set point and release.</summary>
        public bool TryBallInHands(out Vector3 world)
        {
            world = Vector3.zero;
            if (rig == null || rig.handL == null || rig.handR == null) return false;
            float sc = transform.lossyScale.x;   // arena scale (tiny in tabletop mode)
            Vector3 up = transform.up, fw = transform.forward;
            Vector3 twoHands = (rig.handL.position + rig.handR.position) * 0.5f + fw * (0.12f * sc);
            Vector3 oneHand = rig.handR.position + up * (0.15f * sc) + fw * (0.03f * sc) - transform.right * (0.05f * sc);
            world = Vector3.Lerp(twoHands, oneHand, Mathf.Clamp01(shotPhase));
            return true;
        }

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
            // longer windows ease in/out more gently (a squat or a walk-off shouldn't snap)
            float fade = Mathf.Clamp((p.t1 - p.t0) * 0.2f, 0.12f, 0.35f);
            float u = Mathf.Clamp01(Mathf.Min((t - p.t0) / fade, (p.t1 - t) / fade));
            return u * u * (3f - 2f * u) * p.amount;
        }

        // ---------- smoothing helpers ----------
        float lastT = float.NaN;
        bool hasFacing;

        /// <summary>Smooth 0 -> 1 -> 0 bump over [a, b].</summary>
        static float Bump(float t, float a, float b)
        {
            if (t <= a || t >= b) return 0f;
            return 0.5f - 0.5f * Mathf.Cos((t - a) / (b - a) * Mathf.PI * 2f);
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
            // head bone sits ~90% of standing height (works for models exported in cm or m)
            if (headY > 1e-5f) model.transform.localScale *= (spec.height * 0.9f) / headY;
            foreach (SkinnedMeshRenderer smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                // re-fit the culling box to the scaled body so players don't pop out at screen edges
                smr.updateWhenOffscreen = false;
                Transform rootBone = smr.rootBone != null ? smr.rootBone : smr.transform;
                Vector3 c = rootBone.InverseTransformPoint(transform.position + Vector3.up * spec.height * 0.5f);
                Vector3 sz = rootBone.InverseTransformVector(new Vector3(1.6f, spec.height * 1.4f, 1.6f));
                smr.localBounds = new Bounds(c, new Vector3(Mathf.Abs(sz.x), Mathf.Abs(sz.y), Mathf.Abs(sz.z)));
            }
            AthleteRig r = AthleteRig.FromHumanoid(model.transform, anim);
            if (r == null) { Destroy(model); return; }
            anim.enabled = false;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            foreach (Collider c in model.GetComponentsInChildren<Collider>()) Destroy(c);
            rig = r;
            this.anim = anim;

            // remember the rest pose of every humanoid bone (fingers, neck, shoulders...) for the clip layer
            List<Transform> bones = new List<Transform>();
            List<bool> legs = new List<bool>();
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                HumanBodyBones hb = (HumanBodyBones)b;
                Transform t = anim.GetBoneTransform(hb);
                if (t == null || bones.Contains(t)) continue;
                bones.Add(t);
                legs.Add(hb == HumanBodyBones.Hips || hb.ToString().Contains("Leg") || hb.ToString().Contains("Foot") || hb.ToString().Contains("Toes"));
            }
            humanBones = bones.ToArray();
            isLegBone = legs.ToArray();
            humanRest = new Quaternion[humanBones.Length];
            clipRot = new Quaternion[humanBones.Length];
            procRot = new Quaternion[humanBones.Length];
            for (int i = 0; i < humanBones.Length; i++) humanRest[i] = humanBones[i].localRotation;
            hipsRestLocal = r.hips.localPosition;
        }

        void OnDestroy()
        {
            if (graph.IsValid()) graph.Destroy();
        }

        // ---------- clip layer ----------
        void SetupClips()
        {
            clipsReady = true;
            Game7Cast cast = Game7Cast.I;
            if (anim == null || cast == null) return;
            AnimationClip celebrate = null, sad = null;
            if (spec.team == Team.Toronto)
                celebrate = spec.isShooter ? cast.shooterCelebrateClip : (spec.number % 2 == 0 ? cast.teamCelebrateClipA : cast.teamCelebrateClipB);
            else sad = cast.sadWalkClip;
            if (celebrate == null && sad == null) return;

            clips = new[] { celebrate, sad };
            graph = PlayableGraph.Create(spec.displayName + " clips");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "pose", anim);
            mixer = AnimationMixerPlayable.Create(graph, clips.Length);
            output.SetSourcePlayable(mixer);
            clipPlayables = new AnimationClipPlayable[clips.Length];
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null) continue;
                clipPlayables[i] = AnimationClipPlayable.Create(graph, clips[i]);
                clipPlayables[i].SetApplyFootIK(true);
                graph.Connect(clipPlayables[i], 0, mixer, i);
            }
        }

        /// <summary>Samples clip `which` at `time` into clipRot/clipHips. Returns false if there is no such clip.</summary>
        bool SampleClip(int which, float time)
        {
            if (clips == null || clips[which] == null) return false;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null) mixer.SetInputWeight(i, i == which ? 1f : 0f);
            float len = Mathf.Max(0.05f, clips[which].length);
            clipPlayables[which].SetTime(Mathf.Repeat(time, len));
            if (!anim.enabled) anim.enabled = true;
            graph.Evaluate(0f);
            for (int i = 0; i < humanBones.Length; i++) clipRot[i] = humanBones[i].localRotation;
            clipHips = rig.hips.localPosition;
            return true;
        }

        void BuildPhaseTable()
        {
            float tMin = Mathf.Min(-4f, spec.path.Count > 0 ? spec.path[0].x - 1f : -4f);
            float tMax = Mathf.Max(30f, spec.path.Count > 0 ? spec.path[spec.path.Count - 1].x + 2f : 30f);
            int n = Mathf.CeilToInt((tMax - tMin) / PhaseDt) + 1;
            phaseTable = new float[n];
            phaseT0 = tMin;
            Vector3 prev = EvalPath(spec.path, tMin);
            float ph = 0f;
            for (int i = 1; i < n; i++)
            {
                Vector3 p = EvalPath(spec.path, tMin + i * PhaseDt);
                float d = Vector3.Distance(p, prev);
                float v = d / PhaseDt;
                // radians per metre: ~1.4 m strides when walking, ~2.7 m when sprinting
                ph += d * Mathf.Lerp(4.5f, 2.3f, Mathf.Clamp01((v - 1.5f) / 3f));
                phaseTable[i] = ph;
                prev = p;
            }
        }

        float PhaseAt(float t)
        {
            float x = (t - phaseT0) / PhaseDt;
            int i = Mathf.Clamp(Mathf.FloorToInt(x), 0, phaseTable.Length - 2);
            return Mathf.Lerp(phaseTable[i], phaseTable[i + 1], Mathf.Clamp01(x - i));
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

            float phase = PhaseAt(T) + spec.number;     // stride phase (follows distance travelled)
            float bend = LegBendAt(T);                 // knee bend around jumps

            float jumpBase = JumpAt(T), jump = jumpBase, arms = 0, crouch = 0, celeb = 0, headDown = 0;
            float squat = 0, roar = 0, mob = 0, onHead = 0, face = 0, onHips = 0;
            float celebStart = 0f;
            foreach (PoseSpec ps in spec.poses)
            {
                float w = Ramp(ps, T);
                switch (ps.kind)
                {
                    case PoseKind.ArmsUp: arms = Mathf.Max(arms, w); break;
                    case PoseKind.Crouch: crouch = Mathf.Max(crouch, w); break;
                    case PoseKind.Celebrate: if (w > celeb) celebStart = ps.t0; celeb = Mathf.Max(celeb, w); break;
                    case PoseKind.HeadDown: headDown = Mathf.Max(headDown, w); break;
                    case PoseKind.Squat: squat = Mathf.Max(squat, w); break;
                    case PoseKind.Roar: roar = Mathf.Max(roar, w); break;
                    case PoseKind.Mob: mob = Mathf.Max(mob, w); break;
                    case PoseKind.HandsOnHead: onHead = Mathf.Max(onHead, w); break;
                    case PoseKind.CoverFace: face = Mathf.Max(face, w); break;
                    case PoseKind.HandsOnHips: onHips = Mathf.Max(onHips, w); break;
                }
            }

            float runAmt = Mathf.Clamp01((spd - 1.8f) / 2.5f);
            float walkAmt = Mathf.Clamp01(spd / 0.9f) * (1f - runAmt);
            float still = 1f - Mathf.Max(crouch, squat);
            runAmt *= still; walkAmt *= still;

            if (!clipsReady) SetupClips();
            bool celebClip = clips != null && clips[0] != null && celeb > 0.001f;
            bool sadClip = clips != null && clips.Length > 1 && clips[1] != null && headDown > 0.001f && walkAmt > 0.05f;

            // bouncing: celebrations hop on their own; the mob jumps up and down together
            float hop = 0f;
            if (celeb > 0f) hop = celeb * Mathf.Abs(Mathf.Sin(T * 6.5f + spec.number)) * 0.28f * (celebClip ? 0.25f : 1f);
            if (mob > 0f) hop = Mathf.Max(hop, mob * Mathf.Abs(Mathf.Sin(T * 7.5f + spec.number * 0.7f)) * 0.22f);
            jump += hop;

            transform.localPosition = p + Vector3.up * jump;

            // facing
            Vector3 dir;
            bool holder = ball != null && ball.HolderIs(this, T);
            Vector3 hoop = ArenaBuilder.ShotHoop;
            PlayerFigure star = Game7Cast.I != null ? Game7Cast.I.shooter : null;
            bool afterMake = ball != null && T > ball.tMake + 0.2f;
            if (holder && T < ball.GatherTime && spd > 0.4f) dir = vel;
            else if (holder) dir = hoop - p;
            else if (mob > 0.2f && star != null && star != this) dir = star.transform.localPosition - p;
            else if (roar > 0.2f) dir = new Vector3(4f, 0f, 0f) - p;                       // roars back toward the court
            else if (spd > 0.5f && (headDown > 0.3f || afterMake)) dir = vel;
            else if (afterMake && spec.team == Team.Toronto && star != null && star != this) dir = star.transform.localPosition - p;
            else if (ball != null) dir = ball.LocalPos - p;
            else dir = hoop - p;
            dir.y = 0;
            // ignore targets right on top of us (e.g. the ball in our own hands): that's where facing jitters
            if (dir.sqrMagnitude > 0.04f || (!hasFacing && dir.sqrMagnitude > 1e-4f))
            {
                Quaternion want = Quaternion.LookRotation(dir);
                // turn smoothly instead of snapping (fast while the play is live, slower when walking around after).
                // Driven by the Director's time, so slow motion, freeze and restart stay exact.
                float rate = afterMake ? 6f : 18f;
                if (snap || !hasFacing) transform.localRotation = want;
                else if (dT > 0f) transform.localRotation = Quaternion.Slerp(transform.localRotation, want, 1f - Mathf.Exp(-rate * dT));
                hasFacing = true;
            }

            // jump shot (shooter only): gather at the chest, set point, release at the top of the jump, fadeaway lean
            float shootW = 0f, fadeW = 0f;
            shotPhase = 0f;
            if (spec.isShooter && ball != null)
            {
                float tg = ball.GatherTime, tr = d.tRelease;
                shootW = Mathf.Clamp01((T - (tg - 0.2f)) / 0.2f) * (1f - Mathf.Clamp01((T - (tr + 0.55f)) / 0.4f));
                shotPhase = T < tr - 0.18f
                    ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(tg, tr - 0.18f, T))
                    : 1f + Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(tr - 0.18f, tr + 0.06f, T));
                fadeW = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(tr - 0.35f, tr, T))
                      * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(tr + 0.25f, tr + 0.6f, T)));
            }

            if (rig != null)
            {
                AthleteRig.Pose pose = new AthleteRig.Pose
                {
                    runPhase = phase,
                    runAmount = runAmt,
                    walk = walkAmt,
                    bend = bend,
                    crouch = crouch,
                    armsUp = arms,
                    celebrate = celeb * (1f - mob),
                    headDown = headDown,
                    slump = headDown * 0.9f,
                    airborne = Mathf.Clamp01(jumpBase * 4f + hop * 2f),
                    wave = Mathf.Sin(T * 10f) * 20f,
                    squat = squat,
                    roar = roar,
                    hug = mob,
                    handsOnHead = onHead,
                    coverFace = face,
                    handsOnHips = onHips,
                    shoot = shootW,
                    shootPhase = shotPhase,
                    fade = fadeW,
                };

                // motion-capture layer (humanoid models only): sample the clip, then blend it over the procedural pose
                float clipW = 0f;
                if (celebClip && SampleClip(0, T - celebStart + spec.number * 0.37f)) clipW = celeb * (1f - mob) * (1f - roar);
                else if (sadClip && SampleClip(1, phase / (2f * Mathf.PI) * clips[1].length)) clipW = headDown * walkAmt * (1f - face) * (1f - onHead);
                else if (anim != null && anim.enabled) anim.enabled = false;

                if (humanBones != null)
                    for (int i = 0; i < humanBones.Length; i++) humanBones[i].localRotation = humanRest[i];
                rig.Apply(pose);
                if (clipW > 0.001f && humanBones != null)
                {
                    for (int i = 0; i < humanBones.Length; i++) procRot[i] = humanBones[i].localRotation;
                    // while walking, the legs keep the procedural stride so the feet don't slide
                    float legW = clipW * (1f - Mathf.Max(walkAmt, runAmt));
                    if (sadClip && !celebClip) legW = clipW;      // the sad-walk clip is the stride itself
                    for (int i = 0; i < humanBones.Length; i++)
                        humanBones[i].localRotation = Quaternion.Slerp(procRot[i], clipRot[i], isLegBone[i] ? legW : clipW);
                    rig.hips.localPosition = Vector3.Lerp(rig.hips.localPosition, clipHips, legW);
                }
            }
            else
            {
                crouch = Mathf.Max(crouch, squat);
                arms = Mathf.Max(arms, Mathf.Max(onHead, roar * 0.5f));
                float swing = Mathf.Sin(phase) * Mathf.Max(runAmt, walkAmt * 0.6f) * 38f * (1f - crouch);
                legL.localRotation = Quaternion.Euler(swing, 0, 0);
                legR.localRotation = Quaternion.Euler(-swing, 0, 0);
                float bob = runAmt * (1f - crouch) * 0.04f * hipH * (0.5f + 0.5f * Mathf.Cos(2f * phase));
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
