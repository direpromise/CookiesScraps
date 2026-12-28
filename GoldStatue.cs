using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;

namespace CookiesScraps
{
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
                if (visual && !useSuit && !r.forceRenderingOff) hidden.Add(r);
                // The owner hides first-person clothing decals and moves camera
                // helpers out of the ship on death. Neither changes the suit.
                bool decal = useSuit && (r.name == "LevelSticker" || r.name == "BetaBadge");
                if (lower.Contains(r) || !r.gameObject.activeInHierarchy ||
                    (!decal && !(r is SkinnedMeshRenderer) && !(victim is DressGirlAI) &&
                        (!r.enabled || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly))) continue;
                // With local statues disabled only serialize the rig for future saves.
                // Skip skin baking, materials, physics and all child renderers.
                if (!visual) { pose?.Record(r); continue; }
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
            if (!visual) return false;
            if (count == 0 && (victim is RedLocustBees || victim is ButlerBeesEnemyAI || victim is DocileLocustBeesAI))
                CastSwarm(((EnemyAI)victim).NetworkObjectId, victim is DocileLocustBeesAI, gold);
            if (count == 0) return false;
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

        private bool revealed;
        internal void Reveal()
        {
            revealed = true;
            foreach (var r in hidden) if (r) r.forceRenderingOff = true;
            gameObject.SetActive(true);
        }

        private void OnDestroy()
        {
            if (revealed) foreach (var r in hidden) if (r) r.forceRenderingOff = false;
            foreach (var m in baked) if (m) Destroy(m);
        }
    }
}
