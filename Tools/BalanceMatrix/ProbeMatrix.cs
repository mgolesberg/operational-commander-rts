// Standing balance matrix: mean seconds-to-kill for 7 shooters x 5
// targets, full pipeline (dispersed aim + ray resolve + armor + flank).
// Rerun + report EVERY time weapon or unit stats change.
//
//   UPDATE THIS STAT BLOCK WHEN STATS CHANGE (mirror the weapons DB +
//   unit healths). Everything below derives from it.
//
// Deterministic: fixed seeds, hashed per trial, invariant formatting.
// Same stats = byte-identical table. C# 5 only (harness compiler).
namespace OCP
{
    public static class BalanceMatrix
    {
        // ---- stat block (mirror ocp-rts-notes) ----
        const float RifleDamage = 19f;
        const float RiflePeriod = 2f;
        const float RifleAcc = 0.34f;
        const float PulsarDamage = 13.333333f;
        const float PulsarPeriod = 0.75f;
        const float PulsarAcc = 0.24f;
        const float ACDamage = 24f;
        const float ACPeriod = 1f;
        const float ACAcc = 0.30f;
        const float MidDamage = 56f;
        const float MidPeriod = 3f;
        const float MidAcc = 0.40f;
        const float CannonDamage = 132f;
        const float CannonPeriod = 8f;
        const float CannonAcc = 0.50f;
        const float CannonTraverseDeg = 360f;
        const float CannonTraverseDegS = 30f;
        const int BuggyExteriorSpots = 4;
        const int MortarExteriorSpots = 8;
        const int TankExteriorSpots = 12;
        const float BuggyHP = 48f;
        const float TankHP = 180f;
        const float BuggyLengthM = 6f;
        const float BuggyWidthM = 3f;
        const float BuggyHeightM = 2.5f;
        const float TankLengthM = 6.86f;
        const float TankWidthM = 3.6f;
        const float TankHeightM = 2.26f;
        const int BuggyDirectArmor = 4;
        const int TankDirectArmor = 14;
        const float ArmorMin = 0.5f;
        const float ArmorMax = 0.9f;
        // The direct matrix does not model propelled deliveries. Record the scenario
        // load and cadence here so the gate output identifies the indirect revision.
        const int MortarCapacity = 114;
        const float MortarForwardSpeed = 17.78f;
        const float MortarReverseSpeed = 2.5f;
        const float MortarTurnRate = 48f;
        const float InfantryBraking = 8f;
        const float BuggyBraking = 70f;
        const float TankBraking = 35f;
        const float MortarBraking = 48f;
        const float MortarRapidPeriod = 2f;
        const float MortarSustainedPeriod = 4f;
        // ---- end stat block ----

        const float RangeM = 300f;
        const int InfTrials = 200;
        const int GunTrials = 400;

        static uint HashSeed(uint z)
        {
            z += 0x9E3779B9u;
            z = (z ^ (z >> 15)) * 0x85EBCA6Bu;
            z = (z ^ (z >> 13)) * 0xC2B2AE35u;
            z = z ^ (z >> 16);
            return z;
        }

        static string F1(float v)
        {
            return v.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        }

        static DirectShot MakeShot(float ox, float oy, float oz, float ax, float ay, float az,
            float baseDamage)
        {
            float dx, dy, dz;
            DirectFire.AimDirection(ox, oy, oz, ax, ay, az, out dx, out dy, out dz);
            DirectShot s;
            s.ox = ox; s.oy = oy; s.oz = oz;
            s.dx = dx; s.dy = dy; s.dz = dz;
            s.maxDistance = 5000f; s.baseDamage = baseDamage; s.excludeIndex = -1;
            s.coverMultiplier = 1f;
            s.domain = DirectFireDomain.Vehicle;
            return s;
        }

        static float Fire(ref XorShift rng, float ox, float oy, float oz,
            float tx, float ty, float tz, float sigma, float baseDamage,
            CombatBody[] bodies, BodyArmor[] armor, FlankMemory[] mem, float now,
            DirectShot[] shots, DirectHit[] hits, IShotOcclusion terrain)
        {
            float ax, ay, az;
            DirectAim.DisperseAim(ref rng, ox, oy, oz, tx, ty, tz, sigma,
                out ax, out ay, out az);
            shots[0] = MakeShot(ox, oy, oz, ax, ay, az, baseDamage);
            DirectFire.ResolveBrute(shots, 1, bodies, bodies.Length, armor, mem, now,
                null, null, ref rng, hits, occlusion: terrain);
            return hits[0].damage;
        }

        // N riflemen volley-firing from an arc (full circle when span is 360).
        // Flanked columns pre-seed one memory entry so the flank is live
        // from the first volley; plain columns let it emerge. Reports mean
        // seconds to kill (timestamp of the killing volley) and mean shots
        // fired (volleys stop at the killing shot: no overkill padding).
        static void InfCell(int count, float arcCenterDeg, float arcSpanDeg,
            CombatBody body, BodyArmor[] armor, float hp, bool preseed, float preseedDeg,
            float sigma, uint seedBase, out float meanSeconds, out float meanShots, IShotOcclusion terrain)
        {
            var bodies = new CombatBody[] { body };
            var shots = new DirectShot[1];
            var hits = new DirectHit[1];
            var total = 0.0;
            var fired = 0.0;
            for (var t = 0; t < InfTrials; t++)
            {
                var rng = new XorShift(HashSeed(seedBase + (uint)t));
                var mem = new FlankMemory[] { new FlankMemory() };
                if (preseed)
                    mem[0].RecordAndBonus(-1f, preseedDeg * System.MathF.PI / 180f);
                var dealt = 0f;
                var volleys = 0;
                var trialShots = 0;
                while (dealt < hp && volleys < 200)
                {
                    for (var k = 0; k < count; k++)
                    {
                        // Full circle wraps (k/N); arcs spread edge to edge.
                        var bearing = arcSpanDeg >= 360f
                            ? k * 360f / count
                            : arcCenterDeg - arcSpanDeg / 2f
                                + (count > 1 ? k * arcSpanDeg / (count - 1) : 0f);
                        var rad = bearing * System.MathF.PI / 180f;
                        var mx = RangeM * System.MathF.Sin(rad);
                        var mz = RangeM * System.MathF.Cos(rad);
                        dealt += Fire(ref rng, mx, 1.2f, mz, 0f, 1.5f, 0f,
                            sigma, RifleDamage, bodies, armor, mem,
                            volleys * RiflePeriod, shots, hits, terrain);
                        trialShots++;
                        if (dealt >= hp)
                            break;
                    }
                    volleys++;
                }
                total += (volleys - 1) * RiflePeriod;
                fired += trialShots;
            }
            meanSeconds = (float)(total / InfTrials);
            meanShots = (float)(fired / InfTrials);
        }

        // One gun firing from a fixed bearing until the target dies.
        static void GunCell(float damage, float period, float sigma, float shooterDeg,
            CombatBody body, BodyArmor[] armor, float hp, bool preseed, float preseedDeg,
            uint seedBase, out float meanSeconds, out float meanShots, IShotOcclusion terrain)
        {
            var bodies = new CombatBody[] { body };
            var shots = new DirectShot[1];
            var hits = new DirectHit[1];
            var rad = shooterDeg * System.MathF.PI / 180f;
            var mx = RangeM * System.MathF.Sin(rad);
            var mz = RangeM * System.MathF.Cos(rad);
            var total = 0.0;
            var fired = 0.0;
            for (var t = 0; t < GunTrials; t++)
            {
                var rng = new XorShift(HashSeed(seedBase + (uint)t));
                var mem = new FlankMemory[] { new FlankMemory() };
                if (preseed)
                    mem[0].RecordAndBonus(-1f, preseedDeg * System.MathF.PI / 180f);
                var dealt = 0f;
                var n = 0;
                while (dealt < hp && n < 2000)
                {
                    dealt += Fire(ref rng, mx, 2f, mz, 0f, 1.5f, 0f,
                        sigma, damage, bodies, armor, mem, n * period, shots, hits, terrain);
                    n++;
                }
                total += (n - 1) * period;
                fired += n;
            }
            meanSeconds = (float)(total / GunTrials);
            meanShots = (float)(fired / GunTrials);
        }

        public static string Run()
        {
            return Run(null);
        }

        public static string Run(IShotOcclusion terrain)
        {
            var failures = 0;
            var text = new System.Text.StringBuilder();
            text.AppendLine("Exterior transport seats (buggy / mortar / tank): "
                + BuggyExteriorSpots + " / " + MortarExteriorSpots + " / " + TankExteriorSpots
                + ". Duel cells use unloaded units.");
            text.AppendLine("Transport combat: 1m seated profile, 25% interior hit chance on penetration, "
                + "25% hull damage transferred on an interior hit, 25% max HP emergency exit damage.");
            text.AppendLine("81mm mortar scenario: " + MortarCapacity + " rounds, "
                + MortarRapidPeriod + "s rapid, " + MortarSustainedPeriod + "s sustained (checked in Unity).");
            var sigRifle = DirectAim.SigmaFromAccuracy(RifleAcc);
            var sigPulsar = DirectAim.SigmaFromAccuracy(PulsarAcc);
            var sigAC = DirectAim.SigmaFromAccuracy(ACAcc);
            var sigMid = DirectAim.SigmaFromAccuracy(MidAcc);
            var sigCannon = DirectAim.SigmaFromAccuracy(CannonAcc);

            CombatBody buggy;
            buggy.x = 0f; buggy.z = 0f;
            buggy.halfWidth = BuggyWidthM * 0.5f; buggy.halfLength = BuggyLengthM * 0.5f; buggy.topY = BuggyHeightM;
            CombatBody tank;
            tank.x = 0f; tank.z = 0f;
            tank.halfWidth = TankWidthM * 0.5f; tank.halfLength = TankLengthM * 0.5f; tank.topY = TankHeightM;
            var buggyArmor = new BodyArmor[1];
            buggyArmor[0].directArmor = BuggyDirectArmor;
            var tankArmor = new BodyArmor[1];
            tankArmor[0] = BodyArmor.FromYaw(0f, ArmorMin, ArmorMax);
            tankArmor[0].directArmor = TankDirectArmor;

            text.AppendLine("Carrier motion: " + MortarForwardSpeed + " m/s forward, " + MortarReverseSpeed + " m/s reverse, " + MortarTurnRate + " deg/s yaw.");
            text.AppendLine("Braking (m/s^2), recorded separately from combat: infantry " + InfantryBraking
                + ", buggy " + BuggyBraking + ", tank " + TankBraking + ", mortar carrier " + MortarBraking + ".");
            text.AppendLine("Balance matrix: mean seconds to kill @300m (deterministic).");
            text.AppendLine("Tank cannon traverse: " + CannonTraverseDeg + " deg at " + CannonTraverseDegS
                + " deg/s; timing starts with aim aligned.");
            text.AppendLine("Accuracy profiles use a 1 x 1 m target at " + DirectAim.ReferenceRangeM + " m.");
            text.AppendLine("Stats: rifle " + RifleDamage + "/" + RiflePeriod + "s"
                + " pulsar " + PulsarDamage + "/" + PulsarPeriod + "s"
                + " AC " + ACDamage + "/" + ACPeriod + "s"
                + " mid " + MidDamage + "/" + MidPeriod + "s"
                + " cannon " + CannonDamage + "/" + CannonPeriod + "s"
                + " buggyHP " + BuggyHP + " tankHP " + TankHP
                + " armor " + ArmorMin + "-" + ArmorMax + ".");
            text.AppendLine(string.Format("shooter  | {0,14} | {1,14} | {2,14} | {3,14} | {4,14} |",
                "buggy", "buggyFlanked", "tankFrontal", "tankSide", "tankSideFl"));
            text.AppendLine("Cells read: mean seconds (mean shots). Buggy direct armor "
                + BuggyDirectArmor + ", tank direct armor " + TankDirectArmor + ".");

            uint cell = 0;
            cell = EmitInfRow(text, 4, sigRifle, buggy, tank, buggyArmor, tankArmor, cell,
                ref failures, terrain);
            cell = EmitInfRow(text, 6, sigRifle, buggy, tank, buggyArmor, tankArmor, cell,
                ref failures, terrain);
            cell = EmitInfRow(text, 8, sigRifle, buggy, tank, buggyArmor, tankArmor, cell,
                ref failures, terrain);
            cell = EmitGunRow(text, "browning ", PulsarDamage, PulsarPeriod, sigPulsar,
                buggy, tank, buggyArmor, tankArmor, cell, ref failures, terrain);
            cell = EmitGunRow(text, "asteroid ", ACDamage, ACPeriod, sigAC,
                buggy, tank, buggyArmor, tankArmor, cell, ref failures, terrain);
            cell = EmitGunRow(text, "midcan  ", MidDamage, MidPeriod, sigMid,
                buggy, tank, buggyArmor, tankArmor, cell, ref failures, terrain);
            EmitGunRow(text, "tnkcannon", CannonDamage, CannonPeriod, sigCannon,
                buggy, tank, buggyArmor, tankArmor, cell, ref failures, terrain);

            if (failures == 0)
                text.AppendLine("MATRIX OK (35 cells, all finite)");
            else
                text.AppendLine("MATRIX FAILURES: " + failures);
            return text.ToString();
        }

        static uint EmitInfRow(System.Text.StringBuilder text, int count, float sigma,
            CombatBody buggy, CombatBody tank, BodyArmor[] buggyArmor, BodyArmor[] tankArmor,
            uint baseSeed, ref int failures, IShotOcclusion terrain)
        {
            var label = "inf" + count + (count < 10 ? "     " : "    ");
            text.Append(label);
            text.Append("| ");
            float sec;
            float num;
            InfCell(count, 0f, 360f, buggy, buggyArmor, BuggyHP,
                false, 0f, sigma, baseSeed + 1000u, out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            InfCell(count, 0f, 360f, buggy, buggyArmor, BuggyHP,
                true, 90f, sigma, baseSeed + 2000u, out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            InfCell(count, 0f, 100f, tank, tankArmor, TankHP,
                false, 0f, sigma, baseSeed + 3000u, out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            InfCell(count, 120f, 100f, tank, tankArmor, TankHP,
                false, 0f, sigma, baseSeed + 4000u, out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            InfCell(count, 120f, 100f, tank, tankArmor, TankHP,
                true, 210f, sigma, baseSeed + 5000u, out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            text.AppendLine();
            return baseSeed + 10000u;
        }

        static uint EmitGunRow(System.Text.StringBuilder text, string label, float damage,
            float period, float sigma, CombatBody buggy, CombatBody tank,
            BodyArmor[] buggyArmor, BodyArmor[] tankArmor, uint baseSeed, ref int failures, IShotOcclusion terrain)
        {
            text.Append(label);
            text.Append("| ");
            float sec;
            float num;
            GunCell(damage, period, sigma, 0f,
                buggy, buggyArmor, BuggyHP, false, 0f, baseSeed + 1000u,
                out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            GunCell(damage, period, sigma, 0f,
                buggy, buggyArmor, BuggyHP, true, 90f, baseSeed + 2000u,
                out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            GunCell(damage, period, sigma, 0f,
                tank, tankArmor, TankHP, false, 0f, baseSeed + 3000u,
                out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            GunCell(damage, period, sigma, 90f,
                tank, tankArmor, TankHP, false, 0f, baseSeed + 4000u,
                out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            GunCell(damage, period, sigma, 90f,
                tank, tankArmor, TankHP, true, 180f, baseSeed + 5000u,
                out sec, out num, terrain);
            failures += EmitCell(text, sec, num);
            text.AppendLine();
            return baseSeed + 10000u;
        }

        static int EmitCell(System.Text.StringBuilder text, float seconds, float shots)
        {
            var cell = F1(seconds) + " (" + F1(shots) + ")";
            text.Append(cell.PadLeft(14));
            text.Append(" | ");
            return seconds < 300f ? 0 : 1;
        }
    }
}
