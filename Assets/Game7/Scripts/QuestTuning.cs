using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace Game7
{
    /// <summary>
    /// Headset-only performance settings (does nothing in the editor on a laptop):
    ///  - foveated rendering: the edges of each eye are drawn at lower resolution, which you don't notice
    ///    in the lenses but which frees up a lot of GPU time
    ///  - Quest 2 (about half the GPU of a Quest 3): 2x MSAA instead of 4x
    ///  - the crowd budget / culling for the headset lives in CrowdRenderer
    /// </summary>
    public class QuestTuning : MonoBehaviour
    {
        [Range(0f, 1f)] public float foveationLevel = 1f;
        [Tooltip("Anti-aliasing samples on Quest 2 (Quest 3 keeps the project setting).")]
        public int quest2Msaa = 2;

        bool applied;
        float tries;

        void Start()
        {
            if (!Application.isMobilePlatform) return;
            if (CrowdRenderer.IsQuest2 && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.msaaSampleCount = quest2Msaa;
                Debug.Log("Game7: Quest 2 detected, MSAA " + quest2Msaa + "x.");
            }
        }

        void Update()
        {
            if (applied || !XRSettings.isDeviceActive) return;
            tries += Time.unscaledDeltaTime;
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (XRDisplaySubsystem d in displays)
            {
                if (!d.running) continue;
                d.foveatedRenderingLevel = foveationLevel;
                d.foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.GazeAllowed;
                applied = true;
                Debug.Log("Game7: headset tuning applied (foveation " + foveationLevel + ").");
            }
            if (tries > 10f) applied = true;   // no XR display found; stop looking
        }
    }
}
