using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game7.EditorTools
{
    /// <summary>Game 7 > Bake Ball Physics: solves the four-bounce shot with real physics and saves it.</summary>
    public static class Game7BakeTool
    {
        const string BakePath = "Assets/Game7/ShotBake.asset";

        [MenuItem("Game 7/Bake Ball Physics (solve the 4-bounce shot)", false, 20)]
        public static void Bake()
        {
            BallController ball = Object.FindAnyObjectByType<BallController>();
            Game7Director director = Object.FindAnyObjectByType<Game7Director>();
            Game7Cast cast = Object.FindAnyObjectByType<Game7Cast>();
            if (ball == null || director == null || cast == null)
            {
                EditorUtility.DisplayDialog("Game 7", "Open the Game7 scene first.", "OK");
                return;
            }
            PlayerSpec shooter = cast.players.Find(p => p.isShooter);
            if (shooter == null) { EditorUtility.DisplayDialog("Game 7", "No player is marked 'Is Shooter' in the Cast.", "OK"); return; }

            Vector3 release = BallController.ReleasePoint(shooter, director.tRelease);
            BallPhysics.Hoop hoop = BallController.ShotHoopPhysics();
            float duration = Mathf.Max(4f, director.endTime - director.tRelease + 0.5f);
            bool found = false;
            Vector3 v = Vector3.zero, w = Vector3.zero;
            int seedUsed = 0, total = 0;
            try
            {
                for (int s = 0; s < 60 && !found; s++)
                {
                    int seed = ball.solveSeed + s;
                    int baseTotal = total;
                    bool cancelled = false;
                    found = BallPhysics.Solve(release, director.tRelease, hoop, ball.physics, ball.goal, seed, 4000,
                        out v, out w, out int tries, n =>
                        {
                            cancelled = EditorUtility.DisplayCancelableProgressBar("Game 7: solving the shot",
                                "Simulating shot " + (baseTotal + n) + " (looking for 4 rim touches and a make)", (s * 4000 + n) / 240000f);
                            return !cancelled;
                        });
                    total += tries;
                    if (cancelled) break;
                    if (found) seedUsed = seed;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            if (!found)
            {
                EditorUtility.DisplayDialog("Game 7", "No four-bounce solution found after " + total + " simulated shots.\n" +
                    "Try loosening the Goal on the Ball (e.g. widen Min/Max Bounce Time).", "OK");
                return;
            }

            BallPhysics.Result r = BallPhysics.Simulate(release, v, w, director.tRelease, duration, hoop, ball.physics, 240f, true);
            ShotBake asset = AssetDatabase.LoadAssetAtPath<ShotBake>(BakePath);
            if (asset == null)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(BakePath));
                asset = ScriptableObject.CreateInstance<ShotBake>();
                AssetDatabase.CreateAsset(asset, BakePath);
            }
            asset.Store(r, release, director.tRelease, v, w, seedUsed, ShotBake.SettingsKey(ball.physics, ball.goal));
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();

            ball.bake = asset;
            EditorUtility.SetDirty(ball);
            EditorSceneManager.MarkSceneDirty(ball.gameObject.scene);
            EditorSceneManager.SaveScene(ball.gameObject.scene);

            string rims = string.Join(", ", System.Array.ConvertAll(asset.rimTimes, t => (t - director.tRelease).ToString("0.00") + "s"));
            Debug.Log("Game 7: shot baked. Release speed " + v.magnitude.ToString("0.00") + " m/s, backspin " +
                      (w.magnitude / (2f * Mathf.PI)).ToString("0.0") + " rev/s, rim touches at " + rims +
                      ", drops at " + (asset.makeTime - director.tRelease).ToString("0.00") + "s after release (" + total + " shots simulated).");
        }
    }
}
