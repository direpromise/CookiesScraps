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
        private sealed class Mark { internal float Until; internal bool Frozen, Finishing; internal int Frame = -1, Source; internal Vector3? Swing; }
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
        private static void LocalHit(EnemyAI __instance, PlayerControllerB __2, int __4)
            => MarkHit(__instance, __2 ? (int)__2.playerClientId : -1, __4 == 1);

        private static void RemoteHit(EnemyAI __instance, int __1, int __3)
            => MarkHit(__instance, __1, __3 == 1);

        private static void NormalKill(EnemyAI __instance)
        {
            if (__instance && !__instance.isEnemyDead && Recent(__instance)) Freeze(__instance);
        }

        private static void ImmediateKill(EnemyAI __instance)
        {
            if (__instance && __instance.enemyType && __instance.enemyType.canDie &&
                !__instance.isEnemyDead && Recent(__instance)) Freeze(__instance);
        }

        private static void PlayerHit(PlayerControllerB __instance, int __2)
            => MarkHit(__instance, __2, true);

        // The ragdoll starts in its bind pose. Sample the live suit before
        // its next animation update and only hide the newly spawned corpse.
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

        private static void Freeze(Component subject, PlayerControllerB suit = null, Vector3? contact = null)
        {
            if (!subject || !StartOfRound.Instance) return;
            try
            {
                var mark = hits.GetOrCreateValue(subject);
                if (mark.Frozen) return;
                mark.Frozen = true;
                bool visual = CookiesScrapsBase.Statues.Value;
                float volume = CookiesScrapsBase.Impact.Value;
                var enemy = subject as EnemyAI;
                bool reward = enemy && enemy.IsServer && enemy.enemyType && enemy.enemyType.enemyPrefab &&
                    CookiesScrapsBase.SellStatues.Value && CookiesScrapsBase.NormalHost;
                if (volume > 0) PlayImpact(subject.transform.position, volume);
                if (!visual && !reward) return;
                bool guestPose = visual && enemy && !enemy.IsServer && enemy.enemyType && enemy.enemyType.enemyPrefab &&
                    !StartOfRound.Instance.isChallengeFile;
                var pose = reward || guestPose ? new TrophyPose(enemy) : null;
                var statue = new GameObject("Midas " + subject.name).AddComponent<GoldStatue>();
                try
                {
                    if (!statue.Cast(subject, Gold(), suit, pose, visual)) { Object.Destroy(statue.gameObject); return; }
                    if (!visual) statue.gameObject.SetActive(false);
                    if (pose != null)
                    {
                        var data = pose.Finish();
                        if (reward) TrophyService.Schedule(enemy, statue, data, contact ?? mark.Swing);
                        else statue.ExpectPickup(enemy, data, mark.Swing);
                    }
                }
                catch { Object.Destroy(statue.gameObject); throw; }
                Statues.Enqueue(statue);
                if (Statues.Count > 32) Retire();
            }
            catch (Exception e) { Warn(e); }
        }

        private static void Warn(Exception e)
        {
            if (warned) return;
            warned = true;
            Debug.LogWarning("[CookiesScraps] Midas effect unavailable. " + e.Message);
        }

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
            warned = false;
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

    internal sealed class GoldStatue : MonoBehaviour
    {
        private readonly List<Mesh> baked = new List<Mesh>();
        private readonly List<Renderer> hidden = new List<Renderer>();
        private Bounds shape;
        private int count;
        internal Rigidbody Body { get; private set; }
        private Collider hull;
        private float contactTime = -1f;

        // Only the world hull collides. No Collision parameter or contact array.
        private void OnCollisionEnter()
        {
            if (contactTime < 0) contactTime = Time.time;
        }

        internal bool Landed => Body && (Body.IsSleeping() ||
            (contactTime >= 0 && Time.time - contactTime >= .28f &&
                ((Body.velocity.sqrMagnitude < .09f && Body.angularVelocity.sqrMagnitude < .64f) ||
                 (Time.time - contactTime >= 1.65f && Mathf.Abs(Body.velocity.y) < .45f))));

        internal void StopFall()
        {
            if (hull) hull.enabled = false;
            if (Body && !Body.isKinematic)
            {
                Body.interpolation = RigidbodyInterpolation.None;
                Body.isKinematic = true;
            }
        }

        private float castTime;
        private Vector3 contactPoint;
        private EnemyAI subject;
        internal byte[] LocalPose { get; private set; }

        internal void ExpectPickup(EnemyAI enemy, byte[] data, Vector3? contact)
        {
            subject = enemy;
            LocalPose = data;
            castTime = Time.time;
            contactPoint = contact ?? transform.position;
        }

        internal bool CanMatch(Vector3 position)
        {
            if (LocalPose == null || !Body || Time.time - castTime > 7f ||
                (subject && subject.IsSpawned && !subject.isEnemyDead)) return false;
            var offset = position - contactPoint;
            if (Mathf.Abs(offset.y) > 4f) return false;
            offset.y = 0;
            var center = Body.worldCenterOfMass - position;
            center.y = 0;
            return offset.sqrMagnitude <= 2.25f || center.sqrMagnitude <= 1.44f;
        }

        internal byte[] TakePose()
        {
            var data = LocalPose;
            LocalPose = null;
            return data;
        }

        internal Bounds Shape => shape;
        internal Vector3 Pivot { get; private set; }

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
            gameObject.SetActive(false);
            foreach (var m in baked) if (m) Destroy(m);
            baked.Clear();
        }

        internal bool Cast(Component victim, Material gold, PlayerControllerB suit, TrophyPose pose, bool visual)
        {
            bool useSuit = suit && suit.thisPlayerModel && suit.thisPlayerModel.transform.parent;
            var sourceRoot = useSuit ? suit.thisPlayerModel.transform.parent : victim.transform;
            transform.position = useSuit ? suit.transform.position : victim.transform.position;
            if (useSuit)
                foreach (var r in victim.GetComponentsInChildren<Renderer>(true))
                    if (r && !r.forceRenderingOff && (r is SkinnedMeshRenderer || r is MeshRenderer)) hidden.Add(r);
            var lower = new HashSet<Renderer>();
            foreach (var group in sourceRoot.GetComponentsInChildren<LODGroup>(true))
            {
                if (!group) continue;
                var levels = group.GetLODs();
                for (int i = 1; i < levels.Length; i++)
                    foreach (var r in levels[i].renderers) if (r) lower.Add(r);
                if (levels.Length > 0)
                    foreach (var r in levels[0].renderers) if (r) lower.Remove(r);
            }
            foreach (var r in sourceRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!r) continue;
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
            var center = Pivot = transform.InverseTransformPoint(shape.center);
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
            var round = StartOfRound.Instance;
            if (!round) return false;
            int world = round.collidersAndRoomMaskAndDefault;
            hull.excludeLayers = ~world;
            var body = Body = gameObject.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(size.magnitude * 18, 12, 140);
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.angularVelocity = new Vector3(2.5f, .15f, -1.3f);
            body.velocity = new Vector3(-.24f, .24f, .46f);
            if (Midas.Shine && CookiesScrapsBase.Glitter.Value > 0)
                gameObject.AddComponent<CastHighlights>().Begin(center, size);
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
            // Only edit the private bake. Static accessories keep the plain
            // metal material if Unity has already discarded their mesh data.
            if (posed || mesh.isReadable)
            {
                var normals = mesh.normals;
                if (normals.Length == mesh.vertexCount)
                {
                    if (!posed)
                    {
                        mesh = Instantiate(mesh);
                        baked.Add(mesh);
                    }
                    var uv = new Vector2[normals.Length];
                    var rotation = part.transform.rotation;
                    var vertices = mesh.vertices;
                    var middle = mesh.bounds.center;
                    float slope = .12f / Mathf.Max(.01f, mesh.bounds.size.magnitude);
                    for (int i = 0; i < normals.Length; ++i)
                    {
                        var n = rotation * normals[i].normalized;
                        var p = rotation * ((vertices[i] - middle) * slope);
                        uv[i] = new Vector2(.5f + .43f * n.x + .09f * n.z + p.x,
                                            .5f + .41f * n.y - .12f * n.z + p.y);
                    }
                    mesh.uv = uv;
                    gold = Midas.Polished;
                }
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
