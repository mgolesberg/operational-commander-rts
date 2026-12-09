using System;
using System.IO;
using Sim.Tests;

if (args.Length == 0)
{
    DeterminismChecks.Verify();
    string terrainCsv = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv"));
    TerrainContentChecks.Run(terrainCsv);
    GroupOrderChecks.Run(terrainCsv);
    GroupPacingChecks.Run(terrainCsv);
    OrderAuthorityChecks.Run(terrainCsv);
}
else if (args.Length == 1 && args[0] == "regressions")
    RegressionChecks.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv")));
else if ((args[0] == "benchmark" || args[0] == "benchmark-indexed") && args.Length == 3)
    CoreBenchmark.Run(int.Parse(args[1]), int.Parse(args[2]), args[0] == "benchmark-indexed");
else if (args[0] == "benchmark-groups" && (args.Length == 3 || args.Length == 4))
    GroupBenchmark.Run(int.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? int.Parse(args[3]) : 0);
else throw new ArgumentException("Use no arguments for checks, regressions for the gameplay regression suite, or benchmark <map km> <unit count>, benchmark-indexed <map km> <unit count>, or benchmark-groups <map km> <unit count> [warmup ticks].");
