using System;
using Sim.Content;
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

        internal SpeedLanePresentation(SpeedLane[] lanes, int widthCm, int heightCm, Transform[] views)
        {
            this.views = views;
            SnapshotPresenter presenter = null;
            course = new SpeedLaneCourse(lanes, widthCm, heightCm, world =>
            {
                presenter = new SnapshotPresenter(world);
                return commands => presenter.Step(commands);
            });
            snapshots = presenter;
            Present(1f);
        }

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
        }

        private void Present(float blend)
        {
            for (int i = 0; i < views.Length; i++)
                if (snapshots.TryGetPosition((uint)i + 1, blend, Vector3Int.zero, out Vector3 position))
                    views[i].SetPositionAndRotation(position, Quaternion.Euler(0f, 90f, 0f));
        }

        internal static TerrainCosts LoadCosts()
        {
            var asset = Resources.Load<TextAsset>("TerrainSpeed");
            if (asset == null) throw new InvalidOperationException("The authored terrain speed chart is missing.");
            return new TerrainCosts(asset.text);
        }

        internal static SpeedLane Lane(UnitDef def, Vector3 start, float finishX, TerrainCosts costs,
            TerrainProfile terrain)
        {
            Locomotion movement = def.Locomotion switch
            {
                LocomotionClass.Leg => Locomotion.Leg,
                LocomotionClass.Track => Locomotion.Track,
                LocomotionClass.Wheeled => Locomotion.Wheeled,
                LocomotionClass.Walker => Locomotion.Walker,
                LocomotionClass.Hover => Locomotion.Hover,
                _ => throw new ArgumentException("Unit uses an unsupported locomotion class.", nameof(def))
            };
            var type = new UnitType(SpanCm(def.widthM), SpanCm(def.lengthM), SpanCm(def.heightM),
                (uint)Mathf.Max(1, Mathf.RoundToInt(def.health)));
            return new SpeedLane(Mathf.RoundToInt(start.x * 100f), Mathf.RoundToInt(finishX * 100f),
                Mathf.RoundToInt(start.z * 100f), Mathf.RoundToInt(start.y * 100f),
                Mathf.RoundToInt(def.topSpeedForwardMS * 1000f),
                Mathf.RoundToInt(def.accelerationForwardMS2 * 1000f),
                Mathf.RoundToInt(def.brakingMS2 * 1000f), costs.SpeedPercent(terrain, movement), type);
        }

        private static ushort SpanCm(float size) => checked((ushort)Mathf.RoundToInt(size * 100f));
    }
}
