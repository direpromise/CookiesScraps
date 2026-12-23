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
        private bool isScrap, showNames;
        private int lastChance = -1, lastValue;
        private ulong lastId;

        internal void Init(GrabbableObject target, SkinGroup skins)
        {
            item = target;
            group = skins;
            isScrap = item.itemProperties.isScrap;
            group.Active.Add(this);
            if (item.IsSpawned)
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
            for (int i = 0; i < 8 && item && !item.IsSpawned; i++)
                yield return null;
            if (item && !item.IsSpawned)
            {
                var delay = new WaitForSecondsRealtime(.25f);
                while (item && !item.IsSpawned)
                    yield return delay;
            }
            Refresh();
        }

        internal void Refresh()
        {
            if (!item || !item.IsSpawned)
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
            Skin next = group.Forced ?? group.Choose(value, id, chance);
            if (next == current)
                return;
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
                scan.headerText = appliedName = current.Name;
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

            internal Surface(MeshRenderer renderer, int slot)
            {
                this.renderer = renderer;
                this.slot = slot;
            }

            internal void Apply(Skin skin)
            {
                if (!renderer)
                    return;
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
                Block.SetTexture(BaseMap, skin.Map);
                renderer.SetPropertyBlock(Block, slot);
                applied = skin.Map;
            }
        }
    }
}
