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
    [BepInDependency(VariantHotbar.RuntimeIconsId, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class CookiesScrapsBase : BaseUnityPlugin
    {
        private const string Id = "ChocolateCookies.CookiesScraps";
        internal const string Version = "1.3.17";

        private static readonly Harmony harmony = new Harmony(Id);
        internal static readonly Dictionary<string, SkinGroup> Groups = new Dictionary<string, SkinGroup>(StringComparer.Ordinal);
        internal static ConfigEntry<bool> ShowNames, HostBonus, OneHit;
        internal static ConfigEntry<int> Multiplier;
        internal static ConfigEntry<bool> Statues, SellStatues, SyncStatues, Tracers;
        internal static ConfigEntry<int> StatueValue;
        internal static ConfigEntry<float> TracerDuration, ShotgunLayerVolume;
        internal static ConfigEntry<bool> Performance, Dust, ReloadSpark;
        internal static ConfigEntry<float> ReloadVolume;
        internal static ConfigEntry<float> Impact;
        internal static ConfigEntry<float> Glitter;
        private static ConfigEntry<string> preset;
        private const string Custom = "My chances";

        // Cosmetics still work on vanilla hosts and weekly challenge moons.
        internal static bool NormalHost => ClientRuntime.NormalHost;

        private void Awake()
        {
            // Keep local statue records available through the game's final ship save.
            ClientRuntime.Hook(harmony, Logger, typeof(GameNetworkManager), "OnApplicationQuit",
                typeof(CookiesScrapsBase), nameof(Shutdown), signature: Type.EmptyTypes);
            var folder = Config.Bind("General", "FolderName", "scraps",
                "Directory of JSON files and PNG textures next to the DLL. Restart to reload.");
            Performance = Config.Bind("Performance", "Performance mode", false,
                "Reduce distant particles, glitter updates and tiny details on distant miniatures. Keep all rolls and poses.");
            Dust = Config.Bind("Golden lights", "Beam dust", true,
                "Tiny warm motes in the beam. Battery, range and brightness stay vanilla.");
            ReloadSpark = Config.Bind("Golden shotgun", "Reload sparks", true,
                "A brief gold spark when the shotgun closes.");
            ReloadVolume = Config.Bind("Golden shotgun", "Reload chime volume", .48f, new ConfigDescription(
                "Extra metal click when a golden shotgun closes. Zero keeps only the game sound.", new AcceptableValueRange<float>(0,1)));
            var icons = Config.Bind("Appearance", "Variant hotbar icons", true,
                "Show each shotgun, sign or flashlight design in the hotbar. Turn off to use the base game or RuntimeIcons sprite.");
            var stable = Config.Bind("Appearance", "Stable on vanilla hosts", false,
                "Next lobby. Use matching designs for signs of the same type and value and ordinary flashlights of the same type across moves and reloads. Rare flashlights and shotguns roll per network ID. Match this setting with friends, including the host.");
            ShowNames = Config.Bind("Scanner", "Show sign names", true,
                "Show the skin name on custom signs and golden shotguns. Prices and shared item names stay unchanged.");
            preset = Config.Bind("Appearance", "Skin preset", Custom, new ConfigDescription(
                "My chances uses your sliders. Other presets temporarily override them without changing the saved values.",
                new AcceptableValueList<string>(Custom, "All skins", "Originals", "Signs only", "Flashlights only",
                    "Cookie and Sunset", "Kirby and BeamLight")));
            Glitter = Config.Bind("Golden signs", "Glitter intensity", 1f, new ConfigDescription(
                "Local sparkle size on rare signs. Zero switches off the effect.",
                new AcceptableValueRange<float>(0f, 2f)));
            HostBonus = Config.Bind("Golden signs", "Host sale bonus", true,
                "While hosting a regular save, pay extra for golden stop and yield signs. Weekly challenges stay cosmetic.");
            Multiplier = Config.Bind("Golden signs", "Sale multiplier", 5, new ConfigDescription(
                "Multiple of the original scrap value before the company buying rate. Host only.",
                new AcceptableValueRange<int>(1, 20)));
            OneHit = Config.Bind("Golden signs", "Host one-hit enemies", true,
                "On regular saves, the host can finish enemies the game allows to die or be removed. Protected enemies and players take normal damage.");
            Statues = Config.Bind("Golden signs", "Midas statues", true,
                "Show full-size gold victims that shrink into your hand on pickup. Turning this off shows standard gold bars for sellable statues.");
            SyncStatues = Config.Bind("Golden signs", "Sync statues on join", true,
                "Next lobby. Share saved statue poses with joining CookiesScraps players and request them when joining. Both sides must enable this. Other players see regular gold bars.");
            SellStatues = Config.Bind("Golden signs", "Host sellable statues", true,
                "While hosting, drop one collectible gold statue per enemy killed with a golden sign or shotgun. Crew bodies stay recoverable. Excludes challenge files.");
            StatueValue = Config.Bind("Golden signs", "Statue value", 150, new ConfigDescription(
                "Base price before the Company buying rate. Guests may see $0 until the game supplies a value. Only the host sets the payout.",
                new AcceptableValueRange<int>(1, 1000)));
            Impact = Config.Bind("Golden signs", "Midas impact volume", .75f, new ConfigDescription(
                "Local volume of the gold transformation sound for golden signs and shotguns. Set to zero for silence.", new AcceptableValueRange<float>(0f, 1f)));
            Tracers = Config.Bind("Golden shotgun", "Golden tracers", true,
                "Show golden pellet trails on your screen. Turn off to clear active trails and hide future ones. Damage and ammo stay vanilla.");
            TracerDuration = Config.Bind("Golden shotgun", "Tracer duration (seconds)", 4f, new ConfigDescription(
                "How long each golden pellet trail stays visible, including the fade. Local to your screen.",
                new AcceptableValueRange<float>(3f, 5f)));
            ShotgunLayerVolume = Config.Bind("Golden shotgun", "Pack-a-Punch volume", 1.4f, new ConfigDescription(
                "Local volume of the built-in Pack-a-Punch effect on golden shots. Set to zero to hear only the original shotgun blast.",
                new AcceptableValueRange<float>(0f, 2f)));
            var controls = new List<ConfigEntryBase> { preset, icons, stable, ShowNames, Glitter, HostBonus, Multiplier, OneHit, Statues, SyncStatues, Impact, SellStatues, StatueValue, Tracers, TracerDuration, ShotgunLayerVolume, Performance, Dust, ReloadSpark, ReloadVolume };
            AddGroup("StopSign", "Stop signs", "StopSignTex", controls);
            AddGroup("YieldSign", "Yield signs", "YieldSignTex", controls);
            AddGroup("Flashlight", "Flashlights", "TinyFlashlightTex", controls);
            AddGroup("ProFlashlight", "Pro-flashlights", "FlashlightTexture", controls);
            ModMenu.Register(Logger, "Cosmetic sign, shotgun and flashlight skins. Use matching packs and chances to see the same designs.", controls.ToArray());

            try
            {
                LoadSkins(Path.Combine(Path.GetDirectoryName(Info.Location), ClientRuntime.FileName(folder.Value, "scraps")));
                int count = 0;
                foreach (var group in Groups.Values)
                    count += group.Skins.Count;
                if (count == 0)
                {
                    Logger.LogWarning("No usable skins found. Keeping original appearances.");
                    return;
                }
                ModMenu.Button(Logger, "Appearance", "Variant preview gallery", "Browse designs without equipping them.", "Open gallery", GoldenLamp.Gallery);
                ApplyPreset(null, null);
                preset.SettingChanged += ApplyPreset;
                VariantMemory.SessionEnded = BaseItemPatch.Clear;
                VariantMemory.Install(harmony, Logger, stable);
                BaseItemPatch.Install(harmony, Logger);
                try { harmony.PatchAll(typeof(SignSale)); }
                catch (Exception ex) { Logger.LogWarning("Sale bonus unavailable. " + ex.Message); }
                GoldenShotgun.Install(harmony, Logger);
                ShotgunSound.Load(Logger);
                try { Midas.Install(harmony, Logger); }
                catch (Exception ex) { Logger.LogWarning("Statue hooks unavailable. " + ex.Message); }
                try { TrophyService.Install(harmony, Logger); }
                catch (Exception ex) { Logger.LogWarning("Statue pickups unavailable. " + ex.Message); }
                try { harmony.PatchAll(typeof(SignStrikes)); }
                catch (Exception ex) { Logger.LogWarning("Golden hits unavailable. " + ex.Message); }
                VariantHotbar.Install(harmony, Logger, icons, BaseItemPatch.Icon, BaseItemPatch.Model, GoldenShotgun.Icon);
                ShowNames.SettingChanged += Refresh;
                foreach (var group in Groups.Values)
                    group.Chance.SettingChanged += Refresh;
                Logger.LogInfo($"Loaded {count} cosmetic skins.");
            }
            catch (Exception ex)
            {
                Logger.LogError("Could not start CookiesScraps. " + ex);
                Shutdown();
            }
        }

        private void AddGroup(string type, string label, string map, List<ConfigEntryBase> controls)
        {
            var chance = Config.Bind("Custom skin chance", label + " (%)", 50, new ConfigDescription(
                "Ordinary skins only. 0 keeps the original and 100 selects a custom skin. Rare gold rolls separately.",
                new AcceptableValueRange<int>(0, 100)));
            Groups.Add(type, new SkinGroup(type, map, chance));
            controls.Add(chance);
        }

        private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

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
                        if (ClientRuntime.FileName(name, null) != name || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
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
                case "CD6CC1A9C3FCAEA7A86CC21DC590A65F7E607C218FD5C2F1AB6456530E0D94BF":
                    VariantHotbar.Register(map, "Flashlight", 0); break;
                case "3366B5C3209F881A58B5F805F91EEB73A8A8D6E2B3730C05DEC0CD1EB5B5F7AF":
                    VariantHotbar.Register(map, "Flashlight", 1); break;
                case "C476D7750F6DDA48EDA6A3AB495530CCB7604D7D3693F571DB64D76A6D3ECFCB":
                    VariantHotbar.Register(map, "ProFlashlight", 2); break;
                case "BA1A86AF4F5C2FB21561A06A2FB73FF55A15936B759C4C814224BABFEF75A891":
                    VariantHotbar.Register(map, "ProFlashlight", 3); break;
                case "BD1CB39087D61182B9ED7F69DC43014F5EB6413C2DF9B64548E409656A1CEEBD":
                    VariantHotbar.Register(map, "StopSign", 4); break;
                case "97089926D21016E50668F9BA773275E5B004B4873489538935FE62CB90693CA3":
                    CookieSignMesh.Art = map;
                    map.filterMode = FilterMode.Point;
                    map.wrapMode = TextureWrapMode.Clamp;
                    map.anisoLevel = 0;
                    map.mipMapBias = -3;
                    VariantHotbar.Register(map, "StopSign", 5); break;
                case "29F0852BA4A61E2417F43DFBD3DA5DDA0EC77CA789BF40A0F44579FBA89DAFD2":
                    VariantHotbar.Register(map, "YieldSign", 6); break;
                case "90C81926D3056D7D4883EF8E71F9BFAD6604A94EDDB139E46CE465C443570EC5":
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

        private static void Shutdown()
        {
            harmony.UnpatchSelf();
            VariantHotbar.Uninstall();
            TrophyService.Uninstall();
            Midas.Uninstall();
            VariantMemory.SessionEnded = null;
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
            BaseItemPatch.Clear();
            GoldenShotgun.Release();
            GoldenLamp.Release();
            GoldenSigns.Release();
            CookieSignMesh.Release();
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
        internal readonly string OriginalMap, Type;
        internal readonly ConfigEntry<int> Chance;
        internal readonly List<Skin> Skins = new List<Skin>();
        internal int TotalWeight;
        internal Skin Forced;
        internal int OverrideChance = -1;
        internal int EffectiveChance => OverrideChance < 0 ? Chance.Value : OverrideChance;

        internal SkinGroup(string type, string originalMap, ConfigEntry<int> chance)
        {
            Type = type;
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
