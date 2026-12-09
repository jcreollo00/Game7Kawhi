using System.Text;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Floating panel that lazily follows your gaze: seat name, clock, playback state, controls.
    /// </summary>
    public class InfoPanel : MonoBehaviour
    {
        public float distance = 1.5f;
        public float below = 0.65f;
        public bool showHelp = true;
        [Tooltip("Shrink the panel away while the play is running so it doesn't cover the court. " +
                 "It comes back when paused, at the end, or when a message pops up.")]
        public bool hideWhilePlaying = true;
        float vis = 1f;
        float messageShownAt = -999f;
        const float LiveMessageSeconds = 2f;   // while the play runs, a message only holds the panel open this long
        Renderer[] rends;

        public static InfoPanel I;

        Transform cam, bg;
        TextMesh header, body;
        string message = "";
        float messageUntil;
        bool placed, following, autoHidHelp;
        readonly StringBuilder sb = new StringBuilder();

        void Awake() { I = this; }

        void Start()
        {
            GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
            q.name = "Panel Background";
            Destroy(q.GetComponent<Collider>());
            bg = q.transform;
            bg.SetParent(transform, false);
            bg.localPosition = new Vector3(0, 0, 0.01f);
            Renderer r = q.GetComponent<Renderer>();
            r.sharedMaterial = Game7Assets.Unlit(new Color(0.02f, 0.03f, 0.07f));
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            header = Game7Assets.Text(transform, "", new Vector3(-0.52f, 0.36f, -0.005f), 0.042f, new Color(1f, 0.82f, 0.3f), TextAnchor.UpperLeft);
            body = Game7Assets.Text(transform, "", new Vector3(-0.52f, 0.29f, -0.005f), 0.032f, Color.white, TextAnchor.UpperLeft);
            Show("Welcome to Game 7.\nPress A (or Space) to begin.", 1000f);
        }

        public void Show(string msg, float seconds = 6f)
        {
            message = msg ?? "";
            messageUntil = Time.unscaledTime + seconds;
            messageShownAt = Time.unscaledTime;
        }

        void LateUpdate()
        {
            if (cam == null) { if (Camera.main == null) return; cam = Camera.main.transform; }
            if (G7Input.Help) showHelp = !showHelp;

            Game7Director d = Game7Director.I;
            if (d != null && !d.Waiting && messageUntil > Time.unscaledTime + 100f) message = "";
            if (d != null && !d.Waiting && !autoHidHelp) { showHelp = false; autoHidHelp = true; }

            Follow();
            UpdateText(d);
            UpdateVisibility(d);
        }

        void UpdateVisibility(Game7Director d)
        {
            bool live = d != null && !d.Waiting && !d.Paused && !d.Finished;
            bool hasMessage = !string.IsNullOrEmpty(message) && Time.unscaledTime < messageUntil
                              && Time.unscaledTime - messageShownAt < LiveMessageSeconds;
            bool want = !hideWhilePlaying || !live || hasMessage || showHelp;
            vis = Mathf.MoveTowards(vis, want ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            float s = vis * vis * (3f - 2f * vis);
            transform.localScale = Vector3.one * Mathf.Max(0.001f, s);
            if (rends == null || rends.Length == 0) rends = GetComponentsInChildren<Renderer>(true);
            bool on = vis > 0.001f;
            foreach (Renderer r in rends) if (r != null && r.enabled != on) r.enabled = on;
        }

        void Follow()
        {
            Vector3 f = cam.forward; f.y = 0;
            if (f.sqrMagnitude < 1e-4f) f = Vector3.forward;
            f.Normalize();
            Vector3 target = cam.position + f * distance + Vector3.down * below;
            Vector3 toPanel = transform.position - cam.position; toPanel.y = 0;

            if (!placed || (transform.position - target).magnitude > 4f)
            {
                transform.position = target;
                placed = true;
                following = false;
            }
            else if (Vector3.Angle(toPanel, f) > 40f || Mathf.Abs(toPanel.magnitude - distance) > 0.8f || Mathf.Abs(transform.position.y - target.y) > 0.6f)
            {
                following = true;
            }
            if (following)
            {
                transform.position = Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-5f * Time.unscaledDeltaTime));
                if ((transform.position - target).sqrMagnitude < 0.0025f) following = false;
            }
            Vector3 look = transform.position - cam.position; look.y = 0;
            if (look.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(look);
        }

        void UpdateText(Game7Director d)
        {
            header.text = "GAME 7  |  MAY 12, 2019  |  TORONTO";
            sb.Clear();
            SeatManager sm = SeatManager.I;
            if (sm != null)
            {
                sb.Append("Seat: ").Append(sm.CurrentName).Append('\n');
                string blurb = sm.CurrentBlurb;
                if (!string.IsNullOrEmpty(blurb)) sb.Append(blurb).Append('\n');
            }
            if (d != null)
            {
                bool made = d.Ball != null && d.T >= d.Ball.tMake;
                sb.Append('\n');
                sb.Append("Clock ").Append(d.Clock.ToString("0.0"))
                  .Append("   |   TOR ").Append(made ? "92" : "90").Append("  PHI 90\n");
                if (d.Waiting) sb.Append("Ready: press A to start the final 4.2 seconds\n");
                else if (d.Finished) sb.Append("Replay over. Press A to watch again\n");
                else if (d.Paused) sb.Append("BULLET TIME: walk around the frozen moment\n");
                else sb.Append("Playing at ").Append(d.SpeedSetting).Append("x\n");
            }
            if (!string.IsNullOrEmpty(message) && Time.unscaledTime < messageUntil)
                sb.Append('\n').Append(message).Append('\n');

            if (showHelp)
            {
                sb.Append("\nA  play / freeze time       B  speed 1x / 0.5x / 0.25x\n");
                sb.Append("Y / X  next / previous seat   R-stick click  restart\n");
                sb.Append("L-stick click  tabletop (mixed reality) view\n");
                sb.Append("Grip  grab your balloon / popcorn   Trigger  pop it\n");
                sb.Append("Menu  hide this help\n");
            }
            else sb.Append("\nMenu  show controls");

            body.text = sb.ToString();
            int lines = 2;
            foreach (char c in body.text) if (c == '\n') lines++;
            float h = 0.12f + lines * 0.034f;
            bg.localScale = new Vector3(1.12f, h, 1f);
            bg.localPosition = new Vector3(0, 0.40f - h * 0.5f, 0.01f);
        }
    }
}
