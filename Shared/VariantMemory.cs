using System;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace CookiesShared
{
    // Variant selection consumes only vanilla data. Guests never request state
    // from the host or alter any item, price, save record or network object.
    internal static class VariantMemory
    {
        private static ConfigEntry<bool> stable;
        private static Action refresh;
        internal static Action SessionEnded { get; set; }

        internal static void Install(Harmony harmony, ManualLogSource log, ConfigEntry<bool> option, Action onChange)
        {
            stable = option;
            refresh = onChange;
            stable.SettingChanged -= Changed;
            stable.SettingChanged += Changed;
            ClientRuntime.Hook(harmony, log, typeof(StartOfRound), "OnDestroy", typeof(VariantMemory), nameof(Reset));
        }

        private static void Changed(object sender, EventArgs args) => refresh?.Invoke();

        // Network IDs survive movement and stacking, but can be reassigned on
        // reload. Stable mode groups identical types and prices across saves.
        internal static ulong Get(GrabbableObject item)
        {
            if (!item || !item.itemProperties) return 0;
            return stable != null && stable.Value
                ? VariantRoll.StableId(item.itemProperties.itemId)
                : item.NetworkObjectId;
        }

        internal static int RollValue(GrabbableObject item) =>
            item && item.itemProperties && item.itemProperties.isScrap ? item.scrapValue : 0;

        private static void Reset()
        {
            SessionEnded?.Invoke();
            VariantHotbar.ClearSession();
        }

        internal static void Uninstall()
        {
            if (stable != null) stable.SettingChanged -= Changed;
            stable = null;
            refresh = null;
            Reset();
            SessionEnded = null;
        }
    }
}
