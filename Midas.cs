using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using CookiesShared;
using GameNetcodeStuff;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CookiesScraps
{
    // Every renderer, mesh, sound source and rigid body is local to this client.
    internal static class Midas
    {
        private static Material gold, shine, polished;
        internal static Material Polished => polished;
        private static bool reflective;
        internal static bool Reflective => reflective;
        internal static Material Shine
        {
            get
            {
                if (shine) return shine;
                var shader = Shader.Find("HDRP/Unlit");
                if (!shader || !shader.isSupported) return null;
                shine = new Material(shader) { name = "Midas highlights", enableInstancing = true };
                shine.SetColor("_UnlitColor", new Color(5.6f, 4.15f, 1.72f));
                return shine;
            }
        }

        private static Texture2D foil;
        internal static Texture2D Foil => foil;
        private static bool warned;

        internal static void Install(Harmony harmony, BepInEx.Logging.ManualLogSource log)
        {
            void Observe(Type target, string name, string handler, bool prefix = true) =>
                ClientRuntime.Hook(harmony, log, target, name, typeof(Midas), handler, prefix);
            Observe(typeof(EnemyAI), "HitEnemyOnLocalClient", nameof(LocalHit));
            Observe(typeof(EnemyAI), "HitEnemyClientRpc", nameof(RemoteHit));
            Observe(typeof(EnemyAI), "KillEnemyClientRpc", nameof(NormalKill));
            Observe(typeof(EnemyAI), "KillEnemy", nameof(ImmediateKill));
            Observe(typeof(PlayerControllerB), "DamagePlayerFromOtherClientClientRpc", nameof(PlayerHit));
            Observe(typeof(PlayerControllerB), "SpawnDeadBody", nameof(PlayerDeath), false);
            Observe(typeof(StartOfRound), "ReviveDeadPlayers", nameof(Clear));
            Observe(typeof(GameNetworkManager), "StartDisconnect", nameof(Disconnect));
            Observe(typeof(StartOfRound), "OnDestroy", nameof(Disconnect));
        }

        // Sample a reflection ramp along the frozen mesh normals. This keeps the
        // highlights readable even in dark facilities without reflection probes.
        private static Texture2D Reflection()
        {
            const int n = 256;
            var ramp = new Texture2D(n, n, TextureFormat.RGBA32, true);
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; ++y)
            for (int x = 0; x < n; ++x)
            {
                float u = x / 255f, v = y / 255f;
                // A dark horizon between two warm reflections, a broad key
                // and a soft edge light. Shared by both sizes and the icon.
                float a = v + .19f * (u - .5f);
                float sky = Mathf.SmoothStep(0f, 1f, (a - .44f) * 7f);
                float floor = Mathf.Exp(-32f * (a - .23f) * (a - .23f));
                float key = Mathf.Exp(-145f * (a - .65f) * (a - .65f));
                float edge = Mathf.Exp(-390f * (u - .86f) * (u - .86f));
                float strip = Mathf.Exp(-540f * (a - .315f) * (a - .315f));
                var c = Color.Lerp(new Color(.48f, .255f, .035f), new Color(1f, .81f, .26f),
                    Mathf.Clamp01(.16f + .68f * sky + .8f * floor));
                float light = .84f * key + .65f * edge + .56f * strip;
                pixels[y*n+x] = Color.Lerp(c, new Color(1f, .985f, .79f), light);
            }
            ramp.name = "Cast gold reflections";
            ramp.wrapMode = TextureWrapMode.Clamp;
            ramp.SetPixels32(pixels);
            ramp.Apply(true, true);
            return ramp;
        }

        private static AudioClip clang;
        private static readonly Queue<GoldStatue> Statues = new Queue<GoldStatue>();
        private sealed class Mark
        {
            internal float Until, DiedUntil;
            internal bool Frozen, Finishing, Removed;
            internal int Frame = -1, Source;
            internal Vector3? Swing;
        }
        private static ConditionalWeakTable<Component, Mark> hits = new ConditionalWeakTable<Component, Mark>();

        // A host can see both the RPC handler and its local hit sweep.
        internal static bool BeginFinish(EnemyAI enemy)
        {
            var hit = hits.GetOrCreateValue(enemy);
            if (hit.Finishing && Time.frameCount - hit.Frame < 10) return false;
            hit.Frame = Time.frameCount;
            hit.Finishing = true;
            return true;
        }

        // A forced death on a modded host takes the same local visual path
        // as a normal killing blow. Guests only observe vanilla game events.
        internal static void OnKillingHit(EnemyAI enemy, Vector3? contact)
        {
            if (enemy && CookiesScrapsBase.NormalHost) Freeze(enemy, null, contact);
        }

        internal static void ConfirmRemoval(EnemyAI enemy)
        {
            if (!ReferenceEquals(enemy, null) && hits.TryGetValue(enemy, out var mark))
                mark.Removed = true;
        }

        private static void MarkHit(Component victim, int source, bool melee)
        {
            if (!victim) return;
            var round = StartOfRound.Instance;
            var players = round ? round.allPlayerScripts : null;
            var p = players != null && (uint)source < (uint)players.Length ? players[source] : null;
            if (!melee || !ClientRuntime.Playing(p) || !(p.currentlyHeldObjectServer is Shovel sign) || !sign ||
                !sign.isHeld || sign.isPocketed || sign.playerHeldBy != p || !GoldenSigns.IsGold(sign))
            {
                if (hits.TryGetValue(victim, out var old)) old.Until = 0;
                return;
            }
            var mark = hits.GetOrCreateValue(victim);
            if (mark.Frozen || (mark.Frame == Time.frameCount && mark.Source == source)) return;
            mark.Frame = Time.frameCount;
            mark.Source = source;
            mark.Until = Time.realtimeSinceStartup + .8f;
            mark.Swing = SwingPoint(p);
        }

        // Some remote deaths arrive before the contact sweep. Use the
        // server's view of the shovel arc, not a client-provided coordinate.
        internal static Vector3 SwingPoint(PlayerControllerB p)
        {
            if (!p) return Vector3.zero;
            if (!StartOfRound.Instance || !p.gameplayCamera) return p.transform.position + Vector3.up;
            var eye = p.gameplayCamera.transform;
            var origin = eye.position - eye.right * .35f;
            var point = origin + eye.forward * 1.2f;
            return Physics.Linecast(origin, point, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                QueryTriggerInteraction.Ignore) ? origin : point;
        }

        // Also handle normal lethal hits with the host bonus off or on a vanilla host.
        // v81 delivers the shooter's enemy hit before the shot RPC, and
        // sometimes even delivers the kill before the hit. Require all three
        // events for a remote blast, in either order. A nearby death alone
        // must never create loot. The local shooter already knows the gun.
        private struct Pending
        {
            internal EnemyAI Enemy;
            internal ShotgunItem Gun;
            internal PlayerControllerB Actor;
            internal int Source;
            internal float Until;
        }
        private static readonly List<Pending> pending = new List<Pending>();
        private static readonly List<Pending> shots = new List<Pending>();
        private static ShotgunItem localGun;
        private static int localFrame = -1;

        private static bool Holding(ShotgunItem gun, PlayerControllerB actor) =>
            gun && gun.IsSpawned && actor && actor.IsSpawned && actor.isPlayerControlled &&
            gun.isHeld && !gun.isPocketed && gun.playerHeldBy == actor &&
            actor.currentlyHeldObjectServer == gun && gun.OwnerClientId == actor.actualClientId;

        internal static void ForgetGun(ShotgunItem __instance)
        {
            if (localGun == __instance) localGun = null;
            for (int i = shots.Count - 1; i >= 0; i--)
                if (shots[i].Gun == __instance) shots.RemoveAt(i);
            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].Gun == __instance) pending.RemoveAt(i);
        }

        private static bool Matches(Pending entry, ShotgunItem gun, PlayerControllerB actor, float now) =>
            entry.Gun == gun && entry.Actor == actor && entry.Source == (int)actor.playerClientId && entry.Until > now;

        internal static void Shot(ShotgunItem gun, Vector3 origin, Vector3 direction, bool golden)
        {
            float now = Time.realtimeSinceStartup;
            var shooter = gun.playerHeldBy;
            bool eligible = golden && Holding(gun, shooter);
            if (gun.IsOwner)
            {
                localFrame = Time.frameCount;
                localGun = eligible ? gun : null;
            }
            // A remote blast can arrive before its hits. Retain only the newest
            // shot per gun, including multi-victim blasts. Discard stale owners.
            for (int i = shots.Count - 1; i >= 0; i--)
                if (shots[i].Gun == gun || !shots[i].Gun || shots[i].Until <= now) shots.RemoveAt(i);
            if (eligible && !gun.IsOwner)
            {
                if (shots.Count >= 32) shots.RemoveAt(0);
                shots.Add(new Pending { Gun = gun, Actor = shooter, Source = (int)shooter.playerClientId, Until = now + .65f });
            }
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var hit = pending[i];
                if (hit.Gun != gun && hit.Enemy && hit.Until > now) continue;
                pending.RemoveAt(i);
                if (eligible && hit.Enemy && Matches(hit, gun, shooter, now))
                    MarkBlast(hit.Enemy, hit.Source);
            }
            // Shotgun victims take damage locally, then the vanilla player
            // death message supplies the cause. Keep crew recoverable.
            var round = StartOfRound.Instance;
            var p = ClientRuntime.Local;
            if (!round || !p || p == gun.playerHeldBy || !p.playerCollider || (!golden && !Recent(p))) return;
            {
                var point = p.playerCollider.ClosestPoint(origin);
                var diff = point - origin;
                if (diff.sqrMagnitude > 900f || Vector3.Angle(direction, diff) >= 30f ||
                    Physics.Linecast(origin, point, round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore)) return;
                if (!golden)
                {
                    if (hits.TryGetValue(p, out var old) && old.Source == -2) old.Until = 0;
                    return;
                }
                var mark = hits.GetOrCreateValue(p);
                mark.Source = -2;
                mark.Until = now + .8f;
            }
        }

        private static void MarkBlast(EnemyAI enemy, int source)
        {
            var mark = hits.GetOrCreateValue(enemy);
            if (mark.Frozen) return;
            mark.Source = source;
            mark.Frame = Time.frameCount;
            mark.Until = Time.realtimeSinceStartup + .8f;
            // Drop at the victim, never at the muzzle or a prior melee point.
            mark.Swing = null;
            if (enemy.isEnemyDead && mark.DiedUntil > Time.realtimeSinceStartup)
                Freeze(enemy);
        }

        private static void EnemyHit(EnemyAI enemy, int force, int source, int id, bool remote)
        {
            if (!enemy) return;
            var round = StartOfRound.Instance;
            var players = round ? round.allPlayerScripts : null;
            var p = players != null && (uint)source < (uint)players.Length ? players[source] : null;
            if (remote && p && p == round.localPlayerController) return; // local RPC echo
            // Any intervening strike supersedes the earlier attribution.
            for (int i = pending.Count - 1; i >= 0; i--)
                if (!pending[i].Enemy || pending[i].Enemy == enemy || pending[i].Until <= Time.realtimeSinceStartup)
                    pending.RemoveAt(i);
            if (id == -1 && (force == 2 || force == 3 || force == 5) && p &&
                p.currentlyHeldObjectServer is ShotgunItem gun && Holding(gun, p) &&
                source == (int)p.playerClientId && GoldenShotgun.IsGold(gun))
            {
                if (!remote && localGun == gun && localFrame == Time.frameCount)
                {
                    MarkBlast(enemy, source);
                    return;
                }
                if (remote)
                {
                    float now = Time.realtimeSinceStartup;
                    for (int i = shots.Count - 1; i >= 0; i--)
                    {
                        if (!Matches(shots[i], gun, p, now)) continue;
                        MarkBlast(enemy, source);
                        return;
                    }
                    if (pending.Count >= 128) pending.RemoveAt(0);
                    pending.Add(new Pending { Gun = gun, Actor = p, Enemy = enemy, Source = source,
                        Until = now + .65f });
                }
            }
            MarkHit(enemy, source, id == 1);
        }

        private static void LocalHit(EnemyAI __instance, int __0, PlayerControllerB __2, int __4)
        {
            if (__2 && __2 != ClientRuntime.Local) return;
            EnemyHit(__instance, __0, __2 ? (int)__2.playerClientId : -1, __4, false);
        }

        private static void RemoteHit(EnemyAI __instance, int __0, int __1, int __3)
            => EnemyHit(__instance, __0, __1, __3, true);

        private static void NormalKill(EnemyAI __instance)
        {
            if (!__instance || __instance.isEnemyDead) return;
            if (Recent(__instance)) Freeze(__instance);
            else hits.GetOrCreateValue(__instance).DiedUntil = Time.realtimeSinceStartup + .55f;
        }

        private static void ImmediateKill(EnemyAI __instance)
        {
            if (__instance && __instance.enemyType && __instance.enemyType.canDie)
                NormalKill(__instance);
        }

        private static void PlayerHit(PlayerControllerB __instance, int __2)
        {
            if (__instance && __instance == ClientRuntime.Local) MarkHit(__instance, __2, true);
        }

        // The ragdoll starts in its bind pose. Sample the live suit before
        // its next animation update and only hide the newly spawned corpse.
        private static void PlayerDeath(int __2, PlayerControllerB __3)
        {
            if (ClientRuntime.Owns(__3) && __3.isPlayerDead && __3.deadBody && Recent(__3) && hits.TryGetValue(__3, out var mark) &&
                (mark.Source == -2 ? __2 == (int)CauseOfDeath.Gunshots : __2 == (int)CauseOfDeath.Bludgeoning))
                Freeze(__3.deadBody, __3);
        }

        private static bool Recent(Component c) =>
            hits.TryGetValue(c, out var mark) && mark.Until > Time.realtimeSinceStartup;

        internal static Material Gold()
        {
            if (!gold)
            {
                // Use real HDRP highlights as the frozen body rotates. Keep a
                // warm emissive floor so silhouettes read inside unlit facilities.
                var shader = Shader.Find("HDRP/Lit");
                reflective = shader && shader.isSupported;
                if (!reflective) shader = Shader.Find("HDRP/Unlit");
                if (!shader || !shader.isSupported) throw new InvalidOperationException("Missing gold shader");
                gold = new Material(shader) { name = "Cookies cast gold", enableInstancing = true };
                foil = Reflection();
                if (reflective)
                {
                    gold.SetColor("_BaseColor", new Color(1f, .79f, .22f));
                    gold.SetFloat("_Metallic", .94f);
                    gold.SetFloat("_Smoothness", .88f);
                    gold.SetColor("_EmissiveColor", new Color(.48f,.31f,.043f));
                    polished = new Material(gold) { name = "Cookies polished gold" };
                    polished.SetTexture("_BaseColorMap", foil);
                    polished.SetColor("_BaseColor", Color.white);
                    polished.SetFloat("_AlbedoAffectEmissive", 1f);
                    polished.SetColor("_EmissiveColor", new Color(1.12f,1.09f,.93f));
                }
                else
                {
                    gold.SetTexture("_UnlitColorMap", foil);
                    gold.SetColor("_UnlitColor", new Color(1.35f, 1.3f, 1.08f));
                    polished = gold;
                }
            }
            return gold;
        }

        internal static GoldStatue FindDrop(Vector3 position)
        {
            // Only associate a newly spawned bar with a witnessed death. Avoid
            // guessing about old ship inventory, ambiguous kills or other loot.
            GoldStatue match = null;
            foreach (var statue in Statues)
            {
                if (!statue || !statue.CanMatch(position)) continue;
                if (match) return null;
                match = statue;
            }
            return match;
        }

        // Snapshot the pre-death pose without hiding the real model. A vanilla
        // death callback may be ignored, cancelled or delivered twice.
        private static void Freeze(Component subject, PlayerControllerB suit = null, Vector3? contact = null)
        {
            var round = StartOfRound.Instance;
            if (!subject || !round || !round.isActiveAndEnabled) return;
            var mark = hits.GetOrCreateValue(subject);
            if (mark.Frozen) return;
            bool visual = CookiesScrapsBase.Statues.Value;
            float volume = CookiesScrapsBase.Impact.Value;
            var enemy = subject as EnemyAI;
            bool canPose = enemy && enemy.enemyType && enemy.enemyType.enemyPrefab && !round.isChallengeFile;
            bool reward = enemy && enemy.IsServer && enemy.IsSpawned && enemy.enemyType &&
                enemy.NetworkObject && !enemy.NetworkObject.IsPlayerObject && CookiesScrapsBase.SellStatues.Value &&
                CookiesScrapsBase.NormalHost;
            if (!visual && !reward && volume <= 0) return;
            mark.Frozen = true;
            GoldStatue statue = null;
            byte[] data = null;
            var origin = subject.transform.position;
            var point = contact ?? mark.Swing;
            try
            {
                if (visual || (reward && canPose))
                {
                    var pose = canPose && (reward || !enemy.IsServer) ? new TrophyPose(enemy) : null;
                    statue = new GameObject("Midas " + subject.name).AddComponent<GoldStatue>();
                    statue.gameObject.SetActive(false);
                    bool cast = statue.Cast(subject, visual ? Gold() : null, suit, pose, visual);
                    data = pose?.Finish();
                    if (!visual || !cast)
                    {
                        Object.Destroy(statue.gameObject);
                        statue = null;
                    }
                }
            }
            catch (Exception e)
            {
                // The renderer or rig may be missing. Death confirmation still owns the reward.
                if (statue) Object.Destroy(statue.gameObject);
                statue = null;
                Warn(e);
            }
            try
            {
                round.StartCoroutine(Confirm(round, enemy, mark, statue, data, origin, point, visual, reward, volume));
            }
            catch (Exception e)
            {
                if (statue) Object.Destroy(statue.gameObject);
                mark.Frozen = false;
                Warn(e);
            }
        }

        private static readonly HashSet<GoldStatue> Waiting = new HashSet<GoldStatue>();
        private static int sessionId;
        private static System.Collections.IEnumerator Confirm(StartOfRound round, EnemyAI enemy, Mark mark,
            GoldStatue statue, byte[] data, Vector3 origin, Vector3? contact, bool visual, bool reward, float volume)
        {
            int session = sessionId;
            bool crew = ReferenceEquals(enemy, null);
            if (statue) Waiting.Add(statue);
            yield return null;
            if (!ReferenceEquals(statue, null)) Waiting.Remove(statue);
            if (session != sessionId || !round || round != StartOfRound.Instance ||
                (!crew && !mark.Removed && (!enemy || !enemy.isEnemyDead)))
            {
                if (statue) Object.Destroy(statue.gameObject);
                mark.Frozen = mark.Finishing = false;
                mark.Until = 0;
                yield break;
            }
            if (reward && !crew)
            {
                try { TrophyService.Schedule(statue, data, contact ?? (origin + Vector3.up * 1.15f)); }
                catch (Exception e) { Warn(e); }
            }
            if (volume > 0) PlayImpact(origin, volume);
            if (!statue) yield break;
            try
            {
                if (visual) statue.Reveal();
                if (!reward && data != null) statue.ExpectPickup(enemy, data, contact);
                Statues.Enqueue(statue);
                if (Statues.Count > 32) Retire();
            }
            catch (Exception e) { Object.Destroy(statue.gameObject); Warn(e); }
        }

        private static void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            ClientRuntime.WarnOnce("Midas effect unavailable.", e);
        }

        private static readonly AudioSource[] impactSources = new AudioSource[4];
        private static int nextImpact;

        private static void PlayImpact(Vector3 position, float volume)
        {
            try
            {
                if (!clang) clang = LoadImpact();
                if (!clang) return;
                int at = nextImpact++ & 3;
                var source = impactSources[at];
                if (!source)
                {
                    source = impactSources[at] = new GameObject("Cookies impact").AddComponent<AudioSource>();
                    source.playOnAwake = false;
                    source.spatialBlend = 1f;
                }
                source.transform.position = position;
                source.clip = clang;
                source.volume = volume;
                source.Play();
            }
            catch (Exception e)
            {
                // A missing audio device must not interrupt the statue or its drop.
                Warn(e);
            }
        }

        private static AudioClip LoadImpact()
        {
            // Midas.pcm contains the mono signed 16-bit data chunk only.
            const int sampleRate = 44100;
            using (var stream = typeof(Midas).Assembly.GetManifestResourceStream("Midas.pcm"))
            {
                if (stream == null || stream.Length == 0 || stream.Length % 2 != 0) return null;
                using (var reader = new BinaryReader(stream))
                {
                    var bytes = reader.ReadBytes(checked((int)stream.Length));
                    if (bytes.Length != stream.Length) throw new EndOfStreamException();
                    var samples = new float[bytes.Length / 2];
                    for (int i = 0; i < samples.Length; i++)
                        samples[i] = unchecked((short)(bytes[2*i] | (bytes[2*i + 1] << 8))) / 32768f;
                    var clip = AudioClip.Create("Midas impact", samples.Length, 1, sampleRate, false);
                    if (clip.SetData(samples, 0)) return clip;
                    Object.Destroy(clip);
                    throw new InvalidDataException("Could not initialize the Midas clip.");
                }
            }
        }

        private static void Retire()
        {
            var s = Statues.Dequeue();
            if (s) Object.Destroy(s.gameObject);
        }

        internal static void Clear()
        {
            sessionId++;
            foreach (var staged in Waiting) if (staged) Object.Destroy(staged.gameObject);
            Waiting.Clear();
            for (int i = 0; i < impactSources.Length; ++i)
            {
                if (impactSources[i]) Object.Destroy(impactSources[i].gameObject);
                impactSources[i] = null;
            }
            warned = false;
            pending.Clear();
            shots.Clear();
            TrophyService.CancelPending();
            localGun = null;
            localFrame = -1;
            while (Statues.Count != 0) Retire();
            hits = new ConditionalWeakTable<Component, Mark>();
        }

        private static void Disconnect() => Clear();

        internal static void Uninstall()
        {
            Disconnect();
            if (polished && polished != gold) Object.Destroy(polished);
            if (gold) Object.Destroy(gold);
            if (shine) Object.Destroy(shine);
            if (foil) Object.Destroy(foil);
            if (clang) Object.Destroy(clang);
        }
    }
}
