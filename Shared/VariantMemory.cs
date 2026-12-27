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
        private static StartOfRound session;
        private static bool useStable;
        internal static Action SessionEnded { get; set; }

        internal static void Install(Harmony harmony, ManualLogSource log, ConfigEntry<bool> option)
        {
            stable = option;
            ClientRuntime.Hook(harmony, log, typeof(StartOfRound), "OnDestroy", typeof(VariantMemory), nameof(Reset));
        }


        // Network IDs survive movement and stacking, but can be reassigned on
        // reload. Stable mode groups identical types and prices across saves.
        internal static ulong Get(GrabbableObject item)
        {
            if (!item || !item.itemProperties) return 0;
            // Changing this setting mid-lobby must never reroll a sale or weapon.
            var round = StartOfRound.Instance;
            if (!ReferenceEquals(round, session) || !round)
            {
                session = round;
                useStable = stable != null && stable.Value;
            }
            return useStable
                ? VariantRoll.StableId(item.itemProperties.itemId)
                : item.NetworkObjectId;
        }

        internal static int RollValue(GrabbableObject item) =>
            item && item.itemProperties && item.itemProperties.isScrap ? item.scrapValue : 0;

        private static void Reset()
        {
            session = null;
            ClientRuntime.ResetWarnings();
            try { SessionEnded?.Invoke(); }
            catch (Exception e) { ClientRuntime.WarnOnce("Could not retire all variants.", e); }
            finally { VariantHotbar.ClearSession(); }
        }

        internal static void Uninstall()
        {
            stable = null;
            Reset();
            SessionEnded = null;
        }
    }
}
