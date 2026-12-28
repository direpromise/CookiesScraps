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
            ClientRuntime.Hook(harmony, log, typeof(StartOfRound), "Awake", typeof(VariantMemory),
                nameof(Begin), signature: Type.EmptyTypes);
            ClientRuntime.Hook(harmony, log, typeof(StartOfRound), "OnDestroy", typeof(VariantMemory),
                nameof(End), signature: Type.EmptyTypes);
            Begin(StartOfRound.Instance);
        }

        // The first query can occur before Awake finishes. Never re-read a
        // pending config change for the same lobby, even on an empty ship.
        private static void Begin(StartOfRound __instance)
        {
            if (!__instance || __instance != StartOfRound.Instance || ReferenceEquals(__instance, session)) return;
            if (!ReferenceEquals(session, null)) Reset();
            session = __instance;
            useStable = stable != null && stable.Value;
        }

        private static void End(StartOfRound __instance)
        {
            if (ReferenceEquals(session, __instance) || ReferenceEquals(session, null)) Reset();
        }

        // Network IDs survive movement and stacking, but can be reassigned on
        // reload. Stable mode groups identical types and prices across saves.
        internal static ulong Get(GrabbableObject item)
        {
            if (!item || !item.itemProperties) return 0;
            var round = StartOfRound.Instance;
            if (round && !ReferenceEquals(round, session)) Begin(round);
            return round && useStable
                ? VariantRoll.StableId(item.itemProperties.itemId)
                : item.NetworkObjectId;
        }

        internal static int RollValue(GrabbableObject item) =>
            item && item.itemProperties && item.itemProperties.isScrap ? item.scrapValue : 0;

        private static void Reset()
        {
            session = null;
            useStable = false;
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
