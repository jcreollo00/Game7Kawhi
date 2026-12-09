using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace Game7
{
    /// <summary>
    /// Things a fan holds: a red Raptors balloon on a string and a bucket of popcorn.
    /// Everything (meshes, materials, sounds) is generated in code, so it adds nothing to the repo size.
    ///
    /// In the headset (XR Interaction Toolkit grab, works with controllers or hands):
    ///   Grip            grab the balloon (by its string) or the popcorn bucket; works from a distance too
    ///   Trigger         squeeze while holding the balloon to POP it (a new one is tied on a few seconds later)
    ///   Shake           the balloon squeaks; let go away from you and it floats up into the rafters
    ///   Bucket to mouth eat popcorn (crunch). Tip the bucket over to pour it out; flick it up to throw a handful
    /// On a laptop without a headset:  B wave the balloon   P pop it   E eat popcorn   T throw popcorn
    ///
    /// When you aren't holding them, the items wait beside you and follow you from seat to seat.
    /// They hide in the first-person (player's eyes) seats and in the tabletop view.
    /// </summary>
    public class FanGear : MonoBehaviour
    {
        [Header("Items")]
        public bool balloon = true;
        public bool popcorn = true;
        public Color balloonColor = new Color(0.82f, 0.02f, 0.07f);
        [Range(0.3f, 1f)] public float stringLength = 0.55f;
        [Range(20, 120)] public int popcornPieces = 70;

        [Header("Where the items wait when you're not holding them (right, up, forward from your head)")]
        public Vector3 balloonRest = new Vector3(0.32f, -0.5f, 0.3f);
        public Vector3 popcornRest = new Vector3(-0.3f, -0.6f, 0.32f);

        [Range(0f, 1f)] public float volume = 0.9f;

        public static FanGear I;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { I = null; }

        Transform cam, rig;
        Vector3 lastRigPos;
        AudioSource sfx;
        AudioClip popClip, squeakClip, crunchClip, rustleClip;
        Mesh kernelMesh;
        Material kernelMat, butterMat;

        // ---- balloon state ----
        XRGrabInteractable bGrab;
        Transform bHandle, bBody;
        LineRenderer bString;
        Vector3 bBodyVel, bHandleVel, bLastBody;
        bool bPopped, bFlying;
        float bTimer, bSqueakAt, bInflate = 1f;
        Collider bBodyCol;

        // ---- popcorn state ----
        XRGrabInteractable pGrab;
        Rigidbody pBody;
        Transform pRoot;
        MeshFilter pHeap;
        readonly List<Vector3> heapPos = new List<Vector3>();
        readonly List<Quaternion> heapRot = new List<Quaternion>();
        readonly List<bool> heapButter = new List<bool>();
        int remaining;
        bool pLoose;
        float pLooseTime, pRestTime, pEatAt, pPourAt, pTossAt, pEmptyAt;
        Vector3 pLastPos, pVel;
        readonly Queue<GameObject> spilled = new Queue<GameObject>();

        void Awake() { I = this; }

        void Start()
        {
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.spatialBlend = 1f;
            sfx.minDistance = 0.5f;
            sfx.maxDistance = 15f;
            sfx.dopplerLevel = 0f;
            sfx.playOnAwake = false;
            popClip = Synth.Pop();
            squeakClip = Synth.Squeak();
            crunchClip = Synth.Crunch();
            rustleClip = Synth.Rustle();

            kernelMesh = MakeKernel();
            kernelMat = Game7Assets.Lit(new Color(1f, 0.96f, 0.84f), 0.15f);
            butterMat = Game7Assets.Lit(new Color(1f, 0.84f, 0.42f), 0.35f);

        }

        bool built;

        // =====================================================================================
        //  frame
        // =====================================================================================
        void LateUpdate()
        {
            if (!FindCamera()) return;
            if (!built)
            {
                // the XR rig's camera isn't there on the first frame, so build once it is
                built = true;
                if (balloon) BuildBalloon();
                if (popcorn) BuildPopcorn();
            }

            bool hide = ShouldHide();
            if (bHandle != null) SetVisible(bHandle.gameObject, bBody.gameObject, !hide);
            if (pRoot != null) pRoot.gameObject.SetActive(!hide);
            if (hide) { lastRigPos = rig != null ? rig.position : cam.position; return; }

            // changed seats: bring everything that isn't in your hand with you
            Vector3 rp = rig != null ? rig.position : cam.position;
            bool jumped = (rp - lastRigPos).sqrMagnitude > 4f;
            lastRigPos = rp;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (bHandle != null) UpdateBalloon(dt, jumped);
            if (pRoot != null) UpdatePopcorn(dt, jumped);
            DesktopKeys();
        }

        bool FindCamera()
        {
            if (cam != null) return true;
            Camera c = Camera.main;
            if (c == null) return false;
            cam = c.transform;
            rig = cam.root != cam ? cam.root : null;
            lastRigPos = rig != null ? rig.position : cam.position;
            return true;
        }

        bool ShouldHide()
        {
            SeatManager sm = SeatManager.I;
            if (sm == null) return false;
            if (sm.Tabletop) return true;
            if (sm.seats != null && sm.Current >= 0 && sm.Current < sm.seats.Length)
            {
                Game7Seat s = sm.seats[sm.Current];
                if (s != null && (s.followShooter || !string.IsNullOrEmpty(s.followPlayer))) return true;
            }
            return false;
        }

        static void SetVisible(GameObject a, GameObject b, bool on)
        {
            if (a.activeSelf != on) a.SetActive(on);
            if (b.activeSelf != on) b.SetActive(on);
        }

        /// <summary>A spot beside you: offsets from your head, turned with your body (not your head).</summary>
        Vector3 RestPoint(Vector3 offset)
        {
            Vector3 fwd = rig != null ? rig.forward : cam.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            return cam.position + right * offset.x + Vector3.up * offset.y + fwd * offset.z;
        }

        Quaternion BodyYaw()
        {
            Vector3 fwd = rig != null ? rig.forward : cam.forward;
            fwd.y = 0f;
            return fwd.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(fwd) : Quaternion.identity;
        }

        void Play(AudioClip c, Vector3 at, float v = 1f, float pitch = 1f)
        {
            sfx.transform.position = at;
            sfx.pitch = pitch;
            sfx.PlayOneShot(c, v * volume);
        }

        // =====================================================================================
        //  balloon
        // =====================================================================================
        void BuildBalloon()
        {
            // the grab handle is the end of the string: that's what you hold
            GameObject h = new GameObject("Red Balloon (grab the string)");
            h.SetActive(false);
            h.transform.SetParent(transform, false);
            bHandle = h.transform;
            Rigidbody rb = h.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            SphereCollider hc = h.AddComponent<SphereCollider>();
            hc.radius = 0.06f;

            // the balloon itself floats on its own (simulated below), so it isn't parented to the handle
            GameObject b = new GameObject("Red Balloon");
            b.transform.SetParent(transform, false);
            bBody = b.transform;
            b.AddComponent<MeshFilter>().sharedMesh = MakeBalloonMesh(0.15f);
            MeshRenderer mr = b.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Game7Assets.Lit(balloonColor, 0.88f);
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            SphereCollider bc = b.AddComponent<SphereCollider>();
            bc.radius = 0.15f;
            bc.center = new Vector3(0, 0.02f, 0);
            bBodyCol = bc;

            GameObject s = new GameObject("String");
            s.transform.SetParent(b.transform, false);
            bString = s.AddComponent<LineRenderer>();
            bString.positionCount = 12;
            bString.widthMultiplier = 0.004f;
            bString.useWorldSpace = true;
            bString.sharedMaterial = Game7Assets.Unlit(new Color(0.92f, 0.92f, 0.92f));
            bString.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            bGrab = h.AddComponent<XRGrabInteractable>();
            bGrab.colliders.Clear();
            bGrab.colliders.Add(hc);
            bGrab.colliders.Add(bc);             // grabbing the balloon itself also works
            bGrab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            bGrab.throwOnDetach = false;
            bGrab.trackRotation = false;
            bGrab.selectEntered.AddListener(_ => { bFlying = false; bTimer = 0f; });
            bGrab.selectExited.AddListener(_ => OnBalloonReleased());
            bGrab.activated.AddListener(_ => PopBalloon());
            h.SetActive(true);

            ResetBalloon(true);
        }

        void ResetBalloon(bool instant)
        {
            bPopped = false;
            bFlying = false;
            bInflate = instant ? 1f : 0f;
            bHandle.position = RestPoint(balloonRest);
            bBody.position = bHandle.position + Vector3.up * stringLength;
            bLastBody = bBody.position;
            bBodyVel = Vector3.zero;
            bBodyCol.enabled = true;
            bBody.gameObject.GetComponent<MeshRenderer>().enabled = true;
        }

        void OnBalloonReleased()
        {
            if (bPopped) return;
            // let go near your side: it stays tied there. Let go anywhere else: it floats away.
            if (Vector3.Distance(bHandle.position, RestPoint(balloonRest)) > 0.45f) { bFlying = true; bTimer = 0f; }
        }

        public void PopBalloon()
        {
            if (bHandle == null || bPopped) return;
            bPopped = true;
            bTimer = 0f;
            Play(popClip, bBody.position, 1f);
            Shreds(bBody.position, balloonColor);
            bBody.gameObject.GetComponent<MeshRenderer>().enabled = false;
            bBodyCol.enabled = false;
            if (InfoPanel.I != null) InfoPanel.I.Show("POP!", 1.2f);
        }

        void UpdateBalloon(float dt, bool jumped)
        {
            bool held = bGrab.isSelected;
            bTimer += dt;

            // popped: the string hangs from your hand; a new balloon shows up at your side after a moment
            if (bPopped)
            {
                if (!held) bHandle.position = Vector3.Lerp(bHandle.position, RestPoint(balloonRest), 1f - Mathf.Exp(-10f * dt));
                if (bTimer > 3f && !held) ResetBalloon(false);
                DrawString(bHandle.position, bHandle.position + Vector3.down * stringLength * 0.6f, 0f);
                return;
            }

            if (jumped && !held) ResetBalloon(true);

            if (!held)
            {
                if (bFlying)
                {
                    // drifts up toward the roof, swaying; a new one is tied on after a few seconds
                    bHandle.position += (Vector3.up * 0.7f + new Vector3(Mathf.Sin(Time.time * 0.9f), 0, Mathf.Cos(Time.time * 0.7f)) * 0.15f) * dt;
                    if (bTimer > 7f) ResetBalloon(false);
                }
                else bHandle.position = Vector3.Lerp(bHandle.position, RestPoint(balloonRest), 1f - Mathf.Exp(-12f * dt));
            }

            // the balloon: buoyant, on a string, wobbling with a little breeze
            bInflate = Mathf.MoveTowards(bInflate, 1f, dt * 2.5f);
            Vector3 hp = bHandle.position;
            Vector3 target = hp + Vector3.up * stringLength;
            Vector3 breeze = new Vector3(Mathf.Sin(Time.time * 1.3f + 1f), 0f, Mathf.Sin(Time.time * 0.9f)) * 0.35f;
            Vector3 acc = (target - bBody.position) * 18f - bBodyVel * 3.2f + Vector3.up * 1.5f + breeze;
            bBodyVel += acc * dt;
            Vector3 p = bBody.position + bBodyVel * dt;
            Vector3 fromHand = p - hp;
            if (fromHand.magnitude > stringLength) p = hp + fromHand.normalized * stringLength;   // the string is taut
            bBody.position = p;
            Vector3 up = (p - hp).sqrMagnitude > 1e-4f ? (p - hp).normalized : Vector3.up;
            bBody.rotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, Time.time * 20f, 0);
            bBody.localScale = Vector3.one * Mathf.SmoothStep(0.05f, 1f, bInflate);

            // shake it and it squeaks
            Vector3 v = (p - bLastBody) / Mathf.Max(dt, 1e-4f);
            bLastBody = p;
            if (held && v.magnitude > 2.2f && Time.time > bSqueakAt)
            {
                Play(squeakClip, p, 0.55f, Random.Range(0.85f, 1.25f));
                bSqueakAt = Time.time + 0.35f;
            }

            Vector3 knot = p + up * -0.165f * bBody.localScale.y;
            DrawString(hp, knot, Mathf.Clamp01(1f - Vector3.Distance(hp, knot) / stringLength));
        }

        void DrawString(Vector3 a, Vector3 b, float slack)
        {
            Vector3 mid = (a + b) * 0.5f + Vector3.down * slack * 0.12f;
            for (int i = 0; i < bString.positionCount; i++)
            {
                float t = i / (bString.positionCount - 1f);
                Vector3 q = (1 - t) * (1 - t) * a + 2 * (1 - t) * t * mid + t * t * b;
                bString.SetPosition(i, q);
            }
        }

        void Shreds(Vector3 at, Color c)
        {
            Material m = Game7Assets.Lit(c, 0.6f);
            for (int i = 0; i < 14; i++)
            {
                GameObject s = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(s.GetComponent<Collider>());
                s.GetComponent<Renderer>().sharedMaterial = m;
                s.transform.position = at + Random.insideUnitSphere * 0.08f;
                s.transform.rotation = Random.rotation;
                s.transform.localScale = Vector3.one * Random.Range(0.025f, 0.05f);
                Shred sh = s.AddComponent<Shred>();
                sh.vel = Random.insideUnitSphere * 2.2f + Vector3.up * 0.8f;
            }
        }

        /// <summary>A balloon scrap: flies out, flutters down, disappears.</summary>
        class Shred : MonoBehaviour
        {
            public Vector3 vel;
            float life;
            void Update()
            {
                float dt = Time.deltaTime;
                life += dt;
                vel += Vector3.down * 3f * dt;
                vel *= 1f - 2.5f * dt;
                transform.position += vel * dt;
                transform.Rotate(300f * dt, 170f * dt, 0f);
                if (life > 1.6f) Destroy(gameObject);
            }
        }

        // =====================================================================================
        //  popcorn
        // =====================================================================================
        const float BucketH = 0.2f, BucketTopR = 0.095f, BucketBotR = 0.07f;

        void BuildPopcorn()
        {
            GameObject root = new GameObject("Popcorn (grab the bucket)");
            root.SetActive(false);
            root.transform.SetParent(transform, false);
            pRoot = root.transform;

            pBody = root.AddComponent<Rigidbody>();
            pBody.mass = 0.3f;
            pBody.isKinematic = true;
            pBody.interpolation = RigidbodyInterpolation.Interpolate;
            pBody.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            CapsuleCollider cc = root.AddComponent<CapsuleCollider>();
            cc.radius = BucketTopR;
            cc.height = BucketH + 0.04f;
            cc.center = new Vector3(0, BucketH * 0.5f, 0);

            // striped bucket
            GameObject bucket = new GameObject("Bucket");
            bucket.transform.SetParent(pRoot, false);
            bucket.AddComponent<MeshFilter>().sharedMesh = MakeBucketMesh();
            MeshRenderer br = bucket.AddComponent<MeshRenderer>();
            Material stripes = Game7Assets.Lit(Color.white, 0.3f);
            Texture2D tex = StripeTexture();
            stripes.mainTexture = tex;
            if (stripes.HasProperty("_BaseMap")) stripes.SetTexture("_BaseMap", tex);
            br.sharedMaterials = new[] { stripes, Game7Assets.Lit(new Color(0.95f, 0.93f, 0.88f), 0.2f) };

            // the popcorn heap on top
            GameObject heap = new GameObject("Popcorn");
            heap.transform.SetParent(pRoot, false);
            pHeap = heap.AddComponent<MeshFilter>();
            MeshRenderer hr = heap.AddComponent<MeshRenderer>();
            hr.sharedMaterials = new[] { kernelMat, butterMat };
            hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            BuildHeapLayout();
            Refill();

            pGrab = root.AddComponent<XRGrabInteractable>();
            pGrab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            pGrab.throwOnDetach = false;          // we throw it ourselves (it rests kinematic at your side)
            pGrab.useDynamicAttach = true;        // hold it wherever you grabbed it
            pGrab.selectEntered.AddListener(_ => { pLoose = false; Play(rustleClip, pRoot.position, 0.5f); });
            pGrab.selectExited.AddListener(_ => OnBucketReleased());
            root.SetActive(true);

            PlaceBucketAtRest(true);
        }

        void PlaceBucketAtRest(bool instant)
        {
            pLoose = false;
            pBody.isKinematic = true;
            Vector3 want = RestPoint(popcornRest);
            Quaternion rot = BodyYaw();
            if (instant) { pRoot.SetPositionAndRotation(want, rot); return; }
            pRoot.position = Vector3.Lerp(pRoot.position, want, 0.25f);
            pRoot.rotation = Quaternion.Slerp(pRoot.rotation, rot, 0.25f);
        }

        void OnBucketReleased()
        {
            if (Vector3.Distance(pRoot.position, RestPoint(popcornRest)) < 0.4f) { PlaceBucketAtRest(false); return; }
            // tossed: it's a real object now
            pLoose = true;
            pLooseTime = 0f;
            pRestTime = 0f;
            pBody.isKinematic = false;
            pBody.linearVelocity = pVel;
            pBody.angularVelocity = Random.insideUnitSphere * 3f;
        }

        void UpdatePopcorn(float dt, bool jumped)
        {
            bool held = pGrab.isSelected;
            Vector3 pos = pRoot.position;
            pVel = Vector3.Lerp(pVel, (pos - pLastPos) / Mathf.Max(dt, 1e-4f), 0.5f);
            pLastPos = pos;

            if (jumped && !held) PlaceBucketAtRest(true);
            else if (!held && !pLoose)
            {
                Vector3 want = RestPoint(popcornRest);
                pRoot.position = Vector3.Lerp(pos, want, 1f - Mathf.Exp(-12f * dt));
                pRoot.rotation = Quaternion.Slerp(pRoot.rotation, BodyYaw(), 1f - Mathf.Exp(-10f * dt));
            }
            else if (pLoose)
            {
                // came to rest somewhere (or fell out of the world): back to your side
                pLooseTime += dt;
                pRestTime = pBody.linearVelocity.sqrMagnitude < 0.01f ? pRestTime + dt : 0f;
                if (pRestTime > 2.5f || pLooseTime > 10f || pos.y < -3f) PlaceBucketAtRest(true);
            }

            Vector3 mouth = pRoot.TransformPoint(new Vector3(0, BucketH, 0));
            float upright = Vector3.Dot(pRoot.up, Vector3.up);

            // eat: bucket up at your mouth
            Vector3 toMouth = mouth - (cam.position - Vector3.up * 0.08f);
            if (held && remaining > 0 && toMouth.magnitude < 0.3f && Time.time > pEatAt)
            {
                Play(crunchClip, cam.position + cam.forward * 0.1f, 0.9f, Random.Range(0.9f, 1.1f));
                TakeKernels(2, false, Vector3.zero);
                pEatAt = Time.time + 0.75f;
            }

            // pour: tip it past sideways and the popcorn spills out
            if (remaining > 0 && upright < 0.05f && Time.time > pPourAt)
            {
                TakeKernels(1, true, pVel * 0.5f + Vector3.down * 0.3f);
                pPourAt = Time.time + 0.05f;
            }

            // throw: a quick upward flick tosses a handful into the air (what fans do when it goes in)
            if (held && remaining > 0 && upright > 0.5f && pVel.y > 2f && Time.time > pTossAt)
            {
                TakeKernels(Mathf.Min(8, remaining), true, pVel * 1.1f);
                Play(rustleClip, mouth, 0.7f, 1.2f);
                pTossAt = Time.time + 0.5f;
            }

            // empty: a fresh bucket once it's back at your side
            if (remaining == 0)
            {
                if (pEmptyAt < 0f) pEmptyAt = Time.time;
                if (!held && !pLoose && Time.time - pEmptyAt > 3f) { Refill(); Play(rustleClip, pRoot.position, 0.6f, 0.8f); }
            }
        }

        void BuildHeapLayout()
        {
            // kernels piled in a dome above the rim, highest last so eating takes the top first
            heapPos.Clear(); heapRot.Clear(); heapButter.Clear();
            System.Random r = new System.Random(7);
            var items = new List<KeyValuePair<float, Vector3>>();
            for (int i = 0; i < popcornPieces; i++)
            {
                float a = (float)r.NextDouble() * Mathf.PI * 2f;
                float rr = Mathf.Sqrt((float)r.NextDouble()) * BucketTopR * 0.92f;
                float dome = 0.045f * (1f - (rr / BucketTopR) * (rr / BucketTopR));
                float y = BucketH - 0.035f + (float)r.NextDouble() * 0.02f + dome * (0.4f + 0.6f * (float)r.NextDouble());
                items.Add(new KeyValuePair<float, Vector3>(y, new Vector3(Mathf.Cos(a) * rr, y, Mathf.Sin(a) * rr)));
            }
            items.Sort((x, y) => x.Key.CompareTo(y.Key));
            foreach (var it in items)
            {
                heapPos.Add(it.Value);
                heapRot.Add(Quaternion.Euler((float)r.NextDouble() * 360f, (float)r.NextDouble() * 360f, 0f));
                heapButter.Add(r.NextDouble() < 0.3);
            }
        }

        void Refill()
        {
            remaining = heapPos.Count;
            pEmptyAt = -1f;
            RebuildHeap();
        }

        void TakeKernels(int n, bool spill, Vector3 vel)
        {
            for (int i = 0; i < n && remaining > 0; i++)
            {
                remaining--;
                if (spill) SpillKernel(pRoot.TransformPoint(heapPos[remaining]), vel + Random.insideUnitSphere * 0.6f, heapButter[remaining]);
            }
            RebuildHeap();
        }

        void RebuildHeap()
        {
            // what's left sinks into the bucket as it gets eaten
            float sink = (1f - remaining / (float)Mathf.Max(1, heapPos.Count)) * BucketH * 0.7f;
            var plain = new List<CombineInstance>();
            var butter = new List<CombineInstance>();
            for (int i = 0; i < remaining; i++)
            {
                Matrix4x4 m = Matrix4x4.TRS(heapPos[i] - Vector3.up * sink, heapRot[i], Vector3.one);
                (heapButter[i] ? butter : plain).Add(new CombineInstance { mesh = kernelMesh, transform = m });
            }
            Mesh a = new Mesh(); a.CombineMeshes(plain.ToArray(), true, true);
            Mesh b = new Mesh(); b.CombineMeshes(butter.ToArray(), true, true);
            Mesh heap = new Mesh { name = "Popcorn Heap" };
            heap.CombineMeshes(new[] { new CombineInstance { mesh = a }, new CombineInstance { mesh = b } }, false, false);
            Destroy(a); Destroy(b);
            if (pHeap.sharedMesh != null) Destroy(pHeap.sharedMesh);
            pHeap.sharedMesh = heap;
        }

        void SpillKernel(Vector3 at, Vector3 vel, bool butter)
        {
            GameObject k = new GameObject("Popcorn Kernel");
            k.transform.position = at;
            k.transform.rotation = Random.rotation;
            k.AddComponent<MeshFilter>().sharedMesh = kernelMesh;
            MeshRenderer mr = k.AddComponent<MeshRenderer>();
            mr.sharedMaterial = butter ? butterMat : kernelMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            SphereCollider sc = k.AddComponent<SphereCollider>();
            sc.radius = 0.011f;
            Rigidbody rb = k.AddComponent<Rigidbody>();
            rb.mass = 0.003f;
            rb.linearDamping = 1.5f;
            rb.linearVelocity = vel;
            Destroy(k, 6f);
            spilled.Enqueue(k);
            while (spilled.Count > 60) { GameObject old = spilled.Dequeue(); if (old != null) Destroy(old); }
        }

        // =====================================================================================
        //  laptop testing without a headset
        // =====================================================================================
        void DesktopKeys()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            if (bHandle != null && !bGrab.isSelected)
            {
                if (kb.bKey.isPressed && !bPopped)
                {
                    // wave it overhead
                    Vector3 wave = RestPoint(new Vector3(0.25f, 0.15f, 0.45f)) + Vector3.right * Mathf.Sin(Time.time * 9f) * 0.25f;
                    bHandle.position = Vector3.Lerp(bHandle.position, wave, 0.4f);
                    if (Time.time > bSqueakAt) { Play(squeakClip, bBody.position, 0.45f, Random.Range(0.9f, 1.2f)); bSqueakAt = Time.time + 0.45f; }
                }
                if (kb.pKey.wasPressedThisFrame) PopBalloon();
            }
            if (pRoot != null && !pGrab.isSelected && remaining > 0)
            {
                if (kb.eKey.wasPressedThisFrame) { Play(crunchClip, cam.position + cam.forward * 0.1f, 0.9f); TakeKernels(2, false, Vector3.zero); }
                if (kb.tKey.wasPressedThisFrame)
                {
                    TakeKernels(Mathf.Min(8, remaining), true, (cam.forward + Vector3.up * 1.2f).normalized * 3f);
                    Play(rustleClip, pRoot.position, 0.7f, 1.2f);
                }
            }
        }

        // =====================================================================================
        //  meshes / textures
        // =====================================================================================
        static Mesh MakeBalloonMesh(float r)
        {
            int seg = 24, rings = 18;
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            for (int i = 0; i <= rings; i++)
            {
                float lat = Mathf.PI * i / rings;            // 0 = top
                float y = Mathf.Cos(lat), ring = Mathf.Sin(lat);
                // teardrop: narrower toward the knot, slightly taller than wide
                float pinch = y < 0f ? 1f + 0.38f * y : 1f;
                for (int j = 0; j <= seg; j++)
                {
                    float lon = 2f * Mathf.PI * j / seg;
                    Vector3 p = new Vector3(Mathf.Cos(lon) * ring * pinch, y * 1.12f, Mathf.Sin(lon) * ring * pinch) * r;
                    v.Add(p);
                    n.Add(new Vector3(p.x, p.y * 0.8f, p.z).normalized);
                }
            }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < seg; j++)
                {
                    int a = i * (seg + 1) + j, b = a + seg + 1;
                    t.Add(a); t.Add(a + 1); t.Add(b);
                    t.Add(a + 1); t.Add(b + 1); t.Add(b);
                }
            // knot
            int k0 = v.Count;
            Vector3 tip = new Vector3(0, -1.12f * r - 0.022f, 0);
            for (int j = 0; j <= 8; j++)
            {
                float lon = 2f * Mathf.PI * j / 8;
                v.Add(new Vector3(Mathf.Cos(lon) * 0.012f, -1.12f * r + 0.004f, Mathf.Sin(lon) * 0.012f));
                n.Add(new Vector3(Mathf.Cos(lon), -0.3f, Mathf.Sin(lon)).normalized);
            }
            v.Add(tip); n.Add(Vector3.down);
            for (int j = 0; j < 8; j++) { t.Add(k0 + j); t.Add(k0 + 9); t.Add(k0 + j + 1); }
            Mesh m = new Mesh { name = "Balloon" };
            m.SetVertices(v); m.SetNormals(n); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh MakeBucketMesh()
        {
            int seg = 28;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var outer = new List<int>(); var inner = new List<int>();
            float wall = 0.004f;
            // outer wall (striped), u around, v up
            for (int j = 0; j <= seg; j++)
            {
                float a = 2f * Mathf.PI * j / seg, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * BucketBotR, 0, s * BucketBotR)); uv.Add(new Vector2(j / (float)seg, 0));
                v.Add(new Vector3(c * BucketTopR, BucketH, s * BucketTopR)); uv.Add(new Vector2(j / (float)seg, 1));
            }
            for (int j = 0; j < seg; j++)
            {
                int a = j * 2;
                outer.Add(a); outer.Add(a + 1); outer.Add(a + 2);
                outer.Add(a + 1); outer.Add(a + 3); outer.Add(a + 2);
            }
            // inner wall + bottom (plain)
            int i0 = v.Count;
            for (int j = 0; j <= seg; j++)
            {
                float a = 2f * Mathf.PI * j / seg, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * (BucketBotR - wall), 0.005f, s * (BucketBotR - wall))); uv.Add(Vector2.zero);
                v.Add(new Vector3(c * (BucketTopR - wall), BucketH, s * (BucketTopR - wall))); uv.Add(Vector2.zero);
            }
            for (int j = 0; j < seg; j++)
            {
                int a = i0 + j * 2;
                inner.Add(a); inner.Add(a + 2); inner.Add(a + 1);
                inner.Add(a + 1); inner.Add(a + 2); inner.Add(a + 3);
            }
            int c0 = v.Count;
            v.Add(new Vector3(0, 0.005f, 0)); uv.Add(Vector2.zero);
            for (int j = 0; j < seg; j++) { inner.Add(c0); inner.Add(i0 + (j + 1) * 2); inner.Add(i0 + j * 2); }
            // rolled rim
            int r0 = v.Count;
            for (int j = 0; j <= seg; j++)
            {
                float a = 2f * Mathf.PI * j / seg, c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * BucketTopR, BucketH, s * BucketTopR)); uv.Add(new Vector2(j / (float)seg, 0.99f));
                v.Add(new Vector3(c * (BucketTopR + 0.004f), BucketH + 0.004f, s * (BucketTopR + 0.004f))); uv.Add(new Vector2(j / (float)seg, 0.99f));
                v.Add(new Vector3(c * (BucketTopR - wall), BucketH, s * (BucketTopR - wall))); uv.Add(new Vector2(j / (float)seg, 0.99f));
            }
            for (int j = 0; j < seg; j++)
            {
                int a = r0 + j * 3, b = a + 3;
                outer.Add(a); outer.Add(a + 1); outer.Add(b);
                outer.Add(a + 1); outer.Add(b + 1); outer.Add(b);
                outer.Add(a + 1); outer.Add(a + 2); outer.Add(b + 1);
                outer.Add(a + 2); outer.Add(b + 2); outer.Add(b + 1);
            }
            Mesh m = new Mesh { name = "Popcorn Bucket", subMeshCount = 2 };
            m.SetVertices(v); m.SetUVs(0, uv);
            m.SetTriangles(outer, 0); m.SetTriangles(inner, 1);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Texture2D StripeTexture()
        {
            int w = 128, h = 8;
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "Popcorn Stripes", wrapMode = TextureWrapMode.Repeat };
            Color red = new Color(0.8f, 0.04f, 0.1f), white = new Color(0.97f, 0.96f, 0.94f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool band = y >= h - 1;                       // white band around the top
                    bool stripe = (x / (w / 14)) % 2 == 0;        // 14 vertical stripes
                    t.SetPixel(x, y, band || !stripe ? white : red);
                }
            t.Apply(true);
            return t;
        }

        static Mesh MakeKernel()
        {
            // a lumpy little puff: a low-poly sphere with a few bulges
            int seg = 7, rings = 5;
            var v = new List<Vector3>(); var t = new List<int>();
            System.Random r = new System.Random(3);
            float[] bump = new float[(rings + 1) * (seg + 1)];
            for (int i = 0; i < bump.Length; i++) bump[i] = 0.75f + 0.5f * (float)r.NextDouble();
            for (int i = 0; i <= rings; i++)
            {
                float lat = Mathf.PI * i / rings;
                for (int j = 0; j <= seg; j++)
                {
                    float lon = 2f * Mathf.PI * j / seg;
                    float k = (i == 0 || i == rings) ? 1f : bump[i * (seg + 1) + (j % seg)];
                    v.Add(new Vector3(Mathf.Sin(lat) * Mathf.Cos(lon) * 1.15f, Mathf.Cos(lat) * 0.85f, Mathf.Sin(lat) * Mathf.Sin(lon)) * 0.011f * k);
                }
            }
            for (int i = 0; i < rings; i++)
                for (int j = 0; j < seg; j++)
                {
                    int a = i * (seg + 1) + j, b = a + seg + 1;
                    t.Add(a); t.Add(a + 1); t.Add(b);
                    t.Add(a + 1); t.Add(b + 1); t.Add(b);
                }
            Mesh m = new Mesh { name = "Popcorn Kernel" };
            m.SetVertices(v); m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
