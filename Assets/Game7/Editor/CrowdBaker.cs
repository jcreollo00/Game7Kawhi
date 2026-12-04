using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityMeshSimplifier;
using Object = UnityEngine.Object;

namespace Game7.EditorTools
{
    /// <summary>
    /// Game 7 > Bake Crowd Characters
    /// Dresses up characters from the ithappy pack (random outfits / hair / hats / accessories),
    /// adds the mascot, costumes and the Mixamo characters, plays the crowd animations on each,
    /// snapshots every pose into a simplified mesh, and saves it all to CrowdLibrary.asset.
    /// The crowd then draws them with GPU instancing (no skinned meshes at runtime).
    /// </summary>
    public static class CrowdBaker
    {
        const string LibPath = "Assets/Game7/CrowdLibrary.asset";
        const string IH = "Assets/ithappy/Creative_Characters_FREE/";
        static readonly string[] AnimPaths =
        {
            "Assets/Animations/Cheering.fbx", "Assets/Animations/Rallying.fbx",
            "Assets/Animations/Standing Fist Pump.fbx", "Assets/Animations/Cheering While Sitting.fbx"
        };
        static readonly string[] MixamoFans =
        {
            "Assets/Imported/Characters/Ch06_nonPBR.fbx", "Assets/Imported/Characters/The Boss.fbx",
            "Assets/Imported/Characters/Vanguard By T. Choonyung.fbx", "Assets/Imported/Characters/Ch14_nonPBR.fbx",
            "Assets/Imported/Characters/Ch25_nonPBR.fbx"
        };

        const int DressedFans = 10;          // random outfit combinations from the pack
        // Old settings (800 / 150 with very aggressive simplification) shredded fans into spikes.
        // Far fans must stay under CrowdRenderer.maxFarTriangles (350) or they fall back to block fans.
        const float TargetTriangles = 900f;  // per baked pose (near fans)
        const float LowTriangles = 250f;     // per baked pose (far fans)
        // Mixamo characters are very detailed (realistic faces, suits); at 900 triangles they still tear apart.
        // They get a bigger budget, which also keeps them out of the far rows (over maxFarTriangles).
        const float RealisticTriangles = 3000f;
        static float nearTarget = TargetTriangles, lowTarget = LowTriangles;
        static bool keepTangents = true;   // only fans whose materials use normal maps need tangents
        static int farLimit = 350;         // CrowdRenderer.maxFarTriangles: heavier "far" meshes are never drawn, so don't store them
        const float FanHeight = 1.72f;

        [MenuItem("Game 7/Bake Crowd Characters", false, 21)]
        public static void Bake()
        {
            try
            {
                EditorUtility.DisplayProgressBar("Game 7 crowd", "Preparing animations", 0f);
                List<(AnimationClip clip, bool seated)> clips = PrepareClips();
                if (clips.Count == 0) { EditorUtility.DisplayDialog("Game 7", "No crowd animations found in Assets/Animations.", "OK"); return; }

                CrowdLibrary lib = AssetDatabase.LoadAssetAtPath<CrowdLibrary>(LibPath);
                if (lib == null)
                {
                    lib = ScriptableObject.CreateInstance<CrowdLibrary>();
                    AssetDatabase.CreateAsset(lib, LibPath);
                }
                foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(LibPath))
                    if (o is Mesh || o is Texture2D || o is Material) Object.DestroyImmediate(o, true);
                recolorTex.Clear(); recolorMat.Clear(); readable.Clear();
                CrowdRenderer crowdForSettings = Object.FindAnyObjectByType<CrowdRenderer>();
                teamColors = crowdForSettings == null || crowdForSettings.raptorsColors;
                if (crowdForSettings != null) farLimit = crowdForSettings.maxFarTriangles;
                library = lib;
                lib.variants.Clear();

                List<(string name, Func<GameObject> make)> sources = new List<(string, Func<GameObject>)>();
                if (File.Exists(IH + "Prefabs/Base_Mesh.prefab"))
                {
                    for (int i = 0; i < DressedFans; i++)
                    {
                        int seed = 100 + i * 37;
                        sources.Add(("Fan " + (i + 1), () => DressUp(seed)));
                    }
                    foreach (string p in Directory.GetFiles(IH + "Prefabs/Mascots", "*.prefab").Concat(Directory.GetFiles(IH + "Prefabs/Costumes", "*.prefab")))
                    {
                        string path = p.Replace('\\', '/');
                        sources.Add((Path.GetFileNameWithoutExtension(path), () => FullBody(path)));
                    }
                }
                foreach (string p in MixamoFans)
                {
                    if (!File.Exists(p)) continue;
                    string path = p;
                    sources.Add((Path.GetFileNameWithoutExtension(path), () => (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path))));
                }

                for (int i = 0; i < sources.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("Game 7 crowd", "Baking " + sources[i].name, (float)i / sources.Count);
                    GameObject go = sources[i].make();
                    if (go == null) continue;
                    if (teamColors) ApplyTeamColors(go, i % 3, sources[i].name.StartsWith("Fan ") || sources[i].name.Contains("Mascot") || sources[i].name.Contains("Costume"));
                    try
                    {
                        // each fan gets one standing cheer (rotating through them) + the seated cheer
                        List<(AnimationClip clip, bool seated)> mine = new List<(AnimationClip, bool)>();
                        List<(AnimationClip clip, bool seated)> standing = clips.Where(c => !c.seated).ToList();
                        if (standing.Count > 0) mine.Add(standing[i % standing.Count]);
                        mine.AddRange(clips.Where(c => c.seated));
                        bool realistic = MixamoFans.Any(mp => Path.GetFileNameWithoutExtension(mp) == sources[i].name);
                        nearTarget = realistic ? RealisticTriangles : TargetTriangles;
                        lowTarget = realistic ? RealisticTriangles : LowTriangles;
                        CrowdLibrary.Variant v = BakeVariant(sources[i].name, go, mine, lib);
                        if (v != null) lib.variants.Add(v);
                    }
                    catch (Exception e) { Debug.LogWarning("Game 7 crowd: skipped " + sources[i].name + ": " + e.Message); }
                    finally { Object.DestroyImmediate(go); }
                }

                EditorUtility.SetDirty(lib);
                AssetDatabase.SaveAssets();

                CrowdRenderer crowd = Object.FindAnyObjectByType<CrowdRenderer>();
                if (crowd != null)
                {
                    crowd.characters = lib;
                    crowd.fanPrefabs = new GameObject[0];       // baked fans replace the expensive skinned ones
                    EditorUtility.SetDirty(crowd);
                    UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(crowd.gameObject.scene);
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(crowd.gameObject.scene);
                }
                int meshes = lib.variants.Sum(v => v.anims.Sum(a => a.frames.Length));
                Debug.Log("Game 7 crowd: baked " + lib.variants.Count + " fan characters, " + meshes + " pose meshes (~" +
                          (lib.variants.Count > 0 ? (int)lib.variants.Average(v => v.trianglesPerFan) : 0) + " triangles each).");
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // ---------------- animations ----------------
        static List<(AnimationClip, bool)> PrepareClips()
        {
            List<(AnimationClip, bool)> list = new List<(AnimationClip, bool)>();
            foreach (string p in AnimPaths)
            {
                ModelImporter imp = AssetImporter.GetAtPath(p) as ModelImporter;
                if (imp == null) continue;
                bool changed = false;
                if (imp.animationType != ModelImporterAnimationType.Human)
                {
                    imp.animationType = ModelImporterAnimationType.Human;
                    imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    changed = true;
                }
                ModelImporterClipAnimation[] defs = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
                foreach (ModelImporterClipAnimation c in defs)
                {
                    if (!c.loopTime || !c.lockRootPositionXZ || !c.lockRootHeightY || !c.lockRootRotation) changed = true;
                    c.loopTime = true;
                    c.lockRootRotation = true;
                    c.lockRootHeightY = true;
                    c.lockRootPositionXZ = true;
                    c.keepOriginalPositionY = true;
                }
                if (changed) { imp.clipAnimations = defs; imp.SaveAndReimport(); }
                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().FirstOrDefault(a => !a.name.StartsWith("__preview"));
                if (clip != null) list.Add((clip, p.Contains("Sitting")));
            }
            return list;
        }

        // ---------------- dressing up ithappy characters ----------------
        static List<string> Prefabs(string folder)
        {
            string dir = IH + "Prefabs/" + folder;
            if (!Directory.Exists(dir)) return new List<string>();
            return Directory.GetFiles(dir, "*.prefab").Select(f => f.Replace('\\', '/')).OrderBy(f => f).ToList();
        }

        static GameObject NewBase(out Dictionary<string, SkinnedMeshRenderer> slots, out Dictionary<string, Transform> bones)
        {
            GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(IH + "Prefabs/Base_Mesh.prefab"));
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            slots = new Dictionary<string, SkinnedMeshRenderer>();
            foreach (SkinnedMeshRenderer s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) slots[s.name] = s;
            bones = new Dictionary<string, Transform>();
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true)) if (!bones.ContainsKey(t.name)) bones[t.name] = t;
            foreach (KeyValuePair<string, SkinnedMeshRenderer> kv in slots)
                if (kv.Key != "Body" && kv.Key != "Faces") kv.Value.sharedMesh = null;
            return go;
        }

        static void Put(Dictionary<string, SkinnedMeshRenderer> slots, Dictionary<string, Transform> bones, string slot, string prefabPath)
        {
            if (string.IsNullOrEmpty(prefabPath) || !slots.ContainsKey(slot)) return;
            GameObject piece = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            SkinnedMeshRenderer src = piece != null ? piece.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            if (src == null || src.sharedMesh == null) return;
            SkinnedMeshRenderer dst = slots[slot];
            dst.sharedMesh = src.sharedMesh;
            dst.sharedMaterials = src.sharedMaterials;
            dst.bones = src.bones.Select(b => b != null && bones.ContainsKey(b.name) ? bones[b.name] : null).ToArray();
            if (src.rootBone != null && bones.ContainsKey(src.rootBone.name)) dst.rootBone = bones[src.rootBone.name];
            dst.enabled = true;
        }

        static string Pick(System.Random r, List<string> from) { return from.Count == 0 ? null : from[r.Next(from.Count)]; }

        static GameObject DressUp(int seed)
        {
            System.Random r = new System.Random(seed);
            GameObject go = NewBase(out Dictionary<string, SkinnedMeshRenderer> slots, out Dictionary<string, Transform> bones);
            List<string> faces = Prefabs("Faces");
            Put(slots, bones, "Faces", faces.FirstOrDefault(f => f.Contains("happy")) ?? Pick(r, faces));
            if (r.NextDouble() < 0.8) Put(slots, bones, "T_Shirt", Pick(r, Prefabs("Outfit")));
            if (r.NextDouble() < 0.5) Put(slots, bones, "Outerwear", Pick(r, Prefabs("Outwear")));
            Put(slots, bones, "Pants", Pick(r, r.NextDouble() < 0.75 ? Prefabs("Pants") : Prefabs("Shorts")));
            Put(slots, bones, "Shoes", Pick(r, Prefabs("Shoes")));
            double head = r.NextDouble();
            if (head < 0.45) Put(slots, bones, "Hairstyle", Pick(r, Prefabs("Hairstyle")));
            else if (head < 0.7) Put(slots, bones, "Hat", Pick(r, Prefabs("Hat Single")));
            else if (head < 0.85) Put(slots, bones, "Hairstyle", Pick(r, Prefabs("Hairstyle Single")));
            else { Put(slots, bones, "Hairstyle", Pick(r, Prefabs("Hairstyle"))); Put(slots, bones, "Hat", Pick(r, Prefabs("Hat"))); }
            if (r.NextDouble() < 0.25) Put(slots, bones, "Glasses", Pick(r, Prefabs("Glasses")));
            List<string> acc = Prefabs("Face Accessories");
            if (r.NextDouble() < 0.2) Put(slots, bones, "Mustache", Pick(r, acc.Where(a => a.Contains("Mustache")).ToList()));
            if (r.NextDouble() < 0.2) Put(slots, bones, "Accessories", Pick(r, acc.Where(a => !a.Contains("Mustache")).ToList()));
            if (r.NextDouble() < 0.15) Put(slots, bones, "Gloves", Pick(r, Prefabs("Gloves")));
            return go;
        }

        static GameObject FullBody(string prefabPath)
        {
            GameObject go = NewBase(out Dictionary<string, SkinnedMeshRenderer> slots, out Dictionary<string, Transform> bones);
            Put(slots, bones, "Full_body", prefabPath);
            if (slots.ContainsKey("Body")) slots["Body"].sharedMesh = null;
            if (prefabPath.Contains("Mascot") && slots.ContainsKey("Faces")) slots["Faces"].sharedMesh = null;
            return go;
        }

        // ---------------- baking ----------------
        static CrowdLibrary.Variant BakeVariant(string name, GameObject go, List<(AnimationClip clip, bool seated)> clips, CrowdLibrary lib)
        {
            Animator anim = go.GetComponentInChildren<Animator>();
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman)
            {
                Debug.LogWarning("Game 7 crowd: " + name + " has no Humanoid avatar, skipped.");
                return null;
            }
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.enabled = true;
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;

            SkinnedMeshRenderer[] smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Where(s => s.sharedMesh != null && s.enabled && s.gameObject.activeInHierarchy).ToArray();
            List<Material> mats = new List<Material>();
            foreach (SkinnedMeshRenderer s in smrs)
                foreach (Material m in s.sharedMaterials)
                    if (m != null && !mats.Contains(m)) mats.Add(m);
            foreach (Material m in mats) { m.enableInstancing = true; EditorUtility.SetDirty(m); }

            keepTangents = mats.Any(m => m.HasProperty("_BumpMap") && m.GetTexture("_BumpMap") != null);
            CrowdLibrary.Variant v = new CrowdLibrary.Variant { name = name, materials = mats.ToArray() };
            int tris = 0;
            foreach ((AnimationClip clip, bool seated) c in clips)
            {
                int count = Mathf.Clamp(Mathf.RoundToInt(c.clip.length * 2f), 5, 8);   // was 6-10; keeps CrowdLibrary.asset under GitHub's 100 MB limit
                CrowdLibrary.Anim a = new CrowdLibrary.Anim { name = c.clip.name, seated = c.seated, length = c.clip.length, frames = new Mesh[count], lowFrames = new Mesh[count] };
                PlayableGraph graph = PlayableGraph.Create("Game7 crowd bake");
                try
                {
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "out", anim);
                    AnimationClipPlayable cp = AnimationClipPlayable.Create(graph, c.clip);
                    cp.SetApplyFootIK(false);
                    output.SetSourcePlayable(cp);
                    for (int f = 0; f < count; f++)
                    {
                        cp.SetTime(c.clip.length * f / count);
                        graph.Evaluate(0f);
                        Mesh m = BakeFrame(go.transform, smrs, mats, nearTarget);
                        m.name = name + " " + (c.seated ? "Seated" : c.clip.name) + " " + f;
                        AssetDatabase.AddObjectToAsset(m, lib);
                        a.frames[f] = m;
                        if (f % 2 == 0)
                        {
                            Mesh low = BakeFrame(go.transform, smrs, mats, lowTarget);
                            if (TriCount(low) > farLimit)
                            {
                                // too heavy for the far rows: the crowd would never draw it, so don't store it
                                Object.DestroyImmediate(low);
                                a.lowFrames[f] = m;
                            }
                            else
                            {
                                low.name = m.name + " LOW";
                                AssetDatabase.AddObjectToAsset(low, lib);
                                a.lowFrames[f] = low;
                            }
                        }
                        else a.lowFrames[f] = a.lowFrames[f - 1];    // far fans animate at half rate (fewer draw calls)
                        tris = Mathf.Max(tris, TriCount(m));
                    }
                }
                finally { graph.Destroy(); }
                v.anims.Add(a);
            }
            // normalize height using the first standing pose
            CrowdLibrary.Anim stand = v.anims.FirstOrDefault(x => !x.seated) ?? v.anims[0];
            float h = stand.frames[0].bounds.max.y;
            v.scale = h > 0.2f ? FanHeight / h : 1f;
            v.trianglesPerFan = tris;
            SampleColors(v, stand.frames[0]);
            return v;
        }

        // ---------------- Raptors red / white / black ----------------
        static bool teamColors = true;
        static CrowdLibrary library;
        static readonly Dictionary<string, Texture2D> recolorTex = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Material> recolorMat = new Dictionary<string, Material>();
        static readonly Color TeamRed = new Color(0.78f, 0.05f, 0.11f), TeamBlack = new Color(0.07f, 0.07f, 0.08f), TeamWhite = new Color(0.94f, 0.94f, 0.94f);
        static readonly string[] ClothingSlots = { "T_Shirt", "Outerwear", "Pants", "Shoes", "Hat", "Gloves", "Full_body", "Accessories" };

        /// <summary>scheme 0 = mixed, 1 = mostly red, 2 = mostly black. ithappy: only clothing slots;
        /// Mixamo: whole texture but skin-like pixels are kept.</summary>
        static void ApplyTeamColors(GameObject go, int scheme, bool modular)
        {
            foreach (SkinnedMeshRenderer s in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s.sharedMesh == null) continue;
                if (modular && System.Array.IndexOf(ClothingSlots, s.name) < 0) continue;
                Material[] mats = s.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = Recolored(mats[i], scheme, !modular);
                s.sharedMaterials = mats;
            }
        }

        static Material Recolored(Material src, int scheme, bool keepSkin)
        {
            if (src == null) return null;
            Color tint = src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor") : Color.white;
            if (tint.a < 0.5f) return src;                                  // leave glass alone
            string key = src.GetHashCode() + "_" + scheme + "_" + keepSkin;
            if (recolorMat.TryGetValue(key, out Material m)) return m;
            Texture tex = src.HasProperty("_BaseMap") ? src.GetTexture("_BaseMap") : src.mainTexture;
            m = new Material(src) { name = src.name + " (Raptors " + scheme + ")" };
            if (tex != null)
            {
                Texture2D t = RecolorTexture(tex, scheme, keepSkin);
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
                m.mainTexture = t;
            }
            else
            {
                Color c = MapColor(tint, scheme, keepSkin);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            }
            if (m.HasProperty("_BaseColor") && tex != null) m.SetColor("_BaseColor", Color.white);
            m.enableInstancing = true;
            AssetDatabase.AddObjectToAsset(m, library);
            recolorMat[key] = m;
            return m;
        }

        static Texture2D RecolorTexture(Texture src, int scheme, bool keepSkin)
        {
            string key = src.GetHashCode() + "_" + scheme + "_" + keepSkin;
            if (recolorTex.TryGetValue(key, out Texture2D cached)) return cached;
            int w = Mathf.Min(1024, src.width), h = Mathf.Min(1024, src.height);
            RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = src.name + " Raptors " + scheme };
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Color[] px = t.GetPixels();
            for (int i = 0; i < px.Length; i++) { float a = px[i].a; Color c = MapColor(px[i], scheme, keepSkin); c.a = a; px[i] = c; }
            t.SetPixels(px);
            t.Apply(true);
            t.Compress(true);
            AssetDatabase.AddObjectToAsset(t, library);
            recolorTex[key] = t;
            return t;
        }

        static bool LooksLikeSkin(Color c)
        {
            Color.RGBToHSV(c, out float h, out float s, out float v);
            float deg = h * 360f;
            return deg >= 5f && deg <= 45f && s >= 0.18f && s <= 0.68f && v >= 0.25f && c.r > c.g && c.g > c.b;
        }

        static Color MapColor(Color c, int scheme, bool keepSkin)
        {
            if (keepSkin && LooksLikeSkin(c)) return c;
            float lum = 0.299f * c.r + 0.587f * c.g + 0.114f * c.b;
            float darkCut = scheme == 2 ? 0.5f : (scheme == 1 ? 0.25f : 0.33f);
            float lightCut = scheme == 1 ? 0.82f : (scheme == 2 ? 0.8f : 0.66f);
            Color baseC = lum < darkCut ? TeamBlack : (lum < lightCut ? TeamRed : TeamWhite);
            float shade = 0.85f + 0.3f * Mathf.Clamp01(lum);
            Color o = baseC * shade;
            o.a = 1f;
            return o;
        }

        // ---------------- colors for the block fans ----------------
        static readonly Dictionary<Texture, Texture2D> readable = new Dictionary<Texture, Texture2D>();

        static Texture2D Readable(Texture t)
        {
            if (t == null) return null;
            if (readable.TryGetValue(t, out Texture2D r) && r != null) return r;
            RenderTexture rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(t, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            r = new Texture2D(256, 256, TextureFormat.RGBA32, false);
            r.ReadPixels(new Rect(0, 0, 256, 256), 0, 0);
            r.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            readable[t] = r;
            return r;
        }

        static void SampleColors(CrowdLibrary.Variant v, Mesh m)
        {
            Vector3[] verts = m.vertices;
            Vector2[] uvs = m.uv;
            float top = m.bounds.max.y, bottom = m.bounds.min.y, h = Mathf.Max(0.01f, top - bottom);
            Color[] sum = new Color[3];
            float[] n = new float[3];
            for (int sub = 0; sub < m.subMeshCount && sub < v.materials.Length; sub++)
            {
                Material mat = v.materials[sub];
                if (mat == null) continue;
                Color tint = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;
                if (tint.a < 0.5f) continue;                                   // skip glass
                Texture tex = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : mat.mainTexture;
                Texture2D rt = Readable(tex);
                int[] tris = m.GetTriangles(sub);
                for (int i = 0; i < tris.Length; i += 3)
                {
                    int vi = tris[i];
                    float y = (verts[vi].y - bottom) / h;
                    int band = y < 0.45f ? 0 : (y < 0.8f ? 1 : 2);
                    Color c = tint;
                    if (rt != null && uvs != null && uvs.Length > vi) c *= rt.GetPixelBilinear(uvs[vi].x, uvs[vi].y);
                    sum[band] += c;
                    n[band] += 1f;
                }
            }
            Color fallback = new Color(0.5f, 0.5f, 0.5f);
            v.legsColor = n[0] > 0 ? sum[0] / n[0] : fallback;
            v.torsoColor = n[1] > 0 ? sum[1] / n[1] : fallback;
            v.headColor = n[2] > 0 ? sum[2] / n[2] : fallback;
            v.legsColor.a = v.torsoColor.a = v.headColor.a = 1f;
        }

        static int TriCount(Mesh m)
        {
            int t = 0;
            for (int i = 0; i < m.subMeshCount; i++) t += (int)m.GetIndexCount(i) / 3;
            return t;
        }

        /// <summary>
        /// Simplification that keeps shapes intact. The old settings grew the vertex link distance every pass
        /// (up to 2 cm) with aggressiveness up to 17, which welded vertices from different clothing shells
        /// together and produced spiky, shredded fans. Now the link distance stays tiny (only truly coincident
        /// vertices are joined), aggressiveness stays moderate, and folded-over triangles are prevented.
        /// </summary>
        static Mesh Simplify(Mesh source, float targetTris)
        {
            Mesh current = Object.Instantiate(source);
            for (int pass = 0; pass < 4 && TriCount(current) > targetTris * 1.2f; pass++)
            {
                SimplificationOptions o = SimplificationOptions.Default;
                o.PreserveBorderEdges = false;
                o.PreserveUVSeamEdges = false;
                o.PreserveUVFoldoverEdges = true;         // no flipped / stretched triangles
                o.PreserveSurfaceCurvature = false;
                o.EnableSmartLink = true;
                o.VertexLinkDistance = 0.0015f;           // fixed and tiny: never pull distant vertices together
                o.MaxIterationCount = 200;
                o.Agressiveness = 7 + pass;
                MeshSimplifier s = new MeshSimplifier { SimplificationOptions = o };
                s.Initialize(current);
                s.SimplifyMesh(Mathf.Clamp01(targetTris / TriCount(current)));
                Mesh next = s.ToMesh();
                Object.DestroyImmediate(current);
                current = next;
            }
            // drop vertex data the crowd never uses (smaller asset)
            if (!keepTangents) current.tangents = null;
            current.uv2 = null; current.uv3 = null; current.uv4 = null;
            current.uv5 = null; current.uv6 = null; current.uv7 = null; current.uv8 = null;
            current.colors32 = null;
            return current;
        }

        static Mesh BakeFrame(Transform root, SkinnedMeshRenderer[] smrs, List<Material> mats, float targetTris)
        {
            Dictionary<Material, List<CombineInstance>> per = new Dictionary<Material, List<CombineInstance>>();
            List<Mesh> temps = new List<Mesh>();
            Matrix4x4 toRoot = root.worldToLocalMatrix;
            foreach (SkinnedMeshRenderer s in smrs)
            {
                Mesh baked = new Mesh();
                s.BakeMesh(baked, true);
                temps.Add(baked);
                Matrix4x4 m = toRoot * Matrix4x4.TRS(s.transform.position, s.transform.rotation, Vector3.one);
                for (int sub = 0; sub < baked.subMeshCount; sub++)
                {
                    Material mat = s.sharedMaterials[Mathf.Min(sub, s.sharedMaterials.Length - 1)];
                    if (mat == null) continue;
                    if (!per.ContainsKey(mat)) per[mat] = new List<CombineInstance>();
                    per[mat].Add(new CombineInstance { mesh = baked, subMeshIndex = sub, transform = m });
                }
            }
            List<CombineInstance> parts = new List<CombineInstance>();
            foreach (Material mat in mats)
            {
                Mesh part = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                if (per.ContainsKey(mat)) part.CombineMeshes(per[mat].ToArray(), true, true);
                temps.Add(part);
                parts.Add(new CombineInstance { mesh = part, subMeshIndex = 0, transform = Matrix4x4.identity });
            }
            Mesh full = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            full.CombineMeshes(parts.ToArray(), false, false);
            temps.Add(full);

            Mesh result = Simplify(full, targetTris);
            result.RecalculateBounds();
            result.UploadMeshData(false);
            foreach (Mesh t in temps) Object.DestroyImmediate(t);
            return result;
        }
    }
}
