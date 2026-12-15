using System.Buffers.Binary;

namespace Freefall.Core;

public enum MediaKind : byte
{
    Jpeg = 0x01,
    Pcm16 = 0x02,
    Voice = 0x03,
}

/// <summary>
/// Binary media frame: [1B kind][8B float64 big-endian ts][4B uint32 big-endian seq][payload].
/// Matches Python struct.pack(">BdI", ...) and Swift MediaFrame.
/// </summary>
public sealed class MediaFrame
{
    public const int HeaderSize = 13;

    public MediaKind Kind { get; }
    public double Ts { get; }
    public uint Seq { get; }
    public byte[] Payload { get; }

    public MediaFrame(MediaKind kind, double ts, uint seq, byte[] payload)
    {
        Kind = kind;
        Ts = ts;
        Seq = seq;
        Payload = payload;
    }

    public byte[] Encode()
    {
        var outBuf = new byte[HeaderSize + Payload.Length];
        outBuf[0] = (byte)Kind;
        BinaryPrimitives.WriteDoubleBigEndian(outBuf.AsSpan(1, 8), Ts);
        BinaryPrimitives.WriteUInt32BigEndian(outBuf.AsSpan(9, 4), Seq);
        Buffer.BlockCopy(Payload, 0, outBuf, HeaderSize, Payload.Length);
        return outBuf;
    }

    public static MediaFrame Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < HeaderSize)
        {
            throw new FormatException("Media frame shorter than 13-byte header");
        }
        var rawKind = data[0];
        if (!Enum.IsDefined(typeof(MediaKind), rawKind))
        {
            throw new FormatException($"Unknown media frame kind: {rawKind}");
        }
        var ts = BinaryPrimitives.ReadDoubleBigEndian(data.Slice(1, 8));
        var seq = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(9, 4));
        var payload = data[HeaderSize..].ToArray();
        return new MediaFrame((MediaKind)rawKind, ts, seq, payload);
    }
}
