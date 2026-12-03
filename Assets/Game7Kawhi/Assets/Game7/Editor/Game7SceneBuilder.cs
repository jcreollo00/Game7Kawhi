using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Game7.EditorTools
{
    /// <summary>
    /// Menu: Game 7 > Build Game 7 Scene. Creates Assets/Game7/Scenes/Game7.unity with the
    /// template's XR rig, a light, and all the Game 7 objects, then adds it to the build.
    /// </summary>
    public static class Game7SceneBuilder
    {
        const string Root = "Assets/Game7";
        const string MatDir = Root + "/Materials";
        const string SceneDir = Root + "/Scenes";
        const string ScenePath = SceneDir + "/Game7.unity";

        [MenuItem("Game 7/Build Game 7 Scene (new scene)", false, 0)]
        public static void BuildNewScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(ScenePath) &&
                !EditorUtility.DisplayDialog("Game 7", "Game7.unity already exists. Rebuild it from scratch?\n(Your Inspector tweaks in that scene will be lost.)", "Rebuild", "Cancel"))
                return;

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            string rigNote = AddRig();
            AddLight();
            AddGame7();
            Directory.CreateDirectory(SceneDir);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuild(ScenePath);
            AssetDatabase.SaveAssets();
            EditorUtility.DisplayDialog("Game 7",
                "Scene built and saved to " + ScenePath + ".\n\n" + rigNote +
                "\n\nPress Play to watch. Keyboard: Space play/freeze, C speed, X/Z seats, 1-7 seats, V tabletop, R restart, arrows walk.",
                "Let's go");
        }

        [MenuItem("Game 7/Add Game 7 to the open scene", false, 1)]
        public static void AddToOpenScene()
        {
            if (GameObject.Find("Game7 Arena") != null)
            {
                EditorUtility.DisplayDialog("Game 7", "This scene already has a Game7 Arena.", "OK");
                return;
            }
            AddRig();
            if (!UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Any(l => l.type == LightType.Directional)) AddLight();
            AddGame7();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        [MenuItem("Game 7/Open Game 7 Scene", false, 2)]
        public static void OpenScene()
        {
            if (!File.Exists(ScenePath)) { BuildNewScene(); return; }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(ScenePath);
        }

        // ---------------------------------------------------------------
        static GameObject FindPrefab(params string[] names)
        {
            foreach (string name in names)
                foreach (string guid in AssetDatabase.FindAssets(name + " t:Prefab"))
                {
                    string p = AssetDatabase.GUIDToAssetPath(guid);
                    if (Path.GetFileNameWithoutExtension(p) == name) return AssetDatabase.LoadAssetAtPath<GameObject>(p);
                }
            return null;
        }

        static bool SceneHasRig()
        {
            return UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Any(m => m != null && m.GetType().Name == "XROrigin");
        }

        static string AddRig()
        {
            string note;
            if (SceneHasRig()) note = "Using the XR rig already in the scene.";
            else
            {
                GameObject prefab = FindPrefab("MR Interaction Setup", "XR Interaction Setup", "XR Origin (XR Rig)", "XR Origin (VR)", "XR Origin");
                if (prefab != null)
                {
                    GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                    go.transform.position = Vector3.zero;
                    note = "XR rig: added '" + prefab.name + "' from the template.";
                }
                else
                {
                    GameObject cam = new GameObject("Main Camera (no XR rig found)");
                    cam.tag = "MainCamera";
                    cam.AddComponent<Camera>();
                    cam.AddComponent<AudioListener>();
                    cam.transform.position = new Vector3(0, 1.6f, 0);
                    note = "WARNING: no XR rig prefab found, so a plain camera was added. Create the project from Unity Hub's 'Mixed Reality' or 'VR' template.";
                }
            }
            EnsureType("AR Session", "UnityEngine.XR.ARFoundation.ARSession, Unity.XR.ARFoundation");
            EnsureType("XR Interaction Manager", "UnityEngine.XR.Interaction.Toolkit.XRInteractionManager, Unity.XR.Interaction.Toolkit");
            if (Camera.main != null && Camera.main.GetComponent<AudioListener>() == null &&
                UnityEngine.Object.FindFirstObjectByType<AudioListener>() == null)
                Camera.main.gameObject.AddComponent<AudioListener>();
            return note;
        }

        static void EnsureType(string goName, string typeName)
        {
            Type t = Type.GetType(typeName);
            if (t == null) return;
            if (UnityEngine.Object.FindFirstObjectByType(t, FindObjectsInactive.Include) != null) return;
            new GameObject(goName, t);
        }

        static void AddLight()
        {
            GameObject lightGO = new GameObject("Arena Light");
            Light l = lightGO.AddComponent<Light>();
            l.type = LightType.Directional;
            l.intensity = 1.1f;
            l.color = new Color(1f, 0.96f, 0.9f);
            l.shadows = LightShadows.Hard;
            lightGO.transform.rotation = Quaternion.Euler(65f, -30f, 0f);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.33f, 0.34f, 0.38f);
            RenderSettings.fog = false;
        }

        static Material MakeMat(string name, string shader, bool instancing)
        {
            Directory.CreateDirectory(MatDir);
            string p = MatDir + "/" + name + ".mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null)
            {
                Shader sh = Shader.Find(shader);
                if (sh == null) { Debug.LogError("Game 7: shader not found: " + shader); return null; }
                m = new Material(sh);
                AssetDatabase.CreateAsset(m, p);
            }
            m.enableInstancing = instancing;
            EditorUtility.SetDirty(m);
            return m;
        }

        static void AddGame7()
        {
            // ---- core ----
            GameObject core = new GameObject("Game7");
            Game7Assets assets = core.AddComponent<Game7Assets>();
            assets.litBase = MakeMat("G7_Lit", "Universal Render Pipeline/Lit", true);
            assets.unlitBase = MakeMat("G7_Unlit", "Universal Render Pipeline/Unlit", true);
            assets.textBase = MakeMat("G7_Text", "Game7/Text", false);
            assets.fadeBase = MakeMat("G7_Fade", "Game7/Fade", false);
            Game7Director director = core.AddComponent<Game7Director>();
            Game7Audio audio = core.AddComponent<Game7Audio>();
            SeatManager seatsMgr = core.AddComponent<SeatManager>();

            new GameObject("Info Panel").AddComponent<InfoPanel>();

            GameObject safety = new GameObject("Safety Floor (invisible)");
            BoxCollider sf = safety.AddComponent<BoxCollider>();
            sf.center = new Vector3(0, -0.05f, 0);
            sf.size = new Vector3(200f, 0.1f, 200f);

            // ---- arena (everything in here scales for tabletop mode) ----
            GameObject arena = new GameObject("Game7 Arena");
            arena.AddComponent<ArenaBuilder>();

            GameObject castGO = Child("Cast", arena.transform);
            Game7Cast cast = castGO.AddComponent<Game7Cast>();
            cast.LoadDefaults();

            GameObject ballGO = Child("Ball", arena.transform);
            BallController ball = ballGO.AddComponent<BallController>();
            director.Ball = ball;

            GameObject seatsRoot = Child("Seats", arena.transform);
            List<Game7Seat> seats = new List<Game7Seat>();
            foreach (Game7Data.SeatDef def in Game7Data.DefaultSeats())
            {
                GameObject s = Child("Seat - " + def.name, seatsRoot.transform);
                s.transform.localPosition = def.pos;
                Game7Seat seat = s.AddComponent<Game7Seat>();
                seat.seatName = def.name;
                seat.blurb = def.blurb;
                seat.lookAt = def.look;
                seats.Add(seat);
            }

            GameObject crowdGO = Child("Crowd", arena.transform);
            CrowdRenderer crowd = crowdGO.AddComponent<CrowdRenderer>();
            crowd.keepClear = seats.Select(s => s.transform).ToArray();

            seatsMgr.seats = seats.ToArray();
            seatsMgr.arenaRoot = arena.transform;
            audio.arenaRoot = arena.transform;

            Selection.activeGameObject = arena;
        }

        static GameObject Child(string name, Transform parent)
        {
            GameObject g = new GameObject(name);
            g.transform.SetParent(parent, false);
            return g;
        }

        static void AddToBuild(string path)
        {
            List<EditorBuildSettingsScene> list = EditorBuildSettings.scenes.ToList();
            list.RemoveAll(s => s.path == path);
            foreach (EditorBuildSettingsScene s in list) s.enabled = false;
            list.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
