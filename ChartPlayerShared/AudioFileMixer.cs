using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Numerics;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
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

        // Several files are decoded a chunk at a time, in parallel (one stream can't be split, but files can), on at most
        // half the logical processors, so loading a song (in the background) leaves room for the rest of the program
        const int ChunkFrames = 48000;
        const float StemGain = 0.6f;

        static readonly ParallelOptions parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

        List<AudioDecoder> decoders = new List<AudioDecoder>();
        float[] chunk;
        int chunkFrames = 0;
        int chunkPosition = 0;
        float[][] stemBuffers;
        float[][] decodeBuffers;
        int[] stemFrames;

        public AudioFileMixer(string oggPath, params string[] excludePatterns)
        {
            try
            {
                if (oggPath.EndsWith(".ogg", StringComparison.InvariantCultureIgnoreCase) ||
                    oggPath.EndsWith(".flac", StringComparison.InvariantCultureIgnoreCase))
                {
                    decoders.Add(new AudioDecoder(oggPath));
                }
                else
                {
                    // When both an .ogg and a .flac exist for the same stem, prefer the .flac.
                    var candidateFiles = Directory.GetFiles(oggPath, "*.ogg")
                        .Concat(Directory.GetFiles(oggPath, "*.flac"))
                        .GroupBy(f => Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase)
                        .Select(g => g.OrderByDescending(f => Path.GetExtension(f).Equals(".flac", StringComparison.InvariantCultureIgnoreCase) ? 1 : 0).First())
                        .ToList();

                    foreach (string ogg in candidateFiles)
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

            // Otherwise from the mixed chunk, decoding the next when it runs out
            int done = 0;

            while (done < frames)
            {
                if (chunkPosition == chunkFrames)
                {
                    MixChunk();

                    if (chunkFrames == 0)
                        break;
                }

                int copy = Math.Min(frames - done, chunkFrames - chunkPosition);

                Array.Copy(chunk, chunkPosition * 2, buffer, offset + (done * 2), copy * 2);

                chunkPosition += copy;
                done += copy;
            }

            return done * 2;
        }

        // Decodes the next chunk of every file, the files in parallel, and mixes them into chunk. Each file is made stereo
        // and scaled on its own thread; the sum is then taken in file order (so the result doesn't depend on the threads).
        void MixChunk()
        {
            int numDecoders = decoders.Count;

            if (stemBuffers == null)
            {
                chunk = new float[ChunkFrames * 2];
                stemBuffers = new float[numDecoders][];
                decodeBuffers = new float[numDecoders][];
                stemFrames = new int[numDecoders];

                for (int i = 0; i < numDecoders; i++)
                {
                    stemBuffers[i] = new float[ChunkFrames * 2];

                    // Stereo decodes straight into its stem buffer; other channel counts need one of their own
                    if (decoders[i].Channels != 2)
                        decodeBuffers[i] = new float[ChunkFrames * decoders[i].Channels];
                }
            }

            try
            {
                Parallel.For(0, numDecoders, parallelOptions, DecodeStem);
            }
            catch (AggregateException exception) when (exception.InnerExceptions.Count == 1)
            {
                // A file that fails to decode: its own exception, as reading it directly would throw
                ExceptionDispatchInfo.Throw(exception.InnerExceptions[0]);
            }

            // The longest file sets the length: one that has ended adds silence
            chunkFrames = stemFrames.Max();
            chunkPosition = 0;

            Span<float> mix = chunk.AsSpan(0, chunkFrames * 2);

            mix.Clear();

            for (int i = 0; i < numDecoders; i++)
                AddTo(mix, stemBuffers[i].AsSpan(0, stemFrames[i] * 2));
        }

        // One file's next chunk, as stereo with the mix gain, into its stem buffer
        void DecodeStem(int index)
        {
            AudioDecoder decoder = decoders[index];
            int channels = decoder.Channels;
            float[] stem = stemBuffers[index];

            if (channels == 2)
            {
                int frames = decoder.Read(stem);

                for (int i = 0; i < (frames * 2); i++)
                    stem[i] *= StemGain;

                stemFrames[index] = frames;

                return;
            }

            float[] decoded = decodeBuffers[index];
            int read = decoder.Read(decoded);

            if (channels == 1)
            {
                for (int i = 0; i < read; i++)
                {
                    stem[i * 2] = decoded[i] * StemGain;
                    stem[(i * 2) + 1] = decoded[i] * StemGain;
                }
            }
            else
            {
                // More than two channels: the first two
                for (int i = 0; i < read; i++)
                {
                    stem[i * 2] = decoded[i * channels] * StemGain;
                    stem[(i * 2) + 1] = decoded[(i * channels) + 1] * StemGain;
                }
            }

            stemFrames[index] = read;
        }

        // destination[i] += source[i] for every sample of source, a vector at a time
        static void AddTo(Span<float> destination, ReadOnlySpan<float> source)
        {
            int i = 0;

            if (Vector.IsHardwareAccelerated)
            {
                Span<Vector<float>> destinationVectors = MemoryMarshal.Cast<float, Vector<float>>(destination.Slice(0, source.Length));
                ReadOnlySpan<Vector<float>> sourceVectors = MemoryMarshal.Cast<float, Vector<float>>(source);

                for (int v = 0; v < sourceVectors.Length; v++)
                    destinationVectors[v] += sourceVectors[v];

                i = sourceVectors.Length * Vector<float>.Count;
            }

            for (; i < source.Length; i++)
                destination[i] += source[i];
        }

        public void Dispose()
        {
            foreach (var decoder in decoders)
                decoder.Dispose();

            decoders.Clear();
        }
    }
}
