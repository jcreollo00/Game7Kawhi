using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Real basketball flight + rim physics (deterministic, fixed step):
    ///  - official size-7 ball: r = 0.1193 m, m = 0.624 kg, hollow-sphere inertia
    ///  - gravity, quadratic air drag (Cd ~0.5) and Magnus lift from backspin
    ///  - impulse collisions with the rim (torus), backboard and floor, with restitution
    ///    and Coulomb friction that also changes the spin
    ///  - the net slows the ball and funnels it through
    /// The shot solver searches release speed / angle / aim / spin until the simulated shot
    /// reproduces what happened: four touches on the rim, no backboard, then it drops.
    /// </summary>
    public static class BallPhysics
    {
        public const float Radius = 0.1193f;
        public const float Mass = 0.6237f;
        const float InertiaK = 2f / 3f;           // hollow sphere: I = k m r^2

        [Serializable]
        public class Settings
        {
            public float gravity = 9.81f;
            public float airDensity = 1.204f;
            public float dragCoefficient = 0.50f;
            public float liftScale = 1.0f;           // multiplies the Magnus lift coefficient
            [Header("Restitution (bounciness)")]
            public float floorBounce = 0.83f;        // NBA spec: 1.83 m drop rebounds ~1.25 m
            public float rimBounce = 0.58f;
            public float boardBounce = 0.72f;
            [Header("Friction")]
            public float floorFriction = 0.55f;
            public float rimFriction = 0.45f;
            public float boardFriction = 0.45f;
            [Header("Net")]
            public float netDepth = 0.45f;
            public float netDrag = 3.5f;
            public float netFunnel = 9f;
            public float timeStep = 0.0005f;
        }

        public struct Hoop
        {
            public Vector3 rimCenter;      // center of the rim ring (top of rim = 3.048 m)
            public float rimRadius;        // centerline radius of the steel ring
            public float tubeRadius;       // thickness of the steel ring
            public float boardX;           // x of the backboard's front face (board faces -x)
            public float boardHalfWidth, boardBottom, boardTop;
            public float facing;           // +1 if the basket is at +X (board faces -X), -1 otherwise

            public static Hoop Standard(float facing)
            {
                return new Hoop
                {
                    rimCenter = new Vector3(facing * (ArenaBuilder.HalfL - ArenaBuilder.HoopFromBaseline), ArenaBuilder.RimH - 0.008f, 0f),
                    rimRadius = 0.2286f + 0.008f,
                    tubeRadius = 0.008f,
                    boardX = facing * (ArenaBuilder.HalfL - 1.22f - 0.02f),
                    boardHalfWidth = 0.915f,
                    boardBottom = 2.9f,
                    boardTop = 3.97f,
                    facing = facing
                };
            }
        }

        public class Result
        {
            public float sampleRate;
            public float startTime;
            public readonly List<Vector3> pos = new List<Vector3>();
            public readonly List<Quaternion> rot = new List<Quaternion>();
            public readonly List<float> rimTimes = new List<float>();     // start of each separate rim touch
            public readonly List<float> boardTimes = new List<float>();
            public readonly List<float> floorTimes = new List<float>();
            public readonly List<float> hopApex = new List<float>();      // apex height above rim after each rim touch
            public float makeTime = -1f;
            public bool made;
            public Vector3 finalPos, finalVel, finalSpin;
            public float endTime => startTime + (pos.Count - 1) / sampleRate;

            public Vector3 PosAt(float t)
            {
                if (pos.Count == 0) return Vector3.zero;
                float f = (t - startTime) * sampleRate;
                if (f <= 0) return pos[0];
                int i = (int)f;
                if (i >= pos.Count - 1) return pos[pos.Count - 1];
                return Vector3.Lerp(pos[i], pos[i + 1], f - i);
            }

            public Quaternion RotAt(float t)
            {
                if (rot.Count == 0) return Quaternion.identity;
                float f = (t - startTime) * sampleRate;
                if (f <= 0) return rot[0];
                int i = (int)f;
                if (i >= rot.Count - 1) return rot[rot.Count - 1];
                return Quaternion.Slerp(rot[i], rot[i + 1], f - i);
            }
        }

        // ------------------------------------------------------------------
        public static Result Simulate(Vector3 p0, Vector3 v0, Vector3 w0, float t0, float duration, Hoop h, Settings s,
                                      float sampleRate = 240f, bool record = true)
        {
            Result r = new Result { sampleRate = sampleRate, startTime = t0 };
            Vector3 p = p0, v = v0, w = w0;
            Quaternion q = Quaternion.identity;
            float dt = s.timeStep;
            int steps = Mathf.CeilToInt(duration / dt);
            int sampleEvery = Mathf.Max(1, Mathf.RoundToInt(1f / (sampleRate * dt)));
            r.sampleRate = 1f / (sampleEvery * dt);

            float area = Mathf.PI * Radius * Radius;
            float inertia = InertiaK * Mass * Radius * Radius;
            float lastRimContact = -10f, lastBoardContact = -10f, lastFloorContact = -10f;
            bool tracking = false;
            float apex = -10f;
            float prevY = p.y;

            if (record) { r.pos.Add(p); r.rot.Add(q); }

            for (int step = 1; step <= steps; step++)
            {
                float t = t0 + step * dt;

                // ---- forces ----
                float speed = v.magnitude;
                Vector3 acc = new Vector3(0f, -s.gravity, 0f);
                if (speed > 1e-4f)
                {
                    acc -= v * (0.5f * s.airDensity * s.dragCoefficient * area * speed / Mass);
                    float wMag = w.magnitude;
                    if (wMag > 1e-3f)
                    {
                        float spinParam = Radius * wMag / speed;
                        float cl = Mathf.Min(0.35f, 0.6f * spinParam) * s.liftScale;
                        Vector3 dir = Vector3.Cross(w, v).normalized;
                        acc += dir * (0.5f * s.airDensity * area * cl * speed * speed / Mass);
                    }
                }

                // ---- net ----
                Vector3 rel = p - h.rimCenter;
                float horiz = Mathf.Sqrt(rel.x * rel.x + rel.z * rel.z);
                if (rel.y < 0f && rel.y > -s.netDepth && horiz < h.rimRadius + 0.02f)
                {
                    acc -= v * s.netDrag;
                    acc -= new Vector3(rel.x, 0f, rel.z) * s.netFunnel;
                }

                v += acc * dt;
                w *= (1f - 0.02f * dt);   // tiny spin decay from air
                p += v * dt;

                // ---- collisions ----
                // rim (sphere vs torus)
                rel = p - h.rimCenter;
                Vector3 radial = new Vector3(rel.x, 0f, rel.z);
                float rl = radial.magnitude;
                Vector3 ringPt = h.rimCenter + (rl > 1e-5f ? radial / rl : new Vector3(1, 0, 0)) * h.rimRadius;
                Vector3 d = p - ringPt;
                float dist = d.magnitude;
                float minDist = Radius + h.tubeRadius;
                if (dist < minDist && dist > 1e-6f)
                {
                    Vector3 n = d / dist;
                    p = ringPt + n * minDist;
                    if (Collide(ref v, ref w, n, s.rimBounce, s.rimFriction, inertia))
                    {
                        if (t - lastRimContact > 0.06f)
                        {
                            r.rimTimes.Add(t);
                            if (tracking) r.hopApex.Add(apex);
                            tracking = true;
                            apex = -10f;
                        }
                        lastRimContact = t;
                    }
                }

                // backboard (plane facing -facing*x)
                float side = h.facing;
                float penetration = side > 0 ? (p.x + Radius) - h.boardX : h.boardX - (p.x - Radius);
                if (penetration > 0f && penetration < 0.15f && Mathf.Abs(p.z) < h.boardHalfWidth + Radius * 0.5f &&
                    p.y > h.boardBottom - Radius * 0.5f && p.y < h.boardTop + Radius * 0.5f)
                {
                    Vector3 n = new Vector3(-side, 0f, 0f);
                    p += n * penetration;
                    if (Collide(ref v, ref w, n, s.boardBounce, s.boardFriction, inertia))
                    {
                        if (t - lastBoardContact > 0.06f) r.boardTimes.Add(t);
                        lastBoardContact = t;
                    }
                }

                // floor
                if (p.y < Radius)
                {
                    p.y = Radius;
                    if (Collide(ref v, ref w, Vector3.up, s.floorBounce, s.floorFriction, inertia))
                    {
                        if (t - lastFloorContact > 0.06f) r.floorTimes.Add(t);
                        lastFloorContact = t;
                    }
                }

                // make detection: center drops through the rim plane inside the ring
                if (!r.made && prevY >= h.rimCenter.y && p.y < h.rimCenter.y)
                {
                    rel = p - h.rimCenter;
                    if (Mathf.Sqrt(rel.x * rel.x + rel.z * rel.z) < h.rimRadius - Radius * 0.6f)
                    {
                        r.made = true;
                        r.makeTime = t;
                        if (tracking) { r.hopApex.Add(apex); tracking = false; }
                    }
                }
                if (tracking) apex = Mathf.Max(apex, p.y - h.rimCenter.y);
                prevY = p.y;

                // orientation
                float wm = w.magnitude;
                if (wm > 1e-4f) q = Quaternion.AngleAxis(wm * dt * Mathf.Rad2Deg, w / wm) * q;

                if (record && step % sampleEvery == 0) r.pos.Add(p);
                if (record && step % sampleEvery == 0) r.rot.Add(q);
            }
            r.finalPos = p; r.finalVel = v; r.finalSpin = w;
            return r;
        }

        // Impulse response with Coulomb friction. Returns true if it was a real impact (approaching).
        static bool Collide(ref Vector3 v, ref Vector3 w, Vector3 n, float e, float mu, float inertia)
        {
            Vector3 rc = -n * Radius;                       // contact point relative to center
            Vector3 vc = v + Vector3.Cross(w, rc);           // velocity of the contact point
            float vn = Vector3.Dot(vc, n);
            if (vn >= 0f) return false;
            float jn = -(1f + e) * vn * Mass;
            Vector3 vt = vc - n * vn;
            float vtm = vt.magnitude;
            Vector3 impulse = n * jn;
            if (vtm > 1e-5f)
            {
                Vector3 tdir = vt / vtm;
                float k = InertiaK;
                float jStick = Mass * vtm * k / (1f + k);
                float jt = Mathf.Min(mu * jn, jStick);
                impulse -= tdir * jt;
                w += Vector3.Cross(rc, -tdir * jt) / inertia;
            }
            v += impulse / Mass;
            return vn < -0.05f;
        }

        // ------------------------------------------------------------------
        [Serializable]
        public class ShotGoal
        {
            public int rimTouches = 4;
            public bool allowBackboard = false;
            public float minFlightTime = 0.95f, maxFlightTime = 1.35f;      // release -> first rim touch
            public float minBounceTime = 1.2f, maxBounceTime = 2.8f;        // first touch -> drop
            public float minFirstHop = 0.35f;                               // the big first bounce (m above rim)
        }

        public static bool Matches(Result r, float releaseTime, ShotGoal g)
        {
            if (!r.made || r.rimTimes.Count != g.rimTouches) return false;
            if (!g.allowBackboard && r.boardTimes.Count > 0) return false;
            float flight = r.rimTimes[0] - releaseTime;
            if (flight < g.minFlightTime || flight > g.maxFlightTime) return false;
            float bounce = r.makeTime - r.rimTimes[0];
            if (bounce < g.minBounceTime || bounce > g.maxBounceTime) return false;
            if (r.hopApex.Count == 0 || r.hopApex[0] < g.minFirstHop) return false;
            foreach (float t in r.rimTimes) if (t > r.makeTime) return false;
            return true;
        }

        /// <summary>Random search over release speed / angle / aim / spin until the goal is met.</summary>
        public static bool Solve(Vector3 release, float releaseTime, Hoop h, Settings s, ShotGoal g, int seed, int maxTries,
                                 out Vector3 bestV, out Vector3 bestW, out int tries, Func<int, bool> keepGoing = null)
        {
            System.Random rng = new System.Random(seed);
            Vector3 toRim = h.rimCenter - release; toRim.y = 0f;
            float distH = toRim.magnitude;
            Vector3 dir = toRim / distH;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            Vector3 backspinAxis = Vector3.Cross(dir, Vector3.up);
            bestV = Vector3.zero; bestW = Vector3.zero;
            for (tries = 1; tries <= maxTries; tries++)
            {
                // aim at a point on the front half of the rim, with a flight time, then perturb
                float frontOffset = Lerp(rng, 0.12f, 0.30f);
                float sideOffset = Lerp(rng, -0.10f, 0.10f);
                float aimHeight = Lerp(rng, 0.10f, 0.20f);
                Vector3 aim = h.rimCenter - dir * frontOffset + side * sideOffset + Vector3.up * aimHeight;
                float T = Lerp(rng, 0.95f, 1.3f);
                Vector3 disp = aim - release;
                Vector3 v = disp / T + Vector3.up * (0.5f * s.gravity * T);
                v *= Lerp(rng, 1.0f, 1.06f);                              // drag makes it fall short
                float spin = Lerp(rng, 8f, 26f);                          // rad/s backspin (1.3 - 4 rev/s)
                Vector3 w = backspinAxis * spin + dir * Lerp(rng, -3f, 3f);

                if (keepGoing != null && tries % 100 == 0 && !keepGoing(tries)) return false;
                Result r = Simulate(release, v, w, releaseTime, T + 3.5f, h, s, 60f, false);
                if (Matches(r, releaseTime, g)) { bestV = v; bestW = w; return true; }
            }
            return false;
        }

        /// <summary>Finds the launch velocity that lands the ball on target after T seconds (with drag + spin).</summary>
        public static Vector3 SolveThrow(Vector3 from, Vector3 to, float T, Vector3 spin, Hoop h, Settings s)
        {
            Vector3 v = (to - from) / T + Vector3.up * (0.5f * s.gravity * T);
            for (int i = 0; i < 8; i++)
            {
                Result r = Simulate(from, v, spin, 0f, T, h, s, 60f, false);
                Vector3 err = to - r.finalPos;
                if (err.sqrMagnitude < 1e-6f) break;
                v += err / T;
            }
            return v;
        }

        static float Lerp(System.Random r, float a, float b) { return a + (b - a) * (float)r.NextDouble(); }
    }
}
