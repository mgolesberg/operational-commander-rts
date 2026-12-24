using System;
using System.IO;
using OCP;

namespace Sim.Core
{
    // Fixed-point aim, traversal, and damage for every gameplay shot.
    // Terrain clipping and tracers share the resolved aim direction.
    public sealed partial class Simulation
    {
        internal struct GameplayShot
        {
            internal SimShot Ray;
            internal int Damage, WeaponId, ShooterId, WeaponSlot;
            internal DirectFireDomain Domain;

            internal DirectShot ToLegacyRay() => new DirectShot
            {
                ox = Ray.ox / 1000f, oy = Ray.oy / 1000f, oz = Ray.oz / 1000f,
                dx = Ray.dx / (float)SimFixed.OneQ30, dy = Ray.dy / (float)SimFixed.OneQ30,
                dz = Ray.dz / (float)SimFixed.OneQ30, maxDistance = Ray.maxDistMm / 1000f,
                baseDamage = Damage, weaponId = WeaponId, domain = Domain, excludeIndex = Ray.excludeIndex
            };
        }

        public partial class GameplayUnits
        {
            const long AimEpsilonUdeg = 2005352L;

            readonly struct WeaponPoint
            {
                internal readonly long X, Y, Z;
                internal WeaponPoint(long x, long y, long z)
                {
                    X = x;
                    Y = y;
                    Z = z;
                }
            }

            struct DirectMount
            {
                internal readonly long PeriodUs, RangeMm, HalfArc, YawRate, Offset, MuzzleUm, RightUm;
                internal readonly long SigmaQ, MovingSigmaQ, SpeedReductionQ;
                internal readonly bool HasPitchLimit;
                internal readonly long MinPitch, MaxPitch, PitchRate;
                internal long Yaw, Pitch, NextFireUs;

                internal DirectMount(SlotArgs slot, long hullYaw)
                {
                    PeriodUs = (long)Math.Round(slot.period * 1000000d);
                    RangeMm = MmRound(slot.maxRange);
                    HalfArc = Angle(slot.traverseHalfRad);
                    YawRate = Angle(slot.traverseRadS);
                    Offset = Angle(slot.mountDirRad);
                    MuzzleUm = UmRound(slot.muzzleForwardM);
                    RightUm = UmRound(slot.muzzleRightM);
                    const long maxSigmaQ = 100L * SimFixed.OneQ30;
                    if (slot.accuracy1m2At500M is float accuracy)
                    {
                        long chance = Math.Clamp(Q30(accuracy), 0, SimFixed.OneQ30);
                        long penalty = Math.Clamp(Q30(slot.movingAccuracyReduction), 0, SimFixed.OneQ30);
                        long movingChance = chance * (SimFixed.OneQ30 - penalty) / SimFixed.OneQ30;
                        SigmaQ = Math.Min(maxSigmaQ, SimDirectAim.SigmaQ30(chance));
                        MovingSigmaQ = Math.Clamp(SimDirectAim.SigmaQ30(movingChance) - SigmaQ, 0, maxSigmaQ);
                    }
                    else
                    {
                        SigmaQ = Math.Clamp(Q30(slot.sigma), 0, maxSigmaQ);
                        MovingSigmaQ = Math.Clamp(Q30(slot.movingSigmaIncrease), 0, maxSigmaQ);
                    }
                    SpeedReductionQ = Q30(slot.firingSpeedReduction);
                    HasPitchLimit = slot.limitElevation;
                    MinPitch = Angle(slot.minElevationRad);
                    MaxPitch = Angle(slot.maxElevationRad);
                    PitchRate = Math.Max(0, Angle(slot.elevationRadS));
                    Yaw = hullYaw + Offset;
                    Pitch = NextFireUs = 0;
                }

                internal DirectMount(BinaryReader reader)
                {
                    PeriodUs = reader.ReadInt64();
                    RangeMm = reader.ReadInt64();
                    HalfArc = reader.ReadInt64();
                    YawRate = reader.ReadInt64();
                    Offset = reader.ReadInt64();
                    MuzzleUm = reader.ReadInt64();
                    SigmaQ = reader.ReadInt64();
                    MovingSigmaQ = reader.ReadInt64();
                    SpeedReductionQ = reader.ReadInt64();
                    byte flags = reader.ReadByte();
                    HasPitchLimit = (flags & 1) != 0;
                    RightUm = (flags & 2) != 0 ? reader.ReadInt64() : 0;
                    MinPitch = reader.ReadInt64();
                    MaxPitch = reader.ReadInt64();
                    PitchRate = reader.ReadInt64();
                    Yaw = reader.ReadInt64();
                    Pitch = reader.ReadInt64();
                    NextFireUs = reader.ReadInt64();
                }

                internal void WriteState(BinaryWriter writer)
                {
                    writer.Write(PeriodUs);
                    writer.Write(RangeMm);
                    writer.Write(HalfArc);
                    writer.Write(YawRate);
                    writer.Write(Offset);
                    writer.Write(MuzzleUm);
                    writer.Write(SigmaQ);
                    writer.Write(MovingSigmaQ);
                    writer.Write(SpeedReductionQ);
                    // Existing mounts retain their single pitch byte.
                    writer.Write((byte)((HasPitchLimit ? 1 : 0) | (RightUm != 0 ? 2 : 0)));
                    if (RightUm != 0) writer.Write(RightUm);
                    writer.Write(MinPitch);
                    writer.Write(MaxPitch);
                    writer.Write(PitchRate);
                    writer.Write(Yaw);
                    writer.Write(Pitch);
                    writer.Write(NextFireUs);
                }
            }

            static long Q30(float value) => (long)Math.Round(value * (double)SimFixed.OneQ30);
            static long Angle(float radians) => (long)Math.Round(radians * (180000000d / Math.PI));
            static float Radians(long angle) => (float)(angle * (Math.PI / 180000000d));

            long WeaponHeading(TrackedUnit unit) => nativePositions != null
                ? nativePositions.HeadingUdeg(unit.id) : Angle(unit.yaw);

            static long WrapAngle(long angle)
            {
                angle %= 360000000L;
                if (angle > 180000000L) angle -= 360000000L;
                if (angle < -180000000L) angle += 360000000L;
                return angle;
            }

            WeaponPoint WeaponPosition(int id, TrackedUnit unit)
            {
                if (nativePositions != null)
                {
                    var center = nativePositions.Center(id);
                    return new WeaponPoint(center.X * 10000L, center.Z * 10000L, center.Y * 10000L);
                }
                return new WeaponPoint(UmRound(unit.x), UmRound(BaseY(id)), UmRound(unit.z));
            }

            WeaponPoint UnitAim(int id, TrackedUnit unit)
            {
                var position = WeaponPosition(id, unit);
                return new WeaponPoint(position.X, TrenchAimHeight(id, unit, position.Y, EffTopUm(id) / 2), position.Z);
            }

            long TrenchAimHeight(int id, TrackedUnit unit, long baseUm, long normalOffset)
            {
                long normal = baseUm + normalOffset;
                if (isAir[id] || locomotion[id] != LocomotionClass.Leg || IsRiding(id))
                    return normal;
                int ground = terrain.HeightAt((int)unit.x, (int)unit.z);
                if (baseUm <= ground * 1000000L)
                    return normal;
                int rim = RimHeight(unit.x, unit.z);
                long rimUm = rim * 1000000L;
                long head = baseUm + EffTopUm(id);
                // Aim and fire through the exposed part of a raised infantry body.
                return rim - ground >= 2 && baseUm < rimUm && head > rimUm
                    ? Math.Max(normal, (head + rimUm) / 2) : normal;
            }

            WeaponPoint DirectMuzzle(int id, TrackedUnit unit, int slot, bool includeForward = true)
            {
                var mount = directMounts[slot];
                var origin = WeaponPosition(id, unit);
                long forward = includeForward ? mount.MuzzleUm : 0;
                long x = origin.X, z = origin.Z;
                if (mount.RightUm != 0 || forward != 0)
                {
                    SimDirectAim.SinCosFull(WrapAngle(WeaponHeading(unit)), out long sin, out long cos);
                    x += cos * mount.RightUm / SimFixed.OneQ30 + sin * forward / SimFixed.OneQ30;
                    z += -sin * mount.RightUm / SimFixed.OneQ30 + cos * forward / SimFixed.OneQ30;
                }
                return new WeaponPoint(x, TrenchAimHeight(id, unit, origin.Y, EffTopUm(id) * 3 / 5), z);
            }

            void TryFireDirect(int id, int slot, int exclude, TrackedUnit unit, WeaponPoint target, bool checkRange,
                bool allowLaunch = true)
            {
                ref DirectMount mount = ref directMounts[slot];
                var muzzle = DirectMuzzle(id, unit, slot, includeForward: false);
                long muzzleX = muzzle.X, muzzleZ = muzzle.Z;
                long dx = target.X - muzzleX, dz = target.Z - muzzleZ;
                long dxMm = dx / 1000, dzMm = dz / 1000;
                long planarSquared = dxMm * dxMm + dzMm * dzMm;
                if (checkRange && planarSquared > mount.RangeMm * mount.RangeMm) return;

                long muzzleY = muzzle.Y;
                long hullAngle = WeaponHeading(unit);
                if (!SimDirectFire.AimTurretStepUdeg(hullAngle, mount.Offset, mount.HalfArc,
                    mount.YawRate <= 0 ? -1 : mount.YawRate * phase.stepUs / 1000000L,
                    ref mount.Yaw, dx, dz, mount.HasPitchLimit,
                    mount.MinPitch, mount.MaxPitch, mount.PitchRate * phase.stepUs / 1000000L,
                    target.Y - muzzleY, ref mount.Pitch, AimEpsilonUdeg) ||
                    !allowLaunch || phase.nowUs < mount.NextFireUs) return;
                mount.NextFireUs = phase.nowUs + mount.PeriodUs;

                if (mount.MuzzleUm != 0)
                {
                    SimDirectAim.SinCosFull(WrapAngle(hullAngle), out long sin, out long cos);
                    muzzleX += sin * mount.MuzzleUm / SimFixed.OneQ30;
                    muzzleZ += cos * mount.MuzzleUm / SimFixed.OneQ30;
                }
                long sigma = mount.SigmaQ + SimDirectAim.MulHalf(mount.MovingSigmaQ, movementFractionQ[id]);
                sigma = sigma * DmgSigmaPercent(id) / 100;
                phase.shots[phase.shotCount++] = new GameplayShot
                {
                    Ray = AimSimShot(muzzleX, muzzleY, muzzleZ, target.X, target.Y, target.Z, sigma, mount.RangeMm, exclude),
                    Damage = dmg[slot],
                    WeaponId = slotWeaponIds[slot],
                    ShooterId = id, WeaponSlot = slot % MaxSlots,
                    Domain = domain[id]
                };
            }

            SimXorShift simRng;
            SimXorShift simTransport;
            SimTerrainShotOcclusion nativeShotTerrain;
            SimBody[] simBodies;
            long[] simHeightsMm;
            long[] simFxQ;
            long[] simFzQ;
            long[] simMinRedQ;
            long[] simMaxRedQ;
            SimGrid simGrid;
            int[] bodyByTrackerSlot;
            int[] slotIds;
            bool[] crestFlags;

            void InitializeFire(uint seed)
            {
                simRng = new SimXorShift(seed);
                simTransport = new SimXorShift(seed ^ 0x8BE3F21Du);
                nativeShotTerrain = shotOcclusion is SimTerrainQueries queries
                    ? queries.Rays : shotOcclusion as SimTerrainShotOcclusion;
                bodyByTrackerSlot = new int[maxUnits];
                slotIds = new int[maxUnits];
                crestFlags = new bool[maxUnits];
                simBodies = new SimBody[maxUnits];
                simHeightsMm = new long[maxUnits];
                simFxQ = new long[maxUnits];
                simFzQ = new long[maxUnits];
                simMinRedQ = new long[maxUnits];
                simMaxRedQ = new long[maxUnits];
                // 12 m cells over the map.
                simGrid = new SimGrid();
                simGrid.minX = 0L;
                simGrid.minZ = 0L;
                simGrid.cell = 12000L;
                simGrid.nx = (terrain.Width + 11) / 12;
                simGrid.nz = (terrain.Height + 11) / 12;
                simGrid.maxSmallR = 0L;
                simGrid.cellStart = new int[simGrid.nx * simGrid.nz + 1];
                simGrid.cellCursor = new int[simGrid.nx * simGrid.nz];
                simGrid.cellEntries = new int[4 * maxUnits];
                simGrid.overflow = new int[maxUnits];
                simGrid.overflowCount = 0;
            }

            SimShot AimSimShot(long ox, long oy, long oz, long ax, long ay, long az,
                long sigmaQ, long rangeMm, int exclude)
            {
                SimDirectAim.DisperseAimUm(ref simRng, ox, oy, oz, ax, ay, az,
                    sigmaQ, out long jx, out long jy, out long jz);
                SimShot s;
                s.ox = ox / 1000L;
                s.oy = oy / 1000L;
                s.oz = oz / 1000L;
                SimDirectAim.AimDirectionQ30(ox, oy, oz, jx, jy, jz,
                    out s.dx, out s.dy, out s.dz);
                s.maxDistMm = Math.Min(rangeMm, SimDirectResolve.MaxRayMm);
                s.excludeIndex = exclude;
                return s;
            }

            static long MmRound(float m)
            {
                return (long)Math.Round((double)m * 1000.0);
            }

            static long UmRound(float m)
            {
                return (long)Math.Round((double)m * 1000000.0);
            }

            int PrepareDirectBodies(long nowUs)
            {
                var count = 0;
                for (var slot = 0; slot < tracker.Count; slot++)
                {
                    var u = tracker.Slot(slot);
                    var id = u.id;
                    bodyByTrackerSlot[slot] = -1;
                    if (IsInside(id) || !IsAlive(id))
                        continue;
                    var s = count++;
                    bodyByTrackerSlot[slot] = s;
                    slotIds[s] = id;
                    SimBody b;
                    var center = nativePositions?.Center(id);
                    b.x = center.HasValue ? center.Value.X * 10L : UmRound(u.x) / 1000;
                    b.z = center.HasValue ? center.Value.Y * 10L : UmRound(u.z) / 1000;
                    var exterior = IsExteriorRider(id);
                    b.hw = exterior ? 500L : hitboxHalfWidthMm[id];
                    b.hl = exterior ? 500L : hitboxHalfLengthMm[id];
                    b.baseY = center.HasValue ? center.Value.Z * 10L : MmRound(BaseY(id));
                    b.topY = (EffTopUm(id) + 500L) / 1000L;
                    SimDirectAim.SinCosFull(WrapAngle(WeaponHeading(u)), out b.yawSinQ30, out b.yawCosQ30);
                    simBodies[s] = b;
                    simHeightsMm[s] = b.baseY;
                    crestFlags[s] = combatMemory.IsCrested(id, nowUs);
                    if (hasArmor[id])
                    {
                        simFxQ[s] = b.yawSinQ30;
                        simFzQ[s] = b.yawCosQ30;
                    }
                    else
                        simFxQ[s] = simFzQ[s] = 0;
                    simMinRedQ[s] = armorMinQ[id];
                    simMaxRedQ[s] = armorMaxQ[id];
                }
                return count;
            }

            long DirectFireCeilingMm()
            {
                // Absolute 4000 m elevation cap (D-017 revisit, see
                // DirectFire.SkyCeilingM): aircraft fly above the old
                // terrain-plus-500 m ceiling, so climbing rays must reach
                // them instead of terminating at the margin.
                return (long)(DirectFire.SkyCeilingM * 1000f);
            }

            long MapExitMm(SimShot shot)
            {
                // Stop misses at the far map wall instead of flying to weapon
                // range past the edge. Millimeters of ray travel, or
                // long.MaxValue when the muzzle sits outside the rect or the
                // ray never leaves it horizontally.
                long exit = long.MaxValue;
                long east = (long)terrain.Width * 1000L;
                long north = (long)terrain.Height * 1000L;
                if (shot.ox >= 0 && shot.ox <= east && shot.oz >= 0 && shot.oz <= north)
                {
                    if (shot.dx > 0) exit = checked((east - shot.ox) * SimFixed.OneQ30) / shot.dx;
                    else if (shot.dx < 0) exit = checked((0 - shot.ox) * SimFixed.OneQ30) / shot.dx;
                    long zExit = long.MaxValue;
                    if (shot.dz > 0) zExit = checked((north - shot.oz) * SimFixed.OneQ30) / shot.dz;
                    else if (shot.dz < 0) zExit = checked((0 - shot.oz) * SimFixed.OneQ30) / shot.dz;
                    if (zExit < exit) exit = zExit;
                }
                return exit;
            }

            SimResolveHit TraceDirectShot(in GameplayShot fired, int count, long skyMm, bool useGrid,
                ref SimShot shot)
            {
                if (nativeShotTerrain != null)
                    shot.maxDistMm = nativeShotTerrain.ClipShotMm(shot,
                        SimDirectResolve.ShotLimit(shot, skyMm, false), terrain.Width * 100, terrain.Height * 100);
                else
                {
                    var legacy = fired.ToLegacyRay();
                    if (terrain.RayTerrain(legacy.ox, legacy.oy, legacy.oz, legacy.dx, legacy.dy, legacy.dz,
                        legacy.maxDistance, out float distance))
                        shot.maxDistMm = MmRound(distance);
                }
                long wall = MapExitMm(shot);
                if (wall < shot.maxDistMm) shot.maxDistMm = wall;
                if (shot.excludeIndex >= 0)
                    shot.excludeIndex = bodyByTrackerSlot[shot.excludeIndex];

                bool useDatum = shotOcclusion == null;
                SimResolveHit hit = useGrid
                    ? SimDirectResolve.ResolveGrid(shot, simBodies, count, simHeightsMm,
                        simGrid, skyMm, useDatum, ref simRng)
                    : SimDirectResolve.ResolveBrute(shot, simBodies, count, simHeightsMm,
                        skyMm, useDatum, ref simRng);

                if (hit.BodyIndex >= 0 && shotOcclusion != null && nativeShotTerrain == null)
                {
                    // Check the terrain provider at the resolved body distance.
                    float limitM = Math.Min(hit.DistanceMm, hit.LimitMm) / 1000f;
                    float blocker = shotOcclusion.FirstBlocker(fired.ToLegacyRay(), limitM);
                    if (!float.IsPositiveInfinity(blocker))
                    {
                        long blockerMm = MmRound(blocker);
                        if (blockerMm <= hit.DistanceMm && blockerMm < hit.LimitMm)
                        {
                            hit.BodyIndex = -1;
                            hit.DistanceMm = blockerMm;
                        }
                    }
                }
                return hit;
            }

            void ResolveDirectionalWarhead(SimShot shot, int maxDamageMhp, float now, int traceIndex)
            {
                if (maxDamageMhp <= 0)
                    return;
                long nowUs = (long)Math.Round(now * 1000000d);
                int count = PrepareDirectBodies(nowUs);
                var fired = new GameplayShot
                {
                    Ray = shot,
                    // Direct fire rolls up to 150% of base damage.
                    Damage = (int)((2L * maxDamageMhp + 1) / 3)
                };
                var hit = TraceDirectShot(fired, count, DirectFireCeilingMm(), useGrid: false, ref shot);
                if (traceIndex < 0 && hit.BodyIndex < 0)
                    return;
                int victim = -1, damage = 0, hpLost = 0;
                if (hit.BodyIndex >= 0)
                {
                    victim = slotIds[hit.BodyIndex];
                    int flank = SimFlankFor(victim, shot, simBodies[hit.BodyIndex], nowUs / 1000L);
                    damage = Math.Min(ResolveShotDamage(fired, shot, hit, hit.BodyIndex, flank, ref simRng), maxDamageMhp);
                    int before = hp[victim];
                    ApplyDirectDamage(victim, damage, now);
                    hpLost = before - hp[victim];
                }
                if (traceIndex >= 0)
                {
                    var events = airWorld.GameplayAirEvents();
                    var airEvent = events[traceIndex];
                    var trace = airEvent.detonation.Value;
                    trace.rayResult = hit;
                    trace.rayUnitId = victim;
                    trace.rolledDamageMhp = (int)SimDirectFire.RollDamageMhp(fired.Damage, hit.RollQ30);
                    trace.directArmorMhp = victim >= 0 ? armorDirect[victim] : 0;
                    trace.resolvedDamageMhp = damage;
                    trace.hpLostMhp = hpLost;
                    airEvent.detonation = trace;
                    events[traceIndex] = airEvent;
                }
            }

            internal void ResolveCombat(float now)
            {
                if (phase.shotCount == 0)
                    return;
                int count = PrepareDirectBodies(phase.nowUs);
                long skyMm = DirectFireCeilingMm();
                bool useGrid = (long)phase.shotCount * count > SimDirectResolve.BruteThreshold;
                if (useGrid)
                    SimDirectResolve.BuildGrid(simBodies, count, ref simGrid);
                long nowMs = phase.nowUs / 1000L;
                for (var i = 0; i < phase.shotCount; i++)
                {
                    var fired = phase.shots[i];
                    SimShot shot = fired.Ray;
                    var h = TraceDirectShot(fired, count, skyMm, useGrid, ref shot);
                    if (TryHitBuilding(shot, h.DistanceMm, out uint building, out long buildingDistance))
                    {
                        if (airWorld.buildingHealth.TryGetValue(building, out var state))
                        {
                            long damage = Math.Max(0, SimDirectFire.RollDamageMhp(fired.Damage, h.RollQ30) - state.Direct);
                            state.HP -= (int)Math.Min(state.HP, damage);
                            if (state.HP == 0) airWorld.RemoveBuildingRayBox(building);
                            else airWorld.buildingHealth[building] = state;
                        }
                        LogShot(fired, buildingDistance);
                        continue;
                    }
                    if (h.BodyIndex >= 0)
                    {
                        var victim = slotIds[h.BodyIndex];
                        var mult = SimFlankFor(victim, shot, simBodies[h.BodyIndex], nowMs);
                        int damage = ResolveShotDamage(fired, shot, h, h.BodyIndex, mult, ref simRng);
                        ApplyDirectDamage(victim, damage, now);
                        if (IsExteriorRider(victim))
                        {
                            var vehicle = carrier[victim] - 1;
                            var vslot = tracker.SlotOf(vehicle);
                            if (vslot >= 0 && IsAlive(vehicle))
                            {
                                var vbody = bodyByTrackerSlot[vslot];
                                if (vbody >= 0 && vbody != shot.excludeIndex)
                                {
                                    var vmult = SimFlankFor(vehicle, shot, simBodies[vbody], nowMs);
                                    int hullDamage = ResolveShotDamage(fired, shot, h, vbody, vmult, ref simTransport);
                                    ApplyDirectDamage(vehicle, hullDamage, now);
                                }
                            }
                        }
                    }
                    LogShot(fired, h.DistanceMm);
                }
            }

            bool TryHitBuilding(SimShot shot, long limit, out uint id, out long distance)
            {
                id = 0;
                distance = limit;
                if (airWorld.buildingRayBoxes == null) return false;
                foreach (var building in airWorld.buildingRayBoxes.Values)
                {
                    if ((building.Flags & SurfaceFlags.BlocksRays) == 0 &&
                        !airWorld.buildingHealth.ContainsKey(building.Id)) continue;
                    var box = BuildingBody(building);
                    long hit = SimDirectResolve.RayBodyT(shot, box, box.baseY);
                    if (hit < 0 || hit >= limit || hit > distance || hit == distance && building.Id >= id) continue;
                    id = building.Id;
                    distance = hit;
                }
                return id != 0;
            }

            int SimFlankFor(int unitId, SimShot shot, SimBody body, long nowMs)
            {
                long bx = shot.ox * 1000L - body.x * 1000L;
                long bz = shot.oz * 1000L - body.z * 1000L;
                return combatMemory.RecordHit(unitId, nowMs, bx, bz);
            }

            int ResolveShotDamage(GameplayShot firedShot, SimShot shot, SimResolveHit hit, int bodyIndex,
                int flankPerMille, ref SimXorShift frng)
            {
                var excl = shot.excludeIndex;
                long shooterUm = (excl >= 0 ? simHeightsMm[excl] : shot.oy) * 1000L;
                int target = slotIds[bodyIndex];
                int resistance = firedShot.WeaponId != 0 && firedShot.WeaponId == resistedWeaponIds[target]
                    ? damageReductions[target] : 0;
                return SimDirectFire.FinishShotMhp(bodyIndex, hit.DistanceMm * 1000L,
                    firedShot.Damage, hit.RollQ30, resistance,
                    SimDirectFire.SimElevationPerMille(shooterUm, simHeightsMm[bodyIndex] * 1000L,
                        excl >= 0 && crestFlags[excl], crestFlags[bodyIndex]),
                    armorDirect[target], simMinRedQ[bodyIndex], simMaxRedQ[bodyIndex],
                    shot.ox * 1000L - simBodies[bodyIndex].x * 1000L,
                    shot.oz * 1000L - simBodies[bodyIndex].z * 1000L,
                    simFxQ[bodyIndex], simFzQ[bodyIndex], flankPerMille, ref frng).DamageMhp;
            }
        }
    }
}
