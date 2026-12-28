using System.Collections;
using System.Collections.Generic;
using CookiesShared;
using HarmonyLib;
using UnityEngine;

namespace CookiesScraps
{
    internal static class BaseItemPatch
    {
        private static readonly Dictionary<GrabbableObject, ScrapSkin> views =
            new Dictionary<GrabbableObject, ScrapSkin>();

        internal static void Install(Harmony harmony, BepInEx.Logging.ManualLogSource log)
        {
            ClientRuntime.Hook(harmony, log, typeof(GrabbableObject), "Start", typeof(BaseItemPatch),
                nameof(AfterStart), signature: System.Type.EmptyTypes);
            ClientRuntime.Hook(harmony, log, typeof(GrabbableObject), "SetScrapValue", typeof(BaseItemPatch),
                nameof(AfterValue), signature: new[] { typeof(int) });
            ClientRuntime.Hook(harmony, log, typeof(GrabbableObject), "EquipItem", typeof(BaseItemPatch),
                nameof(AfterEquip), signature: System.Type.EmptyTypes);
        }


        internal static void Clear()
        {
            views.Clear();
            foreach (var group in CookiesScrapsBase.Groups.Values) group.Active.Clear();
            SignGlitter.ResetView();
            SignStrikes.Reset();
            GoldenLamp.ResetLights();
            GoldenShotgun.Clear();
            Midas.Clear();
            TrophyItem.ClearViews();
        }

        internal static void Forget(GrabbableObject item)
        {
            if (!ReferenceEquals(item, null)) views.Remove(item);
        }

        internal static Texture Icon(GrabbableObject item) =>
            views.TryGetValue(item, out var skin) && skin ? skin.IconMap : null;

        internal static Mesh Model(GrabbableObject item) =>
            views.TryGetValue(item, out var skin) && skin ? skin.Model : null;

        [HarmonyAfter(VariantHotbar.RuntimeIconsId)]
        private static void AfterStart(GrabbableObject __instance)
        {
            try { Attach(__instance); }
            catch (System.Exception e) { ClientRuntime.WarnOnce("Using original scrap appearance.", e); }
        }

        private static void Attach(GrabbableObject __instance)
        {
            if (!__instance || !__instance.itemProperties) return;
            if (__instance is ShotgunItem gun)
            {
                GoldenShotgun.Attach(gun);
                return;
            }
            string type = __instance.itemProperties.name;
            if (type == "GoldBar")
            {
                TrophyService.ObserveBar(__instance);
                return;
            }
            if (!CookiesScrapsBase.Groups.TryGetValue(type, out var group) ||
                views.ContainsKey(__instance)) return;
            var skin = __instance.gameObject.AddComponent<ScrapSkin>();
            views.Add(__instance, skin);
            skin.Init(__instance, group);
        }

        // A previously inactive world item may have spawned after the bounded wait.
        private static void AfterEquip(GrabbableObject __instance)
        {
            if (__instance && __instance.IsSpawned && !VariantHotbar.TakingPhoto(__instance.itemProperties))
                AfterValue(__instance);
        }

        private static void AfterValue(GrabbableObject __instance)
        {
            try { Refresh(__instance); }
            catch (System.Exception e) { ClientRuntime.WarnOnce("Skipping scrap refresh.", e); }
        }

        internal static void Refresh(GrabbableObject item)
        {
            if (item && views.TryGetValue(item, out var skin) && skin) skin.Refresh();
        }
    }

    internal sealed class ScrapSkin : MonoBehaviour
    {
        private static readonly int BaseMap = Shader.PropertyToID("_BaseColorMap");
        private List<Surface> surfaces;
        private GrabbableObject item;
        private SkinGroup group;
        internal Texture IconMap => current?.Map;
        internal Mesh Model { get; private set; }
        private Skin current, lastForced;
        private ScanNodeProperties scan;
        private string originalName, appliedName;
        private bool isScrap, showNames, waiting;
        private int lastChance = -1, lastValue;
        private ulong lastId;

        internal void Init(GrabbableObject target, SkinGroup skins)
        {
            item = target;
            group = skins;
            isScrap = item.itemProperties.isScrap;
            group.Active.Add(this);
            OnEnable();
        }

        private void OnEnable()
        {
            if (!item || !isActiveAndEnabled) return;
            waiting = false;
            if (item.IsSpawned && !VariantHotbar.TakingPhoto(item.itemProperties))
                Refresh();
            else
                StartCoroutine(WaitForSpawn());
        }

        private void OnDisable()
        {
            if (!waiting) return;
            StopAllCoroutines();
            waiting = false;
        }

        private void FindSurfaces()
        {
            surfaces = new List<Surface>();
            foreach (var renderer in item.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Match the original texture on the housing and strap. Never edit
                // the flashlight bulb, beam, scan trigger or shared material.
                if (!renderer) continue;
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (!material || !material.HasProperty(BaseMap))
                        continue;
                    var map = material.GetTexture(BaseMap);
                    if (map && map.name == group.OriginalMap)
                    {
                        renderer.TryGetComponent<MeshFilter>(out var filter);
                        if (!Model && filter) Model = filter.sharedMesh;
                        surfaces.Add(new Surface(renderer, i, filter, map));
                    }
                }
            }
            scan = item.GetComponentInChildren<ScanNodeProperties>(true);
        }

        private IEnumerator WaitForSpawn()
        {
            waiting = true;
            yield return VariantHotbar.WaitForAppearance(item);
            waiting = false;
            Refresh();
        }

        internal void Refresh()
        {
            if (waiting || !item || !item.itemProperties || !item.IsSpawned)
                return;

            // Only the roll inputs affect a skin. A scanner toggle never rerolls it.
            int value = isScrap ? VariantMemory.RollValue(item) : 0;
            ulong id = VariantMemory.Get(item);
            int chance = group.EffectiveChance;
            bool names = CookiesScrapsBase.ShowNames.Value;
            if (chance == lastChance && value == lastValue && id == lastId && lastForced == group.Forced)
            {
                if (names != showNames)
                    UpdateName(names);
                return;
            }
            lastValue = value;
            lastId = id;
            lastChance = chance;
            lastForced = group.Forced;
            Skin next = GoldenLamp.Roll(group.Type, item.NetworkObjectId) ?? GoldenSigns.Roll(group.Type, value, id) ??
                group.Forced ?? group.Choose(value, id, chance);
            if (next == current)
            {
                if (names != showNames) UpdateName(names);
                return;
            }
            if (surfaces == null)
                FindSurfaces();
            if (surfaces.Count == 0)
                return;
            foreach (var surface in surfaces)
                surface.Apply(next);
            if (GoldenLamp.Special(next) && item is FlashlightItem light && !light.TryGetComponent<GoldenLamp>(out _))
                light.gameObject.AddComponent<GoldenLamp>().Bind(light);
            current = next;
            VariantHotbar.Refresh(item);
            UpdateName(names);
        }

        private void UpdateName(bool names)
        {
            showNames = names;
            if (!scan)
                return;
            if (names && current != null)
            {
                if (scan.headerText != appliedName)
                    originalName = scan.headerText;
                appliedName = current.Name;
                scan.headerText = appliedName;
            }
            else if (appliedName != null)
            {
                if (scan.headerText == appliedName)
                    scan.headerText = originalName;
                appliedName = null;
            }
        }

        private void OnDestroy()
        {
            BaseItemPatch.Forget(item);
            group?.Active.Remove(this);
        }

        internal void Remove()
        {
            StopAllCoroutines();
            if (current != null)
            {
                foreach (var surface in surfaces)
                    surface.Apply(null);
                UpdateName(false);
            }
            Destroy(this);
        }

        private sealed class Surface
        {
            private readonly MeshRenderer renderer;
            private readonly int slot;
            private readonly MaterialPropertyBlock original = new MaterialPropertyBlock();
            // Unity copies a block on assignment, so the scratch block can be reused.
            private static readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
            private Texture2D applied;
            private bool goldApplied;


            private SignGlitter glitter;
            private readonly MeshFilter filter;
            private readonly Texture source;
            private MeshFilter modelFilter;
            private Mesh originalMesh;

            // A cookie preset can be turned off or swapped while the item is held.
            // Only restore a mesh if our own replacement is still installed.
            private bool SetCookieModel(bool enable)
            {
                if (modelFilter)
                {
                    bool ours = modelFilter.sharedMesh == CookieSignMesh.Model;
                    if (enable && ours) return true;
                    if (ours) modelFilter.sharedMesh = originalMesh;
                    originalMesh = null;
                    modelFilter = null;
                }
                if (!enable) return true;
                if (slot != 0 || !filter) return false;
                var mesh = filter.sharedMesh;
                if (!mesh || mesh.subMeshCount != 1) return false;
                var cookie = CookieSignMesh.Model;
                originalMesh = mesh;
                modelFilter = filter;
                filter.sharedMesh = cookie;
                return true;
            }

            internal Surface(MeshRenderer renderer, int slot, MeshFilter filter, Texture source)
            {
                this.renderer = renderer;
                this.slot = slot;
                this.filter = filter;
                this.source = source;
            }

            internal void Apply(Skin skin)
            {
                if (!renderer)
                    return;
                var cookie = skin != null && skin.Type == "StopSign" && skin.Map == CookieSignMesh.Art;
                if ((cookie || modelFilter) && !SetCookieModel(cookie))
                    skin = null;
                bool lamp = GoldenLamp.Special(skin);
                bool gold = lamp || GoldenSigns.Special(skin);
                if (goldApplied && !gold)
                {
                    goldApplied = false;
                    if (glitter) glitter.Remove();
                    renderer.GetPropertyBlock(Block, slot);
                    if (Block.GetTexture(BaseMap) == applied)
                        renderer.SetPropertyBlock(original.isEmpty ? null : original, slot);
                    applied = null;
                    if (skin == null) return;
                }
                if (lamp) GoldenLamp.Prepare(skin, source);
                else if (gold && !skin.Map) GoldenSigns.Prepare(skin, source);
                renderer.GetPropertyBlock(Block, slot);
                if (skin == null)
                {
                    if (Block.GetTexture(BaseMap) == applied)
                        renderer.SetPropertyBlock(original.isEmpty ? null : original, slot);
                    applied = null;
                    return;
                }
                if (!applied || Block.GetTexture(BaseMap) != applied)
                    renderer.GetPropertyBlock(original, slot);
                if (Block.isEmpty)
                    renderer.GetPropertyBlock(Block);
                if (lamp)
                {
                    goldApplied = true;
                    GoldenLamp.Polish(Block);
                }
                else if (gold)
                {
                    if (!glitter) glitter = renderer.gameObject.AddComponent<SignGlitter>();
                    goldApplied = true;
                    glitter.Apply(renderer, Block, skin == GoldenSigns.Stop);
                }
                if (skin.Map) Block.SetTexture(BaseMap, skin.Map);
                renderer.SetPropertyBlock(Block, slot);
                applied = skin.Map;
            }
        }
    }
}
