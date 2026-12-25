using System;
using System.Collections.Generic;
using OCP;
using Sim.Protocol;

namespace Sim.Core
{
    internal sealed class AutocastRule<T>
    {
        private readonly Predicate<T> condition;

        internal AutocastRule(Predicate<T> condition) => this.condition = condition;

        internal bool ShouldActivate(bool enabled, bool ready, T context) =>
            enabled && ready && condition(context);
    }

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
            orders.airWorld = this;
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
            return SpawnReinforcement(unit, initialHealth);
        }

        // Player-called mid-game spawns (the assault's at-will reinforcements).
        // Spawning is pure per-unit initialization plus a tracker add, so it is
        // safe on any tick; the construction-phase guard above stays strict so
        // scenario setup keeps its fixed registration order.
        public int SpawnReinforcement(SpawnArgs unit, int? initialHealth = null)
        {
            if (gameplayOrders == null) throw new InvalidOperationException("Gameplay is not initialized.");
            if ((uint)unit.side >= byte.MaxValue) throw new ArgumentOutOfRangeException(nameof(unit));
            int id = gameplayTracker.Add(unit.x, unit.z, unit.yaw, unit.radius);
            if (id < 0) throw new InvalidOperationException("Gameplay unit capacity was reached.");
            team[id] = (byte)unit.side;
            gameplayTracker.TryGet(id, out var position);
            unit.x = position.x;
            unit.z = position.z;
            indirectWeapons?.ResetForSpawn(id, gameplayOrders.spawned[id], gameplayTracker.Center(id));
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
            ApplyGameplayBlastDamage(id, damageMhp, time);
            gameplayOrders.ResolveAirWarheads();
            gameplayOrders.ResolveCookoffs();
        }

        private void ApplyGameplayBlastDamage(int id, int damageMhp, float time)
        {
            gameplayOrders.ApplyExplosionDamage(id, damageMhp, time);
            gameplayRayCount = -1;
        }

        public int RestoreGameplayHealth(int id, int amountMhp) =>
            gameplayOrders?.RestoreHealth(id, amountMhp) ?? 0;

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
        bool IGameplayOrderView.TryGetSprint(int id, out AbilityState state) =>
            gameplayOrders.TryGetSprint(id, Tick / (float)SimMath.TickRate, out state);

        bool IGameplayOrderView.TryGetArtilleryBurst(int id, out AbilityState state)
        {
            state = default;
            return indirectWeapons != null && gameplayOrders.IsAlive(id) && !gameplayOrders.IsRiding(id) &&
                indirectWeapons.TryGetBurst(id, checked((long)Tick * (1000 / SimMath.TickRate)), out state);
        }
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
        bool IGameplayOrderView.IsAir(int id) => gameplayOrders.IsAir(id);
        bool IGameplayOrderView.IsLanded(int id) => gameplayOrders.IsLanded(id);
        bool IGameplayOrderView.CanLand(int id) => gameplayOrders.CanLand(id);
        float IGameplayOrderView.AirSpeed(int id) => gameplayOrders.IsAir(id) ? gameplayOrders.AirSpeed3D(id) : 0f;
        float IGameplayOrderView.AltitudeAGL(int id)
        {
            if (!gameplayOrders.IsAir(id)) return 0f;
            TrackedUnit u;
            if (gameplayTracker == null || !gameplayTracker.TryGet(id, out u)) return 0f;
            return gameplayOrders.AirAGL(id, u);
        }
        int IGameplayOrderView.AirBand(int id)
        {
            if (!gameplayOrders.IsAir(id)) return 0;
            TrackedUnit u;
            if (gameplayTracker == null || !gameplayTracker.TryGet(id, out u)) return 0;
            return (int)gameplayOrders.AirBand(id, u);
        }
        float IGameplayOrderView.AirPitch(int id) => gameplayOrders.IsAir(id) ? gameplayOrders.PitchOf(id) : 0f;
        float IGameplayOrderView.AirRoll(int id) => gameplayOrders.IsAir(id) ? gameplayOrders.RollOf(id) : 0f;
        PreferredHeight IGameplayOrderView.AirPreference(int id) =>
            gameplayOrders.IsAir(id) ? gameplayOrders.prefHeight[id] : PreferredHeight.Medium;
        bool IGameplayOrderView.TryGetAirHoldPoint(int id, out float x, out float z) =>
            gameplayOrders.TryGetAirHoldPoint(id, out x, out z);

        public IReadOnlyList<AirEvent> AirEvents => gameplayPhaseState != null
            ? (IReadOnlyList<AirEvent>)gameplayPhaseState.air : Array.Empty<AirEvent>();

        public IReadOnlyList<CookoffEvent> CookoffEvents => gameplayPhaseState != null
            ? (IReadOnlyList<CookoffEvent>)gameplayPhaseState.cookoffs : Array.Empty<CookoffEvent>();

        public IReadOnlyList<int> DudWarheads => gameplayOrders == null
            ? Array.Empty<int>() : gameplayOrders.DudWarheads;

        public bool IsDudWarhead(int unitId)
        {
            if (gameplayOrders == null) return false;
            var duds = gameplayOrders.DudWarheads;
            for (int i = 0; i < duds.Count; i++)
                if (duds[i] == unitId) return true;
            return false;
        }

        public bool TraceAirDetonations { get; set; }

        internal List<AirEvent> GameplayAirEvents() => gameplayPhaseState?.air;

        private ReadOnlySpan<CommandResult> StepGameplay(ReadOnlySpan<Command> batch,
            ReadOnlySpan<SurfacePatch> construction, out bool constructionAccepted)
        {
            gameplayTickTimings = default;
            long timingStart = MeasureGameplayTicks ? System.Diagnostics.Stopwatch.GetTimestamp() : -1;
            ulong nextTick = checked(Tick + 1);
            PrepareCommands(batch, ref gameplayCommands, ref gameplayResults);
            constructionAccepted = construction.IsEmpty || TryConstructTerrain(construction);
            gameplayPhaseState.air.Clear();
            gameplayPhaseState.cookoffs.Clear();
            gameplayOrders.dudWarheads.Clear();
            float dt = 1f / SimMath.TickRate;
            float now = nextTick / (float)SimMath.TickRate;
            for (int i = 0; i < batch.Length; i++)
                gameplayResults[i] = ApplyGameplayCommand(gameplayCommands[i], now);
            RecordPhase(ref timingStart, ref gameplayTickTimings.Commands);
            gameplayOrders.ResolveAirWarheads();
            gameplayOrders.ResolveCookoffs();
            RecordPhase(ref timingStart, ref gameplayTickTimings.AirWarheads);
            RunGameplayPhases(gameplayOrders, gameplayPhaseState, dt, now,
                checked((long)nextTick * (1000000 / SimMath.TickRate)), ref timingStart);
            indirectWeapons?.Step(gameplayPhaseState.nowUs / 1000L, ref timingStart);
            Tick = nextTick;
            return gameplayResults.AsSpan(0, batch.Length);
        }

        bool TryGetEngagement(int id, out EngageMode mode, out AutoEngageDistance distance, out bool hasDistance)
        {
            mode = EngageMode.ExplicitOnly;
            distance = AutoEngageDistance.ThreeQuarters;
            hasDistance = false;
            if (!gameplayOrders.IsAlive(id) ||
                (!gameplayOrders.IsDetonating(id) && indirectWeapons?.HasWeapon(id) != true))
                return false;
            mode = gameplayOrders.engageAny[id] ? EngageMode.AnyTarget : EngageMode.ExplicitOnly;
            distance = gameplayOrders.autoEngageDistance[id];
            hasDistance = !gameplayOrders.IsAir(id) && indirectWeapons?.HasMount(id, gameplayOrders.PrimarySlot(id)) == true;
            return true;
        }

        bool IGameplayOrderView.TryGetEngagement(int id, out EngageMode mode, out AutoEngageDistance distance,
            out bool hasDistance) => TryGetEngagement(id, out mode, out distance, out hasDistance);

        private bool CanChaseAircraft(int id)
        {
            if (gameplayOrders.IsDetonating(id))
                return gameplayOrders.CanDiveAtAircraft(id);
            return indirectWeapons?.HasWeapon(id) != true || gameplayOrders.MaxRangeOf(id) > 0f ||
                indirectWeapons.HasWeapon(id, airTargetOnly: true);
        }

        // Gameplay commands address scenario unit IDs directly.
        private CommandResult ApplyGameplayCommand(Command command, float now)
        {
            if (command.Player == byte.MaxValue ||
                (command.Kind != CommandKind.GameplayOrder && command.Kind != CommandKind.Unload &&
                 command.Kind != CommandKind.SetAmmoPolicy && command.Kind != CommandKind.SetAirPreference &&
                 command.Kind != CommandKind.Sprint && command.Kind != CommandKind.SetSprintAutocast &&
                 command.Kind != CommandKind.ArtilleryBurst && command.Kind != CommandKind.SetArtilleryBurstAutocast &&
                 command.Kind != CommandKind.SetEngageMode && command.Kind != CommandKind.SetAutoEngageDistance))
                return CommandResult.Invalid;
            int id = unchecked((int)command.Unit);
            if (!gameplayOrders.IsAlive(id)) return CommandResult.UnknownUnit;
            if (!gameplayOrders.IsOnSide(id, command.Player)) return CommandResult.WrongPlayer;
            if (gameplayOrders.IsRiding(id)) return CommandResult.Invalid;
            if (command.Kind == CommandKind.Sprint)
                return gameplayOrders.TryStartSprint(id, now) ? CommandResult.Accepted : CommandResult.Invalid;
            if (command.Kind == CommandKind.SetSprintAutocast)
                return (uint)command.X <= 1 && gameplayOrders.SetSprintAutocast(id, command.X == 1)
                    ? CommandResult.Accepted : CommandResult.Invalid;
            if (command.Kind == CommandKind.ArtilleryBurst)
                return indirectWeapons?.TryStartBurst(id, checked(((long)Tick + 1L) * (1000 / SimMath.TickRate))) == true
                    ? CommandResult.Accepted : CommandResult.Invalid;
            if (command.Kind == CommandKind.SetArtilleryBurstAutocast)
                return (uint)command.X <= 1 && indirectWeapons?.SetBurstAutocast(id, command.X == 1) == true
                    ? CommandResult.Accepted : CommandResult.Invalid;
            if (command.Kind == CommandKind.SetAirPreference)
            {
                if ((uint)command.X > (uint)PreferredHeight.AsHighAsPossible || !gameplayOrders.IsAir(id))
                    return CommandResult.Invalid;
                gameplayOrders.prefHeight[id] = (PreferredHeight)command.X;
                return CommandResult.Accepted;
            }
            if (command.Kind == CommandKind.SetAmmoPolicy)
            {
                if ((uint)command.X > 1 || !HasLimitedAmmo(id))
                    return CommandResult.Invalid;
                gameplayOrders.engageAny[id] = command.X == 0;
                return CommandResult.Accepted;
            }
            if (command.Kind == CommandKind.SetEngageMode)
            {
                if ((uint)command.X > (uint)EngageMode.AnyTarget || !TryGetEngagement(id, out _, out _, out _))
                    return CommandResult.Invalid;
                gameplayOrders.engageAny[id] = command.X == (int)EngageMode.AnyTarget;
                return CommandResult.Accepted;
            }
            if (command.Kind == CommandKind.SetAutoEngageDistance)
            {
                if ((uint)command.X > (uint)AutoEngageDistance.Half ||
                    !TryGetEngagement(id, out _, out _, out bool hasDistance) || !hasDistance)
                    return CommandResult.Invalid;
                gameplayOrders.autoEngageDistance[id] = (AutoEngageDistance)command.X;
                return CommandResult.Accepted;
            }
            if (command.Kind == CommandKind.Unload)
                return gameplayOrderState.UnloadPassengers(id, gameplayTracker, gameplayOrders.IsAlive,
                    gameplayOrders.RadiusOf, gameplayOrders.PlaceRider)
                    ? CommandResult.Accepted : CommandResult.Invalid;

            if (command.Type == 1 || command.Type > (ushort)UnitOrder.Delete || (uint)command.Z > 1)
                return CommandResult.Invalid;
            var order = (UnitOrder)command.Type;
            bool append = command.Z == 1;
            if (order == UnitOrder.Delete)
            {
                if (append)
                    return CommandResult.Invalid;
                gameplayOrders.Delete(id, now);
                gameplayRayCount = -1;
                return CommandResult.Accepted;
            }
            if (append && (order == UnitOrder.Idle || order == UnitOrder.HoldFire))
                return CommandResult.Invalid;
            float x = command.X / 100f;
            float z = command.Y / 100f;
            if (gameplayOrders.IsLandingFinal(id) && !append)
                return CommandResult.Invalid;
            if (order == UnitOrder.Land && !gameplayOrders.CanLand(id))
                return CommandResult.Invalid;
            switch (order)
            {
                case UnitOrder.Idle:
                    gameplayOrders.SetIdle(id);
                    break;
                case UnitOrder.HoldFire:
                    if (gameplayOrders.IsAir(id))
                        gameplayOrders.SetAirHold(id);
                    else
                        gameplayOrderState.SetOrder(id, UnitOrder.HoldFire);
                    break;
                case UnitOrder.Move:
                case UnitOrder.PriorityMove:
                case UnitOrder.AttackMove:
                case UnitOrder.Land:
                    if (append) gameplayOrderState.QueuePointOrder(id, order, x, z);
                    else gameplayOrderState.SetPointOrder(id, order, x, z);
                    if (order == UnitOrder.Land && gameplayOrderState.Active[id].order == UnitOrder.Land && !append)
                        gameplayOrders.ResetLandingApproach(id);
                    break;
                case UnitOrder.AttackGround:
                    if (append) gameplayOrderState.QueueAttackGround(id, x, z);
                    else gameplayOrderState.SetAttackGround(id, x, z);
                    break;
                case UnitOrder.Chase:
                    if (!gameplayOrders.IsAlive(command.X)) return CommandResult.UnknownUnit;
                    if (gameplayOrders.IsOnSide(command.X, command.Player) || gameplayOrders.IsInside(command.X))
                        return CommandResult.Invalid;
                    if (gameplayOrders.IsAircraftTarget(command.X) && !CanChaseAircraft(id))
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
            if (!append && gameplayOrders.IsAir(id)) gameplayOrders.ResetOwaApproach(id);
            return CommandResult.Accepted;
        }
    }
}

namespace OCP
{
    public readonly struct AbilityState
    {
        public readonly bool Autocast;
        public readonly float ActiveSeconds, CooldownSeconds, CooldownFraction;

        internal AbilityState(bool autocast, float activeSeconds, float cooldownSeconds, float cooldownFraction)
        {
            Autocast = autocast;
            ActiveSeconds = activeSeconds;
            CooldownSeconds = cooldownSeconds;
            CooldownFraction = cooldownFraction;
        }
    }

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
        bool TryGetSprint(int id, out AbilityState state);
        bool TryGetArtilleryBurst(int id, out AbilityState state);
        UnitOrder GetOrder(int id);
        OrderState GetOrderState(int id);
        int QueuedCount(int id);
        int CopyQueue(int id, OrderState[] buffer);
        bool TryGetTrackedUnit(int id, out TrackedUnit unit);
        bool IsAir(int id);
        bool IsLanded(int id);
        bool CanLand(int id);
        float AirSpeed(int id);
        float AltitudeAGL(int id);
        int AirBand(int id);
        float AirPitch(int id);
        float AirRoll(int id);
        PreferredHeight AirPreference(int id);
        bool TryGetAirHoldPoint(int id, out float x, out float z);
        float VisualMountYaw(int id, int slot, float yaw);
        float VisualMountPitch(int id, int slot);
        int QuickestKill(int id, float x, float z, int slot, float now);
        bool TryGetIndirectFireOrder(int id, out float x, out float z, out int target);
        bool TryGetEngagement(int id, out EngageMode mode, out AutoEngageDistance distance, out bool hasDistance);
        bool TryGetPropelledWeaponStatus(int id, int slot, out int rounds, out int capacity, out long? millisecondsUntilReady);
        IReadOnlyList<FiredShot> FiredShots { get; }
    }
}
