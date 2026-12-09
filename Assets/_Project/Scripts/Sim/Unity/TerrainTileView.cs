using System;
using Sim.Core;
using UnityEngine;

namespace Sim.Unity
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class TerrainTileView : MonoBehaviour
    {
        private Simulation world;
        private int tileX, tileY;
        private uint meshRevision;
        private Mesh ownedMesh;
        private MeshFilter filter;

        public void Bind(Simulation simulation, int x, int y, Material material, Vector3Int originCm)
        {
            if (simulation == null) throw new ArgumentNullException(nameof(simulation));
            Mesh replacement = TerrainTileMesh.Build(simulation, x, y);
            world = simulation;
            tileX = x;
            tileY = y;
            filter = GetComponent<MeshFilter>();
            GetComponent<MeshRenderer>().sharedMaterial = material;
            AssignMesh(replacement);
            Refresh(originCm);
        }

        public void Refresh(Vector3Int originCm)
        {
            if (world == null) throw new InvalidOperationException("Bind the terrain view before refreshing it.");
            transform.position = TerrainTileMesh.Position(tileX, tileY, originCm);
            if (meshRevision != world.TerrainTileRevision(tileX, tileY))
                AssignMesh(TerrainTileMesh.Build(world, tileX, tileY));
        }

        private void AssignMesh(Mesh replacement)
        {
            ReleaseMesh();
            ownedMesh = replacement;
            filter.sharedMesh = replacement;
            meshRevision = world.TerrainTileRevision(tileX, tileY);
        }

        private void ReleaseMesh()
        {
            if (ownedMesh == null) return;
            if (Application.isPlaying) Destroy(ownedMesh);
            else DestroyImmediate(ownedMesh);
            ownedMesh = null;
        }

        private void OnDestroy() => ReleaseMesh();
    }
}
