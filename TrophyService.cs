using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using CookiesShared;
using HarmonyLib;
using System.Reflection.Emit;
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
        private static bool installed, warned, saveHook, loadHook, capturing;
        private static int saveIndex, loadIndex, generation;
        internal static void CancelPending()
        {
            generation++;
            candidates.Clear();
            giftBars.Clear();
            tooManyGiftsUntil = 0;
        }

        private static float tooManyGiftsUntil;
        private static bool giftObserver;
        private static readonly Dictionary<ulong, float> giftBars = new Dictionary<ulong, float>();
        private static readonly List<Candidate> candidates = new List<Candidate>();
        private sealed class Candidate
        {
            internal GoldStatue Cast;
            internal GrabbableObject Bar;
            internal ulong Id;
            internal bool Ambiguous;
        }

        internal static void Install(Harmony harmony, BepInEx.Logging.ManualLogSource logger)
        {
            harmony.PatchAll(typeof(TrophyService));
            // Observe the existing vanilla notification. Never send one or modify its arguments.
            giftObserver = ClientRuntime.Hook(harmony, logger, typeof(GiftBoxItem), "OpenGiftBoxClientRpc",
                typeof(TrophyService), nameof(GiftOpened), signature: new[] { typeof(NetworkObjectReference), typeof(int), typeof(Vector3) });
            installed = true;
            ClientRuntime.Hook(harmony, logger, typeof(StartOfRound), "Start",
                typeof(TrophySync), nameof(TrophySync.Begin), signature: Type.EmptyTypes);
        }

        internal static void Uninstall()
        {
            installed = false;
            Clear();
        }

        private static void Warn(Exception ex)
        {
            if (warned) return;
            warned = true;
            ClientRuntime.WarnOnce("Gold statue unavailable.", ex);
        }

        internal static void Schedule(GoldStatue statue, byte[] pose, Vector3 origin)
        {
            var round = StartOfRound.Instance;
            if (!installed || !round || !CookiesScrapsBase.NormalHost || round.shipIsLeaving ||
                !CookiesScrapsBase.SellStatues.Value) return;
            round.StartCoroutine(Drop(round, origin, statue, pose, CookiesScrapsBase.StatueValue.Value, generation));
        }

        private static IEnumerator Drop(StartOfRound round, Vector3 origin, GoldStatue statue, byte[] data, int value, int session)
        {
            // Scheduled only once, after the server confirms death.
            yield return null;
            // Wait for contact and a short settling period. A lost or
            // out-of-bounds body must never stall a pickup indefinitely.
            float deadline = Time.time + 5f;
            while (statue && statue.gameObject.activeInHierarchy && !statue.Landed && Time.time < deadline)
            {
                if (session != generation || !round || !round.IsSpawned || round.shipIsLeaving || !installed) yield break;
                yield return null;
            }
            // A cosmetic cast can be retired before landing. Its absence never
            // authorizes a new reward and never cancels an already confirmed one.
            if (session != generation || !round || round != StartOfRound.Instance || !round.IsServer || !round.IsSpawned ||
                !round.allItemsList || round.allItemsList.itemsList == null || round.shipIsLeaving ||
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
                    var body = statue ? statue.Body : null;
                    if (body && statue.Landed)
                    {
                        var at = body.worldCenterOfMass;
                        at.y = pos.y;
                        // Peers observe the same strike, but rigid bodies can fall
                        // in different directions. Stay inside the matching radius.
                        if ((at - pos).sqrMagnitude < 1.21f &&
                            Physics.Raycast(at, Vector3.down, out var near, 16, mask, QueryTriggerInteraction.Ignore) &&
                            (!grounded || Mathf.Abs(near.point.y - hit.point.y) < .55f) &&
                            !Physics.Linecast(pos, at, mask, QueryTriggerInteraction.Ignore))
                        {
                            hit = near;
                            grounded = true;
                        }
                    }
                    if (!grounded || !round.propsContainer) yield break;
                    pos = hit.point + Vector3.up * .25f;
                    bool ship = hit.transform && round.elevatorTransform && round.shipBounds &&
                        hit.transform.IsChildOf(round.elevatorTransform) &&
                        round.shipBounds.bounds.Contains(pos);
                    var go = Object.Instantiate(type.spawnPrefab, pos, Quaternion.identity,
                        ship ? round.elevatorTransform : round.propsContainer);
                    var item = go.GetComponent<GrabbableObject>();
                    try
                    {
                        if (!item || !item.NetworkObject) throw new InvalidDataException("Invalid vanilla gold bar.");
                        item.isInElevator = item.isInShipRoom = ship;
                        item.SetScrapValue(value);
                        item.NetworkObject.Spawn(true);
                    }
                    catch { if (!item || !item.IsSpawned) Object.Destroy(go); throw; }
                    if (data != null) Attach(item, data, statue);
                    else if (statue) statue.Condense();
                    break;
                }
            }
            catch (Exception e) { Warn(e); }
        }

        internal static bool Bar(GrabbableObject item) => item && item.itemProperties && item.itemProperties.name == "GoldBar";

        internal static void Attach(GrabbableObject item, byte[] data, GoldStatue cast)
        {
            if (!Bar(item) || data == null || data.Length < 13 || item.TryGetComponent<TrophyItem>(out _)) return;
            var trophy = item.gameObject.AddComponent<TrophyItem>();
            trophy.Item = item;
            trophy.Data = data;
            try
            {
                trophy.Show();
                if (cast) trophy.PresentBody(cast);
            }
            catch (Exception ex) { Warn(ex); }
        }

        private static void GiftOpened(GiftBoxItem __instance, NetworkObjectReference __0)
        {
            if (!installed || !__instance || __instance.IsServer || !StartOfRound.Instance) return;
            // The gift notification can arrive before Start. Bound the cache
            // even during a burst and favor leaving ambiguous bars unchanged.
            float now = Time.realtimeSinceStartup;
            if (giftBars.Count >= 128)
            {
                float last = now;
                foreach (var expiry in giftBars.Values) last = Mathf.Max(last, expiry);
                tooManyGiftsUntil = last;
                giftBars.Clear();
            }
            giftBars[__0.NetworkObjectId] = now + 8f;
        }

        private static bool FromGift(ulong id)
        {
            float now = Time.realtimeSinceStartup;
            return now < tooManyGiftsUntil || (giftBars.TryGetValue(id, out var until) && until > now);
        }

        // A guest can only decorate a witnessed drop. Leave unrecognized or
        // ambiguous loot untouched, including a gift opened beside a kill.
        internal static void ObserveBar(GrabbableObject item)
        {
            var round = StartOfRound.Instance;
            if (!installed || !giftObserver || !item || !item.IsSpawned || item.IsServer || !round ||
                round.isChallengeFile || round.inShipPhase || item.isHeld || item.isPocketed ||
                !CookiesScrapsBase.Statues.Value || item.TryGetComponent<TrophyItem>(out _) ||
                FromGift(item.NetworkObjectId)) return;
            var cast = Midas.FindDrop(item.transform.position);
            if (!cast) return;
            var candidate = new Candidate { Cast = cast, Bar = item, Id = item.NetworkObjectId };
            candidates.Add(candidate);
            try { round.StartCoroutine(MatchBar(round, candidate, generation)); }
            catch { candidates.Remove(candidate); throw; }
        }

        private static IEnumerator MatchBar(StartOfRound round, Candidate candidate, int session)
        {
            try
            {
                yield return new WaitForSecondsRealtime(.18f);
                if (session != generation || !round || round != StartOfRound.Instance || round.inShipPhase ||
                    round.isChallengeFile || !installed || !CookiesScrapsBase.Statues.Value) yield break;
                var bar = candidate.Bar;
                var cast = candidate.Cast;
                if (!cast || !Bar(bar) || bar.IsServer || !bar.IsSpawned || bar.NetworkObjectId != candidate.Id ||
                    FromGift(candidate.Id) || candidate.Ambiguous || bar.TryGetComponent<TrophyItem>(out _)) yield break;
                foreach (var other in candidates)
                {
                    if (other == candidate || other.Cast != cast || FromGift(other.Id)) continue;
                    candidate.Ambiguous = other.Ambiguous = true;
                }
                if (candidate.Ambiguous) yield break;
                try { Attach(bar, cast.TakePose(), cast); }
                catch (Exception e) { Warn(e); }
            }
            finally { candidates.Remove(candidate); }
        }

        [HarmonyTranspiler, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static IEnumerable<CodeInstruction> ObserveSave(IEnumerable<CodeInstruction> instructions) =>
            Observe(instructions, AccessTools.PropertyGetter(typeof(Component), "transform"), nameof(CaptureTrophy));

        [HarmonyTranspiler, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static IEnumerable<CodeInstruction> ObserveLoad(IEnumerable<CodeInstruction> instructions) =>
            Observe(instructions, AccessTools.PropertyGetter(typeof(NetworkBehaviour), "NetworkObject"), nameof(RestoreTrophy));

        // At both v81 call sites the grabbable is already on the stack. Leave
        // the original reference, array values and vanilla control flow intact.
        private static IEnumerable<CodeInstruction> Observe(IEnumerable<CodeInstruction> instructions,
            System.Reflection.MethodInfo getter, string callback)
        {
            var body = new List<CodeInstruction>(instructions);
            int at = body.FindIndex(op => op.Calls(getter));
            bool saving = callback == nameof(CaptureTrophy);
            // Confirm both the producer and consumer. A unique getter alone
            // doesn't guarantee the object on the stack is a grabbable item.
            bool supported = at > 0 && at + 2 < body.Count &&
                body.FindLastIndex(op => op.Calls(getter)) == at &&
                (saving
                    ? body[at-1].opcode == OpCodes.Ldelem_Ref &&
                      body[at+1].Calls(AccessTools.PropertyGetter(typeof(Transform), "position")) &&
                      body[at+2].Calls(AccessTools.Method(typeof(List<Vector3>), "Add"))
                    : body[at-1].IsLdloc() && body[at+1].opcode == OpCodes.Ldc_I4_0 &&
                      body[at+2].Calls(AccessTools.Method(typeof(NetworkObject), "Spawn", new[] { typeof(bool) })));
            if (saving) saveHook = supported;
            else loadHook = supported;
            if (!supported)
            {
                ClientRuntime.WarnOnce("Skipping incompatible trophy save hook " + callback);
                return body;
            }
            body.InsertRange(at, new[]
            {
                new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(body[at]),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(TrophyService), callback))
            });
            return body;
        }

        private static int Cm(float x) => Mathf.RoundToInt(x * 100f);

        private static VariantStamp Stamp(int index, GrabbableObject item)
        {
            var p = item.transform.position;
            var type = item.itemProperties;
            return new VariantStamp(index, type.itemId, type.isScrap ? item.scrapValue : 0,
                Cm(p.x), Cm(p.y), Cm(p.z));
        }

        // Extra save data is independent of the vanilla ship arrays. Stamp each
        // pose at the exact item index accepted by the game's save loop.
        private static readonly List<int> stamps = new List<int>();
        private static readonly List<byte[]> poses = new List<byte[]>();
        private static int[] loaded;
        private static int cursor;
        internal const int MaxRecords = 1024;

        [HarmonyPrefix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void StartSave(GameNetworkManager __instance)
        {
            var round = StartOfRound.Instance;
            capturing = installed && saveHook && loadHook && __instance && __instance.isHostingGame &&
                round && round.IsServer && !round.isChallengeFile;
            saveIndex = 0;
            ResetSave();
        }

        private static void ResetSave()
        {
            stamps.Clear();
            poses.Clear();
        }

        private static void CaptureTrophy(GrabbableObject item)
        {
            if (!capturing) return;
            int index = saveIndex++;
            try
            {
                if (Bar(item) && item.TryGetComponent<TrophyItem>(out var trophy))
                {
                    if (poses.Count >= MaxRecords || trophy.Data == null || trophy.Data.Length < 13 ||
                        trophy.Data.Length > TrophyPose.Limit) { capturing = false; return; }
                    Stamp(index, item).Write(stamps, (ulong)poses.Count);
                    poses.Add(trophy.Data);
                }
            }
            catch (Exception ex) { capturing = false; Warn(ex); }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameNetworkManager), "SaveItemsInShip")]
        private static void Commit(GameNetworkManager __instance)
        {
            if (!capturing || !__instance || !__instance.isHostingGame || !StartOfRound.Instance ||
                !StartOfRound.Instance.IsServer || StartOfRound.Instance.isChallengeFile)
            {
                capturing = false;
                ResetSave();
                return;
            }
            capturing = false;
            string file = __instance.currentSaveFileName;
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
            finally { ResetSave(); }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "LoadShipGrabbableItems")]
        private static void Load(StartOfRound __instance)
        {
            EndLoad();
            loadIndex = 0;
            if (!installed || !loadHook || !saveHook || !__instance || __instance.isChallengeFile || !__instance.IsServer || !GameNetworkManager.Instance) return;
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

        private static void RestoreTrophy(GrabbableObject item)
        {
            int index = loadIndex++;
            try
            {
                if (loaded != null && Bar(item) && Stamp(index, item).TryRead(loaded, ref cursor, out var i)
                    && i < (ulong)poses.Count)
                    Attach(item, poses[(int)i], null);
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
            TrophySync.End();
            EndLoad();
            stamps.Clear();
            CancelPending();
            capturing = warned = false;
            TrophyPose.Clear();
        }
    }
}
