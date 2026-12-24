using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using CookiesShared;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CookiesScraps
{
    // Only the host creates loot. Ownership, inventory, ship storage, sale and
    // despawn all belong to the game's unmodified gold bar network prefab.
    internal static class TrophyService
    {
        private const string Key = "ChocolateCookies.CookiesScraps.Trophies.v1";
        private const string Subscribe = Key + ".Join";
        private static CustomMessagingManager messages;
        private static readonly HashSet<ulong> subscribers = new HashSet<ulong>();
        private static bool installed;

        internal static void Install(Harmony harmony)
        {
            harmony.PatchAll(typeof(TrophyService));
            VariantMemory.OnSavingItem = SaveItem;
            VariantMemory.OnRestoringItem = RestoreItem;
            VariantMemory.OnSaved = Commit;
            VariantMemory.HostReady = Request;
            installed = true;
        }

        internal static void Uninstall()
        {
            installed = false;
            VariantMemory.OnSavingItem = VariantMemory.OnRestoringItem = null;
            VariantMemory.OnSaved = null;
            VariantMemory.HostReady = null;
            Clear();
        }

        private static void Warn(Exception ex) => Debug.LogWarning("[CookiesScraps] Gold statue. " + ex);

        internal static void Schedule(EnemyAI enemy, GoldStatue statue, byte[] pose, Vector3? contact)
        {
            var round = StartOfRound.Instance;
            if (!installed || !round || pose == null) return;
            var origin = contact ?? (enemy.transform.position + Vector3.up * 1.15f);
            round.StartCoroutine(Drop(round, enemy, origin, statue, pose, CookiesScrapsBase.StatueValue.Value));
        }

        private static IEnumerator Drop(StartOfRound round, EnemyAI enemy, Vector3 origin, GoldStatue statue, byte[] data, int value)
        {
            // The pose was sampled before the death handler. Never pay for a failed kill.
            yield return null;
            if (enemy && enemy.IsSpawned && !enemy.isEnemyDead) yield break;
            yield return new WaitForSeconds(1.8f);
            if (!statue || !round || !round.IsServer || !round.IsSpawned || round.shipIsLeaving ||
                !CookiesScrapsBase.NormalHost || !CookiesScrapsBase.SellStatues.Value || !installed) yield break;
            try
            {
                foreach (var type in round.allItemsList.itemsList)
                {
                    if (!type || type.name != "GoldBar" || !type.spawnPrefab) continue;
                    // Start at the sign contact. A simulated body can clip
                    // through thin floors or fall off a ledge before it settles.
                    var pos = origin + Vector3.up * .06f;
                    int mask = round.collidersAndRoomMaskAndDefault;
                    bool grounded = Physics.Raycast(pos, Vector3.down, out var hit, 16, mask, QueryTriggerInteraction.Ignore);
                    if (statue.TryGetComponent<Rigidbody>(out var body))
                    {
                        var at = body.worldCenterOfMass;
                        at.y = pos.y;
                        if ((at - pos).sqrMagnitude < 6.25f &&
                            Physics.Raycast(at, Vector3.down, out var near, 16, mask, QueryTriggerInteraction.Ignore) &&
                            (!grounded || Mathf.Abs(near.point.y - hit.point.y) < .55f) &&
                            !Physics.Linecast(pos, at, mask, QueryTriggerInteraction.Ignore))
                        {
                            hit = near;
                            grounded = true;
                        }
                    }
                    if (grounded) pos = hit.point + Vector3.up * .25f;
                    bool ship = grounded && hit.transform.IsChildOf(round.elevatorTransform) &&
                        round.shipBounds.bounds.Contains(pos);
                    var go = Object.Instantiate(type.spawnPrefab, pos, Quaternion.identity,
                        ship ? round.elevatorTransform : round.propsContainer);
                    var item = go.GetComponent<GrabbableObject>();
                    try
                    {
                        item.isInElevator = item.isInShipRoom = ship;
                        item.SetScrapValue(value);
                        item.NetworkObject.Spawn(true);
                    }
                    catch { if (!item || !item.IsSpawned) Object.Destroy(go); throw; }
                    var trophy = Attach(item, data, value, true);
                    foreach (var peer in subscribers) Send(peer, trophy, true);
                    break;
                }
            }
            catch (Exception e) { Warn(e); }
        }

        private static bool Bar(GrabbableObject item) => item && item.itemProperties && item.itemProperties.name == "GoldBar";

        private static TrophyItem Attach(GrabbableObject item, byte[] data, int price, bool fresh)
        {
            if (item.TryGetComponent<TrophyItem>(out var existing)) return existing;
            var trophy = item.gameObject.AddComponent<TrophyItem>();
            trophy.Item = item;
            trophy.Data = data;
            trophy.Price = price;
            if (item.scrapValue != price) item.SetScrapValue(price);
            if (fresh) Midas.Condense(BitConverter.ToUInt64(data, 4));
            try { trophy.Show(); }
            catch (Exception ex) { Warn(ex); }
            return trophy;
        }

        // A modded host announces itself using the existing variant handshake.
        // Unmodded peers never receive pose packets. Guests cannot submit loot.
        [HarmonyPostfix, HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartHost))]
        private static void Host(NetworkManager __instance, bool __result)
        {
            if (!__result) return;
            Clear();
            messages = __instance.CustomMessagingManager;
            messages?.RegisterNamedMessageHandler(Subscribe, Join);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartClient))]
        private static void Client(NetworkManager __instance, bool __result)
        {
            if (!__result || __instance.IsServer) return;
            Clear();
            messages = __instance.CustomMessagingManager;
            messages?.RegisterNamedMessageHandler(Key, Receive);
        }

        private static void Request()
        {
            if (messages == null) return;
            using (var w = new FastBufferWriter(1, Allocator.Temp))
            {
                w.WriteValueSafe((byte)1);
                messages.SendNamedMessage(Subscribe, NetworkManager.ServerClientId, w);
            }
        }

        private static void Join(ulong peer, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            if (!net || !net.IsServer || peer == NetworkManager.ServerClientId ||
                reader.Length - reader.Position != 1 || !net.ConnectedClients.ContainsKey(peer)) return;
            reader.ReadValueSafe(out byte version);
            if (version != 1 || !subscribers.Add(peer)) return;
            var backlog = new List<TrophyItem>();
            foreach (var obj in net.SpawnManager.SpawnedObjectsList)
                if (obj && obj.TryGetComponent<TrophyItem>(out var trophy)) backlog.Add(trophy);
            if (backlog.Count != 0) net.StartCoroutine(CatchUp(net, peer, backlog));
        }

        private static IEnumerator CatchUp(NetworkManager net, ulong peer, List<TrophyItem> items)
        {
            // Spread a full ship over multiple frames and skip items sold in the meantime.
            var session = messages;
            int bytes = 0;
            foreach (var item in items)
            {
                if (session != messages || !net || !net.IsListening || !net.ConnectedClients.ContainsKey(peer)) yield break;
                if (!item || !item.Item || !item.Item.IsSpawned) continue;
                Send(peer, item, false);
                bytes += item.Data.Length;
                if (bytes >= 8192) { bytes = 0; yield return null; }
            }
        }

        private static void Send(ulong peer, TrophyItem trophy, bool fresh)
        {
            if (messages == null || !NetworkManager.Singleton.ConnectedClients.ContainsKey(peer)) return;
            try
            {
                using (var w = new FastBufferWriter(13 + trophy.Data.Length, Allocator.Temp))
                {
                    w.WriteValueSafe(trophy.Item.NetworkObjectId);
                    w.WriteValueSafe(trophy.Price);
                    byte state = (byte)(fresh ? 1 : 0);
                    if (trophy.Item.isInElevator) state |= 2;
                    if (trophy.Item.isInShipRoom) state |= 4;
                    w.WriteValueSafe(state);
                    w.WriteBytesSafe(trophy.Data, trophy.Data.Length);
                    messages.SendNamedMessage(Key, peer, w, NetworkDelivery.ReliableFragmentedSequenced);
                }
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Receive(ulong peer, FastBufferReader reader)
        {
            var net = NetworkManager.Singleton;
            int length = reader.Length - reader.Position - 13;
            if (!net || net.IsServer || peer != NetworkManager.ServerClientId ||
                length < 13 || length > TrophyPose.Limit) return;
            reader.ReadValueSafe(out ulong id);
            reader.ReadValueSafe(out int price);
            reader.ReadValueSafe(out byte state);
            if (price < 1 || price > 1000 || state > 7) return;
            var data = new byte[length];
            reader.ReadBytesSafe(ref data, length);
            net.StartCoroutine(Apply(net, id, price, state, data));
        }

        private static IEnumerator Apply(NetworkManager net, ulong id, int price, byte state, byte[] data)
        {
            // Spawn and fragmented data use different streams. Either can arrive first.
            var session = messages;
            float until = Time.realtimeSinceStartup + 12;
            while (session == messages && net && net.IsListening && Time.realtimeSinceStartup < until)
            {
                if (net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj))
                {
                    if (obj && obj.TryGetComponent<GrabbableObject>(out var item) && Bar(item))
                    {
                        if ((state & 2) != 0 && !item.isHeld && StartOfRound.Instance)
                        {
                            var ship = StartOfRound.Instance.elevatorTransform;
                            if (item.transform.parent && item.transform.parent != ship)
                            {
                                var parent = item.transform.parent;
                                item.startFallingPosition = ship.InverseTransformPoint(parent.TransformPoint(item.startFallingPosition));
                                item.targetFloorPosition = ship.InverseTransformPoint(parent.TransformPoint(item.targetFloorPosition));
                                item.transform.SetParent(ship, true);
                            }
                            item.isInElevator = true;
                            item.isInShipRoom = (state & 4) != 0;
                        }
                        Attach(item, data, price, (state & 1) != 0);
                    }
                    yield break;
                }
                yield return null;
            }
        }

        // Extra save data is independent of the vanilla ship arrays. Stamp each
        // pose at the exact item index accepted by the game's save loop.
        private static readonly List<int> stamps = new List<int>();
        private static readonly List<byte[]> poses = new List<byte[]>();
        private static int[] loaded;
        private static int cursor;
        private const int MaxRecords = 1024;

        [HarmonyPrefix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void StartSave()
        {
            stamps.Clear();
            poses.Clear();
        }

        private static void SaveItem(int index, GrabbableObject item)
        {
            try
            {
                if (Bar(item) && poses.Count < MaxRecords && item.TryGetComponent<TrophyItem>(out var trophy))
                {
                    VariantMemory.Stamp(index, item).Write(stamps, (ulong)poses.Count);
                    poses.Add(trophy.Data);
                }
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void Commit(string file)
        {
            try
            {
                if (poses.Count == 0)
                {
                    if (ES3.KeyExists(Key, file)) ES3.DeleteKey(Key, file);
                    return;
                }
                using (var stream = new MemoryStream())
                using (var w = new BinaryWriter(stream))
                {
                    w.Write(poses.Count);
                    foreach (var v in stamps) w.Write(v);
                    foreach (var data in poses) { w.Write(data.Length); w.Write(data); }
                    ES3.Save(Key, stream.ToArray(), file);
                }
            }
            catch (Exception ex) { Warn(ex); }
            finally { StartSave(); }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void Load(StartOfRound __instance)
        {
            EndLoad();
            if (__instance.isChallengeFile || !__instance.IsServer) return;
            try
            {
                var file = GameNetworkManager.Instance.currentSaveFileName;
                var bytes = ES3.Load(Key, file, Array.Empty<byte>());
                if (bytes == null || bytes.Length == 0) return;
                using (var r = new BinaryReader(new MemoryStream(bytes, false)))
                {
                    int count = r.ReadInt32();
                    if (count < 1 || count > MaxRecords) throw new InvalidDataException();
                    var rows = new int[count * VariantStamp.Width];
                    for (int i = 0; i < rows.Length; i++) rows[i] = r.ReadInt32();
                    for (int i = 0; i < count; i++)
                    {
                        int n = r.ReadInt32();
                        if (n < 13 || n > TrophyPose.Limit || n > bytes.Length - r.BaseStream.Position)
                            throw new InvalidDataException();
                        poses.Add(r.ReadBytes(n));
                    }
                    if (r.BaseStream.Position == bytes.Length) loaded = rows;
                }
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void RestoreItem(int index, GrabbableObject item)
        {
            try
            {
                if (loaded != null && Bar(item) && VariantMemory.Stamp(index, item).TryRead(loaded, ref cursor, out var i)
                    && i < (ulong)poses.Count)
                    Attach(item, poses[(int)i], item.scrapValue, false);
            }
            catch (Exception ex) { Warn(ex); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void EndLoad()
        {
            cursor = 0;
            loaded = null;
            poses.Clear();
        }

        [HarmonyPostfix, HarmonyPatch(typeof(StartOfRound), "OnDestroy")]
        private static void Clear()
        {
            EndLoad();
            stamps.Clear();
            subscribers.Clear();
            messages?.UnregisterNamedMessageHandler(Key);
            messages?.UnregisterNamedMessageHandler(Subscribe);
            messages = null;
            TrophyPose.Clear();
        }
    }

    internal sealed class TrophyItem : MonoBehaviour
    {
        internal GrabbableObject Item;
        internal byte[] Data;
        internal int Price;
        private Renderer original;
        private GameObject anchor;

        internal void Show()
        {
            if (!CookiesScrapsBase.Statues.Value) { enabled = false; return; }
            var model = new GameObject("Midas miniature").AddComponent<GoldStatue>();
            try
            {
                string name = TrophyPose.Build(Data, model);
                Bounds bounds = model.Shape;
                Vector3 s = bounds.size;
                float extent = Mathf.Max(s.x, Mathf.Max(s.y, s.z));
                if (!(extent > .001f && extent < 1000)) throw new InvalidDataException("Empty statue");
                float scale = .54f / extent;
                var graphics = GetComponentsInChildren<MeshRenderer>(true);
                var size = transform.lossyScale;
                anchor = new GameObject("Statue grip");
                anchor.transform.SetParent(transform, false);
                anchor.transform.localScale = new Vector3(1 / size.x, 1 / size.y, 1 / size.z);
                var q = Quaternion.Inverse(Quaternion.Euler(Item.itemProperties.restingRotation));
                model.transform.SetParent(anchor.transform, false);
                model.transform.localRotation = q;
                model.transform.localScale = Vector3.one * scale;
                model.transform.localPosition = q * (Vector3.up * (s.y * scale * .5f - Item.itemProperties.verticalOffset)
                    - bounds.center * scale);
                // Match the grab target to the visible miniature. Keep the
                // stock layer, interaction range, inventory weight and scan node.
                if (TryGetComponent<BoxCollider>(out var box))
                {
                    var center = model.transform.TransformPoint(bounds.center);
                    box.center = transform.InverseTransformPoint(center);
                    Vector3 dimensions = Vector3.Max(Vector3.one * .25f, s * scale);
                    var local = q * dimensions;
                    box.size = new Vector3(Mathf.Abs(local.x / size.x), Mathf.Abs(local.y / size.y), Mathf.Abs(local.z / size.z));
                }
                var node = GetComponentInChildren<ScanNodeProperties>(true);
                if (node) node.headerText = "Golden " + name + " statue";
                foreach (var r in graphics)
                {
                    if (!r || r.gameObject.layer == 22 || r.gameObject.layer == 14) continue;
                    if (!original) original = r;
                    r.forceRenderingOff = true;
                }
            }
            catch
            {
                Destroy(model.gameObject);
                if (anchor) Destroy(anchor);
                enabled = false;
                throw;
            }
        }

        // Use the stock bar mesh as a visibility signal even if the item cached
        // its renderer list before the pose arrived.
        private void LateUpdate()
        {
            if (!anchor || !Item) return;
            bool visible = !Item.isPocketed && !Item.deactivated && (!original || original.enabled);
            if (anchor.activeSelf != visible) anchor.SetActive(visible);
        }
    }
}
