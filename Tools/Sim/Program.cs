using System;
using System.IO;
using Sim.Tests;

if (args.Length == 0)
{
    DeterminismChecks.Verify();
    AuthoredMapChecks.Run(Path.Combine(AppContext.BaseDirectory, "MapFixture.txt"));
    string terrainCsv = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv"));
    TerrainContentChecks.Run(terrainCsv);
    GroupOrderChecks.Run(terrainCsv);
    GroupPacingChecks.Run(terrainCsv);
    OrderAuthorityChecks.Run(terrainCsv);
    CombatSceneChecks.Run();
    InfantryChecks.Run();
    ArtilleryBurstChecks.Run();
    PropelledEngagementChecks.Run();
    CrucibleBattleChecks.Run();
    CrucibleAssaultChecks.Run();
    AirChecks.Run();
    WitnessChecks.Run();
    QuadChecks.Run();
    SharkChecks.Run();
    RotationChecks.Run();
    TargetAcquisitionChecks.Run();
    ExplosiveDudChecks.Run();
}
else if (args[0] == "export-editor-presets")
    LargeMapEditorChecks.Export();
else if (args[0] == "large-map-editor")
    LargeMapEditorChecks.Run();
else if (args[0] == "authored-map")
    AuthoredMapChecks.Run(args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "MapFixture.txt"));
else if (args[0] == "crucible")
    CrucibleBattleChecks.Run();
else if (args[0] == "crucible-assault")
    CrucibleAssaultChecks.Run();
else if (args[0] == "air")
    AirChecks.Run();
else if (args[0] == "witness")
    WitnessChecks.Run();
else if (args[0] == "quad")
    QuadChecks.Run();
else if (args[0] == "shark")
    SharkChecks.Run();
else if (args[0] == "target-acquisition")
    TargetAcquisitionChecks.Run();
else if (args[0] == "explosive-dud")
    ExplosiveDudChecks.Run();
else if (args[0] == "rotation")
    RotationChecks.Run();
else if (args[0] == "movement-cards")
    MovementCardChecks.Run();
else if (args[0] == "combat-scenes")
    CombatSceneChecks.Run();
else if (args[0] == "infantry")
    InfantryChecks.Run();
else if (args[0] == "engagement")
    PropelledEngagementChecks.Run();
else if (args[0] == "artillery-burst")
    ArtilleryBurstChecks.Run();
else if (args[0] == "benchmark-barrage")
    BarrageBenchmark.Run(args.Length > 1 ? int.Parse(args[1]) : 1000, args.Length > 2 && args[2] == "gate");
else if (args.Length == 1 && args[0] == "benchmark-rays")
    TerrainRayChecks.Benchmark();
else if (args.Length == 1 && args[0] == "unitcommands")
    Environment.ExitCode = OCP.UnitCommandVerify.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv")));
else if (args.Length == 1 && args[0] == "trenchrat")
    Environment.ExitCode = OCP.TrenchRatVerify.Run();
else if (args.Length == 1 && args[0] == "armor")
    Environment.ExitCode = OCP.ArmorVerify.Run();
else if (args.Length == 1 && args[0] == "balance")
{
    string table = OCP.BalanceMatrix.Run();
    Console.Write(table);
    if (!table.Contains("MATRIX OK")) Environment.ExitCode = 1;
}
else if (args.Length == 1 && args[0] == "groundproposal")
    GroundProposal.Run();
else if (args.Length == 1 && args[0] == "blastprobe")
    Environment.ExitCode = OCP.BlastProbe.Run();
else if (args.Length == 1 && args[0] == "regressions")
    RegressionChecks.Run(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TerrainSpeed.csv")));
else if ((args[0] == "benchmark" || args[0] == "benchmark-indexed") && args.Length == 3)
    CoreBenchmark.Run(int.Parse(args[1]), int.Parse(args[2]), args[0] == "benchmark-indexed");
else if (args[0] == "fixedball" && args.Length == 1)
    Environment.ExitCode = FixedBallistics.Run();
else if (args[0] == "simdamage" && args.Length == 1)
    Environment.ExitCode = SimDamageParity.Run();
else if (args[0] == "simdirect" && args.Length == 1)
    Environment.ExitCode = SimDirectFireParity.Run();
else if (args[0] == "simaim" && args.Length == 1)
    Environment.ExitCode = SimAimParity.Run();
else if (args[0] == "simresolve" && args.Length == 1)
    Environment.ExitCode = SimResolveParity.Run();
else if (args[0] == "simfire" && args.Length == 1)
    Environment.ExitCode = OCP.SimFireParity.Run();
else if (args[0] == "benchmark-groups" && (args.Length == 3 || args.Length == 4))
    GroupBenchmark.Run(int.Parse(args[1]), int.Parse(args[2]), args.Length == 4 ? int.Parse(args[3]) : 0);
else throw new ArgumentException("Use no arguments for checks, regressions for the gameplay regression suite, or benchmark <map km> <unit count>, benchmark-indexed <map km> <unit count>, or benchmark-groups <map km> <unit count> [warmup ticks].");
