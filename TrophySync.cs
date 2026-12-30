using System;
using System.Collections;
using System.Collections.Generic;
using CookiesShared;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CookiesScraps
{
    // Pose requests contain just a ticket. A scanner request adds the ID of
    // one trophy. Older hosts ignore that longer request.
    internal sealed class TrophySync
    {
        private const string Request = "ChocolateCookies.Scraps.RequestPoses.v1";
        private const string Reply = "ChocolateCookies.Scraps.Pose.v1";
        private const int Header = sizeof(uint) + sizeof(ulong);
        private const float Timeout = 10f;
        private static TrophySync current;
        private static uint sequence;

        private readonly StartOfRound round;
        private readonly NetworkManager net;
        private readonly CustomMessagingManager messages;
        private readonly bool host;
        private bool registered;
        private readonly HashSet<ulong> served = new HashSet<ulong>();
        private Dictionary<ulong, GrabbableObject> pending;
        private float expires;
        private uint ticket;
        private int remaining;

        private TrophySync(StartOfRound session, NetworkManager manager)
        {
            round = session;
            net = manager;
            messages = net.CustomMessagingManager;
            host = net.IsHost;
        }

        internal static void Begin(StartOfRound __instance)
        {
            try
            {
                if (!__instance || __instance != StartOfRound.Instance) return;
                End();
                var net = NetworkManager.Singleton;
                if (!CookiesScrapsBase.SyncStatues.Value || __instance.isChallengeFile ||
                    !net || !net.IsListening || net.ShutdownInProgress || net.CustomMessagingManager == null) return;
                var sync = current = new TrophySync(__instance, net);
                if (sync.host)
                {
                    sync.messages.RegisterNamedMessageHandler(Request, sync.OnRequest);
                    sync.registered = true;
                    net.OnClientDisconnectCallback += sync.Forget;
                }
                else if (!net.IsServer)
                {
                    if (CookiesScrapsBase.Statues.Value) __instance.StartCoroutine(sync.Join());
                }
                else current = null;
            }
            catch (Exception e) { End(); Warn(e); }
        }

        private bool Live => current == this && round && round == StartOfRound.Instance &&
            !round.isChallengeFile && net && net == NetworkManager.Singleton && net.IsListening &&
            !net.ShutdownInProgress && net.CustomMessagingManager == messages;

        private void Forget(ulong id) => served.Remove(id);

        private IEnumerator Join()
        {
            // NGO completes the initial spawn list before reporting a connected client.
            float limit = Time.realtimeSinceStartup + 45f;
            while (Live && (!net.IsConnectedClient || !ClientRuntime.Local) && Time.realtimeSinceStartup < limit)
                yield return null;
            yield return null;
            try
            {
                if (Live && net.IsConnectedClient && ClientRuntime.Local && !net.IsServer && net.SpawnManager != null)
                    RequestExisting();
            }
            catch (Exception e) { pending = null; Warn(e); }
            while (Live && pending != null && pending.Count != 0 && remaining > 0 && Time.realtimeSinceStartup < expires)
                yield return new WaitForSecondsRealtime(.5f);
            // Release the join snapshot but keep listening for price replies.
            pending = null;
        }

        private void RequestExisting()
        {
            // Bind replies to the actual local instances present on join. A new
            // drop reusing an old network ID must never inherit its statue.
            foreach (var obj in net.SpawnManager.SpawnedObjectsList)
            {
                if (!obj || !obj.IsSpawned || !obj.TryGetComponent<GrabbableObject>(out var bar) ||
                    !TrophyService.Bar(bar) || bar.TryGetComponent<TrophyItem>(out _)) continue;
                if (pending == null) pending = new Dictionary<ulong, GrabbableObject>();
                pending[obj.NetworkObjectId] = bar;
            }
            if (pending == null) return;
            remaining = Math.Min(pending.Count, TrophyService.MaxRecords);
            expires = Time.realtimeSinceStartup + Timeout;
            ticket = SendRequest(null);
        }

        internal static void RequestPrice(TrophyItem view)
        {
            var sync = current;
            if (sync == null || sync.host || !sync.Live || !sync.net.IsConnectedClient ||
                view.Item.scrapValue != 0) return;
            try { view.ScanTicket = sync.SendRequest(view.Item.NetworkObjectId); }
            catch (Exception e) { Warn(e); }
        }

        private uint SendRequest(ulong? id)
        {
            if (!registered)
            {
                messages.RegisterNamedMessageHandler(Reply, OnReply);
                registered = true;
            }
            uint request = unchecked(++sequence);
            using (var w = new FastBufferWriter(Header, Allocator.Temp))
            {
                w.WriteValueSafe(request);
                if (id.HasValue) w.WriteValueSafe(id.Value);
                messages.SendNamedMessage(Request, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
            }
            return request;
        }

        private TrophyItem FindTrophy(ulong id)
        {
            if (!net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || !obj || !obj.IsSpawned ||
                !obj.TryGetComponent<TrophyItem>(out var view) || !TrophyService.Bar(view.Item)) return null;
            return view;
        }

        private void OnRequest(ulong sender, FastBufferReader r)
        {
            try
            {
                if (!Live || !host || !CookiesScrapsBase.NormalHost || sender == NetworkManager.ServerClientId ||
                    !net.ConnectedClients.ContainsKey(sender)) return;
                int size = r.Length - r.Position;
                if (size == Header)
                {
                    r.ReadValueSafe(out uint scan);
                    r.ReadValueSafe(out ulong id);
                    var trophy = FindTrophy(id);
                    if (!trophy || !trophy.Item.NetworkObject.IsNetworkVisibleTo(sender)) return;
                    SendReply(sender, scan, id, BitConverter.GetBytes(trophy.Item.scrapValue));
                    return;
                }
                if (size != sizeof(uint) || !served.Add(sender)) return;
                r.ReadValueSafe(out uint request);
                var list = new List<TrophyItem>();
                foreach (var view in TrophyItem.Active)
                {
                    if (view && view.Item && view.Item.IsSpawned) list.Add(view);
                    if (list.Count >= TrophyService.MaxRecords) break;
                }
                if (list.Count != 0) round.StartCoroutine(Send(sender, request, list));
            }
            catch (Exception e) { Warn(e); }
        }

        private IEnumerator Send(ulong sender, uint request, List<TrophyItem> list)
        {
            var pause = new WaitForSecondsRealtime(.08f);
            foreach (var view in list)
            {
                if (!Live || !CookiesScrapsBase.NormalHost || !served.Contains(sender) ||
                    !net.ConnectedClients.ContainsKey(sender)) yield break;
                if (!view || !TrophyService.Bar(view.Item) || !view.Item.IsSpawned ||
                    view.Data == null || view.Data.Length < 13 || view.Data.Length > TrophyPose.Limit) continue;
                try
                {
                    SendReply(sender, request, view.Item.NetworkObjectId, view.Data);
                }
                catch (Exception e) { Warn(e); yield break; }
                yield return pause;
            }
        }

        private void SendReply(ulong sender, uint request, ulong id, byte[] data)
        {
            using (var w = new FastBufferWriter(Header + data.Length, Allocator.Temp))
            {
                w.WriteValueSafe(request);
                w.WriteValueSafe(id);
                w.WriteBytesSafe(data, data.Length);
                messages.SendNamedMessage(Reply, sender, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }

        private void OnReply(ulong sender, FastBufferReader r)
        {
            try
            {
                if (sender != NetworkManager.ServerClientId || !Live || host || net.IsServer ||
                    !net.IsConnectedClient || !CookiesScrapsBase.Statues.Value) return;
                int size = r.Length - r.Position - Header;
                if (size != sizeof(int) && (size < 13 || size > TrophyPose.Limit)) return;
                r.ReadValueSafe(out uint request);
                r.ReadValueSafe(out ulong id);
                if (size == sizeof(int))
                {
                    r.ReadValueSafe(out int value);
                    if (!CookiesScrapsBase.StatueValue.Description.AcceptableValues.IsValid(value)) return;
                    var trophy = FindTrophy(id);
                    // A despawned bar's replacement cannot inherit its ticket.
                    if (!trophy || trophy.ScanTicket != request) return;
                    trophy.ScanTicket = null;
                    ShowPrice(trophy.Item, value);
                    return;
                }
                if (pending == null || remaining <= 0 || Time.realtimeSinceStartup >= expires || request != ticket) return;
                if (!pending.TryGetValue(id, out var bar)) return;
                pending.Remove(id);
                remaining--;
                if (!TrophyService.Bar(bar) || !bar.IsSpawned || bar.NetworkObjectId != id ||
                    !net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) || obj != bar.NetworkObject ||
                    bar.TryGetComponent<TrophyItem>(out _)) return;
                var pose = new byte[size];
                r.ReadBytesSafe(ref pose, size);
                if (!TrophyPose.ValidLayout(pose)) return;
                expires = Time.realtimeSinceStartup + Timeout;
                TrophyService.Attach(bar, pose, null);
            }
            catch (Exception e) { Warn(e); }
        }

        private static void ShowPrice(GrabbableObject item, int value)
        {
            var node = item.GetComponentInChildren<ScanNodeProperties>(true);
            if (!node || node.scrapValue != 0 || item.scrapValue != 0) return;
            node.subText = $"Value: ${value}";
            node.scrapValue = value;

            // A scan started before the reply counted zero, but removing the
            // node will subtract its new price. Count it once if already shown.
            var hud = HUDManager.Instance;
            if (!hud || node.nodeType != 2) return;
            if (AccessTools.Field(typeof(HUDManager), "scanNodes")?.GetValue(hud)
                is Dictionary<RectTransform, ScanNodeProperties> visible && visible.ContainsValue(node))
                hud.totalScrapScanned += value;

            // GoodItemScan replaces the vanilla list and keeps its own total.
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("TestAccount666.GoodItemScan", out var plugin)) return;
            // The static scanner outlives the plugin's Unity component in v81.
            var scanner = plugin.Instance?.GetType().GetField("scanner")?.GetValue(null);
            if (scanner == null || !(scanner.GetType().GetField("activeNodes")?.GetValue(scanner) is IEnumerable active)) return;
            var property = scanner.GetType().Assembly.GetType("GoodItemScan.ScannedNode")?.GetProperty("ScanNodeProperties");
            foreach (var entry in active)
            {
                if (!ReferenceEquals(property?.GetValue(entry), node)) continue;
                if (AccessTools.Field(scanner.GetType(), "_scannedNodesToRemove")?.GetValue(scanner)
                    is IList leaving && leaving.Contains(entry)) return;
                var tracker = AccessTools.Field(scanner.GetType(), "_scrapTracker")?.GetValue(scanner);
                tracker?.GetType().GetMethod("AddScrap", new[] { typeof(ScanNodeProperties) })
                    ?.Invoke(tracker, new object[] { node });
                return;
            }
        }

        private static void Warn(Exception e) => ClientRuntime.WarnOnce("Skipping optional statue sync.", e);

        internal static void End()
        {
            var old = current;
            current = null;
            if (old == null) return;
            try
            {
                if (old.host && old.net) old.net.OnClientDisconnectCallback -= old.Forget;
                if (old.registered)
                    old.messages.UnregisterNamedMessageHandler(old.host ? Request : Reply);
            }
            catch (Exception e) { Warn(e); }
            old.pending = null;
            old.served.Clear();
        }
    }
}
