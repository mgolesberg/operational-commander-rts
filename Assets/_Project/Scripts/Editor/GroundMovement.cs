using System;
using System.Globalization;
using System.IO;

namespace OCP.Editor
{
    internal readonly struct GroundMovement
    {
        public readonly float Forward, Reverse, ForwardAcceleration, ReverseAcceleration, Braking;
        public readonly string StrategicSymbol;

        public static GroundMovement Read(string path) => new GroundMovement(path, File.ReadAllLines(path));

        internal GroundMovement(string path, string[] lines)
        {
            StrategicSymbol = ReadStrategicSymbol(lines);

            double Value(string key, bool allowZero = false)
            {
                double result = 0;
                bool found = false;
                foreach (var line in lines)
                {
                    if (!line.TrimStart().StartsWith(key + "::", StringComparison.Ordinal)) continue;
                    string text = line.Substring(line.IndexOf("::", StringComparison.Ordinal) + 2).Split('#')[0];
                    if (found || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                        || !(result >= 0 && result <= float.MaxValue) || (!allowZero && result == 0))
                        throw new InvalidDataException($"{path}: duplicate or invalid {key}");
                    found = true;
                }
                if (!found) throw new InvalidDataException($"{path}: missing {key}");
                return result;
            }

            // Keep card spelling and double precision until the final UnitDef assignment.
            double forward = Value("top_speed_forward_km_h") / 3.6;
            double reverse = Value("top_speed_reverse_km_h", true) / 3.6;
            double reverseTime = Value("s_to_top_speed_reverse", reverse == 0);
            Forward = (float)forward;
            Reverse = (float)reverse;
            ForwardAcceleration = (float)(forward / Value("s_to_top_speed_foward"));
            ReverseAcceleration = reverse == 0 ? 0 : (float)(reverse / reverseTime);
            Braking = (float)(forward / Value("s_to_break_from_top_speed"));
            if (Forward <= 0 || ForwardAcceleration <= 0 || Braking <= 0 ||
                (reverse > 0 && (Reverse <= 0 || ReverseAcceleration <= 0)) ||
                float.IsInfinity(ForwardAcceleration) || float.IsInfinity(ReverseAcceleration) || float.IsInfinity(Braking))
                throw new InvalidDataException($"{path}: movement exceeds UnitDef numeric range");
        }

        internal static string ReadStrategicSymbol(string[] lines)
        {
            const string key = "strategic_symbol::";
            foreach (var line in lines)
            {
                var field = line.TrimStart();
                if (field.StartsWith(key, StringComparison.Ordinal))
                    return field.Substring(key.Length).Split('#')[0].Trim().ToLowerInvariant();
            }
            return null;
        }
    }

    internal readonly struct AirMovement
    {
        public readonly float MinSpeedMS, TopSpeedMS, ForwardAcceleration, Braking;
        public readonly float TurnRadiusM, RotationDegS;
        public readonly string AirClass;
        public readonly bool Wings;
        public readonly float StallSpeedMS;
        public readonly float MaxHeightM, MinTakeoffM, MinFlightM;
        public readonly float MinLandM;
        public readonly bool TakeoffAssist, Detonates;
        public readonly float LengthM, WidthM, HeightM;
        public readonly int Health, DirectArmor, BlastArmor;
        public readonly string StrategicSymbol;

        public static AirMovement Read(string path) => new AirMovement(path, File.ReadAllLines(path));

        internal AirMovement(string path, string[] lines)
        {
            StrategicSymbol = GroundMovement.ReadStrategicSymbol(lines);

            double Required(string key)
            {
                double result = 0;
                bool found = false;
                foreach (var line in lines)
                {
                    if (!line.TrimStart().StartsWith(key + "::", StringComparison.Ordinal) &&
                        !line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal)) continue;
                    int sep = line.IndexOf("::", StringComparison.Ordinal);
                    if (sep < 0) sep = line.IndexOf(':');
                    string text = line.Substring(sep + (line[sep + 1] == ':' ? 2 : 1)).Split('#')[0];
                    if (found || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result)
                        || !(result >= 0 && result <= float.MaxValue))
                        throw new InvalidDataException($"{path}: duplicate or invalid {key}");
                    found = true;
                }
                if (!found) throw new InvalidDataException($"{path}: missing {key}");
                return result;
            }

            string Text(string key)
            {
                foreach (var line in lines)
                {
                    if (!line.TrimStart().StartsWith(key + "::", StringComparison.Ordinal) &&
                        !line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal)) continue;
                    int sep = line.IndexOf("::", StringComparison.Ordinal);
                    if (sep < 0) sep = line.IndexOf(':');
                    return line.Substring(sep + (line[sep + 1] == ':' ? 2 : 1)).Split('#')[0].Trim().ToLowerInvariant();
                }
                throw new InvalidDataException($"{path}: missing {key}");
            }

            bool HasKey(string key)
            {
                foreach (var line in lines)
                {
                    if (line.TrimStart().StartsWith(key + "::", StringComparison.Ordinal) ||
                        line.TrimStart().StartsWith(key + ":", StringComparison.Ordinal)) return true;
                }
                return false;
            }

            AirClass = Text("air_movement_class");
            bool forward = AirClass == "forward-only";
            Wings = Text("wings") == "true";
            StallSpeedMS = HasKey("stall_speed_km_h") ? (float)(Required("stall_speed_km_h") / 3.6) : 0f;
            double topKmh = Required("top_speed_forward_km_h");
            TopSpeedMS = (float)(topKmh / 3.6);
            MinSpeedMS = forward ? (float)(Required("minimum_speed_forward_km_h") / 3.6) : 0f;
            ForwardAcceleration = (float)(TopSpeedMS / Required("s_to_top_speed_foward"));
            // Kept for existing assets and ground handling. In-flight braking is defined by the airframe.
            Braking = HasKey("s_to_break_from_top_speed")
                ? (float)(TopSpeedMS / Required("s_to_break_from_top_speed")) : ForwardAcceleration;
            TurnRadiusM = 0f;
            RotationDegS = (float)Required("rotation_deg_s");
            MaxHeightM = (float)Required("maximum_height_m");
            MinTakeoffM = (float)Required("minimum_takeoff_distance_m");
            MinFlightM = (float)Required("minimum_flight_height_m");
            LengthM = (float)Required("length_m");
            WidthM = (float)Required("width_m");
            HeightM = (float)Required("height_m");
            Health = (int)(Required("health") * 1000);
            DirectArmor = (int)(Required("direct_armor") * 1000);
            BlastArmor = (int)(Required("blast_armor") * 1000);
            TakeoffAssist = Text("takeoff_assist") == "true";
            Detonates = Text("detonates") == "true";
            MinLandM = -1f;
            foreach (var line in lines)
            {
                if (!line.TrimStart().StartsWith("minimum_landing_distance_m", StringComparison.Ordinal)) continue;
                int sep = line.IndexOf("::", StringComparison.Ordinal);
                if (sep < 0) sep = line.IndexOf(':');
                string text = line.Substring(sep + (line[sep + 1] == ':' ? 2 : 1)).Split('#')[0].Trim().ToLowerInvariant();
                if (text == "" || text == "null") { MinLandM = -1f; break; }
                if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var landing))
                    MinLandM = landing;
                break;
            }
            if (TopSpeedMS <= 0 || ForwardAcceleration <= 0 || Braking <= 0 || MinSpeedMS < 0 ||
                TurnRadiusM < 0 || RotationDegS <= 0)
                throw new InvalidDataException($"{path}: air movement exceeds UnitDef numeric range");
        }
    }
}
