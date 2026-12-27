using System.Buffers.Binary;
using System.Text;

namespace VRCDebugger.Osc;

/// <summary>
/// Minimal OSC 1.0 encoder/decoder (types: i, f, s, T, F). Written from the public OSC spec.
/// Bundles are flattened into their contained messages.
/// </summary>
public static class OscCodec
{
    public static byte[] Encode(OscMessage message)
    {
        var buf = new List<byte>();
        WriteString(buf, message.Address);

        var tags = new StringBuilder(",");
        foreach (var arg in message.Arguments)
        {
            tags.Append(arg switch
            {
                int => 'i',
                float => 'f',
                string => 's',
                bool b => b ? 'T' : 'F',
                _ => throw new ArgumentException($"Unsupported OSC argument type {arg.GetType().Name}")
            });
        }
        WriteString(buf, tags.ToString());

        foreach (var arg in message.Arguments)
        {
            switch (arg)
            {
                case int i: WriteInt(buf, i); break;
                case float f: WriteInt(buf, BitConverter.SingleToInt32Bits(f)); break;
                case string s: WriteString(buf, s); break;
            }
        }
        return buf.ToArray();
    }

    public static IReadOnlyList<OscMessage> Decode(ReadOnlyMemory<byte> packet)
    {
        var results = new List<OscMessage>();
        DecodeInto(packet, results);
        return results;
    }

    private static void DecodeInto(ReadOnlyMemory<byte> packet, List<OscMessage> results)
    {
        var span = packet.Span;
        if (span.Length >= 8 && span[..8].SequenceEqual("#bundle\0"u8))
        {
            int pos = 16; // "#bundle\0" + 8-byte timetag
            while (pos + 4 <= span.Length)
            {
                int size = BinaryPrimitives.ReadInt32BigEndian(span.Slice(pos, 4));
                pos += 4;
                if (size < 0 || pos + size > span.Length) return;
                DecodeInto(packet.Slice(pos, size), results);
                pos += size;
            }
            return;
        }

        var single = TryDecodeMessage(span);
        if (single is not null) results.Add(single);
    }

    private static OscMessage? TryDecodeMessage(ReadOnlySpan<byte> span)
    {
        try
        {
            int pos = 0;
            string address = ReadString(span, ref pos);
            if (!address.StartsWith('/')) return null;

            var args = new List<object>();
            if (pos < span.Length)
            {
                string tags = ReadString(span, ref pos);
                if (!tags.StartsWith(',')) return null;
                foreach (char t in tags.AsSpan(1))
                {
                    switch (t)
                    {
                        case 'i': args.Add(BinaryPrimitives.ReadInt32BigEndian(span.Slice(pos, 4))); pos += 4; break;
                        case 'f': args.Add(BinaryPrimitives.ReadSingleBigEndian(span.Slice(pos, 4))); pos += 4; break;
                        case 's': args.Add(ReadString(span, ref pos)); break;
                        case 'T': args.Add(true); break;
                        case 'F': args.Add(false); break;
                        default: return null; // unsupported type: skip the message
                    }
                }
            }
            return new OscMessage(address, args);
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static void WriteInt(List<byte> buf, int value)
    {
        Span<byte> tmp = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(tmp, value);
        buf.AddRange(tmp.ToArray());
    }

    private static void WriteString(List<byte> buf, string s)
    {
        buf.AddRange(Encoding.UTF8.GetBytes(s));
        buf.Add(0);
        while (buf.Count % 4 != 0) buf.Add(0);
    }

    private static string ReadString(ReadOnlySpan<byte> span, ref int pos)
    {
        int end = span[pos..].IndexOf((byte)0);
        if (end < 0) throw new ArgumentOutOfRangeException(nameof(span));
        string s = Encoding.UTF8.GetString(span.Slice(pos, end));
        pos += (end + 4) & ~3; // string + NUL, padded to 4 bytes
        return s;
    }
}
