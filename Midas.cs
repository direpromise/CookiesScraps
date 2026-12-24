using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using CookiesShared;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace CookiesScraps
{
    // The host announces a victim ID before the normal death/despawn travels.
    // Every renderer, mesh, sound source and rigid body is local to this client.
    internal static class Midas
    {
        private const string Message = "ChocolateCookies.CookiesScraps.Midas.v1";
        private static CustomMessagingManager listener;
        private static Material gold;

        private static Texture2D foil;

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
                float a = v + .27f * (u - .5f);
                float shine = Mathf.Exp(-360 * (a-.69f)*(a-.69f)) +
                    .62f * Mathf.Exp(-700 * (a-.28f)*(a-.28f)) +
                    .92f * Mathf.Exp(-630 * (u-.14f)*(u-.14f));
                float t = Mathf.Clamp01(.27f + .43f*v - .17f*Mathf.Sin(19f*a) + .44f*shine);
                var c = Color.Lerp(new Color(.25f,.062f,.004f), new Color(1.09f,.74f,.102f), t);
                pixels[y*n+x] = Color.Lerp(c, new Color(1f,.979f,.686f), shine);
            }
            ramp.name = "Cast gold reflections";
            ramp.wrapMode = TextureWrapMode.Clamp;
            ramp.SetPixels32(pixels);
            ramp.Apply(true, true);
            return ramp;
        }

        private static AudioClip clang;
        private static readonly Queue<GoldStatue> Statues = new Queue<GoldStatue>();
        private sealed class Mark { internal float Until; internal bool Frozen; internal Vector3? Swing; }
        private static ConditionalWeakTable<Component, Mark> hits = new ConditionalWeakTable<Component, Mark>();

        [HarmonyPostfix, HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartClient))]
        private static void Listen(NetworkManager __instance, bool __result)
        {
            if (!__result || __instance.IsServer) return;
            listener?.UnregisterNamedMessageHandler(Message);
            listener = __instance.CustomMessagingManager;
            listener?.RegisterNamedMessageHandler(Message, Receive);
        }

        private static void Receive(ulong sender, FastBufferReader data)
        {
            var net = NetworkManager.Singleton;
            if (!net || net.IsServer || sender != NetworkManager.ServerClientId ||
                data.Length - data.Position != sizeof(ulong)) return;
            data.ReadValueSafe(out ulong id);
            if (net.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj &&
                obj.TryGetComponent<EnemyAI>(out var enemy)) Freeze(enemy);
        }

        internal static void Announce(EnemyAI enemy, Vector3? contact = null)
        {
            try
            {
                var net = NetworkManager.Singleton;
                if (net && net.IsServer && net.CustomMessagingManager != null && net.ConnectedClientsIds.Count > 1)
                {
                    using (var writer = new FastBufferWriter(sizeof(ulong), Allocator.Temp))
                    {
                        writer.WriteValueSafe(enemy.NetworkObjectId);
                        foreach (ulong peer in net.ConnectedClientsIds)
                            if (peer != NetworkManager.ServerClientId)
                                net.CustomMessagingManager.SendNamedMessage(Message, peer, writer, NetworkDelivery.ReliableSequenced);
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("[CookiesScraps] Statue delivery failed. " + e.Message); }
            Freeze(enemy, null, contact);
        }

        private static void MarkHit(Component victim, int source, bool melee)
        {
            if (!victim) return;
            var round = StartOfRound.Instance;
            var players = round ? round.allPlayerScripts : null;
            var p = players != null && (uint)source < (uint)players.Length ? players[source] : null;
            if (!melee || !p || !(p.currentlyHeldObjectServer is Shovel sign) ||
                !sign.isHeld || sign.isPocketed || sign.playerHeldBy != p || !GoldenSigns.IsGold(sign))
            {
                if (hits.TryGetValue(victim, out var old)) old.Until = 0;
                return;
            }
            var mark = hits.GetOrCreateValue(victim);
            mark.Until = Time.realtimeSinceStartup + .8f;
            mark.Swing = SwingPoint(p);
        }

        // Some remote deaths arrive before the contact sweep. Use the
        // server's view of the shovel arc, not a client-provided coordinate.
        internal static Vector3 SwingPoint(PlayerControllerB p)
        {
            if (!p.gameplayCamera) return p.transform.position + Vector3.up;
            var eye = p.gameplayCamera.transform;
            var origin = eye.position - eye.right * .35f;
            var point = origin + eye.forward * 1.2f;
            return Physics.Linecast(origin, point, StartOfRound.Instance.collidersAndRoomMaskAndDefault,
                QueryTriggerInteraction.Ignore) ? origin : point;
        }

        // Also handle normal lethal hits with the host bonus off or on a vanilla host.
        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyOnLocalClient))]
        private static void LocalHit(EnemyAI __instance, PlayerControllerB __2, int __4)
            => MarkHit(__instance, __2 ? (int)__2.playerClientId : -1, __4 == 1);

        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.HitEnemyClientRpc))]
        private static void RemoteHit(EnemyAI __instance, int __1, int __3)
            => MarkHit(__instance, __1, __3 == 1);

        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemyClientRpc))]
        private static void NormalKill(EnemyAI __instance)
        {
            if (__instance && !__instance.isEnemyDead && Recent(__instance)) Freeze(__instance);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(EnemyAI), nameof(EnemyAI.KillEnemy))]
        private static void ImmediateKill(EnemyAI __instance)
        {
            if (__instance && __instance.enemyType && __instance.enemyType.canDie &&
                !__instance.isEnemyDead && Recent(__instance)) Freeze(__instance);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(PlayerControllerB), "DamagePlayerFromOtherClientClientRpc")]
        private static void PlayerHit(PlayerControllerB __instance, int __2)
            => MarkHit(__instance, __2, true);

        // The ragdoll starts in its bind pose. Sample the live suit before
        // its next animation update and only hide the newly spawned corpse.
        [HarmonyPostfix, HarmonyPatch(typeof(PlayerControllerB), "SpawnDeadBody")]
        private static void PlayerDeath(int __2, PlayerControllerB __3)
        {
            if (__2 == 1 && __3 && __3.deadBody && Recent(__3))
                Freeze(__3.deadBody, __3);
        }

        private static bool Recent(Component c) =>
            hits.TryGetValue(c, out var mark) && mark.Until > Time.realtimeSinceStartup;

        internal static Material Gold()
        {
            if (!gold)
            {
                var shader = Shader.Find("HDRP/Unlit");
                if (!shader) throw new InvalidOperationException("Missing gold shader");
                gold = new Material(shader) { name = "Cookies cast gold" };
                foil = Reflection();
                gold.SetTexture("_UnlitColorMap", foil);
                gold.SetColor("_UnlitColor", new Color(1.6f, 1.42f, 1f));
                gold.enableInstancing = true;
            }
            return gold;
        }

        internal static void Condense(ulong victim)
        {
            foreach (var statue in Statues)
                if (statue && statue.Victim == victim) statue.Condense();
        }

        private static void Freeze(Component subject, PlayerControllerB suit = null, Vector3? contact = null)
        {
            if (!subject) return;
            try
            {
                var mark = hits.GetOrCreateValue(subject);
                if (mark.Frozen) return;
                mark.Frozen = true;
                bool visual = CookiesScrapsBase.Statues.Value;
                float volume = CookiesScrapsBase.Impact.Value;
                var enemy = subject as EnemyAI;
                bool reward = enemy && enemy.IsServer && enemy.enemyType && enemy.enemyType.enemyPrefab &&
                    CookiesScrapsBase.SellStatues.Value && !StartOfRound.Instance.isChallengeFile;
                if (volume > 0) PlayImpact(subject.transform.position, volume);
                if (!visual && !reward) return;
                var pose = reward ? new TrophyPose(enemy) : null;
                var statue = new GameObject("Midas " + subject.name).AddComponent<GoldStatue>();
                try
                {
                    if (!statue.Cast(subject, Gold(), suit, pose, visual)) { Object.Destroy(statue.gameObject); return; }
                    if (!visual) statue.gameObject.SetActive(false);
                    if (pose != null)
                        TrophyService.Schedule(enemy, statue, pose.Finish(), contact ?? mark.Swing);
                }
                catch { Object.Destroy(statue.gameObject); throw; }
                Statues.Enqueue(statue);
                if (Statues.Count > 32) Retire();
            }
            catch (Exception e) { Debug.LogWarning("[CookiesScraps] Statue effect failed. " + e); }
        }

        // Both signs call this after the per-victim guard. The only network
        // payload is the existing victim ID. Volume and playback stay local.
        private static void PlayImpact(Vector3 position, float volume)
        {
            try
            {
                if (!clang) clang = LoadImpact();
                if (clang) AudioSource.PlayClipAtPoint(clang, position, volume);
            }
            catch (Exception e)
            {
                // A missing audio device must not interrupt the statue or its drop.
                Debug.LogWarning("[CookiesScraps] Midas audio unavailable. " + e.Message);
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

        [HarmonyPrefix, HarmonyPatch(typeof(StartOfRound), "ReviveDeadPlayers")]
        private static void Clear()
        {
            while (Statues.Count != 0) Retire();
            hits = new ConditionalWeakTable<Component, Mark>();
        }

        [HarmonyPrefix, HarmonyPatch(typeof(GameNetworkManager), "StartDisconnect")]
        private static void Disconnect() => Clear();

        internal static void Uninstall()
        {
            listener?.UnregisterNamedMessageHandler(Message);
            listener = null;
            Clear();
            if (gold) Object.Destroy(gold);
            if (foil) Object.Destroy(foil);
            if (clang) Object.Destroy(clang);
        }
    }

    internal sealed class GoldStatue : MonoBehaviour
    {
        private readonly List<Mesh> baked = new List<Mesh>();
        private readonly List<Renderer> hidden = new List<Renderer>();
        private Bounds shape;
        private int count;

        internal Bounds Shape => shape;
        internal ulong? Victim { get; private set; }

        internal Mesh Bake(SkinnedMeshRenderer skin)
        {
            var mesh = new Mesh { name = "Midas pose" };
            baked.Add(mesh);
            skin.BakeMesh(mesh, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        internal void Condense()
        {
            // Keep the hidden corpse hidden until the normal round cleanup.
            Victim = null;
            gameObject.SetActive(false);
            foreach (var m in baked) if (m) Destroy(m);
            baked.Clear();
        }

        internal bool Cast(Component victim, Material gold, PlayerControllerB suit, TrophyPose pose, bool visual)
        {
            if (victim is EnemyAI target) Victim = target.NetworkObjectId;
            bool useSuit = suit && suit.thisPlayerModel && suit.thisPlayerModel.transform.parent;
            var sourceRoot = useSuit ? suit.thisPlayerModel.transform.parent : victim.transform;
            transform.position = useSuit ? suit.transform.position : victim.transform.position;
            if (useSuit)
                foreach (var r in victim.GetComponentsInChildren<Renderer>(true))
                    if (r && !r.forceRenderingOff && (r is SkinnedMeshRenderer || r is MeshRenderer)) hidden.Add(r);
            var lower = new HashSet<Renderer>();
            foreach (var group in sourceRoot.GetComponentsInChildren<LODGroup>(true))
            {
                var levels = group.GetLODs();
                for (int i = 1; i < levels.Length; i++)
                    foreach (var r in levels[i].renderers) if (r) lower.Add(r);
                if (levels.Length > 0)
                    foreach (var r in levels[0].renderers) if (r) lower.Remove(r);
            }
            foreach (var r in sourceRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (useSuit && (r == suit.thisPlayerModelArms || r == suit.thisPlayerModelLOD1 ||
                    r == suit.thisPlayerModelLOD2 || r.name.StartsWith("Quad_FixFogRendering", StringComparison.Ordinal) ||
                    (suit.gameplayCamera && r.transform.IsChildOf(suit.gameplayCamera.transform)))) continue;
                // Exclude scanner boxes and map indicators, even on hidden enemies.
                if (!r || r.gameObject.layer == 22 || r.gameObject.layer == 14 ||
                    r.name.StartsWith("ScanNode", StringComparison.Ordinal)) continue;
                var prop = r.GetComponentInParent<GrabbableObject>();
                if (prop && !(victim is CaveDwellerAI) && (useSuit || !(victim is DeadBodyInfo))) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!useSuit && !r.forceRenderingOff) hidden.Add(r);
                // The owner hides first-person clothing decals and moves camera
                // helpers out of the ship on death. Neither changes the suit.
                bool decal = useSuit && (r.name == "LevelSticker" || r.name == "BetaBadge");
                if (lower.Contains(r) || !r.gameObject.activeInHierarchy ||
                    (!decal && !(r is SkinnedMeshRenderer) && !(victim is DressGirlAI) &&
                        (!r.enabled || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly))) continue;
                Mesh mesh;
                if (r is SkinnedMeshRenderer skin)
                {
                    if (!skin.sharedMesh) continue;
                    mesh = Bake(skin);
                }
                else
                {
                    if (!r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                    mesh = filter.sharedMesh;
                }
                if (mesh.vertexCount == 0 || mesh.subMeshCount == 0) continue;
                pose?.Record(r);
                AddPart(mesh, r.transform, gold, r is SkinnedMeshRenderer);
            }
            if (count == 0 && (victim is RedLocustBees || victim is ButlerBeesEnemyAI || victim is DocileLocustBeesAI))
                CastSwarm(((EnemyAI)victim).NetworkObjectId, victim is DocileLocustBeesAI, gold);
            if (count == 0) return false;
            if (!visual) { hidden.Clear(); return true; }
            foreach (var r in hidden) if (r) r.forceRenderingOff = true;
            var size = shape.size;
            // Only this root simulates physics. The captured pose has no bones,
            // scripts, damage colliders, network components or pickup behaviour.
            int layer = LayerMask.NameToLayer("Ragdoll");
            if (layer < 0) layer = 2;
            gameObject.layer = layer;
            var center = transform.InverseTransformPoint(shape.center);
            Collider hull;
            if (size.y > 1.25f * Mathf.Max(size.x, size.z))
            {
                // A broad flat box can balance on its base. Give upright figures
                // a rounded foot so a small impulse tips them like a rigid statue.
                var upright = gameObject.AddComponent<CapsuleCollider>();
                upright.center = center;
                upright.radius = Mathf.Max(.045f, .45f * Mathf.Min(size.x, size.z));
                upright.height = Mathf.Max(upright.radius * 2, size.y * .98f);
                hull = upright;
            }
            else
            {
                var box = gameObject.AddComponent<BoxCollider>();
                box.center = center;
                box.size = Vector3.Max(Vector3.one * .08f, size * .94f);
                hull = box;
            }
            int world = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            hull.excludeLayers = ~world;
            var body = gameObject.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(size.magnitude * 18, 12, 140);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.angularVelocity = new Vector3(2.5f, .15f, -1.3f);
            body.velocity = new Vector3(-.24f, .24f, .46f);
            return true;
        }


        // The three swarms are GPU effects. They have no CPU body mesh to bake.
        // Use one seeded mesh for the entire school of tiny gold insects.
        internal void CastSwarm(ulong id, bool docile, Material gold)
        {
            var rng = new System.Random(unchecked((int)id));
            var vertices = new List<Vector3>(900);
            var indices = new List<int>(2700);
            var scale = docile ? .6f : .82f;
            for (int i = 0; i < 86; i++)
            {
                var v = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1);
                var at = v.normalized * (.05f + scale * (float)Math.Pow(rng.NextDouble(), .48));
                var r = Quaternion.Euler((float)rng.NextDouble() * 80 - 40, (float)rng.NextDouble() * 360, 0);
                float size = .023f + (float)rng.NextDouble() * .019f;
                int j = vertices.Count;
                foreach (var pt in Insect) vertices.Add(at + r * (pt * size));
                foreach (int index in Faces) indices.Add(j + index);
            }
            var mesh = new Mesh { name = "Gilded swarm" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateNormals();
            baked.Add(mesh);
            AddPart(mesh, transform, gold, true);
        }

        private static readonly Vector3[] Insect = {
            Vector3.forward * 1.5f, Vector3.back * 1.5f, Vector3.up * .65f,
            Vector3.right * .7f, Vector3.down * .65f, Vector3.left * .7f,
            new Vector3(1.9f, 1, -.6f), new Vector3(-1.9f, 1, -.6f)
        };
        private static readonly int[] Faces = {
            0,3,2, 0,4,3, 0,5,4, 0,2,5, 1,2,3, 1,3,4, 1,4,5, 1,5,2,
            0,6,3, 0,5,7
        };

        internal void AddPart(Mesh mesh, Transform source, Material gold, bool posed)
        {
            var part = new GameObject(source.name);
            part.transform.SetParent(transform, false);
            part.transform.SetPositionAndRotation(source.position, source.rotation);
            // BakeMesh(false) already includes the skeleton's scale.
            part.transform.localScale = posed ? Vector3.one : source.lossyScale;
            if (posed)
            {
                var normals = mesh.normals;
                var uv = new Vector2[normals.Length];
                var rotation = part.transform.rotation;
                for (int i = 0; i < normals.Length; ++i)
                {
                    var n = rotation * normals[i].normalized;
                    uv[i] = new Vector2(.5f + .5f * n.x, .5f + .5f * n.y);
                }
                mesh.uv = uv;
            }
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            if (mesh.subMeshCount == 1) renderer.sharedMaterial = gold;
            else
            {
                var materials = new Material[mesh.subMeshCount];
                for (int i = 0; i < materials.Length; ++i) materials[i] = gold;
                renderer.sharedMaterials = materials;
            }
            if (count++ == 0) shape = renderer.bounds;
            else shape.Encapsulate(renderer.bounds);
        }

        private void OnDestroy()
        {
            foreach (var r in hidden) if (r) r.forceRenderingOff = false;
            foreach (var m in baked) if (m) Destroy(m);
        }
    }
}
