using System;
using System.Collections.Generic;
using OCP;
using Sim.Protocol;

namespace Sim.Core
{
    public sealed partial class Simulation : IGameplayOrderView
    {
        private GameplayUnits gameplayOrders;
        private GameplayOrderState gameplayOrderState;
        private GameplayPhaseState gameplayPhaseState;
        private GameplayPositionRegistry gameplayTracker;
        private IReadOnlyList<FiredShot> gameplayFiredShots;
        private Command[] gameplayCommands = Array.Empty<Command>();
        private CommandResult[] gameplayResults = Array.Empty<CommandResult>();

        public IGameplayOrderView Gameplay => gameplayOrders == null ? null : this;

        public void InitializeGameplay(ITerrainQueries map, TerrainSpeedTable terrainSpeeds = null)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (gameplayOrders != null || Tick != 0 || Count != 0)
                throw new InvalidOperationException("Gameplay orders require a fresh simulation.");
            if (!(map is SimTerrainQueries simMap) || !simMap.CanCheckpoint(this))
                throw new ArgumentException("Gameplay requires Sim terrain owned by this world and matching authored paint.", nameof(map));
            BindGameplay(simMap, terrainSpeeds);
        }

        private void BindGameplay(SimTerrainQueries map, TerrainSpeedTable terrainSpeeds)
        {
            var tracker = new GameplayPositionRegistry(this, map.Width, map.Height);
            var orderState = new GameplayOrderState(Capacity, map);
            var phaseState = new GameplayPhaseState(Capacity);
            var combatMemory = new GameplayCombatMemory(Capacity);
            var orders = new GameplayUnits(orderState, phaseState, combatMemory, map, tracker, unchecked((uint)Seed), null,
                terrainSpeeds);
            gameplayTracker = tracker;
            gameplayFiredShots = orders.FiredShots.AsReadOnly();
            gameplayOrderState = orderState;
            gameplayPhaseState = phaseState;
            gameplayOrders = orders;
        }

        public int SpawnGameplayUnit(SpawnArgs unit, int? initialHealth = null)
        {
            if (gameplayOrders == null || Tick != 0)
                throw new InvalidOperationException("Gameplay units must be registered before the first tick.");
            if ((uint)unit.side >= byte.MaxValue) throw new ArgumentOutOfRangeException(nameof(unit));
            int id = gameplayTracker.Add(unit.x, unit.z, unit.yaw, unit.radius);
            if (id < 0) throw new InvalidOperationException("Gameplay unit capacity was reached.");
            team[id] = (byte)unit.side;
            gameplayTracker.TryGet(id, out var position);
            unit.x = position.x;
            unit.z = position.z;
            gameplayOrders.Spawn(id, unit);
            if (initialHealth.HasValue) gameplayOrders.SetHP(id, initialHealth.Value);
            return id;
        }

        public int QueryGameplayUnits(float x, float z, float radius, int[] results)
        {
            gameplayTracker.Rebuild();
            int count = gameplayTracker.Query(x, z, radius, results, results.Length);
            for (int i = 0; i < count; i++)
                results[i] = gameplayTracker.Slot(results[i]).id;
            return count;
        }

        public void ApplyGameplayExplosionDamage(int id, int damageMhp, float time)
        {
            gameplayOrders.ApplyExplosionDamage(id, damageMhp, time);
            gameplayRayCount = -1;
        }

        bool IGameplayOrderView.IsAlive(int id) => gameplayOrders.IsAlive(id);
        bool IGameplayOrderView.IsRiding(int id) => gameplayOrders.IsRiding(id);
        bool IGameplayOrderView.IsInside(int id) => gameplayOrders.IsInside(id);
        bool IGameplayOrderView.IsExteriorRider(int id) => gameplayOrders.IsExteriorRider(id);
        bool IGameplayOrderView.IsKneeling(int id) => gameplayOrders.IsKneeling(id);
        bool IGameplayOrderView.HasTransportSeats(int id) => gameplayOrders.HasTransportSeats(id);
        bool IGameplayOrderView.CanBoard(int id, int vehicle) => gameplayOrders.CanBoard(id, vehicle);
        float IGameplayOrderView.BaseY(int id) => gameplayOrders.BaseY(id);
        int IGameplayOrderView.HP(int id) => gameplayOrders.HP(id);
        int IGameplayOrderView.MaxHP(int id) => gameplayOrders.MaxHP(id);
        UnitOrder IGameplayOrderView.GetOrder(int id) => gameplayOrderState.Active[id].order;
        OrderState IGameplayOrderView.GetOrderState(int id) => gameplayOrderState.Active[id];
        int IGameplayOrderView.QueuedCount(int id) => gameplayOrderState.Queues[id].Count;
        int IGameplayOrderView.CopyQueue(int id, OrderState[] buffer) => gameplayOrderState.CopyQueue(id, buffer);
        IReadOnlyList<FiredShot> IGameplayOrderView.FiredShots => gameplayFiredShots;
        bool IGameplayOrderView.TryGetTrackedUnit(int id, out TrackedUnit unit) => gameplayTracker.TryGet(id, out unit);
        float IGameplayOrderView.VisualMountYaw(int id, int slot, float yaw) => gameplayOrders.VisualMountYaw(id, slot, yaw);
        float IGameplayOrderView.VisualMountPitch(int id, int slot) => gameplayOrders.VisualMountPitch(id, slot);
        int IGameplayOrderView.QuickestKill(int id, float x, float z, int slot, float now) =>
            gameplayOrders.QuickestKill(id, x, z, slot, now);
        bool IGameplayOrderView.TryGetIndirectFireOrder(int id, out float x, out float z, out int target) =>
            gameplayOrders.TryGetIndirectFireOrder(id, out x, out z, out target);

        private ReadOnlySpan<CommandResult> StepGameplay(ReadOnlySpan<Command> batch,
            ReadOnlySpan<SurfacePatch> construction, out bool constructionAccepted)
        {
            ulong nextTick = checked(Tick + 1);
            PrepareCommands(batch, ref gameplayCommands, ref gameplayResults);
            constructionAccepted = construction.IsEmpty || TryConstructTerrain(construction);
            for (int i = 0; i < batch.Length; i++)
                gameplayResults[i] = ApplyGameplayCommand(gameplayCommands[i]);
            float dt = 1f / SimMath.TickRate;
            float now = nextTick / (float)SimMath.TickRate;
            RunGameplayPhases(gameplayOrders, gameplayPhaseState, dt, now,
                checked((long)nextTick * (1000000 / SimMath.TickRate)));
            indirectWeapons?.Step(gameplayPhaseState.nowUs / 1000L);
            Tick = nextTick;
            return gameplayResults.AsSpan(0, batch.Length);
        }

        // Gameplay commands address scenario unit IDs directly.
        private CommandResult ApplyGameplayCommand(Command command)
        {
            if (command.Player == byte.MaxValue ||
                (command.Kind != CommandKind.GameplayOrder && command.Kind != CommandKind.Unload))
                return CommandResult.Invalid;
            int id = unchecked((int)command.Unit);
            if (!gameplayOrders.IsAlive(id)) return CommandResult.UnknownUnit;
            if (!gameplayOrders.IsOnSide(id, command.Player)) return CommandResult.WrongPlayer;
            if (gameplayOrders.IsRiding(id)) return CommandResult.Invalid;
            if (command.Kind == CommandKind.Unload)
                return gameplayOrderState.UnloadPassengers(id, gameplayTracker, gameplayOrders.IsAlive,
                    gameplayOrders.RadiusOf, gameplayOrders.PlaceRider)
                    ? CommandResult.Accepted : CommandResult.Invalid;

            if (command.Type > (ushort)UnitOrder.Board || (uint)command.Z > 1)
                return CommandResult.Invalid;
            var order = (UnitOrder)command.Type;
            bool append = command.Z == 1;
            if (append && (order == UnitOrder.Idle || order == UnitOrder.Hide || order == UnitOrder.HoldFire))
                return CommandResult.Invalid;
            float x = command.X / 100f;
            float z = command.Y / 100f;
            switch (order)
            {
                case UnitOrder.Idle:
                    gameplayOrderState.SetOrder(id, UnitOrder.Idle);
                    break;
                case UnitOrder.Hide:
                    gameplayOrderState.SetHide(id, gameplayTracker);
                    break;
                case UnitOrder.HoldFire:
                    gameplayOrderState.SetOrder(id, UnitOrder.HoldFire);
                    break;
                case UnitOrder.Move:
                case UnitOrder.PriorityMove:
                case UnitOrder.AttackMove:
                    if (append) gameplayOrderState.QueuePointOrder(id, order, x, z);
                    else gameplayOrderState.SetPointOrder(id, order, x, z);
                    break;
                case UnitOrder.AttackGround:
                    if (append) gameplayOrderState.QueueAttackGround(id, x, z);
                    else gameplayOrderState.SetAttackGround(id, x, z);
                    break;
                case UnitOrder.Chase:
                    if (!gameplayOrders.IsAlive(command.X)) return CommandResult.UnknownUnit;
                    if (gameplayOrders.IsOnSide(command.X, command.Player) || gameplayOrders.IsInside(command.X))
                        return CommandResult.Invalid;
                    if (append) gameplayOrderState.QueueChase(id, command.X);
                    else gameplayOrderState.SetChase(id, command.X);
                    break;
                case UnitOrder.Board:
                    if (!gameplayOrders.IsAlive(command.X)) return CommandResult.UnknownUnit;
                    if (!gameplayOrders.CanBoard(id, command.X)) return CommandResult.Invalid;
                    gameplayOrderState.SetBoard(id, command.X, append);
                    break;
            }
            return CommandResult.Accepted;
        }
    }
}

namespace OCP
{
    public interface IGameplayOrderView
    {
        bool IsAlive(int id);
        bool IsRiding(int id);
        bool IsInside(int id);
        bool IsExteriorRider(int id);
        bool IsKneeling(int id);
        bool HasTransportSeats(int id);
        bool CanBoard(int id, int vehicle);
        float BaseY(int id);
        int HP(int id);
        int MaxHP(int id);
        UnitOrder GetOrder(int id);
        OrderState GetOrderState(int id);
        int QueuedCount(int id);
        int CopyQueue(int id, OrderState[] buffer);
        bool TryGetTrackedUnit(int id, out TrackedUnit unit);
        float VisualMountYaw(int id, int slot, float yaw);
        float VisualMountPitch(int id, int slot);
        int QuickestKill(int id, float x, float z, int slot, float now);
        bool TryGetIndirectFireOrder(int id, out float x, out float z, out int target);
        IReadOnlyList<FiredShot> FiredShots { get; }
    }
}
