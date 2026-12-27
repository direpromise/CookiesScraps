using System;
using System.Collections;
using System.Collections.Generic;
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
            return SalePatch.Apply(instructions, AccessTools.Method(typeof(SignSale), nameof(Adjust)), true, out _);
        }

        internal static int Adjust(GrabbableObject item, int value)
        {
            try
            {
                if (value <= 0 || !item || !(item is Shovel) || !item.IsServer ||
                    !CookiesScrapsBase.NormalHost || !CookiesScrapsBase.HostBonus.Value || !GoldenSigns.IsGold(item)) return value;
                return VariantRoll.SaleAmount(value, CookiesScrapsBase.Multiplier.Value);
            }
            catch (Exception e) { ClientRuntime.WarnOnce("Keeping original sign price.", e); return value; }
        }
    }

    internal static class SignStrikes
    {
        private static bool Active(Shovel sign, PlayerControllerB wielder)
        {
            return sign && sign.IsServer && sign.IsSpawned && CookiesScrapsBase.NormalHost && CookiesScrapsBase.OneHit.Value &&
                ClientRuntime.Playing(wielder) && wielder.IsSpawned && sign.OwnerClientId == wielder.OwnerClientId &&
                (wielder.IsOwner ? ClientRuntime.InGameplay(wielder) : wielder.OwnerClientId == wielder.actualClientId) &&
                sign.isHeld && !sign.isPocketed &&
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
            if (!player.gameplayCamera || !Swings.TryGetValue(sign, out var swing) || !swing.Released ||
                swing.Player != player || !Valid(swing)) return;
            // Use the same live capsule and obstruction test as the impact timer.
            // A reported player index or enemy alone is never proof of contact.
            Consume(sign, swing);
        }

        // v81 syncs wind-up and release even if an immune target does not
        // accept a hit. Observe those vanilla events for every wielder. No
        // client plugin, custom attack messages or per-frame polling needed.
        private sealed class Swing
        {
            internal PlayerControllerB Player;
            internal bool Released;
            internal float ReleasedAt;
        }

        private static ConditionalWeakTable<Shovel, Swing> Swings =
            new ConditionalWeakTable<Shovel, Swing>();
        internal static void Reset()
        {
            Swings = new ConditionalWeakTable<Shovel, Swing>();
            Array.Clear(Hits, 0, Hits.Length);
        }

        private static readonly WaitForSeconds ImpactDelay = new WaitForSeconds(.13f);
        private static bool Valid(Swing swing)
        {
            float age = Time.time - swing.ReleasedAt;
            return swing.Released && age >= 0 && age < .65f;
        }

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
            // Server-only observer of the vanilla release. Require a matching
            // owned sign on the host. No guest-side player state is written.
            if (!__instance || !__instance.IsServer || !__0 || __2 || !Mathf.Approximately(__1, .4f) ||
                !(__instance.currentlyHeldObjectServer is Shovel sign) ||
                !Swings.TryGetValue(sign, out var swing) || swing.Released ||
                swing.Player != __instance || !Active(sign, __instance)) return;
            swing.ReleasedAt = Time.time;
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
            if (!Valid(swing) || !Active(sign, swing.Player)) return;
            try { Sweep(swing.Player); }
            catch (Exception e) { ClientRuntime.WarnOnce("Skipped golden hit.", e); }
            finally { Array.Clear(Hits, 0, Hits.Length); }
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
                Finish(enemy, Midas.SwingPoint(player));
            }
        }

        private static void Finish(EnemyAI enemy, Vector3? contact = null)
        {
            if (!enemy || !enemy.IsServer || !enemy.IsSpawned || enemy.isEnemyDead || !CookiesScrapsBase.NormalHost ||
                !enemy.enemyType || !enemy.NetworkObject || enemy.NetworkObject.IsPlayerObject ||
                !Midas.BeginFinish(enemy)) return;
            var type = enemy.enemyType;
            bool destroy = type.destroyOnDeath || !type.canDie || (enemy is CadaverBloomAI flower && !flower.burstPlayer);
            if (destroy && !type.canBeDestroyed) return;
            Midas.OnKillingHit(enemy, contact);
            try
            {
                if (enemy.inSpecialAnimationWithPlayer) enemy.CancelSpecialAnimationWithPlayer();
                // The game's destroy branch only accepts explicitly destroyable enemies.
                // Never despawn arbitrary scripts or change the shared enemy definition.
                if (destroy)
                {
                    enemy.KillEnemy(true);
                    if (!enemy || !enemy.IsSpawned) Midas.ConfirmRemoval(enemy);
                }
                else enemy.KillEnemyClientRpc(false);
            }
            catch (Exception ex) { ClientRuntime.WarnOnce("Native golden hit failed.", ex); }
        }
    }
}
