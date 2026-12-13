// Gameplay query surface for terrain, implemented by the dense MapData
// raster and by the spec-02 sparse store (coarse tiled base plus
// per-cell feature objects). Paint stays on the concrete owners; AddHull
// is the one gameplay mutation on the contract (wreck raising), so both
// stores keep it in sync for Simulation gameplay.
// Pure C#, no UnityEngine, C# 5 clean so the headless CodeDom gates compile it.
namespace OCP
{
    public interface ITerrainQueries
    {
        int Width { get; }
        int Height { get; }
        int MaxElevation { get; }
        float MaximumElevationM { get; }
        bool InBounds(int x, int z);
        short HeightAt(int x, int z);
        bool IsPassable(int x, int z);
        TerrainType TerrainAt(int x, int z);
        VegLevel VegAt(int x, int z);
        bool IsRough(int x, int z);
        bool HasTracks(int x, int z);
        bool HasSharpSurface(int x, int z);
        float FirstTerrainContact(float sx, float sy, float sz,
            float dx, float dy, float dz, float limit);
        int SpeedProfileAt(int x, int z);
        bool CanTraverse(float fromX, float fromZ, float toX, float toZ);
        float MoveCostAt(int x, int z);
        bool RayTerrain(float ox, float oy, float oz,
            float dx, float dy, float dz, float maxDist, out float hitDist);
        void AddHull(float cx, float cz, float radius);
    }
}
