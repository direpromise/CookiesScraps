using System;
using System.Runtime.CompilerServices;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using BepInEx.Logging;
using LethalConfig;
using LethalConfig.ConfigItems;
using UnityEngine;

namespace CookiesShared
{
    internal static class ModMenu
    {
        internal const string Id = "ainavt.lc.lethalconfig";

        internal static void Register(ManualLogSource log, string description, params ConfigEntryBase[] entries)
            => RegisterWithRestart(log, description, null, entries);

        internal static void RegisterWithRestart(ManualLogSource log, string description,
            ConfigEntry<bool>[] restartToggles, params ConfigEntryBase[] entries)
        {
            if (!Chainloader.PluginInfos.ContainsKey(Id))
                return;

            try
            {
                AddControls(description, restartToggles, entries);
            }
            catch (Exception ex)
            {
                log.LogWarning("LethalConfig registration failed. The .cfg file still works. " + ex);
            }
        }

        internal static void Button(ManualLogSource log, string section, string name, string help, string label, Action click)
        {
            if (!Chainloader.PluginInfos.ContainsKey(Id)) return;
            try
            {
                AddButton(section, name, help, label, () =>
                {
                    try { click(); }
                    catch (Exception ex) { ClientRuntime.WarnOnce("Cannot open " + name + ".", ex); }
                });
            }
            catch (Exception e) { log.LogWarning("Cannot add " + name + ". " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddButton(string section, string name, string help, string label, Action click) =>
            LethalConfigManager.AddConfigItem(new GenericButtonConfigItem(section, name, help, label, () => click()));

        // Keep the optional API out of methods that run without LethalConfig installed.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddControls(string description, ConfigEntry<bool>[] restartToggles, ConfigEntryBase[] entries)
        {
            LethalConfigManager.SetModDescription(description);
            LethalConfigManager.SkipAutoGen();
            using (var stream = typeof(ModMenu).Assembly.GetManifestResourceStream("icon.png"))
            {
                if (stream != null)
                {
                    using (var reader = new System.IO.BinaryReader(stream))
                    {
                        var icon = new Texture2D(2, 2);
                        if (icon.LoadImage(reader.ReadBytes((int)stream.Length), true))
                        {
                            LethalConfigManager.SetModIcon(Sprite.Create(icon, new Rect(0, 0, icon.width, icon.height),
                                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect));
                        }
                        else UnityEngine.Object.Destroy(icon);
                    }
                }
            }
            if (restartToggles != null)
                foreach (var setting in restartToggles)
                    LethalConfigManager.AddConfigItem(new BoolCheckBoxConfigItem(setting, true));
            foreach (var entry in entries)
            {
                if (entry is ConfigEntry<bool> toggle)
                    LethalConfigManager.AddConfigItem(new BoolCheckBoxConfigItem(toggle, false));
                else if (entry is ConfigEntry<int> number)
                    LethalConfigManager.AddConfigItem(new IntSliderConfigItem(number, false));
                else if (entry is ConfigEntry<string> choice && choice.Description.AcceptableValues is AcceptableValueList<string>)
                    LethalConfigManager.AddConfigItem(new TextDropDownConfigItem(choice, false));
                else if (entry is ConfigEntry<float> value)
                    LethalConfigManager.AddConfigItem(new FloatSliderConfigItem(value, false));
            }
        }
    }
}
