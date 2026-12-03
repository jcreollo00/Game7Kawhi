using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Spawns the ten players when Play starts. Edit their paths/poses in the Inspector
    /// (select "Cast" to see the paths drawn in the Scene view).
    /// </summary>
    public class Game7Cast : MonoBehaviour
    {
        public List<PlayerSpec> players = new List<PlayerSpec>();

        [NonSerialized] public List<PlayerFigure> figures = new List<PlayerFigure>();
        [NonSerialized] public PlayerFigure shooter;
        [NonSerialized] public PlayerFigure inbounder;

        void Awake()
        {
            if (players == null || players.Count == 0) LoadDefaults();
            foreach (PlayerSpec spec in players)
            {
                GameObject go = new GameObject(spec.displayName);
                go.transform.SetParent(transform, false);
                PlayerFigure f = go.AddComponent<PlayerFigure>();
                f.Init(spec);
                figures.Add(f);
                if (spec.isShooter) shooter = f;
                if (spec.isInbounder) inbounder = f;
            }
        }

        [ContextMenu("Reset to Game 7 defaults")]
        public void LoadDefaults()
        {
            players = Game7Data.DefaultPlayers();
        }

        void OnDrawGizmosSelected()
        {
            if (players == null) return;
            foreach (PlayerSpec s in players)
            {
                if (s.path == null || s.path.Count < 2) continue;
                Gizmos.color = s.team == Team.Toronto ? new Color(1f, 0.2f, 0.2f) : new Color(0.2f, 0.5f, 1f);
                if (s.isShooter) Gizmos.color = Color.yellow;
                float t0 = s.path[0].x, t1 = s.path[s.path.Count - 1].x;
                Vector3 prev = transform.TransformPoint(PlayerFigure.EvalPath(s.path, t0) + Vector3.up * 0.05f);
                for (int i = 1; i <= 60; i++)
                {
                    float t = Mathf.Lerp(t0, t1, i / 60f);
                    Vector3 p = transform.TransformPoint(PlayerFigure.EvalPath(s.path, t) + Vector3.up * 0.05f);
                    Gizmos.DrawLine(prev, p);
                    prev = p;
                }
                Gizmos.DrawWireSphere(transform.TransformPoint(PlayerFigure.EvalPath(s.path, t0)), 0.25f);
            }
        }
    }
}
