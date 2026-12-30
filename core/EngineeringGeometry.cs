using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        private readonly Vector3 Centre;
        private readonly Vector3[] Original;

        internal float Extent(int axis)
        {
            if (axis == 0) return Dimensions.X;
            if (axis == 1) return Dimensions.Y;
            if (axis == 2) return Dimensions.Z;
            throw new ArgumentOutOfRangeException("axis");
        }

        // This is an affine edit to the whole inspection mesh. Never reinterpret
        // the 3D renderer's normalised, exploded or rotated coordinates as CAD.
        internal EngineeringModel Resize(int axis, float target)
        {
            float original = Extent(axis);
            if (original <= 0) throw new InvalidDataException("This mesh is flat on that axis. Scaling cannot add thickness.");
            float factor = target / original;
            if (!(factor >= .001f && factor <= 1000f))
                throw new InvalidDataException("Select a positive dimension within 0.001 to 1,000 times the original.");
            var scale = Vector3.One;
            if (axis == 0) scale.X = factor;
            else if (axis == 1) scale.Y = factor;
            else scale.Z = factor;
            var vertices = new List<Vector3>(Original.Length);
            foreach (var vertex in Original)
            {
                var v = (vertex - Centre) * scale + Centre;
                if (Math.Abs(v.X) > 1e12 || Math.Abs(v.Y) > 1e12 || Math.Abs(v.Z) > 1e12)
                    throw new InvalidDataException("The proposed geometry exceeds the OBJ coordinate range.");
                vertices.Add(v);
            }
            var parts = new List<Part>();
            foreach (var part in Parts)
            {
                var copy = new Part(part.Name);
                copy.Faces.AddRange(part.Faces);
                parts.Add(copy);
            }
            var preview = new EngineeringModel(vertices, parts, TriangleCount);
            if (Math.Abs(preview.Extent(axis) - target) > target * .00002)
                throw new InvalidDataException("This edit would lose precision. Move the source geometry closer to the origin.");
            return preview;
        }

        internal string TriangulatedObj()
        {
            var builder = new StringBuilder("# " + RoninIdentity.Display + " inspection mesh, geometry only\n");
            foreach (var vertex in Original)
                builder.AppendFormat(CultureInfo.InvariantCulture, "v {0:R} {1:R} {2:R}\n", vertex.X, vertex.Y, vertex.Z);
            foreach (var part in Parts)
            {
                builder.Append("o ").Append(Regex.Replace(part.Name, @"[\p{C}#]", "_")).Append('\n');
                foreach (var face in part.Faces)
                    builder.AppendFormat(CultureInfo.InvariantCulture, "f {0} {1} {2}\n", face.A + 1, face.B + 1, face.C + 1);
            }
            return builder.ToString();
        }

        internal string Compare(EngineeringModel newer, string unit, decimal? initialGrams, decimal? newGrams)
        {
            var report = new StringBuilder("Assembly bounds • X, Y, Z\r\n");
            for (int i = 0; i < 3; i++)
                report.AppendFormat(CultureInfo.InvariantCulture, "{0}    {1:G6} → {2:G6} {3}   (Δ {4:G6})\r\n",
                    "XYZ"[i], Extent(i), newer.Extent(i), unit, newer.Extent(i) - Extent(i));
            report.AppendFormat("Parts   {0} → {1}\r\n", Parts.Length, newer.Parts.Length);
            if (initialGrams.HasValue && newGrams.HasValue)
                report.AppendFormat("Measured mass (user)   {0} → {1} g   (Δ {2} g)", initialGrams, newGrams, newGrams - initialGrams);
            else report.Append("Mass unavailable. Supply both measured masses in grams.");
            return report.ToString();
        }
    }

    internal static class EngineeringMeasures
    {
        private static readonly Regex Mark = new Regex(
            @"(?<![\w.])(?<kind>[MØ⌀R]?)\s*(?<value>[0-9]{1,8}(?:[.,][0-9]{1,6})?)(?<pitch>\s*[x×]\s*[0-9]{1,4}(?:[.,][0-9]{1,4})?)?\s*(?<unit>mm|cm|in|°|deg|m)?(?!\w)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static IEnumerable<string> Labels(string text)
        {
            if (String.IsNullOrEmpty(text) || text.Length > 500) yield break;
            foreach (Match item in Mark.Matches(text))
            {
                string type = item.Groups["kind"].Value.ToUpperInvariant();
                string unit = item.Groups["unit"].Value.ToLowerInvariant();
                string kind = type == "M" ? "Thread" : type == "R" ? "Radius" :
                    type.Length > 0 ? "Diameter" : unit == "°" || unit == "deg" ? "Angle" :
                    unit == "" ? "Uncertain number" : "Dimension";
                yield return kind + "   " + item.Value.Trim();
            }
        }

        internal static float ConvertLength(float value, string from, string to)
        {
            return value * Millimetres(from) / Millimetres(to);
        }

        internal static string CheckProjection(EngineeringModel mesh, string unit, string view, bool vertical,
            string reference, string source)
        {
            if (mesh == null) throw new InvalidDataException("Open an OBJ before comparing it.");
            if (view != "Front" && view != "Side" && view != "Top")
                throw new InvalidDataException("Choose a matching drawing projection.");
            var value = Regex.Match(reference.Trim(), @"\A([0-9]{1,8}(?:[.,][0-9]{1,6})?)\s*(mm|cm|in|m)\z",
                RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            if (!value.Success) throw new InvalidDataException("Enter a verified overall span, including the unit, such as 20 mm.");
            float length = float.Parse(value.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
            if (length <= 0) throw new InvalidDataException("The drawing span must be positive.");
            int dimension = vertical ? (view == "Top" ? 2 : 1) : (view == "Side" ? 2 : 0);
            var actual = mesh.Extent(dimension);
            var target = ConvertLength(length, value.Groups[2].Value.ToLowerInvariant(), unit);
            return string.Format(CultureInfo.InvariantCulture,
                "{0} · {1} overall {2} ({3}) · drawing {4:G7} {5}, mesh {6:G7} {5}, Δ {7:G6} {5}.",
                source, view, vertical ? "height" : "width", "XYZ"[dimension], target, unit, actual, actual - target);
        }

        private static float Millimetres(string unit)
        {
            switch (unit)
            {
                case "mm": return 1f;
                case "cm": return 10f;
                case "m": return 1000f;
                case "in": return 25.4f;
                default: throw new InvalidDataException("OBJ has no declared unit. Choose the actual source unit first.");
            }
        }

        internal static bool PreviewCommand(string phrase, out int axis, out float target, out string unit)
        {
            axis = -1; target = 0; unit = "";
            if (phrase.Length > 120) return false;
            string text = Calculator.NormalizeNumberWords(phrase.ToLowerInvariant());
            var match = Regex.Match(text, @"\A(?:forge[, ]+)?(?:preview|change|set|make) (?:the )?(?:mesh |model )?(width|height|depth)(?: to| of)? (\d{1,8}(?:\.\d{1,5})?)\s*(mm|millimet(?:re|er)s?|cm|centimet(?:re|er)s?|in|inch(?:es)?|m|met(?:re|er)s?)\z");
            if (!match.Success || !float.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out target)) return false;
            axis = match.Groups[1].Value == "width" ? 0 : match.Groups[1].Value == "height" ? 1 : 2;
            unit = match.Groups[3].Value;
            if (unit.StartsWith("milli")) unit = "mm";
            else if (unit.StartsWith("centi")) unit = "cm";
            else if (unit.StartsWith("inch")) unit = "in";
            else if (unit.StartsWith("met")) unit = "m";
            return true;
        }
    }
}
