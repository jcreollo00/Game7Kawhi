using UnityEngine;

namespace Game7
{
    /// <summary>
    /// The timeline. T = seconds after the inbound pass. Everything (players, ball, crowd, sound)
    /// reads T, so pausing here is "bullet time": the world freezes but you can still walk around.
    /// </summary>
    public class Game7Director : MonoBehaviour
    {
        public static Game7Director I;

        [Header("Timeline (seconds after the inbound pass)")]
        public float introStart = -3f;
        public float tPass = 0.05f;
        public float tCatch = 0.45f;
        public float tGatherTarget = 3.0f;
        public float tRelease = 3.35f;
        public float gameClockAtCatch = 4.2f;
        public float endTime = 14f;

        [Header("Experience")]
        [Tooltip("Automatically freeze time when the clock hits 0.0 with the ball in the air.")]
        public bool freezeAtBuzzer = true;
        public float[] speeds = { 1f, 0.5f, 0.25f };

        public BallController Ball;

        public float T { get; private set; }
        public float PrevT { get; private set; }
        public float AnimTime { get; private set; }
        public bool Waiting { get; private set; } = true;
        public bool Paused { get; private set; }
        public bool Finished => T >= endTime - 0.001f;

        int speedIndex;
        bool frozeAtBuzzer;

        public float SpeedSetting => speeds[Mathf.Clamp(speedIndex, 0, speeds.Length - 1)];
        public float Speed => (Waiting || Paused) ? 0f : SpeedSetting;
        public float Clock => T < tCatch ? gameClockAtCatch : Mathf.Max(0f, gameClockAtCatch - (T - tCatch));
        public float BuzzerTime => tCatch + gameClockAtCatch;

        void Awake()
        {
            I = this;
            T = PrevT = introStart;
            if (Ball == null) Ball = FindFirstObjectByType<BallController>();
        }

        void Update()
        {
            if (G7Input.PlayPause)
            {
                if (Waiting) { Waiting = false; Paused = false; }
                else if (Finished) { Restart(); }
                else
                {
                    Paused = !Paused;
                    Say(Paused ? "Time frozen. Walk around the moment.\nPress A to continue." : "");
                }
            }
            if (G7Input.Speed)
            {
                speedIndex = (speedIndex + 1) % speeds.Length;
                Say("Speed " + SpeedSetting + "x" + (SpeedSetting < 1f ? "  (slow motion)" : ""));
            }
            if (G7Input.Restart) Restart();

            PrevT = T;
            float dt = Time.deltaTime;
            AnimTime += dt * (Waiting ? 1f : Speed);
            T = Mathf.Min(endTime, T + dt * Speed);

            if (freezeAtBuzzer && !frozeAtBuzzer && PrevT < BuzzerTime && T >= BuzzerTime)
            {
                T = BuzzerTime;
                Paused = true;
                frozeAtBuzzer = true;
                Say("0.0 on the clock, and the ball is still on the rim.\nTime is frozen, so walk around it.\nPress A to let it drop.");
            }
        }

        public void Restart()
        {
            T = PrevT = introStart;
            Waiting = false;
            Paused = false;
            frozeAtBuzzer = false;
            if (Ball != null) Ball.OnRestart();
            Say("Replay from the inbound.");
        }

        public bool Crossed(float t) { return PrevT < t && T >= t; }

        void Say(string msg)
        {
            if (InfoPanel.I != null) InfoPanel.I.Show(msg);
        }

        float MakeTime => Ball != null ? Ball.tMake : 99f;
        float FirstRim => (Ball != null && Ball.rimTimes.Count > 0) ? Ball.rimTimes[0] : 99f;

        /// <summary>How much the crowd is moving (0 = still, 1 = jumping).</summary>
        public float CrowdEnergy()
        {
            if (Waiting) return 0.45f;
            float t = T;
            if (t < tCatch) return 0.5f;
            if (t < tRelease) return Mathf.Lerp(0.5f, 0.85f, (t - tCatch) / (tRelease - tCatch));
            if (t < MakeTime) return 0.12f;               // everyone holds their breath
            return t < MakeTime + 5f ? 1f : 0.85f;
        }

        /// <summary>How loud the crowd is (0..1).</summary>
        public float CrowdLoudness()
        {
            if (Waiting) return 0.5f;
            float t = T;
            if (t < tCatch) return Mathf.Lerp(0.55f, 0.7f, Mathf.InverseLerp(introStart, tCatch, t));
            if (t < tRelease) return Mathf.Lerp(0.7f, 0.95f, (t - tCatch) / (tRelease - tCatch));
            if (t < FirstRim) return 0.95f;
            if (t < MakeTime) return Mathf.Lerp(0.5f, 0.3f, Mathf.InverseLerp(FirstRim, MakeTime, t)); // the hush
            return Mathf.Lerp(1f, 0.85f, Mathf.InverseLerp(MakeTime + 4f, MakeTime + 9f, t));
        }
    }
}
