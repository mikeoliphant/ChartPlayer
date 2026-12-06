using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using AudioDecode;

namespace ChartPlayer
{
    // A song's audio, as stereo: one file, or every .ogg in a folder (the stems) except the excluded ones, mixed. Holds
    // the files open until disposed.
    public class AudioFileMixer : IDisposable
    {
        public TimeSpan TotalTime { get; private set; }
        public long TotalSamples { get; private set; }
        public int SampleRate { get; private set; }

        List<AudioDecoder> decoders = new List<AudioDecoder>();
        float[] mixBuf = new float[0];

        public AudioFileMixer(string oggPath, params string[] excludePatterns)
        {
            try
            {
                if (oggPath.EndsWith(".ogg", StringComparison.InvariantCultureIgnoreCase))
                {
                    decoders.Add(new AudioDecoder(oggPath));
                }
                else
                {
                    foreach (string ogg in Directory.GetFiles(oggPath, "*.ogg"))
                    {
                        bool exclude = false;

                        // File name wildcards ("drums*.ogg"), as ChartConverter writes stems for Directory.GetFiles
                        foreach (string excludePattern in excludePatterns)
                        {
                            if ((!String.IsNullOrEmpty(excludePattern)) && FileSystemName.MatchesSimpleExpression(excludePattern, Path.GetFileName(ogg), ignoreCase: true))
                            {
                                exclude = true;

                                break;
                            }
                        }

                        if (exclude)
                            continue;

                        decoders.Add(new AudioDecoder(ogg));
                    }
                }

                if (decoders.Count == 0)
                    throw new InvalidOperationException("Song has no audio file");

                SampleRate = decoders[0].SampleRate;

                if (decoders.Any(d => d.SampleRate != SampleRate))
                    throw new InvalidOperationException("Song's audio files have different sample rates");

                TotalSamples = decoders.Max(d => d.NumFrames);
                TotalTime = TimeSpan.FromSeconds((double)TotalSamples / SampleRate);
            }
            catch
            {
                Dispose();

                throw;
            }
        }

        // Reads interleaved stereo: count is in samples (two per frame). Returns the samples read, fewer only at the end.
        public int ReadSamples(float[] buffer, int offset, int count)
        {
            int frames = count / 2;

            // One stereo file: as it is
            if ((decoders.Count == 1) && (decoders[0].Channels == 2))
                return decoders[0].Read(buffer.AsSpan(offset, frames * 2)) * 2;

            Array.Clear(buffer, offset, frames * 2);

            int read = 0;

            foreach (var decoder in decoders)
            {
                int channels = decoder.Channels;

                if (mixBuf.Length < (frames * channels))
                    Array.Resize(ref mixBuf, frames * channels);

                int toMix = decoder.Read(mixBuf.AsSpan(0, frames * channels));

                // The longest file sets the length: one that has ended adds silence
                read = Math.Max(read, toMix);

                int pos = offset;

                if (channels == 1)
                {
                    for (int i = 0; i < toMix; i++)
                    {
                        buffer[pos++] += mixBuf[i] * 0.6f;
                        buffer[pos++] += mixBuf[i] * 0.6f;
                    }
                }
                else
                {
                    // Stereo (more channels: the first two)
                    for (int i = 0; i < toMix; i++)
                    {
                        buffer[pos++] += mixBuf[i * channels] * 0.6f;
                        buffer[pos++] += mixBuf[(i * channels) + 1] * 0.6f;
                    }
                }
            }

            return read * 2;
        }

        public void Dispose()
        {
            foreach (var decoder in decoders)
                decoder.Dispose();

            decoders.Clear();
        }
    }
}
