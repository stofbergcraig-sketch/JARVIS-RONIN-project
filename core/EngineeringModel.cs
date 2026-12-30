using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;

namespace Hermes.Core
{
    internal sealed partial class EngineeringModel
    {
        internal sealed class Part
        {
            internal readonly string Name;
            internal readonly List<Triangle> Faces = new List<Triangle>();
            internal Vector3 Offset;
            internal Part(string name) { Name = name; }
        }

        internal struct Triangle
        {
            internal readonly int A, B, C;
            internal Triangle(int a, int b, int c) { A = a; B = b; C = c; }
        }

        internal const int MaxFileBytes = 12 * 1024 * 1024;
        private const int MaxVertices = 65000;
        private const int MaxTriangles = 20000;
        private const int MaxParts = 256;
        internal readonly Vector3[] Positions;
        internal readonly Part[] Parts;
        internal readonly Vector3 Dimensions;
        internal readonly int TriangleCount;

        private EngineeringModel(List<Vector3> positions, List<Part> parts, int faces)
        {
            Parts = parts.ToArray();
            TriangleCount = faces;
            var min = new Vector3(float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity);
            var centres = new Vector3[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                var partMin = new Vector3(float.PositiveInfinity);
                var partMax = new Vector3(float.NegativeInfinity);
                foreach (var face in parts[i].Faces)
                {
                    partMin = Vector3.Min(partMin, Vector3.Min(positions[face.A], Vector3.Min(positions[face.B], positions[face.C])));
                    partMax = Vector3.Max(partMax, Vector3.Max(positions[face.A], Vector3.Max(positions[face.B], positions[face.C])));
                }
                centres[i] = (partMin + partMax) * .5f;
                min = Vector3.Min(min, partMin);
                max = Vector3.Max(max, partMax);
            }
            Dimensions = max - min;
            float span = Math.Max(Dimensions.X, Math.Max(Dimensions.Y, Dimensions.Z));
            var centre = (min + max) * .5f;
            Centre = centre;
            Original = positions.ToArray();
            Positions = new Vector3[positions.Count];
            for (int i = 0; i < Positions.Length; i++) Positions[i] = (positions[i] - centre) / span;
            var directions = new List<Vector3>();
            for (int i = 0; i < parts.Count; i++)
            {
                var direction = (centres[i] - centre) / span;
                if (direction.LengthSquared() > .00001f) direction = Vector3.Normalize(direction);
                if (direction.LengthSquared() <= .00001f || directions.Exists(other => Vector3.Dot(direction, other) > .97f))
                {
                    double angle = i * Math.PI * (3 - Math.Sqrt(5));
                    direction = new Vector3((float)Math.Cos(angle), i % 2 == 0 ? .32f : -.32f, (float)Math.Sin(angle));
                    direction = Vector3.Normalize(direction);
                }
                directions.Add(direction);
                parts[i].Offset = direction * .72f;
            }
        }

        internal static EngineeringModel ReadObj(string path, CancellationToken cancellation)
        {
            if (!string.Equals(Path.GetExtension(path), ".obj", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a Wavefront OBJ file.");
            using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (source.Length > MaxFileBytes)
                    throw new InvalidDataException("This OBJ is larger than 12 MB. Export a smaller inspection mesh.");
                using (var reader = new StreamReader(source))
                    return ReadObj(reader, cancellation);
            }
        }

        internal static EngineeringModel ReadObj(TextReader source, CancellationToken cancellation)
        {
            var positions = new List<Vector3>();
            var parts = new List<Part>();
            Part current = null;
            bool hasNamedObject = false;
            string name = "Mesh";
            int triangles = 0;
            string line;
            while ((line = source.ReadLine()) != null)
            {
                cancellation.ThrowIfCancellationRequested();
                if (line.Length > 8192) throw new InvalidDataException("An OBJ record is too long for this viewer.");
                int comment = line.IndexOf('#');
                if (comment >= 0) line = line.Substring(0, comment);
                string[] items = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (items.Length == 0) continue;
                switch (items[0])
                {
                    case "v":
                        if (items.Length < 4 || positions.Count >= MaxVertices)
                            throw new InvalidDataException("The OBJ has an invalid vertex or exceeds 65,000 vertices.");
                        positions.Add(new Vector3(Coordinate(items[1]), Coordinate(items[2]), Coordinate(items[3])));
                        break;
                    case "o":
                    case "g":
                        // Explicit objects own their nested render groups. In an
                        // OBJ without objects, a group can define a named part.
                        if (items[0] == "g" && hasNamedObject) break;
                        if (items.Length == 1) break;
                        if (items[0] == "o") hasNamedObject = true;
                        name = string.Join(" ", items, 1, items.Length - 1);
                        if (name.Length > 96) name = name.Substring(0, 96);
                        current = null;
                        break;
                    case "f":
                        if (items.Length < 4 || items.Length > 65)
                            throw new InvalidDataException("This OBJ has an unsupported face. Export a triangulated mesh.");
                        var indices = new int[items.Length - 1];
                        for (int i = 1; i < items.Length; i++) indices[i - 1] = VertexIndex(items[i], positions.Count);
                        var newFaces = ConvexFaces(indices, positions);
                        if (newFaces.Count == 0) break;
                        if (triangles + newFaces.Count > MaxTriangles)
                            throw new InvalidDataException("Export an inspection mesh with at most 20,000 triangles.");
                        if (current == null)
                        {
                            if (parts.Count >= MaxParts) throw new InvalidDataException("The OBJ has more than 256 parts.");
                            current = new Part(name);
                            parts.Add(current);
                        }
                        current.Faces.AddRange(newFaces);
                        triangles += newFaces.Count;
                        break;
                }
            }
            if (triangles == 0) throw new InvalidDataException("The OBJ does not contain any usable faces.");
            return new EngineeringModel(positions, parts, triangles);
        }

        private static int VertexIndex(string token, int size)
        {
            int slash = token.IndexOf('/');
            if (slash >= 0) token = token.Substring(0, slash);
            int index;
            if (!int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out index) || index == 0)
                throw new InvalidDataException("The OBJ contains an invalid face index.");
            int resolved = index > 0 ? index - 1 : size + index;
            if (resolved < 0 || resolved >= size)
                throw new InvalidDataException("An OBJ face points to a missing vertex.");
            return resolved;
        }

        private static float Coordinate(string token)
        {
            float value;
            if (!float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) > 1e12)
                throw new InvalidDataException("The OBJ contains an invalid coordinate.");
            return value;
        }

        private static List<Triangle> ConvexFaces(int[] indices, List<Vector3> positions)
        {
            var faces = new List<Triangle>(indices.Length - 2);
            var origin = positions[indices[0]];
            var orientation = Vector3.Zero;
            for (int i = 1; i + 1 < indices.Length; i++)
                orientation += Vector3.Cross(positions[indices[i]] - origin, positions[indices[i + 1]] - origin);
            if (orientation == Vector3.Zero) return faces;
            // A consistent turn around the whole face is required before fan
            // triangulation. Concave polygons are reported instead of drawn wrong.
            if (indices.Length > 3)
            {
                for (int i = 0; i < indices.Length; i++)
                {
                    var a = positions[indices[i]];
                    var b = positions[indices[(i + 1) % indices.Length]];
                    var c = positions[indices[(i + 2) % indices.Length]];
                    var turn = Vector3.Cross(b - a, c - b);
                    double alignment = (double)orientation.X * turn.X + (double)orientation.Y * turn.Y +
                        (double)orientation.Z * turn.Z;
                    if (alignment < 0)
                        throw new InvalidDataException("The OBJ has a concave face. Export a triangulated mesh.");
                }
            }
            for (int i = 1; i + 1 < indices.Length; i++)
                if (Vector3.Cross(positions[indices[i]] - origin, positions[indices[i + 1]] - origin) != Vector3.Zero)
                    faces.Add(new Triangle(indices[0], indices[i], indices[i + 1]));
            return faces;
        }
    }
}
