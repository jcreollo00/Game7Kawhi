using UnityEngine;

namespace Game7
{
    /// <summary>
    /// The solved shot, saved as an asset so it plays back identically on every device.
    /// Made by: Game 7 > Bake Ball Physics.
    /// </summary>
    public class ShotBake : ScriptableObject
    {
        public Vector3 releasePoint;
        public float releaseTime;
        public Vector3 launchVelocity;
        public Vector3 launchSpin;
        public int seed;
        public string settingsJson;

        public float sampleRate;
        public float startTime;
        public Vector3[] pos;
        public Quaternion[] rot;
        public float[] rimTimes;
        public float[] boardTimes;
        public float[] floorTimes;
        public float[] hopApex;
        public float makeTime;

        public static string SettingsKey(BallPhysics.Settings s, BallPhysics.ShotGoal g)
        {
            return JsonUtility.ToJson(s) + "|" + JsonUtility.ToJson(g);
        }

        public bool Matches(Vector3 release, float tRelease, string key)
        {
            return pos != null && pos.Length > 1 && (releasePoint - release).magnitude < 0.03f &&
                   Mathf.Abs(releaseTime - tRelease) < 0.005f && settingsJson == key;
        }

        public void Store(BallPhysics.Result r, Vector3 release, float tRelease, Vector3 v0, Vector3 w0, int seedUsed, string key)
        {
            releasePoint = release; releaseTime = tRelease; launchVelocity = v0; launchSpin = w0; seed = seedUsed; settingsJson = key;
            sampleRate = r.sampleRate; startTime = r.startTime;
            pos = r.pos.ToArray(); rot = r.rot.ToArray();
            rimTimes = r.rimTimes.ToArray(); boardTimes = r.boardTimes.ToArray(); floorTimes = r.floorTimes.ToArray();
            hopApex = r.hopApex.ToArray(); makeTime = r.makeTime;
        }

        public BallPhysics.Result ToResult()
        {
            BallPhysics.Result r = new BallPhysics.Result { sampleRate = sampleRate, startTime = startTime, makeTime = makeTime, made = makeTime > 0f };
            r.pos.AddRange(pos); r.rot.AddRange(rot);
            r.rimTimes.AddRange(rimTimes); r.boardTimes.AddRange(boardTimes); r.floorTimes.AddRange(floorTimes);
            if (hopApex != null) r.hopApex.AddRange(hopApex);
            return r;
        }
    }
}
