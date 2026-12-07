using NVorbis;
using System.Buffers.Binary;

namespace RCT3D.Audio;

/// <summary>Immutable owned encoded audio. Share one asset between sources to avoid duplicating its bytes.</summary>
internal sealed class AudioAsset
{
    public const int MaxEncodedBytes = 128 * 1024 * 1024;

    private readonly byte[] _bytes;
    private readonly bool _vorbis;
    private readonly int _offset, _length, _format, _bits, _channels, _sampleRate;

    /// <summary>Original sample rate in frames per second, before source pitch is applied.</summary>
    public int SampleRate => _sampleRate;

    /// <summary>Original channel count; playback is mixed to mono for spatialization.</summary>
    public int Channels => _channels;

    private AudioAsset(byte[] bytes, bool vorbis, int offset, int length, int format, int bits, int channels, int sampleRate)
        => (_bytes, _vorbis, _offset, _length, _format, _bits, _channels, _sampleRate) =
            (bytes, vorbis, offset, length, format, bits, channels, sampleRate);

    /// <summary>Copies the input; the caller retains ownership and may immediately reuse it.</summary>
    public static AudioAsset FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxEncodedBytes)
            throw new ArgumentOutOfRangeException(nameof(bytes), $"Encoded audio must be between 1 and {MaxEncodedBytes} bytes.");
        
        if (bytes.StartsWith("fLaC"u8)) throw new NotSupportedException("FLAC audio is not supported; provide WAV or Ogg Vorbis.");
        
        if (bytes.StartsWith("OggS"u8)) {
            var copy = bytes.ToArray();

            try {
                using var reader = new VorbisReader(new MemoryStream(copy, false), false);
                ValidateFormat(reader.Channels, reader.SampleRate);
                return new AudioAsset(copy, true, 0, 0, 0, 0, reader.Channels, reader.SampleRate);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not NotSupportedException) {
                throw new NotSupportedException("Invalid Ogg stream or unsupported Ogg codec (only Vorbis is supported).", ex);
            }
        }

        if (bytes.Length < 12 || !bytes.StartsWith("RIFF"u8) || !bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
            throw new NotSupportedException("Unsupported audio codec; expected PCM/float WAV or Ogg Vorbis (FLAC is not supported).");
        
        var end = 8L + BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(4, 4));
        if (end > bytes.Length || end < 12) throw new InvalidDataException("Invalid RIFF length.");
        int format = 0, channels = 0, rate = 0, bits = 0, align = 0, offset = -1, length = 0;

        for (long pos = 12; pos + 8 <= end;) {
            var p = (int)pos;
            var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(p + 4, 4));
            var next = pos + 8 + size;
            if (next > end || next + (size & 1) > end) throw new InvalidDataException("Truncated WAV chunk.");

            if (bytes.Slice(p, 4).SequenceEqual("fmt "u8)) {
                if (size < 16) throw new InvalidDataException("Invalid WAV format chunk.");

                var f = bytes.Slice(p + 8, 16);
                format = BinaryPrimitives.ReadUInt16LittleEndian(f);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(f.Slice(2));
                var r = BinaryPrimitives.ReadUInt32LittleEndian(f.Slice(4));
                if (r > int.MaxValue) throw new InvalidDataException("Invalid WAV sample rate.");

                rate = (int)r;
                align = BinaryPrimitives.ReadUInt16LittleEndian(f.Slice(12));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(f.Slice(14));
            }
            else if (bytes.Slice(p, 4).SequenceEqual("data"u8) && offset < 0) {
                offset = p + 8;
                length = checked((int)size);
            }

            pos = next + (size & 1);
        }
        ValidateFormat(channels, rate);

        if (!((format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32)) || (format == 3 && bits == 32)))
            throw new NotSupportedException("WAV must contain PCM 8/16/24/32-bit or IEEE float 32-bit samples; extensible and compressed WAV are unsupported.");
        
        if (offset < 0 || length == 0 || align != channels * (bits / 8) || length % align != 0)
            throw new InvalidDataException("Invalid or empty WAV sample data.");
        
        return new AudioAsset(bytes.ToArray(), false, offset, length, format, bits, channels, rate);
    }

    /// <summary>Copies interleaved signed 16-bit PCM, converting it to a streamable WAV asset.</summary>
    public static AudioAsset FromPcm16(ReadOnlySpan<short> samples, int sampleRate, int channels)
    {
        ValidateFormat(channels, sampleRate);

        if (samples.Length == 0 || samples.Length % channels != 0 || samples.Length > (MaxEncodedBytes - 44) / 2)
            throw new ArgumentOutOfRangeException(nameof(samples));

        var wav = new byte[44 + samples.Length * 2];
        "RIFF"u8.CopyTo(wav); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8)); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1); BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), sampleRate); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), sampleRate * channels * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), (short)(channels * 2)); BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        "data"u8.CopyTo(wav.AsSpan(36)); BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples.Length * 2);
        for (var i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), samples[i]);
        
        return new AudioAsset(wav, false, 44, samples.Length * 2, 1, 16, channels, sampleRate);
    }

    private static void ValidateFormat(int channels, int rate)
    {
        if (channels is < 1 or > 2 || rate is < 8000 or > 192000)
            throw new NotSupportedException("Audio must be mono or stereo at 8–192 kHz.");
    }

    internal Decoder OpenDecoder() => new(this);

    internal sealed class Decoder : IDisposable
    {
        private readonly AudioAsset _asset;
        private readonly VorbisReader? _reader;
        private readonly float[] _floats = new float[8192];

        private int _position;
        public int SampleRate => _asset._sampleRate;


        public Decoder(AudioAsset asset)
        {
            _asset = asset;
            if (asset._vorbis) _reader = new VorbisReader(new MemoryStream(asset._bytes, false), true);
        }

        public void Rewind()
        {
            _position = 0;
            if (_reader != null) _reader.SamplePosition = 0;
        }

        public int ReadMono(short[] output, int offset)
        {
            var channels = _asset._channels;
            int frames;
            if (_reader != null) {
                var count = _reader.ReadSamples(_floats, 0, Math.Min(_floats.Length, (output.Length - offset) * channels));
                
                if (_reader.Channels != channels || _reader.SampleRate != _asset._sampleRate)
                    throw new NotSupportedException("Vorbis streams that change channel count or sample rate are unsupported.");
                
                if (count % channels != 0) throw new InvalidDataException("Incomplete Vorbis sample frame.");

                frames = count / channels;
                for (var i = 0; i < frames; i++) {
                    var value = _floats[i * channels];
                    if (channels == 2) value = (value + _floats[i * channels + 1]) * 0.5f;
                    output[offset + i] = ToPcm(value);
                }
            }
            else {
                var stride = _asset._bits / 8;
                frames = Math.Min(output.Length - offset, (_asset._length - _position) / (stride * channels));

                for (var i = 0; i < frames; i++) {
                    var value = ReadWavSample(_asset._offset + _position, stride);
                    _position += stride;

                    if (channels == 2) {
                        value = (value + ReadWavSample(_asset._offset + _position, stride)) * 0.5f;
                        _position += stride;
                    }

                    output[offset + i] = ToPcm(value);
                }
            }

            return frames;
        }

        private float ReadWavSample(int offset, int stride)
        {
            var s = _asset._bytes.AsSpan(offset, stride);
            if (_asset._format == 3) return BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(s));

            return stride switch {
                1 => (s[0] - 128) / 128f,
                2 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768f,
                3 => ((s[0] | s[1] << 8 | s[2] << 16) << 8) / 2147483648f,
                4 => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648f,
                _ => throw new InvalidDataException()
            };
        }

        private static short ToPcm(float value)
        {
            return !float.IsFinite(value) ? (short)0 : (short)Math.Clamp(value * 32768f, -32768f, 32767f);
        }

        public void Dispose()
        {
            _reader?.Dispose();
        }
    }
}
