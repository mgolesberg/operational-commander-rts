using Sim.Core;
using Sim.Protocol;

namespace Sim.Runner
{
    public static class HeadlessRunner
    {
        public static void Run(Simulation simulation, Command[][] ticks)
        {
            foreach (Command[] batch in ticks) simulation.Step(batch);
        }
    }
}
