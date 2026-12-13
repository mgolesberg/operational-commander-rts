using System.IO;
using OCP;

namespace Sim.Core
{
    public sealed partial class Simulation
    {
        // Indexed by stable gameplay unit ID, independently of tracker or shot batch order.
        internal sealed class GameplayCombatMemory
        {
            private struct Crest
            {
                private const int HillProminenceCm = 600;
                private const long DebuffUs = 10000000L;

                private int lowWater;
                private bool armed;
                private long debuffUntil;
                private bool crested;

                internal void NoteGround(int height, long now)
                {
                    if (!armed || height < lowWater)
                    {
                        lowWater = height;
                        armed = true;
                    }
                    else if (height - lowWater >= HillProminenceCm)
                    {
                        lowWater = height;
                        debuffUntil = now + DebuffUs;
                        crested = true;
                    }
                }

                internal bool IsDebuffed(long now) => crested && now < debuffUntil;

                internal void WriteState(BinaryWriter writer)
                {
                    writer.Write(lowWater);
                    writer.Write(armed);
                    writer.Write(debuffUntil);
                    writer.Write(crested);
                }

                internal void ReadState(BinaryReader reader)
                {
                    lowWater = reader.ReadInt32();
                    armed = reader.ReadBoolean();
                    debuffUntil = reader.ReadInt64();
                    crested = reader.ReadBoolean();
                }
            }

            private readonly Crest[] crests;
            private readonly SimDirectFire.SimFlankMemory[] flanks;

            internal GameplayCombatMemory(int capacity)
            {
                crests = new Crest[capacity];
                flanks = new SimDirectFire.SimFlankMemory[capacity];
            }

            internal void ResetUnit(int id, DirectFireDomain domain)
            {
                crests[id] = default;
                flanks[id] = domain == DirectFireDomain.Infantry ? null : new SimDirectFire.SimFlankMemory();
            }

            internal void NoteGround(int id, int heightCm, long nowUs) => crests[id].NoteGround(heightCm, nowUs);

            internal bool IsCrested(int id, long nowUs) => crests[id].IsDebuffed(nowUs);

            internal bool WouldFlank(int id, long nowMs, long dxUm, long dzUm)
            {
                var memory = flanks[id];
                return memory != null && memory.WouldFlank(nowMs, (int)SimBallistics.Atan2Udeg(dxUm, dzUm));
            }

            internal int RecordHit(int id, long nowMs, long dxUm, long dzUm)
            {
                var memory = flanks[id];
                return memory == null ? 1000 : memory.RecordAndBonus(nowMs, (int)SimBallistics.Atan2Udeg(dxUm, dzUm));
            }

            internal void WriteUnit(BinaryWriter writer, int id)
            {
                crests[id].WriteState(writer);
                writer.Write(flanks[id] != null);
                flanks[id]?.WriteState(writer);
            }

            internal void ReadUnit(BinaryReader reader, int id)
            {
                crests[id].ReadState(reader);
                if (reader.ReadBoolean())
                {
                    flanks[id] = new SimDirectFire.SimFlankMemory();
                    flanks[id].ReadState(reader);
                }
            }
        }
    }
}
