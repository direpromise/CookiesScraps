using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using CookiesShared;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace CookiesScraps
{
    [BepInPlugin(Id, "CookiesScraps", Version)]
    [BepInDependency(ModMenu.Id, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class CookiesScrapsBase : BaseUnityPlugin
    {
        private const string Id = "ChocolateCookies.CookiesScraps";
        internal const string Version = "1.3.1";

        private readonly Harmony harmony = new Harmony(Id);
        internal static readonly Dictionary<string, SkinGroup> Groups = new Dictionary<string, SkinGroup>(StringComparer.Ordinal);
        internal static ConfigEntry<bool> ShowNames;
        private static ConfigEntry<string> preset;
        private const string Custom = "My chances";

        private void Awake()
        {
            StartCoroutine(PluginStartup.KeepThroughSplash());
            var folder = Config.Bind("General", "FolderName", "scraps",
                "Directory of JSON files and PNG textures next to the DLL. Restart to reload.");
            var icons = Config.Bind("Appearance", "Variant hotbar icons", true,
                "Show the actual sign or flashlight skin in each local inventory slot.");
            var stable = Config.Bind("Appearance", "Stable on vanilla hosts", false,
                "Use matching designs for signs of the same type and value and flashlights of the same type across moves and reloads. Friends must use the same setting. Only applies if the host lacks this mod.");
            ShowNames = Config.Bind("Scanner", "Show sign names", true,
                "Show the skin name on custom signs. Prices and shared item names stay unchanged.");
            preset = Config.Bind("Appearance", "Skin preset", Custom, new ConfigDescription(
                "My chances uses your sliders. Other presets temporarily override them without changing the saved values.",
                new AcceptableValueList<string>(Custom, "All skins", "Originals", "Signs only", "Flashlights only",
                    "Cookie and Sunset", "Kirby and BeamLight")));
            var controls = new List<ConfigEntryBase> { preset, icons, stable, ShowNames };
            AddGroup("StopSign", "Stop signs", "StopSignTex", controls);
            AddGroup("YieldSign", "Yield signs", "YieldSignTex", controls);
            AddGroup("Flashlight", "Flashlights", "TinyFlashlightTex", controls);
            AddGroup("ProFlashlight", "Pro-flashlights", "FlashlightTexture", controls);
            ModMenu.Register(Logger, "Cosmetic sign and flashlight skins. Use matching packs and chances to see the same designs.", controls.ToArray());

            try
            {
                LoadSkins(Path.Combine(Path.GetDirectoryName(Info.Location), folder.Value));
                int count = 0;
                foreach (var group in Groups.Values)
                    count += group.Skins.Count;
                if (count == 0)
                {
                    Logger.LogWarning("No usable skins found. Keeping original appearances.");
                    return;
                }
                ApplyPreset(null, null);
                preset.SettingChanged += ApplyPreset;
                VariantMemory.Install(harmony, Id, Logger, stable,
                    item => item.itemProperties && Groups.ContainsKey(item.itemProperties.name), item =>
                    {
                        if (item.TryGetComponent<ScrapSkin>(out var skin)) skin.Refresh();
                    });
                harmony.PatchAll(typeof(BaseItemPatch));
                VariantHotbar.Install(harmony, Logger, icons, item =>
                    item.TryGetComponent<ScrapSkin>(out var skin) ? skin.IconMap : null);
                ShowNames.SettingChanged += Refresh;
                foreach (var group in Groups.Values)
                    group.Chance.SettingChanged += Refresh;
                Logger.LogInfo($"Loaded {count} cosmetic skins.");
            }
            catch (Exception ex)
            {
                Logger.LogError("Could not start CookiesScraps. " + ex);
                harmony.UnpatchSelf();
            }
        }

        private void AddGroup(string type, string label, string map, List<ConfigEntryBase> controls)
        {
            var chance = Config.Bind("Custom skin chance", label + " (%)", 50, new ConfigDescription(
                "Chance of a custom skin for each item. 0 keeps the original. 100 always selects a skin.",
                new AcceptableValueRange<int>(0, 100)));
            Groups.Add(type, new SkinGroup(type, map, chance));
            controls.Add(chance);
        }

        private readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        private void LoadSkins(string directory)
        {
            var files = Directory.GetFiles(directory, "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                Skin[] entries;
                try { entries = JsonConvert.DeserializeObject<Skin[]>(File.ReadAllText(file)); }
                catch (Exception ex)
                {
                    Logger.LogWarning($"Skipping {Path.GetFileName(file)}: {ex.Message}");
                    continue;
                }

                foreach (var entry in entries ?? Array.Empty<Skin>())
                {
                    if (entry == null || string.IsNullOrWhiteSpace(entry.Type) || !Groups.TryGetValue(entry.Type, out var group)
                        || string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Texture)
                        || entry.Weight < 1 || entry.Weight > 1000 || group.Skins.Count >= 256)
                    {
                        Logger.LogWarning($"Skipping invalid or excess entry in {Path.GetFileName(file)}.");
                        continue;
                    }
                    try
                    {
                        string name = entry.Texture;
                        if (Path.GetFileName(name) != name || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Expected a PNG filename in the same directory.");
                        if (!textures.TryGetValue(name, out var texture))
                        {
                            var bytes = File.ReadAllBytes(Path.Combine(directory, name));
                            texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = name };
                            try
                            {
                                if (!texture.LoadImage(bytes, true))
                                    throw new InvalidDataException("Invalid texture.");
                            }
                            catch
                            {
                                Destroy(texture);
                                throw;
                            }
                            RegisterStockIcon(bytes, texture);
                            textures.Add(name, texture);
                        }
                        entry.Map = texture;
                        group.Skins.Add(entry);
                        group.TotalWeight += entry.Weight;
                    }
                    catch (Exception ex)
                    {
                        Logger.LogWarning($"Skipping {entry.Name} in {Path.GetFileName(file)}: {ex.Message}");
                    }
                }
            }
        }

        // Match file contents, not names. Unknown designs use the live mesh preview.
        private static void RegisterStockIcon(byte[] bytes, Texture2D map)
        {
            string hash;
            using (var stream = new MemoryStream(bytes, false))
                hash = VariantHotbar.Fingerprint(stream);
            switch (hash)
            {
                case "767C9615F43E9B6A346230792364CF4709217FDE848C09E11004E1B866D8F6ED":
                    VariantHotbar.Register(map, "Flashlight", 0); break;
                case "87785B386A5DF9A191857EC817F8B526C74B65D79EAA56E1EF5F00054042E3D3":
                    VariantHotbar.Register(map, "Flashlight", 1); break;
                case "819CD80FC0EB1AEE6DFE996055F02539AD1742C903E05A142AC3471727DE6330":
                    VariantHotbar.Register(map, "ProFlashlight", 2); break;
                case "013650898736D758303D2F6E2B6ADB38F013287441849B2D8AF8569C52A5E83D":
                    VariantHotbar.Register(map, "ProFlashlight", 3); break;
                case "2195FCD7517F930F134D89A756CB6632B00932C3522F442B53FCEBE73739C1D4":
                    VariantHotbar.Register(map, "StopSign", 4); break;
                case "CE250B8FEA516DF398DC33028D86A583187EBAA3919C3E5F9EAF76D43ACC10FF":
                    VariantHotbar.Register(map, "StopSign", 5); break;
                case "C056B402BB60014ADCEDC1FB748F76526FA0775C60717F7BCBDF6C084C0E9C4C":
                    VariantHotbar.Register(map, "YieldSign", 6); break;
                case "BD272BBE711475F1AF9F2E6AF4FEBCE90DE704EC5E7D7D1672F429BEDFF296B1":
                    VariantHotbar.Register(map, "YieldSign", 7); break;
            }
        }

        private static void ApplyPreset(object sender, EventArgs args)
        {
            foreach (var pair in Groups)
            {
                bool sign = pair.Key == "StopSign" || pair.Key == "YieldSign";
                var group = pair.Value;
                group.Forced = null;
                group.OverrideChance = 100;
                switch (preset.Value)
                {
                    case Custom: group.OverrideChance = -1; break;
                    case "Originals": group.OverrideChance = 0; break;
                    case "Signs only": group.OverrideChance = sign ? 100 : 0; break;
                    case "Flashlights only": group.OverrideChance = sign ? 0 : 100; break;
                    case "Cookie and Sunset":
                    case "Kirby and BeamLight":
                        bool sunset = preset.Value == "Cookie and Sunset";
                        string design;
                        switch (pair.Key)
                        {
                            case "StopSign": design = sunset ? "Cookie Sign" : "Kirby Sign"; break;
                            case "YieldSign": design = sunset ? "Yeet Sign" : "Starburst Sign"; break;
                            case "ProFlashlight": design = sunset ? "Sunset Pro" : "BeamLight Pro"; break;
                            default: design = sunset ? "Sunset" : "BeamLight"; break;
                        }
                        // A custom pack missing the requested design still gets a stable skin.
                        group.Forced = group.Skins.Find(s => s.Name == design);
                        break;
                }
            }
            Refresh(preset, args);
        }

        private static void Refresh(object sender, EventArgs args)
        {
            foreach (var group in Groups.Values)
            {
                if (sender != preset && sender != ShowNames && (sender != group.Chance || group.OverrideChance >= 0))
                    continue;
                foreach (var skin in group.Active)
                    if (skin) skin.Refresh();
            }
        }

        private void OnDestroy()
        {
            harmony.UnpatchSelf();
            VariantHotbar.Uninstall();
            VariantMemory.Uninstall();
            if (preset != null)
                preset.SettingChanged -= ApplyPreset;
            if (ShowNames != null)
                ShowNames.SettingChanged -= Refresh;
            foreach (var group in Groups.Values)
            {
                group.Chance.SettingChanged -= Refresh;
                foreach (var skin in group.Active)
                    if (skin) skin.Remove();
                group.Active.Clear();
            }
            foreach (var texture in textures.Values)
                Destroy(texture);
            textures.Clear();
            Groups.Clear();
        }
    }

    internal sealed class Skin
    {
        public string Type { get; set; }
        public string Name { get; set; }
        public string Texture { get; set; }
        public int Weight { get; set; } = 1;
        internal Texture2D Map;
    }

    internal sealed class SkinGroup
    {
        internal readonly HashSet<ScrapSkin> Active = new HashSet<ScrapSkin>();
        private readonly ulong typeKey;
        internal readonly string OriginalMap;
        internal readonly ConfigEntry<int> Chance;
        internal readonly List<Skin> Skins = new List<Skin>();
        internal int TotalWeight;
        internal Skin Forced;
        internal int OverrideChance = -1;
        internal int EffectiveChance => OverrideChance < 0 ? Chance.Value : OverrideChance;

        internal SkinGroup(string type, string originalMap, ConfigEntry<int> chance)
        {
            typeKey = VariantRoll.Hash(type);
            OriginalMap = originalMap;
            Chance = chance;
        }

        internal Skin Choose(int value, ulong id, int chance)
        {
            if (chance <= 0 || TotalWeight == 0 || (chance < 100 && VariantRoll.Pick(value, id, typeKey, 0, 100) >= chance))
                return null;

            int roll = VariantRoll.Pick(value, id, typeKey, 1, TotalWeight);
            foreach (var skin in Skins)
            {
                roll -= skin.Weight;
                if (roll < 0)
                    return skin;
            }
            return null;
        }
    }
}
