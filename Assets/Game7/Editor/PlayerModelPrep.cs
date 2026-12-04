using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityMeshSimplifier;

namespace Game7.EditorTools
{
    /// <summary>
    /// Game 7 > Prepare Player Models
    /// Turns the downloaded character models into Quest-friendly player prefabs in Assets/Game7/Players:
    ///   - Humanoid rig, textures wired into URP Lit materials (hair/eyelash opacity merged into alpha)
    ///   - meshes simplified to a per-player triangle budget (bone weights are kept, so they still pose)
    ///   - Doctor Doom (shipped without textures) gets painted by body region: steel armor, green tunic/cloak, gold belt
    /// Then assigns the prefabs to the players on the Cast (Doom = Kawhi, Herbert/Ch32 = his defenders).
    /// </summary>
    public static class PlayerModelPrep
    {
        const string OutDir = "Assets/Game7/Players";
        const string Skins = "Assets/Characters : Skins/";
        const string Imported = "Assets/Imported/Characters/";

        class Entry
        {
            public string name, source; public int targetTris;
            public Entry(string n, string s, int t) { name = n; source = s; targetTris = t; }
        }

        static readonly Entry[] Entries =
        {
            new Entry("Doom",     Skins + "doctor doom.fbx", 30000),
            new Entry("Herbert",  Skins + "commission-mr--john-herbert-family-guy-realistic/source/Commission Mr_ John Herbert Family Guy Realistic 1_0.fbx", 26000),
            new Entry("Ch32",     Skins + "Ch32_nonPBR.fbx", 18000),
            new Entry("Ch06",     Imported + "Ch06_nonPBR.fbx", 18000),
            new Entry("Ch14",     Imported + "Ch14_nonPBR.fbx", 18000),
            new Entry("Ch25",     Imported + "Ch25_nonPBR.fbx", 18000),
            new Entry("Vanguard", Imported + "Vanguard By T. Choonyung.fbx", 18000),
            new Entry("The Boss", Imported + "The Boss.fbx", 18000),
        };

        // player (by last name) -> prefab
        static readonly Dictionary<string, string> Casting = new Dictionary<string, string>
        {
            { "Leonard", "Doom" },
            { "Simmons", "Herbert" },
            { "Embiid", "Ch32" },
            { "Gasol", "Ch06" },
            { "Lowry", "Ch14" },
            { "Green", "Ch25" },
            { "Siakam", "Vanguard" },
            { "Butler", "The Boss" },
            { "Harris", "Ch14" },
            { "Redick", "Ch25" },
        };

        [MenuItem("Game 7/Prepare Player Models (Doom, Herbert, Ch32 + team)")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Game7: stop Play mode first."); return; }
            Directory.CreateDirectory(OutDir);
            Directory.CreateDirectory(OutDir + "/Meshes");
            Directory.CreateDirectory(OutDir + "/Materials");
            Directory.CreateDirectory(OutDir + "/Textures");

            var made = new Dictionary<string, GameObject>();
            try
            {
                for (int i = 0; i < Entries.Length; i++)
                {
                    Entry e = Entries[i];
                    EditorUtility.DisplayProgressBar("Game 7 players", e.name, (float)i / Entries.Length);
                    GameObject p = Build(e);
                    if (p != null) made[e.name] = p;
                }
            }
            finally { EditorUtility.ClearProgressBar(); }

            AssignToCast(made);
            AssetDatabase.SaveAssets();
            Debug.Log("Game7: player models ready (" + made.Count + " prefabs in " + OutDir + ").");
        }

        // ---------------------------------------------------------------- build one prefab
        static GameObject Build(Entry e)
        {
            var imp = AssetImporter.GetAtPath(e.source) as ModelImporter;
            if (imp == null) { Debug.LogWarning("Game7: missing model " + e.source); return null; }
            if (imp.animationType != ModelImporterAnimationType.Human)
            {
                imp.animationType = ModelImporterAnimationType.Human;
                imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                imp.SaveAndReimport();
            }
            PrepareTextures(Path.GetDirectoryName(e.source));

            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(e.source);
            Animator srcAnim = src.GetComponent<Animator>();
            if (srcAnim == null || srcAnim.avatar == null || !srcAnim.avatar.isHuman)
            {
                Debug.LogWarning("Game7: " + e.name + " has no valid Humanoid avatar; skipped.");
                return null;
            }

            GameObject go = Object.Instantiate(src);
            go.name = e.name;
            try
            {
                var smrs = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                int total = 0;
                foreach (var s in smrs)
                {
                    if (Drop(s.name)) continue;
                    total += s.sharedMesh.triangles.Length / 3;
                }
                float ratio = Mathf.Min(1f, (float)e.targetTris / Mathf.Max(1, total));

                foreach (var s in smrs)
                {
                    if (Drop(s.name)) { Object.DestroyImmediate(s.gameObject); continue; }
                    Mesh mesh = Object.Instantiate(s.sharedMesh);
                    Material[] mats;
                    if (e.name == "Doom") mats = PaintDoom(s, ref mesh);
                    else mats = MakeMaterials(e, s, mesh);

                    int tris = mesh.triangles.Length / 3;
                    if (ratio < 0.98f && tris > 2500) mesh = Simplify(mesh, ratio);
                    mesh.name = e.name + "_" + Safe(s.name);
                    if (mesh.normals == null || mesh.normals.Length == 0) mesh.RecalculateNormals();
                    if (mesh.vertexCount < 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt16;
                    mesh.RecalculateBounds();
                    string mp = OutDir + "/Meshes/" + mesh.name + ".asset";
                    s.sharedMesh = SaveAsset(mesh, mp);
                    s.sharedMaterials = mats;
                    s.updateWhenOffscreen = false;
                    s.skinnedMotionVectors = false;
                    s.quality = SkinQuality.Bone2;          // cheaper skinning on Quest
                    s.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                }
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);

                Animator a = go.GetComponent<Animator>();
                a.runtimeAnimatorController = null;
                a.applyRootMotion = false;

                string path = OutDir + "/" + e.name + ".prefab";
                AssetDatabase.DeleteAsset(path);   // overwriting a prefab whose meshes changed can drop the mesh links
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
                int finalTris = 0;
                foreach (var s in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)) finalTris += s.sharedMesh.triangles.Length / 3;
                Debug.Log("Game7: " + e.name + " " + total + " -> " + finalTris + " triangles");
                return prefab;
            }
            finally { Object.DestroyImmediate(go); }
        }

        /// <summary>Writes obj to path, overwriting an existing asset in place so references (and GUIDs) stay valid.</summary>
        static T SaveAsset<T>(T obj, string path) where T : Object
        {
            T existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(obj, path);
                return AssetDatabase.LoadAssetAtPath<T>(path);
            }
            string n = existing.name;
            Mesh srcMesh = obj as Mesh;
            if (srcMesh != null) CopyMesh(srcMesh, existing as Mesh);      // CopySerialized leaves stale GPU buffers on meshes
            else EditorUtility.CopySerialized(obj, existing);
            existing.name = n;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(obj);
            return existing;
        }

        static void CopyMesh(Mesh s, Mesh d)
        {
            d.Clear();
            d.indexFormat = s.indexFormat;
            d.vertices = s.vertices;
            d.normals = s.normals;
            d.tangents = s.tangents;
            d.colors32 = s.colors32;
            d.uv = s.uv;
            d.uv2 = s.uv2;
            d.boneWeights = s.boneWeights;
            d.bindposes = s.bindposes;
            d.subMeshCount = s.subMeshCount;
            for (int i = 0; i < s.subMeshCount; i++) d.SetTriangles(s.GetTriangles(i), i);
            d.ClearBlendShapes();
            d.RecalculateBounds();
            d.UploadMeshData(false);
        }

        static bool Drop(string smrName)
        {
            // Character Creator overlay meshes (eye shadow / tear film) render as grey smears in URP; skip them.
            return smrName.Contains("EyeOcclusion") || smrName.Contains("TearLine");
        }

        static string Safe(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s.Replace(':', '_');
        }

        static Mesh Simplify(Mesh m, float ratio)
        {
            var simp = new MeshSimplifier();
            var opt = SimplificationOptions.Default;
            opt.PreserveBorderEdges = false;
            opt.PreserveUVSeamEdges = false;
            opt.PreserveUVFoldoverEdges = true;
            opt.EnableSmartLink = true;
            opt.MaxIterationCount = 200;
            simp.SimplificationOptions = opt;
            simp.Initialize(m);
            simp.SimplifyMesh(ratio);
            Mesh r = simp.ToMesh();
            r.bindposes = m.bindposes;
            return r;
        }

        // ---------------------------------------------------------------- textures / materials
        static Shader Lit { get { return Shader.Find("Universal Render Pipeline/Lit"); } }

        static void PrepareTextures(string modelDir)
        {
            // Quest-sized textures, normal maps flagged as normal maps
            var dirs = new List<string>();
            if (AssetDatabase.IsValidFolder(modelDir)) dirs.Add(modelDir);
            string parent = Path.GetDirectoryName(modelDir);
            if (!string.IsNullOrEmpty(parent) && AssetDatabase.IsValidFolder(parent + "/textures")) dirs.Add(parent + "/textures");
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", dirs.ToArray()))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (ti == null) continue;
                bool dirty = false;
                if (ti.maxTextureSize > 1024) { ti.maxTextureSize = 1024; dirty = true; }
                bool isNormal = p.Contains("_Normal");
                if (isNormal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; dirty = true; }
                if (dirty) ti.SaveAndReimport();
            }
        }

        static Texture2D FindTex(string folder, string baseName)
        {
            if (string.IsNullOrEmpty(folder) || !AssetDatabase.IsValidFolder(folder)) return null;
            foreach (string ext in new[] { ".png", ".jpeg", ".jpg", ".tga" })
            {
                var t = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "/" + baseName + ext);
                if (t != null) return t;
            }
            return null;
        }

        static string TextureFolder(Entry e)
        {
            string dir = Path.GetDirectoryName(e.source).Replace('\\', '/');
            if (e.name == "Herbert") return Path.GetDirectoryName(dir).Replace('\\', '/') + "/textures";
            if (e.name == "Ch32") return Skins + "Ch32 Textures";
            return dir;
        }

        static Material[] MakeMaterials(Entry e, SkinnedMeshRenderer s, Mesh mesh)
        {
            string folder = TextureFolder(e);
            Material[] src = s.sharedMaterials;
            var outMats = new Material[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                Material o = src[i];
                string mn = o != null ? o.name : "mat" + i;
                string path = OutDir + "/Materials/" + e.name + "_" + Safe(mn) + ".mat";
                var m = new Material(Lit);
                m.name = e.name + "_" + mn;

                Texture2D albedo = o != null ? o.mainTexture as Texture2D : null;
                if (albedo == null) albedo = FindTex(folder, mn + "_Diffuse");
                if (albedo == null && e.name == "Ch32") albedo = FindTex(folder, "Ch32_1001_Diffuse");
                Texture2D normal = FindTex(folder, mn + "_Normal");
                if (normal == null && e.name == "Ch32") normal = FindTex(folder, "Ch32_1001_Normal");
                Texture2D opacity = FindTex(folder, mn + "_Opacity");

                bool cornea = mn.Contains("Cornea");
                if (cornea && i < mesh.subMeshCount)
                {
                    // the clear eye lens: hide it so the iris underneath shows
                    mesh.SetTriangles(new int[0], i);
                    albedo = null;
                }

                if (opacity != null && albedo != null && !mn.Contains("Teeth") && !mn.Contains("Tongue"))
                {
                    albedo = MergeAlpha(albedo, opacity, OutDir + "/Textures/" + e.name + "_" + Safe(mn) + "_RGBA.png");
                    m.SetFloat("_AlphaClip", 1f);
                    m.SetFloat("_Cutoff", 0.35f);
                    m.EnableKeyword("_ALPHATEST_ON");
                    m.SetFloat("_Cull", 0f);    // hair cards are single sided
                    m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                }

                if (albedo != null) { m.SetTexture("_BaseMap", albedo); m.mainTexture = albedo; }
                Color baseCol = o != null && o.HasProperty("_BaseColor") ? o.GetColor("_BaseColor") : Color.white;
                if (albedo != null) baseCol = Color.white;
                m.SetColor("_BaseColor", baseCol);
                if (normal != null) { m.SetTexture("_BumpMap", normal); m.EnableKeyword("_NORMALMAP"); }
                bool skin = mn.Contains("Skin") || mn.Contains("body") || mn.Contains("Body");
                m.SetFloat("_Smoothness", mn.Contains("Eye") ? 0.8f : skin ? 0.32f : 0.2f);
                m.SetFloat("_Metallic", 0f);
                m.enableInstancing = true;

                outMats[i] = SaveAsset(m, path);
            }
            return outMats;
        }

        static Texture2D MergeAlpha(Texture2D rgb, Texture2D alpha, string path)
        {
            int w = Mathf.Min(rgb.width, 1024), h = Mathf.Min(rgb.height, 1024);
            Color[] c = Read(rgb, w, h), a = Read(alpha, w, h);
            for (int i = 0; i < c.Length; i++) c[i].a = a[i].r;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true);
            t.SetPixels(c); t.Apply();
            File.WriteAllBytes(path, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.alphaIsTransparency = true;
            ti.maxTextureSize = 1024;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color[] Read(Texture2D src, int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            t.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Color[] px = t.GetPixels();
            Object.DestroyImmediate(t);
            return px;
        }

        // ---------------------------------------------------------------- Doctor Doom paint job
        static Material DoomMat(string n, Color c, float metal, float smooth)
        {
            string path = OutDir + "/Materials/Doom_" + n + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Lit); AssetDatabase.CreateAsset(m, path); }
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Metallic", metal);
            m.SetFloat("_Smoothness", smooth);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>Splits each Doom mesh into steel / green cloth / gold submeshes using the skeleton.</summary>
        static Material[] PaintDoom(SkinnedMeshRenderer s, ref Mesh mesh)
        {
            Material steel = DoomMat("Steel", new Color(0.58f, 0.6f, 0.63f), 0.9f, 0.62f);
            Material cloth = DoomMat("Green", new Color(0.07f, 0.26f, 0.09f), 0f, 0.22f);
            Material gold = DoomMat("Gold", new Color(0.78f, 0.6f, 0.22f), 0.95f, 0.7f);

            mesh = Weld(mesh);
            Transform[] bones = s.bones;
            Matrix4x4[] bind = mesh.bindposes;
            var boneIdx = new Dictionary<string, int>();
            for (int i = 0; i < bones.Length; i++) if (bones[i] != null) boneIdx[Strip(bones[i].name)] = i;
            System.Func<string, Vector3> J = n =>
            {
                int i; return boneIdx.TryGetValue(n, out i) && i < bind.Length ? bind[i].inverse.MultiplyPoint3x4(Vector3.zero) : Vector3.zero;
            };
            Vector3 hips = J("Hips"), head = J("Head"), neck = J("Neck"), spine2 = J("Spine2");
            Vector3 lArm = J("LeftArm"), rArm = J("RightArm"), lKnee = J("LeftLeg"), lUp = J("LeftUpLeg");
            Vector3 up = (head - hips).normalized, right = (rArm - lArm).normalized;
            Vector3 fwd = Vector3.Cross(right, up).normalized;
            float height = Mathf.Max(0.01f, Vector3.Dot(head - J("LeftFoot"), up));
            float hipH = Vector3.Dot(hips, up), kneeH = Vector3.Dot(lKnee, up), thighMid = Vector3.Dot((lUp + lKnee) * 0.5f, up);

            Vector3[] v = mesh.vertices;
            BoneWeight[] bw = mesh.boneWeights;
            int[] tris = mesh.triangles;
            var lists = new[] { new List<int>(), new List<int>(), new List<int>() }; // steel, cloth, gold
            for (int t = 0; t < tris.Length; t += 3)
            {
                Vector3 c = (v[tris[t]] + v[tris[t + 1]] + v[tris[t + 2]]) / 3f;
                string b = bw.Length > 0 ? DomBone(bw[tris[t]], bones) : "";
                int region = Region(b, c, hips, head, neck, spine2, up, fwd, height, hipH, kneeH, thighMid);
                // Doom's cape hangs off the shoulders and arms: anything on a limb that sits well away from the
                // limb's bone is cape, not armor.
                string child;
                if (region == 0 && LimbChild.TryGetValue(b, out child))
                {
                    Vector3 a0 = J(b), a1 = J(child);
                    if (DistToSegment(c, a0, a1) > 0.075f * height) region = 1;
                }
                lists[region].Add(tris[t]); lists[region].Add(tris[t + 1]); lists[region].Add(tris[t + 2]);
            }
            mesh.subMeshCount = 3;
            for (int i = 0; i < 3; i++) mesh.SetTriangles(lists[i], i);
            return new[] { steel, cloth, gold };
        }

        /// <summary>
        /// Doom arrives untextured with every vertex split along UV seams, which stops the simplifier from collapsing
        /// anything. With no texture the UVs are useless, so merge vertices that share a position.
        /// </summary>
        static Mesh Weld(Mesh m)
        {
            Vector3[] v = m.vertices;
            BoneWeight[] bw = m.boneWeights;
            int[] tr = m.triangles;
            float q = Mathf.Max(1e-9f, m.bounds.size.magnitude * 1e-5f);
            var map = new Dictionary<Vector3Int, int>();
            var nv = new List<Vector3>(); var nb = new List<BoneWeight>();
            var remap = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x / q), Mathf.RoundToInt(v[i].y / q), Mathf.RoundToInt(v[i].z / q));
                int id;
                if (!map.TryGetValue(k, out id)) { id = nv.Count; map[k] = id; nv.Add(v[i]); nb.Add(bw.Length > i ? bw[i] : new BoneWeight()); }
                remap[i] = id;
            }
            for (int i = 0; i < tr.Length; i++) tr[i] = remap[tr[i]];
            var w = new Mesh();
            w.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            w.SetVertices(nv);
            w.boneWeights = nb.ToArray();
            w.triangles = tr;
            w.bindposes = m.bindposes;
            return w;
        }

        static readonly Dictionary<string, string> LimbChild = new Dictionary<string, string>
        {
            { "LeftShoulder", "LeftArm" }, { "RightShoulder", "RightArm" },
            { "LeftArm", "LeftForeArm" }, { "RightArm", "RightForeArm" },
            { "LeftForeArm", "LeftHand" }, { "RightForeArm", "RightHand" },
            { "LeftLeg", "LeftFoot" }, { "RightLeg", "RightFoot" },
            { "LeftUpLeg", "LeftLeg" }, { "RightUpLeg", "RightLeg" },
        };

        static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        static string Strip(string n) { int k = n.LastIndexOf(':'); return k >= 0 ? n.Substring(k + 1) : n; }

        static string DomBone(BoneWeight w, Transform[] bones)
        {
            int i = w.boneIndex0;
            return i >= 0 && i < bones.Length && bones[i] != null ? Strip(bones[i].name) : "";
        }

        static int Region(string b, Vector3 c, Vector3 hips, Vector3 head, Vector3 neck, Vector3 spine2, Vector3 up, Vector3 fwd,
                          float height, float hipH, float kneeH, float thighMid)
        {
            const int Steel = 0, Cloth = 1, Gold = 2;
            float y = Vector3.Dot(c, up);
            if (b.StartsWith("Head") || b == "Neck")
            {
                // metal mask on the face, green hood around it
                float front = Vector3.Dot(c - head, fwd);
                return front > 0.045f * height ? Steel : Cloth;
            }
            if (b.Contains("Hand") || b.Contains("ForeArm") || b.Contains("Thumb") || b.Contains("Index") || b.Contains("Middle") || b.Contains("Ring") || b.Contains("Pinky"))
                return Steel;                                   // gauntlets
            if (b.Contains("Foot") || b.Contains("Toe") || (b.EndsWith("Leg") && !b.Contains("Up"))) return Steel;  // greaves and boots
            if (b.Contains("UpLeg")) return y > thighMid ? Cloth : Steel;   // tunic skirt over the thigh, armor below
            if (b.EndsWith("Arm") || b.Contains("Shoulder")) return Steel;  // armored sleeves
            // torso: belt band at the waist, green tunic and cape everywhere else
            if (Mathf.Abs(y - (hipH + 0.07f * height)) < 0.022f * height && Vector3.Dot(c - hips, fwd) > -0.02f * height) return Gold;
            return Cloth;
        }

        // ---------------------------------------------------------------- cast assignment
        static void AssignToCast(Dictionary<string, GameObject> made)
        {
            var cast = Object.FindAnyObjectByType<Game7Cast>();
            if (cast == null) { Debug.LogWarning("Game7: no Game7Cast in the open scene; open Game7.unity and run again to assign."); return; }
            Undo.RecordObject(cast, "Assign player models");
            foreach (var p in cast.players)
            {
                string last = string.IsNullOrEmpty(p.lastName) ? p.displayName.Substring(p.displayName.LastIndexOf(' ') + 1) : p.lastName;
                string model;
                GameObject prefab;
                if (Casting.TryGetValue(last, out model) && made.TryGetValue(model, out prefab))
                {
                    p.modelOverride = prefab;
                    p.bodyStyle = BodyStyle.Detailed;
                }
            }
            EditorUtility.SetDirty(cast);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(cast.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(cast.gameObject.scene);
        }
    }
}
