using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Spatial sound design. Everything is synthesized at startup so the project has no
    /// copyrighted audio, but you can drop real recordings into any slot (e.g. from freesound.org).
    ///  - 10 crowd emitters placed around the bowl (true 3D, so seats sound different)
    ///  - crowd swells on the drive, goes quiet during the bounces, explodes on the make
    ///  - dribbles, four rim clanks, swish and floor bounces come from the ball itself
    ///  - buzzer from the jumbotron, heartbeat during the bounces
    ///  - slow motion lowers pitch; bullet time muffles the arena (low-pass) with a whoosh
    /// </summary>
    public class Game7Audio : MonoBehaviour
    {
        [Header("Optional real recordings (leave empty to use generated sounds)")]
        public AudioClip crowdLoop;
        public AudioClip rimHit;
        public AudioClip swish;
        public AudioClip dribble;
        public AudioClip buzzer;
        public AudioClip heartbeat;
        public AudioClip whoosh;
        [Tooltip("Optional voice-over that plays when the user presses A to start.")]
        public AudioClip introNarration;

        [Header("Real game audio (synced to the replay)")]
        [Tooltip("The real broadcast / arena recording. It follows the timeline: pauses in bullet time, slows down in slow motion, restarts with the replay.")]
        public AudioClip gameAudio;
        [Tooltip("Seconds into the clip at the instant of the inbound pass (T = 0). Scrub the clip to find it.")]
        public float gameAudioAtInbound = 10f;
        [Range(0f, 1f)] public float gameAudioVolume = 1f;
        [Tooltip("Seconds the clip jumps ahead when the replay resumes after the buzzer freeze.")]
        public float gameAudioSkipAfterFreeze = 0.5f;
        [Tooltip("Turn off the generated crowd when the real audio already has the crowd in it.")]
        public bool muteGeneratedCrowd = false;
        [Tooltip("Volume of the generated crowd noise (1 = original level).")]
        [Range(0f, 1f)] public float generatedCrowdVolume = 0.35f;
        [Tooltip("Turn off generated dribble / rim / buzzer sounds if the real audio covers them.")]
        public bool muteGeneratedEffects = false;

        [Range(0f, 1f)] public float masterVolume = 1f;
        public Transform arenaRoot;

        AudioSource[] crowd;
        AudioLowPassFilter[] lowPass;
        AudioSource ballSrc, buzzerSrc, heartSrc, uiSrc, gameSrc;
        AudioClip[] crowdClips;
        float crowdVol, nextBeat;
        bool wasFrozen, wasWaiting = true;

        void Start()
        {
            Synth.SR = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            if (crowdLoop != null) crowdClips = new[] { crowdLoop };
            else crowdClips = new[] { Synth.Crowd(11), Synth.Crowd(23), Synth.Crowd(37) };
            if (rimHit == null) rimHit = Synth.Rim();
            if (swish == null) swish = Synth.Swish();
            if (dribble == null) dribble = Synth.Dribble();
            if (buzzer == null) buzzer = Synth.Buzzer();
            if (heartbeat == null) heartbeat = Synth.Heartbeat();
            if (whoosh == null) whoosh = Synth.Whoosh();

            if (arenaRoot == null && ArenaBuilder.I != null) arenaRoot = ArenaBuilder.I.transform;
            Transform parent = arenaRoot != null ? arenaRoot : transform;

            // crowd emitters around the bowl: 6 lower, 4 upper
            crowd = new AudioSource[10];
            lowPass = new AudioLowPassFilter[10];
            for (int i = 0; i < 10; i++)
            {
                bool upper = i >= 6;
                ArenaBuilder.Row r = ArenaBuilder.Rows()[upper ? ArenaBuilder.UpperRow(8) : ArenaBuilder.LowerRow(8)];
                var ring = ArenaBuilder.Ring(r.start, r.height + 1.5f, 8);
                int count = upper ? 4 : 6;
                int idx = (upper ? i - 6 : i) * ring.Count / count + (upper ? ring.Count / 8 : 0);
                GameObject go = new GameObject("Crowd Audio " + i);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = ring[idx % ring.Count];
                AudioSource s = go.AddComponent<AudioSource>();
                s.clip = crowdClips[i % crowdClips.Length];
                s.loop = true;
                s.spatialBlend = 1f;
                s.minDistance = 8f;
                s.maxDistance = 90f;
                s.rolloffMode = AudioRolloffMode.Logarithmic;
                s.dopplerLevel = 0f;
                s.spread = 120f;
                s.volume = 0f;
                s.Play();
                s.time = Random.Range(0f, s.clip.length * 0.9f);
                crowd[i] = s;
                lowPass[i] = go.AddComponent<AudioLowPassFilter>();
                lowPass[i].cutoffFrequency = 5000f;
            }

            Game7Director d = Game7Director.I;
            Transform ballT = (d != null && d.Ball != null) ? d.Ball.transform.Find("Basketball") : null;
            ballSrc = MakeSource("Ball Audio", ballT != null ? ballT : parent, 1f, 2f);

            GameObject bz = new GameObject("Buzzer Audio");
            bz.transform.SetParent(parent, false);
            bz.transform.localPosition = new Vector3(0, 13f, 0);
            buzzerSrc = bz.AddComponent<AudioSource>();
            buzzerSrc.spatialBlend = 0.6f;
            buzzerSrc.minDistance = 20f;
            buzzerSrc.maxDistance = 120f;
            buzzerSrc.dopplerLevel = 0f;

            heartSrc = MakeSource("Heartbeat Audio", transform, 0f, 1f);
            gameSrc = MakeSource("Game Audio (synced)", transform, 0f, 1f);
            gameSrc.clip = gameAudio;
            uiSrc = MakeSource("UI Audio", transform, 0f, 1f);
        }

        void SyncGameAudio(Game7Director d)
        {
            if (gameSrc == null) return;
            if (gameSrc.clip != gameAudio) { gameSrc.Stop(); gameSrc.clip = gameAudio; }
            if (gameAudio == null) return;
            float want = gameAudioAtInbound + d.T + (d.T > d.BuzzerTime ? gameAudioSkipAfterFreeze : 0f);
            bool play = !d.Waiting && !d.Paused && want >= 0f && want < gameAudio.length - 0.05f;
            gameSrc.volume = gameAudioVolume * masterVolume;
            if (play)
            {
                gameSrc.pitch = d.SpeedSetting;
                if (!gameSrc.isPlaying) { gameSrc.time = want; gameSrc.Play(); }
                else if (Mathf.Abs(gameSrc.time - want) > 0.12f) gameSrc.time = want;
            }
            else if (gameSrc.isPlaying) gameSrc.Pause();
        }

        AudioSource MakeSource(string name, Transform parent, float spatial, float minDist)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.spatialBlend = spatial;
            s.minDistance = minDist;
            s.maxDistance = 60f;
            s.dopplerLevel = 0f;
            s.playOnAwake = false;
            return s;
        }

        void LateUpdate()
        {
            Game7Director d = Game7Director.I;
            if (d == null || crowd == null) return;
            BallController b = d.Ball;
            float dt = Time.unscaledDeltaTime;

            // attach the ball sound to the ball once it exists
            if (b != null && (ballSrc.transform.parent == null || ballSrc.transform.parent.name != "Basketball"))
            {
                Transform bt = b.transform.Find("Basketball");
                if (bt != null) { ballSrc.transform.SetParent(bt, false); ballSrc.transform.localPosition = Vector3.zero; }
            }
            bool frozen = !d.Waiting && d.Paused;

            // ---- crowd bed ----
            float L = d.CrowdLoudness();
            float vol = (frozen ? 0.3f : L) * masterVolume * (muteGeneratedCrowd ? 0f : generatedCrowdVolume);
            float pitch = frozen ? 0.6f : (d.Waiting ? 1f : Mathf.Clamp(d.SpeedSetting, 0.5f, 1f));
            float cutoff = frozen ? 450f : Mathf.Lerp(1200f, 9000f, L) * (d.SpeedSetting < 0.99f ? 0.6f : 1f);
            crowdVol = Mathf.MoveTowards(crowdVol, vol, dt * 1.6f);
            for (int i = 0; i < crowd.Length; i++)
            {
                crowd[i].volume = crowdVol;
                crowd[i].pitch = pitch;
                lowPass[i].cutoffFrequency = Mathf.Lerp(lowPass[i].cutoffFrequency, cutoff, 1f - Mathf.Exp(-6f * dt));
            }

            // ---- one-shots tied to the timeline ----
            SyncGameAudio(d);

            float sfxPitch = Mathf.Clamp(d.SpeedSetting, 0.35f, 1f);
            float fx = muteGeneratedEffects ? 0f : 1f;
            ballSrc.pitch = sfxPitch;
            buzzerSrc.pitch = sfxPitch;
            if (b != null)
            {
                foreach (float t in b.dribbleTimes) if (d.Crossed(t)) ballSrc.PlayOneShot(dribble, 0.9f * masterVolume * fx);
                foreach (float t in b.rimTimes) if (d.Crossed(t)) ballSrc.PlayOneShot(rimHit, masterVolume * fx);
                if (d.Crossed(b.tMake)) ballSrc.PlayOneShot(swish, masterVolume * fx);
                foreach (float t in b.floorTimes) if (d.Crossed(t)) ballSrc.PlayOneShot(dribble, 0.6f * masterVolume * fx);
            }
            if (d.Crossed(d.BuzzerTime)) buzzerSrc.PlayOneShot(buzzer, 0.9f * masterVolume * fx);

            // ---- heartbeat while the ball is on the rim (and in bullet time) ----
            bool tense = frozen || (!d.Waiting && b != null && d.T > d.tRelease - 0.4f && d.T < b.tMake);
            if (tense && Time.unscaledTime >= nextBeat)
            {
                heartSrc.PlayOneShot(heartbeat, (frozen ? 0.9f : 0.6f) * masterVolume);
                float interval = frozen ? 0.95f : 0.75f / Mathf.Max(0.5f, d.SpeedSetting);
                nextBeat = Time.unscaledTime + interval;
            }

            // ---- whoosh when time freezes / unfreezes ----
            if (frozen != wasFrozen) { uiSrc.PlayOneShot(whoosh, 0.7f * masterVolume); wasFrozen = frozen; }

            // ---- optional narration on start ----
            if (wasWaiting && !d.Waiting && introNarration != null) uiSrc.PlayOneShot(introNarration, masterVolume);
            wasWaiting = d.Waiting;
        }
    }

    /// <summary>Procedural sound effects.</summary>
    public static class Synth
    {
        public static int SR = 44100;

        static AudioClip Clip(string n, float[] d)
        {
            AudioClip c = AudioClip.Create(n, d.Length, 1, SR, false);
            c.SetData(d, 0);
            return c;
        }

        static void Normalize(float[] d, float peak)
        {
            float m = 0f;
            for (int i = 0; i < d.Length; i++) m = Mathf.Max(m, Mathf.Abs(d[i]));
            if (m < 1e-6f) return;
            float k = peak / m;
            for (int i = 0; i < d.Length; i++) d[i] *= k;
        }

        static float A(float fc) { return 1f - Mathf.Exp(-2f * Mathf.PI * fc / SR); }

        /// <summary>Seamless crowd loop: band-passed pink noise + slow swells + "ooh" voices.</summary>
        public static AudioClip Crowd(int seed, float seconds = 6f)
        {
            System.Random r = new System.Random(seed);
            int n = (int)(SR * seconds);
            float[] d = new float[n];
            float b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0, lp = 0, hp = 0;
            float aLP = A(2600f), aHP = A(180f);
            float p0 = (float)r.NextDouble() * 6.28f, p1 = (float)r.NextDouble() * 6.28f, p2 = (float)r.NextDouble() * 6.28f;
            int voices = 7;
            float[] vf = new float[voices], vp = new float[voices], vr = new float[voices], vph = new float[voices];
            for (int v = 0; v < voices; v++)
            {
                vf[v] = 200f + (float)r.NextDouble() * 450f;
                vp[v] = (float)r.NextDouble() * 6.28f;
                vr[v] = 0.1f + (float)r.NextDouble() * 0.25f;
            }
            for (int i = 0; i < n; i++)
            {
                float w = (float)(r.NextDouble() * 2 - 1);
                b0 = 0.99886f * b0 + w * 0.0555179f; b1 = 0.99332f * b1 + w * 0.0750759f;
                b2 = 0.96900f * b2 + w * 0.1538520f; b3 = 0.86650f * b3 + w * 0.3104856f;
                b4 = 0.55000f * b4 + w * 0.5329522f; b5 = -0.7616f * b5 - w * 0.0168980f;
                float pink = b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362f;
                b6 = w * 0.115926f;
                lp += aLP * (pink - lp);
                hp += aHP * (lp - hp);
                float t = i / (float)SR;
                float am = 0.75f + 0.12f * Mathf.Sin(6.283f * 0.23f * t + p0) + 0.08f * Mathf.Sin(6.283f * 0.51f * t + p1)
                         + 0.05f * Mathf.Sin(6.283f * 1.3f * t + p2);
                float voice = 0f;
                for (int v = 0; v < voices; v++)
                {
                    vph[v] += 6.283f * (vf[v] * (1f + 0.02f * Mathf.Sin(6.283f * 5f * t + vp[v]))) / SR;
                    float env = Mathf.Max(0f, Mathf.Sin(6.283f * vr[v] * t + vp[v]));
                    voice += Mathf.Sin(vph[v]) * env * env * env;
                }
                d[i] = (lp - hp) * am + voice * 0.012f;
            }
            int xf = (int)(SR * 0.5f);
            float[] o = new float[n - xf];
            for (int i = 0; i < o.Length; i++)
            {
                if (i < xf) { float u = i / (float)xf; o[i] = d[i] * u + d[n - xf + i] * (1f - u); }
                else o[i] = d[i];
            }
            Normalize(o, 0.8f);
            return Clip("Crowd" + seed, o);
        }

        public static AudioClip Rim()
        {
            int n = (int)(SR * 0.7f);
            float[] d = new float[n];
            float[] f = { 480f, 1210f, 2230f, 3400f };
            float[] tau = { 0.25f, 0.12f, 0.08f, 0.05f };
            float[] amp = { 1f, 0.6f, 0.4f, 0.25f };
            System.Random r = new System.Random(3);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR, s = 0f;
                for (int k = 0; k < f.Length; k++) s += amp[k] * Mathf.Sin(6.283f * f[k] * t) * Mathf.Exp(-t / tau[k]);
                if (t < 0.006f) s += (float)(r.NextDouble() * 2 - 1) * (1f - t / 0.006f);
                d[i] = s;
            }
            Normalize(d, 0.9f);
            return Clip("RimClank", d);
        }

        public static AudioClip Swish()
        {
            int n = (int)(SR * 0.4f);
            float[] d = new float[n];
            System.Random r = new System.Random(5);
            float lp = 0f, a = A(1500f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float w = (float)(r.NextDouble() * 2 - 1);
                lp += a * (w - lp);
                float env = t < 0.05f ? t / 0.05f : Mathf.Exp(-(t - 0.05f) / 0.09f);
                d[i] = (w - lp) * env;
            }
            Normalize(d, 0.7f);
            return Clip("Swish", d);
        }

        public static AudioClip Dribble()
        {
            int n = (int)(SR * 0.22f);
            float[] d = new float[n];
            System.Random r = new System.Random(9);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                float s = Mathf.Sin(6.283f * 95f * t) * Mathf.Exp(-t / 0.05f) + 0.35f * Mathf.Sin(6.283f * 190f * t) * Mathf.Exp(-t / 0.03f);
                if (t < 0.004f) s += (float)(r.NextDouble() * 2 - 1) * 0.6f;
                d[i] = s;
            }
            Normalize(d, 0.9f);
            return Clip("Dribble", d);
        }

        public static AudioClip Buzzer()
        {
            int n = (int)(SR * 1.2f);
            float[] d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR, s = 0f;
                for (int k = 1; k <= 9; k += 2) s += Mathf.Sin(6.283f * 220f * k * t * (1f + 0.002f * k)) / k;
                float env = Mathf.Min(1f, t / 0.01f) * Mathf.Min(1f, (1.2f - t) / 0.05f);
                d[i] = s * env;
            }
            Normalize(d, 0.6f);
            return Clip("Buzzer", d);
        }

        static float Thump(float t)
        {
            if (t < 0f) return 0f;
            return Mathf.Sin(6.283f * 52f * t) * Mathf.Exp(-t / 0.06f) * (1f - Mathf.Exp(-t / 0.004f));
        }

        public static AudioClip Heartbeat()
        {
            int n = (int)(SR * 0.7f);
            float[] d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)SR;
                d[i] = Thump(t) + 0.7f * Thump(t - 0.26f);
            }
            Normalize(d, 0.9f);
            return Clip("Heartbeat", d);
        }

        public static AudioClip Whoosh()
        {
            int n = (int)(SR * 0.6f);
            float[] d = new float[n];
            System.Random r = new System.Random(13);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float fc = Mathf.Lerp(300f, 3000f, Mathf.Sin(Mathf.PI * u));
                lp += A(fc) * ((float)(r.NextDouble() * 2 - 1) - lp);
                d[i] = lp * Mathf.Sin(Mathf.PI * u);
            }
            Normalize(d, 0.6f);
            return Clip("Whoosh", d);
        }
    }
}
