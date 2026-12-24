using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using BepInEx.Configuration;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CookiesShared
{
    // Compiled separately into each plugin. No shared plugin or network prefab is required.
    internal static class VariantMemory
    {
        private sealed class Seed
        {
            internal ulong Value;
            internal int HostPrice;
            internal int StackPrice;
            internal bool ReceivedShipValue;
        }

        private static ConditionalWeakTable<GrabbableObject, Seed> seeds =
            new ConditionalWeakTable<GrabbableObject, Seed>();
        private static Func<GrabbableObject, bool> supports;
        private static Action<GrabbableObject> refresh;
        private static string key;
        private static ManualLogSource log;
        private static ConfigEntry<bool> stable;
        private static ulong hostId;

        internal static void Install(Harmony harmony, string id, ManualLogSource logger, ConfigEntry<bool> stableSetting,
            Func<GrabbableObject, bool> accepts, Action<GrabbableObject> onChange)
        {
            key = id + ".VariantSeeds.v1";
            log = logger;
            stable = stableSetting;
            stable.SettingChanged += RefreshFallback;
            supports = accepts;
            refresh = onChange;
            try
            {
                harmony.PatchAll(typeof(VariantMemory));
                installed = true;
            }
            catch (Exception ex)
            {
                log.LogWarning("Variant persistence unavailable. " + ex.Message);
            }
        }

        // Roll from the original face value, never the host-only sale bonus.
        internal static int RollValue(GrabbableObject item)
        {
            if (!item.itemProperties.isScrap) return 0;
            if (!item.IsServer)
            {
                var data = RecordFor(item);
                if (hostHasSeeds && data.HostPrice > 0) return data.HostPrice;
                if (!hostHasSeeds && stable.Value && data.StackPrice > 0) return data.StackPrice;
            }
            return item.scrapValue;
        }

        internal static ulong Get(GrabbableObject item)
        {
            // Remember the normal per-object roll even while stable mode is on.
            // Going back to variety should restore the original appearance.
            ulong normal = RecordFor(item).Value;
            if (item.IsServer || hostHasSeeds || stable == null || !stable.Value)
                return normal;

            // On an unmodified host the other shared immutable input is the item's
            // face value, applied by the caller. LAN has no Steam host ID.
            return hostId ^ unchecked((uint)item.itemProperties.itemId * 0x9e3779b97f4a7c15UL);
        }

        // v81 applies the host's price list in distance order. Reuse the ordered
        // SetScrapValue callbacks instead of searching and sorting the scene again.
        private static bool observing;
        private static readonly List<(float Distance, GrabbableObject Item)> batch =
            new List<(float, GrabbableObject)>(48);
        private static int[] sortBuffer = Array.Empty<int>();
        private sealed class StackComparer : IComparer<(float Distance, GrabbableObject Item)>
        {
            internal static readonly StackComparer Instance = new StackComparer();
            public int Compare((float Distance, GrabbableObject Item) a, (float Distance, GrabbableObject Item) b)
            {
                // The game can reassign every network ID on reload. Allocate the
                // same price group to each type before ordering identical copies.
                var left = a.Item.itemProperties;
                var right = b.Item.itemProperties;
                if (!ReferenceEquals(left, right))
                {
                    int type = left.itemId.CompareTo(right.itemId);
                    if (type == 0) type = string.CompareOrdinal(left.name, right.name);
                    if (type != 0) return type;
                }
                return a.Item.NetworkObjectId.CompareTo(b.Item.NetworkObjectId);
            }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "SyncShipUnlockablesClientRpc")]
        private static void BeginShipSync(StartOfRound __instance, int[] __6)
        {
            batch.Clear();
            observing = !__instance.IsServer && __6 != null && __6.Length > 0;
        }

        // Vanilla sends a distance-sorted array. Ties can put a neighbour's
        // price on the right skin. Only reconcile the guest's ship replica,
        // using the host's existing per-object record, never the RPC array.
        [HarmonyPrefix, HarmonyPatch(typeof(GrabbableObject), nameof(GrabbableObject.SetScrapValue))]
        private static void BeforeShipValue(GrabbableObject __instance, ref int __0)
        {
            if (!observing || !__instance || !__instance.itemProperties ||
                !__instance.itemProperties.isScrap) return;
            if (!hostHasSeeds)
                batch.Add((__instance.transform.position.magnitude, __instance));
            if (!__instance.IsSpawned || __instance.IsServer || !supports(__instance)) return;

            var data = RecordFor(__instance);
            data.ReceivedShipValue = true;
            if (hostHasSeeds && data.HostPrice > 0)
                __0 = data.HostPrice;
        }

        [HarmonyFinalizer, HarmonyPatch(typeof(StartOfRound), "SyncShipUnlockablesClientRpc")]
        private static void EndShipSync(Exception __exception, int[] __6)
        {
            if (!observing) return;
            observing = false;
            try
            {
                if (__exception != null || hostHasSeeds || batch.Count != __6.Length) return;
                for (int start = 0, end; start < batch.Count; start = end)
                {
                    end = start + 1;
                    while (end < batch.Count && batch[end].Distance == batch[start].Distance) end++;
                    int count = end - start;
                    if (count > 1)
                    {
                        // The host supplies no IDs for prices. Only tied groups
                        // need a shared ordering. Never alter the incoming array.
                        if (sortBuffer.Length < count) sortBuffer = new int[Math.Max(16, count)];
                        Array.Copy(__6, start, sortBuffer, 0, count);
                        Array.Sort(sortBuffer, 0, count);
                        batch.Sort(start, count, StackComparer.Instance);
                    }
                    for (int i = start; i < end; i++)
                    {
                        var item = batch[i].Item;
                        if (!item || !item.IsSpawned || !supports(item)) continue;
                        int price = count > 1 ? sortBuffer[i - start] : 0;
                        if (!seeds.TryGetValue(item, out var data))
                        {
                            if (price == 0) continue;
                            data = RecordFor(item);
                        }
                        if (data.StackPrice == price) continue;
                        data.StackPrice = price;
                        if (stable.Value) refresh(item);
                    }
                }
            }
            catch (Exception ex)
            {
                log.LogWarning("Keeping local stack values. " + ex.Message);
            }
            finally { batch.Clear(); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlayerControllerB), "SendNewPlayerValuesClientRpc")]
        private static void HostAnnounced(ulong[] __0)
        {
            // Read the actual payload, even if the host player object isn't ready yet.
            if (hostHasSeeds || __0 == null || __0.Length == 0) return;
            ulong id = __0[0];
            if (hostId == id || id == 0) return;
            hostId = id;
            if (stable.Value) RefreshFallback(null, null);
        }

        private static void RefreshFallback(object sender, EventArgs args)
        {
            var net = NetworkManager.Singleton;
            if (hostHasSeeds || !net || net.IsServer || !net.IsConnectedClient || net.SpawnManager == null)
                return;
            foreach (var obj in net.SpawnManager.SpawnedObjectsList)
            {
                if (obj && obj.TryGetComponent<GrabbableObject>(out var item) &&
                    item.itemProperties && supports(item)) refresh(item);
            }
        }

        internal static void Uninstall()
        {
            if (stable != null) stable.SettingChanged -= RefreshFallback;
            Reset();
        }

        private static Seed RecordFor(GrabbableObject item)
        {
            if (seeds.TryGetValue(item, out var cached))
                return cached;

            ulong id = item.NetworkObjectId;
            ulong seed = id;
            int price = 0;
            if (!item.IsServer && pending.TryGetValue(id, out var record))
            {
                pending.Remove(id);
                if (record.Type == item.itemProperties.itemId)
                {
                    seed = record.Value;
                    price = record.Price;
                }
            }
            else if (!item.IsServer && !hostHasSeeds && StartOfRound.Instance && StartOfRound.Instance.inShipPhase)
            {
                // Vanilla hosts do not transmit persistent identities. Use the same
                // floor cell across clients and reloads, ignoring fall height and ID order.
                Vector3 pos = item.transform.position;
                seed = ((ulong)(uint)Mathf.RoundToInt(pos.x * 10) << 32) | (uint)Mathf.RoundToInt(pos.z * 10);
            }
            var result = new Seed { Value = seed, HostPrice = price };
            seeds.Add(item, result);
            return result;
        }

        // The save enumerator can reorder the entire ship. Observe exactly the
        // items accepted by vanilla, including its capacity limit and exclusions.
        private static bool installed, saveHook, loadHook;
        private static readonly List<int> saved = new List<int>();
        private static int[] loaded;
        private static int saveIndex, loadIndex, nextRecord;
        private static bool capturing;

        [HarmonyPrefix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void BeginSave(GameNetworkManager __instance)
        {
            saved.Clear();
            saveIndex = 0;
            var round = StartOfRound.Instance;
            // On a direct quit Netcode may have stopped before the final ship save.
            // Use the same hosting flag as GameNetworkManager.SaveGameValues.
            capturing = installed && saveHook && loadHook && round && !round.isChallengeFile &&
                __instance && __instance.isHostingGame;
        }

        [HarmonyTranspiler, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static IEnumerable<CodeInstruction> ObserveSave(IEnumerable<CodeInstruction> instructions) =>
            Observe(instructions, AccessTools.PropertyGetter(typeof(Component), "transform"), nameof(Capture));

        [HarmonyTranspiler, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static IEnumerable<CodeInstruction> ObserveLoad(IEnumerable<CodeInstruction> instructions) =>
            Observe(instructions, AccessTools.PropertyGetter(typeof(NetworkBehaviour), "NetworkObject"), nameof(Restore));

        // At both v81 call sites the grabbable is already on the stack. Leave
        // the original reference, array values and vanilla control flow intact.
        private static IEnumerable<CodeInstruction> Observe(IEnumerable<CodeInstruction> instructions,
            System.Reflection.MethodInfo getter, string callback)
        {
            var body = new List<CodeInstruction>(instructions);
            int at = body.FindIndex(op => op.Calls(getter));
            bool saving = callback == nameof(Capture);
            bool supported = at >= 0 && body.FindLastIndex(op => op.Calls(getter)) == at;
            if (saving) saveHook = supported;
            else loadHook = supported;
            if (!supported)
            {
                log.LogWarning("Skipping an incompatible ship hook: " + callback);
                return body;
            }
            body.InsertRange(at, new[]
            {
                new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(body[at]),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(VariantMemory), callback))
            });
            return body;
        }

        private static int Cm(float x) => Mathf.RoundToInt(x * 100f);
        internal static Action<int, GrabbableObject> OnSavingItem, OnRestoringItem;
        internal static Action HostReady;
        internal static Action<string> OnSaved;

        internal static VariantStamp Stamp(int index, GrabbableObject item)
        {
            var p = item.transform.position;
            var type = item.itemProperties;
            return new VariantStamp(index, type.itemId, type.isScrap ? item.scrapValue : 0,
                Cm(p.x), Cm(p.y), Cm(p.z));
        }

        private static void Capture(GrabbableObject item)
        {
            if (!capturing) return;
            int index = saveIndex++;
            OnSavingItem?.Invoke(index, item);
            try
            {
                if (!supports(item)) return;
                // A shutting-down host must never switch to the vanilla-client
                // position or price fallback just because item.IsServer went false.
                ulong seed = seeds.TryGetValue(item, out var record) ? record.Value : item.NetworkObjectId;
                Stamp(index, item).Write(saved, seed);
            }
            catch (Exception ex)
            {
                capturing = false;
                log.LogWarning("Skipping cosmetic save. " + ex.Message);
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void EndSave(GameNetworkManager __instance)
        {
            if (!capturing) return;
            capturing = false;
            try
            {
                string file = __instance.currentSaveFileName;
                OnSaved?.Invoke(file);
                if (saved.Count != 0)
                    ES3.Save(key, saved.ToArray(), file);
                else if (ES3.KeyExists(key, file))
                    ES3.DeleteKey(key, file);
            }
            catch (Exception ex)
            {
                log.LogWarning("Could not save cosmetic seeds. " + ex.Message);
            }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void BeginLoad(StartOfRound __instance)
        {
            loadIndex = nextRecord = 0;
            loaded = null;
            if (!installed || !loadHook || __instance.isChallengeFile) return;
            try
            {
                string file = GameNetworkManager.Instance.currentSaveFileName;
                loaded = ES3.Load(key, file, Array.Empty<int>());
                if (loaded == null || loaded.Length % VariantStamp.Width != 0)
                {
                    loaded = null;
                    log.LogWarning("Ignoring malformed cosmetic records.");
                }
            }
            catch (Exception ex)
            {
                log.LogWarning("Ignoring unreadable cosmetic seeds. " + ex.Message);
            }
        }

        private static void Restore(GrabbableObject item)
        {
            int index = loadIndex++;
            OnRestoringItem?.Invoke(index, item);
            if (loaded == null || nextRecord >= loaded.Length) return;
            try
            {
                if (supports(item) && Stamp(index, item).TryRead(loaded, ref nextRecord, out ulong value))
                    seeds.GetOrCreateValue(item).Value = value;
            }
            catch (Exception ex)
            {
                log.LogWarning("Ignoring a cosmetic record. " + ex.Message);
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void EndLoad() => loaded = null;

        // A host can send its saved cosmetic seeds once at join. There is no
        // client request, gameplay RPC, custom network object or host dependency.
        private const int Batch = 40;
        private const int RowBytes = 3 * sizeof(ulong);
        private static readonly Dictionary<ulong, (int Type, ulong Value, int Price)> pending =
            new Dictionary<ulong, (int, ulong, int)>();
        private static bool hostHasSeeds;
        private static CustomMessagingManager listener;

        [HarmonyPostfix, HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartClient))]
        private static void Listen(NetworkManager __instance, bool __result)
        {
            if (!__result || __instance.IsServer) return;
            Reset();
            try
            {
                listener = __instance.CustomMessagingManager;
                listener?.RegisterNamedMessageHandler(key, Receive);
            }
            catch (Exception ex)
            {
                log.LogWarning("Using local cosmetic rolls. " + ex.Message);
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), nameof(StartOfRound.OnClientConnect))]
        private static void Share(ulong __0)
        {
            var net = NetworkManager.Singleton;
            if (!net || !net.IsServer || __0 == NetworkManager.ServerClientId || net.CustomMessagingManager == null)
                return;
            try
            {
                var rows = new ulong[Batch * 3];
                int n = 0;
                bool sent = false;
                foreach (var obj in net.SpawnManager.SpawnedObjectsList)
                {
                    if (!obj || !obj.TryGetComponent<GrabbableObject>(out var item) ||
                        !item.itemProperties || !supports(item)) continue;
                    rows[n++] = obj.NetworkObjectId;
                    // Older clients read only the low 32 bits for the type ID.
                    // Include the original roll input in the unused half of the word.
                    uint price = item.itemProperties.isScrap && item.scrapValue > 0 ? (uint)item.scrapValue : 0;
                    rows[n++] = (uint)item.itemProperties.itemId | ((ulong)price << 32);
                    rows[n++] = Get(item);
                    if (n == rows.Length)
                    {
                        Send(net, __0, rows, n);
                        n = 0;
                        sent = true;
                    }
                }
                if (!sent || n != 0) Send(net, __0, rows, n);
            }
            catch (Exception ex)
            {
                log.LogWarning("Could not share cosmetic seeds. " + ex.Message);
            }
        }

        private static void Send(NetworkManager net, ulong peer, ulong[] rows, int count)
        {
            int length = count * sizeof(ulong);
            var bytes = new byte[1 + length];
            bytes[0] = 1;
            Buffer.BlockCopy(rows, 0, bytes, 1, length);
            using (var writer = new FastBufferWriter(bytes.Length, Allocator.Temp))
            {
                writer.WriteBytesSafe(bytes, bytes.Length);
                net.CustomMessagingManager.SendNamedMessage(key, peer, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private static void Receive(ulong from, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            if (!net || net.IsServer || from != NetworkManager.ServerClientId) return;
            int length = reader.Length - reader.Position;
            if (length < 1 || length > 1 + Batch * RowBytes || (length - 1) % RowBytes != 0) return;
            try
            {
                var bytes = new byte[length];
                reader.ReadBytesSafe(ref bytes, length);
                if (bytes[0] != 1) return;
                bool first = !hostHasSeeds;
                hostHasSeeds = true;
                if (first) HostReady?.Invoke();
                for (int i = 1; i < length; i += RowBytes)
                {
                    ulong id = BitConverter.ToUInt64(bytes, i);
                    int type = BitConverter.ToInt32(bytes, i + 8);
                    int price = BitConverter.ToInt32(bytes, i + 12);
                    ulong seed = BitConverter.ToUInt64(bytes, i + 16);
                    if (!net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj))
                    {
                        if (pending.Count < 4096) pending[id] = (type, seed, price);
                        continue;
                    }
                    if (!obj || !obj.TryGetComponent<GrabbableObject>(out var item) ||
                        !item.itemProperties || type != item.itemProperties.itemId || !supports(item)) continue;
                    var data = seeds.GetOrCreateValue(item);
                    data.HostPrice = price;
                    data.Value = seed;
                    // The per-object record can also arrive after the ship RPC.
                    // SetScrapValue updates both the local value and scanner text.
                    if (data.ReceivedShipValue && price > 0 && item.scrapValue != price &&
                        item.itemProperties.isScrap && !item.IsServer && !observing)
                        item.SetScrapValue(price);
                    else
                        refresh(item);
                }
            }
            catch (Exception ex)
            {
                log.LogWarning("Ignoring invalid cosmetic data. " + ex.Message);
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        internal static void Reset()
        {
            observing = false;
            batch.Clear();
            listener?.UnregisterNamedMessageHandler(key);
            capturing = false;
            listener = null;
            pending.Clear();
            hostHasSeeds = false;
            hostId = 0;
            loaded = null;
            saved.Clear();
            seeds = new ConditionalWeakTable<GrabbableObject, Seed>();
        }
    }
}
