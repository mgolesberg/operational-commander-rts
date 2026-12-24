namespace Sim.Core
{
    public sealed partial class Simulation
    {
        internal void ClearUnusedBenchmarkAim() => gameplayOrders.ClearUnusedBenchmarkAim();

        public partial class GameplayUnits
        {
            internal void ClearUnusedBenchmarkAim()
            {
                for (int i = 0; i < mountAim.Length; i++)
                    if (mountTarget[i] == 0) mountAim[i] = default;
            }
        }
    }
}
