using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace HumanXR
{
    public enum AnatomyLayer { Skeleton, Muscles, Organs, Nervous, Skin }

    /// <summary>One named BodyParts3D structure (a bone, muscle, organ ...) inside a layer mesh.</summary>
    public class AnatomyPartInfo
    {
        public int Index;
        public AnatomyLayer Layer;
        public string Name, Id, ConceptId, System;
        /// <summary>Rig bone carrying most of the part's vertices.</summary>
        public int Bone;
        /// <summary>Bit per rig bone carrying at least 10% of the part (the joints it spans).</summary>
        public uint BoneMask;
        public Vector3 RestCenter;
        public int VertexStart, VertexCount;
        /// <summary>A few rest-pose surface points and their bones, used for pointer picking.</summary>
        public Vector3[] Samples;
        public byte[] SampleBones;
    }

    /// <summary>
    /// Reads one layer file written by Tools~/build_anatomy_rig.py ("HXA1": part table, then vertex streams
    /// already in Unity coordinates, skin weights and a 32-bit index buffer).
    /// </summary>
    public class AnatomyLayerData
    {
        public AnatomyLayer Layer;
        public AnatomyPartInfo[] Parts;
        public Mesh Mesh;
        public int BoneCount;

        public static AnatomyLayerData Load(byte[] bytes, AnatomyLayer layer)
        {
            if (bytes == null || bytes.Length < 20 || Encoding.ASCII.GetString(bytes, 0, 4) != "HXA1")
                throw new FormatException("Not a HumanXR anatomy layer (expected HXA1 header)");
            var r = new Reader(bytes, 4);

            int partCount = r.I32(), vertexCount = r.I32(), indexCount = r.I32(), boneCount = r.I32();
            var parts = new AnatomyPartInfo[partCount];
            for (int i = 0; i < partCount; i++)
            {
                var p = new AnatomyPartInfo { Index = i, Layer = layer };
                p.Name = r.Str(); p.Id = r.Str(); p.ConceptId = r.Str(); p.System = r.Str();
                p.Bone = r.I32(); p.BoneMask = (uint)r.I32(); p.RestCenter = r.V3();
                p.VertexStart = r.I32(); p.VertexCount = r.I32();
                int ns = r.U8();
                p.Samples = new Vector3[ns]; p.SampleBones = new byte[ns];
                for (int s = 0; s < ns; s++) { p.Samples[s] = r.V3(); p.SampleBones[s] = r.U8(); }
                parts[i] = p;
            }

            var positions = r.Array<Vector3>(vertexCount);
            var normals = r.Array<Vector3>(vertexCount);
            var colors = r.Array<Color32>(vertexCount);
            var partIndex = r.Array<float>(vertexCount);
            var boneIdx = r.Array<byte>(vertexCount * 4);
            var boneW = r.Array<float>(vertexCount * 4);
            var indices = r.Array<int>(indexCount);
            if (r.Offset != bytes.Length) throw new FormatException($"Anatomy layer size mismatch ({r.Offset} of {bytes.Length} bytes read)");

            var uv1 = new Vector2[vertexCount];
            var weights = new BoneWeight[vertexCount];
            for (int v = 0; v < vertexCount; v++)
            {
                uv1[v] = new Vector2(partIndex[v], 0);
                int b = v * 4;
                weights[v] = new BoneWeight
                {
                    boneIndex0 = boneIdx[b], weight0 = boneW[b],
                    boneIndex1 = boneIdx[b + 1], weight1 = boneW[b + 1],
                    boneIndex2 = boneIdx[b + 2], weight2 = boneW[b + 2],
                    boneIndex3 = boneIdx[b + 3], weight3 = boneW[b + 3],
                };
            }

            var mesh = new Mesh { name = "Anatomy_" + layer, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(1, uv1);
            mesh.boneWeights = weights;
            mesh.SetIndices(indices, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            return new AnatomyLayerData { Layer = layer, Parts = parts, Mesh = mesh, BoneCount = boneCount };
        }
    }

    /// <summary>Little-endian cursor over the layer file.</summary>
    class Reader
    {
        readonly byte[] _b;
        public int Offset;
        public Reader(byte[] b, int offset) { _b = b; Offset = offset; }
        public int I32() { int v = BitConverter.ToInt32(_b, Offset); Offset += 4; return v; }
        public float F() { float v = BitConverter.ToSingle(_b, Offset); Offset += 4; return v; }
        public byte U8() => _b[Offset++];
        public Vector3 V3() => new(F(), F(), F());
        public string Str()
        {
            int n = BitConverter.ToUInt16(_b, Offset); Offset += 2;
            string s = Encoding.UTF8.GetString(_b, Offset, n); Offset += n; return s;
        }
        public T[] Array<T>(int count) where T : struct
        {
            int size = Marshal.SizeOf<T>() * count;
            var arr = MemoryMarshal.Cast<byte, T>(new ReadOnlySpan<byte>(_b, Offset, size)).ToArray();
            Offset += size; return arr;
        }
    }

    [Serializable] public class AnatomyRigJson { public AnatomyRigBoneJson[] bones; }
    [Serializable] public class AnatomyRigBoneJson { public string name; public int parent; public float[] head; public float[] tail; }
}
