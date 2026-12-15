using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Sim.Core;

// Compare the accepted table with every live asset before sampling the gameplay equations.
internal static class GroundProposal
{
    const int N = 100000;
    static readonly int[] Open = new int[9];
    static decimal Number(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);
    static int Mhp(string s) => checked(int.Parse(s, CultureInfo.InvariantCulture) * 1000);

    static decimal Field(string asset, string key)
    {
        var prefix = key + ": ";
        return Number(File.ReadLines(asset).Select(line => line.Trim())
            .Single(line => line.StartsWith(prefix, StringComparison.Ordinal)).Substring(prefix.Length));
    }

    static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    // Integral of max(0, base * uniform[0.5,1.5) - armor).
    static double Mean(double damage, double armor)
    {
        if (damage == 0 || damage * 1.5 <= armor) return 0;
        if (damage * .5 >= armor) return damage - armor;
        return Math.Pow(1.5 * damage - armor, 2) / (2 * damage);
    }

    internal static void Run()
    {
        var scaleCheck = new ExplosionEquations(0, 200, 4000, 0);
        Require(scaleCheck.LastBlastCm == OCP.BalanceMatrix.BlastScaleCm, "default blast scale");
        var rows = File.ReadLines("Docs/explosives_v0.2.0.md").SkipWhile(line => !line.StartsWith("# Groundburst gameplay")).TakeWhile(line => line != "## Verification")
            .Where(line => line.StartsWith("| ")).Select(line => line.Split('|').Select(s => s.Trim()).ToArray()).ToArray();
        var units = rows.Where(r => r.Length == 7).Skip(1).ToArray();
        var weapons = rows.Where(r => r.Length == 5).Skip(1).ToArray();
        Require(units.Length == 4 && weapons.Length == 15, "Live table size");
        Require(weapons.Select(r => r[1]).Distinct().Count() == 15 && weapons.Any(r => r[1] == "Shell155mmGround")
            && units.Any(r => r[1] == "IronCurtainTank"), "Unique rows and required tank fixture");
        int[] direct = new int[4], armor = new int[4];
        for (int j = 0; j < units.Length; j++)
        {
            var u = units[j];
            string asset = "Assets/_Project/Data/Units/" + u[1] + ".asset";
            direct[j] = Mhp(u[3]);
            armor[j] = Mhp(u[4]);
            Require(Field(asset,"health") == Mhp(u[2]) && Field(asset,"directArmor") == direct[j] &&
                Field(asset,"blastArmor") == armor[j], u[1] + " changed");
        }
        Require(armor[1] == OCP.BalanceMatrix.BuggyBlastArmor && armor[3] == OCP.BalanceMatrix.TankBlastArmor, "vehicle blast armor");
        var blast = weapons.ToDictionary(w => w[1], w => Mhp(w[2]));
        Require(blast["Shell155mmGround"] == 165000, "Keep the 155 mm blast proposal");
        int reference = blast["Bomb250lbGround"];
        Require(blast["Shell155mmGround"] < blast["Rocket227mmGround"] &&
            blast["Rocket227mmGround"] < reference, "Blast progression");
        foreach (int weight in new[] { 500, 1000, 2000 })
            Require(blast[$"Bomb{weight}lbGround"] == (long)reference * (weight / 250), "Bomb scaling");
        Require(blast["Warhead50kg"] == reference && blast["Rocket300mmGround"] == blast["Bomb500lbGround"],
            "Matched blast values");
        var totals = new System.Collections.Generic.Dictionary<string, long[]>();
        Console.WriteLine("Clear mean HP before cap | full-health defeat % in unit table order");
        foreach (var w in weapons)
        {
            string name = w[1], file = "Assets/_Project/Data/Weapons/Explosives/" + name + ".asset";
            int Cm(string field) => (int)(Field(file,field) * 100);
            int l = Cm("lethalRadiusM"), c = Cm("casualtyRadiusM");
            if (name == "Grenade") Require(l == OCP.BalanceMatrix.GrenadeLethalCm && c == OCP.BalanceMatrix.GrenadeCasualtyCm, name + " radii");
            if (name == "Mortar60mmGround") Require(l == OCP.BalanceMatrix.Mortar60LethalCm && c == 2000, name + " radii");
            int b = Mhp(w[2]), f = Mhp(w[3]);
            Require(Field(file,"maxBlastDamage") * 1000 == b && Field(file,"maxFragDamage") * 1000 == f, name + " live stats");
            decimal baseline = decimal.Round(2.5m * Field(file,"tntEquivalentKg") + .375m);
            if (name != "Shell155mmGround" && name != "Rocket227mmGround" && name != "Rocket300mmGround" &&
                !name.StartsWith("Bomb") && name != "Warhead50kg")
                Require(b == baseline * 1000, name + " rounded baseline");
            Require(b >= 0 && armor.All(a => a >= 0), name + " nonnegative stats");
            Require(name.StartsWith("Warhead") ? f == 0 : f >= 20000, name + " frag");
            if (name == "Grenade" || name == "Mortar60mmGround") Require(b == 1000, name);
            if (name == "Grenade") Require(f == 20000, name);
            var eq = new ExplosionEquations(l,c,b,f);
            Require(eq.Warnings == ExplosionWarnings.None, name + " calibration");
            var seeds = new SimXorShift(1234);
            long[] sums = new long[4];
            totals.Add(name, sums);
            long[] losses = new long[4];
            int[] defeats = new int[4];
            int[] health = units.Select(u => Mhp(u[2])).ToArray();
            int lethal = 0, casualty = 0, overNine = 0, tail = 0;
            var fragOnly = new ExplosionEquations(l,c,0,f);
            for (int i = 0; i < N; i++)
            {
                uint seed = (uint)seeds.NextQ30();
                if (fragOnly.ResolveMhp(l,5000,Open,0,false,false,0,0,seed) > 10000) lethal++;
                int atCasualty = fragOnly.ResolveMhp(c,5000,Open,0,false,false,0,0,seed);
                if (atCasualty > 4000) casualty++;
                if (atCasualty > 9000) overNine++;
                if (fragOnly.ResolveMhp(4*c,5000,Open,0,false,false,0,0,seed) > 0) tail++;
                Require(fragOnly.ResolveMhp(5*c,5000,Open,0,false,false,0,0,seed) == 0, "fragment cutoff");
                for (int j = 0; j < units.Length; j++)
                {
                    int damage = eq.ResolveMhp(0,5000,Open,0,false,false,direct[j],armor[j],seed);
                    sums[j] += damage;
                    losses[j] += Math.Min(damage, health[j]);
                    if (damage >= health[j]) defeats[j]++;
                }
            }
            Console.WriteLine($"Fragmentation {name}: >10 at L {lethal}, >4 at C {casualty}, >9 at C {overNine}, hits at 4C {tail} of {N}");
            Require(tail < N / 10, name + " tail");
            Require(f == 0 ? lethal + casualty + overNine == 0 :
                lethal > .95*N && Math.Abs(casualty - .5*N) <= .005*N && overNine < .25*N, name + " anchors");
            for (int j = 0; j < units.Length; j++)
            {
                double expected = Mean(b,armor[j]) + Mean(f,direct[j]);
                Require(Math.Abs(sums[j] / (double)N - expected) <= .005 * (b + f) + 2, name + " mean " + units[j][1]);
                if (name == "Shell155mmGround" && units[j][1] == "IronCurtainTank")
                {
                    double target = .9 * health[j];
                    Require(expected >= target && sums[j] / (double)N >= target, "155 mm mean before tank health cap");
                    Console.WriteLine($"Tank target {target/1000:F0}, expected {expected/1000:F0}, observed {sums[j]/(1000.0*N):F3}, mean HP lost {losses[j]/(1000.0*N):F3}");
                }
            }
            Console.WriteLine($"{name,-20} {string.Join(" ", sums.Select(s => (s/(1000.0*N)).ToString("F1")))} | {string.Join(" ", defeats.Select(k => (100.0*k/N).ToString("F1")))}");
        }
        for (int j = 0; j < units.Length; j++)
        {
            Require(totals["Shell155mmGround"][j] < totals["Rocket227mmGround"][j] &&
                totals["Rocket227mmGround"][j] < totals["Bomb250lbGround"][j], "Combined progression " + units[j][1]);
            Require(totals["Rocket300mmGround"][j] == totals["Bomb500lbGround"][j], "Matched contact damage");
        }
        Console.WriteLine("Verified 15 live assets against four units.");
    }
}
