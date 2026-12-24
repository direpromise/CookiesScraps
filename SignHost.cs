using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using CookiesShared;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CookiesScraps
{
    // Only the host evaluates bonus credits. Keep the original scrap value for
    // save data and seed rolls. Both signs and presents can patch this method.
    [HarmonyPatch(typeof(DepositItemsDesk), "SellItemsOnServer")]
    internal static class SignSale
    {
        [HarmonyTranspiler, HarmonyAfter("ChocolateCookies.CookiesPresents")]
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var field = AccessTools.Field(typeof(GrabbableObject), "scrapValue");
            var adjust = AccessTools.Method(typeof(SignSale), nameof(Adjust));
            foreach (var op in instructions)
            {
                // Also preserve the result when CookiesPresents has already
                // replaced this read with its own accessor.
                var method = op.operand as System.Reflection.MethodInfo;
                bool read = (op.opcode == OpCodes.Ldfld && op.LoadsField(field)) ||
                    (op.opcode == OpCodes.Call && method?.Name == "SaleValue" &&
                     method.DeclaringType?.FullName == "CookiesGift.GoldenSale");
                if (read) yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(op);
                yield return op;
                if (read) yield return new CodeInstruction(OpCodes.Call, adjust);
            }
        }

        internal static int Adjust(GrabbableObject item, int value)
        {
            if (value <= 0 || !(item is Shovel) || !item.IsServer ||
                !CookiesScrapsBase.HostBonus.Value || !GoldenSigns.IsGold(item)) return value;
            return (int)Math.Min(int.MaxValue, (long)value * CookiesScrapsBase.Multiplier.Value);
        }
    }

    internal static class SignStrikes
    {
        private static bool Active(Shovel sign, PlayerControllerB wielder)
        {
            return sign && sign.IsServer && sign.IsSpawned && CookiesScrapsBase.OneHit.Value &&
                wielder && !wielder.isPlayerDead && sign.isHeld && !sign.isPocketed &&
                wielder.currentlyHeldObjectServer == sign && sign.playerHeldBy == wielder &&
                GoldenSigns.IsGold(sign);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyServerRpc))]
        private static void BeforeContact(EnemyAI __instance, out bool __state)
            => __state = __instance.IsServer && !__instance.isEnemyDead;

        // v81 reports a melee strike as hitID 1. Use the existing report for
        // remote players as well. Never increase force on the shared weapon.
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyServerRpc))]
        private static void Contact(EnemyAI __instance, int __0, int __1, int __3, bool __state)
        {
            if (!__state || __3 != 1 || __1 < 0 || !StartOfRound.Instance) return;
            var players = StartOfRound.Instance.allPlayerScripts;
            if (players == null || __1 >= players.Length) return;
            var player = players[__1];
            if (!player || !(player.currentlyHeldObjectServer is Shovel sign) ||
                !Active(sign, player) || sign.shovelHitForce != __0) return;
            if (!player.gameplayCamera) return;
            // Reject a stale or unrelated hit report outside plausible reach.
            if ((player.transform.position - __instance.transform.position).sqrMagnitude > 36f) return;
            var contact = Midas.SwingPoint(player);
            if (__instance.isEnemyDead) Midas.Announce(__instance, contact);
            else Finish(__instance, contact);
        }

        // Vanilla reports a shovel strike only if a surface or IHittable accepts it.
        // A guest can hit an immune collider in open air without sending that RPC.
        // Report just the held sign in that case. Only the host chooses targets.
        private const string SwingMessage = "ChocolateCookies.CookiesScraps.Swing.v1";
        private static CustomMessagingManager messages;
        private static int reportedFrame = -1;
        private static ulong reportedSign;
        private static readonly Dictionary<ulong, float> LastSwing = new Dictionary<ulong, float>();

        [HarmonyPostfix, HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartHost))]
        private static void Listen(NetworkManager __instance, bool __result)
        {
            if (!__result || !__instance.IsServer) return;
            Uninstall();
            messages = __instance.CustomMessagingManager;
            messages?.RegisterNamedMessageHandler(SwingMessage, ReceiveSwing);
        }

        internal static void Uninstall()
        {
            messages?.UnregisterNamedMessageHandler(SwingMessage);
            messages = null;
            LastSwing.Clear();
            reportedFrame = -1;
        }

        private static void ReceiveSwing(ulong sender, FastBufferReader data)
        {
            var net = NetworkManager.Singleton;
            if (!net || !net.IsServer || !CookiesScrapsBase.OneHit.Value ||
                sender == NetworkManager.ServerClientId || data.Length - data.Position != sizeof(ulong) ||
                !net.ConnectedClients.ContainsKey(sender)) return;

            // Lethal Company uses scene players. NGO's optional PlayerObject
            // is normally null, so verify both the sign and its actual holder.
            data.ReadValueSafe(out ulong id);
            if (!net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) ||
                !obj || obj.OwnerClientId != sender || !obj.TryGetComponent<Shovel>(out var sign)) return;
            var player = sign.playerHeldBy;
            if (!player || player.actualClientId != sender || !player.isPlayerControlled ||
                !Active(sign, player)) return;
            float now = Time.realtimeSinceStartup;
            if (LastSwing.TryGetValue(sender, out float last) && now - last < .3f) return;
            LastSwing[sender] = now;
            Sweep(player);
        }

        // Capture the living pose before vanilla processes fragile one-HP targets.
        [HarmonyPrefix, HarmonyPatch(typeof(Shovel), nameof(Shovel.HitShovel))]
        private static void BeforeStrike(Shovel __instance, bool __0, PlayerControllerB ___previousPlayerHeldBy)
        {
            if (!__0 && __instance.IsServer && Active(__instance, ___previousPlayerHeldBy))
                Sweep(___previousPlayerHeldBy);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Shovel), nameof(Shovel.HitShovel))]
        private static void LocalSwing(Shovel __instance, bool __0, PlayerControllerB ___previousPlayerHeldBy)
        {
            var player = __instance.playerHeldBy;
            if (__0 || !player || player != ___previousPlayerHeldBy) return;
            if (__instance.IsServer) return;

            if (!__instance.IsOwner || !__instance.IsSpawned || !__instance.isHeld ||
                __instance.isPocketed || player.isPlayerDead || player.currentlyHeldObjectServer != __instance ||
                !VariantMemory.HostHasSeeds ||
                (reportedFrame == Time.frameCount && reportedSign == __instance.NetworkObjectId) ||
                !GoldenSigns.IsGold(__instance) || !Sweep(player, true)) return;
            var net = NetworkManager.Singleton;
            if (!net || !net.IsConnectedClient || net.CustomMessagingManager == null) return;
            using (var writer = new FastBufferWriter(sizeof(ulong), Allocator.Temp))
            {
                writer.WriteValueSafe(__instance.NetworkObjectId);
                net.CustomMessagingManager.SendNamedMessage(SwingMessage, NetworkManager.ServerClientId,
                    writer, NetworkDelivery.ReliableSequenced);
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Shovel), nameof(Shovel.HitShovelServerRpc))]
        private static void RemoteSwing(Shovel __instance)
        {
            if (!__instance.IsServer)
            {
                if (__instance.IsOwner)
                {
                    reportedFrame = Time.frameCount;
                    reportedSign = __instance.NetworkObjectId;
                }
                return;
            }
            if (!__instance.IsOwner && Active(__instance, __instance.playerHeldBy))
            {
                LastSwing[__instance.OwnerClientId] = Time.realtimeSinceStartup;
                Sweep(__instance.playerHeldBy);
            }
        }

        private static readonly Collider[] Hits = new Collider[96];

        private static bool Sweep(PlayerControllerB player, bool checkOnly = false)
        {
            var round = StartOfRound.Instance;
            if (!round || !player.gameplayCamera) return false;
            var camera = player.gameplayCamera.transform;
            var start = camera.position - camera.right * .35f;
            int count = Physics.OverlapCapsuleNonAlloc(start, start + camera.forward * 1.5f, .8f,
                Hits, ~0, QueryTriggerInteraction.Collide);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                Hits[i] = null;
                if ((checkOnly && found) || !hit || !hit.enabled) continue;
                var detector = hit.GetComponentInParent<EnemyAICollisionDetect>();
                // Don't treat an enemy's distant alert/sound volume as a melee contact.
                if (!detector && ((hit.isTrigger && hit.bounds.extents.sqrMagnitude > 9f) ||
                    hit.TryGetComponent<AudioSource>(out _))) continue;
                var enemy = detector ? detector.mainScript : hit.GetComponentInParent<EnemyAI>();
                if (!enemy || enemy.isEnemyDead || !enemy.IsSpawned ||
                    (round.hangarDoorsClosed && enemy.isInsidePlayerShip != player.isInHangarShipRoom)) continue;
                var point = hit is BoxCollider || hit is SphereCollider || hit is CapsuleCollider
                    ? hit.ClosestPoint(camera.position) : hit.bounds.ClosestPoint(camera.position);
                if (Physics.Linecast(camera.position, point, round.collidersAndRoomMaskAndDefault,
                    QueryTriggerInteraction.Ignore)) continue;
                found = true;
                if (!checkOnly) Finish(enemy, point);
            }
            return found;
        }

        private static void Finish(EnemyAI enemy, Vector3? contact = null)
        {
            if (!enemy || !enemy.IsServer || !enemy.IsSpawned || enemy.isEnemyDead ||
                !enemy.enemyType || !enemy.NetworkObject || enemy.NetworkObject.IsPlayerObject) return;
            Midas.Announce(enemy, contact);
            try
            {
                if (enemy.inSpecialAnimationWithPlayer) enemy.CancelSpecialAnimationWithPlayer();
                // Preserve native death animations and drops for ordinary enemies.
                // A host may remove otherwise immortal AI through Netcode.
                // A bloom without its burst victim cannot build the corpse in its death RPC.
                if (enemy is CadaverBloomAI bloom && !bloom.burstPlayer)
                {
                    enemy.NetworkObject.Despawn(true);
                    return;
                }
                if (enemy.enemyType.canDie && !enemy.enemyType.destroyOnDeath)
                    enemy.KillEnemyClientRpc(false);
                else if (enemy.enemyType.canBeDestroyed)
                    enemy.KillEnemy(true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[CookiesScraps] Native death failed. " + ex.Message);
            }
            // Some enemy implementations ignore normal death or leave their
            // network object alive. Never edit shared EnemyType flags.
            if (enemy && enemy.IsSpawned && !enemy.isEnemyDead && enemy.NetworkObject)
                enemy.NetworkObject.Despawn(true);
        }
    }
}
