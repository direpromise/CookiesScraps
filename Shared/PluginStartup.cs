using System.Collections;
using BepInEx.Bootstrap;
using UnityEngine;

namespace CookiesShared
{
    internal static class PluginStartup
    {
        // With BepInEx 5's stock Application entrypoint the v81 splash can destroy
        // the plugin manager before the first frame. Preserve it for that load only.
        internal static IEnumerator KeepThroughSplash()
        {
            GameObject manager = Chainloader.ManagerObject;
            if (!manager || Time.frameCount > 0 || manager.hideFlags != HideFlags.None)
                yield break;

            manager.hideFlags = HideFlags.HideAndDontSave;
            yield return null;
            if (manager && manager.hideFlags == HideFlags.HideAndDontSave)
            {
                manager.hideFlags = HideFlags.None;
                Object.DontDestroyOnLoad(manager);
            }
        }
    }
}
