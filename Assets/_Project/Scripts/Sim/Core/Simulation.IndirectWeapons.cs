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
        public long BurstHeightMm, LethalUm, CasualtyUm, CraterUm;
        public int CasualtyDamage, MaxDamage;
        public bool HighArc, PurePressure;
        public SimBurstProfile Profile;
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
        public readonly IndirectPointMm Origin, Impact;
        public readonly long OriginHeightMm, ImpactHeightMm, ArcHeightMm, FiredAtMs, DurationMs, LethalUm;

        internal IndirectRoundView(ulong id, IndirectFireForecast forecast, IndirectPointMm impact,
            long heightMm, long arcMm, long firedAt, long duration, long lethalUm)
        {
            Id = id;
            Origin = forecast.Origin;
            OriginHeightMm = forecast.OriginHeightMm;
            Impact = impact;
            ImpactHeightMm = heightMm;
            ArcHeightMm = arcMm;
            FiredAtMs = firedAt;
            DurationMs = duration;
            LethalUm = lethalUm;
        }
    }

    public sealed partial class Simulation
    {
        private IndirectWeaponState indirectWeapons;

        public void InstallIndirectWeapon(int id, int slot, IndirectWeaponSettings settings, int capacity)
        {
            if (gameplayTracker == null || Tick != 0 || !gameplayOrders.IsAlive(id) ||
                (uint)slot >= GameplayUnits.MaxSlots)
                throw new InvalidOperationException("Indirect mounts require a registered unit before the first tick.");
            indirectWeapons ??= new IndirectWeaponState(this);
            indirectWeapons.Install(id, slot, settings, Math.Max(0, capacity));
        }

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
            private readonly IExplosionTerrain cover;
            private readonly Func<PointCm, PointCm, int, int> obstruction;
            private readonly Mount[,] mounts;
            private readonly IndirectPointMm[] previous, velocity;
            private readonly Dictionary<(byte Team, int Target), int> correction = new Dictionary<(byte, int), int>();
            private readonly List<Round> inFlight = new List<Round>();
            private readonly List<IndirectRoundView> launches = new List<IndirectRoundView>();
            private readonly List<IndirectRoundView> impacts = new List<IndirectRoundView>();
            private readonly List<uint> candidates = new List<uint>();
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
                if (nativeMap != null)
                    obstruction = nativeMap.Rays.ObstructionCm;
                else
                {
                    cover = (IExplosionTerrain)map;
                    obstruction = LegacyObstruction;
                }
                mounts = new Mount[world.Capacity, GameplayUnits.MaxSlots];
                previous = new IndirectPointMm[world.Capacity];
                velocity = new IndirectPointMm[world.Capacity];
                rng = new SimXorShift(unchecked((uint)world.Seed) ^ 0xA531F17Bu);
                Launches = launches.AsReadOnly();
                Impacts = impacts.AsReadOnly();
            }

            internal void Install(int id, int slot, IndirectWeaponSettings settings, int rounds) =>
                mounts[id, slot] = new Mount { Settings = settings, Capacity = rounds, Rounds = rounds };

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
                    var view = new IndirectRoundView(id, forecast, impact, impactHeight, arc, firedAt, duration, settings.LethalUm);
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
                writer.Write(settings.CraterUm);
                writer.Write(settings.CasualtyDamage);
                writer.Write(settings.MaxDamage);
                writer.Write(settings.HighArc);
                writer.Write(settings.PurePressure);
                writer.Write((byte)settings.Profile);
            }

            private static IndirectWeaponSettings ReadSettings(BinaryReader reader) => new IndirectWeaponSettings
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
                CraterUm = reader.ReadInt64(),
                CasualtyDamage = reader.ReadInt32(),
                MaxDamage = reader.ReadInt32(),
                HighArc = reader.ReadBoolean(),
                PurePressure = reader.ReadBoolean(),
                Profile = (SimBurstProfile)reader.ReadByte()
            };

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
                    point = SimIndirectTrajectory.Lead(origin, Planar(tracked), velocity[target], settings.RangeMm, settings.HighArc);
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

                for (int id = 0; id < world.Capacity; id++)
                {
                    if (!units.IsAlive(id) || units.IsRiding(id) ||
                        !units.TryGetIndirectFireOrder(id, out float x, out float y, out int target)) continue;
                    var point = new IndirectPointMm(Millimeters(x), Millimeters(y));
                    for (int slot = 0; slot < GameplayUnits.MaxSlots; slot++)
                    {
                        var mount = mounts[id, slot];
                        if (mount == null || mount.Rounds == 0 || now < mount.Next ||
                            !Forecast(id, slot, point, 0, target, out var solution)) continue;
                        Launch(id, target, mount, solution, now);
                    }
                }
            }

            private void Launch(int id, int target, Mount mount, IndirectFireForecast solution, long now)
            {
                var settings = mount.Settings;
                long range = SimIndirectTrajectory.RangeMm(solution.Origin, solution.Aim);
                var impact = SimIndirectTrajectory.Scatter(solution.Origin, solution.Aim,
                    solution.CepMm, settings.AspectQ30, ref rng);
                long elevation = GroundMm(impact) + settings.BurstHeightMm;
                long arc = settings.HighArc ? range * 65 / 100 + 8000L : range * 18 / 100 + 4000L;
                long duration = SimIndirectTrajectory.DurationMs(range, settings.RangeMm, settings.HighArc);
                mount.Spend(now);
                var view = new IndirectRoundView((ulong)++LaunchCount, solution, impact, elevation, arc, now, duration, settings.LethalUm);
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
                int reach = (int)((Math.Max(settings.CraterUm, settings.CasualtyUm) * 4L + 9999L) / 10000L);
                world.QueryUnits(new BoundsCm(burst.X - reach, burst.Y - reach, burst.X + reach, burst.Y + reach),
                    candidates, out _);
                int maximum = nativeMap != null ? nativeMap.Rays.MaximumElevationCm : (int)Math.Ceiling(cover.MaximumElevationM * 100d);
                foreach (uint key in candidates)
                {
                    int id = (int)key;
                    if (!units.IsAlive(id) || units.IsInside(id)) continue;
                    PointCm feet = world.gameplayTracker.Center(id);
                    long distance = SimIndirectTrajectory.RangeMm(view.Impact, Planar(feet)) * 1000L;
                    if (distance > reach * 10000L + (long)Math.Ceiling(units.radius[id] * 1000000d)) continue;
                    long yawUdeg = world.yaw[id] * 360000000L / 65536L;
                    SimDirectAim.SinCosFull(SimDirectFire.WrapUdeg(yawUdeg), out long sin, out long cos);
                    var exposure = units.IsExteriorRider(id) || distance <= settings.CraterUm
                        ? SimExplosionExposure.Open
                        : SimExplosionExposure.Sample(burst, feet, CmFromMm(units.heightUm[id] / 1000L),
                            CmFromMm(2 * units.hitboxHalfWidthMm[id]), CmFromMm(2 * units.hitboxHalfLengthMm[id]),
                            sin, cos, units.IsGameplayInfantry(id), units.hasArmor[id], maximum, obstruction);
                    long height = (view.ImpactHeightMm - feet.Z * 10L) * 1000L;
                    int damage = settings.Profile == SimBurstProfile.Legacy
                        ? SimDamage.ResolveExposedDamageMhp(settings.LethalUm, settings.CasualtyUm,
                            settings.CasualtyDamage, settings.MaxDamage, height, settings.PurePressure,
                            settings.CraterUm, distance, exposure.BlastQ30, exposure.FragmentsQ30,
                            units.armorBlast[id], exposure.FrontArmor, ref rng)
                        : SimDamage.ResolveGroundBurstMhp(settings.Profile, settings.LethalUm, settings.CasualtyUm,
                            settings.CasualtyDamage, settings.MaxDamage, height, settings.CraterUm, distance,
                            exposure.BlastQ30, exposure.FragmentsQ30, units.armorBlast[id], units.armorDirect[id],
                            exposure.FrontArmor, ref rng);
                    world.ApplyGameplayExplosionDamage(id, damage, (view.FiredAtMs + view.DurationMs) / 1000f);
                }
            }

            private int LegacyObstruction(PointCm start, PointCm end, int limit)
            {
                float depth = cover.TerrainObstruction(start.X / 100f, start.Z / 100f, start.Y / 100f,
                    end.X / 100f, end.Z / 100f, end.Y / 100f, limit / 100f);
                return depth > 0f ? Math.Max(1, Centimeters(depth)) : 0;
            }

            private static IndirectPointMm Planar(PointCm p) => new IndirectPointMm(p.X * 10L, p.Y * 10L);
            private static long Millimeters(float value) => (long)Math.Round(value * 1000d);
            private static int CmFromMm(long value) => (int)((value + Math.Sign(value) * 5L) / 10L);
        }
    }
}
