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

        // Zero-padded spectrum: a SpecWindow-sized Hann window is zero-padded up to SpecFFTSize, improving
        // frequency resolution (finer bins) for low-tuned guitars without lengthening the time window.
        const int SpecWindow = 8192;
        const int SpecFFTSize = 16384;
        const int CorrFFTSize = 4096;

        // Candidate pitches: at least this much correlation (the sum of x[n] * x[n + period]), which also keeps quiet
        // input and noise out
        const float MinCorrelation = 0.5f;
        const double MinPitchFrequency = 30;

        // Gating and smoothing for CurrentPitch
        const float MinClarity = 0.30f;
        const float PeakFraction = 0.70f;
        const double MinRmsDb = -80.0;
        const double HoldMaxMs = 150.0;

        // The spectrum's peak needs this much for a note to count. 1.35 matches the threshold of 1 on PitchDetect's
        // spectrum, which averaged |Re + Im| and came out about 1.35 times lower than the true magnitude.
        const float MinSpectrumPeak = 1.35f;

        PitchDetector<float> pitchDetector;
        MagnitudeSpectrum<float> spectrumDetector;
        float[] fftData;
        float[] spectrum;
        float[] padded;
        float[] hannWindow;
        int msPerPass = 50;

        Stopwatch stopwatch = new Stopwatch();
        bool stop = false;
        float validPitchRatio = MathF.Pow(2, 0.5f / 12.0f); // half a semitone
        int[] topX = new int[6];
        int numPeaks;
        PitchPeak<float>[] peaks = new PitchPeak<float>[16];
        SampleHistory<float>.SampleProcessDelegate copyDelegate;

        double prevRmsDb = -100.0;
        int skipPasses = 0;
        double holdTimerMs = 0.0;
        double smoothedCents = 0.0;
        bool hasSmoothed = false;
        readonly double[] medianBuf = new double[5];
        int medianIdx = 0;

        public NoteDetector(int sampleRate)
        {
            pitchDetector = new();
            pitchDetector.Init(sampleRate, CorrFFTSize);

            spectrumDetector = new();
            spectrumDetector.Init(SpecFFTSize, SpectrumWindow.Rectangular);

            fftData = new float[Math.Max(SpecWindow, CorrFFTSize)];
            spectrum = new float[spectrumDetector.NumBins];
            padded = new float[SpecFFTSize];
            hannWindow = new float[SpecWindow];

            for (int i = 0; i < SpecWindow; i++)
                hannWindow[i] = 0.5f * (1.0f - MathF.Cos(2.0f * MathF.PI * i / (SpecWindow - 1)));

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
            return (SpecFFTSize * (frequency / ChartPlayerGame.Instance.Plugin.Host.SampleRate));
        }

        void CopyAudio(ReadOnlySpan<float> samples, int offset)
        {
            for (int pos = 0; pos < samples.Length; pos++)
            {
                fftData[pos + offset] = samples[pos];
            }
        }

        static double Median5(double[] values)
        {
            Span<double> tmp = stackalloc double[5];
            values.AsSpan().CopyTo(tmp);
            tmp.Sort();
            return tmp[2];
        }

        void UpdateFFT()
        {
            SampleHistory<float> history = ChartPlayerGame.Instance.Plugin.SampleHistory;

            history.Process(copyDelegate, Math.Max(SpecWindow, CorrFFTSize));

            int offset = fftData.Length - CorrFFTSize;

            ReadOnlySpan<float> corrWindow = new ReadOnlySpan<float>(fftData, offset, CorrFFTSize);

            numPeaks = pitchDetector.DetectPeaks(corrWindow, peaks, MinCorrelation, MinPitchFrequency);

            // Unused entries are zero: the checks below go over the whole array
            Array.Clear(peaks, numPeaks, peaks.Length - numPeaks);

            double sumSq = 0.0;
            for (int i = 0; i < corrWindow.Length; i++)
                sumSq += (double)corrWindow[i] * corrWindow[i];

            double rms = Math.Sqrt(sumSq / corrWindow.Length);
            double rmsDb = 20.0 * Math.Log10(Math.Max(rms, 1e-9));
            bool pickHit = (rmsDb - prevRmsDb) > 8.0;
            prevRmsDb = rmsDb;

            if (pickHit)
                skipPasses = 1; // msPerPass is 50 ms, so 1 pass skips the pick transient

            if (skipPasses > 0)
            {
                skipPasses--;
            }
            else
            {
                int chosen = -1;

                if (rmsDb > MinRmsDb && numPeaks > 0)
                {
                    float maxCorr = 0.0f;
                    for (int i = 0; i < numPeaks; i++)
                    {
                        if (peaks[i].Clarity >= MinClarity && peaks[i].Correlation > maxCorr)
                            maxCorr = peaks[i].Correlation;
                    }

                    if (maxCorr > 0.0f)
                    {
                        float threshold = maxCorr * PeakFraction;

                        // peaks is ordered highest frequency first
                        for (int i = 0; i < numPeaks; i++)
                        {
                            if (peaks[i].Clarity < MinClarity)
                                continue;

                            float score = peaks[i].Correlation;
                            if (CurrentPitch > 0 && Math.Abs(NoteUtil.GetSemitoneDifference(CurrentPitch, peaks[i].Frequency)) < 0.6)
                                score *= 1.08f;

                            if (score >= threshold)
                            {
                                chosen = i;
                                break;
                            }
                        }
                    }

                }

                if (chosen >= 0)
                {
                    holdTimerMs = 0.0;
                    double cents = 6900.0 + 1200.0 * Math.Log2(peaks[chosen].Frequency / 440.0);
                    medianBuf[medianIdx++ % medianBuf.Length] = cents;

                    if (!hasSmoothed)
                    {
                        Array.Fill(medianBuf, cents);
                        smoothedCents = cents;
                        hasSmoothed = true;
                    }
                    else
                    {
                        double med = Median5(medianBuf);
                        if (Math.Abs(med - smoothedCents) > 65.0)
                        {
                            Array.Fill(medianBuf, med);
                            smoothedCents = med;
                        }
                        else
                        {
                            double alpha = Math.Abs(med - smoothedCents) < 15.0 ? 0.18 : 0.55;
                            smoothedCents += alpha * (med - smoothedCents);
                        }
                    }

                    CurrentPitch = (float)(440.0 * Math.Pow(2.0, (smoothedCents - 6900.0) / 1200.0));
                }
                else
                {
                    holdTimerMs += msPerPass;
                    if (holdTimerMs >= HoldMaxMs)
                    {
                        hasSmoothed = false;
                        CurrentPitch = 0;
                    }
                }
            }

            // Zero-pad: Hann-window the last SpecWindow samples, then pad with zeros up to SpecFFTSize
            offset = fftData.Length - SpecWindow;

            for (int i = 0; i < SpecWindow; i++)
                padded[i] = fftData[offset + i] * hannWindow[i];

            for (int i = SpecWindow; i < SpecFFTSize; i++)
                padded[i] = 0.0f;

            spectrumDetector.Compute(new ReadOnlySpan<float>(padded), spectrum);
        }

        // A frequency's peak is at its nearest bin (or the next one, within 0.4 of a bin)
        bool IsPeak(double bin)
        {
            return topX.Contains((int)Math.Round(bin)) || topX.Contains((int)Math.Round(bin - 0.4)) ||
                topX.Contains((int)Math.Round(bin + 0.4));
        }

        // Like IsPeak, but allows a tolerance of +/- toleranceBins bins around the expected bin, which helps
        // with low-tuned guitars where the fundamental lands between FFT bins.
        bool IsPeakNear(double bin, int toleranceBins)
        {
            int rounded = (int)Math.Round(bin);

            for (int d = -toleranceBins; d <= toleranceBins; d++)
            {
                if (topX.Contains(rounded + d))
                    return true;
            }

            return false;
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

            // For chords (especially on low-tuned guitars) the fundamental of a low string is often weak or
            // slightly off-bin, so we allow a small tolerance (about half a semitone) around each expected
            // frequency and only require most (not necessarily all) of the chord's notes to be present.
            int found = 0;

            for (int pos = 0; pos < numFreqs; pos++)
            {
                double bin = GetBin(frequencies[pos]);

                bool present = IsPeakNear(bin, 2) || IsPeakNear(bin / 2, 2) || IsPeakNear(bin / 4, 2) || IsPeakNear(bin * 2, 2);

                if (present)
                    found++;
            }

            // Require at least ceil(numFreqs * 0.75) notes (so a 4-note chord needs 3, a 2-note chord needs 2)
            int required = (int)Math.Ceiling(numFreqs * 0.75);

            if (required < 1)
                required = 1;

            return found >= required;
        }
    }
}
