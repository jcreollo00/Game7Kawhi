using UnityEngine;

namespace Game7
{
    /// <summary>A viewpoint you can jump to. Move it in the Scene view; lookAt is in arena coordinates.</summary>
    public class Game7Seat : MonoBehaviour
    {
        public string seatName = "Seat";
        [TextArea] public string blurb;
        public Vector3 lookAt = new Vector3(12.75f, 3.05f, 0f);
        [Tooltip("Adds an invisible floor here so you don't fall (needed for seats in mid-air).")]
        public bool platform = true;
        [Tooltip("First-person seat: the view rides along inside Kawhi's head (his eyes) for the whole play.")]
        public bool followShooter = false;
        [Tooltip("First-person seat for any player: type their name exactly as in the Cast (e.g. Joel Embiid).")]
        public string followPlayer = "";

        void Awake()
        {
            if (!platform) return;
            GameObject p = new GameObject("Platform");
            p.transform.SetParent(transform, false);
            p.transform.localPosition = new Vector3(0, -0.05f, 0);
            BoxCollider bc = p.AddComponent<BoxCollider>();
            bc.size = new Vector3(1.4f, 0.1f, 1.4f);
        }

        public Vector3 LookWorld => transform.parent != null ? transform.parent.TransformPoint(lookAt) : lookAt;

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.9f, 1f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * 0.9f, new Vector3(0.6f, 1.8f, 0.6f));
            Gizmos.DrawLine(transform.position + Vector3.up * 1.6f, LookWorld);
        }
    }
}
