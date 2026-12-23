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
    [HarmonyPatch(typeof(PlayerControllerB), "SwitchToItemSlot")]
    internal static class VariantHotbar
    {
        private static readonly Dictionary<(string, Texture), Sprite> icons =
            new Dictionary<(string, Texture), Sprite>();
        private static readonly HashSet<Sprite> owned = new HashSet<Sprite>();
        // Generated from the bundled designs. Check the source assets, since a
        // custom pack may deliberately reuse a stock filename.
        private static readonly Dictionary<Texture, (string Type, int Index)> cells =
            new Dictionary<Texture, (string, int)>();
        private static Texture2D atlas;
        private static bool attempted;
        private const int Cell = 128;
        private static ConfigEntry<bool> enabled;
        private static Func<GrabbableObject, Texture> resolve;
        private static ManualLogSource log;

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

        private static void PrepareAtlas()
        {
            if (attempted || !enabled.Value) return;
            attempted = true;
            Texture2D texture = null;
            try
            {
                using (var stream = typeof(VariantHotbar).Assembly.GetManifestResourceStream("hotbar.png"))
                using (var reader = new BinaryReader(stream))
                {
                    texture = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                    {
                        name = "Cookies inventory icons", wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Trilinear
                    };
                    if (!texture.LoadImage(reader.ReadBytes((int)stream.Length), true) ||
                        texture.width % Cell != 0 || texture.height % Cell != 0)
                        throw new InvalidDataException("Invalid inventory atlas.");
                    atlas = texture;
                }
            }
            catch (Exception ex)
            {
                if (texture) Object.Destroy(texture);
                log.LogWarning("Using runtime previews. " + ex.Message);
            }
        }

        internal static void Install(Harmony harmony, ManualLogSource logger,
            ConfigEntry<bool> option, Func<GrabbableObject, Texture> lookup)
        {
            log = logger;
            resolve = lookup;
            try
            {
                harmony.PatchAll(typeof(VariantHotbar));
                enabled = option;
                PrepareAtlas();
                option.SettingChanged += OnChange;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Keeping game hotbar icons. " + ex.Message);
            }
        }

        [HarmonyPostfix]
        private static void Switched(PlayerControllerB __instance)
        {
            if (enabled == null || !enabled.Value || !__instance.IsOwner ||
                __instance != GameNetworkManager.Instance?.localPlayerController) return;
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
            if (!item || !item.itemProperties || !image || image.sprite != item.itemProperties.itemIcon) return;
            try { Apply(image, item, false); }
            catch (Exception ex) { log.LogWarning("Keeping original slot icon. " + ex.Message); }
        }

        private static void OnChange(object sender, EventArgs args)
        {
            PrepareAtlas();
            UpdateSlots(GameNetworkManager.Instance?.localPlayerController, null, !enabled.Value);
        }

        internal static void Refresh(GrabbableObject item)
        {
            if (enabled != null && enabled.Value && (item.isHeld || item.isPocketed))
                UpdateSlots(GameNetworkManager.Instance?.localPlayerController, item, false);
        }

        private static void UpdateSlots(PlayerControllerB player, GrabbableObject changed, bool restore)
        {
            var hud = HUDManager.Instance;
            if (!player || player != GameNetworkManager.Instance?.localPlayerController ||
                !hud || hud.itemSlotIcons == null || player.ItemSlots == null) return;
            try
            {
                int count = Math.Min(player.ItemSlots.Length, hud.itemSlotIcons.Length);
                for (int i = 0; i < count; i++)
                    if (!changed || player.ItemSlots[i] == changed)
                        Apply(hud.itemSlotIcons[i], player.ItemSlots[i], restore);
                if (!changed || player.ItemOnlySlot == changed)
                    Apply(hud.itemOnlySlotIcon, player.ItemOnlySlot, restore);
            }
            catch (Exception ex)
            {
                log.LogWarning("Could not update a hotbar slot. " + ex.Message);
            }
        }

        private static void Apply(Image slot, GrabbableObject item, bool restore)
        {
            if (!slot || !item || !item.itemProperties) return;
            var original = item.itemProperties.itemIcon;
            // Let other HUD mods keep any sprite they supplied.
            bool ours = owned.Contains(slot.sprite);
            if (!ours && slot.sprite != original) return;

            Texture map = restore ? null : resolve(item);
            if (!map)
            {
                if (ours) slot.sprite = original;
                return;
            }

            var key = (item.itemProperties.name, map);
            if (!icons.TryGetValue(key, out var sprite))
            {
                // Cache failed previews too. Never retry an unavailable shader on each switch.
                icons[key] = null;
                if (atlas && cells.TryGetValue(map, out var cell) && cell.Type == key.Item1)
                {
                    int cols = atlas.width / Cell;
                    var rect = new Rect((cell.Index % cols) * Cell, (cell.Index / cols) * Cell, Cell, Cell);
                    sprite = Sprite.Create(atlas, rect, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                }
                else sprite = RenderCustom(item, map, key.Item1);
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

        private static Sprite RenderCustom(GrabbableObject item, Texture map, string type)
        {
            var filter = item.GetComponent<MeshFilter>();
            if (!filter && item is FlashlightItem)
                foreach (var child in item.GetComponentsInChildren<MeshFilter>(true))
                    if (child.name == "Mesh") { filter = child; break; }
            if (!filter || !filter.sharedMesh) return null;
            var tex = IconRenderer.Draw(filter.sharedMesh, map, type, map.name == "Cookies gold foil");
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
                UpdateSlots(GameNetworkManager.Instance?.localPlayerController, null, true);
                enabled = null;
            }
            foreach (var sprite in owned)
            {
                if (!sprite) continue;
                if (sprite.texture != atlas) Object.Destroy(sprite.texture);
                Object.Destroy(sprite);
            }
            if (atlas) Object.Destroy(atlas);
            atlas = null;
            attempted = false;
            cells.Clear();
            icons.Clear();
            owned.Clear();
        }
    }
}
