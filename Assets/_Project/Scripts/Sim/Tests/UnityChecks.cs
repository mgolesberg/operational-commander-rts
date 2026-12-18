#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
using System;
using Sim.Content;
using Sim.Core;
using Sim.Protocol;
using Sim.Unity;
using UnityEngine;

namespace Sim.Tests
{
    internal static class UnityChecks
    {
        internal static void Run()
        {
            var types = new[] { new UnitType(80, 100, 180, 10) };
            var headless = new Simulation(2, 8000000, 8000000, 1234, types);
            var client = new Simulation(2, 8000000, 8000000, 1234, types);
            var presenter = new SnapshotPresenter(client);
            var spawn = new[] { new Command(0, 0, CommandKind.Spawn, x: 7000000, y: 400, z: 300) };
            var velocity = new[] { new Command(0, 1, CommandKind.SetVelocity, 1, 20000) };
            presenter.Step(spawn);
            headless.Step(spawn);
            presenter.Step(velocity);
            headless.Step(velocity);
            if (!presenter.TryGetPosition(1, 0.5f, new Vector3Int(7000000, 100, 100), out Vector3 point) ||
                Vector3.Distance(point, new Vector3(1, 2, 3)) > 0.001f)
                throw new InvalidOperationException("Interpolated, camera-relative position is incorrect.");
            presenter.TryGetPosition(1, 0.25f, Vector3Int.zero, out _);
            if (!headless.ComputeStateHash().AsSpan().SequenceEqual(client.ComputeStateHash()))
                throw new InvalidOperationException("Unity presentation changed authoritative state.");

            CheckTerrainMesh(types);
        }

        private static void CheckTerrainMesh(UnitType[] types)
        {
            var elevations = new short[401 * 201];
            for (int row = 0; row <= 200; row++)
            for (int column = 0; column <= 400; column++)
                elevations[row * 401 + column] = (short)((column % 5) * 2 + row % 5);
            var ground = new Heightfield(2, 1, elevations);
            var headless = new Simulation(2, 200000, 100000, 1234, types, ground);
            var world = new Simulation(2, 200000, 100000, 1234, types, ground);
            var presenter = new SnapshotPresenter(world);
            var detail = new int[9];
            for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3; column++)
                detail[row * 3 + column] = ground.ElevationCm(99750 + column * 250, 250 + row * 250);
            detail[4] -= 100;
            var trench = new SurfacePatch(1, FeatureKind.Trench, 0, 0, SurfaceFlags.None, 99750, 250, 100250,
                750, 250, detail);
            Vector3Int origin = new Vector3Int(100000, 50, 100);
            var left = new GameObject("West terrain tile");
            var right = new GameObject("East terrain tile");
            try
            {
                var westView = left.AddComponent<TerrainTileView>();
                var eastView = right.AddComponent<TerrainTileView>();
                westView.Bind(world, 0, 0, null, origin);
                eastView.Bind(world, 1, 0, null, origin);
                Mesh flatMesh = left.GetComponent<MeshFilter>().sharedMesh;
                var edits = new[] { trench };
                presenter.Step(Array.Empty<Command>(), edits, out bool placed);
                headless.Step(Array.Empty<Command>(), edits, out bool headlessPlaced);
                if (!placed || !headlessPlaced) throw new InvalidOperationException("Fixture trench was rejected.");
                westView.Refresh(origin);
                eastView.Refresh(origin);
                if (ReferenceEquals(flatMesh, left.GetComponent<MeshFilter>().sharedMesh))
                    throw new InvalidOperationException("Tile did not rebuild for construction.");
                var westCollider = left.AddComponent<MeshCollider>();
                var eastCollider = right.AddComponent<MeshCollider>();
                westCollider.sharedMesh = left.GetComponent<MeshFilter>().sharedMesh;
                eastCollider.sharedMesh = right.GetComponent<MeshFilter>().sharedMesh;
                Physics.SyncTransforms();
                CheckMeshHeight(westCollider, presenter.GetSurfacePosition(99900, 500, origin));
                CheckMeshHeight(eastCollider, presenter.GetSurfacePosition(100100, 500, origin));
                CheckMeshHeight(eastCollider, presenter.GetSurfacePosition(100300, 500, origin));
                CheckMeshHeight(westCollider, presenter.GetSurfacePosition(99800, 200, origin));
                Console.WriteLine("Unity terrain mesh agrees with the authoritative surface across the edited seam.");
                left.SetActive(false);
                right.SetActive(false);
                origin = new Vector3Int(70000, -20, 1000);
                westView.Refresh(origin);
                eastView.Refresh(origin);
                if (world.GetSurface(100000, 500).ElevationCm != detail[4] ||
                    !world.ComputeStateHash().AsSpan().SequenceEqual(headless.ComputeStateHash()))
                    throw new InvalidOperationException("Unity rendering or origin changed authoritative terrain.");
            }
            finally
            {
                if (Application.isPlaying) { UnityEngine.Object.Destroy(left); UnityEngine.Object.Destroy(right); }
                else { UnityEngine.Object.DestroyImmediate(left); UnityEngine.Object.DestroyImmediate(right); }
            }
        }

        private static void CheckMeshHeight(MeshCollider collider, Vector3 authoritative)
        {
            var ray = new Ray(authoritative + Vector3.up * 10f, Vector3.down);
            if (!collider.Raycast(ray, out RaycastHit hit, 20f) ||
                Vector3.Distance(hit.point, authoritative) > 0.011f)
                throw new InvalidOperationException("Terrain mesh and authority differ, or a base triangle covers the trench.");
        }
    }
}
#endif
