using System;
using System.Collections.Generic;
using System.IO;
using OCP;

namespace Sim.Core
{
    public struct IndirectWeaponSettings
    {
        public long RangeMm, MinCepMm, MaxCepMm, ExponentQ30, AspectQ30;
        public long RapidMs, SustainedMs, ReloadMs, BurstMs;
        public long BurstHeightMm, LethalUm, CasualtyUm;
        public long LaunchSpeedMmPerSecond, ExplosiveYieldGrams;
        public int BlastMhp, FragMhp, BurstRoundLimit;
        public bool HighArc, CanTargetAir;
        internal ExplosionEquations Equations;

        internal IndirectWeaponSettings Prepare()
        {
            if (LethalUm < 0 || BurstHeightMm < 0) throw new ArgumentOutOfRangeException();
            if (BurstMs > 0 && (SustainedMs <= 0 || ReloadMs != 0 || BurstRoundLimit <= 0))
                throw new ArgumentOutOfRangeException(nameof(BurstMs));
            Equations = new ExplosionEquations(checked((int)((LethalUm + 5000) / 10000)),
                checked((int)((CasualtyUm + 5000) / 10000)), BlastMhp, FragMhp);
            return this;
        }
    }

    public readonly struct IndirectFireForecast
    {
        public readonly IndirectPointMm Origin, Aim;
        public readonly long OriginHeightMm, AimHeightMm, CepMm;

        internal IndirectFireForecast(IndirectPointMm origin, IndirectPointMm aim,
            long originHeightMm, long aimHeightMm, long cepMm)
        {
            Origin = origin;
            Aim = aim;
            OriginHeightMm = originHeightMm;
            AimHeightMm = aimHeightMm;
            CepMm = cepMm;
        }
    }

    public readonly struct IndirectRoundView
    {
        public readonly ulong Id;
        public readonly bool IsGroundBurst;
        public readonly bool IsDud;
        public readonly long ExplosiveYieldGrams;
        public float EffectRadiusM => ExplosiveYieldGrams > 0
            ? Math.Max(2f, 7f * MathF.Pow(ExplosiveYieldGrams / 950f, 1f / 3f))
            : Math.Max(2f, LethalUm / 1000000f);
        public readonly IndirectPointMm Origin, Impact;
        public readonly long OriginHeightMm, ImpactHeightMm, ArcHeightMm, FiredAtMs, DurationMs, LethalUm;

        internal IndirectRoundView(ulong id, IndirectFireForecast forecast, IndirectPointMm impact,
            long heightMm, long arcMm, long firedAt, long duration, IndirectWeaponSettings settings, bool groundBurst,
            bool dud = false)
        {
            Id = id;
            Origin = forecast.Origin;
            OriginHeightMm = forecast.OriginHeightMm;
            Impact = impact;
            ImpactHeightMm = heightMm;
            ArcHeightMm = arcMm;
            FiredAtMs = firedAt;
            DurationMs = duration;
            LethalUm = settings.LethalUm;
            IsGroundBurst = groundBurst;
            ExplosiveYieldGrams = settings.ExplosiveYieldGrams;
            IsDud = dud;
        }

        internal IndirectRoundView MarkDud() => new IndirectRoundView(Id,
            new IndirectFireForecast(Origin, Impact, OriginHeightMm, ImpactHeightMm, 0),
            Impact, ImpactHeightMm, ArcHeightMm, FiredAtMs, DurationMs,
            new IndirectWeaponSettings { LethalUm = LethalUm, ExplosiveYieldGrams = ExplosiveYieldGrams },
            IsGroundBurst, dud: true);
    }

    public sealed partial class Simulation
    {
        private IndirectWeaponState indirectWeapons;

        public ExplosionEquations InstallIndirectWeapon(int id, int slot, IndirectWeaponSettings settings, int capacity)
        {
            if (gameplayTracker == null || !gameplayOrders.IsAlive(id) ||
                (uint)slot >= GameplayUnits.MaxSlots)
                throw new InvalidOperationException("Indirect mounts require a registered unit.");
            // Fresh mounts arm on any tick (reinforcement guns start Ready);
            // re-installing a live mount after the start would silently reset
            // its ammo and cooldown, so that stays construction-only.
            if (Tick != 0 && indirectWeapons != null && indirectWeapons.HasMount(id, slot))
                throw new InvalidOperationException("Indirect mounts cannot be re-installed after the first tick.");
            settings = settings.Prepare();
            indirectWeapons ??= new IndirectWeaponState(this);
            indirectWeapons.Install(id, slot, settings, Math.Max(0, capacity));
            return settings.Equations;
        }

        // Scenario setup only. Use the normal in-flight queue, checkpoint and impact path
        // without inventing a launcher or adding a delivery mode to player orders.
        public void ScheduleGroundImpact(IndirectWeaponSettings settings, int xCm, int yCm, int tick)
        {
            if (Tick != 0 || gameplayOrders == null || tick <= 0 || settings.BurstHeightMm != 0)
                throw new InvalidOperationException("Ground fixtures require a fresh match and a positive impact tick.");
            settings = settings.Prepare();
            indirectWeapons ??= new IndirectWeaponState(this);
            indirectWeapons.Schedule(new IndirectPointMm(xCm * 10L, yCm * 10L), settings, tick);
        }

        public bool HasLimitedAmmo(int id)
        {
            if (indirectWeapons == null) return false;
            for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                if (IndirectAmmoCapacity(id, slot) > 0) return true;
            return false;
        }

        public bool SavesAmmo(int id) =>
            HasLimitedAmmo(id) && !gameplayOrders.engageAny[id];

        public int IndirectAmmo(int id, int slot) => indirectWeapons?.Ammo(id, slot) ?? 0;
        public int IndirectAmmoCapacity(int id, int slot) => indirectWeapons?.AmmoCapacity(id, slot) ?? 0;

        internal bool TryGetCookoffCharge(int id, out IndirectWeaponSettings settings)
        {
            settings = default;
            return indirectWeapons != null && indirectWeapons.TryGetLargestLoadedMount(id, out settings);
        }

        public bool TryGetPropelledWeaponStatus(int id, int slot, out int rounds, out int capacity,
            out long? millisecondsUntilReady)
        {
            rounds = capacity = 0;
            millisecondsUntilReady = null;
            if (gameplayOrders == null || !gameplayOrders.IsAlive(id) || (uint)slot >= GameplayUnits.MaxSlots)
                return false;
            if (slot == 0 && gameplayOrders.IsDetonating(id))
            {
                rounds = capacity = 1;
                if (!gameplayOrders.WeaponBroken(id, slot))
                    millisecondsUntilReady = 0L;
                return true;
            }
            return indirectWeapons != null && indirectWeapons.TryGetMountStatus(id, slot,
                checked((long)Tick * (1000 / SimMath.TickRate)), out rounds, out capacity, out millisecondsUntilReady);
        }

        public int IndirectLaunchCount => indirectWeapons?.LaunchCount ?? 0;
        public int IndirectImpactCount => indirectWeapons?.ImpactCount ?? 0;
        public IReadOnlyList<IndirectRoundView> IndirectLaunches => indirectWeapons?.Launches ?? Array.Empty<IndirectRoundView>();
        public IReadOnlyList<IndirectRoundView> IndirectImpacts => indirectWeapons?.Impacts ?? Array.Empty<IndirectRoundView>();

        // Read the retained target without running acquisition from the render loop.
        public bool TryReadIndirectAim(int id, int slot, out IndirectFireForecast forecast)
        {
            forecast = default;
            return indirectWeapons != null && indirectWeapons.HasMount(id, slot) &&
                gameplayOrders.TryReadPropelledAim(id, slot, out var point, out int target) &&
                indirectWeapons.Forecast(id, slot, point, 0, target, out forecast);
        }

        public bool TryForecastIndirectFire(int id, int slot, IndirectPointMm point, long heightMm,
            int target, out IndirectFireForecast forecast)
        {
            forecast = default;
            return indirectWeapons != null && indirectWeapons.Forecast(id, slot, point, heightMm, target, out forecast);
        }

        private sealed class IndirectWeaponState
        {
            private const long BurstDurationMs = 30000L;
            private const long BurstCooldownMs = 300000L;

            private struct BurstControl
            {
                internal long ReadyAt;
                internal bool AutocastOff;

                internal long ActivatedAt => ReadyAt - BurstCooldownMs;
                internal long ActiveUntil => ReadyAt - (BurstCooldownMs - BurstDurationMs);

                internal bool TryStart(long now)
                {
                    if (now < ReadyAt) return false;
                    ReadyAt = now + BurstCooldownMs;
                    return true;
                }
            }

            private sealed class Mount
            {
                internal IndirectWeaponSettings Settings;
                internal int Capacity, Rounds, BurstRoundsSpent;
                internal long Next, Last, Window;
                internal bool FiredBefore;

                internal bool SupportsBurst => Settings.BurstMs > 0;

                internal bool Ready(long now, in BurstControl burst) => now >= ReadyAt(now, burst);

                internal long ReadyAt(long now, in BurstControl burst)
                {
                    if (!SupportsBurst) return Next;
                    if (!FiredBefore) return now;
                    long sustainedDue = Last + Settings.SustainedMs;
                    if (now >= burst.ActiveUntil) return sustainedDue;
                    int spent = RoundsSpentIn(burst);
                    long due = spent > 0 ? Next : Last + Settings.BurstMs;
                    // If this Burst has no shot left, the sustained cadence resumes when it ends.
                    return spent < Settings.BurstRoundLimit && due < burst.ActiveUntil
                        ? due : Math.Max(burst.ActiveUntil, sustainedDue);
                }

                private int RoundsSpentIn(in BurstControl burst) => Last >= burst.ActivatedAt ? BurstRoundsSpent : 0;

                internal void Spend(long now, in BurstControl burst)
                {
                    Rounds--;
                    if (SupportsBurst)
                    {
                        if (now < burst.ActiveUntil)
                        {
                            // Keep fractional-tick cadence during continuous fire and rebase after a pause.
                            int spent = RoundsSpentIn(burst);
                            bool onSchedule = spent > 0 && now - Next < 1000 / SimMath.TickRate;
                            Next = (onSchedule ? Next : now) + Settings.BurstMs;
                            BurstRoundsSpent = spent + 1;
                        }
                        else BurstRoundsSpent = 0;
                        Last = now;
                        FiredBefore = true;
                        return;
                    }
                    if (!FiredBefore || now - Last >= 60000L) Window = now;
                    Last = now;
                    FiredBefore = true;
                    long delay = Settings.ReloadMs > 0 ? Settings.ReloadMs :
                        now - Window + Settings.RapidMs < 60000L ? Settings.RapidMs :
                        Math.Max(Settings.RapidMs, Settings.SustainedMs);
                    Next = now + delay;
                }
            }

            private readonly struct Round
            {
                internal readonly IndirectRoundView View;
                internal readonly IndirectWeaponSettings Settings;
                internal readonly byte Team;
                internal readonly int Target;

                internal Round(IndirectRoundView view, IndirectWeaponSettings settings, byte team, int target)
                {
                    View = view;
                    Settings = settings;
                    Team = team;
                    Target = target;
                }
            }

            private readonly Simulation world;
            private readonly GameplayUnits units;
            private readonly ITerrainQueries map;
            private readonly SimTerrainQueries nativeMap;
            private readonly ExplosionScene scene;
            private readonly Mount[,] mounts;
            private readonly BurstControl[] burstControls;
            private readonly IndirectPointMm[] previous, velocity;
            private readonly Dictionary<(byte Team, int Target), int> correction = new Dictionary<(byte, int), int>();
            private readonly List<Round> inFlight = new List<Round>();
            private readonly List<IndirectRoundView> launches = new List<IndirectRoundView>();
            private readonly List<IndirectRoundView> impacts = new List<IndirectRoundView>();
            private SimXorShift rng;
            private bool havePrevious;

            internal int LaunchCount { get; private set; }
            internal int ImpactCount { get; private set; }
            internal IReadOnlyList<IndirectRoundView> Launches { get; }
            internal IReadOnlyList<IndirectRoundView> Impacts { get; }

            internal IndirectWeaponState(Simulation world)
            {
                this.world = world;
                units = world.gameplayOrders;
                map = units.terrain;
                nativeMap = map as SimTerrainQueries;
                scene = new ExplosionScene(world, map);
                mounts = new Mount[world.Capacity, GameplayUnits.MaxSlots];
                burstControls = new BurstControl[world.Capacity];
                previous = new IndirectPointMm[world.Capacity];
                velocity = new IndirectPointMm[world.Capacity];
                rng = new SimXorShift(unchecked((uint)world.Seed) ^ 0xA531F17Bu);
                Launches = launches.AsReadOnly();
                Impacts = impacts.AsReadOnly();
            }

            internal void Install(int id, int slot, IndirectWeaponSettings settings, int rounds) =>
                mounts[id, slot] = new Mount { Settings = settings, Capacity = rounds, Rounds = rounds };

            internal void ResetForSpawn(int id, bool reused, PointCm position)
            {
                previous[id] = Planar(position);
                velocity[id] = default;
                if (!reused) return;

                for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    mounts[id, slot] = null;
                burstControls[id] = default;
                for (int team = 0; team < byte.MaxValue && correction.Count > 0; team++)
                    correction.Remove(((byte)team, id));
                for (int i = 0; i < inFlight.Count; i++)
                {
                    var round = inFlight[i];
                    if (round.Target == id)
                        inFlight[i] = new Round(round.View, round.Settings, round.Team, -1);
                }
            }

            internal void Schedule(IndirectPointMm point, IndirectWeaponSettings settings, int tick)
            {
                if (!Inside(point)) throw new ArgumentOutOfRangeException(nameof(point));
                long height = GroundMm(point);
                var forecast = new IndirectFireForecast(point, point, height, height, 0);
                var view = new IndirectRoundView((ulong)++LaunchCount, forecast, point, height, 0, 0,
                    tick * 1000L / SimMath.TickRate, settings, groundBurst: true);
                inFlight.Add(new Round(view, settings, 0, -1));
            }

            private Mount ReadMount(int id, int slot) =>
                (uint)id < (uint)world.Capacity && (uint)slot < GameplayUnits.MaxSlots ? mounts[id, slot] : null;

            internal bool HasMount(int id, int slot) => ReadMount(id, slot) != null;

            internal bool IsReady(int id, int slot, long nowMs)
            {
                var mount = ReadMount(id, slot);
                return mount != null && mount.Rounds != 0 && mount.Ready(nowMs, burstControls[id]);
            }

            internal bool HasWeapon(int id, bool airTargetOnly = false)
            {
                for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                {
                    var mount = ReadMount(id, slot);
                    if (mount != null && (!airTargetOnly || mount.Settings.CanTargetAir))
                        return true;
                }
                return false;
            }

            internal bool HasAttackMoveTarget(int id, TrackedUnit shooter)
            {
                int slot = units.PrimarySlot(id);
                var mount = ReadMount(id, slot);
                return mount != null && mount.Rounds != 0 &&
                    AcquireTarget(id, shooter, slot, mount.Settings, explicitAttackMove: true) != -1;
            }

            private int AcquireTarget(int id, TrackedUnit shooter, int slot, IndirectWeaponSettings settings, bool explicitAttackMove)
            {
                long range = settings.RangeMm;
                if (!explicitAttackMove && !units.IsAir(id) && HasMount(id, units.PrimarySlot(id)))
                    range = units.autoEngageDistance[id] switch
                    {
                        AutoEngageDistance.Half => range / 2,
                        AutoEngageDistance.ThreeQuarters => range * 3 / 4,
                        _ => range
                    };
                return units.RetainPropelled(id, shooter, slot, range, settings.CanTargetAir);
            }

            internal long MountRangeMm(int id, int slot) => ReadMount(id, slot)?.Settings.RangeMm ?? 0;

            internal int Ammo(int id, int slot) => ReadMount(id, slot)?.Rounds ?? 0;

            internal int AmmoCapacity(int id, int slot) => ReadMount(id, slot)?.Capacity ?? 0;

            // F-049 cookoff: the largest currently loaded explosive on the
            // unit. Largest means widest casualty radius, breaking ties by
            // lethal radius then combined damage. Mounts with no rounds left
            // never cook off.
            internal bool TryGetLargestLoadedMount(int id, out IndirectWeaponSettings settings)
            {
                settings = default;
                bool found = false;
                for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                {
                    var mount = ReadMount(id, slot);
                    if (mount == null || mount.Rounds == 0) continue;
                    var candidate = mount.Settings;
                    if (!found || Larger(candidate, settings))
                    {
                        settings = candidate;
                        found = true;
                    }
                }
                return found;
            }

            static bool Larger(IndirectWeaponSettings candidate, IndirectWeaponSettings current)
            {
                if (candidate.CasualtyUm != current.CasualtyUm)
                    return candidate.CasualtyUm > current.CasualtyUm;
                if (candidate.LethalUm != current.LethalUm)
                    return candidate.LethalUm > current.LethalUm;
                return candidate.BlastMhp + candidate.FragMhp > current.BlastMhp + current.FragMhp;
            }

            internal bool TryGetMountStatus(int id, int slot, long now, out int rounds, out int capacity,
                out long? millisecondsUntilReady)
            {
                var mount = ReadMount(id, slot);
                rounds = mount?.Rounds ?? 0;
                capacity = mount?.Capacity ?? 0;
                millisecondsUntilReady = null;
                if (mount == null) return false;
                if (rounds > 0 && !units.WeaponBroken(id, slot))
                    millisecondsUntilReady = Math.Max(0L, mount.ReadyAt(now, burstControls[id]) - now);
                return true;
            }

            private bool HasBurstWeapon(int id)
            {
                for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    if (mounts[id, slot]?.SupportsBurst == true) return true;
                return false;
            }

            internal bool TryStartBurst(int id, long now) => HasBurstWeapon(id) && burstControls[id].TryStart(now);

            internal bool SetBurstAutocast(int id, bool enabled)
            {
                if (!HasBurstWeapon(id)) return false;
                burstControls[id].AutocastOff = !enabled;
                return true;
            }

            internal bool TryGetBurst(int id, long now, out AbilityState state)
            {
                state = default;
                if (!HasBurstWeapon(id)) return false;
                var burst = burstControls[id];
                long remaining = Math.Max(0L, burst.ReadyAt - now);
                state = new AbilityState(!burst.AutocastOff, Math.Max(0L, burst.ActiveUntil - now) / 1000f,
                    remaining / 1000f, remaining / (float)BurstCooldownMs);
                return true;
            }

            internal void WriteState(BinaryWriter writer)
            {
                writer.Write(rng.State);
                writer.Write(LaunchCount);
                writer.Write(ImpactCount);
                writer.Write(havePrevious);
                for (int id = 0; id < world.Capacity; id++)
                {
                    WritePoint(writer, previous[id]);
                    WritePoint(writer, velocity[id]);
                    for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    {
                        var mount = mounts[id, slot];
                        writer.Write(mount != null);
                        if (mount == null) continue;
                        WriteSettings(writer, mount.Settings);
                        writer.Write(mount.Capacity);
                        writer.Write(mount.Rounds);
                        writer.Write(mount.Next);
                        writer.Write(mount.Last);
                        writer.Write(mount.Window);
                        writer.Write(mount.FiredBefore);
                        if (mount.SupportsBurst) writer.Write(mount.BurstRoundsSpent);
                    }
                    if (HasBurstWeapon(id))
                    {
                        writer.Write(burstControls[id].ReadyAt);
                        writer.Write(burstControls[id].AutocastOff);
                    }
                }
                var keys = new List<(byte Team, int Target)>(correction.Keys);
                keys.Sort();
                writer.Write(keys.Count);
                foreach (var key in keys)
                {
                    writer.Write(key.Team);
                    writer.Write(key.Target);
                    writer.Write(correction[key]);
                }
                writer.Write(inFlight.Count);
                foreach (var round in inFlight)
                {
                    var view = round.View;
                    writer.Write(view.Id);
                    WritePoint(writer, view.Origin);
                    WritePoint(writer, view.Impact);
                    writer.Write(view.OriginHeightMm);
                    writer.Write(view.ImpactHeightMm);
                    writer.Write(view.ArcHeightMm);
                    writer.Write(view.FiredAtMs);
                    writer.Write(view.DurationMs);
                    WriteSettings(writer, round.Settings);
                    writer.Write(round.Team);
                    writer.Write(round.Target);
                    writer.Write(view.IsGroundBurst);
                }
            }

            internal void ReadState(BinaryReader reader, uint schema)
            {
                bool hasBurstControl = schema >= BurstCheckpointSchema;
                rng = new SimXorShift(reader.ReadUInt32());
                LaunchCount = ReadGameplayCount(reader);
                ImpactCount = ReadGameplayCount(reader);
                havePrevious = reader.ReadBoolean();
                for (int id = 0; id < world.Capacity; id++)
                {
                    previous[id] = ReadPoint(reader);
                    velocity[id] = ReadPoint(reader);
                    int slots = schema >= MountMemoryCheckpointSchema ? GameplayUnits.MaxSlots : 3;
                    for (int slot = 0; slot < slots; slot++)
                    {
                        if (!reader.ReadBoolean()) continue;
                        var mount = new Mount
                        {
                            Settings = ReadSettings(reader),
                            Capacity = ReadGameplayCount(reader),
                            Rounds = ReadGameplayCount(reader),
                            Next = reader.ReadInt64(),
                            Last = reader.ReadInt64(),
                            Window = reader.ReadInt64(),
                            FiredBefore = reader.ReadBoolean()
                        };
                        if (mount.Rounds > mount.Capacity) throw new InvalidDataException("Indirect ammo exceeds capacity.");
                        if (hasBurstControl && mount.SupportsBurst)
                        {
                            mount.BurstRoundsSpent = ReadGameplayCount(reader);
                            if (mount.BurstRoundsSpent > mount.Settings.BurstRoundLimit)
                                throw new InvalidDataException("Indirect launches exceed the Burst limit.");
                        }
                        mounts[id, slot] = mount;
                    }
                    if (hasBurstControl && HasBurstWeapon(id))
                    {
                        burstControls[id].ReadyAt = reader.ReadInt64();
                        burstControls[id].AutocastOff = reader.ReadBoolean();
                    }
                }
                int keys = ReadGameplayCount(reader);
                for (int i = 0; i < keys; i++)
                    correction.Add((reader.ReadByte(), reader.ReadInt32()), ReadGameplayCount(reader));
                int rounds = ReadGameplayCount(reader);
                for (int i = 0; i < rounds; i++)
                {
                    ulong id = reader.ReadUInt64();
                    var origin = ReadPoint(reader);
                    var impact = ReadPoint(reader);
                    var forecast = new IndirectFireForecast(origin, default, reader.ReadInt64(), 0, 0);
                    long impactHeight = reader.ReadInt64(), arc = reader.ReadInt64();
                    long firedAt = reader.ReadInt64(), duration = reader.ReadInt64();
                    var settings = ReadSettings(reader);
                    byte team = reader.ReadByte();
                    int target = reader.ReadInt32();
                    bool groundBurst = schema >= PropelledCheckpointSchema ? reader.ReadBoolean() : settings.BurstHeightMm == 0;
                    var view = new IndirectRoundView(id, forecast, impact, impactHeight, arc, firedAt, duration, settings, groundBurst);
                    inFlight.Add(new Round(view, settings, team, target));
                }
            }

            private static void WritePoint(BinaryWriter writer, IndirectPointMm point)
            {
                writer.Write(point.X);
                writer.Write(point.Y);
            }

            private static IndirectPointMm ReadPoint(BinaryReader reader) => new IndirectPointMm(reader.ReadInt64(), reader.ReadInt64());

            private static void WriteSettings(BinaryWriter writer, IndirectWeaponSettings settings)
            {
                writer.Write(settings.RangeMm);
                writer.Write(settings.MinCepMm);
                writer.Write(settings.MaxCepMm);
                writer.Write(settings.ExponentQ30);
                writer.Write(settings.AspectQ30);
                writer.Write(settings.RapidMs);
                writer.Write(settings.SustainedMs);
                writer.Write(settings.ReloadMs);
                writer.Write(settings.BurstHeightMm);
                writer.Write(settings.LethalUm);
                writer.Write(settings.CasualtyUm);
                writer.Write(settings.BlastMhp);
                writer.Write(settings.FragMhp);
                // The low bit matches the original high-arc boolean in older saves.
                byte flags = (byte)((settings.HighArc ? 1 : 0) |
                    (settings.LaunchSpeedMmPerSecond > 0 ? 2 : 0) |
                    (settings.ExplosiveYieldGrams > 0 ? 4 : 0) |
                    (settings.BurstMs > 0 ? 8 : 0) |
                    (settings.CanTargetAir ? 16 : 0));
                writer.Write(flags);
                if ((flags & 2) != 0) writer.Write(settings.LaunchSpeedMmPerSecond);
                if ((flags & 4) != 0) writer.Write(settings.ExplosiveYieldGrams);
                if ((flags & 8) != 0)
                {
                    writer.Write(settings.BurstMs);
                    writer.Write(settings.BurstRoundLimit);
                }
            }

            private static IndirectWeaponSettings ReadSettings(BinaryReader reader)
            {
                var settings = new IndirectWeaponSettings
                {
                    RangeMm = reader.ReadInt64(),
                    MinCepMm = reader.ReadInt64(),
                    MaxCepMm = reader.ReadInt64(),
                    ExponentQ30 = reader.ReadInt64(),
                    AspectQ30 = reader.ReadInt64(),
                    RapidMs = reader.ReadInt64(),
                    SustainedMs = reader.ReadInt64(),
                    ReloadMs = reader.ReadInt64(),
                    BurstHeightMm = reader.ReadInt64(),
                    LethalUm = reader.ReadInt64(),
                    CasualtyUm = reader.ReadInt64(),
                    BlastMhp = reader.ReadInt32(),
                    FragMhp = reader.ReadInt32()
                };
                byte flags = reader.ReadByte();
                settings.HighArc = (flags & 1) != 0;
                settings.CanTargetAir = (flags & 16) != 0;
                if ((flags & 2) != 0) settings.LaunchSpeedMmPerSecond = reader.ReadInt64();
                if ((flags & 4) != 0) settings.ExplosiveYieldGrams = reader.ReadInt64();
                if ((flags & 8) != 0)
                {
                    settings.BurstMs = reader.ReadInt64();
                    settings.BurstRoundLimit = ReadGameplayCount(reader);
                }
                return settings.Prepare();
            }

            internal bool Forecast(int id, int slot, IndirectPointMm point, long heightMm,
                int target, out IndirectFireForecast forecast)
            {
                forecast = default;
                var mount = ReadMount(id, slot);
                if (mount == null || world.gameplayTracker.SlotOf(id) < 0) return false;
                var settings = mount.Settings;
                PointCm shooter = world.gameplayTracker.Center(id);
                var origin = Planar(shooter);
                long originHeight = shooter.Z * 10L + units.heightUm[id] / 1000L;
                int observations = 0;
                bool trackedTarget = units.IsAlive(target) && !units.IsInside(target) &&
                    world.gameplayTracker.SlotOf(target) >= 0;
                if (trackedTarget)
                {
                    var tracked = world.gameplayTracker.Center(target);
                    heightMm = tracked.Z * 10L;
                    if (units.IsAir(target))
                        heightMm += Millimeters(units.TopHeightM(target)) / 2;
                    point = SimIndirectTrajectory.Lead(origin, Planar(tracked), velocity[target],
                        settings.RangeMm, settings.HighArc, settings.LaunchSpeedMmPerSecond);
                    correction.TryGetValue((world.team[id], target), out observations);
                }
                long range = SimIndirectTrajectory.RangeMm(origin, point);
                long cep = SimIndirectTrajectory.CepMm(range, settings.RangeMm, settings.MinCepMm, settings.MaxCepMm,
                    settings.ExponentQ30, observations * SimFixed.OneQ30 / 10);
                forecast = new IndirectFireForecast(origin, point, originHeight, heightMm, cep);
                bool legalTarget = target < 0 || trackedTarget && (settings.CanTargetAir || !units.IsAircraftTarget(target));
                return legalTarget && settings.RangeMm > 0 && range <= settings.RangeMm;
            }

            internal void Step(long now, ref long timingStart)
            {
                launches.Clear();
                impacts.Clear();
                for (int i = 0; i < world.Count; i++)
                {
                    int id = world.active[i];
                    var point = Planar(world.gameplayTracker.Center(id));
                    if (havePrevious)
                        velocity[id] = new IndirectPointMm((point.X - previous[id].X) * SimMath.TickRate,
                            (point.Y - previous[id].Y) * SimMath.TickRate);
                    previous[id] = point;
                }
                havePrevious = true;
                RecordPhase(ref timingStart, ref world.gameplayTickTimings.IndirectTracking);

                for (int i = 0; i < inFlight.Count;)
                {
                    var round = inFlight[i];
                    if (now < round.View.FiredAtMs + round.View.DurationMs)
                    {
                        i++;
                        continue;
                    }
                    inFlight.RemoveAt(i);
                    ImpactCount++;
                    Impact(round);
                }
                RecordPhase(ref timingStart, ref world.gameplayTickTimings.IndirectImpacts);

                bool indexCurrent = false;
                for (int id = 0; id < world.Capacity; id++)
                {
                    if (!units.IsAlive(id) || units.IsRiding(id) || units.AirWeaponsLocked(id) ||
                        units.Sprinting(id, now / 1000f)) continue;
                    bool explicitOrder = units.TryGetIndirectFireOrder(id, out float x, out float y, out int orderedTarget);
                    if (!explicitOrder && !units.CanAcquireIndirectTarget(id)) continue;
                    var order = units.GetOrder(id);
                    if (order == UnitOrder.Idle && !units.IdleWeaponCheckDue(id)) continue;
                    bool attackMove = order == UnitOrder.AttackMove;
                    ref var burst = ref burstControls[id];
                    for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    {
                        var mount = mounts[id, slot];
                        if (mount == null || mount.Rounds == 0 ||
                            units.WeaponBroken(id, slot)) continue;
                        bool ready = mount.Ready(now, burst);
                        if (order != UnitOrder.Idle && !ready && (explicitOrder ||
                            (((long)world.Tick + id * 31L + slot) & 3) != 0)) continue;
                        var point = new IndirectPointMm(Millimeters(x), Millimeters(y));
                        int target = orderedTarget;
                        if (!explicitOrder)
                        {
                            if (!indexCurrent)
                            {
                                world.gameplayTracker.Rebuild();
                                indexCurrent = true;
                            }
                            if (!world.gameplayTracker.TryGet(id, out var shooter)) continue;
                            target = AcquireTarget(id, shooter, slot, mount.Settings, attackMove);
                            if (target == -1) continue;
                            if (target == GameplayUnits.BuildingAim)
                            {
                                point = units.PropelledBuildingPoint(id, slot);
                                target = -1;
                            }
                        }
                        if (ready && Forecast(id, slot, point, 0, target, out var solution))
                        {
                            if (mount.SupportsBurst && !burst.AutocastOff)
                                burst.TryStart(now);
                            Launch(id, target, mount, solution, now, burst);
                        }
                    }
                }
                RecordPhase(ref timingStart, ref world.gameplayTickTimings.IndirectFire);
            }

            private void Launch(int id, int target, Mount mount, IndirectFireForecast solution, long now, in BurstControl burst)
            {
                var settings = mount.Settings;
                var impact = SimIndirectTrajectory.Scatter(solution.Origin, solution.Aim,
                    solution.CepMm, settings.AspectQ30, ref rng);
                long surface = GroundMm(impact);
                bool airTarget = units.IsAlive(target) && units.IsAir(target) && !units.IsLanded(target);
                long elevation = (airTarget ? Math.Max(surface, solution.AimHeightMm) : surface) + settings.BurstHeightMm;
                long flightRange = SimIndirectTrajectory.RangeMm(solution.Origin, impact);
                long arc = settings.HighArc ? flightRange * 65 / 100 + 8000L : flightRange * 18 / 100 + 4000L;
                long duration = SimIndirectTrajectory.DurationMs(flightRange, settings.RangeMm, settings.HighArc,
                    settings.LaunchSpeedMmPerSecond);
                mount.Spend(now, burst);
                var view = new IndirectRoundView((ulong)++LaunchCount, solution, impact, elevation, arc,
                    now, duration, settings, !airTarget && settings.BurstHeightMm == 0);
                inFlight.Add(new Round(view, settings, world.team[id], target));
                launches.Add(view);
            }

            private long GroundMm(IndirectPointMm impact)
            {
                if (!Inside(impact)) return 0;
                return nativeMap != null
                    ? world.GetSurface((int)(impact.X / 10), (int)(impact.Y / 10)).ElevationCm * 10L
                    : map.HeightAt((int)(impact.X / 1000), (int)(impact.Y / 1000)) * 1000L;
            }

            private bool Inside(IndirectPointMm p) =>
                p.X >= 0 && p.Y >= 0 && p.X < map.Width * 1000L && p.Y < map.Height * 1000L;

            private void Impact(Round round)
            {
                if (units.IsAlive(round.Target))
                {
                    var key = (round.Team, round.Target);
                    correction.TryGetValue(key, out int observations);
                    correction[key] = Math.Min(observations + 1, 6);
                }
                var view = round.View;
                // F-049: the global dud roll happens at impact. A dud is
                // deleted without effect but still counts as an impact.
                bool dud = RollExplosiveDud(world.Seed, IndirectDudScope(view.Id));
                if (dud)
                    world.LogDud((view.FiredAtMs + view.DurationMs) / (1000 / SimMath.TickRate), DudCause.Indirect, round.Target, view.Id);
                impacts.Add(dud ? view.MarkDud() : view);
                if (dud || !Inside(view.Impact)) return;
                var settings = round.Settings;
                var burst = new PointCm(CmFromMm(view.Impact.X), CmFromMm(view.Impact.Y), CmFromMm(view.ImpactHeightMm));
                scene.Resolve(burst, settings.Equations, view.Id, (view.FiredAtMs + view.DurationMs) / 1000f, dud: false);
            }

            private static IndirectPointMm Planar(PointCm p) => new IndirectPointMm(p.X * 10L, p.Y * 10L);
            private static long Millimeters(float value) => (long)Math.Round(value * 1000d);
            private static int CmFromMm(long value) => (int)((value + Math.Sign(value) * 5L) / 10L);
        }
    }
}
