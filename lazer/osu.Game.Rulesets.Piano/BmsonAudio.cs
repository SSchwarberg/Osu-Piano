using System;
using System.Collections.Generic;
using System.IO;
using ManagedBass;
using ManagedBass.Mix;

namespace osu.Game.Rulesets.Piano;

// Render the chart's autoplay audio, including background channels and layered keysounds.
internal sealed class BmsonAudio
{
    private const int rate = 44100;
    private const int blockSize = 16384;
    private const int maxSamples = rate * 2 * 60 * 30;
    private readonly Dictionary<int, float[]> blocks = [];
    private int length;
    private readonly float[] buffer = new float[blockSize];

    private static int sampleAt(double ms)
    {
        double frame = Math.Round(ms * rate / 1000);
        if (!double.IsFinite(frame) || frame < 0 || frame >= maxSamples / 2)
            throw new InvalidDataException("The bmson audio exceeds the 30-minute import limit.");
        return (int)frame * 2;
    }

    public void Add(string file, List<double> restarts)
    {
        if (!Bass.Init(0) && Bass.LastError != Errors.Already)
            throw new InvalidDataException($"Could not initialise audio decoding ({Bass.LastError}).");

        for (int i = 0; i < restarts.Count; i++)
        {
            int offset = sampleAt(restarts[i]);
            int limit = i + 1 == restarts.Count ? maxSamples : sampleAt(restarts[i + 1]);
            int source = Bass.CreateStream(file, 0, 0, BassFlags.Decode | BassFlags.Float);
            if (source == 0) throw new InvalidDataException($"Could not decode {Path.GetFileName(file)} ({Bass.LastError}).");
            int mixer = 0;
            try
            {
                mixer = BassMix.CreateMixerStream(rate, 2, BassFlags.Decode | BassFlags.Float | BassFlags.MixerEnd);
                if (mixer == 0 || !BassMix.MixerAddChannel(mixer, source, BassFlags.MixerChanNoRampin))
                    throw new InvalidDataException($"Could not mix {Path.GetFileName(file)} ({Bass.LastError}).");
                while (offset < limit)
                {
                    int count = Math.Min(blockSize - offset % blockSize, limit - offset);
                    int bytes = Bass.ChannelGetData(mixer, buffer, count * sizeof(float));
                    if (bytes <= 0)
                    {
                        if (bytes < 0 && Bass.LastError != Errors.Ended)
                            throw new InvalidDataException($"Audio decode failed for {Path.GetFileName(file)} ({Bass.LastError}).");
                        break;
                    }
                    if (!blocks.TryGetValue(offset / blockSize, out var block))
                        blocks[offset / blockSize] = block = new float[blockSize];
                    int samples = bytes / sizeof(float);
                    for (int j = 0; j < samples; j++) block[offset % blockSize + j] += buffer[j];
                    offset += samples;
                    length = Math.Max(length, offset);
                }
                if (offset == maxSamples) throw new InvalidDataException("The bmson audio exceeds 30 minutes.");
            }
            finally
            {
                if (mixer != 0) Bass.StreamFree(mixer);
                Bass.StreamFree(source);
            }
        }
    }

    public void Write(string file, double lastNote)
    {
        if (length == 0) throw new InvalidDataException("The chart has no decodable audio.");
        length = Math.Max(length, sampleAt(lastNote) + 2);
        float peak = 1;
        foreach (var block in blocks.Values)
            foreach (float value in block) peak = Math.Max(peak, Math.Abs(value));

        using var writer = new BinaryWriter(File.Create(file));
        writer.Write("RIFF"u8);
        writer.Write(36 + length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)2);
        writer.Write(rate);
        writer.Write(rate * 4);
        writer.Write((short)4);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(length * 2);
        var pcm = new byte[blockSize * 2];
        for (int offset = 0; offset < length; offset += blockSize)
        {
            blocks.TryGetValue(offset / blockSize, out var block);
            int count = Math.Min(blockSize, length - offset);
            for (int j = 0; j < count; j++)
            {
                short value = (short)Math.Round((block?[j] ?? 0) / peak * short.MaxValue);
                pcm[j * 2] = (byte)value;
                pcm[j * 2 + 1] = (byte)(value >> 8);
            }
            writer.Write(pcm, 0, count * 2);
        }
    }
}
