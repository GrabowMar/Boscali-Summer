using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace BoscaliSummer.Core.Util;

/// <summary>Reads the game's meshes back from the graphics card: most of them ship without a copy that code can read.</summary>
internal static class MeshReadback
{
    internal static Mesh ReadableCopy(Mesh source, string use)
    {
        if (source.isReadable) return UnityEngine.Object.Instantiate(source);
        if (!SystemInfo.supportsAsyncGPUReadback || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return null;
        Mesh copy = null;
        try
        {
            copy = new Mesh { name = source.name + " / " + use };
            copy.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
            for (int stream = 0; stream < source.vertexBufferCount; stream++)
            {
                using (GraphicsBuffer buffer = source.GetVertexBuffer(stream))
                {
                    if ((long)buffer.count * buffer.stride > 64000000) { UnityEngine.Object.Destroy(copy); return null; }
                    var request = AsyncGPUReadback.Request(buffer);
                    request.WaitForCompletion();
                    if (request.hasError) { UnityEngine.Object.Destroy(copy); return null; }
                    byte[] bytes = request.GetData<byte>().ToArray();
                    copy.SetVertexBufferData(bytes, 0, 0, bytes.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
            }
            using (GraphicsBuffer buffer = source.GetIndexBuffer())
            {
                if ((long)buffer.count * buffer.stride > 24000000) { UnityEngine.Object.Destroy(copy); return null; }
                var request = AsyncGPUReadback.Request(buffer);
                request.WaitForCompletion();
                if (request.hasError) { UnityEngine.Object.Destroy(copy); return null; }
                byte[] bytes = request.GetData<byte>().ToArray();
                copy.SetIndexBufferParams(buffer.count, source.indexFormat);
                copy.SetIndexBufferData(bytes, 0, 0, bytes.Length, MeshUpdateFlags.DontRecalculateBounds);
            }
            copy.subMeshCount = source.subMeshCount;
            for (int i = 0; i < source.subMeshCount; i++) copy.SetSubMesh(i, source.GetSubMesh(i), MeshUpdateFlags.DontRecalculateBounds);
            copy.bounds = source.bounds;
            return copy;
        }
        catch (Exception e)
        {
            if (copy != null) UnityEngine.Object.Destroy(copy);
            Plugin.Logger?.LogWarning("[Mesh] Readback of " + source.name + " for " + use + ": " + e.Message);
            return null;
        }
    }
}
