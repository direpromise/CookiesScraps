using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CookiesScraps
{
    // Store transforms and prefab mesh indices, never game meshes or live AI.
    // A joining player can bake the same pose without spawning an enemy.
    internal sealed class TrophyPose
    {
        internal const int Limit = 24000;
        private const int PartLimit = 48;
        private const int BoneLimit = 512;
        private static readonly Dictionary<uint, EnemyType> Types = new Dictionary<uint, EnemyType>();
        private static readonly Dictionary<EnemyType, Renderer[]> Templates = new Dictionary<EnemyType, Renderer[]>();
        private static readonly List<Transform> Rig = new List<Transform>();
        private static GameObject holder;
        private static SkinnedMeshRenderer scratchSkin;
        private static bool indexed;

        private static Renderer[] Template(EnemyType type)
        {
            if (!Templates.TryGetValue(type, out var parts))
                Templates[type] = parts = type.enemyPrefab.GetComponentsInChildren<Renderer>(true);
            return parts;
        }
        private readonly MemoryStream stream = new MemoryStream();
        private readonly BinaryWriter writer;
        private readonly Renderer[] template;
        private readonly Vector3 origin;
        private int count, bones;
        private readonly bool swarm;
        internal readonly ulong Victim;

        private static uint Key(string name) => (uint)CookiesShared.VariantRoll.Hash(name);

        internal TrophyPose(EnemyAI enemy)
        {
            Victim = enemy.NetworkObjectId;
            origin = enemy.transform.position;
            var type = enemy.enemyType;
            template = Template(type);
            swarm = enemy is RedLocustBees || enemy is ButlerBeesEnemyAI || enemy is DocileLocustBeesAI;
            writer = new BinaryWriter(stream);
            writer.Write(Key(type.name));
            writer.Write(Victim);
            writer.Write((byte)0);
        }

        private static Mesh Shared(Renderer r)
        {
            if (!r) return null;
            if (r is SkinnedMeshRenderer s) return s.sharedMesh;
            return r && r.TryGetComponent<MeshFilter>(out var f) ? f.sharedMesh : null;
        }

        internal void Record(Renderer part)
        {
            if (!part || count >= PartLimit || swarm) return;
            var mesh = Shared(part);
            if (!mesh) return;
            int index = -1;
            for (int i = 0; i < template.Length; i++)
            {
                var r = template[i];
                if (r && r.name == part.name && Shared(r) == mesh && (r is SkinnedMeshRenderer) == (part is SkinnedMeshRenderer))
                {
                    index = i;
                    break;
                }
            }
            if (index < 0 || index >= ushort.MaxValue) return;
            var joints = part is SkinnedMeshRenderer skin ? skin.bones : Array.Empty<Transform>();
            if (bones + joints.Length > BoneLimit) return;
            bones += joints.Length;
            writer.Write((ushort)index);
            writer.Write(Key(mesh.name));
            Write(part.transform);
            writer.Write((ushort)joints.Length);
            foreach (var joint in joints) Write(joint ? joint : part.transform);
            count++;
        }

        private void Write(Transform t)
        {
            Vector3 p = t.position - origin, s = t.lossyScale;
            Quaternion q = t.rotation;
            writer.Write(p.x); writer.Write(p.y); writer.Write(p.z);
            writer.Write(q.x); writer.Write(q.y); writer.Write(q.z); writer.Write(q.w);
            writer.Write(s.x); writer.Write(s.y); writer.Write(s.z);
        }

        internal byte[] Finish()
        {
            if ((count == 0 && !swarm) || stream.Length > Limit) return null;
            var data = stream.ToArray();
            data[12] = (byte)count;
            return data;
        }

        // Check the wire layout before creating objects or baking meshes.
        // Build also validates the prefab, bone counts and each transform.
        internal static bool ValidLayout(byte[] data)
        {
            const int header = 13, transform = 10 * sizeof(float);
            const int part = sizeof(ushort) + sizeof(uint) + transform + sizeof(ushort);
            if (data == null || data.Length < header || data.Length > Limit || data[12] > PartLimit) return false;
            int at = header, total = 0;
            for (int i = 0; i < data[12]; i++)
            {
                if (at + part > data.Length) return false;
                at += part;
                int count = BitConverter.ToUInt16(data, at - sizeof(ushort));
                total += count;
                if (total > BoneLimit) return false;
                at += count * transform;
            }
            return at == data.Length;
        }

        private static void Read(Transform t, BinaryReader input)
        {
            var p = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            var q = new Quaternion(input.ReadSingle(), input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            var s = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
            if (!(p.sqrMagnitude < 1000000 && s.sqrMagnitude < 1000000 &&
                Mathf.Abs(Quaternion.Dot(q, q) - 1) < .01f)) throw new InvalidDataException("Invalid trophy transform");
            t.SetPositionAndRotation(p, q);
            t.localScale = s;
        }

        private static EnemyType Find(uint key)
        {
            if (Types.TryGetValue(key, out var t) && t) return t;
            if (indexed) return null;
            indexed = true;
            foreach (var type in Resources.FindObjectsOfTypeAll<EnemyType>())
                if (type && type.enemyPrefab) Types[Key(type.name)] = type;
            Types.TryGetValue(key, out t);
            return t;
        }

        internal static void Clear()
        {
            if (holder) Object.Destroy(holder);
            holder = null;
            scratchSkin = null;
            Rig.Clear();
            Types.Clear();
            Templates.Clear();
            indexed = false;
        }

        internal static string Build(byte[] data, GoldStatue result)
        {
            using (var input = new BinaryReader(new MemoryStream(data, false)))
            {
                var type = Find(input.ReadUInt32());
                if (!type || !type.enemyPrefab) throw new InvalidDataException("Unrecognized trophy");
                var victim = input.ReadUInt64();
                int n = input.ReadByte();
                if (n > PartLimit) throw new InvalidDataException("Too many parts");
                var source = type.enemyPrefab.GetComponent<EnemyAI>();
                if (n == 0 && (source is RedLocustBees || source is ButlerBeesEnemyAI || source is DocileLocustBeesAI))
                    result.CastSwarm(victim, source is DocileLocustBeesAI, Midas.Gold());
                else
                {
                    var parts = Template(type);
                    int totalBones = 0;
                    if (!holder || !scratchSkin)
                    {
                        if (holder) Object.Destroy(holder);
                        Rig.Clear();
                        holder = new GameObject("Midas baking rig");
                        holder.SetActive(false);
                        scratchSkin = new GameObject("Surface").AddComponent<SkinnedMeshRenderer>();
                        scratchSkin.transform.SetParent(holder.transform, false);
                    }
                    var skin = scratchSkin;
                    var scratch = skin.gameObject;
                    var rig = Rig;
                    try
                    {
                        for (int i = 0; i < n; ++i)
                        {
                            int part = input.ReadUInt16();
                            uint expected = input.ReadUInt32();
                            if (part >= parts.Length) throw new InvalidDataException("Trophy model mismatch");
                            var mesh = Shared(parts[part]);
                            if (!mesh || Key(mesh.name) != expected) throw new InvalidDataException("Trophy mesh changed");
                            Read(scratch.transform, input);
                            int size = input.ReadUInt16();
                            totalBones += size;
                            if (totalBones > BoneLimit) throw new InvalidDataException("Too many bones");
                            bool posed = parts[part] is SkinnedMeshRenderer;
                            if (posed)
                            {
                                if (size != mesh.bindposeCount) throw new InvalidDataException("Trophy skeleton mismatch");
                                var joints = new Transform[size];
                                for (int j = 0; j < size; j++)
                                {
                                    if (j == rig.Count)
                                    {
                                        var bone = new GameObject().transform;
                                        bone.SetParent(holder.transform, false);
                                        rig.Add(bone);
                                    }
                                    joints[j] = rig[j];
                                    Read(joints[j], input);
                                }
                                skin.sharedMesh = mesh;
                                skin.bones = joints;
                                mesh = result.Bake(skin);
                                skin.sharedMesh = null;
                            }
                            else if (size != 0) throw new InvalidDataException("Unexpected skeleton");
                            result.AddPart(mesh, scratch.transform, Midas.Gold(), posed);
                        }
                    }
                    finally
                    {
                        skin.sharedMesh = null;
                        skin.bones = Array.Empty<Transform>();
                    }
                }
                if (input.BaseStream.Position != data.Length) throw new InvalidDataException("Invalid trophy size");
                return type.enemyName;
            }
        }
    }
}
