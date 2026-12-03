using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// A block of stadium seats for the crowd system. Use it with a premade stadium:
    /// drop one on each seating section, line the yellow gizmo up with the seats.
    /// Fans face this object's blue (+Z) arrow. Row 0 is at this object's position;
    /// later rows step back (-Z) and up.
    /// </summary>
    public class CrowdSection : MonoBehaviour
    {
        public int rows = 12;
        public int seatsPerRow = 24;
        public float seatWidth = 0.55f;
        public float rowDepth = 0.85f;
        public float rowRise = 0.45f;
        [Range(0f, 1f)] public float fill = 0.9f;
        [Tooltip("0.75 for seated fans, 1 for standing.")]
        public float heightScale = 1f;

        public void GetSeats(List<Vector3> positions, List<Vector3> forwards)
        {
            float half = (seatsPerRow - 1) * seatWidth * 0.5f;
            for (int r = 0; r < rows; r++)
                for (int s = 0; s < seatsPerRow; s++)
                {
                    Vector3 local = new Vector3(-half + s * seatWidth, r * rowRise, -r * rowDepth);
                    positions.Add(transform.TransformPoint(local));
                    forwards.Add(transform.forward);
                }
        }

        void OnDrawGizmos()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.9f, 0.2f);
            float w = seatsPerRow * seatWidth;
            for (int r = 0; r < rows; r++)
                Gizmos.DrawWireCube(new Vector3(0, r * rowRise + 0.8f * heightScale, -r * rowDepth), new Vector3(w, 1.6f * heightScale, 0.3f));
            Gizmos.DrawLine(Vector3.up, Vector3.up + Vector3.forward * 2f);
        }
    }
}
