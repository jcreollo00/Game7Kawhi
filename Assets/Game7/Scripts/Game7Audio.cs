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

        [Header("Arena atmosphere before you press Play and after the replay")]
        [Tooltip("Crowd level while waiting for Play and after the replay ends (the real game audio only covers the play itself).")]
        [Range(0f, 1f)] public float ambientCrowdVolume = 0.75f;
        [Tooltip("'Let's go Raptors!' chants, the organ, stomp-stomp-clap and whistles from the stands while you wait.")]
        public bool arenaChants = true;
        [Range(0f, 1f)] public float chantVolume = 0.85f;
        [Range(0f, 1f)] public float organVolume = 0.55f;

        [Range(0f, 1f)] public float masterVolume = 1f;
        public Transform arenaRoot;

        AudioSource[] crowd;
        AudioLowPassFilter[] lowPass;
        AudioSource ballSrc, buzzerSrc, heartSrc, uiSrc, gameSrc;
        AudioClip[] crowdClips;
        float crowdVol, nextBeat;
        bool wasFrozen, wasWaiting = true;

        // arena atmosphere
        AudioSource[] chantSrc;
        AudioSource organSrc;
        AudioClip chantClip, organClip, stompClip;
        AudioClip[] whistleClips;
        bool wasAmbient;
        int ambientStep, chantRepeats;
        float nextAmbientEvent, nextChant, nextWhistle, swell;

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

            // chants come from several parts of the bowl at once; the organ from the video board
            chantClip = Synth.Chant(41);
            organClip = Synth.OrganCharge();
            stompClip = Synth.StompClap();
            whistleClips = new[] { Synth.Whistle(1), Synth.Whistle(2), Synth.Whistle(3) };
            int[] chantAt = { 0, 2, 4, 7, 9 };
            chantSrc = new AudioSource[chantAt.Length];
            for (int i = 0; i < chantAt.Length; i++)
            {
                GameObject cg = new GameObject("Chant Audio " + i);
                cg.transform.SetParent(crowd[chantAt[i]].transform, false);
                AudioSource cs = cg.AddComponent<AudioSource>();
                cs.spatialBlend = 1f;
                cs.minDistance = 10f;
                cs.maxDistance = 110f;
                cs.rolloffMode = AudioRolloffMode.Logarithmic;
                cs.dopplerLevel = 0f;
                cs.spread = 140f;
                cs.playOnAwake = false;
                chantSrc[i] = cs;
            }
            organSrc = MakeSource("Organ Audio", bz.transform, 0.7f, 25f);
            organSrc.maxDistance = 140f;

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
            bool play = !d.Waiting && !d.Paused && !d.Finished && want >= 0f && want < gameAudio.length - 0.05f;
            gameSrc.volume = gameAudioVolume * masterVolume;
            if (play)
            {
                gameSrc.pitch = d.SpeedSetting;
                if (!gameSrc.isPlaying) { gameSrc.time = want; gameSrc.Play(); }
                else if (Mathf.Abs(gameSrc.time - want) > 0.12f) gameSrc.time = want;
            }
            else if (gameSrc.isPlaying) gameSrc.Pause();
        }

        /// <summary>
        /// While you wait (and after the replay): the bowl chants "Let's go Raptors!", the organ plays "Charge!",
        /// everyone does stomp-stomp-clap, and fans whistle. Stops the moment the play starts.
        /// </summary>
        void Atmosphere(bool ambient, bool finished)
        {
            if (!arenaChants || chantSrc == null) return;
            float now = Time.unscaledTime;
            if (ambient && !wasAmbient)
            {
                // just started waiting, or the replay just ended (the place erupts, then chants)
                ambientStep = 0;
                chantRepeats = 0;
                nextAmbientEvent = now + (finished ? 2.5f : 1.0f);
                nextWhistle = now + 1.5f;
                if (finished) swell = 1f;
            }
            if (!ambient && wasAmbient)
            {
                foreach (AudioSource s in chantSrc) s.Stop();
                organSrc.Stop();
                chantRepeats = 0;
            }
            wasAmbient = ambient;
            if (!ambient) return;

            // the next routine in the loop: chant x4, organ charge, stomp-stomp-clap, chant x3, organ ...
            if (now >= nextAmbientEvent && chantRepeats == 0)
            {
                switch (ambientStep % 4)
                {
                    case 0: chantRepeats = 4; nextChant = now; break;
                    case 1:
                        organSrc.PlayOneShot(organClip, organVolume * masterVolume);
                        nextAmbientEvent = now + organClip.length + 5f;
                        swell = Mathf.Max(swell, 0.7f);
                        break;
                    case 2:
                        foreach (AudioSource s in chantSrc) s.PlayOneShot(stompClip, chantVolume * 0.75f * masterVolume / chantSrc.Length * 2f);
                        nextAmbientEvent = now + stompClip.length + 4f;
                        break;
                    case 3: chantRepeats = 3; nextChant = now; break;
                }
                ambientStep++;
            }
            if (chantRepeats > 0 && now >= nextChant)
            {
                // every section chants together, each a hair late (sound travels across the arena)
                for (int i = 0; i < chantSrc.Length; i++)
                    if (!chantSrc[i].isPlaying || chantSrc[i].clip != chantClip)
                    {
                        chantSrc[i].clip = chantClip;
                        chantSrc[i].volume = chantVolume * masterVolume / chantSrc.Length * 2.2f;
                        chantSrc[i].PlayDelayed(i * 0.012f);
                    }
                    else { chantSrc[i].Stop(); chantSrc[i].PlayDelayed(i * 0.012f); }
                chantRepeats--;
                nextChant = now + chantClip.length;
                if (chantRepeats == 0) { nextAmbientEvent = now + chantClip.length + 4.5f; swell = 1f; }
            }
            if (now >= nextWhistle)
            {
                AudioSource s = crowd[Random.Range(0, crowd.Length)];
                s.PlayOneShot(whistleClips[Random.Range(0, whistleClips.Length)], Random.Range(0.25f, 0.5f) * masterVolume);
                nextWhistle = now + Random.Range(1.8f, 5f);
            }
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
            // Before Play and after the replay the real game audio isn't running, so the arena itself has to be loud.
            bool ambient = d.Waiting || d.Finished;
            swell = Mathf.MoveTowards(swell, 0f, dt * 0.35f);
            float L = d.CrowdLoudness();
            float vol = ambient
                ? ambientCrowdVolume * (0.8f + 0.2f * swell) * masterVolume
                : (frozen ? 0.3f : L) * masterVolume * (muteGeneratedCrowd ? 0f : generatedCrowdVolume);
            float pitch = frozen ? 0.6f : (d.Waiting ? 1f : Mathf.Clamp(d.SpeedSetting, 0.5f, 1f));
            float cutoff = ambient ? Mathf.Lerp(6000f, 11000f, swell)
                         : frozen ? 450f : Mathf.Lerp(1200f, 9000f, L) * (d.SpeedSetting < 0.99f ? 0.6f : 1f);
            crowdVol = Mathf.MoveTowards(crowdVol, vol, dt * 1.6f);
            for (int i = 0; i < crowd.Length; i++)
            {
                crowd[i].volume = crowdVol;
                crowd[i].pitch = pitch;
                lowPass[i].cutoffFrequency = Mathf.Lerp(lowPass[i].cutoffFrequency, cutoff, 1f - Mathf.Exp(-6f * dt));
            }

            Atmosphere(ambient, d.Finished);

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

        // ---------- helpers for crowd voices ----------
        /// <summary>Constant-peak band-pass (RBJ biquad), returns a new buffer.</summary>
        static float[] BandPass(float[] x, float fc, float q)
        {
            float w = 2f * Mathf.PI * fc / SR, al = Mathf.Sin(w) / (2f * q), cw = Mathf.Cos(w);
            float b0 = al, b2 = -al, a0 = 1f + al, a1 = -2f * cw, a2 = 1f - al;
            b0 /= a0; b2 /= a0; a1 /= a0; a2 /= a0;
            float[] y = new float[x.Length];
            float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                float o = b0 * x[i] + b2 * x2 - a1 * y1 - a2 * y2;
                x2 = x1; x1 = x[i]; y2 = y1; y1 = o;
                y[i] = o;
            }
            return y;
        }

        /// <summary>
        /// A whole section shouting one syllable: many slightly out-of-sync voices (men and women)
        /// through two vowel formants, plus breathy noise and optional consonant hiss.
        /// </summary>
        static void CrowdSyllable(float[] d, System.Random r, float start, float dur, float pitch, float f1, float f2,
                                  float attackNoise, float endHiss, int voices, float gain, float glide = 0f)
        {
            int n = d.Length;
            float[] src = new float[n];
            for (int v = 0; v < voices; v++)
            {
                float on = start + ((float)r.NextDouble() - 0.5f) * 0.07f;
                float len = dur * (0.85f + 0.3f * (float)r.NextDouble());
                float f0 = pitch * (v % 3 == 0 ? 1.85f : 1f) * (0.94f + 0.12f * (float)r.NextDouble());
                float ph = (float)r.NextDouble();
                int i0 = Mathf.Max(0, (int)(on * SR)), i1 = Mathf.Min(n, (int)((on + len + 0.1f) * SR));
                for (int i = i0; i < i1; i++)
                {
                    float t = i / (float)SR - on;
                    float env = Mathf.Clamp01(t / 0.035f) * Mathf.Clamp01((len - t) / 0.09f + 0.0f);
                    if (env <= 0f) continue;
                    float f = f0 * (1f + glide * (t / len)) * (1f + 0.012f * Mathf.Sin(6.283f * 5.5f * t + v));
                    ph += f / SR; ph -= Mathf.Floor(ph);
                    src[i] += (2f * ph - 1f) * env;                         // sawtooth: buzzy like a voice
                    src[i] += ((float)r.NextDouble() * 2f - 1f) * env * 0.35f; // breath
                }
            }
            float[] a = BandPass(src, f1, 2.2f), b = BandPass(src, f2, 3f), c = BandPass(src, 2700f, 4f);
            float k = gain / Mathf.Sqrt(voices);
            for (int i = 0; i < n; i++) d[i] += (a[i] + 0.7f * b[i] + 0.25f * c[i]) * k;
            // consonants: a hiss at the start ("t", "g", "r") and/or the end ("ts")
            if (attackNoise > 0f) Hiss(d, r, start - 0.02f, 0.05f, 3500f, attackNoise * gain * 0.6f);
            if (endHiss > 0f) Hiss(d, r, start + dur - 0.02f, 0.09f, 5500f, endHiss * gain * 0.6f);
        }

        static void Hiss(float[] d, System.Random r, float start, float dur, float fc, float gain)
        {
            int i0 = Mathf.Max(0, (int)(start * SR)), i1 = Mathf.Min(d.Length, (int)((start + dur) * SR));
            if (i1 <= i0) return;
            float[] w = new float[i1 - i0];
            for (int i = 0; i < w.Length; i++)
            {
                float u = i / (float)w.Length;
                w[i] = ((float)r.NextDouble() * 2f - 1f) * Mathf.Sin(Mathf.PI * u);
            }
            w = BandPass(w, fc, 1.2f);
            for (int i = 0; i < w.Length; i++) d[i0 + i] += w[i] * gain;
        }

        /// <summary>Thousands of hands clapping at once (a dense burst of slightly offset claps).</summary>
        static void CrowdClap(float[] d, System.Random r, float at, int hands, float gain)
        {
            int len = (int)(SR * 0.09f);
            for (int h = 0; h < hands; h++)
            {
                float on = at + ((float)r.NextDouble() - 0.5f) * 0.045f;
                int i0 = (int)(on * SR);
                float g = gain * (0.6f + 0.8f * (float)r.NextDouble());
                for (int i = 0; i < len; i++)
                {
                    int k = i0 + i;
                    if (k < 0 || k >= d.Length) continue;
                    float t = i / (float)SR;
                    d[k] += ((float)r.NextDouble() * 2f - 1f) * Mathf.Exp(-t / 0.012f) * g;
                }
            }
        }

        static void CrowdStomp(float[] d, System.Random r, float at, int feet, float gain)
        {
            int len = (int)(SR * 0.25f);
            for (int h = 0; h < feet; h++)
            {
                float on = at + ((float)r.NextDouble() - 0.5f) * 0.05f;
                int i0 = (int)(on * SR);
                float f = 48f + 18f * (float)r.NextDouble();
                for (int i = 0; i < len; i++)
                {
                    int k = i0 + i;
                    if (k < 0 || k >= d.Length) continue;
                    float t = i / (float)SR;
                    d[k] += (Mathf.Sin(6.283f * f * t * (1f - 0.6f * t)) * Mathf.Exp(-t / 0.07f)
                            + ((float)r.NextDouble() * 2f - 1f) * 0.25f * Mathf.Exp(-t / 0.015f)) * gain;
                }
            }
        }

        /// <summary>Big-room reverb tail so it sounds like 20,000 people under a roof.</summary>
        static void ArenaVerb(float[] d, float mix)
        {
            int[] delays = { (int)(SR * 0.0297f), (int)(SR * 0.0371f), (int)(SR * 0.0411f), (int)(SR * 0.0437f) };
            float[] o = new float[d.Length];
            foreach (int dl in delays)
            {
                float[] buf = new float[dl];
                int p = 0;
                for (int i = 0; i < d.Length; i++)
                {
                    float y = buf[p];
                    buf[p] = d[i] + y * 0.78f;
                    p = (p + 1) % dl;
                    o[i] += y;
                }
            }
            for (int i = 0; i < d.Length; i++) d[i] = d[i] * (1f - mix) + o[i] * 0.25f * mix;
        }

        static void FadeTail(float[] d, float seconds)
        {
            int k = Mathf.Min(d.Length, (int)(SR * seconds));
            for (int i = 0; i < k; i++) d[d.Length - 1 - i] *= i / (float)k;
        }

        // ---------- arena atmosphere ----------
        /// <summary>"LET'S - GO - RAP - TORS!" then clap clap, clap-clap-clap.</summary>
        public static AudioClip Chant(int seed)
        {
            System.Random r = new System.Random(seed);
            float[] d = new float[(int)(SR * 2.9f)];
            CrowdSyllable(d, r, 0.00f, 0.22f, 150f, 580f, 1750f, 0.3f, 0.7f, 26, 1f);         // LET'S
            CrowdSyllable(d, r, 0.36f, 0.30f, 150f, 480f, 880f, 0.4f, 0f, 26, 1f, -0.06f);    // GO
            CrowdSyllable(d, r, 0.80f, 0.20f, 178f, 760f, 1650f, 0.35f, 0f, 26, 1.05f);       // RAP
            CrowdSyllable(d, r, 1.04f, 0.40f, 160f, 560f, 950f, 0.7f, 0f, 26, 1f, -0.12f);    // TORS
            float[] claps = { 1.58f, 1.84f, 2.16f, 2.31f, 2.46f };
            foreach (float c in claps) CrowdClap(d, r, c, 60, 0.05f);
            ArenaVerb(d, 0.35f);
            FadeTail(d, 0.05f);
            Normalize(d, 0.85f);
            return Clip("Chant Lets Go Raptors", d);
        }

        /// <summary>The ballpark organ "Charge!" (a traditional bugle call), and the crowd yelling CHARGE! back.</summary>
        public static AudioClip OrganCharge()
        {
            System.Random r = new System.Random(5);
            float[] d = new float[(int)(SR * 3.4f)];
            float[,] notes = { { 0f, 0.15f, 392f }, { 0.18f, 0.15f, 523.3f }, { 0.36f, 0.15f, 659.3f }, { 0.54f, 0.28f, 784f },
                               { 0.9f, 0.14f, 659.3f }, { 1.08f, 0.75f, 784f } };
            float[] harm = { 1f, 0.6f, 0.38f, 0.3f, 0f, 0.15f, 0f, 0.12f };
            for (int k = 0; k < notes.GetLength(0); k++)
            {
                float on = notes[k, 0], len = notes[k, 1], f = notes[k, 2];
                int i0 = (int)(on * SR), i1 = Mathf.Min(d.Length, (int)((on + len + 0.08f) * SR));
                for (int i = i0; i < i1; i++)
                {
                    float t = i / (float)SR - on;
                    float env = Mathf.Clamp01(t / 0.01f) * Mathf.Clamp01((len - t) / 0.06f + 0.0f);
                    float trem = 1f + 0.12f * Mathf.Sin(6.283f * 6.5f * t);    // rotating-speaker wobble
                    float s = 0f;
                    for (int h = 0; h < harm.Length; h++)
                        if (harm[h] > 0f) s += harm[h] * Mathf.Sin(6.283f * f * (h + 1) * t * (1f + 0.003f * Mathf.Sin(6.283f * 6.5f * t)));
                    d[i] += s * env * trem * 0.3f;
                }
            }
            CrowdSyllable(d, r, 2.05f, 0.5f, 170f, 750f, 1250f, 0.9f, 0f, 30, 2.2f, -0.15f);   // CHARGE!
            ArenaVerb(d, 0.4f);
            FadeTail(d, 0.3f);
            Normalize(d, 0.85f);
            return Clip("Organ Charge", d);
        }

        /// <summary>Four bars of stomp, stomp, CLAP from the whole crowd.</summary>
        public static AudioClip StompClap()
        {
            System.Random r = new System.Random(17);
            float bar = 1.35f;
            float[] d = new float[(int)(SR * (bar * 4f + 0.6f))];
            for (int b = 0; b < 4; b++)
            {
                float t0 = b * bar;
                CrowdStomp(d, r, t0, 40, 0.04f);
                CrowdStomp(d, r, t0 + bar * 0.25f, 40, 0.04f);
                CrowdClap(d, r, t0 + bar * 0.5f, 70, 0.05f);
            }
            ArenaVerb(d, 0.4f);
            FadeTail(d, 0.4f);
            Normalize(d, 0.85f);
            return Clip("Stomp Stomp Clap", d);
        }

        /// <summary>A fan's two-finger whistle.</summary>
        public static AudioClip Whistle(int seed)
        {
            System.Random r = new System.Random(seed);
            float len = 0.7f + 0.5f * (float)r.NextDouble();
            float f0 = 1900f + 500f * (float)r.NextDouble(), up = 1.25f + 0.2f * (float)r.NextDouble();
            float[] d = new float[(int)(SR * len)];
            float ph = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float u = i / (float)d.Length, t = i / (float)SR;
                float f = f0 * (u < 0.3f ? Mathf.Lerp(1f, up, u / 0.3f) : Mathf.Lerp(up, up * 0.9f, (u - 0.3f) / 0.7f))
                        * (1f + 0.01f * Mathf.Sin(6.283f * 7f * t));
                ph += f / SR;
                float env = Mathf.Clamp01(u / 0.08f) * Mathf.Clamp01((1f - u) / 0.2f);
                d[i] = (Mathf.Sin(6.283f * ph) + ((float)r.NextDouble() * 2f - 1f) * 0.08f) * env;
            }
            ArenaVerb(d, 0.3f);
            Normalize(d, 0.6f);
            return Clip("Whistle" + seed, d);
        }

        // ---------- fan items ----------
        public static AudioClip Pop()
        {
            System.Random r = new System.Random(21);
            float[] d = new float[(int)(SR * 0.35f)];
            float lp = 0f, a = A(2500f);
            for (int i = 0; i < d.Length; i++)
            {
                float t = i / (float)SR;
                float w = (float)(r.NextDouble() * 2 - 1);
                lp += a * (w - lp);
                d[i] = w * Mathf.Exp(-t / 0.006f) + lp * Mathf.Exp(-t / 0.05f) * 0.8f
                     + Mathf.Sin(6.283f * 110f * t) * Mathf.Exp(-t / 0.04f) * 0.6f;
            }
            ArenaVerb(d, 0.25f);
            Normalize(d, 0.95f);
            return Clip("Balloon Pop", d);
        }

        public static AudioClip Squeak()
        {
            float[] d = new float[(int)(SR * 0.28f)];
            float ph = 0f;
            for (int i = 0; i < d.Length; i++)
            {
                float u = i / (float)d.Length, t = i / (float)SR;
                float f = Mathf.Lerp(650f, 980f, Mathf.Sin(Mathf.PI * u)) * (1f + 0.04f * Mathf.Sin(6.283f * 38f * t));
                ph += f / SR;
                float saw = 2f * (ph - Mathf.Floor(ph)) - 1f;
                float rub = 0.6f + 0.4f * Mathf.Abs(Mathf.Sin(6.283f * 31f * t));     // the rubbing stick-slip
                d[i] = (Mathf.Sin(6.283f * ph) * 0.6f + saw * 0.4f) * rub * Mathf.Sin(Mathf.PI * u);
            }
            Normalize(d, 0.5f);
            return Clip("Balloon Squeak", d);
        }

        public static AudioClip Crunch()
        {
            System.Random r = new System.Random(33);
            float[] d = new float[(int)(SR * 0.45f)];
            for (int c = 0; c < 9; c++)
            {
                float on = 0.02f + (float)r.NextDouble() * 0.38f, g = 0.4f + 0.6f * (float)r.NextDouble();
                int i0 = (int)(on * SR), len = (int)(SR * 0.025f);
                for (int i = 0; i < len && i0 + i < d.Length; i++)
                    d[i0 + i] += ((float)r.NextDouble() * 2f - 1f) * Mathf.Exp(-i / (SR * 0.006f)) * g;
            }
            d = BandPass(d, 3200f, 0.8f);
            Normalize(d, 0.7f);
            return Clip("Popcorn Crunch", d);
        }

        public static AudioClip Rustle()
        {
            System.Random r = new System.Random(44);
            float[] d = new float[(int)(SR * 0.5f)];
            for (int c = 0; c < 60; c++)
            {
                float on = (float)r.NextDouble() * 0.42f, g = 0.2f + 0.8f * (float)r.NextDouble();
                int i0 = (int)(on * SR), len = (int)(SR * 0.012f);
                for (int i = 0; i < len && i0 + i < d.Length; i++)
                    d[i0 + i] += ((float)r.NextDouble() * 2f - 1f) * Mathf.Exp(-i / (SR * 0.003f)) * g;
            }
            d = BandPass(d, 4500f, 0.7f);
            FadeTail(d, 0.1f);
            Normalize(d, 0.5f);
            return Clip("Popcorn Rustle", d);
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
