using System.Collections;
using System.Collections.Generic;
using CookiesShared;
using HarmonyLib;
using UnityEngine;

namespace CookiesScraps
{
    [HarmonyPatch(typeof(GrabbableObject))]
    internal static class BaseItemPatch
    {
        [HarmonyPostfix, HarmonyPatch(nameof(GrabbableObject.Start))]
        [HarmonyAfter(VariantHotbar.RuntimeIconsId)]
        private static void AfterStart(GrabbableObject __instance)
        {
            if (!__instance.itemProperties ||
                !CookiesScrapsBase.Groups.TryGetValue(__instance.itemProperties.name, out var group) ||
                group.TotalWeight == 0 || __instance.GetComponent<ScrapSkin>())
                return;

            __instance.gameObject.AddComponent<ScrapSkin>().Init(__instance, group);
        }

        // A late join or a moon spawn can deliver the host's value after Start.
        [HarmonyPostfix, HarmonyPatch(nameof(GrabbableObject.SetScrapValue))]
        private static void AfterValue(GrabbableObject __instance)
        {
            VariantMemory.ObserveValue(__instance);
            if (__instance.TryGetComponent<ScrapSkin>(out var skin))
                skin.Refresh();
        }
    }

    internal sealed class ScrapSkin : MonoBehaviour
    {
        private static readonly int BaseMap = Shader.PropertyToID("_BaseColorMap");
        private List<Surface> surfaces;
        private GrabbableObject item;
        private SkinGroup group;
        internal Texture IconMap => current?.Map;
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
            if (item.IsSpawned && !VariantHotbar.TakingPhoto(item.itemProperties))
                Refresh();
            else
                StartCoroutine(WaitForSpawn());
        }

        private void FindSurfaces()
        {
            surfaces = new List<Surface>();
            foreach (var renderer in item.GetComponentsInChildren<MeshRenderer>(true))
            {
                // Match the original texture on the housing and strap. Never edit
                // the flashlight bulb, beam, scan trigger or shared material.
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (!material || !material.HasProperty(BaseMap))
                        continue;
                    var map = material.GetTexture(BaseMap);
                    if (map && map.name == group.OriginalMap)
                        surfaces.Add(new Surface(renderer, i));
                }
            }
            scan = item.GetComponentInChildren<ScanNodeProperties>(true);
        }

        private IEnumerator WaitForSpawn()
        {
            waiting = true;
            for (int i = 0; i < 8 && item && !item.IsSpawned; i++)
                yield return null;
            if (item && !item.IsSpawned)
            {
                var delay = new WaitForSecondsRealtime(.25f);
                while (item && !item.IsSpawned)
                    yield return delay;
            }
            // Only newly rendered base icons need this brief delay. A stalled
            // or disabled third-party camera must never disable a world skin.
            float deadline = Time.realtimeSinceStartup + 2f;
            while (item && VariantHotbar.TakingPhoto(item.itemProperties) &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;
            waiting = false;
            Refresh();
        }

        internal void Refresh()
        {
            if (waiting || !item || !item.IsSpawned)
                return;

            // Only the roll inputs affect a skin. A scanner toggle never rerolls it.
            int value = isScrap ? VariantMemory.RollValue(item) : 0;
            ulong id = VariantMemory.Get(item);
            int chance = group.EffectiveChance;
            bool names = CookiesScrapsBase.ShowNames.Value;
            if (chance == lastChance && value == lastValue && id == lastId && lastForced == group.Forced)
            {
                if (names != showNames || GoldenSigns.Special(current))
                    UpdateName(names);
                return;
            }
            lastValue = value;
            lastId = id;
            lastChance = chance;
            lastForced = group.Forced;
            Skin next = GoldenSigns.Roll(item.itemProperties.name, value, id) ??
                group.Forced ?? group.Choose(value, id, chance);
            if (next == current)
            {
                if (GoldenSigns.Special(current)) UpdateName(names);
                return;
            }
            if (surfaces == null)
                FindSurfaces();
            if (surfaces.Count == 0)
                return;
            foreach (var surface in surfaces)
                surface.Apply(next);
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
                if (GoldenSigns.Special(current) && item.IsServer && CookiesScrapsBase.NormalHost && CookiesScrapsBase.HostBonus.Value)
                    appliedName += " ($" + SignSale.Adjust(item, item.scrapValue) + " sale)";
                scan.headerText = appliedName;
            }
            else if (appliedName != null)
            {
                if (scan.headerText == appliedName)
                    scan.headerText = originalName;
                appliedName = null;
            }
        }

        private void OnDestroy() => group?.Active.Remove(this);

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
                if (slot != 0 || !renderer.TryGetComponent<MeshFilter>(out var filter)) return false;
                var mesh = filter.sharedMesh;
                if (!mesh || mesh.subMeshCount != 1) return false;
                var cookie = CookieSignMesh.Model;
                originalMesh = mesh;
                modelFilter = filter;
                filter.sharedMesh = cookie;
                return true;
            }

            internal Surface(MeshRenderer renderer, int slot)
            {
                this.renderer = renderer;
                this.slot = slot;
            }

            internal void Apply(Skin skin)
            {
                if (!renderer)
                    return;
                var cookie = skin != null && skin.Type == "StopSign" && skin.Map == CookieSignMesh.Art;
                if ((cookie || modelFilter) && !SetCookieModel(cookie))
                    skin = null;
                bool gold = GoldenSigns.Special(skin);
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
                if (gold && !skin.Map)
                    GoldenSigns.Prepare(skin, renderer.sharedMaterials[slot].GetTexture(BaseMap));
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
                if (gold)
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
