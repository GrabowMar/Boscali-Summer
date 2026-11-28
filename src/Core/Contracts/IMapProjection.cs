namespace BoscaliSummer.Core.Contracts
{
    internal interface IMapProjection
    {
        bool IsActive { get; }
        int Revision { get; }
        bool TryProject(float worldX, float worldZ, out float mapX, out float mapY);

        bool Focus(float worldX, float worldZ);

        bool TryGetIsLand(out System.Func<float, float, bool> isLand);
    }
}
