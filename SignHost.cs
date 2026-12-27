using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using GameNetcodeStuff;
using CookiesShared;
using HarmonyLib;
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
            if (value <= 0 || !item || !(item is Shovel) || !item.IsServer ||
                !CookiesScrapsBase.NormalHost || !CookiesScrapsBase.HostBonus.Value || !GoldenSigns.IsGold(item)) return value;
            return VariantRoll.SaleAmount(value, CookiesScrapsBase.Multiplier.Value);
        }
    }

    internal static class SignStrikes
    {
        private static bool Active(Shovel sign, PlayerControllerB wielder)
        {
            return sign && sign.IsServer && sign.IsSpawned && CookiesScrapsBase.NormalHost && CookiesScrapsBase.OneHit.Value &&
                ClientRuntime.Playing(wielder) && sign.isHeld && !sign.isPocketed &&
                wielder.currentlyHeldObjectServer == sign && sign.playerHeldBy == wielder &&
                GoldenSigns.IsGold(sign);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyServerRpc))]
        private static void BeforeContact(EnemyAI __instance, out bool __state)
            => __state = __instance && __instance.IsServer && !__instance.isEnemyDead && CookiesScrapsBase.NormalHost;

        // v81 reports a melee strike as hitID 1. Use the existing report for
        // remote players as well. Never increase force on the shared weapon.
        [HarmonyPostfix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyServerRpc))]
        private static void Contact(EnemyAI __instance, int __0, int __1, int __3, bool __state)
        {
            if (!__state || !__instance || __3 != 1 || __1 < 0 || !StartOfRound.Instance) return;
            var players = StartOfRound.Instance.allPlayerScripts;
            if (players == null || __1 >= players.Length) return;
            var player = players[__1];
            if (!player || !(player.currentlyHeldObjectServer is Shovel sign) ||
                !Active(sign, player) || sign.shovelHitForce != __0) return;
            if (!player.gameplayCamera) return;
            // Reject a stale or unrelated hit report outside plausible reach.
            if ((player.transform.position - __instance.transform.position).sqrMagnitude > 36f) return;
            var contact = Midas.SwingPoint(player);
            if (__instance.isEnemyDead) Midas.OnKillingHit(__instance, contact);
            else Finish(__instance, contact);
        }

        // v81 syncs wind-up and release even if an immune target does not
        // accept a hit. Observe those vanilla events for every wielder. No
        // client plugin, custom attack messages or per-frame polling needed.
        private sealed class Swing
        {
            internal PlayerControllerB Player;
            internal bool Released;
        }

        private static ConditionalWeakTable<Shovel, Swing> Swings =
            new ConditionalWeakTable<Shovel, Swing>();
        internal static void Reset()
        {
            Swings = new ConditionalWeakTable<Shovel, Swing>();
            Array.Clear(Hits, 0, Hits.Length);
        }

        private static readonly WaitForSeconds ImpactDelay = new WaitForSeconds(.13f);

        [HarmonyPostfix, HarmonyPatch(typeof(Shovel), "ReelUpSFXServerRpc")]
        private static void WindUp(Shovel __instance)
        {
            if (!__instance || !__instance.IsServer) return;
            Swings.Remove(__instance);
            var player = __instance.playerHeldBy;
            if (Active(__instance, player))
                Swings.Add(__instance, new Swing { Player = player });
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Shovel), nameof(Shovel.DiscardItem))]
        private static void Cancel(Shovel __instance)
        {
            if (__instance && __instance.IsServer) Swings.Remove(__instance);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlayerControllerB), "IsInSpecialAnimationServerRpc")]
        private static void Release(PlayerControllerB __instance, bool __0, float __1, bool __2)
        {
            // SwingShovel(false) sends this specific 0.4s animation. Require
            // the same armed sign and holder. A cancelled wind-up sends none.
            if (!__instance || !__instance.IsServer || !__0 || __2 || !Mathf.Approximately(__1, .4f) ||
                !(__instance.currentlyHeldObjectServer is Shovel sign) ||
                !Swings.TryGetValue(sign, out var swing) || swing.Released ||
                swing.Player != __instance || !Active(sign, __instance)) return;
            swing.Released = true;
            sign.StartCoroutine(AtImpact(sign, swing));
        }

        private static IEnumerator AtImpact(Shovel sign, Swing swing)
        {
            // Match reelUpShovel's impact delay. A real hit report can
            // arrive first, in which case the swing has already been consumed.
            yield return ImpactDelay;
            yield return null;
            if (sign && Swings.TryGetValue(sign, out var current) && current == swing)
                Consume(sign, swing);
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Shovel), nameof(Shovel.HitShovelServerRpc))]
        private static void ReportedHit(Shovel __instance)
        {
            if (__instance && __instance.IsServer && Swings.TryGetValue(__instance, out var swing) && swing.Released)
                Consume(__instance, swing);
        }

        private static void Consume(Shovel sign, Swing swing)
        {
            Swings.Remove(sign);
            if (Active(sign, swing.Player)) Sweep(swing.Player);
        }

        private static readonly Collider[] Hits = new Collider[96];

        private static void Sweep(PlayerControllerB player)
        {
            var round = StartOfRound.Instance;
            if (!round || !player.gameplayCamera) return;
            var camera = player.gameplayCamera.transform;
            var start = camera.position - camera.right * .35f;
            int count = Physics.OverlapCapsuleNonAlloc(start, start + camera.forward * 1.5f, .8f,
                Hits, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                var hit = Hits[i];
                Hits[i] = null;
                if (!hit || !hit.enabled) continue;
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
                Finish(enemy, point);
            }
        }

        private static void Finish(EnemyAI enemy, Vector3? contact = null)
        {
            if (!enemy || !enemy.IsServer || !enemy.IsSpawned || enemy.isEnemyDead || !CookiesScrapsBase.NormalHost ||
                !enemy.enemyType || !enemy.NetworkObject || enemy.NetworkObject.IsPlayerObject ||
                !Midas.BeginFinish(enemy)) return;
            Midas.OnKillingHit(enemy, contact);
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
            {
                try { enemy.NetworkObject.Despawn(true); }
                catch (Exception ex) { Debug.LogWarning("[CookiesScraps] Could not finish enemy. " + ex.Message); }
            }
        }
    }
}
