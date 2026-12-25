using System;
using System.IO;
using System.Numerics;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        private const uint LegacyLandingCheckpointSchema = 0x47504C03;
        private const uint RadialWarheadCheckpointSchema = 0x47504C04;
        private const uint DirectionalWarheadCheckpointSchema = 0x47504C05;
        private const uint FlightMotionCheckpointSchema = 0x47504C06;
        private const uint ScheduledAirContactCheckpointSchema = 0x47504C07;
        private const uint AirAdvisoryCheckpointSchema = 0x47504C08;
        private const uint OwaApproachCheckpointSchema = 0x47504C09;
        private const uint SprintCheckpointSchema = 0x47504C0A;
        private const uint BurstCheckpointSchema = 0x47504C0B;
        private const uint EngagementCeilingCheckpointSchema = 0x47504C0C;
        private const uint FrontalHullCheckpointSchema = 0x47504C0D;
        private const uint TrenchCheckCheckpointSchema = 0x47504C0E;
        private const uint PropelledCheckpointSchema = 0x47504C0F;
        private const uint MountMemoryCheckpointSchema = 0x47504C10;
        private const uint PreDudLogCheckpointSchema = 0x47504C11;
        private const uint GameplayCheckpointSchema = DudLogCheckpointSchema;

        private void WriteGameplayCheckpoint(BinaryWriter writer, SimTerrainQueries map)
        {
            writer.Write(map.Width);
            writer.Write(map.Height);
            writer.Write(map.HasAuthoredPaint);
            writer.Write(gameplayOrders.HasTerrainSpeedTable);
            gameplayOrders.WriteGameplayState(writer);
            writer.Write(buildingRayBoxes?.Count ?? 0);
            if (buildingRayBoxes != null)
            {
                var ids = new uint[buildingRayBoxes.Count];
                buildingRayBoxes.Keys.CopyTo(ids, 0);
                Array.Sort(ids);
                foreach (uint id in ids)
                {
                    var box = buildingRayBoxes[id];
                    writer.Write(id);
                    writer.Write(box.Min.X); writer.Write(box.Min.Y); writer.Write(box.Min.Z);
                    writer.Write(box.Max.X); writer.Write(box.Max.Y); writer.Write(box.Max.Z);
                    writer.Write((uint)box.Flags);
                    buildingHealth.TryGetValue(id, out var state);
                    writer.Write(state.HP); writer.Write(state.Direct); writer.Write(state.Blast); writer.Write(state.Side);
                }
            }
            writer.Write(indirectWeapons != null);
            indirectWeapons?.WriteState(writer);
            WriteDudLog(writer);
        }

        private void ReadGameplayCheckpoint(BinaryReader reader, ITerrainQueries paint, TerrainSpeedTable speeds, uint schema)
        {
            int width = reader.ReadInt32(), height = reader.ReadInt32();
            bool usesPaint = reader.ReadBoolean(), usesSpeeds = reader.ReadBoolean();
            if (width <= 0 || height <= 0 || width > WidthCm / 100 || height > HeightCm / 100 ||
                usesPaint != (paint != null) || usesSpeeds != (speeds != null) ||
                (paint != null && (paint.Width != width || paint.Height != height)))
                throw new InvalidDataException("Gameplay checkpoint does not match the supplied terrain content.");
            BindGameplay(new SimTerrainQueries(this, width, height, paint), speeds);
            gameplayOrders.ReadGameplayState(reader, schema);
            int buildings = reader.ReadInt32();
            if (buildings < 0) throw new InvalidDataException("Invalid building count.");
            for (int i = 0; i < buildings; i++)
            {
                uint id = reader.ReadUInt32();
                var min = new PointCm(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                var max = new PointCm(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
                var box = new Occluder(id, min, max, (SurfaceFlags)reader.ReadUInt32());
                int hp = reader.ReadInt32(), direct = reader.ReadInt32(), blast = reader.ReadInt32();
                if (hp < 0 || direct < 0 || blast < 0 || buildingRayBoxes?.ContainsKey(id) == true)
                    throw new InvalidDataException("Invalid building state.");
                SetBuildingRayBox(box);
                int buildingSide = schema >= GameplayCheckpointSchema ? reader.ReadInt32() : -1;
                if (buildingSide < -1) throw new InvalidDataException("Invalid building side.");
                if (hp > 0) buildingHealth.Add(id, (hp, direct, blast, buildingSide));
            }
            if (reader.ReadBoolean())
            {
                indirectWeapons = new IndirectWeaponState(this);
                indirectWeapons.ReadState(reader, schema);
            }
            if (schema >= DudLogCheckpointSchema)
                ReadDudLog(reader);
            if (reader.BaseStream.ReadByte() != -1)
                throw new InvalidDataException("Unexpected data after gameplay checkpoint.");
        }

        public partial class GameplayUnits
        {
            internal bool HasTerrainSpeedTable => terrainSpeeds != null;

            internal void WriteGameplayState(BinaryWriter writer)
            {
                writer.Write(simRng.State);
                writer.Write(simTransport.State);
                for (int id = 0; id < maxUnits; id++)
                {
                    writer.Write(spawned[id]);
                    if (spawned[id]) WriteGameplayUnit(writer, id);
                }
            }

            internal void ReadGameplayState(BinaryReader reader, uint schema)
            {
                simRng = new SimXorShift(reader.ReadUInt32());
                simTransport = new SimXorShift(reader.ReadUInt32());
                for (int id = 0; id < maxUnits; id++)
                {
                    spawned[id] = reader.ReadBoolean();
                    if (spawned[id]) ReadGameplayUnit(reader, id, schema);
                    else if (tracker.SlotOf(id) >= 0)
                        throw new InvalidDataException("Missing gameplay unit state.");
                }
                if (schema == ScheduledAirContactCheckpointSchema)
                    SkipLegacyContactHistory(reader);
            }

            void SkipLegacyContactHistory(BinaryReader reader)
            {
                // Schema 07 kept up to two completed movement segments for
                // delayed contact checks. Current contacts use the active tick.
                int history = reader.ReadByte();
                if (history > 2 || (ulong)history > airWorld.Tick || (history > 0 && airSlots.Count == 0))
                    throw new InvalidDataException("Invalid aircraft contact history.");
                for (int age = 0; age < history; age++)
                {
                    reader.ReadSingle(); // Maximum movement.
                    for (int id = 0; id < maxUnits; id++)
                    {
                        if (!IsAlive(id)) continue;
                        ReadAirVector(reader); // Start.
                        ReadAirVector(reader); // End.
                        reader.ReadSingle(); // Yaw.
                        reader.ReadBoolean(); // Grounded.
                    }
                }
            }

            static void WriteAirVector(BinaryWriter writer, Vector3 vector)
            {
                writer.Write(vector.X);
                writer.Write(vector.Y);
                writer.Write(vector.Z);
            }

            static Vector3 ReadAirVector(BinaryReader reader) =>
                new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

            private void WriteGameplayUnit(BinaryWriter writer, int id)
            {
                writer.Write(nativePositions.Heading(id));
                writer.Write(hp[id]);
                writer.Write(maxHp[id]);
                writer.Write(side[id]);
                writer.Write(armorDirect[id]);
                writer.Write(armorBlast[id]);
                writer.Write(resistedWeaponIds[id]);
                writer.Write(damageReductions[id]);
                writer.Write(radius[id]);
                writer.Write(hitboxHalfWidthMm[id]);
                writer.Write(hitboxHalfLengthMm[id]);
                writer.Write(heightUm[id]);
                writer.Write(indirectRange[id]);
                writer.Write(topSpeed[id]);
                writer.Write(reverseSpeed[id]);
                writer.Write(reverseMoveDistance[id]);
                writer.Write(rotRad[id]);
                writer.Write(turnRadius[id]);
                writer.Write(armorMinQ[id]);
                writer.Write(armorMaxQ[id]);
                writer.Write(movementFractionQ[id]);
                writer.Write(speedMmPerSec[id] / 1000f);
                writer.Write(forwardAcceleration[id]);
                writer.Write(reverseAcceleration[id]);
                writer.Write(braking[id]);
                writer.Write(lastX[id]);
                writer.Write(lastZ[id]);
                writer.Write(lastMovedAt[id]);
                writer.Write(stoodAt[id]);
                writer.Write(sprintUntil[id]);
                writer.Write(sprintReadyAt[id]);
                writer.Write(0f); // Former damage timestamp. Keep the slot for older checkpoints.
                writer.Write(hasArmor[id]);
                writer.Write(frontalArmor[id]);
                writer.Write(kneeling[id]);
                writer.Write(onFire[id]);
                writer.Write(brokenSlot1[id]);
                writer.Write(lucky[id]);
                writer.Write(critRolled[id]);
                // Preserve the original byte for units without a folding ability.
                writer.Write((byte)((int)locomotion[id] | (foldsIntoTwoSeats[id] ? 0x80 : 0) |
                    (sprintAutocastOff[id] ? 0x20 : 0)));
                writer.Write((byte)domain[id]);
                writer.Write((byte)airClass[id]);
                writer.Write(detonates[id]);
                writer.Write(engageAny[id]);
                writer.Write((byte)autoEngageDistance[id]);
                writer.Write(warheadCanTargetAir[id]);
                writer.Write(maxTargetZ[id]);
                writer.Write(takeoffAssist[id]);
                writer.Write(gravityCapable[id]);
                writer.Write((byte)prefHeight[id]);
                writer.Write(minFlightM[id]);
                writer.Write(maxHeightM[id]);
                writer.Write(minLandM[id]);
                writer.Write(minTakeoffM[id]);
                writer.Write(warheadBlast[id]);
                writer.Write(warheadFrag[id]);
                writer.Write(warheadLethalCm[id]);
                writer.Write(warheadCasualtyCm[id]);
                writer.Write(warheadForwardReachCm[id]);
                writer.Write(warheadMaxDirectMhp[id]);
                writer.Write(hardpoints[id]);
                writer.Write(minSpeedMS[id]);
                writer.Write(taxiMS[id]);
                if (isAir[id])
                {
                    var limits = flightLimits[id];
                    writer.Write(limits.Wings);
                    writer.Write(limits.Stall);
                    flight[id].Write(writer);
                    if (flight[id].AvoidingEdge) writer.Write(flight[id].EdgeBearing);
                    var advisory = airAdvisories[id];
                    writer.Write(advisory.Valid);
                    if (advisory.Valid)
                    {
                        writer.Write(advisory.Dive);
                        writer.Write(advisory.TerrainClearance);
                        writer.Write(advisory.Target);
                        writer.Write(advisory.Aim.X);
                        writer.Write(advisory.Aim.Y);
                        WriteAirVector(writer, advisory.Steering);
                        writer.Write(advisory.Floor);
                    }
                    var dive = owaApproaches[id];
                    writer.Write(dive.Angle);
                    if (dive.Angle != 0)
                    {
                        writer.Write(dive.Target);
                        writer.Write(dive.Pitch);
                        writer.Write(dive.Speed);
                        writer.Write(dive.X);
                        writer.Write(dive.Z);
                        writer.Write(dive.SetupAltitude);
                        writer.Write(dive.ExtensionX);
                        writer.Write(dive.ExtensionZ);
                        writer.Write(dive.Deck);
                        writer.Write(dive.Committed);
                        writer.Write(dive.Extending);
                    }
                }
                writer.Write(landed[id]);
                writer.Write(vaporize[id]);
                var plan = landings[id];
                writer.Write(plan.Planned);
                writer.Write(plan.OnFinalApproach);
                writer.Write(plan.Heading);
                writer.Write(plan.EntryX);
                writer.Write(plan.EntryZ);
                writer.Write(plan.EntryAgl);
                writer.Write(plan.Duration);
                writer.Write(plan.Elapsed);
                var hold = airHoldPoints[id];
                writer.Write(hold.Set);
                writer.Write(hold.X);
                writer.Write(hold.Z);
                writer.Write(orbitSide[id]);
                writer.Write(boostUntil[id]);
                combatMemory.WriteUnit(writer, id);
                WriteOrder(writer, orders[id]);
                writer.Write(queued[id].Count);
                foreach (var order in queued[id]) WriteOrder(writer, order);
                writer.Write(internalSpots[id]);
                writer.Write(carrier[id]);
                writer.Write(seat[id]);
                var seats = passengers[id];
                writer.Write(seats?.Length ?? -1);
                if (seats != null)
                    foreach (int passenger in seats) writer.Write(passenger);

                var leg = clearanceLeg[id];
                writer.Write(leg.target);
                writer.Write((int)leg.order);
                writer.Write(leg.retry);
                writer.Write(leg.valid);
                writer.Write(leg.x);
                writer.Write(leg.z);
                for (int i = id * MaxSlots; i < (id + 1) * MaxSlots; i++)
                {
                    writer.Write(dmg[i]);
                    writer.Write(slotWeaponIds[i]);
                    writer.Write(avoidInf[i]);
                    directMounts[i].WriteState(writer);
                    writer.Write(mountTarget[i]);
                    writer.Write(sampleIndex[i]);
                    writer.Write(mountAim[i].X);
                    writer.Write(mountAim[i].Y);
                    writer.Write(mountAim[i].Z);
                }
            }

            private void ReadGameplayUnit(BinaryReader reader, int id, uint schema)
            {
                bool legacyLanding = schema == LegacyLandingCheckpointSchema;
                float heading = reader.ReadSingle();
                hp[id] = reader.ReadInt32();
                maxHp[id] = reader.ReadInt32();
                side[id] = reader.ReadInt32();
                armorDirect[id] = reader.ReadInt32();
                armorBlast[id] = reader.ReadInt32();
                resistedWeaponIds[id] = reader.ReadInt32();
                damageReductions[id] = reader.ReadInt32();
                radius[id] = reader.ReadSingle();
                hitboxHalfWidthMm[id] = reader.ReadInt64();
                hitboxHalfLengthMm[id] = reader.ReadInt64();
                heightUm[id] = reader.ReadInt64();
                indirectRange[id] = reader.ReadSingle();
                topSpeed[id] = reader.ReadSingle();
                reverseSpeed[id] = reader.ReadSingle();
                reverseMoveDistance[id] = reader.ReadSingle();
                rotRad[id] = reader.ReadSingle();
                turnRadius[id] = reader.ReadSingle();
                armorMinQ[id] = reader.ReadInt64();
                armorMaxQ[id] = reader.ReadInt64();
                movementFractionQ[id] = reader.ReadInt64();
                speedMmPerSec[id] = checked((int)Math.Round(reader.ReadSingle() * 1000d));
                forwardAcceleration[id] = reader.ReadSingle();
                reverseAcceleration[id] = reader.ReadSingle();
                braking[id] = reader.ReadSingle();
                lastX[id] = reader.ReadSingle();
                lastZ[id] = reader.ReadSingle();
                lastMovedAt[id] = reader.ReadSingle();
                stoodAt[id] = reader.ReadSingle();
                sprintUntil[id] = reader.ReadSingle();
                sprintReadyAt[id] = reader.ReadSingle();
                reader.ReadSingle(); // Former damage timestamp.
                hasArmor[id] = reader.ReadBoolean();
                // F-045: older checkpoints predate the explicit flag. Frontal
                // armor was the only armorMin/Max source, so hasArmor is the
                // exact backfill.
                frontalArmor[id] = schema >= FrontalHullCheckpointSchema
                    ? reader.ReadBoolean()
                    : hasArmor[id];
                kneeling[id] = reader.ReadBoolean();
                onFire[id] = reader.ReadBoolean();
                brokenSlot1[id] = reader.ReadBoolean();
                lucky[id] = reader.ReadBoolean();
                critRolled[id] = reader.ReadBoolean();
                if (tracker.SlotOf(id) < 0 && hp[id] > 0)
                    throw new InvalidDataException("Live gameplay unit has no position.");
                nativePositions.RestoreCollider(id, heading, radius[id]);
                byte movement = reader.ReadByte();
                foldsIntoTwoSeats[id] = (movement & 0x80) != 0;
                sprintAutocastOff[id] = (movement & 0x20) != 0;
                locomotion[id] = (LocomotionClass)(movement & 0x1F);
                domain[id] = (DirectFireDomain)reader.ReadByte();
                airClass[id] = (AirMovementClass)reader.ReadByte();
                isAir[id] = airClass[id] != AirMovementClass.None;
                if (isAir[id])
                {
                    airSlots.Add(id);
                    airCheckPhase[id] = PickAirCheckPhase(airWorld.Seed, id);
                }
                detonates[id] = reader.ReadBoolean();
                engageAny[id] = reader.ReadBoolean();
                if (schema >= PropelledCheckpointSchema)
                {
                    autoEngageDistance[id] = (AutoEngageDistance)reader.ReadByte();
                    warheadCanTargetAir[id] = reader.ReadBoolean();
                }
                else if (!detonates[id])
                {
                    // Older indirect batteries used the save-ammo bit and full range.
                    engageAny[id] = (movement & 0x40) == 0;
                    autoEngageDistance[id] = AutoEngageDistance.Full;
                }
                if (schema >= EngagementCeilingCheckpointSchema)
                    maxTargetZ[id] = reader.ReadSingle();
                else
                    maxTargetZ[id] = float.PositiveInfinity;
                takeoffAssist[id] = reader.ReadBoolean();
                gravityCapable[id] = reader.ReadBoolean();
                prefHeight[id] = (PreferredHeight)reader.ReadByte();
                minFlightM[id] = reader.ReadSingle();
                maxHeightM[id] = reader.ReadSingle();
                minLandM[id] = reader.ReadSingle();
                if (legacyLanding && minLandM[id] == 0f)
                    minLandM[id] = -1f;
                minTakeoffM[id] = reader.ReadSingle();
                warheadBlast[id] = reader.ReadInt32();
                warheadFrag[id] = reader.ReadInt32();
                warheadLethalCm[id] = reader.ReadInt32();
                warheadCasualtyCm[id] = reader.ReadInt32();
                if (schema >= DirectionalWarheadCheckpointSchema)
                {
                    warheadForwardReachCm[id] = reader.ReadInt32();
                    warheadMaxDirectMhp[id] = reader.ReadInt32();
                }
                hardpoints[id] = reader.ReadInt32();
                minSpeedMS[id] = reader.ReadSingle();
                taxiMS[id] = reader.ReadSingle();
                if (schema >= FlightMotionCheckpointSchema)
                {
                    if (isAir[id])
                    {
                        bool wings = reader.ReadBoolean();
                        int stall = reader.ReadInt32();
                        PrepareFlightLimits(id, wings, stall / 1000f);
                        flight[id].Read(reader);
                        if (flight[id].AvoidingEdge)
                        {
                            if (schema >= ScheduledAirContactCheckpointSchema)
                                flight[id].EdgeBearing = reader.ReadSingle();
                            else if (tracker.TryGet(id, out var unit))
                                flight[id].EdgeBearing = InwardBearing(unit);
                        }
                        if (schema >= ScheduledAirContactCheckpointSchema && reader.ReadBoolean())
                        {
                            airAdvisories[id] = new AirAdvisory
                            {
                                Valid = true, Dive = reader.ReadBoolean(), TerrainClearance = reader.ReadBoolean(),
                                Target = reader.ReadInt32(), Aim = new Vector2(reader.ReadSingle(), reader.ReadSingle()),
                                Steering = ReadAirVector(reader), Floor = reader.ReadSingle()
                            };
                        }
                        if (schema >= OwaApproachCheckpointSchema)
                        {
                            byte angle = reader.ReadByte();
                            if (angle != 0)
                            {
                                owaApproaches[id] = new OwaApproach
                                {
                                    Angle = angle, Target = reader.ReadInt32(), Pitch = reader.ReadInt32(), Speed = reader.ReadInt32(),
                                    X = reader.ReadSingle(), Z = reader.ReadSingle(), SetupAltitude = reader.ReadSingle(),
                                    ExtensionX = reader.ReadSingle(), ExtensionZ = reader.ReadSingle(),
                                    Deck = reader.ReadBoolean(), Committed = reader.ReadBoolean(),
                                    Extending = reader.ReadBoolean()
                                };
                            }
                        }
                    }
                }
                else
                {
                    // Older gameplay saves stored m/s and Euler angles.
                    reader.ReadSingle(); // legacy vertical acceleration
                    reader.ReadSingle(); // legacy gravity assist
                    float east = reader.ReadSingle(), north = reader.ReadSingle(), up = reader.ReadSingle();
                    float pitch = reader.ReadSingle(), roll = reader.ReadSingle();
                    if (isAir[id])
                    {
                        PrepareFlightLimits(id, IsForwardOnly(id), 0f);
                        SetAirVelocity(id, east, up, north);
                        flight[id].SetAttitude(FlightMotion.Angle(nativePositions.Heading(id)),
                            FlightMotion.Angle(pitch), -FlightMotion.Angle(roll));
                    }
                }
                landed[id] = reader.ReadBoolean();
                vaporize[id] = reader.ReadBoolean();
                if (legacyLanding)
                {
                    // Old final approaches were attached to Move and only saved
                    // a heading. Resume their destination as an explicit Land.
                    landings[id].Planned = reader.ReadBoolean();
                    reader.ReadSingle();
                }
                else
                {
                    landings[id] = new AirLandingPlan
                    {
                        Planned = reader.ReadBoolean(),
                        OnFinalApproach = reader.ReadBoolean(),
                        Heading = reader.ReadSingle(),
                        EntryX = reader.ReadSingle(),
                        EntryZ = reader.ReadSingle(),
                        EntryAgl = reader.ReadSingle(),
                        Duration = reader.ReadSingle(),
                        Elapsed = reader.ReadSingle()
                    };
                    airHoldPoints[id] = new AirHoldPoint
                    {
                        Set = reader.ReadBoolean(),
                        X = reader.ReadSingle(),
                        Z = reader.ReadSingle()
                    };
                }
                orbitSide[id] = reader.ReadInt32();
                boostUntil[id] = reader.ReadSingle();
                combatMemory.ReadUnit(reader, id);
                orders[id] = ReadOrder(reader, schema);
                if (legacyLanding && landings[id].Planned)
                {
                    if ((orders[id].order == UnitOrder.Move || orders[id].order == UnitOrder.PriorityMove) && CanLand(id))
                        orders[id].order = UnitOrder.Land;
                    ResetLandingApproach(id);
                }
                if (legacyLanding && isAir[id] && orders[id].order == UnitOrder.HoldFire)
                    airHoldPoints[id] = new AirHoldPoint { Set = true, X = orders[id].destX, Z = orders[id].destZ };
                int orderCount = ReadGameplayCount(reader);
                for (int i = 0; i < orderCount; i++)
                    queued[id].Enqueue(ReadOrder(reader, schema));
                internalSpots[id] = reader.ReadInt32();
                carrier[id] = reader.ReadInt32();
                seat[id] = reader.ReadInt32();
                int seatCount = reader.ReadInt32();
                if (seatCount < -1 || seatCount > 65536)
                    throw new InvalidDataException("Invalid transport seat count.");
                if (seatCount >= 0)
                {
                    var seats = new int[seatCount];
                    for (int i = 0; i < seats.Length; i++) seats[i] = reader.ReadInt32();
                    passengers[id] = seats;
                }

                if (schema >= MountMemoryCheckpointSchema)
                    clearanceLeg[id] = (reader.ReadInt32(), (UnitOrder)reader.ReadInt32(), reader.ReadInt64(),
                        reader.ReadBoolean(), reader.ReadSingle(), reader.ReadSingle());
                int slots = schema >= MountMemoryCheckpointSchema ? MaxSlots : 3;
                for (int i = id * MaxSlots; i < id * MaxSlots + slots; i++)
                {
                    dmg[i] = reader.ReadInt32();
                    slotWeaponIds[i] = reader.ReadInt32();
                    avoidInf[i] = reader.ReadBoolean();
                    directMounts[i] = new DirectMount(reader);
                    if (schema >= MountMemoryCheckpointSchema)
                    {
                        mountTarget[i] = schema >= GameplayCheckpointSchema ? reader.ReadInt64() : reader.ReadInt32();
                        sampleIndex[i] = reader.ReadByte();
                        if (mountTarget[i] < -(long)uint.MaxValue - 1 || mountTarget[i] > maxUnits || sampleIndex[i] > 9)
                            throw new InvalidDataException("Invalid stored mount target or aim sample.");
                        mountAim[i] = new WeaponPoint(reader.ReadInt64(), reader.ReadInt64(), reader.ReadInt64());
                    }
                }
            }

            private static void WriteOrder(BinaryWriter writer, OrderState order)
            {
                writer.Write((byte)order.order);
                writer.Write(order.destX);
                writer.Write(order.destZ);
                writer.Write(order.targetId);
                writer.Write(order.attackX);
                writer.Write(order.attackZ);
                writer.Write(order.holding);
                writer.Write(order.trenchChecked);
            }

            private static OrderState ReadOrder(BinaryReader reader, uint schema) => new OrderState
            {
                order = ReadOrderKind(reader),
                destX = reader.ReadSingle(),
                destZ = reader.ReadSingle(),
                targetId = reader.ReadInt32(),
                attackX = reader.ReadSingle(),
                attackZ = reader.ReadSingle(),
                holding = reader.ReadBoolean(),
                trenchChecked = schema >= TrenchCheckCheckpointSchema && reader.ReadBoolean()
            };

            // Value 1 previously sought cover. Saved units now hold fire in place.
            private static UnitOrder ReadOrderKind(BinaryReader reader)
            {
                byte value = reader.ReadByte();
                return value == 1 ? UnitOrder.HoldFire : (UnitOrder)value;
            }
        }

        private static int ReadGameplayCount(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0) throw new InvalidDataException("Invalid gameplay checkpoint count.");
            return count;
        }
    }
}
