using System.Buffers.Binary;

namespace RCT3D.Audio;

internal static class CssSampleReader
{
    public static AudioAsset Read(ReadOnlySpan<byte> data, uint sampleIndex)
    {
        if (data.Length < 4)
            throw new InvalidDataException("The CSS sound archive is truncated.");

        var count = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (sampleIndex >= count || 4L + count * 4L > data.Length)
            throw new InvalidDataException("The CSS sound archive has an invalid sample index or offset table.");

        var offset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(checked(4 + (int)sampleIndex * 4), 4));
        if (offset > data.Length || data.Length - offset < 22)
            throw new InvalidDataException("The CSS sample header is truncated.");

        var header = data[(int)offset..];
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
        var sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(header[18..]);
        if (length > header.Length - 22 || length > int.MaxValue)
            throw new InvalidDataException("The CSS sample data is truncated.");

        if (channels is < 1 or > 2 || sampleRate > int.MaxValue || bits is not (8 or 16))
            throw new NotSupportedException("The CSS sample must be mono or stereo 8-bit or 16-bit PCM.");

        var bytes = header.Slice(22, (int)length);
        var stride = bits / 8;
        if (bytes.Length == 0 || bytes.Length % (stride * channels) != 0)
            throw new InvalidDataException("The CSS sample has incomplete PCM frames.");

        var samples = new short[bytes.Length / stride];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = bits == 8 ? (short)((bytes[i] - 128) << 8) : BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i * 2, 2));
        
        return AudioAsset.FromPcm16(samples, (int)sampleRate, channels);
    }
}
