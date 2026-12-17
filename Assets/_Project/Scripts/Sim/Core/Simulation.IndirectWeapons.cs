using System;
using System.Collections.Generic;
using System.IO;
using OCP;

namespace Sim.Core
{
    public struct IndirectWeaponSettings
    {
        public long RangeMm, MinCepMm, MaxCepMm, ExponentQ30, AspectQ30;
        public long RapidMs, SustainedMs, ReloadMs;
        public long BurstHeightMm, LethalUm, CasualtyUm;
        public long LaunchSpeedMmPerSecond, ExplosiveYieldGrams;
        public int BlastMhp, FragMhp;
        public bool HighArc;
        internal ExplosionEquations Equations;

        internal IndirectWeaponSettings Prepare()
        {
            if (LethalUm < 0 || BurstHeightMm < 0) throw new ArgumentOutOfRangeException();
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
        public readonly long ExplosiveYieldGrams;
        public float EffectRadiusM => ExplosiveYieldGrams > 0
            ? Math.Max(2f, 7f * MathF.Pow(ExplosiveYieldGrams / 950f, 1f / 3f))
            : Math.Max(2f, LethalUm / 1000000f);
        public readonly IndirectPointMm Origin, Impact;
        public readonly long OriginHeightMm, ImpactHeightMm, ArcHeightMm, FiredAtMs, DurationMs, LethalUm;

        internal IndirectRoundView(ulong id, IndirectFireForecast forecast, IndirectPointMm impact,
            long heightMm, long arcMm, long firedAt, long duration, IndirectWeaponSettings settings)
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
            IsGroundBurst = settings.BurstHeightMm == 0;
            ExplosiveYieldGrams = settings.ExplosiveYieldGrams;
        }
    }

    public sealed partial class Simulation
    {
        private IndirectWeaponState indirectWeapons;

        public ExplosionEquations InstallIndirectWeapon(int id, int slot, IndirectWeaponSettings settings, int capacity)
        {
            if (gameplayTracker == null || Tick != 0 || !gameplayOrders.IsAlive(id) ||
                (uint)slot >= GameplayUnits.MaxSlots)
                throw new InvalidOperationException("Indirect mounts require a registered unit before the first tick.");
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
            gameplayOrders != null && (uint)id < (uint)Capacity && gameplayOrders.saveAmmo[id];

        public int IndirectAmmo(int id, int slot) => indirectWeapons?.Ammo(id, slot) ?? 0;
        public int IndirectAmmoCapacity(int id, int slot) => indirectWeapons?.AmmoCapacity(id, slot) ?? 0;
        public int IndirectLaunchCount => indirectWeapons?.LaunchCount ?? 0;
        public int IndirectImpactCount => indirectWeapons?.ImpactCount ?? 0;
        public IReadOnlyList<IndirectRoundView> IndirectLaunches => indirectWeapons?.Launches ?? Array.Empty<IndirectRoundView>();
        public IReadOnlyList<IndirectRoundView> IndirectImpacts => indirectWeapons?.Impacts ?? Array.Empty<IndirectRoundView>();

        public bool TryForecastIndirectFire(int id, int slot, IndirectPointMm point, long heightMm,
            int target, out IndirectFireForecast forecast)
        {
            forecast = default;
            return indirectWeapons != null && indirectWeapons.Forecast(id, slot, point, heightMm, target, out forecast);
        }

        private sealed class IndirectWeaponState
        {
            private sealed class Mount
            {
                internal IndirectWeaponSettings Settings;
                internal int Capacity, Rounds;
                internal long Next, Last, Window;
                internal bool FiredBefore;

                internal void Spend(long now)
                {
                    Rounds--;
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
                previous = new IndirectPointMm[world.Capacity];
                velocity = new IndirectPointMm[world.Capacity];
                rng = new SimXorShift(unchecked((uint)world.Seed) ^ 0xA531F17Bu);
                Launches = launches.AsReadOnly();
                Impacts = impacts.AsReadOnly();
            }

            internal void Install(int id, int slot, IndirectWeaponSettings settings, int rounds) =>
                mounts[id, slot] = new Mount { Settings = settings, Capacity = rounds, Rounds = rounds };

            internal void Schedule(IndirectPointMm point, IndirectWeaponSettings settings, int tick)
            {
                if (!Inside(point)) throw new ArgumentOutOfRangeException(nameof(point));
                long height = GroundMm(point);
                var forecast = new IndirectFireForecast(point, point, height, height, 0);
                var view = new IndirectRoundView((ulong)++LaunchCount, forecast, point, height, 0, 0,
                    tick * 1000L / SimMath.TickRate, settings);
                inFlight.Add(new Round(view, settings, 0, -1));
            }

            private Mount ReadMount(int id, int slot) =>
                (uint)id < (uint)world.Capacity && (uint)slot < GameplayUnits.MaxSlots ? mounts[id, slot] : null;

            internal int Ammo(int id, int slot) => ReadMount(id, slot)?.Rounds ?? 0;

            internal int AmmoCapacity(int id, int slot) => ReadMount(id, slot)?.Capacity ?? 0;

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
                }
            }

            internal void ReadState(BinaryReader reader)
            {
                rng = new SimXorShift(reader.ReadUInt32());
                LaunchCount = ReadGameplayCount(reader);
                ImpactCount = ReadGameplayCount(reader);
                havePrevious = reader.ReadBoolean();
                for (int id = 0; id < world.Capacity; id++)
                {
                    previous[id] = ReadPoint(reader);
                    velocity[id] = ReadPoint(reader);
                    for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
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
                        mounts[id, slot] = mount;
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
                    var view = new IndirectRoundView(id, forecast, impact, impactHeight, arc, firedAt, duration, settings);
                    inFlight.Add(new Round(view, settings, reader.ReadByte(), reader.ReadInt32()));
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
                    (settings.ExplosiveYieldGrams > 0 ? 4 : 0));
                writer.Write(flags);
                if ((flags & 2) != 0) writer.Write(settings.LaunchSpeedMmPerSecond);
                if ((flags & 4) != 0) writer.Write(settings.ExplosiveYieldGrams);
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
                if ((flags & 2) != 0) settings.LaunchSpeedMmPerSecond = reader.ReadInt64();
                if ((flags & 4) != 0) settings.ExplosiveYieldGrams = reader.ReadInt64();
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
                if (units.IsAlive(target) && !units.IsInside(target) && world.gameplayTracker.SlotOf(target) >= 0)
                {
                    var tracked = world.gameplayTracker.Center(target);
                    heightMm = tracked.Z * 10L;
                    point = SimIndirectTrajectory.Lead(origin, Planar(tracked), velocity[target],
                        settings.RangeMm, settings.HighArc, settings.LaunchSpeedMmPerSecond);
                    correction.TryGetValue((world.team[id], target), out observations);
                }
                long range = SimIndirectTrajectory.RangeMm(origin, point);
                long cep = SimIndirectTrajectory.CepMm(range, settings.RangeMm, settings.MinCepMm, settings.MaxCepMm,
                    settings.ExponentQ30, observations * SimFixed.OneQ30 / 10);
                forecast = new IndirectFireForecast(origin, point, originHeight, heightMm, cep);
                return settings.RangeMm > 0 && range <= settings.RangeMm;
            }

            internal void Step(long now)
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

                bool indexCurrent = false;
                for (int id = 0; id < world.Capacity; id++)
                {
                    if (!units.IsAlive(id) || units.IsRiding(id) || units.AirWeaponsLocked(id)) continue;
                    bool explicitOrder = units.TryGetIndirectFireOrder(id, out float x, out float y, out int orderedTarget);
                    if (!explicitOrder && !units.CanAutoFireAmmo(id)) continue;
                    var point = new IndirectPointMm(Millimeters(x), Millimeters(y));
                    for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    {
                        var mount = mounts[id, slot];
                        if (mount == null || mount.Rounds == 0 || now < mount.Next) continue;
                        int target = orderedTarget;
                        if (!explicitOrder)
                        {
                            if (!indexCurrent)
                            {
                                world.gameplayTracker.Rebuild();
                                indexCurrent = true;
                            }
                            if (!world.gameplayTracker.TryGet(id, out var shooter)) continue;
                            target = units.AcquirePass(id, shooter.x, shooter.z, mount.Settings.RangeMm, false);
                            if (target < 0) continue;
                        }
                        if (Forecast(id, slot, point, 0, target, out var solution))
                            Launch(id, target, mount, solution, now);
                    }
                }
            }

            private void Launch(int id, int target, Mount mount, IndirectFireForecast solution, long now)
            {
                var settings = mount.Settings;
                var impact = SimIndirectTrajectory.Scatter(solution.Origin, solution.Aim,
                    solution.CepMm, settings.AspectQ30, ref rng);
                long elevation = GroundMm(impact) + settings.BurstHeightMm;
                long flightRange = SimIndirectTrajectory.RangeMm(solution.Origin, impact);
                long arc = settings.HighArc ? flightRange * 65 / 100 + 8000L : flightRange * 18 / 100 + 4000L;
                long duration = SimIndirectTrajectory.DurationMs(flightRange, settings.RangeMm, settings.HighArc,
                    settings.LaunchSpeedMmPerSecond);
                mount.Spend(now);
                var view = new IndirectRoundView((ulong)++LaunchCount, solution, impact, elevation, arc, now, duration, settings);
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
                impacts.Add(view);
                if (!Inside(view.Impact)) return;
                var settings = round.Settings;
                var burst = new PointCm(CmFromMm(view.Impact.X), CmFromMm(view.Impact.Y), CmFromMm(view.ImpactHeightMm));
                scene.Resolve(burst, settings.Equations, view.Id, (view.FiredAtMs + view.DurationMs) / 1000f);
            }

            private static IndirectPointMm Planar(PointCm p) => new IndirectPointMm(p.X * 10L, p.Y * 10L);
            private static long Millimeters(float value) => (long)Math.Round(value * 1000d);
            private static int CmFromMm(long value) => (int)((value + Math.Sign(value) * 5L) / 10L);
        }
    }
}
