using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

// The HELM reader moved out of HellMeshes: one readable mesh asset per model, named by its key.
public static class HellAuthor
{
    public static void Author(string sourceDir, string outDir)
    {
        using var reader = new BinaryReader(File.OpenRead(Path.Combine(sourceDir, "hell-meshes.bin")), Encoding.UTF8);
        if (reader.ReadUInt32() != 0x4D4C4548 || reader.ReadInt32() != 1) throw new InvalidDataException("HELM header/version");
        int count = reader.ReadInt32();
        for (int model = 0; model < count; model++)
        {
            string name = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));
            int verticesCount = reader.ReadInt32(), submeshes = reader.ReadInt32();
            var vertices = new Vector3[verticesCount];
            var normals = new Vector3[verticesCount];
            for (int i = 0; i < verticesCount; i++) { vertices[i] = Vector(reader); normals[i] = Vector(reader); }
            var mesh = new Mesh { name = "Hell: " + name, indexFormat = verticesCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.subMeshCount = submeshes;
            for (int s = 0; s < submeshes; s++)
            {
                var indices = new int[reader.ReadInt32()];
                for (int i = 0; i < indices.Length; i++) indices[i] = reader.ReadInt32();
                mesh.SetTriangles(indices, s, false);
            }
            mesh.RecalculateBounds();
            BundleKit.SaveMesh(mesh, outDir + "/" + name + ".asset", true);
        }
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("Trailing HELM bytes");
    }

    private static Vector3 Vector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
}
