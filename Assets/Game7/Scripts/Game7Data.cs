using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Default choreography of the final 4.2 seconds of Game 7, 2019 East semis (TOR 92, PHI 90).
    /// Times are seconds after the inbound pass. Court coords: Kawhi's basket at +X (12.75, 0).
    /// Positions are an approximation from the broadcast. Tweak them in the Inspector
    /// (Game7 Arena > Cast) while watching the real clip.
    /// </summary>
    public static class Game7Data
    {
        static List<Vector3> P(params float[] v)
        {
            List<Vector3> l = new List<Vector3>();
            for (int i = 0; i + 2 < v.Length; i += 3) l.Add(new Vector3(v[i], v[i + 1], v[i + 2]));
            return l;
        }

        static PlayerSpec Make(string name, int num, Team team, float h, Color skin, List<Vector3> path, params PoseSpec[] poses)
        {
            return new PlayerSpec
            {
                displayName = name, number = num, team = team, height = h, skin = skin,
                path = path, poses = new List<PoseSpec>(poses)
            };
        }

        static PlayerSpec Look(PlayerSpec p, float build, bool beard)
        {
            p.build = build;
            p.beard = beard;
            return p;
        }

        public static List<PlayerSpec> DefaultPlayers()
        {
            Color s1 = new Color(0.40f, 0.27f, 0.19f), s2 = new Color(0.33f, 0.22f, 0.16f),
                  s3 = new Color(0.50f, 0.34f, 0.24f), s4 = new Color(0.86f, 0.70f, 0.58f),
                  s5 = new Color(0.45f, 0.30f, 0.21f);
            List<PlayerSpec> list = new List<PlayerSpec>();

            // The ending, from the broadcast (ball drops at ~5.8 s): Kawhi squats in the corner watching the four
            // bounces, pops up and roars, gets mobbed by his teammates, then walks toward the bench. The 76ers stand
            // stunned (hands on heads, Embiid covers his face) and walk off toward their bench.
            // Kawhi's mob spot is around (12.05, -6.9).

            // ---------------- Toronto ----------------
            PlayerSpec kawhi = Make("Kawhi Leonard", 2, Team.Toronto, 2.01f, s1,
                P(0f, 5.6f, -0.6f,
                  0.3f, 6.0f, -1.4f,
                  0.45f, 6.3f, -2.0f,      // catch
                  1.2f, 7.6f, -3.0f,
                  2.0f, 9.3f, -4.3f,
                  2.85f, 10.9f, -5.25f,    // gather
                  3.05f, 11.3f, -5.4f,     // plant
                  3.75f, 11.05f, -6.0f,    // land the fadeaway
                  4.45f, 12.1f, -6.95f,    // drift to the corner and squat
                  6.3f, 12.1f, -6.95f,
                  7.2f, 12.05f, -6.9f,     // roar, then the mob
                  10.4f, 12.05f, -6.9f,
                  11.5f, 11.3f, -6.6f,     // walk toward the bench with everyone around him
                  13.5f, 9.6f, -6.9f,
                  16f, 7.6f, -7.6f,
                  20f, 5.6f, -8.3f),
                new PoseSpec(PoseKind.ArmsUp, 2.9f, 3.5f),
                new PoseSpec(PoseKind.Jump, 3.05f, 3.75f, 0.55f),
                new PoseSpec(PoseKind.Squat, 4.3f, 6.05f),
                new PoseSpec(PoseKind.Roar, 6.0f, 7.5f),
                new PoseSpec(PoseKind.Celebrate, 7.35f, 10.7f),
                new PoseSpec(PoseKind.Celebrate, 10.6f, 21f, 0.7f));
            kawhi.isShooter = true;
            kawhi.bodyStyle = BodyStyle.Simple;   // overridden by the assigned model
            list.Add(kawhi);

            PlayerSpec gasol = Make("Marc Gasol", 33, Team.Toronto, 2.16f, s4,
                P(0f, 6.2f, -8.1f,
                  0.6f, 6.2f, -8.1f,
                  1.5f, 7.0f, -6.8f,
                  3.0f, 8.0f, -6.3f,
                  6.0f, 8.2f, -6.3f,
                  7.45f, 12.65f, -7.45f,   // first one there
                  10.45f, 12.65f, -7.45f,
                  11.8f, 11.9f, -7.4f, 13.8f, 10.2f, -7.6f, 16.3f, 8.2f, -8.2f, 20f, 6.4f, -8.9f),
                new PoseSpec(PoseKind.ArmsUp, 0f, 0.15f),
                new PoseSpec(PoseKind.Celebrate, 6.0f, 7.3f, 0.8f),
                new PoseSpec(PoseKind.Mob, 7.35f, 10.5f),
                new PoseSpec(PoseKind.Celebrate, 10.4f, 21f));
            gasol.isInbounder = true;
            gasol.build = 0.95f;
            gasol.beard = true;
            gasol.hair = new Color(0.12f, 0.08f, 0.05f);
            list.Add(gasol);

            list.Add(Look(Make("Kyle Lowry", 7, Team.Toronto, 1.83f, s5,
                P(0f, 3.0f, 2.5f, 1.5f, 4.0f, 3.5f, 4f, 4.2f, 3.0f, 6.3f, 4.4f, 2.8f,
                  8.1f, 11.55f, -7.45f, 10.5f, 11.55f, -7.45f,
                  11.9f, 11.0f, -7.3f, 13.9f, 9.1f, -7.6f, 16.4f, 7.0f, -8.3f, 20f, 5.0f, -9.0f),
                new PoseSpec(PoseKind.Mob, 8.0f, 10.55f),
                new PoseSpec(PoseKind.Celebrate, 10.45f, 21f)), 0.75f, true));

            list.Add(Look(Make("Danny Green", 14, Team.Toronto, 1.98f, s3,
                P(0f, 11.8f, 6.3f, 4f, 12.0f, 6.6f, 6.3f, 12.0f, 6.5f,
                  8.2f, 12.6f, -6.3f, 10.5f, 12.6f, -6.3f,
                  11.7f, 11.9f, -6.1f, 13.7f, 10.3f, -6.3f, 16.2f, 8.3f, -6.9f, 20f, 6.4f, -7.6f),
                new PoseSpec(PoseKind.Mob, 8.1f, 10.55f),
                new PoseSpec(PoseKind.Celebrate, 10.45f, 21f)), 0.35f, true));

            list.Add(Look(Make("Pascal Siakam", 43, Team.Toronto, 2.06f, s2,
                P(0f, 9.5f, 1.5f, 1.0f, 9.0f, 2.2f, 2.5f, 10.5f, 1.8f, 6.3f, 10.8f, 1.5f,
                  7.7f, 11.45f, -6.5f, 10.5f, 11.45f, -6.5f,
                  11.6f, 10.7f, -6.0f, 13.6f, 9.2f, -6.2f, 16.1f, 7.2f, -6.9f, 20f, 5.2f, -7.5f),
                new PoseSpec(PoseKind.Celebrate, 5.95f, 6.4f, 0.6f),
                new PoseSpec(PoseKind.Mob, 7.6f, 10.55f),
                new PoseSpec(PoseKind.Celebrate, 10.45f, 21f)), 0.45f, false));

            // ---------------- Philadelphia ----------------
            list.Add(Look(Make("Ben Simmons", 25, Team.Philadelphia, 2.08f, s3,
                P(0f, 6.1f, -1.3f, 0.45f, 6.6f, -2.6f, 1.2f, 7.7f, -3.5f, 2.0f, 9.2f, -4.7f, 2.85f, 10.4f, -5.0f,
                  3.4f, 10.5f, -5.1f, 7.0f, 10.4f, -5.0f,
                  8.0f, 9.4f, -4.4f, 11f, 6.0f, -3.9f, 15f, 1.5f, -5.2f, 19f, -2.5f, -7.6f, 23f, -5.5f, -9.8f),
                new PoseSpec(PoseKind.ArmsUp, 3.05f, 3.4f, 0.6f),
                new PoseSpec(PoseKind.HandsOnHead, 6.0f, 8.7f),
                new PoseSpec(PoseKind.HeadDown, 6.1f, 25f)), 0.6f, false));

            list.Add(Look(Make("Joel Embiid", 21, Team.Philadelphia, 2.13f, s2,
                P(0f, 9.6f, -1.0f, 1.5f, 10.2f, -2.5f, 2.6f, 11.4f, -4.5f, 3.05f, 11.55f, -4.6f, 3.8f, 11.55f, -4.6f,
                  4.8f, 11.9f, -3.5f, 7.2f, 12.0f, -3.0f,
                  8.4f, 11.0f, -2.5f, 12f, 7.0f, -3.2f, 16f, 3.0f, -5.2f, 20f, -1.0f, -7.6f, 24f, -4.5f, -9.6f),
                new PoseSpec(PoseKind.ArmsUp, 3.0f, 3.9f),
                new PoseSpec(PoseKind.Jump, 3.1f, 3.85f, 0.7f),
                new PoseSpec(PoseKind.HandsOnHead, 5.95f, 7.1f),
                new PoseSpec(PoseKind.CoverFace, 7.0f, 25f),
                new PoseSpec(PoseKind.HeadDown, 6.0f, 25f)), 1f, true));

            list.Add(Look(Make("Jimmy Butler", 23, Team.Philadelphia, 2.01f, s5,
                P(0f, 3.6f, 1.9f, 4f, 4.8f, 2.4f, 7.6f, 5.0f, 2.4f,
                  9.5f, 4.2f, 1.2f, 13f, 1.5f, -2.0f, 17f, -1.5f, -5.6f, 21f, -4.5f, -8.6f),
                new PoseSpec(PoseKind.HandsOnHips, 6.1f, 9.6f),
                new PoseSpec(PoseKind.HeadDown, 6.4f, 25f)), 0.6f, true));

            list.Add(Look(Make("Tobias Harris", 12, Team.Philadelphia, 2.06f, s3,
                P(0f, 11.3f, 5.6f, 8.3f, 11.4f, 5.8f,
                  10f, 10.0f, 4.6f, 14f, 6.0f, 2.0f, 18f, 2.0f, -2.0f, 22f, -2.0f, -6.0f),
                new PoseSpec(PoseKind.Squat, 6.2f, 8.2f, 0.75f),        // drops to a crouch in disbelief
                new PoseSpec(PoseKind.HeadDown, 6.1f, 25f)), 0.55f, true));

            list.Add(Look(Make("JJ Redick", 17, Team.Philadelphia, 1.93f, s4,
                P(0f, 8.8f, 1.0f, 2.5f, 9.9f, 1.3f, 7.8f, 10.1f, 1.1f,
                  9.5f, 9.0f, 0.4f, 13f, 5.5f, -1.5f, 17f, 1.5f, -4.5f, 21f, -2.5f, -7.5f),
                new PoseSpec(PoseKind.HandsOnHead, 6.1f, 8.1f),
                new PoseSpec(PoseKind.HeadDown, 6.2f, 25f)), 0.3f, true));

            return list;
        }

        public struct SeatDef
        {
            public string name, blurb;
            public Vector3 pos, look;
        }

        public static List<SeatDef> DefaultSeats()
        {
            return new List<SeatDef>
            {
                new SeatDef { name = "Baseline courtside", blurb = "Steps from the corner where Kawhi\ncrouched to watch the bounces.",
                              pos = new Vector3(14.9f, 0f, -6.3f), look = new Vector3(11.3f, 1.6f, -5.3f) },
                new SeatDef { name = "Raptors bench", blurb = "Stand behind the team as the\nshot goes up.",
                              pos = new Vector3(5.0f, 0f, -9.9f), look = new Vector3(11.5f, 1.8f, -5.0f) },
                new SeatDef { name = "Lower bowl, behind the shot", blurb = "A season-ticket view of the\nwhole play.",
                              pos = ArenaBuilder.SidePoint(ArenaBuilder.LowerRow(8), 12.3f, -1f), look = new Vector3(12.0f, 2.5f, -3.5f) },
                new SeatDef { name = "Behind the basket", blurb = "Watch the ball come right\ntoward you.",
                              pos = ArenaBuilder.EndPoint(ArenaBuilder.LowerRow(4), -3.6f, 1f), look = new Vector3(11.3f, 2.5f, -5.0f) },
                new SeatDef { name = "300 level, upper deck", blurb = "Hear 20,000 people go silent,\nthen explode.",
                              pos = ArenaBuilder.SidePoint(ArenaBuilder.UpperRow(9), 7.0f, 1f), look = new Vector3(11.5f, 1.0f, -3.0f) },
                new SeatDef { name = "On the floor, beside Kawhi", blurb = "The players run right past you.",
                              pos = new Vector3(9.8f, 0f, -7.3f), look = new Vector3(12.75f, 2.5f, 0f) },
                new SeatDef { name = "Above the rim", blurb = "Float over the rim for all\nfour bounces.",
                              pos = new Vector3(11.9f, 2.3f, 1.7f), look = new Vector3(12.75f, 3.05f, 0f) },
            };
        }
    }
}
