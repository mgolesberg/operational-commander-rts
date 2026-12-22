using System.Collections.Generic;
using Sim.Core;
using UnityEngine;

namespace OCP
{
    [RequireComponent(typeof(MeshFilter))]
    public sealed class SimTerrainChunk : MonoBehaviour
    {
        public ScenarioBootstrap driver;
        public int chunkX, chunkZ, quads, stride;
        public bool hideVegetation;
        public uint bakedRevision;

        readonly List<SurfacePatch> features = new List<SurfacePatch>();
        MeshFilter filter;
        Mesh runtimeMesh;
        uint revision;
        bool checkedSource;

        void Awake()
        {
            filter = GetComponent<MeshFilter>();
            revision = bakedRevision;
        }

        void LateUpdate()
        {
            var terrain = driver != null ? driver.Terrain : null;
            if (terrain == null) return;
            if (!checkedSource)
            {
                checkedSource = true;
                if (driver.RebuildBakedTerrain)
                {
                    revision = terrain.Revision;
                    Rebuild(terrain);
                    return;
                }
            }
            if (terrain.Revision == revision)
                return;
            int chunkCm = quads * stride * 100;
            int x = chunkX * chunkCm, z = chunkZ * chunkCm;
            // Corner interpolation samples one meter across each chunk edge.
            terrain.ReadFeatures(new BoundsCm(x - 100, z - 100, x + chunkCm + 100, z + chunkCm + 100), features);
            uint previous = revision;
            revision = terrain.Revision;
            foreach (var feature in features)
            {
                if (feature.Revision <= previous)
                    continue;
                Rebuild(terrain);
                break;
            }
        }

        void Rebuild(TerrainSnapshots terrain)
        {
            if (runtimeMesh != null)
                Destroy(runtimeMesh);
            runtimeMesh = MapView.BuildChunkDecimated(terrain, chunkX, chunkZ, quads, stride, renderVegetation: !hideVegetation,
                detailTrenches: driver.scenario == ScenarioBootstrap.DemoScenario.Witness ||
                driver.scenario == ScenarioBootstrap.DemoScenario.CrucibleAssault);
            filter.sharedMesh = runtimeMesh;
        }

        void OnDestroy()
        {
            if (runtimeMesh != null)
                Destroy(runtimeMesh);
        }
    }
}
