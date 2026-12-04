using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game7
{
    /// <summary>
    /// Baked, GPU-instanceable crowd characters. Each variant (a dressed-up character) has a few
    /// animations, and each animation is a loop of low-poly snapshot meshes ("flipbook").
    /// Made by: Game 7 > Bake Crowd Characters.
    /// </summary>
    public class CrowdLibrary : ScriptableObject
    {
        [Serializable]
        public class Anim
        {
            public string name;
            public bool seated;
            public float length = 3f;
            public Mesh[] frames;
            [Tooltip("Very low-poly copies used for fans farther from the court.")]
            public Mesh[] lowFrames;
        }

        [Serializable]
        public class Variant
        {
            public string name;
            public Material[] materials;
            public float scale = 1f;
            public List<Anim> anims = new List<Anim>();
            public int trianglesPerFan;
            [Tooltip("Average colors of this character (used to color the simple block fans to match).")]
            public Color legsColor = Color.gray, torsoColor = Color.gray, headColor = Color.gray;
        }

        public List<Variant> variants = new List<Variant>();
    }
}
