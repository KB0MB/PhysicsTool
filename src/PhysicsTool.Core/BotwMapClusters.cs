using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace PhysicsTool.Core;

internal static class BotwMapClusters
{
    internal const string Prefix = "Cluster/";
    internal readonly record struct Instance(string Name, Vector3 Position, Vector3 Degrees, float Scale)
    {
        internal Matrix4x4 Matrix => Matrix4x4.CreateScale(Scale) *
            Matrix4x4.CreateRotationX(Degrees.X * MathF.PI / 180) * Matrix4x4.CreateRotationY(Degrees.Y * MathF.PI / 180) *
            Matrix4x4.CreateRotationZ(Degrees.Z * MathF.PI / 180) * Matrix4x4.CreateTranslation(Position);
    }

    internal static List<Instance> Load(BotwMapSources sources, string section, List<string> warnings, CancellationToken token)
    {
        var instances = new List<Instance>();
        if (BotwMapSources.IsIndoor(section)) return instances;
        foreach (string quadrant in new[] { "00", "01", "10", "11" })
        {
            token.ThrowIfCancellationRequested();
            string path = $"Map/MainField/{section}/{section}.{quadrant}_Clustering.sblwp";
            try
            {
                if (sources.Read(path, true) is {} file)
                    instances.AddRange(Parse(BotwMapDocument.Decode(file.Bytes)));
            }
            catch (InvalidDataException e) { warnings.Add(path + ": " + e.Message); }
        }
        return instances;
    }

    internal static List<Instance> Parse(byte[] b)
    {
        // PrOD is big endian even in the Switch dump. Group name offsets are
        // relative to the string table; transforms use degrees and uniform scale.
        int I(int p) => BinaryPrimitives.ReadInt32BigEndian(b.AsSpan(p, 4));
        float F(int p) => BitConverter.Int32BitsToSingle(I(p));
        static void Check(bool ok) { if (!ok) throw new InvalidDataException("Invalid cluster placement data."); }
        Check(b.Length >= 40 && b.AsSpan(0, 4).SequenceEqual("PrOD"u8) && I(16) == b.Length);
        int groups = I(20), names = I(24), pos = 32;
        Check(names >= pos && names <= b.Length - 8 && groups >= 0 && groups <= (names - pos) / 16 && I(names) == groups);
        var result = new List<Instance>();
        for (int i = 0; i < groups; i++)
        {
            Check(pos <= names - 16);
            int size = I(pos), count = I(pos + 4), offset = I(pos + 8);
            pos += 16;
            Check(count >= 0 && size == 32L * count && size <= names - pos && offset >= 8 && offset < b.Length - names);
            int start = names + offset, end = Array.IndexOf(b, (byte)0, start, Math.Min(256, b.Length - start));
            Check(end > start);
            string name = Encoding.ASCII.GetString(b, start, end - start);
            Check(name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));
            for (int j = 0; j < count; j++, pos += 32)
            {
                var p = new Vector3(F(pos), F(pos + 4), F(pos + 8));
                var r = new Vector3(F(pos + 12), F(pos + 16), F(pos + 20));
                float s = F(pos + 24);
                Check(float.IsFinite(p.LengthSquared()) && float.IsFinite(r.LengthSquared()) && float.IsFinite(s));
                if (s != 0) result.Add(new(name, p, r, s));
            }
        }
        Check(pos == names);
        return result;
    }
}
