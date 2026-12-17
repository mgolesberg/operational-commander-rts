using System;
using System.Globalization;
using System.IO;
using System.Linq;
using OCP.Editor;

internal static class MovementCardChecks
{
    public static void Run()
    {
        foreach (var (asset, card) in new[] {
            ("BigBrother", "Vehicles/Big Brother"),
            ("Grunt", "Basic/Grunt_Infantry_Base"),
            ("PulsarBuggy", "Basic/Pulsar Buggy"),
            ("SelfPropelledMediumMortar", "Basic/Sub-Orbital SPG"),
            ("BattlestarTank", "Vehicles/Tank, Battlestar"),
            ("IronCurtainTank", "Vehicles/Tank, Iron Curtain") })
        {
            var movement = GroundMovement.Read($"../docs-rts/Units/{card}.md");
            var lines = File.ReadAllLines($"Assets/_Project/Data/Units/{asset}.asset");
            void Check(string key, float value)
            {
                var line = lines.Single(l => l.StartsWith("  " + key + ":", StringComparison.Ordinal));
                float expected = float.Parse(line.Split(':')[1], CultureInfo.InvariantCulture);
                if (expected != value) throw new Exception($"{asset} {key}: asset {expected:R}, card {value:R}");
            }
            if (asset == "BigBrother")
            {
                Check("rotationDegS", 90f);
                Check("locomotionClass", 4f);
            }
            Check("topSpeedForwardMS", movement.Forward);
            Check("topSpeedReverseMS", movement.Reverse);
            Check("accelerationForwardMS2", movement.ForwardAcceleration);
            Check("accelerationReverseMS2", movement.ReverseAcceleration);
            Check("brakingMS2", movement.Braking);
            Console.WriteLine($"{asset}: all five fields match exactly.");
        }

        string[] valid = { "top_speed_forward_km_h:: 36 # example", "s_to_top_speed_foward:: 2",
            "top_speed_reverse_km_h:: 14.4", "s_to_top_speed_reverse:: 2", "s_to_break_from_top_speed:: 0.5" };
        var sample = new GroundMovement("example", valid);
        if (sample.Forward != 10 || sample.ForwardAcceleration != 5 || sample.Reverse != 4 ||
            sample.ReverseAcceleration != 2 || sample.Braking != 20) throw new Exception("Conversion failed");
        foreach (var invalid in new[] { valid[..4], valid.Append(valid[0]).ToArray(),
            valid[..4].Append("s_to_break_from_top_speed:: 0").ToArray(),
            valid[..4].Append("s_to_break_from_top_speed:: NaN").ToArray() })
        {
            try { _ = new GroundMovement("invalid", invalid); }
            catch (InvalidDataException) { continue; }
            throw new Exception("Invalid card accepted");
        }
        Console.WriteLine("Example and invalid movement cards passed.");
    }
}
