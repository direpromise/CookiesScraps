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

        // Give network spawn and RuntimeIcons independent deadlines. Check
        // the common case each frame, then back off only the delayed items.
        internal static System.Collections.IEnumerator WaitForAppearance(GrabbableObject item)
        {
            var owner = StartOfRound.Instance;
            float start = Time.realtimeSinceStartup;
            WaitForSecondsRealtime slow = null;
            while (item && !item.IsSpawned)
            {
                if (!ReferenceEquals(owner, StartOfRound.Instance) && !ReferenceEquals(owner, null)) yield break;
                float elapsed = Time.realtimeSinceStartup - start;
                if (elapsed >= 30f) yield break;
                if (elapsed > .5f && slow == null) slow = new WaitForSecondsRealtime(.15f);
                yield return slow;
            }
            start = Time.realtimeSinceStartup;
            while (item && item.IsSpawned && TakingPhoto(item.itemProperties))
            {
                float elapsed = Time.realtimeSinceStartup - start;
                // Loading sprites can remain assigned if a third-party camera stops.
                if (elapsed >= 15f) yield break;
                if (elapsed > .5f && slow == null) slow = new WaitForSecondsRealtime(.15f);
                yield return slow;
            }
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

        internal static CollectionPanel.Entry Preview(string title, string group, Texture map, int template = -1)
        {
            var e = new CollectionPanel.Entry { Label = title, Group = group, Map = map };
            if (map && cells.TryGetValue(map, out var cell)) template = cell.Index;
            if (template < 0) return e;
            var sheet = GetAtlas(false);
            if (!sheet) return e;
            int cols = sheet.width / Cell, rows = sheet.height / Cell;
            if (template >= cols * rows) return e;
            e.Map = sheet;
            e.Crop = new Rect((template % cols)/(float)cols, (template / cols)/(float)rows, 1f/cols, 1f/rows);
            return e;
        }

        private static readonly Dictionary<(Mesh, Texture, string, bool), Texture2D> pictures =
            new Dictionary<(Mesh, Texture, string, bool), Texture2D>();

        // Gallery and HUD share a render only for identical geometry and rotation.
        private static Texture2D Picture(Mesh mesh, Texture map, string type, bool rotated)
        {
            var key = (mesh, map, type, rotated);
            if (!pictures.TryGetValue(key, out var result))
            {
                try { result = IconRenderer.Draw(mesh, map, type, map.name == "Cookies gold foil", rotated); }
                catch (Exception e) { Warn(e); }
                pictures[key] = result;
            }
            return result;
        }

        private static readonly Dictionary<string, GameObject> prefabs = new Dictionary<string, GameObject>();
        private static int indexedFrame = -1;
        internal static GameObject Prefab(string name)
        {
            // Gallery only. Never instantiate a live item or call its gameplay scripts.
            var round=StartOfRound.Instance;
            if (prefabs.TryGetValue(name, out var cached) && cached) return cached;
            if (round && round.allItemsList && round.allItemsList.itemsList != null)
                foreach (var item in round.allItemsList.itemsList)
                    if (item && item.name==name && item.spawnPrefab) return prefabs[name] = item.spawnPrefab;
            if (indexedFrame != Time.frameCount)
            {
                indexedFrame = Time.frameCount;
                foreach (var item in Resources.FindObjectsOfTypeAll<Item>())
                    if (item && item.spawnPrefab) prefabs[item.name] = item.spawnPrefab;
            }
            return prefabs.TryGetValue(name, out var found) && found ? found : null;
        }
        internal static CollectionPanel.Entry ModelCard(string title,string group,string type,Texture map,MeshFilter filter)
        {
            var entry=Preview(title,group,map);
            if (!map || !filter || !filter.sharedMesh || entry.Map!=map) return entry;
            entry.Prepare = card =>
            {
                card.Prepare = null;
                if (!filter || !filter.sharedMesh || !map) return;
                var tex = Picture(filter.sharedMesh, map, type, false);
                if (tex) card.Map=tex;
            };
            return entry;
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
            var tex = Picture(mesh, map, type, rotated);
            return tex ? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(.5f, .5f),
                100f, 0, SpriteMeshType.FullRect) : null;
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

        // A statue's sprite and texture belong to that single pickup.
        internal static void ReleasePrivateIcon(Sprite sprite)
        {
            if (!sprite) return;
            owned.Remove(sprite);
            if (sprite.texture) Object.Destroy(sprite.texture);
            Object.Destroy(sprite);
        }

        internal static void ClearSession()
        {
            CollectionPanel.Dismiss();
            prefabs.Clear();
            indexedFrame = -1;

            warned = false;
            var textures = new HashSet<Texture2D>(pictures.Values);
            foreach (var sprite in owned)
            {
                if (!sprite) continue;
                // Non-atlas special icons (statues and guns) own their textures.
                var tex = sprite.texture;
                if (tex && tex != atlas && tex != rotatedAtlas) textures.Add(tex);
                Object.Destroy(sprite);
            }
            foreach (var tex in textures) if (tex) Object.Destroy(tex);
            pictures.Clear();
            poses.Clear();
            icons.Clear();
            owned.Clear();
        }
    }
}
