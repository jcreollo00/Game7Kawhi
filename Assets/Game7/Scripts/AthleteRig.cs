using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// A skeleton we can pose with simple "point this limb this way" commands. It works the same
    /// for the built-in procedural athlete and for any Humanoid model (Mixamo etc.):
    /// every bone remembers its rest rotation, and we rotate it from its rest direction to the
    /// direction we want (in character space: +Z forward, +X right, +Y up).
    /// </summary>
    public class AthleteRig
    {
        public Transform root;                 // character root: feet at y=0, faces +Z
        public Transform hips, spine, chest, head;
        public Transform upperArmL, lowerArmL, upperArmR, lowerArmR;
        public Transform upperLegL, lowerLegL, footL, upperLegR, lowerLegR, footR;
        public Transform handL, handR;         // remembered so the ball can sit in the hands
        public float legLength;                // hip joint to ankle, in root units

        readonly Dictionary<Transform, Quaternion> restRot = new Dictionary<Transform, Quaternion>();
        readonly Dictionary<Transform, Vector3> restDir = new Dictionary<Transform, Vector3>();
        Vector3 hipsRest;

        Quaternion ToRoot(Quaternion world) { return Quaternion.Inverse(root.rotation) * world; }
        Vector3 DirToRoot(Vector3 world) { return Quaternion.Inverse(root.rotation) * world; }

        void Remember(Transform bone, Transform child)
        {
            if (bone == null) return;
            restRot[bone] = ToRoot(bone.rotation);
            if (child != null)
            {
                Vector3 d = child.position - bone.position;
                if (d.sqrMagnitude > 1e-8f) restDir[bone] = DirToRoot(d.normalized);
            }
        }

        /// <summary>Call once while the skeleton is in its rest pose (T-pose / A-pose / hanging).</summary>
        public void CaptureRest(Transform handL, Transform handR, Transform toeL, Transform toeR)
        {
            this.handL = handL; this.handR = handR;
            hipsRest = root.InverseTransformPoint(hips.position);
            Remember(hips, null);
            Remember(spine, chest);
            Remember(chest, head);
            Remember(head, null);
            Remember(upperArmL, lowerArmL); Remember(lowerArmL, handL);
            Remember(upperArmR, lowerArmR); Remember(lowerArmR, handR);
            Remember(upperLegL, lowerLegL); Remember(lowerLegL, footL); Remember(footL, toeL);
            Remember(upperLegR, lowerLegR); Remember(lowerLegR, footR); Remember(footR, toeR);
            if (lowerLegL != null && footL != null)
                legLength = root.InverseTransformVector(upperLegL.position - lowerLegL.position).magnitude +
                            root.InverseTransformVector(lowerLegL.position - footL.position).magnitude;
        }

        public void Aim(Transform bone, Vector3 dirRoot)
        {
            if (bone == null || !restDir.ContainsKey(bone)) return;
            Quaternion q = Quaternion.FromToRotation(restDir[bone], dirRoot.normalized) * restRot[bone];
            bone.rotation = root.rotation * q;
        }

        public void Bend(Transform bone, float pitchDeg)
        {
            if (bone == null || !restRot.ContainsKey(bone)) return;
            bone.rotation = root.rotation * (Quaternion.AngleAxis(pitchDeg, Vector3.right) * restRot[bone]);
        }

        public void Restore(Transform bone)
        {
            if (bone == null || !restRot.ContainsKey(bone)) return;
            bone.rotation = root.rotation * restRot[bone];
        }

        public void SetHipDrop(float drop, float forward)
        {
            hips.position = root.TransformPoint(hipsRest + new Vector3(0f, -drop, forward));
        }

        // ------------------------------------------------------------------
        public struct Pose
        {
            public float runPhase, runAmount;      // stride phase (radians) and 0..1 running intensity
            public float walk;                     // 0..1 walking intensity (shorter, softer stride)
            public float crouch, armsUp, celebrate, headDown, airborne;
            public float wave;                     // celebration arm wave
            public float squat;                    // deep squat, hands on knees, eyes up on the rim
            public float roar;                     // chest out, elbows flexed, head back
            public float hug;                      // arms wrapped forward around a teammate
            public float handsOnHead, coverFace, handsOnHips;
            public float slump;                    // dejected shoulders (on top of headDown)
            public float bend;                     // knee bend only (jump load / landing), arms untouched
            public float shoot;                    // 0..1 jump-shot arms
            public float shootPhase;               // 0 gather, 1 set point, 2 release / follow-through
            public float fade;                     // 0..1 fadeaway lean
        }

        static Vector3 Pitch(Vector3 v, float deg) { return Quaternion.AngleAxis(deg, Vector3.right) * v; }
        static Vector3 N(float x, float y, float z) { return new Vector3(x, y, z).normalized; }

        /// <summary>Applies the full-body pose. Shared by every body type.</summary>
        public void Apply(Pose p)
        {
            float L = Mathf.Max(1e-4f, legLength);   // some rigs (Doom) are in centimetre-scale units
            float s = p.runAmount, w = p.walk;

            // hips height: crouch / squat drop them; bent legs keep the feet under the body
            // running bob: hips lowest when a foot passes under the body (twice per stride)
            float bob = s * 0.04f * L * (0.5f + 0.5f * Mathf.Cos(2f * p.runPhase));
            float drop = p.crouch * 0.33f * L + p.squat * 0.52f * L + bob + w * 0.012f * L
                       + p.roar * 0.07f * L + p.hug * 0.04f * L + p.bend * 0.18f * L;
            drop = Mathf.Min(drop, 0.6f * L);
            float a = Mathf.Acos(Mathf.Clamp((L - drop) / L, -1f, 1f)) * Mathf.Rad2Deg;
            SetHipDrop(drop, -p.squat * 0.1f * L);

            // torso
            float lean = p.crouch * 28f + p.squat * 38f + p.headDown * 10f + p.slump * 14f + s * 8f + w * 2f
                       - p.armsUp * 4f - p.roar * 10f + p.hug * 14f + p.coverFace * 12f + p.bend * 12f
                       - p.fade * 16f;   // fadeaway: lean back away from the defender
            if (spine != null && chest != null) { Bend(spine, lean * 0.55f); Bend(chest, lean); }
            else if (spine != null) Bend(spine, lean);
            float headPitch = lean + p.headDown * 28f + p.slump * 8f - p.crouch * 30f - p.squat * 58f - p.roar * 30f - p.bend * 12f
                            + p.fade * 12f - p.shoot * 10f;   // eyes stay on the rim while leaning back
            if (head != null) Bend(head, headPitch);

            // legs: running stride, walking stride, crouches
            for (int side = -1; side <= 1; side += 2)
            {
                Transform up = side < 0 ? upperLegL : upperLegR;
                Transform lo = side < 0 ? lowerLegL : lowerLegR;
                Transform ft = side < 0 ? footL : footR;
                float ph = p.runPhase + (side < 0 ? 0f : Mathf.PI);
                float lift = Mathf.Max(0f, Mathf.Sin(ph + 1.3f));
                float swing = Mathf.Sin(ph) * (38f * s + 22f * w);
                float knee = (15f + 55f * lift) * s + (3f + 32f * lift) * w;
                float thigh = a + swing + p.airborne * 14f + p.fade * 14f;   // fadeaway: legs kick out in front
                float shin = thigh - (2f * a) - knee - p.airborne * 30f;
                float spread = 0.04f + p.squat * 0.22f + p.roar * 0.12f;   // knees out in a squat / wide roar stance
                Aim(up, new Vector3(side * spread, -Mathf.Cos(thigh * Mathf.Deg2Rad), Mathf.Sin(thigh * Mathf.Deg2Rad)));
                Aim(lo, new Vector3(side * spread * 0.3f, -Mathf.Cos(shin * Mathf.Deg2Rad), Mathf.Sin(shin * Mathf.Deg2Rad)));
                Restore(ft);
            }

            // arms, layered: hang/run/walk -> crouch -> squat -> contest -> celebrate -> roar -> hug
            //                -> hands on hips -> hands on head -> hands over face
            for (int side = -1; side <= 1; side += 2)
            {
                Transform up = side < 0 ? upperArmL : upperArmR;
                Transform lo = side < 0 ? lowerArmL : lowerArmR;
                float ph = p.runPhase + (side < 0 ? Mathf.PI : 0f);
                float swing = Mathf.Sin(ph) * (32f * s + 13f * w);

                Vector3 u = Pitch(N(side * (0.2f - p.slump * 0.1f), -1f, p.slump * 0.15f), -swing);
                Vector3 f = Pitch(u, -(15f + 70f * s + 8f * w));

                u = Vector3.Slerp(u, N(side * 0.25f, -0.55f, 0.8f), p.crouch);
                f = Vector3.Slerp(f, N(side * 0.05f, -0.9f, 0.45f), p.crouch);

                u = Vector3.Slerp(u, N(side * 0.22f, -0.62f, 0.75f), p.squat);      // forearms resting on the knees
                f = Vector3.Slerp(f, N(side * 0.02f, -0.55f, 0.83f), p.squat);

                u = Vector3.Slerp(u, N(side * 0.18f, 0.95f, 0.28f), p.armsUp);
                f = Vector3.Slerp(f, N(side * 0.04f, 1f, 0.18f), p.armsUp);

                u = Vector3.Slerp(u, N(side * 0.65f, 0.75f, 0.1f), p.celebrate);
                f = Vector3.Slerp(f, Pitch(N(side * 0.3f, 0.95f, 0f), p.wave * side), p.celebrate);

                u = Vector3.Slerp(u, N(side * 0.85f, -0.42f, 0.3f), p.roar);         // elbows out and down, fists clenched up
                f = Vector3.Slerp(f, N(side * 0.12f, 0.62f, 0.78f), p.roar);

                u = Vector3.Slerp(u, N(side * 0.38f, 0.1f, 0.92f), p.hug);
                f = Vector3.Slerp(f, N(-side * 0.72f, 0.12f, 0.68f), p.hug);

                u = Vector3.Slerp(u, N(side * 0.62f, -0.78f, -0.06f), p.handsOnHips);
                f = Vector3.Slerp(f, N(-side * 0.6f, -0.72f, 0.22f), p.handsOnHips);

                u = Vector3.Slerp(u, N(side * 0.85f, 0.5f, 0.18f), p.handsOnHead);
                f = Vector3.Slerp(f, N(-side * 0.9f, 0.38f, 0.08f), p.handsOnHead);

                u = Vector3.Slerp(u, N(side * 0.22f, -0.55f, 0.8f), p.coverFace);
                f = Vector3.Slerp(f, N(-side * 0.25f, 0.92f, 0.28f), p.coverFace);

                // jump shot: gather -> set point -> release, layered over everything else
                if (p.shoot > 0.001f)
                {
                    ShotArm(side, p.shootPhase, out Vector3 su, out Vector3 sf);
                    u = Vector3.Slerp(u, su, p.shoot);
                    f = Vector3.Slerp(f, sf, p.shoot);
                }

                Aim(up, u);
                Aim(lo, f);
            }
        }

        // Jump shot arm keyframes in character space (+Z forward, +X right, +Y up). Right hand shoots, left hand guides.
        //   phase 0 = gather (ball at the chest), 1 = set point (ball above the forehead), 2 = release + follow-through
        static void ShotArm(int side, float phase, out Vector3 u, out Vector3 f)
        {
            Vector3 u0, f0, u1, f1, u2, f2;
            if (side > 0)
            {
                u0 = N(0.25f, -0.75f, 0.45f);  f0 = N(-0.45f, 0.35f, 0.8f);    // under the ball at the chest
                u1 = N(0.12f, 0.45f, 0.88f);   f1 = N(-0.22f, 0.93f, -0.2f);   // elbow under the ball, ball above the forehead
                u2 = N(0.02f, 0.95f, 0.3f);    f2 = N(-0.08f, 0.85f, 0.5f);    // arm extended high toward the rim, wrist snapped
            }
            else
            {
                u0 = N(-0.25f, -0.75f, 0.45f); f0 = N(0.45f, 0.35f, 0.8f);     // other side of the ball
                u1 = N(-0.5f, 0.3f, 0.8f);     f1 = N(0.8f, 0.55f, 0.15f);     // guide hand on the side of the ball
                u2 = N(-0.55f, 0.6f, 0.55f);   f2 = N(-0.15f, 0.95f, 0.2f);    // guide hand comes off and stays up
            }
            if (phase <= 1f) { u = Vector3.Slerp(u0, u1, phase); f = Vector3.Slerp(f0, f1, phase); }
            else { float k = Mathf.Clamp01(phase - 1f); u = Vector3.Slerp(u1, u2, k); f = Vector3.Slerp(f1, f2, k); }
        }

        // ------------------------------------------------------------------
        /// <summary>Builds a rig from a Humanoid model (e.g. a Mixamo FBX imported with Rig = Humanoid).</summary>
        public static AthleteRig FromHumanoid(Transform root, Animator anim)
        {
            if (anim == null || !anim.isHuman) return null;
            AthleteRig r = new AthleteRig
            {
                root = root,
                hips = anim.GetBoneTransform(HumanBodyBones.Hips),
                spine = anim.GetBoneTransform(HumanBodyBones.Spine),
                chest = anim.GetBoneTransform(HumanBodyBones.Chest),
                head = anim.GetBoneTransform(HumanBodyBones.Head),
                upperArmL = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm),
                lowerArmL = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm),
                upperArmR = anim.GetBoneTransform(HumanBodyBones.RightUpperArm),
                lowerArmR = anim.GetBoneTransform(HumanBodyBones.RightLowerArm),
                upperLegL = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg),
                lowerLegL = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg),
                footL = anim.GetBoneTransform(HumanBodyBones.LeftFoot),
                upperLegR = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg),
                lowerLegR = anim.GetBoneTransform(HumanBodyBones.RightLowerLeg),
                footR = anim.GetBoneTransform(HumanBodyBones.RightFoot),
            };
            if (r.hips == null || r.upperLegL == null || r.upperArmL == null) return null;
            r.CaptureRest(anim.GetBoneTransform(HumanBodyBones.LeftHand), anim.GetBoneTransform(HumanBodyBones.RightHand),
                          anim.GetBoneTransform(HumanBodyBones.LeftToes), anim.GetBoneTransform(HumanBodyBones.RightToes));
            return r;
        }
    }
}
