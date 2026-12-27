using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using BepInEx.Configuration;
using BepInEx.Logging;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CookiesShared
{
    // Both mods keep their own sprite cache. Never write to the shared Item asset.
    internal static class VariantHotbar
    {
        private static readonly Dictionary<(Item, Texture), Sprite> icons =
            new Dictionary<(Item, Texture), Sprite>();
        private static readonly HashSet<Sprite> owned = new HashSet<Sprite>();
        // Generated from the bundled designs. Check the source assets, since a
        // custom pack may deliberately reuse a stock filename.
        private static readonly Dictionary<Texture, (string Type, int Index)> cells =
            new Dictionary<Texture, (string, int)>();
        private static Texture2D atlas, rotatedAtlas;
        private static bool attempted, rotatedAttempted;
        private const int Cell = 128;
        private static ConfigEntry<bool> enabled;
        private static Func<GrabbableObject, Texture> resolve;
        private static Func<GrabbableObject, Mesh> model;
        private static Func<GrabbableObject, Sprite> specialIcon;
        private static bool warned;
        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            log.LogWarning("Keeping original slot icon. " + ex.Message);
        }
        private static ManualLogSource log;

        internal const string RuntimeIconsId = "com.github.lethalcompanymodding.runtimeicons";
        private static System.Collections.IDictionary overrides;
        private static Func<Item, string> itemPath;
        private static Sprite loading, rendering;

        // RuntimeIcons photographs a live item for its shared icon. Do not let
        // the first sign skin end up on every unskinned sign.
        internal static bool TakingPhoto(Item item)
        {
            if ((!loading && !rendering) || !item) return false;
            var icon = item.itemIcon;
            return icon && (ReferenceEquals(icon, loading) || ReferenceEquals(icon, rendering));
        }

        private static readonly Dictionary<Item, bool> poses = new Dictionary<Item, bool>();

        // BetterRotations is a data pack. Query the winning override once per item
        // type, without scanning plugin folders or decoding its PNGs a second time.
        private static void ConnectRuntimeIcons(Harmony harmony)
        {
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(RuntimeIconsId, out var plugin))
                return;
            try
            {
                var instance = plugin.Instance;
                if (!instance) return;
                var type = instance.GetType();
                var assembly = type.Assembly;
                var refresh = assembly.GetType("RuntimeIcons.Utils.HudUtils")?.GetMethod(
                    "UpdateIconsInHUD", new[] { typeof(Item) });
                if (refresh != null && refresh.IsStatic)
                    harmony.Patch(refresh, postfix: new HarmonyMethod(typeof(VariantHotbar), nameof(RuntimeRefreshed)));
                else
                    log.LogWarning("RuntimeIcons HUD callback unavailable. Keeping pickup previews.");

                loading = type.GetProperty("LoadingSprite")?.GetValue(null) as Sprite;
                rendering = type.GetProperty("LoadingSprite2")?.GetValue(null) as Sprite;
                var path = assembly.GetType("RuntimeIcons.Utils.ItemCategory")?.GetMethod(
                    "GetPathForItem", new[] { typeof(Item) });
                if (path == null || !path.IsStatic) return;
                itemPath = (Func<Item, string>)Delegate.CreateDelegate(typeof(Func<Item, string>), path);
                overrides = AccessTools.Field(type, "OverrideMap")?.GetValue(null) as System.Collections.IDictionary;
            }
            catch (Exception ex)
            {
                log.LogWarning("RuntimeIcons integration limited. " + ex.Message);
            }
        }

        // RuntimeIcons can finish work after a pickup and rewrite all slots for
        // the same Item. Restore the individual skins for that item only.
        private static void RuntimeRefreshed(Item __0)
        {
            if (enabled == null || !enabled.Value || !__0) return;
            UpdateSlots(ClientRuntime.Local, null, false, __0);
        }

        private static bool HasRotation(Item item, string type)
        {
            if (overrides == null || itemPath == null) return false;
            if (poses.TryGetValue(item, out bool found)) return found;
            try
            {
                var entry = overrides[itemPath(item).Replace('\\', '/')];
                if (entry != null &&
                    entry.GetType().GetProperty("ItemRotation")?.GetValue(entry) is Vector3 model &&
                    entry.GetType().GetProperty("StageRotation")?.GetValue(entry) is Vector3 stage)
                {
                    // Match the poses used to bake the alternate atlas. Unrelated
                    // overrides and an installation of RuntimeIcons alone stay native.
                    found = type == "GiftBox"
                        ? model == new Vector3(-90, 20, -40) && stage == new Vector3(-15, 0, 0)
                        : type == "StopSign" || type == "YieldSign"
                            ? model == new Vector3(-90, 0, -160) && stage == new Vector3(0, 10, -40)
                            : (type == "Flashlight" || type == "ProFlashlight") &&
                              model == new Vector3(0, 50, 0) && stage == new Vector3(-30, 0, -40);
                }
            }
            catch (Exception ex) { log.LogWarning("Using regular inventory pose. " + ex.Message); }
            return poses[item] = found;
        }

        internal static string Fingerprint(Stream data)
        {
            try
            {
                using (var sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
            }
            catch (Exception) { return null; }
        }

        internal static void Register(Texture map, string type, int index)
        {
            if (map && index >= 0) cells[map] = (type, index);
        }

        private static Texture2D GetAtlas(bool rotated)
        {
            if (rotated ? rotatedAttempted : attempted) return rotated ? rotatedAtlas : atlas;
            if (rotated) rotatedAttempted = true;
            else attempted = true;
            Texture2D texture = null;
            try
            {
                using (var stream = typeof(VariantHotbar).Assembly.GetManifestResourceStream(rotated ? "rotated.png" : "hotbar.png"))
                using (var reader = new BinaryReader(stream))
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                    {
                        name = rotated ? "Cookies rotated icons" : "Cookies inventory icons", wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Trilinear
                    };
                    if (!texture.LoadImage(reader.ReadBytes((int)stream.Length), true) ||
                        texture.width % Cell != 0 || texture.height % Cell != 0)
                        throw new InvalidDataException("Invalid inventory atlas.");
                    if (rotated) rotatedAtlas = texture;
                    else atlas = texture;
                    return texture;
                }
            }
            catch (Exception ex)
            {
                if (texture) Object.Destroy(texture);
                log.LogWarning("Using runtime previews. " + ex.Message);
                return null;
            }
        }

        internal static void Install(Harmony harmony, ManualLogSource logger,
            ConfigEntry<bool> option, Func<GrabbableObject, Texture> lookup, Func<GrabbableObject, Mesh> mesh,
            Func<GrabbableObject, Sprite> special = null)
        {
            log = logger;
            resolve = lookup;
            model = mesh;
            specialIcon = special;
            try
            {
                if (!ClientRuntime.Hook(harmony, logger, typeof(PlayerControllerB), "SwitchToItemSlot",
                    typeof(VariantHotbar), nameof(Switched))) return;
                enabled = option;
                ConnectRuntimeIcons(harmony);
                option.SettingChanged += OnChange;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Keeping game hotbar icons. " + ex.Message);
            }
        }

        private static void Switched(PlayerControllerB __instance)
        {
            if (enabled == null || !enabled.Value || !__instance || __instance != ClientRuntime.Local) return;
            var hud = HUDManager.Instance;
            if (!hud) return;
            // v81 writes at most one icon on a switch. Slot 50 is its item-only slot.
            int index = __instance.currentItemSlot;
            if (index == 50)
                OnPickup(hud.itemOnlySlotIcon, __instance.ItemOnlySlot);
            else if (index >= 0 && __instance.ItemSlots != null && index < __instance.ItemSlots.Length &&
                hud.itemSlotIcons != null && index < hud.itemSlotIcons.Length)
                OnPickup(hud.itemSlotIcons[index], __instance.ItemSlots[index]);
        }

        private static void OnPickup(Image image, GrabbableObject item)
        {
            if (!item || !image) return;
            try { Apply(image, item, false); }
            catch (Exception ex) { Warn(ex); }
        }

        private static void OnChange(object sender, EventArgs args)
        {
            UpdateSlots(ClientRuntime.Local, null, !enabled.Value);
        }

        internal static void Refresh(GrabbableObject item)
        {
            if (enabled != null && enabled.Value && item && (item.isHeld || item.isPocketed))
                UpdateSlots(ClientRuntime.Local, item, false);
        }

        private static void UpdateSlots(PlayerControllerB player, GrabbableObject changed, bool restore, Item refreshed = null)
        {
            var hud = HUDManager.Instance;
            if (!player ||
                !hud || hud.itemSlotIcons == null || player.ItemSlots == null) return;
            try
            {
                int count = Math.Min(player.ItemSlots.Length, hud.itemSlotIcons.Length);
                for (int i = 0; i < count; i++)
                    if ((!changed || player.ItemSlots[i] == changed) &&
                        (!refreshed || (player.ItemSlots[i] && player.ItemSlots[i].itemProperties == refreshed)))
                        Apply(hud.itemSlotIcons[i], player.ItemSlots[i], restore);
                if ((!changed || player.ItemOnlySlot == changed) &&
                    (!refreshed || (player.ItemOnlySlot && player.ItemOnlySlot.itemProperties == refreshed)))
                    Apply(hud.itemOnlySlotIcon, player.ItemOnlySlot, restore);
            }
            catch (Exception ex)
            {
                Warn(ex);
            }
        }

        private static void Apply(Image slot, GrabbableObject item, bool restore)
        {
            if (!slot || !item || !item.itemProperties) return;
            var original = item.itemProperties.itemIcon;
            // Let other HUD mods keep any sprite they supplied.
            bool ours = owned.Contains(slot.sprite);
            if (!ours && slot.sprite != original) return;

            if (!restore && specialIcon != null)
            {
                var special = specialIcon(item);
                if (special)
                {
                    owned.Add(special);
                    if (slot.sprite != special) slot.sprite = special;
                    return;
                }
            }

            Texture map = restore ? null : resolve(item);
            if (!map)
            {
                if (ours) slot.sprite = original;
                return;
            }

            var key = (item.itemProperties, map);
            if (!icons.TryGetValue(key, out var sprite))
            {
                // Cache failed previews too. Never retry an unavailable shader on each switch.
                icons[key] = null;
                string type = item.itemProperties.name;
                bool rotated = HasRotation(item.itemProperties, type);
                var sheet = cells.TryGetValue(map, out var cell) && cell.Type == type ? GetAtlas(rotated) : null;
                if (sheet && cell.Index < (sheet.width / Cell) * (sheet.height / Cell))
                {
                    int cols = sheet.width / Cell;
                    var rect = new Rect((cell.Index % cols) * Cell, (cell.Index / cols) * Cell, Cell, Cell);
                    sprite = Sprite.Create(sheet, rect, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                }
                else sprite = RenderCustom(item, map, type, rotated);
                if (sprite)
                {
                    sprite.name = "Cookies " + map.name;
                    icons[key] = sprite;
                    owned.Add(sprite);
                }
            }
            var desired = sprite ? sprite : original;
            if (slot.sprite != desired) slot.sprite = desired;
        }

        private static Sprite RenderCustom(GrabbableObject item, Texture map, string type, bool rotated)
        {
            var mesh = model(item);
            if (!mesh) return null;
            var tex = IconRenderer.Draw(mesh, map, type, map.name == "Cookies gold foil", rotated);
            try
            {
                return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(.5f, .5f),
                    100f, 0, SpriteMeshType.FullRect);
            }
            catch
            {
                Object.Destroy(tex);
                throw;
            }
        }

        internal static void Uninstall()
        {
            if (enabled != null)
            {
                enabled.SettingChanged -= OnChange;
                UpdateSlots(ClientRuntime.Local, null, true);
                enabled = null;
            }
            ClearSession();
            if (atlas) Object.Destroy(atlas);
            if (rotatedAtlas) Object.Destroy(rotatedAtlas);
            rotatedAtlas = atlas = null;
            rotatedAttempted = attempted = false;
            overrides = null;
            loading = rendering = null;
            itemPath = null;
            resolve = null;
            model = null;
            specialIcon = null;
            cells.Clear();
        }

        internal static void ClearSession()
        {
            warned = false;
            foreach (var sprite in owned)
            {
                if (!sprite) continue;
                if (sprite.texture != atlas && sprite.texture != rotatedAtlas) Object.Destroy(sprite.texture);
                Object.Destroy(sprite);
            }
            poses.Clear();
            icons.Clear();
            owned.Clear();
        }
    }
}
