using AudioPlugSharp;
using AudioDsp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace ChartPlayer
{
    public class NoteDetector
    {
        public double MaxFrequency { get; set; }
        public float CurrentPitch { get; private set; } = 0;

        const int SpecFFTSize = 8192;
        const int CorrFFTSize = 4096;

        // Candidate pitches: at least this much correlation (the sum of x[n] * x[n + period]), which also keeps quiet
        // input and noise out
        const float MinCorrelation = 0.5f;
        const double MinPitchFrequency = 30;

        // The spectrum's peak needs this much for a note to count. 1.35 matches the threshold of 1 on PitchDetect's
        // spectrum, which averaged |Re + Im| and came out about 1.35 times lower than the true magnitude.
        const float MinSpectrumPeak = 1.35f;

        PitchDetector<float> pitchDetector;
        MagnitudeSpectrum<float> spectrumDetector;
        float[] fftData;
        float[] spectrum;
        int msPerPass = 50;

        Stopwatch stopwatch = new Stopwatch();
        bool stop = false;
        float validPitchRatio = MathF.Pow(2, 0.5f / 12.0f); // half a semitone
        int[] topX = new int[6];
        int numPeaks;
        PitchPeak<float>[] peaks = new PitchPeak<float>[16];
        SampleHistory<float>.SampleProcessDelegate copyDelegate;

        public NoteDetector(int sampleRate)
        {
            pitchDetector = new();
            pitchDetector.Init(sampleRate, CorrFFTSize);

            spectrumDetector = new();
            spectrumDetector.Init(SpecFFTSize, SpectrumWindow.Hann);

            fftData = new float[Math.Max(SpecFFTSize, CorrFFTSize)];
            spectrum = new float[spectrumDetector.NumBins];

            copyDelegate = CopyAudio;
        }

        public void Run()
        {
            while (!stop)
            {
                stopwatch.Reset();
                stopwatch.Start();

                UpdateFFT();

                double elapsedMS = stopwatch.Elapsed.TotalMilliseconds;

                if (elapsedMS < msPerPass)
                {
                    Thread.Sleep(msPerPass - (int)elapsedMS);
                }
            }

            // This thread is the only one that uses them
            pitchDetector.Dispose();
            spectrumDetector.Dispose();
        }

        public void Stop()
        {
            stop = true;
        }

        double GetBin(double frequency)
        {
            return (fftData.Length * (frequency / ChartPlayerGame.Instance.Plugin.Host.SampleRate));
        }

        void CopyAudio(ReadOnlySpan<float> samples, int offset)
        {
            for (int pos = 0; pos < samples.Length; pos++)
            {
                fftData[pos + offset] = samples[pos];
            }
        }

        void UpdateFFT()
        {
            SampleHistory<float> history = ChartPlayerGame.Instance.Plugin.SampleHistory;

            history.Process(copyDelegate, Math.Max(SpecFFTSize, CorrFFTSize));

            int offset = fftData.Length - CorrFFTSize;

            float newPitch = 0;

            numPeaks = pitchDetector.DetectPeaks(new ReadOnlySpan<float>(fftData, offset, CorrFFTSize), peaks, MinCorrelation,
                MinPitchFrequency);

            // Unused entries are zero: the checks below go over the whole array
            Array.Clear(peaks, numPeaks, peaks.Length - numPeaks);

            if (numPeaks > 0)
            {
                if (CurrentPitch != 0)
                {
                    for (int i = 0; i < numPeaks; i++)
                    {
                        if (Math.Abs(NoteUtil.GetSemitoneDifference(CurrentPitch, peaks[i].Frequency)) < 0.5)
                        {
                            newPitch = peaks[i].Frequency;

                            break;
                        }
                    }
                }

                if (newPitch == 0)
                {
                    float maxPeak = peaks.Select(p => p.Correlation).Max();

                    newPitch = peaks.Where(p => p.Correlation > (maxPeak * 0.25f)).FirstOrDefault().Frequency;
                }
            }

            CurrentPitch = newPitch;

            offset = fftData.Length - SpecFFTSize;

            spectrumDetector.Compute(new ReadOnlySpan<float>(fftData, offset, SpecFFTSize), spectrum);
        }

        // A frequency's peak is at its nearest bin (or the next one, within 0.4 of a bin)
        bool IsPeak(double bin)
        {
            return topX.Contains((int)Math.Round(bin)) || topX.Contains((int)Math.Round(bin - 0.4)) ||
                topX.Contains((int)Math.Round(bin + 0.4));
        }

        bool IsCloseEnough(float pitch, float desiredPitch)
        {
            float ratio = desiredPitch / pitch;

            if (ratio < 1)
                ratio = 1.0f / ratio;

            return ratio < validPitchRatio;
        }

        public bool NoteDetect(double minFrequency, double maxFrequency)
        {
            if (numPeaks == 0)
                return false;

            foreach (var peak in peaks)
            {
                if ((peak.Frequency > minFrequency) && (peak.Frequency < maxFrequency))
                    return true;

                // Allow octave down
                if (((peak.Frequency / 2) > minFrequency) && ((peak.Frequency / 2) < maxFrequency))
                    return true;

                // Allow octave up
                if (((peak.Frequency * 2) > minFrequency) && ((peak.Frequency * 2) < maxFrequency))
                    return true;
            }

            return false;
        }

        public bool NoteDetect(double frequency)
        {
            if (frequency == 0)
            {
                return (spectrum.Max() > MinSpectrumPeak);
            }

            return NoteDetect(frequency / validPitchRatio, frequency * validPitchRatio);
        }

        public bool NoteDetect(double[] frequencies, int numFreqs)
        {
            double max = spectrum.Max();

            if (max < MinSpectrumPeak)
                return false;

            double min = max * 0.1;

            int topPos = 0;

            Array.Clear(topX);

            for (int bin = 1; bin < (spectrum.Length - 1); bin++)
            {
                if (spectrum[bin] < min)
                    continue;

                if ((spectrum[bin] > spectrum[bin - 1]) && (spectrum[bin] > spectrum[bin + 1]))
                {
                    topX[topPos++] = bin;

                    if (topPos == topX.Length)
                        break;
                }
            }

            for(int pos = 0; pos < numFreqs; pos++)
            {
                double bin = GetBin(frequencies[pos]);

                if (!IsPeak(bin) && !IsPeak(bin / 2) && !IsPeak(bin / 4) && !IsPeak(bin * 2))
                    return false;
            }

            return true;
        }
    }
}
