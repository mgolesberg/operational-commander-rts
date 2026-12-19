using Sim.Core;
// Standing balance matrix: mean seconds-to-kill for 7 shooters x 5
// targets, full pipeline (dispersed aim + ray resolve + armor + flank).
// Rerun and report only when unit stats or direct weapon stats change.
//
//   UPDATE THIS STAT BLOCK WHEN STATS CHANGE (mirror the weapons DB +
//   unit healths). Damage and HP are milli-HP integers, like the defs.
//   Everything below derives from it.
//
// Deterministic: fixed seeds, hashed per trial, invariant formatting.
// Same stats = byte-identical table.
namespace OCP
{
    public static class BalanceMatrix
    {
        // ---- stat block (mirror ocp-rts-notes) ----
        // Also checked by the groundproposal gate against the authored assets.
        internal const int BlastScaleCm = 500;
        internal const int GrenadeLethalCm = 500;
        internal const int GrenadeCasualtyCm = 1500;
        internal const int Mortar60LethalCm = 500;
        const int RifleDamage = 29000;
        const float RiflePeriod = 3f;
        const float RifleAcc = 0.34f;
        const int PulsarDamage = 12000;
        const float PulsarPeriod = 0.75f;
        const float PulsarAcc = 0.24f;
        const int ACDamage = 24000;
        const float ACPeriod = 1f;
        const float ACAcc = 0.30f;
        const int MidDamage = 76000;
        const float MidPeriod = 3f;
        const float MidAcc = 0.30f;
        const int CannonDamage = 132000;
        const float CannonPeriod = 8f;
        const float CannonAcc = 0.20f;
        const float CannonTraverseDeg = 360f;
        const float CannonTraverseDegS = 30f;
        const int BuggyExteriorSpots = 4;
        const int MortarExteriorSpots = 8;
        const int TankExteriorSpots = 12;
        const int BuggyHP = 48000;
        const int SovereignHP = 120000, SovereignDirectArmor = 10000, SovereignBlastArmor = 15000;
        const int BrotherHP = 30000, BrotherDirectArmor = 8000, BrotherBlastArmor = 5000;
        const int BattlestarHP = 200000, BattlestarDirectArmor = 17000, BattlestarBlastArmor = 30000;
        const int TankHP = 180000;
        const float BuggyLengthM = 6f;
        const float BuggyWidthM = 3f;
        const float BuggyHeightM = 2.5f;
        const float TankLengthM = 6.86f;
        const float TankWidthM = 3.6f;
        const float TankHeightM = 2.26f;
        // Aircraft dimensions and altitude are recorded for the flight fixtures.
        internal const float SantiagoWidthM = 5f, SantiagoMinFlightM = 10f;
        internal const float WitnessRotationDegS = 24f, WitnessMinimumKmh = 150f;
        internal const float RetributionRotationDegS = 24f, RetributionMinimumKmh = 400f;
        internal const int BuggyBlastArmor = 2000, TankBlastArmor = 24000;
        const int BuggyDirectArmor = 2000;
        const int TankDirectArmor = 14000;
        const float ArmorMin = 0.5f;
        const float ArmorMax = 0.9f;
        // The direct matrix does not model propelled deliveries. Record the scenario
        // load and cadence here so the gate output identifies the indirect revision.
        const int MortarCapacity = 114;
        const float MortarForwardSpeed = 18.055556f;
        const float MortarReverseSpeed = 2.5f;
        const float MortarTurnRate = 48f;
        const float InfantryBraking = 8.333333f;
        const float BuggyBraking = 17.36111f;
        const float TankBraking = 5.5555553f;
        const float MortarBraking = 4.513889f;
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

        static long Q(float value) => (long)System.Math.Round((double)value * (1L << 30));
        static long Um(float value) => (long)System.Math.Round((double)value * 1000000);
        static long Sigma(float accuracy) => SimDirectAim.SigmaQ30(Q(accuracy));

        // Flat range, both units at ground level, target at origin facing +Z.
        static int Fire(ref SimXorShift rng, float mx, float my, float mz,
            long sigma, int damage, SimBody[] bodies, BodyArmor armor,
            SimDirectFire.SimFlankMemory memory, float now, IShotOcclusion terrain)
        {
            long x = Um(mx), y = Um(my), z = Um(mz);
            SimDirectAim.DisperseAimUm(ref rng, x, y, z, 0, 1500000, 0, sigma,
                out long ax, out long ay, out long az);
            var shot = new SimShot { ox = x / 1000, oy = y / 1000, oz = z / 1000,
                maxDistMm = 5000000, excludeIndex = -1 };
            SimDirectAim.AimDirectionQ30(x, y, z, ax, ay, az, out shot.dx, out shot.dy, out shot.dz);
            var hit = SimDirectResolve.ResolveBrute(shot, bodies, 1, null, 5000000, false, ref rng);
            if (hit.BodyIndex < 0) return 0;
            var ray = new DirectShot { ox = shot.ox / 1000f, oy = shot.oy / 1000f, oz = shot.oz / 1000f,
                dx = shot.dx / (float)(1L << 30), dy = shot.dy / (float)(1L << 30),
                dz = shot.dz / (float)(1L << 30), maxDistance = 5000f, excludeIndex = -1 };
            if (terrain.FirstBlocker(ray, hit.DistanceMm / 1000f) <= hit.DistanceMm / 1000f) return 0;
            long sx = shot.ox * 1000, sz = shot.oz * 1000;
            int flank = memory.RecordAndBonus((long)(now * 1000), (int)SimBallistics.Atan2Udeg(sx, sz));
            return SimDirectFire.FinishShotMhp(0, hit.DistanceMm * 1000, damage, hit.RollQ30,
                0, SimDirectFire.SimElevationPerMille(0, 0, false, false), armor.directArmor,
                Q(armor.minReduction), Q(armor.maxReduction), sx, sz, 0, Q(1), flank, ref rng).DamageMhp;
        }

        // N riflemen volley-firing from an arc (full circle when span is 360).
        // Flanked columns pre-seed one memory entry so the flank is live
        // from the first volley; plain columns let it emerge. Reports mean
        // seconds to kill (timestamp of the killing volley) and mean shots
        // fired (volleys stop at the killing shot: no overkill padding).
        static void InfCell(int count, float arcCenterDeg, float arcSpanDeg,
            SimBody body, BodyArmor armor, int hp, bool preseed, float preseedDeg,
            long sigma, uint seedBase, out float meanSeconds, out float meanShots, IShotOcclusion terrain)
        {
            var bodies = new SimBody[] { body };
            var total = 0.0;
            var fired = 0.0;
            for (var t = 0; t < InfTrials; t++)
            {
                var rng = new SimXorShift(HashSeed(seedBase + (uint)t));
                var mem = new SimDirectFire.SimFlankMemory();
                if (preseed)
                    mem.RecordAndBonus(-1000, (int)(preseedDeg * 1000000));
                var dealt = 0;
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
                        dealt += Fire(ref rng, mx, 1.2f, mz,
                            sigma, RifleDamage, bodies, armor, mem,
                            volleys * RiflePeriod, terrain);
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
        static void GunCell(int damage, float period, long sigma, float shooterDeg,
            SimBody body, BodyArmor armor, int hp, bool preseed, float preseedDeg,
            uint seedBase, out float meanSeconds, out float meanShots, IShotOcclusion terrain)
        {
            var bodies = new SimBody[] { body };
            var rad = shooterDeg * System.MathF.PI / 180f;
            var mx = RangeM * System.MathF.Sin(rad);
            var mz = RangeM * System.MathF.Cos(rad);
            var total = 0.0;
            var fired = 0.0;
            for (var t = 0; t < GunTrials; t++)
            {
                var rng = new SimXorShift(HashSeed(seedBase + (uint)t));
                var mem = new SimDirectFire.SimFlankMemory();
                if (preseed)
                    mem.RecordAndBonus(-1000, (int)(preseedDeg * 1000000));
                var dealt = 0;
                var n = 0;
                while (dealt < hp && n < 2000)
                {
                    dealt += Fire(ref rng, mx, 2f, mz,
                        sigma, damage, bodies, armor, mem, n * period, terrain);
                    n++;
                }
                total += (n - 1) * period;
                fired += n;
            }
            meanSeconds = (float)(total / GunTrials);
            meanShots = (float)(fired / GunTrials);
        }

        static void VerifyArmor(SimBody buggy, BodyArmor buggyArmor, SimBody tank, BodyArmor tankArmor,
            IShotOcclusion terrain)
        {
            // Replay the same centered shot so only armor and facing change.
            int Shot(SimBody body, BodyArmor armor, bool front, int damage = 40000)
            {
                var rng = new SimXorShift(1234);
                return Fire(ref rng, front ? 0 : RangeM, 2, front ? RangeM : 0,
                    0, damage, new[] { body }, armor, new SimDirectFire.SimFlankMemory(), 0, terrain);
            }

            int raw = Shot(tank, default, false);
            int side = Shot(tank, tankArmor, false);
            int front = Shot(tank, tankArmor, true);
            if (raw <= TankDirectArmor || raw - side != TankDirectArmor ||
                raw - Shot(buggy, buggyArmor, false) != BuggyDirectArmor ||
                front < side * (1 - ArmorMax) - 1 || front > side * (1 - ArmorMin) + 1 ||
                Shot(tank, tankArmor, false, 1000) != 0)
                throw new System.InvalidOperationException("Matrix armor regression.");
        }

        public static string Run(bool clipToMap = false)
        {
            var terrain = new SimTerrainAuthority.CenteredRange(clipToMap);
            var failures = 0;
            var text = new System.Text.StringBuilder();
            text.AppendLine("Exterior transport seats (buggy / mortar / tank): "
                + BuggyExteriorSpots + " / " + MortarExteriorSpots + " / " + TankExteriorSpots
                + ". Duel cells use unloaded units.");
            text.AppendLine("Transport combat: 1m exterior seated profile, 25% max HP emergency exit damage.");
            text.AppendLine("81mm mortar scenario: " + MortarCapacity + " rounds, "
                + MortarRapidPeriod + "s rapid, " + MortarSustainedPeriod + "s sustained (checked in Unity).");
            var sigRifle = Sigma(RifleAcc);
            var sigPulsar = Sigma(PulsarAcc);
            var sigAC = Sigma(ACAcc);
            var sigMid = Sigma(MidAcc);
            var sigCannon = Sigma(CannonAcc);

            var buggy = new SimBody { hw = Um(BuggyWidthM) / 2000, hl = Um(BuggyLengthM) / 2000,
                topY = Um(BuggyHeightM) / 1000 };
            var tank = new SimBody { hw = Um(TankWidthM) / 2000, hl = Um(TankLengthM) / 2000,
                topY = Um(TankHeightM) / 1000 };
            var buggyArmor = new BodyArmor { directArmor = BuggyDirectArmor };
            var tankArmor = BodyArmor.FromYaw(0f, ArmorMin, ArmorMax);
            tankArmor.directArmor = TankDirectArmor;
            text.AppendLine($"Battlestar HP {BattlestarHP / 1000}, direct {BattlestarDirectArmor / 1000}, blast {BattlestarBlastArmor / 1000}");
            VerifyArmor(buggy, buggyArmor, tank, tankArmor, terrain);
            text.AppendLine("Simulation armor checks passed (seed 1234, flat, frontal and zero floor).");

            text.AppendLine("Carrier motion: " + MortarForwardSpeed + " m/s forward, " + MortarReverseSpeed + " m/s reverse, " + MortarTurnRate + " deg/s yaw.");
            text.AppendLine($"OWA flight fixtures: Witness {WitnessRotationDegS} deg/s, {WitnessMinimumKmh} km/h minimum; Retribution {RetributionRotationDegS} deg/s, {RetributionMinimumKmh} km/h minimum.");
            text.AppendLine($"Santiago flight fixture: {SantiagoWidthM} m span, {SantiagoMinFlightM} m minimum AGL.");
            text.AppendLine("Braking (m/s^2), recorded separately from combat: infantry " + InfantryBraking
                + ", buggy " + BuggyBraking + ", tank " + TankBraking + ", mortar carrier " + MortarBraking + ".");
            text.AppendLine("Balance matrix: mean seconds to kill @300m (deterministic).");
            text.AppendLine("Tank cannon traverse: " + CannonTraverseDeg + " deg at " + CannonTraverseDegS
                + " deg/s; timing starts with aim aligned.");
            text.AppendLine("Accuracy profiles use a 1 x 1 m target at " + SimDirectAim.ReferenceRangeUm / 1000000 + " m.");
            text.AppendLine("Stats: rifle " + (RifleDamage / 1000f) + "/" + RiflePeriod + "s"
                + " pulsar " + (PulsarDamage / 1000f) + "/" + PulsarPeriod + "s"
                + " AC " + (ACDamage / 1000f) + "/" + ACPeriod + "s"
                + " mid " + (MidDamage / 1000f) + "/" + MidPeriod + "s"
                + " cannon " + (CannonDamage / 1000f) + "/" + CannonPeriod + "s"
                + " buggyHP " + (BuggyHP / 1000f) + " tankHP " + (TankHP / 1000f)
                + " armor " + ArmorMin + "-" + ArmorMax + ".");
            text.AppendLine(string.Format("shooter  | {0,14} | {1,14} | {2,14} | {3,14} | {4,14} |",
                "buggy", "buggyFlanked", "tankFrontal", "tankSide", "tankSideFl"));
            text.AppendLine("Cells read: mean seconds (mean shots). Buggy direct armor "
                + BuggyDirectArmor / 1000f + " HP, tank direct armor " + TankDirectArmor / 1000f + " HP.");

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

            var battlestar = new SimBody { hw = Um(3.6f) / 2000, hl = Um(7.5f) / 2000, topY = Um(2.4f) / 1000 };
            var protection = tankArmor;
            protection.directArmor = BattlestarDirectArmor;
            text.Append("Cannon vs Battlestar (front, side) | ");
            for (uint i = 0; i < 2; i++)
            {
                GunCell(CannonDamage, CannonPeriod, sigCannon, i * 90f, battlestar, protection,
                    BattlestarHP, false, 0f, cell + 3000u + i * 1000u, out float seconds, out float shots, terrain);
                failures += EmitCell(text, seconds, shots);
            }
            text.AppendLine();
            var brother = new SimBody { hw = 750, hl = 750, topY = 3000 };
            protection = BodyArmor.FromYaw(0f, 0f, 0f);
            protection.directArmor = BrotherDirectArmor;
            text.Append($"Big Brother HP {BrotherHP / 1000}, direct {BrotherDirectArmor / 1000}, blast {BrotherBlastArmor / 1000} vs Asteroid | ");
            GunCell(ACDamage, ACPeriod, sigAC, 0f, brother, protection, BrotherHP, false, 0f,
                cell + 5000u, out float brotherTime, out float brotherShots, terrain);
            failures += EmitCell(text, brotherTime, brotherShots);
            text.AppendLine();
            var sovereign = new SimBody { hw = 1950, hl = 3100, topY = 3300 };
            protection.directArmor = SovereignDirectArmor;
            text.Append($"Sovereign HP {SovereignHP / 1000}, direct {SovereignDirectArmor / 1000}, blast {SovereignBlastArmor / 1000} vs Cannon | ");
            GunCell(CannonDamage, CannonPeriod, sigCannon, 0f, sovereign, protection, SovereignHP, false, 0f,
                cell + 6000u, out float sovereignTime, out float sovereignShots, terrain);
            failures += EmitCell(text, sovereignTime, sovereignShots);
            text.AppendLine();
            if (failures == 0)
                text.AppendLine("MATRIX OK (39 cells below 300 s)");
            else
                text.AppendLine("MATRIX FAILURES: " + failures);
            return text.ToString();
        }

        static uint EmitInfRow(System.Text.StringBuilder text, int count, long sigma,
            SimBody buggy, SimBody tank, BodyArmor buggyArmor, BodyArmor tankArmor,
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

        static uint EmitGunRow(System.Text.StringBuilder text, string label, int damage,
            float period, long sigma, SimBody buggy, SimBody tank,
            BodyArmor buggyArmor, BodyArmor tankArmor, uint baseSeed, ref int failures, IShotOcclusion terrain)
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
