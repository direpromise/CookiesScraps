using System;
using System.Collections;
using System.Collections.Generic;
using CookiesShared;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CookiesScraps
{
    // Only cosmetic data crosses this channel. The host chooses all bar IDs
    // and poses. An unmodified host has no handler for the one-word request.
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
                else if (!net.IsServer && CookiesScrapsBase.Statues.Value)
                    __instance.StartCoroutine(sync.Join());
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
            if (current == this) End();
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
            ticket = unchecked(++sequence);
            remaining = Math.Min(pending.Count, TrophyService.MaxRecords);
            expires = Time.realtimeSinceStartup + Timeout;
            messages.RegisterNamedMessageHandler(Reply, OnReply);
            registered = true;
            using (var w = new FastBufferWriter(sizeof(uint), Allocator.Temp))
            {
                w.WriteValueSafe(ticket);
                messages.SendNamedMessage(Request, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableSequenced);
            }
        }

        private void OnRequest(ulong sender, FastBufferReader r)
        {
            try
            {
                if (!Live || !host || !CookiesScrapsBase.NormalHost || sender == NetworkManager.ServerClientId ||
                    r.Length - r.Position != sizeof(uint) || !net.ConnectedClients.ContainsKey(sender) ||
                    !served.Add(sender)) return;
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
                    using (var w = new FastBufferWriter(Header + view.Data.Length, Allocator.Temp))
                    {
                        w.WriteValueSafe(request);
                        w.WriteValueSafe(view.Item.NetworkObjectId);
                        w.WriteBytesSafe(view.Data, view.Data.Length);
                        messages.SendNamedMessage(Reply, sender, w, NetworkDelivery.ReliableFragmentedSequenced);
                    }
                }
                catch (Exception e) { Warn(e); yield break; }
                yield return pause;
            }
        }

        private void OnReply(ulong sender, FastBufferReader r)
        {
            try
            {
                if (sender != NetworkManager.ServerClientId || !Live || host || net.IsServer ||
                    !net.IsConnectedClient || pending == null || remaining <= 0 || Time.realtimeSinceStartup >= expires ||
                    !CookiesScrapsBase.Statues.Value) return;
                int size = r.Length - r.Position - Header;
                if (size < 13 || size > TrophyPose.Limit) return;
                r.ReadValueSafe(out uint request);
                if (request != ticket) return;
                r.ReadValueSafe(out ulong id);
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
