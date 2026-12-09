using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace Game7
{
    /// <summary>
    /// Headset-only performance settings (does nothing in the editor on a laptop):
    ///  - foveated rendering: the edges of each eye are drawn at lower resolution, which you don't notice
    ///    in the lenses but which frees up a lot of GPU time on Quest 3
    /// </summary>
    public class QuestTuning : MonoBehaviour
    {
        [Range(0f, 1f)] public float foveationLevel = 1f;

        bool applied;
        float tries;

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
