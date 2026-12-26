using System;
using System.Drawing;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using UILayout;

namespace ChartPlayer
{
    struct TargetNote
    {
        public ENoteName Note;
        public int DisplayOctave;
        public float Frequency;

        public TargetNote(float midiNote, float extraCents = 0)
        {
            int roundedMidi = (int)Math.Round(midiNote);
            this.Note = NoteUtil.GetNoteName(roundedMidi);
            this.DisplayOctave = (roundedMidi / 12) - 1;

            double totalMidi = midiNote + (extraCents / 100.0);
            this.Frequency = (float)(440.0 * Math.Pow(2.0, (totalMidi - 69.0) / 12.0));
        }
    }

    public class TunerInterface : Dock
    {
        static string[] noteNames = new string[]
        {
            "C","C#","D","Eb","E","F","F#","G","Ab","A", "Bb","B"
        };

        // Low-to-high standard open-string MIDI numbers matching NoteUtil.GetNoteName / GetNoteOctave
        static readonly int[] standardGuitarMidi = new int[] { 40, 45, 50, 55, 59, 64 };
        static readonly int[] standardBassMidi = new int[] { 28, 33, 38, 43 };
        const float InTuneCentsThreshold = 5.0f;

        public bool UseSongTuning { get; private set; } = true;
        public int LockedStringIndex { get; private set; } = -1;

        int tunerImageWidth = 260;
        int tunerImageHeight = 130;
        float currentPitchCenter;
        TargetNote closestNote = new TargetNote(40); // E2 = 82.4 Hz
        float lastPitchCenter = 0;
        float runningCentsOffset = 0;

        int queueSize = 40;
        Queue<float> pitchHistory = new Queue<float>();
        int frameCount = 0;
        DateTime startTime = DateTime.MinValue;
        int lastClosestNote = -1;
        int lastClosestOctave = -1;
        float lastCentsOffset = float.NaN;

        const int MedianWindowSize = 5;
        Queue<float> recentPitches = new Queue<float>();
        float[] medianScratch = new float[MedianWindowSize];


        TargetNote[] chromaticNotes;
        TargetNote[] songTargetNotes = null;
        TargetNote[] targetNotes;
        string cachedSongTuningLabel = null;

        TextButton tuningToggleButton;
        HorizontalStack stringLockRow;
        List<TextButton> stringLockButtons = new List<TextButton>();
        HorizontalStack noteDisplay;
        StringBuilderTextBlock tunerFrequencyDisplay;
        StringBuilderTextBlock tunerCentsDisplay;
        StringBuilderTextBlock tunerNoteDisplay;
        UIColor lineColor;
        EditableImage tunerImage;
        ImageElement tunerImageElement;

        Action<Point> lineDrawAction;
        Action<Point> tunerPointDrawAction;

        public TunerInterface()
            : base()
        {
            lineDrawAction = delegate (Point p)
            {
                tunerImage.SetPixel(p.X, p.Y, lineColor);
            };

            tunerPointDrawAction = delegate (Point p)
            {
                tunerImage.DrawCircle(p.X, p.Y, 1, UIColor.Yellow, fill: true);
            };

            int startNote = NoteUtil.GetMidiNoteNumber(ENoteName.B, 0);
            int endNote = NoteUtil.GetMidiNoteNumber(ENoteName.A, 6);

            closestNote = new TargetNote(40); // E2 = 82.4 Hz

            int startMidi = 23; // B0
            int endMidi = 93;   // A6

            chromaticNotes = new TargetNote[(endMidi - startMidi) + 1];

            for (int i = 0; i < chromaticNotes.Length; i++)
            {
                chromaticNotes[i] = new TargetNote(startMidi + i);
            }

            targetNotes = chromaticNotes;

            lineColor = UIColor.White;
            lineColor.A = 128;

            var tunerDock = new Dock();
            Children.Add(tunerDock);

            VerticalStack pitchStack = new VerticalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
                BackgroundColor = UIColor.Black,
                ChildSpacing = 2
            };
            tunerDock.Children.Add(pitchStack);

            tuningToggleButton = new TextButton("Chromatic", ToggleTuningMode)
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                DesiredHeight = 24,
                TextColor = UIColor.Yellow,
                BackgroundColor = UIColor.Black
            };
            pitchStack.Children.Add(tuningToggleButton);

            stringLockRow = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                DesiredHeight = 24,
                ChildSpacing = 2,
                BackgroundColor = UIColor.Black
            };
            pitchStack.Children.Add(stringLockRow);

            tunerImage = new EditableImage(new UIImage(tunerImageWidth, tunerImageHeight));
            tunerImage.Clear(UIColor.Black);
            tunerImage.UpdateImageData();

            tunerImageElement = new ImageElement(tunerImage.Image)
            {
                DesiredWidth = 260,
                DesiredHeight = 130
            };
            tunerImageElement.Image = tunerImage.Image;
            pitchStack.Children.Add(tunerImageElement);

            noteDisplay = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Padding = new LayoutPadding(4),
                DesiredHeight = 40,
                ChildSpacing = 4,
                BackgroundColor = lineColor
            };
            pitchStack.Children.Add(noteDisplay);

            tunerFrequencyDisplay = new StringBuilderTextBlock
            {
                TextColor = UIColor.White,
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };

            noteDisplay.Children.Add(new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 100,
                BackgroundColor = UIColor.Black,
                Child = tunerFrequencyDisplay
            });

            tunerNoteDisplay = new StringBuilderTextBlock
            {
                TextColor = UIColor.White,
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };

            noteDisplay.Children.Add(new UIElementWrapper()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                BackgroundColor = UIColor.Black,
                Child = tunerNoteDisplay
            });

            tunerCentsDisplay = new StringBuilderTextBlock
            {
                TextColor = UIColor.White,
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };

            noteDisplay.Children.Add(new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 100,
                BackgroundColor = UIColor.Black,
                Child = tunerCentsDisplay
            });
        }

        public void ToggleTuningMode()
        {
            if (songTargetNotes == null)
                return;

            UseSongTuning = !UseSongTuning;
            LockedStringIndex = -1;
            targetNotes = UseSongTuning ? songTargetNotes : chromaticNotes;
            lastCentsOffset = float.NaN;
            lastClosestNote = -1;
            lastClosestOctave = -1;
            RefreshTuningHeader();
        }

        public void ToggleStringLock(int stringIndex)
        {
            if ((songTargetNotes == null) || (stringIndex < 0) || (stringIndex >= songTargetNotes.Length))
                return;

            if (!UseSongTuning)
            {
                UseSongTuning = true;
                targetNotes = songTargetNotes;
            }

            LockedStringIndex = (LockedStringIndex == stringIndex) ? -1 : stringIndex;
            lastCentsOffset = float.NaN;
            lastClosestNote = -1;
            lastClosestOctave = -1;
            RefreshTuningHeader();
        }

        void RebuildStringLockButtons(string[] labels)
        {
            stringLockRow.Children.Clear();
            stringLockButtons.Clear();

            if (labels == null)
                return;

            for (int i = 0; i < labels.Length; i++)
            {
                int index = i;
                var button = new TextButton(labels[i], delegate { ToggleStringLock(index); })
                {
                    HorizontalAlignment = EHorizontalAlignment.Stretch,
                    VerticalAlignment = EVerticalAlignment.Stretch,
                    TextColor = UIColor.White,
                    BackgroundColor = UIColor.Black
                };

                stringLockButtons.Add(button);
                stringLockRow.Children.Add(button);
            }
        }

        void RefreshTuningHeader()
        {
            if (UseSongTuning && !string.IsNullOrEmpty(cachedSongTuningLabel))
            {
                tuningToggleButton.Text = (LockedStringIndex >= 0)
                    ? cachedSongTuningLabel + " [LOCK]"
                    : cachedSongTuningLabel;
            }
            else
            {
                tuningToggleButton.Text = "Chromatic";
            }

            for (int i = 0; i < stringLockButtons.Count; i++)
            {
                bool isLocked = UseSongTuning && (i == LockedStringIndex);
                stringLockButtons[i].TextColor = isLocked ? UIColor.Yellow : UIColor.White;
            }

            UpdateContentLayout();
        }

        public void ClearSongTuning()
        {
            songTargetNotes = null;
            cachedSongTuningLabel = null;
            LockedStringIndex = -1;
            targetNotes = chromaticNotes;
            lastCentsOffset = float.NaN;
            lastClosestNote = -1;
            lastClosestOctave = -1;
            RebuildStringLockButtons(null);
            RefreshTuningHeader();
        }

        public void SetSongTuning(
            IReadOnlyList<int> stringSemitoneOffsets,
            float a440CentsOffset = 0,
            float userSemitoneOffset = 0,
            bool isBass = false)
        {
            int[] baseMidi = isBass ? standardBassMidi : standardGuitarMidi;
            var songTargets = new TargetNote[baseMidi.Length];
            var stringLabels = new string[baseMidi.Length];
            var labelBuilder = new StringBuilder();

            for (int i = 0; i < baseMidi.Length; i++)
            {
                int stringOffset = (stringSemitoneOffsets != null && i < stringSemitoneOffsets.Count)
                    ? stringSemitoneOffsets[i]
                    : 0;

                float totalSemitones = baseMidi[i] + stringOffset + userSemitoneOffset;
                songTargets[i] = new TargetNote(totalSemitones, a440CentsOffset);

                string label = noteNames[(int)songTargets[i].Note] + songTargets[i].DisplayOctave;
                stringLabels[i] = label;

                if (i > 0)
                    labelBuilder.Append(' ');

                labelBuilder.Append(label);
            }

            if (Math.Abs(a440CentsOffset) >= 0.5f)
            {
                float refHz = (float)(440.0 * Math.Pow(2.0, a440CentsOffset / 1200.0));
                labelBuilder.Append($" (A={refHz:F1}Hz)");
            }

            songTargetNotes = songTargets;
            cachedSongTuningLabel = labelBuilder.ToString();

            if (LockedStringIndex >= songTargets.Length)
                LockedStringIndex = -1;

            targetNotes = UseSongTuning ? songTargetNotes : chromaticNotes;
            lastCentsOffset = float.NaN;
            lastClosestNote = -1;
            lastClosestOctave = -1;
            RebuildStringLockButtons(stringLabels);
            RefreshTuningHeader();
        }

        public void UpdateTuner(float value)
        {
            float newPitch = value;

            if (frameCount == 0)
            {
                DateTime now = DateTime.Now;

                if (startTime != DateTime.MinValue)
                {
                    float elapsedSecs = (float)(now - startTime).TotalSeconds;

                    if (elapsedSecs < 1)
                    {
                        queueSize = (int)((1 / elapsedSecs) * 10);
                    }
                }

                startTime = now;
                frameCount = 10;
            }
            else
            {
                frameCount--;
            }

            tunerImage.Clear(UIColor.Black);

            bool hasLockedTarget = UseSongTuning &&
                (songTargetNotes != null) &&
                (LockedStringIndex >= 0) &&
                (LockedStringIndex < songTargetNotes.Length);

            if (hasLockedTarget)
            {
                closestNote = songTargetNotes[LockedStringIndex];
            }

            if (newPitch > 20)
            {
                if (hasLockedTarget)
                {
                    float targetHz = closestNote.Frequency;

                    // Fold 2nd/3rd octave harmonic jumps back onto the locked string's octave
                    while (newPitch > targetHz * 1.41421356f)
                        newPitch *= 0.5f;

                    while (newPitch < targetHz * 0.70710678f)
                        newPitch *= 2.0f;
                }

                recentPitches.Enqueue(newPitch);
                while (recentPitches.Count > MedianWindowSize)
                    recentPitches.Dequeue();

                int count = 0;
                foreach (float p in recentPitches)
                    medianScratch[count++] = p;

                Array.Sort(medianScratch, 0, count);
                float stablePitch = medianScratch[count / 2];

                if (!hasLockedTarget)
                {
                    float diff = float.MaxValue;

                    foreach (TargetNote note in targetNotes)
                    {
                        float targetDiff = Math.Abs((float)(1200 * Math.Log(stablePitch / note.Frequency, 2)));

                        if (targetDiff > diff)
                            break;

                        diff = targetDiff;
                        closestNote = note;
                    }
                }

                currentPitchCenter = closestNote.Frequency;

                float centsOffset = (float)(1200 * Math.Log(stablePitch / currentPitchCenter, 2));

                if (currentPitchCenter != lastPitchCenter)
                {
                    lastPitchCenter = currentPitchCenter;
                    lastCentsOffset = centsOffset;
                    runningCentsOffset = centsOffset;
                }
                else if (!float.IsNaN(lastCentsOffset))
                {
                    centsOffset = (0.2f * centsOffset) + (0.8f * lastCentsOffset);
                    lastCentsOffset = centsOffset;
                }
                else
                {
                    lastCentsOffset = centsOffset;
                }

                pitchHistory.Enqueue(centsOffset);

                int integer = (int)Math.Floor(stablePitch);

                tunerFrequencyDisplay.StringBuilder.Clear();
                tunerFrequencyDisplay.StringBuilder.AppendNumber(integer);
                tunerFrequencyDisplay.StringBuilder.Append('.');
                tunerFrequencyDisplay.StringBuilder.AppendNumber((int)Math.Round((stablePitch - (float)integer) * 10));
                tunerFrequencyDisplay.StringBuilder.Append("Hz");

                runningCentsOffset = (runningCentsOffset * 0.85f) + (centsOffset * 0.15f);

                tunerCentsDisplay.StringBuilder.Clear();

                if (Math.Abs(runningCentsOffset) <= InTuneCentsThreshold)
                {
                    tunerCentsDisplay.TextColor = UIColor.Green;
                    tunerCentsDisplay.StringBuilder.Append("OK ");
                }
                else if (runningCentsOffset < 0)
                {
                    tunerCentsDisplay.TextColor = UIColor.Yellow;
                    tunerCentsDisplay.StringBuilder.Append("UP ");
                }
                else
                {
                    tunerCentsDisplay.TextColor = UIColor.Red;
                    tunerCentsDisplay.StringBuilder.Append("DOWN ");
                }

                int intOffset = (int)Math.Round(runningCentsOffset);

                if (intOffset != 0)
                    tunerCentsDisplay.StringBuilder.Append((runningCentsOffset > 0) ? "+" : "-");

                tunerCentsDisplay.StringBuilder.AppendNumber(Math.Abs(intOffset));

                noteDisplay.UpdateContentLayout();
            }
            else
            {
                recentPitches.Clear();
                pitchHistory.Enqueue(float.NaN);
                lastCentsOffset = float.NaN;
            }

            while (pitchHistory.Count > queueSize)
            {
                float val;

                pitchHistory.TryDequeue(out val);
            }

            if (lastClosestNote != (int)closestNote.Note || lastClosestOctave != closestNote.DisplayOctave)
            {
                tunerNoteDisplay.StringBuilder.Clear();
                tunerNoteDisplay.StringBuilder.Append(noteNames[(int)closestNote.Note]);
                tunerNoteDisplay.StringBuilder.AppendNumber(closestNote.DisplayOctave);

                lastClosestNote = (int)closestNote.Note;
                lastClosestOctave = closestNote.DisplayOctave;

                noteDisplay.UpdateContentLayout();
            }

            float closestY = (tunerImageHeight / 2) - 1;

            float step = (float)tunerImageWidth / (float)(queueSize - 1);

            float offset = (step / 2);

            int lastX = -1;
            int lastY = -1;
            float lastOffset = float.NaN;

            foreach (float centsOffset in pitchHistory)
            {
                if (!float.IsNaN(centsOffset))
                {
                    float semitoneOffset = centsOffset / 100;

                    float rawY = ((float)tunerImageHeight / 2) + (-semitoneOffset * (float)tunerImageHeight);
                    float yOffset = hasLockedTarget
                        ? Math.Clamp(rawY, 2, tunerImageHeight - 3)
                        : rawY;

                    float xOffset = offset;

                    if ((yOffset > 0) && (yOffset < tunerImageHeight))
                    {
                        if (!float.IsNaN(lastOffset))
                            tunerImage.DrawLine(new Vector2(lastX, lastY), new Vector2((int)xOffset, (int)Math.Round(yOffset)), tunerPointDrawAction);

                        lastX = (int)xOffset;
                        lastY = (int)yOffset;
                    }
                }

                lastOffset = centsOffset;

                offset += step;
            }

            tunerImage.DrawLine(new Vector2(0, (int)closestY), new Vector2(tunerImage.ImageWidth - 1, (int)closestY), lineDrawAction);

            tunerImage.UpdateImageData();

            noteDisplay.UpdateContentLayout();
        }
    }
}
