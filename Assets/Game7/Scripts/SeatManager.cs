using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR;

namespace Game7
{
    /// <summary>
    /// Locomotion: jump between seats with a quick fade (comfortable in VR), plus a tabletop
    /// "mixed reality" mode that shrinks the whole arena onto a table in front of you.
    /// Works with the XR Origin from Unity's VR / Mixed Reality templates; falls back to its own
    /// stick movement if the rig has no move provider.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class SeatManager : MonoBehaviour
    {
        public Game7Seat[] seats;
        public int startSeat = 0;
        public Transform arenaRoot;
        public float fadeTime = 0.25f;

        [Header("Tabletop / mixed reality mode")]
        public float tabletopScale = 0.012f;
        public float tabletopDistance = 1.0f;
        public float tabletopBelowEyes = 0.6f;

        [Header("Fallback locomotion (used only if the rig has no move provider)")]
        public float moveSpeed = 2f;
        public float snapAngle = 30f;

        public static SeatManager I;
        public int Current { get; private set; } = -1;
        public bool Tabletop { get; private set; }

        Transform rig, cam;
        Material fadeMat;
        GameObject fadeQuad;
        float fadeAlpha;
        bool busy, fallbackMove, snapReady = true, started;
        ArenaBuilder arena;
        PlayerFigure eyeOwner;
        Transform eyeBone;
        bool followYawSet;
        float followYawOffset;
        int followSeat = -1;

        public string CurrentName
        {
            get
            {
                if (Tabletop) return "Tabletop view (mixed reality)";
                if (seats != null && Current >= 0 && Current < seats.Length && seats[Current] != null) return seats[Current].seatName;
                return "Free roam";
            }
        }

        public string CurrentBlurb
        {
            get
            {
                if (Tabletop) return "The whole arena on your table.\nWalk around it. Left stick click to return.";
                if (seats != null && Current >= 0 && Current < seats.Length && seats[Current] != null) return seats[Current].blurb;
                return "";
            }
        }

        void Awake() { I = this; }

        IEnumerator Start()
        {
            yield return null;
            FindRig();
            if (arenaRoot != null) arena = arenaRoot.GetComponent<ArenaBuilder>();
            if (cam != null)
            {
                Camera c = cam.GetComponent<Camera>();
                if (c != null)
                {
                    c.farClipPlane = Mathf.Max(c.farClipPlane, 250f);
                    c.nearClipPlane = Mathf.Min(c.nearClipPlane, 0.05f);
                }
                MakeFade();
            }
            fallbackMove = !SceneHasMoveProvider();
            SetPassthrough(false);   // the arena surrounds you; the camera feed only matters in tabletop mode
            yield return null;
            if (seats != null && seats.Length > 0) Place(Mathf.Clamp(startSeat, 0, seats.Length - 1));
            started = true;
        }

        void FindRig()
        {
            foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>())
            {
                if (mb == null || mb.GetType().Name != "XROrigin") continue;
                rig = mb.transform;
                var camProp = mb.GetType().GetProperty("Camera");
                if (camProp != null)
                {
                    Camera c = camProp.GetValue(mb) as Camera;
                    if (c != null) cam = c.transform;
                }
                break;
            }
            if (cam == null)
            {
                Camera c = Camera.main;
                if (c == null) c = FindAnyObjectByType<Camera>();
                if (c != null) cam = c.transform;
            }
            if (rig == null && cam != null)
            {
                if (cam.parent != null) rig = cam.root;
                else
                {
                    Transform r = new GameObject("Rig").transform;
                    r.position = new Vector3(cam.position.x, 0, cam.position.z);
                    cam.SetParent(r, true);
                    rig = r;
                }
            }
        }

        /// <summary>
        /// Passthrough (the headset's real-world camera feed) costs GPU time every frame on Quest, so it only
        /// runs in tabletop mode. Found by name so this script has no AR Foundation dependency.
        /// </summary>
        void SetPassthrough(bool on)
        {
            if (cam == null) return;
            foreach (Behaviour b in cam.GetComponents<Behaviour>())
            {
                if (b == null) continue;
                string n = b.GetType().Name;
                if (n == "ARCameraManager" || n == "ARCameraBackground") b.enabled = on;
            }
        }

        static bool SceneHasMoveProvider()
        {
            foreach (MonoBehaviour mb in FindObjectsByType<MonoBehaviour>())
            {
                if (mb == null || !mb.isActiveAndEnabled) continue;
                string n = mb.GetType().Name;
                if (n.Contains("ContinuousMoveProvider") || n.Contains("DynamicMoveProvider")) return true;
            }
            return false;
        }

        void Update()
        {
            if (!started || rig == null || cam == null) return;

            if (!busy)
            {
                if (G7Input.NextSeat) { if (Tabletop) SetTabletop(false); else GoToSeat(Current + 1); }
                else if (G7Input.PrevSeat) { if (Tabletop) SetTabletop(false); else GoToSeat(Current - 1); }
                else if (G7Input.Tabletop) SetTabletop(!Tabletop);
                else
                {
                    int k = G7Input.SeatKey();
                    if (k >= 0 && seats != null && k < seats.Length) { if (Tabletop) SetTabletop(false, k); else GoToSeat(k); }
                }
            }

            if (busy) return;
            if (fallbackMove) StickLocomotion();
            if (!XRSettings.isDeviceActive) DesktopLocomotion();
        }

        // ---------- first-person: ride along in Kawhi's eyes ----------
        // Runs after the players are posed (see DefaultExecutionOrder), so the view never lags a frame behind.
        void LateUpdate()
        {
            if (!started || rig == null || cam == null || Tabletop) { followYawSet = false; return; }
            Game7Seat s = (seats != null && Current >= 0 && Current < seats.Length) ? seats[Current] : null;
            if (s == null || (!s.followShooter && string.IsNullOrEmpty(s.followPlayer))) { followYawSet = false; return; }
            if (Current != followSeat) { followSeat = Current; followYawSet = false; }
            PlayerFigure k = FollowTarget(s);
            if (k == null) return;
            if (k != eyeOwner) { eyeOwner = k; eyeBone = FindHead(k.transform); }

            Vector3 fwd = k.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) return;
            fwd.Normalize();

            // In a headset, keep your own head turns: whatever way you were facing becomes Kawhi's forward.
            if (!followYawSet)
            {
                Vector3 rf = rig.forward; rf.y = 0f;
                Vector3 cf = cam.forward; cf.y = 0f;
                followYawOffset = (rf.sqrMagnitude > 1e-4f && cf.sqrMagnitude > 1e-4f) ? Vector3.SignedAngle(rf, cf, Vector3.up) : 0f;
                followYawSet = true;
            }
            rig.rotation = Quaternion.LookRotation(fwd) * Quaternion.Euler(0f, -followYawOffset, 0f);

            // eyes: a little above and in front of the head bone, so you see out of his face, not the inside of it
            Vector3 eye = eyeBone != null
                ? eyeBone.position + Vector3.up * 0.08f + fwd * 0.14f
                : k.transform.position + Vector3.up * (k.spec.height * 0.93f) + fwd * 0.14f;
            rig.position += eye - cam.position;
        }

        static PlayerFigure FollowTarget(Game7Seat s)
        {
            Game7Cast c = Game7Cast.I;
            if (c == null) return null;
            if (!string.IsNullOrEmpty(s.followPlayer))
            {
                foreach (PlayerFigure f in c.figures)
                    if (f != null && f.spec != null && f.spec.displayName == s.followPlayer) return f;
                return null;
            }
            return c.shooter;
        }

        static Transform FindHead(Transform root)
        {
            Animator an = root.GetComponentInChildren<Animator>();
            if (an != null && an.isHuman)
            {
                Transform h = an.GetBoneTransform(HumanBodyBones.Head);
                if (h != null) return h;
            }
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "Head") return t;
            return null;
        }

        // ---------- seats ----------
        public void GoToSeat(int i)
        {
            if (seats == null || seats.Length == 0) return;
            i = (i % seats.Length + seats.Length) % seats.Length;
            StartCoroutine(Transition(() => Place(i)));
        }

        void Place(int i)
        {
            Current = i;
            Game7Seat s = seats[i];
            if (s == null) return;
            MoveRigTo(s.transform.position, s.LookWorld);
        }

        void MoveRigTo(Vector3 floor, Vector3 look)
        {
            Vector3 f = cam.forward; f.y = 0;
            if (f.sqrMagnitude < 1e-4f) { f = rig.forward; f.y = 0; }
            Vector3 want = look - floor; want.y = 0;
            if (want.sqrMagnitude > 1e-4f && f.sqrMagnitude > 1e-4f)
                rig.RotateAround(cam.position, Vector3.up, Vector3.SignedAngle(f, want, Vector3.up));
            Vector3 off = cam.position - rig.position; off.y = 0;
            rig.position = new Vector3(floor.x - off.x, floor.y, floor.z - off.z);
            Physics.SyncTransforms();
        }

        // ---------- tabletop (mixed reality) ----------
        public void SetTabletop(bool on, int seatAfter = -1)
        {
            if (busy || arenaRoot == null) return;
            StartCoroutine(Transition(() =>
            {
                Tabletop = on;
                SetPassthrough(on);
                if (on)
                {
                    rig.position = new Vector3(rig.position.x, 0f, rig.position.z);
                    Physics.SyncTransforms();
                    Vector3 f = cam.forward; f.y = 0;
                    if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
                    f.Normalize();
                    Vector3 c = new Vector3(cam.position.x, 0, cam.position.z) + f * tabletopDistance;
                    c.y = Mathf.Max(0.3f, cam.position.y - tabletopBelowEyes);
                    arenaRoot.SetPositionAndRotation(c, Quaternion.LookRotation(f));
                    arenaRoot.localScale = Vector3.one * tabletopScale;
                    if (arena != null) { arena.SetRoofVisible(false); arena.SetCollidersEnabled(false); }
                }
                else
                {
                    arenaRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    arenaRoot.localScale = Vector3.one;
                    if (arena != null) { arena.SetRoofVisible(true); arena.SetCollidersEnabled(true); }
                    Physics.SyncTransforms();
                    Place(seatAfter >= 0 ? seatAfter : Mathf.Max(0, Current));
                }
            }));
        }

        // ---------- fade ----------
        void MakeFade()
        {
            fadeQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fadeQuad.name = "Seat Fade";
            Destroy(fadeQuad.GetComponent<Collider>());
            fadeQuad.transform.SetParent(cam, false);
            fadeQuad.transform.localPosition = new Vector3(0, 0, 0.06f);
            fadeQuad.transform.localScale = new Vector3(1f, 1f, 1f);
            fadeMat = Game7Assets.Fade();
            Renderer r = fadeQuad.GetComponent<Renderer>();
            r.sharedMaterial = fadeMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            SetFade(0f);
        }

        void SetFade(float a)
        {
            fadeAlpha = a;
            if (fadeMat != null)
            {
                Color c = new Color(0, 0, 0, a);
                if (fadeMat.HasProperty("_Color")) fadeMat.SetColor("_Color", c);
                if (fadeMat.HasProperty("_BaseColor")) fadeMat.SetColor("_BaseColor", c);
            }
            if (fadeQuad != null) fadeQuad.SetActive(a > 0.001f);
        }

        IEnumerator FadeTo(float target)
        {
            float start = fadeAlpha, t = 0f;
            while (t < fadeTime)
            {
                t += Time.unscaledDeltaTime;
                SetFade(Mathf.Lerp(start, target, t / fadeTime));
                yield return null;
            }
            SetFade(target);
        }

        IEnumerator Transition(Action middle)
        {
            busy = true;
            yield return FadeTo(1f);
            middle();
            yield return null;
            yield return FadeTo(0f);
            busy = false;
        }

        // ---------- fallback movement ----------
        void StickLocomotion()
        {
            Vector2 m = G7Input.Move;
            if (m.sqrMagnitude > 0.04f)
            {
                Vector3 f = cam.forward; f.y = 0; f.Normalize();
                Vector3 r = cam.right; r.y = 0; r.Normalize();
                rig.position += (f * m.y + r * m.x) * moveSpeed * Time.deltaTime;
            }
            float tx = G7Input.Turn.x;
            if (Mathf.Abs(tx) > 0.7f)
            {
                if (snapReady) { rig.RotateAround(cam.position, Vector3.up, Mathf.Sign(tx) * snapAngle); snapReady = false; }
            }
            else if (Mathf.Abs(tx) < 0.3f) snapReady = true;
        }

        void DesktopLocomotion()
        {
            Vector2 a = G7Input.DesktopArrows();
            if (a.x != 0f) rig.RotateAround(cam.position, Vector3.up, a.x * 70f * Time.deltaTime);
            if (a.y != 0f)
            {
                Vector3 f = cam.forward; f.y = 0;
                if (f.sqrMagnitude > 1e-4f) rig.position += f.normalized * a.y * moveSpeed * Time.deltaTime;
            }
        }
    }
}
