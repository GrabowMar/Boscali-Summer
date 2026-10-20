using UnityEngine;

namespace BoscaliSummer.Features.Spooktober.Runtime
{
    internal static class HellGroundSurface
    {
        private static Material shared, infection;
        internal static string SourceName { get; private set; } = "";

        internal static Material Material()
        {
            if (shared != null) return shared;
            Shader shader = SpookAssets.AshSurface;
            if (shader == null) return null;
            shared = new Material(shader) { name = "Hell Sooted Wasteland" };
            SourceName = shader.name;
            return shared;
        }

        internal static Material InfectionMaterial()
        {
            if (infection != null) return infection;
            Shader shader = SpookAssets.HellInfection;
            if (shader == null) return null;
            infection = new Material(shader) { name = "Hell Branching Infection" };
            return infection;
        }

        internal static Vector2 Uv(GlobalPosition at) => new Vector2(at.x, at.z);

        internal static void Release()
        {
            if (shared != null) UnityEngine.Object.Destroy(shared);
            if (infection != null) UnityEngine.Object.Destroy(infection);
            shared = infection = null;
            SourceName = "";
        }
    }
}
