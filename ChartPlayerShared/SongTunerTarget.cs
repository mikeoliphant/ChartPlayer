using System;
using System.Collections.Generic;

namespace ChartPlayerShared;

public sealed record StringTarget(
    int StringIndex,
    string NoteName,
    double TargetMidi,
    double TargetHz);

public sealed record TunerReading(
    StringTarget Target,
    double DetectedHz,
    double CentsError,
    bool InTune);

public static class SongTunerTargetBuilder
{
    private static readonly string[] PitchNames =
        ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    // Standard open-string MIDI notes (low to high)
    private static readonly int[] StandardGuitarMidi = [40, 45, 50, 55, 59, 64]; // E2 A2 D3 G3 B3 E4
    private static readonly int[] StandardBassMidi = [28, 33, 38, 43];           // E1 A1 D2 G2

    public static IReadOnlyList<StringTarget> BuildTargets(
        int[]? stringSemitoneOffsets,
        double a440CentsOffset = 0,
        int userSemitoneOffset = 0,
        bool isBass = false)
    {
        int[] baseMidi = isBass ? StandardBassMidi : StandardGuitarMidi;
        int count = baseMidi.Length;
        var targets = new List<StringTarget>(count);

        for (int i = 0; i < count; i++)
        {
            int offset = (stringSemitoneOffsets != null && i < stringSemitoneOffsets.Length)
                ? stringSemitoneOffsets[i]
                : 0;

            double midi = baseMidi[i] + offset + userSemitoneOffset + (a440CentsOffset / 100.0);
            int nearestSemitone = (int)Math.Round(baseMidi[i] + offset + userSemitoneOffset);
            int octave = (nearestSemitone / 12) - 1;
            string name = $"{PitchNames[((nearestSemitone % 12) + 12) % 12]}{octave}";
            double hz = 440.0 * Math.Pow(2.0, (midi - 69.0) / 12.0);

            targets.Add(new StringTarget(i, name, midi, hz));
        }

        return targets;
    }

    public static string FormatTuningStrip(
        IReadOnlyList<StringTarget> targets,
        double a440CentsOffset = 0)
    {
        string notes = string.Join(" ", System.Linq.Enumerable.Select(targets, t => t.NoteName));
        if (Math.Abs(a440CentsOffset) < 0.5)
            return notes;

        double refHz = 440.0 * Math.Pow(2.0, a440CentsOffset / 1200.0);
        return $"{notes} (A={refHz:F1} Hz)";
    }

    public static TunerReading? EvaluatePitch(
        double detectedHz,
        IReadOnlyList<StringTarget> targets,
        double inTuneThresholdCents = 5.0)
    {
        if (detectedHz <= 20.0 || targets.Count == 0)
            return null;

        StringTarget best = targets[0];
        double bestCents = CentsDifference(detectedHz, best.TargetHz);

        for (int i = 1; i < targets.Count; i++)
        {
            double cents = CentsDifference(detectedHz, targets[i].TargetHz);
            if (Math.Abs(cents) < Math.Abs(bestCents))
            {
                best = targets[i];
                bestCents = cents;
            }
        }

        return new TunerReading(
            best,
            detectedHz,
            bestCents,
            Math.Abs(bestCents) <= inTuneThresholdCents);
    }

    private static double CentsDifference(double detectedHz, double targetHz) =>
        1200.0 * Math.Log2(detectedHz / targetHz);
}
