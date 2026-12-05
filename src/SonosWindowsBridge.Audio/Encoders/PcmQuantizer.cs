using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SonosWindowsBridge.Audio.Encoders;

/// <summary>
/// Float32 → PCM 16/24 Bit. Werte, die exakt ins Zielraster passen, werden unverändert übernommen; nur
/// alle anderen bekommen TPDF-Dither. Unter einem halben LSB entsteht digitale Null, damit Stille nicht rauscht. Nur von einem Thread benutzen.
/// </summary>
public sealed class PcmQuantizer(int bits)
{
    private readonly int _bytesPerSample = bits is 16 or 24
        ? bits / 8
        : throw new ArgumentOutOfRangeException(nameof(bits), "Bittiefe muss 16 oder 24 sein.");

    private readonly int _max = (1 << (bits - 1)) - 1;
    private byte[] _output = new byte[4096];
    private uint _state = 0x9E3779B9;

    /// <summary>Zahl der zuletzt am Stück ohne Rundung übernommenen Abtastwerte ungleich Null.</summary>
    public long ExactRun { get; private set; }

    /// <summary>Das Ergebnis gilt bis zum nächsten Aufruf.</summary>
    public ReadOnlySpan<byte> Convert(ReadOnlySpan<byte> floatData)
    {
        var samples = MemoryMarshal.Cast<byte, float>(floatData);
        var length = samples.Length * _bytesPerSample;
        if (_output.Length < length)
        {
            _output = new byte[length];
        }

        var target = _output.AsSpan(0, length);
        var scale = _max + 1f;

        for (var i = 0; i < samples.Length; i++)
        {
            var scaled = samples[i] * scale;
            var value = 0;

            if (scaled == MathF.Floor(scaled) && scaled >= -_max - 1f && scaled <= _max)
            {
                value = (int)scaled;
                if (value != 0)
                {
                    ExactRun++;
                }
            }
            else if (MathF.Abs(scaled) >= 0.5f)
            {
                // Differenz-freie TPDF-Verteilung mit ±1 LSB Spitze.
                var dither = NextUniform() + NextUniform() - 1f;
                value = (int)Math.Clamp(MathF.Floor(scaled + dither + 0.5f), -_max - 1f, _max);
                ExactRun = 0;
            }

            if (_bytesPerSample == 2)
            {
                BinaryPrimitives.WriteInt16LittleEndian(target[(2 * i)..], (short)value);
            }
            else
            {
                target[3 * i] = (byte)value;
                target[(3 * i) + 1] = (byte)(value >> 8);
                target[(3 * i) + 2] = (byte)(value >> 16);
            }
        }

        return target;
    }

    private float NextUniform()
    {
        // xorshift32: schnell, ohne Allokationen, für Dither ausreichend.
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return (_state >> 8) * (1f / (1 << 24));
    }
}
