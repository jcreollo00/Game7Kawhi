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
            public float runPhase, runAmount;      // stride phase (radians) and 0..1 intensity
            public float crouch, armsUp, celebrate, headDown, airborne;
            public float wave;                     // celebration arm wave
            public float bend;                     // knee bend only (jump load / landing), arms untouched
        }

        static Vector3 Pitch(Vector3 v, float deg) { return Quaternion.AngleAxis(deg, Vector3.right) * v; }

        /// <summary>Applies the full-body pose. Shared by every body type.</summary>
        public void Apply(Pose p)
        {
            float L = Mathf.Max(0.1f, legLength);
            float s = p.runAmount;

            // hips height: crouch drops them; bent legs keep the feet under the body
            // running bob: hips lowest when a foot passes under the body (twice per stride)
            float bob = s * 0.04f * L * (0.5f + 0.5f * Mathf.Cos(2f * p.runPhase));
            float drop = p.crouch * 0.33f * L + bob + p.bend * 0.18f * L;
            float a = Mathf.Acos(Mathf.Clamp((L - drop) / L, -1f, 1f)) * Mathf.Rad2Deg;
            SetHipDrop(drop, 0f);

            // torso
            float lean = p.crouch * 28f + p.headDown * 10f + s * 8f - p.armsUp * 4f + p.bend * 12f;
            if (spine != null && chest != null) { Bend(spine, lean * 0.55f); Bend(chest, lean); }
            else if (spine != null) Bend(spine, lean);
            if (head != null) Bend(head, lean + p.headDown * 28f - p.crouch * 30f - p.bend * 12f);

            // legs
            for (int side = -1; side <= 1; side += 2)
            {
                Transform up = side < 0 ? upperLegL : upperLegR;
                Transform lo = side < 0 ? lowerLegL : lowerLegR;
                Transform ft = side < 0 ? footL : footR;
                float ph = p.runPhase + (side < 0 ? 0f : Mathf.PI);
                float swing = Mathf.Sin(ph) * 38f * s;
                float knee = (15f + 55f * Mathf.Max(0f, Mathf.Sin(ph + 1.3f))) * s;
                float thigh = a + swing + p.airborne * 14f;
                float shin = thigh - (2f * a) - knee - p.airborne * 30f;
                Aim(up, new Vector3(side * 0.04f, -Mathf.Cos(thigh * Mathf.Deg2Rad), Mathf.Sin(thigh * Mathf.Deg2Rad)));
                Aim(lo, new Vector3(0f, -Mathf.Cos(shin * Mathf.Deg2Rad), Mathf.Sin(shin * Mathf.Deg2Rad)));
                Restore(ft);
            }

            // arms: hang/run -> crouch (hands on knees) -> shoot/contest -> celebrate
            for (int side = -1; side <= 1; side += 2)
            {
                Transform up = side < 0 ? upperArmL : upperArmR;
                Transform lo = side < 0 ? lowerArmL : lowerArmR;
                float ph = p.runPhase + (side < 0 ? Mathf.PI : 0f);
                float swing = Mathf.Sin(ph) * 32f * s;

                Vector3 u = Pitch(new Vector3(side * 0.2f, -1f, 0f).normalized, -swing);
                Vector3 f = Pitch(u, -(15f + 70f * s));

                Vector3 uC = new Vector3(side * 0.25f, -0.55f, 0.8f).normalized;
                Vector3 fC = new Vector3(side * 0.05f, -0.9f, 0.45f).normalized;
                u = Vector3.Slerp(u, uC, p.crouch); f = Vector3.Slerp(f, fC, p.crouch);

                Vector3 uU = new Vector3(side * 0.18f, 0.95f, 0.28f).normalized;
                Vector3 fU = new Vector3(side * 0.04f, 1f, 0.18f).normalized;
                u = Vector3.Slerp(u, uU, p.armsUp); f = Vector3.Slerp(f, fU, p.armsUp);

                Vector3 uW = new Vector3(side * 0.65f, 0.75f, 0.1f).normalized;
                Vector3 fW = Pitch(new Vector3(side * 0.3f, 0.95f, 0f).normalized, p.wave * side);
                u = Vector3.Slerp(u, uW, p.celebrate); f = Vector3.Slerp(f, fW, p.celebrate);

                Aim(up, u);
                Aim(lo, f);
            }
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
