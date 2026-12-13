using Sim.Core;
using Sim.Runner;
using Sim.Unity;
using UnityEngine;

namespace OCP
{
    internal sealed class SpeedLanePresentation
    {
        private readonly SpeedLaneCourse course;
        private readonly SnapshotPresenter snapshots;
        private readonly Transform[] views;
        private double pending;

        internal SpeedLanePresentation(SpeedLane[] lanes, MapData paint, Transform[] views)
        {
            this.views = views;
            SnapshotPresenter presenter = null;
            course = new SpeedLaneCourse(lanes, paint, TerrainSpeedData.Load(), world =>
            {
                presenter = new SnapshotPresenter(world);
                return commands => presenter.Step(commands);
            });
            snapshots = presenter;
            Terrain = new TerrainSnapshots(course.World, paint.Width, paint.Height, paint);
            for (int i = 0; i < views.Length; i++)
            {
                var unit = views[i].GetComponent<Unit>();
                unit.BindSimulation(course.World, (int)course.UnitId(i), Terrain);
            }
            Present(1f);
        }

        internal TerrainSnapshots Terrain { get; }
        internal int Remaining => course.Remaining;
        internal float Elapsed => course.Ticks / (float)SimMath.TickRate;
        internal float Arrival(int lane) => course.ArrivalTick(lane) / (float)SimMath.TickRate;
        internal float X(int lane) => course.World.GetUnit(lane).X * 0.01f;

        internal void Advance(float elapsed)
        {
            if (course.Remaining == 0) return;
            const double step = 1.0 / SimMath.TickRate;
            pending += elapsed;
            while (pending >= step && course.Remaining > 0)
            {
                pending -= step;
                course.Step();
            }
            Present(course.Remaining == 0 ? 1f : (float)(pending / step));
        }

        internal void CompleteForVerification()
        {
            for (int i = 0; i < 12000 && Remaining > 0; i++) course.Step();
            Present(1f);
            for (int i = 0; i < views.Length; i++)
            {
                var unit = views[i].GetComponent<Unit>();
                if (unit.unitId != (int)course.UnitId(i) || !unit.TryGetSelectionPosition(out var expected) ||
                    Vector3.Distance(views[i].position, expected) > 0.001f)
                    throw new System.InvalidOperationException($"Lane {i} view diverged from its Sim unit.");
            }
        }

        private void Present(float blend)
        {
            for (int i = 0; i < views.Length; i++)
                if (snapshots.TryGetPosition(course.UnitId(i), blend, Vector3Int.zero, out Vector3 position))
                    views[i].SetPositionAndRotation(position, Quaternion.Euler(0f, 90f, 0f));
        }
    }
}
