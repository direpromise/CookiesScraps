using System;
using System.Collections.Generic;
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
        internal static readonly List<Option> Options = new List<Option>();
        internal static string BrowseName;
        internal static Action Browse, Stop = null;
        internal static Action<string, int> Preview = null;

        // The callbacks keep the optional LethalConfig types out of Unity's component fields.
        internal sealed class Option
        {
            internal ConfigEntryBase Entry;
            internal bool Restart;
            internal object AtStartup;
            internal Func<object> Pending;
            internal Action<object> Commit;
            internal string Section => Entry.Definition.Section;
            internal string Key => Entry.Definition.Key;
        }

        internal static void Register(ManualLogSource log, string description, params ConfigEntryBase[] entries)
            => RegisterWithRestart(log, description, null, entries);

        internal static void RegisterWithRestart(ManualLogSource log, string description,
            ConfigEntry<bool>[] restartToggles, params ConfigEntryBase[] entries)
        {
            if (!Chainloader.PluginInfos.ContainsKey(Id)) return;
            try { AddControls(description, restartToggles, entries); }
            catch (Exception ex) { log.LogWarning("LethalConfig registration failed. The .cfg file still works. " + ex); }
        }

        internal static void Button(ManualLogSource log, string section, string name, string help, string label, Action click)
        {
            if (!Chainloader.PluginInfos.ContainsKey(Id)) return;
            BrowseName = label;
            Browse = click;
            try { AddButton(section, name, help, label, click); }
            catch (Exception e) { log.LogWarning("Cannot add " + name + ". " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AddButton(string section, string name, string help, string label, Action click) =>
            LethalConfigManager.AddConfigItem(new GenericButtonConfigItem(section, name, help, label, () =>
            {
                try { click(); }
                catch (Exception ex) { ClientRuntime.WarnOnce("Cannot open " + name + ".", ex); }
            }));

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Track(ConfigEntryBase entry, BaseConfigItem item, bool restart = false)
        {
            LethalConfigManager.AddConfigItem(item);
            var staged = HarmonyLib.AccessTools.Property(typeof(BaseConfigItem), "CurrentBoxedValue");
            if (staged == null || !staged.CanRead || !staged.CanWrite) return;
            object control = item;
            Options.Add(new Option
            {
                Entry = entry,
                Restart = restart,
                AtStartup = restart ? entry.BoxedValue : null,
                Pending = () => staged.GetValue(control) ?? entry.BoxedValue,
                Commit = value =>
                {
                    object previous = staged.GetValue(control);
                    try
                    {
                        staged.SetValue(control, value);
                        ((BaseConfigItem)control).ApplyChanges();
                        if (!Equals(entry.BoxedValue, value))
                            throw new InvalidOperationException("Value was not accepted.");
                    }
                    catch
                    {
                        // Keep unrelated LethalConfig edits staged. A failed
                        // draft must not be silently applied later on exit.
                        if (!Equals(entry.BoxedValue, value)) staged.SetValue(control, previous);
                        throw;
                    }
                }
            });
        }

        // Keep the normal list (including search/reset) available alongside the native menu.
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
                            LethalConfigManager.SetModIcon(Sprite.Create(icon, new Rect(0, 0, icon.width, icon.height),
                                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect));
                        else UnityEngine.Object.Destroy(icon);
                    }
                }
            }
            Options.Clear();
            var pending = HarmonyLib.AccessTools.Property(typeof(BaseConfigItem), "CurrentBoxedValue");
            if (pending != null && pending.CanRead && pending.CanWrite)
                AddButton(entries[0].Definition.Section, "Mod settings", "Open the full-screen settings for this mod.",
                    "Open settings", SettingsPanel.Open);
            foreach (var entry in entries)
            {
                if (entry is ConfigEntry<bool> toggle)
                    Track(toggle, new BoolCheckBoxConfigItem(toggle, false));
                else if (entry is ConfigEntry<int> number)
                    Track(number, new IntSliderConfigItem(number, false));
                else if (entry is ConfigEntry<string> choice && choice.Description.AcceptableValues is AcceptableValueList<string>)
                    Track(choice, new TextDropDownConfigItem(choice, false));
                else if (entry is ConfigEntry<float> value)
                    Track(value, new FloatSliderConfigItem(value, false));
            }
            if (restartToggles != null)
                foreach (var setting in restartToggles)
                    Track(setting, new BoolCheckBoxConfigItem(setting, true), true);
        }
    }
}
