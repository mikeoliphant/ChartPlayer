using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Drawing;
using System.Numerics;
using UILayout;
using SongFormat;

namespace ChartPlayer
{
    public class FretCamera : Camera3D
    {
        public float CameraDistance { get; private set; } = 70;
        public float FocusDist { get; set; } = 600;
        public EHighwayCameraMode Mode { get; set; } = EHighwayCameraMode.Dynamic;
        public float FixedMinFret { get; set; } = 1;
        public float FixedMaxFret { get; set; } = 12;

        const float MinSpanFrets = 5.0f;
        const float MarginFrets = 1.0f;
        const float PositionSmoothTime = 0.85f;
        const float DistanceSmoothTime = 1.10f;
        const float PositionDeadzoneFrets = 0.75f;
        const float DistanceDeadzone = 1.0f;

        float targetCameraDistance = 75;
        float smoothedTargetPositionFret = 4;
        float smoothedTargetDistance = 75;
        float positionFret = 4;
        float positionVelocity = 0;
        float distanceVelocity = 0;

        public FretCamera()
        {
            Position = new Vector3(0, 0, 5);
            Up = Vector3.UnitY;
            Forward = new Vector3(0, 0, -1);

            FieldOfView = (float)Math.PI / 4.0f;
        }

        static float SafeFinite(float value, float fallback)
        {
            return (float.IsNaN(value) || float.IsInfinity(value)) ? fallback : value;
        }

        static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float deltaTime)
        {
            smoothTime = Math.Max(0.0001f, smoothTime);
            float omega = 2.0f / smoothTime;
            float x = omega * deltaTime;
            float exp = 1.0f / (1.0f + x + (0.48f * x * x) + (0.235f * x * x * x));
            float change = current - target;
            float temp = (velocity + (omega * change)) * deltaTime;
            velocity = (velocity - (omega * temp)) * exp;
            return target + ((change + temp) * exp);
        }

        public void Update(float minFret, float maxFret, float targetFocusFret, float focusZ, float deltaSeconds, bool snapImmediately)
        {
            float clampedDt = Math.Clamp(SafeFinite(deltaSeconds, 0.016f), 0.0f, 0.1f);

            float desiredMin;
            float desiredMax;

            switch (Mode)
            {
                case EHighwayCameraMode.FullNeck:
                    desiredMin = 0.0f;
                    desiredMax = 24.0f;
                    break;

                case EHighwayCameraMode.FixedAnchor:
                    desiredMin = Math.Clamp(SafeFinite(FixedMinFret, 1.0f), 0.0f, 23.0f);
                    desiredMax = Math.Clamp(SafeFinite(FixedMaxFret, 12.0f), desiredMin + MinSpanFrets, 24.0f);
                    break;

                default:
                    if (minFret <= maxFret)
                    {
                        desiredMin = Math.Max(0.0f, SafeFinite(minFret, 1.0f) - MarginFrets);
                        desiredMax = Math.Min(24.0f, SafeFinite(maxFret, 5.0f) + MarginFrets);

                        float span = desiredMax - desiredMin;
                        if (span < MinSpanFrets)
                        {
                            float center = (desiredMin + desiredMax) * 0.5f;
                            desiredMin = Math.Max(0.0f, center - (MinSpanFrets * 0.5f));
                            desiredMax = Math.Min(24.0f, desiredMin + MinSpanFrets);
                            desiredMin = Math.Max(0.0f, desiredMax - MinSpanFrets);
                        }
                    }
                    else
                    {
                        float fallbackCenter = Math.Clamp(SafeFinite(targetFocusFret, 3.0f), 2.5f, 21.5f);
                        desiredMin = fallbackCenter - 2.5f;
                        desiredMax = fallbackCenter + 2.5f;
                    }
                    break;
            }

            float fretDist = Math.Max(0.0f, (desiredMax - desiredMin) - 10.0f);
            float rawTargetDistance = 65.0f + (Math.Max(fretDist, 4.0f) * 3.0f);

            float rawTargetPositionFret = (desiredMin + desiredMax) * 0.5f;
            if (Mode == EHighwayCameraMode.Dynamic)
            {
                rawTargetPositionFret = Math.Clamp(rawTargetPositionFret, Math.Max(0.0f, targetFocusFret - 3.0f), targetFocusFret + 5.0f);
            }

            rawTargetPositionFret = Math.Clamp(SafeFinite(rawTargetPositionFret, 4.0f), 2.5f, 22.0f);
            rawTargetDistance = SafeFinite(rawTargetDistance, 77.0f);

            if (snapImmediately)
            {
                smoothedTargetPositionFret = rawTargetPositionFret;
                smoothedTargetDistance = rawTargetDistance;
                positionFret = rawTargetPositionFret;
                CameraDistance = rawTargetDistance;
                positionVelocity = 0.0f;
                distanceVelocity = 0.0f;
            }
            else
            {
                // Apply deadzone in Dynamic mode so tiny note-window churn doesn't creep the camera
                if (Mode != EHighwayCameraMode.Dynamic || Math.Abs(rawTargetPositionFret - smoothedTargetPositionFret) > PositionDeadzoneFrets)
                    smoothedTargetPositionFret = rawTargetPositionFret;

                if (Mode != EHighwayCameraMode.Dynamic || Math.Abs(rawTargetDistance - smoothedTargetDistance) > DistanceDeadzone)
                    smoothedTargetDistance = rawTargetDistance;

                float posSmooth = (Mode == EHighwayCameraMode.Dynamic) ? PositionSmoothTime : 0.45f;
                float distSmooth = (Mode == EHighwayCameraMode.Dynamic) ? DistanceSmoothTime : 0.45f;

                positionFret = SafeFinite(
                    SmoothDamp(positionFret, smoothedTargetPositionFret, ref positionVelocity, posSmooth, clampedDt),
                    smoothedTargetPositionFret);
                CameraDistance = SafeFinite(
                    SmoothDamp(CameraDistance, smoothedTargetDistance, ref distanceVelocity, distSmooth, clampedDt),
                    smoothedTargetDistance);
            }

            targetCameraDistance = smoothedTargetDistance;

            float safeFov = SafeFinite(FieldOfView, (float)Math.PI / 4.0f);
            FieldOfView = Math.Clamp(safeFov, 0.35f, 1.4f);

            float fretOffset = (10.0f - positionFret) / 4.0f;
            float camX = SafeFinite(FretPlayerScene3D.GetFretPosition(Math.Clamp(positionFret + fretOffset, 0.0f, 24.0f)), 0.0f);
            float camZ = SafeFinite(SafeFinite(focusZ, 0.0f) + CameraDistance, CameraDistance);
            float lookX = SafeFinite(FretPlayerScene3D.GetFretPosition(Math.Clamp(positionFret, 0.0f, 24.0f)), camX);
            float lookZ = SafeFinite(camZ - (FocusDist * 0.3f), camZ - 180.0f);

            Position = new Vector3(camX, 50.0f, camZ);
            SetLookAt(new Vector3(lookX, 0.0f, lookZ));
        }
    }

    public class FretPlayerScene3D : ChartScene3D
    {
        static UIColor[] stringColors = new UIColor[] { new UIColor(.1f, .8f, 0), UIColor.Red, UIColor.Yellow, new UIColor(0, .6f, 1.0f, 1.0f), UIColor.Orange, new UIColor(.1f, .8f, 0), new UIColor(.8f, 0, .8f) };
        static string[] stringColorNames = { "Green", "Red", "Yellow", "Cyan", "Orange", "Green", "Purple" };

        public bool DisplayNotes { get; set; } = true;
        public float DetectSemitoneOffset { get; set; } = 0;
        public NoteDetector NoteDetector { get; private set; }
        public static NoteDetector ActiveNoteDetector { get; private set; }
        public int CapoFret { get; set; } = 0;
        public VisualEffectStack EffectStack { get; } = new VisualEffectStack();
        public FretCamera HighwayCamera => fretCamera;
        public int NumStrings => numStrings;
        public float StartTime => startTime;
        public int CurrentStreak => currentStreak;

        static readonly int[] FretInlayPositions = { 3, 5, 7, 9, 12, 15, 17, 19, 21, 24 };
        const float CameraLookaheadSeconds = 2.5f;

        float targetFocusFret = 2;
        int numFrets = 24;
        float minFret = 0;
        float maxFret = 4;
        int prevActiveHandFret = -1;
        float lastAnchorShiftTime = -10f;
        float prevSongTime = float.NaN;
        long lastFrameTimestamp = 0;
        float frameDeltaSeconds = 0.016f;
        int currentStreak = 0;
        bool hasLoggedDrawError = false;
        SongNote? firstNote;
        int numStrings;
        bool isDetected = false;
        int stringColorOffset = 0;
        int[] openStringMidi;

        FretCamera fretCamera;

        Dictionary<float, bool> nonRepeatChords = new Dictionary<float, bool>();
        Dictionary<float, bool> nonRepeatNotes = new Dictionary<float, bool>();

        string[] numberStrings;
        UIImage[] stringNoteImages;
        UIImage[] stringNoteTrailImages;

        double[] stringOffsetSemitones;

        Thread noteDetectThread;

        sbyte[] notesDetected;

        Dictionary<float, float> noteHitTimingError = new Dictionary<float, float>();

        // Timing tolerance (seconds) for early/late classification
        const float TimingOnTime = 0.05f;
        const float effectOpacity = 0.35f;
        SongNote? currentChordNote;
        SongNote? currentFingerNote;
        bool currentChordDetected;
        SongNote?[] currentStringNotes;
        bool[] currentStringDetected;
        int[] currentStringFingers;
        int startNotePosition = 0;

        void NotifyNoteHitEffects(SongNote note, float accuracy01)
        {
            bool isAccent = note.Techniques.HasFlag(ESongNoteTechnique.Accent);
            if (note.Techniques.HasFlag(ESongNoteTechnique.Chord) && note.ChordID >= 0 && note.ChordID < player.SongInstrumentNotes.Chords.Count)
            {
                SongChord chord = player.SongInstrumentNotes.Chords[note.ChordID];
                for (int str = 0; str < chord.Frets.Count && str < numStrings; str++)
                {
                    if (chord.Frets[str] != -1)
                    {
                        EffectStack.NotifyNoteHit(new NoteHitEvent(str, chord.Frets[str], note.HandFret, isChord: true, isAccent, accuracy01));
                    }
                }
                return;
            }

            if (note.String >= 0 && note.String < numStrings)
            {
                EffectStack.NotifyNoteHit(new NoteHitEvent(note.String, note.Fret, note.HandFret, isChord: false, isAccent, accuracy01));
            }
        }

        public FretPlayerScene3D(SongPlayer player)
            : base(player)
        {
            Camera = fretCamera = new FretCamera();

            numberStrings = new string[numFrets + 1];
            for (int i = 0; i < numberStrings.Length; i++)
            {
                numberStrings[i] = i.ToString();
            }

            highwayStartX = GetFretPosition(0);
            highwayEndX = GetFretPosition(numFrets);

            bool isBass = player?.SongInstrumentPart?.InstrumentType == ESongInstrumentType.BassGuitar;
            var tuningOffsets = player?.SongInstrumentPart?.Tuning?.StringSemitoneOffsets;
            int defaultStrings = isBass ? 4 : 6;
            numStrings = (tuningOffsets != null && tuningOffsets.Count > 0)
                ? Math.Clamp(tuningOffsets.Count, 1, 6)
                : defaultStrings;

            openStringMidi = isBass
                ? (numStrings >= 6 ? Bass6StringNotes : (numStrings == 5 ? Bass5StringNotes : Bass4StringNotes))
                : GuitarStringNotes;

            currentStringNotes = new SongNote?[numStrings];
            currentStringFingers = new int[numStrings];
            currentStringDetected = new bool[numStrings];
            freqs = new double[Math.Max(numStrings, 6)];

            stringOffsetSemitones = new double[numStrings];

            double baseOffset = (player?.Song?.A440CentsOffset ?? 0) / 100.0;

            if (player.SongTuningMode != ESongTuningMode.None)
            {
                baseOffset += -player.TuningOffsetSemitones;
            }

            for (int str = 0; str < numStrings; str++)
            {
                int strOffset = (tuningOffsets != null && str < tuningOffsets.Count) ? tuningOffsets[str] : 0;
                stringOffsetSemitones[str] = baseOffset + strOffset;
            }

            stringColorOffset = 1;

            if (isBass && (numStrings == 4) &&
                ((player.SongTuningMode <= ESongTuningMode.A440) || (player.SongTuningMode == ESongTuningMode.BStandard)) &&
                (tuningOffsets != null && tuningOffsets.Count > 1 && tuningOffsets[1] < -4))
            {
                stringColorOffset = 0;  // Offset to use Green as low string for tunings B and below
            }

            stringNoteImages = new UIImage[numStrings];
            stringNoteTrailImages = new UIImage[numStrings];

            for (int strng = 0; strng < numStrings; strng++)
            {
                stringNoteImages[strng] = Layout.Current.GetImage("Guitar" + GetStringColorName(strng));
                stringNoteTrailImages[strng] = Layout.Current.GetImage("NoteTrail" + GetStringColorName(strng));
            }

            SongPlayerSettings settings = ChartPlayerGame.Instance?.Plugin?.ChartPlayerSaveState?.SongPlayerSettings;
            if (settings != null)
            {
                fretCamera.Mode = settings.HighwayCameraMode;
                EffectStack.ApplyConfigs(settings.VisualEffects ?? VisualEffectStack.CreateDefaultConfigs());
            }
            else
            {
                EffectStack.ApplyConfigs(VisualEffectStack.CreateDefaultConfigs());
            }

            NoteDetector = new NoteDetector((int)ChartPlayerGame.Instance.Plugin.Host.SampleRate);
            ActiveNoteDetector = NoteDetector;
            NoteDetector.MaxFrequency = isBass ? 392 : 2637;

            noteDetectThread = new Thread(new ThreadStart(NoteDetector.Run));
            noteDetectThread.Name = "NoteDetect";
            noteDetectThread.Start();

            notesDetected = new sbyte[player.SongInstrumentNotes.Notes.Count];

            // Sort notes by time and then by string
            player.SongInstrumentNotes.Notes = player.SongInstrumentNotes.Notes.OrderBy(n => n.TimeOffset).ThenByDescending(n => GetStringOffset(n.String)).ToList();

            // Do a pre-pass on the notes to find spot where we want to add note numbers on the fretboard or re-show the full chord
            SongNote? lastNote = null;
            SongNote?[] lastStringNote = new SongNote?[25];
            float lastTime = currentTime;

            UIColor handPositionColor = UIColor.White;
            handPositionColor.A = 32;

            foreach (SongNote note in player.SongInstrumentNotes.Notes)
            {
                // Avoid not showing chords that are continued
                if (note.Techniques.HasFlag(ESongNoteTechnique.Continued))
                {
                    SongNote? last = (note.String == -1) ? null : lastStringNote[note.String];

                    if (last.HasValue)
                    {
                        if (last.Value.String == note.String)
                        {
                            nonRepeatChords[last.Value.TimeOffset] = true;
                        }
                    }
                }

                if (!lastNote.HasValue)
                {
                    nonRepeatChords[note.TimeOffset] = true;
                    nonRepeatNotes[note.TimeOffset] = true;
                }
                else
                {
                    if (note.HandFret != lastNote.Value.HandFret)
                    {
                        nonRepeatChords[note.TimeOffset] = true;
                        nonRepeatNotes[note.TimeOffset] = true;
                    }
                    else
                    {
                        if (note.Techniques.HasFlag(ESongNoteTechnique.Chord))
                        {
                            // should differentiate base on *some* techniques

                            //if (note.Techniques.HasFlag(ESongNoteTechnique.ChordNote) || (lastNote.Value.ChordID != note.ChordID) || (lastNote.Value.Techniques != note.Techniques) || ((note.TimeOffset - lastNote.Value.TimeOffset) > 1))
                            if ((note.TimeLength > 0) || note.Techniques.HasFlag(ESongNoteTechnique.ChordNote) || (lastNote.Value.ChordID != note.ChordID) || ((note.TimeOffset - lastNote.Value.TimeOffset) > 1))
                            {
                                nonRepeatChords[note.TimeOffset] = true;
                            }
                        }
                        else
                        {
                            if ((note.Fret > 0) && ((lastNote.Value.Fret != note.Fret) || ((note.TimeOffset - lastNote.Value.TimeOffset) > 1)))
                            {
                                nonRepeatNotes[note.TimeOffset] = true;
                            }
                        }

                        if ((note.FingerID != -1) && (lastNote.Value.FingerID != note.FingerID))
                        {
                            nonRepeatChords[note.TimeOffset] = true;
                        }
                    }
                }

                if (note.ChordID != -1)
                {
                    for (int str = 0; str < numStrings; str++)
                    {
                        lastStringNote[str] = note;
                    }
                }
                else if (note.String >= 0 && note.String < lastStringNote.Length)
                {
                    lastStringNote[note.String] = note;
                }

                lastNote = note;
            }
        }

        public override void Stop()
        {
            if (ActiveNoteDetector == NoteDetector)
                ActiveNoteDetector = null;
            NoteDetector.Stop();
            noteDetectThread.Join();
        }

        public override void ResetScore(float scoreStartSecs)
        {
            Array.Clear(notesDetected);
            currentStreak = 0;
            noteHitTimingError.Clear();
            EffectStack.Reset();

            base.ResetScore(scoreStartSecs);
        }

        public override void Draw()
        {
            long nowTimestamp = Stopwatch.GetTimestamp();
            if (lastFrameTimestamp == 0)
            {
                frameDeltaSeconds = 0.016f;
            }
            else
            {
                double elapsed = (double)(nowTimestamp - lastFrameTimestamp) / Stopwatch.Frequency;
                frameDeltaSeconds = Math.Clamp((float)elapsed, 0.0f, 0.1f);
            }
            lastFrameTimestamp = nowTimestamp;

            base.Draw();
        }

        public override void UpdateCamera()
        {
            if (ChartPlayerGame.Instance.Plugin.SongPlayer == null || player == null)
                return;

            bool snapImmediately = float.IsNaN(prevSongTime) || (Math.Abs(currentTime - prevSongTime) > 0.5f);
            if (snapImmediately)
            {
                EffectStack.Reset();
            }

            float camMinFret = minFret;
            float camMaxFret = maxFret;
            List<SongNote> allNotes = player.SongInstrumentNotes?.Notes;
            if (allNotes != null && allNotes.Count > 0)
            {
                float lookMin = float.MaxValue;
                float lookMax = float.MinValue;
                float allMin = float.MaxValue;
                float allMax = float.MinValue;
                int scanStart = GetStartNote<SongNote>(currentTime, 0.25f, startNotePosition, allNotes);
                float windowEnd = currentTime + CameraLookaheadSeconds;

                for (int i = scanStart; i < allNotes.Count; i++)
                {
                    SongNote note = allNotes[i];
                    if (note.TimeOffset > windowEnd)
                        break;

                    if (note.EndTime < currentTime - 0.25f)
                        continue;

                    if (note.Fret > 0)
                    {
                        lookMin = Math.Min(lookMin, note.Fret);
                        lookMax = Math.Max(lookMax, note.Fret);
                    }
                    else
                    {
                        allMin = Math.Min(allMin, note.HandFret);
                        allMax = Math.Max(allMax, note.HandFret + 3);
                    }
                }

                if (lookMin <= lookMax)
                {
                    camMinFret = lookMin;
                    camMaxFret = lookMax;
                }
                else if (allMin <= allMax)
                {
                    camMinFret = allMin;
                    camMaxFret = allMax;
                }
            }

            fretCamera.Update(camMinFret, camMaxFret, targetFocusFret, -(float)(currentTime * timeScale), frameDeltaSeconds, snapImmediately);
            prevSongTime = currentTime;
        }

        public override void DrawBeat(float timeOffset, bool isMeasure)
        {
            float pulse = EffectStack.GetBeatPulseMultiplier();
            UIColor lineColor = UIColor.White;
            byte baseAlpha = ShowGrid ? (isMeasure ? (byte)128 : (byte)64) : (isMeasure ? (byte)16 : (byte)8);
            lineColor.A = (byte)Math.Clamp(baseAlpha * pulse, 0.0f, 255.0f);

            DrawFretHorizontalLine(0, numFrets, timeOffset, 0, lineColor, isMeasure ? .12f : .08f);
        }

        void DrawFretInlays()
        {
            UIImage px = Layout.Current.GetImage("GuitarDetected");
            if (px == null)
                return;

            UIColor inlayColor = new UIColor(0.85f, 0.9f, 1.0f, 1.0f);
            inlayColor.A = ShowGrid ? (byte)36 : (byte)18;

            for (int i = 0; i < FretInlayPositions.Length; i++)
            {
                int fret = FretInlayPositions[i];
                if (fret > numFrets)
                    break;

                float centerFret = fret - 0.5f;
                if (fret == 12 || fret == 24)
                {
                    float offsetZ = 0.09f * (NoteDisplaySeconds / 3.0f);
                    DrawFlatImage(px, centerFret, startTime + (offsetZ * 0.6f), startTime + (offsetZ * 2.2f), 0.01f, inlayColor, 0.018f);
                    DrawFlatImage(px, centerFret, endTime - (offsetZ * 2.2f), endTime - (offsetZ * 0.6f), 0.01f, inlayColor, 0.018f);
                    DrawFlatImage(px, centerFret - 0.14f, startTime, endTime, 0.005f, inlayColor, 0.009f);
                    DrawFlatImage(px, centerFret + 0.14f, startTime, endTime, 0.005f, inlayColor, 0.009f);
                }
                else
                {
                    DrawFlatImage(px, centerFret, startTime, endTime, 0.005f, inlayColor, 0.011f);
                }
            }
        }

        float ComputeBeatPhase()
        {
            var beats = player?.SongStructure?.Beats;
            if (beats == null || beats.Count < 2)
                return 1.0f;

            int idx = GetStartNote<SongBeat>(currentTime, 0.0f, 0, beats);
            if (idx > 0 && beats[idx].TimeOffset > currentTime)
                idx--;

            if (idx >= 0 && idx + 1 < beats.Count)
            {
                float start = beats[idx].TimeOffset;
                float duration = Math.Max(beats[idx + 1].TimeOffset - start, 0.05f);
                return Math.Clamp((currentTime - start) / duration, 0.0f, 1.0f);
            }

            return 1.0f;
        }

        public override void DrawQuads()
        {
            base.DrawQuads();

            float fogDistance = fretCamera.CameraDistance + NoteDisplayDistance;
            FogEnabled = true;
            FogStart = fogDistance * 0.72f;
            FogEnd = fogDistance;

            try
            {
                if (player != null)
                {
                    firstNote = null;

                    timeScale = 600 / NoteDisplaySeconds;

                    for (int fret = 0; fret < numFrets; fret++)
                    {
                        DrawFretTimeLine(fret, 0, startTime, endTime, whiteHalfAlpha);
                    }

                    DrawFretInlays();

                    minFret = numFrets;
                    maxFret = 0;

                    float beatPhase = ComputeBeatPhase();
                    bool isPaused = player.Paused;
                    EffectStack.Update(new VisualEffectFrameContext(
                        currentTime,
                        isPaused ? 0.0f : frameDeltaSeconds,
                        beatPhase,
                        currentStreak,
                        0.0f,
                        isPaused));

                    DrawBeats();

                    float secsBehind = 1f;

                    float startWithBuffer = startTime - secsBehind;

                    int lastHandFret = -1;
                    float lastTime = currentTime;

                    UIColor handPositionColor = new UIColor(0.18f, 0.58f, 1.0f, 1.0f);
                    handPositionColor.A = 48;

                    UIColor handPositionBorderColor = new UIColor(0.45f, 0.82f, 1.0f, 1.0f);
                    handPositionBorderColor.A = (byte)(220 * effectOpacity);

                    List<SongNote> allNotes = player.SongInstrumentNotes.Notes;

                    startNotePosition = GetStartNote<SongNote>(currentTime, secsBehind, startNotePosition, allNotes);

                    int pos = 0;

                    int currentHandFret = -1;

                    for (int i = startNotePosition; i < allNotes.Count; i++)
                    {
                        if (allNotes[i].TimeOffset >= currentTime)
                        {
                            currentHandFret = allNotes[i].HandFret;
                            break;
                        }
                    }

                    if (currentHandFret != -1 && prevActiveHandFret != -1 && currentHandFret != prevActiveHandFret)
                    {
                        lastAnchorShiftTime = currentTime;
                    }

                    if (currentHandFret != -1)
                    {
                        prevActiveHandFret = currentHandFret;
                    }

                    float shiftAge = currentTime - lastAnchorShiftTime;
                    float shiftPulse = (shiftAge >= 0 && shiftAge < 0.45f)
                        ? (1.0f - (shiftAge / 0.45f))
                        : 0f;

                    float ambientWave = 0.5f + (0.5f * (float)Math.Sin(currentTime * 4.5f));
                    float railPulse = Math.Min(1.0f, (ambientWave * 0.35f) + (shiftPulse * shiftPulse));

                    // Draw hand position areas on timeline
                    for (pos = startNotePosition; pos < allNotes.Count; pos++)
                    {
                        SongNote note = allNotes[pos];

                        if (note.TimeOffset > endTime)
                            break;

                        if ((note.TimeOffset > currentTime) && ((lastHandFret != -1) && (lastHandFret != note.HandFret)))
                        {
                            if (DisplayNotes)
                            {
                                DrawAnchorZone(lastHandFret, lastTime, note.TimeOffset, handPositionColor, handPositionBorderColor);
                                DrawAnchorShiftConnector(lastHandFret, note.HandFret, note.TimeOffset, handPositionBorderColor);
                                //DrawFlatImage(Layout.Current.GetImage("SingleWhitePixel"), lastHandFret - 1, lastHandFret + 3, lastTime, note.TimeOffset, 0, handPositionColor);
                            }
                            lastTime = note.TimeOffset;
                        }

                        lastHandFret = note.HandFret;
                    }

                    if (lastHandFret != -1)
                    {
                        if (DisplayNotes)
                        {
                            DrawAnchorZone(lastHandFret, lastTime, endTime, handPositionColor, handPositionBorderColor);
                            //DrawFlatImage(Layout.Current.GetImage("SingleWhitePixel"), lastHandFret - 1, lastHandFret + 3, lastTime, endTime, 0, handPositionColor);
                        }
                    }

                    int[] currentStringNotePos = new int[numStrings];
                    int currentChordNotePos = -1;
                
                    // Clear our string info
                    for (int str = 0; str < numStrings; str++)
                    {
                        currentStringNotes[str] = null;
                        currentStringNotePos[str] = -1;
                        currentStringFingers[str] = -1;
                        currentStringDetected[str] = false;
                    }

                    int lastNote = pos;

                    if (lastNote == allNotes.Count)
                        lastNote--;

                    currentChordNote = null;
                    currentFingerNote = null;
                    currentChordDetected = false;

                    for (pos = lastNote; pos >= startNotePosition; pos--)
                    {
                        SongNote note = allNotes[pos];

                        if (note.TimeOffset > currentTime)
                            continue;

                        if (note.Techniques.HasFlag(ESongNoteTechnique.Chord))
                        {
                            if ((note.TimeOffset <= currentTime) && !currentChordNote.HasValue)
                            {
                                currentChordNote = note;
                                currentChordNotePos = pos;
                            }
                        }
                        else
                        {
                            if (!currentStringNotes[note.String].HasValue)
                            {
                                if ((note.TimeOffset + Math.Max(note.TimeLength, 0.2f) > currentTime))
                                {
                                    currentStringNotes[note.String] = note;
                                    currentStringNotePos[note.String] = pos;
                                }
                            }
                        }

                        if (note.TimeOffset <= currentTime)
                        {
                            if (note.FingerID != -1)
                            {
                                if (!currentFingerNote.HasValue)
                                    currentFingerNote = note;
                            }
                        }
                    }

                    if (currentChordNote.HasValue)
                    {
                        currentChordDetected = NoteDetect(currentChordNote.Value);
                    }

                    for (int str = 0; str < numStrings; str++)
                    {
                        if (currentStringNotes[str].HasValue)
                        {
                            currentStringDetected[str] = NoteDetect(currentStringNotes[str].Value);
                        }
                    }

                    // Draw the notes
                    if (startNotePosition < allNotes.Count)
                    {
                        for (pos = lastNote; pos >= startNotePosition; pos--)
                        {
                            SongNote note = allNotes[pos];

                            if (note.TimeOffset > endTime)
                                continue;

                            isDetected = false;

                            if (note.TimeOffset <= currentTime)
                            {
                                    bool liveDetected = note.Techniques.HasFlag(ESongNoteTechnique.Chord)
                                        ? currentChordDetected
                                        : (currentStringDetected[note.String] && (currentStringNotes[note.String].Value.EndTime == note.EndTime));

                                    isDetected = liveDetected || (notesDetected[pos] == 1);
                            }

                            if (DisplayNotes)
                            {
                                DrawNote(note);
                            }

                            // Check to see if we should mark as detected
                            if (isDetected && (notesDetected[pos] != 1))
                            {
                                float timingError = currentTime - note.TimeOffset;
                                noteHitTimingError[note.TimeOffset] = timingError;
                                if (notesDetected[pos] == 0)
                                    NumNotesTotal++;

                                NumNotesDetected++;
                                currentStreak++;

                                notesDetected[pos] = 1;

                                float accuracy01 = Math.Clamp(1.0f - (Math.Abs(timingError) / 0.15f), 0.2f, 1.0f);
                                NotifyNoteHitEffects(note, accuracy01);
                            }
                        }

                        // Check for missed notes
                        for (; pos >= 0; pos--)
                        {
                            if (notesDetected[pos] != 0)
                                break;

                            if (allNotes[pos].TimeOffset < scoreStartSecs)
                                break;

                            SongNote missedNote = allNotes[pos];

                            notesDetected[pos] = -1;

                            NumNotesTotal++;
                            currentStreak = 0;

                            EffectStack.NotifyNoteMiss(new NoteMissEvent(missedNote.String, missedNote.Fret, missedNote.HandFret));
                        }
                    }

                    // Draw the front section
                    for (int str = 0; str < numStrings; str++)
                    {
                        UIColor color = GetStringColor(str);
                        color.A = 192;

                        DrawFretHorizontalLine(0, numFrets, startTime, GetStringHeight(GetStringOffset(str)), color, .04f);
                    }

                    if (DisplayNotes && firstNote.HasValue)
                    {
                        int activeHandFret = firstNote.Value.HandFret;
                        float bottomY = GetStringHeight(0);
                        float topY = GetStringHeight(numStrings - 1);

                        DrawFretVerticalLine(activeHandFret - 1, startTime, bottomY, topY, handPositionBorderColor, 0.06f);
                        DrawFretVerticalLine(activeHandFret + 3, startTime, bottomY, topY, handPositionBorderColor, 0.06f);
                    }

                    for (int fret = 1; fret < numFrets; fret++)
                    {
                        DrawFretVerticalLine(fret - 1, startTime, GetStringHeight(0), GetStringHeight(numStrings - 1), whiteHalfAlpha, 0.03f);

                        UIColor color = UIColor.White;

                        if (firstNote.HasValue && (fret >= firstNote.Value.HandFret) && (fret < (firstNote.Value.HandFret + 4)))
                        {
                            color = new UIColor(0.75f, 0.9f, 1.0f, 1.0f);
                            color.A = 230;
                        }
                        else
                        {
                            color.A = 45;
                        }

                        DrawVerticalText(numberStrings[fret], fret - 0.5f, 0, currentTime, color, 0.075f);
                    }

                    if (CapoFret != 0)
                    {
                        DrawFretVerticalLine(CapoFret - 0.1f, startTime, GetStringHeight(-0.2f), GetStringHeight(numStrings - 1 + 0.2f), whiteHalfAlpha, 0.08f);
                    }

                    if (DisplayNotes)
                    {
                        // Draw current notes
                        if (currentChordNote.HasValue)
                        {
                            isDetected = currentChordDetected || (currentChordNotePos != -1 && notesDetected[currentChordNotePos] == 1);

                            DrawChordOutline(currentChordNote.Value);

                            if (!currentChordNote.Value.Techniques.HasFlag(ESongNoteTechnique.ChordNote))
                                DrawChordNotes(currentChordNote.Value, player.SongInstrumentNotes.Chords[currentChordNote.Value.ChordID], drawCurrent: true, isGhost: false);
                        }

                        for (int str = 0; str < numStrings; str++)
                        {
                            if (currentStringNotes[str].HasValue)
                            {
                                SongNote stringNote = currentStringNotes[str].Value;

                                isDetected = currentStringDetected[str] || (currentStringNotePos[str] != -1 && notesDetected[currentStringNotePos[str]] == 1);

                                DrawSingleNote(stringNote, drawCurrent: true, isGhost: false);
                            }
                        }

                        // Draw fingering
                        int fingerID = -1;
                        SongNote fingerNote = new SongNote();

                        if (currentChordNote.HasValue)
                        {
                            fingerID = currentChordNote.Value.ChordID;
                            fingerNote = currentChordNote.Value;
                        }
                        else if (currentFingerNote.HasValue)
                        {
                            fingerID = currentFingerNote.Value.FingerID;
                            fingerNote = currentFingerNote.Value;
                        }

                        if (fingerID != -1)
                        {
                            SongChord fingerChord = player.SongInstrumentNotes.Chords[fingerID];

                            for (int str = 0; str < fingerChord.Fingers.Count; str++)
                            {
                                if ((fingerChord.Fingers[str] != -1) && (fingerChord.Frets[str] != -1))
                                {
                                    SongNote stringNote = (currentStringNotes[str].HasValue && (currentStringNotes[str].Value.Fret == fingerChord.Frets[str]) && (currentStringNotes[str].Value.TimeOffset >= fingerNote.TimeOffset)) ? currentStringNotes[str].Value :
                                        new SongNote()
                                        {
                                            ChordID = fingerNote.ChordID,
                                            TimeOffset = fingerNote.TimeOffset,
                                            TimeLength = fingerNote.TimeLength,
                                            Fret = fingerChord.Frets[str],
                                            String = str,
                                            Techniques = fingerNote.Techniques,
                                            HandFret = fingerNote.HandFret
                                        };

                                    float drawFret = stringNote.Fret;

                                    if (stringNote.SlideFret != -1)
                                    {
                                        drawFret = GetSlideFret(stringNote, currentTime);
                                    }

                                    DrawVerticalImage(Layout.Current.GetImage("FingerOutline"), drawFret - 0.5f, currentTime, GetNoteHeadHeight(stringNote), UIColor.White, 0.05f);
                                    DrawVerticalText(fingerChord.Fingers[str].ToString(), drawFret - 0.5f, GetNoteHeadHeight(stringNote), currentTime, UIColor.White, 0.05f);
                                }
                            }

                            DrawChordOutline(fingerNote);
                        }

                        if (firstNote.HasValue)
                        {
                            targetFocusFret = (float)firstNote.Value.HandFret + 1;
                        }

                        // Render modular optional visual effects
                        EffectStack.Render(this);
                    }
                }
            }
            catch (Exception ex)
            {
                if (!hasLoggedDrawError)
                {
                    hasLoggedDrawError = true;
                    AudioPlugSharp.Logger.Log("FretPlayerScene3D draw error: " + ex);
                }
            }
        }

        internal UIColor GetEffectStringColor(int str)
        {
            return GetStringColor(Math.Clamp(str, 0, Math.Max(0, numStrings - 1)));
        }

        internal int GetEffectStringOffset(int str)
        {
            return GetStringOffset(Math.Clamp(str, 0, Math.Max(0, numStrings - 1)));
        }

        internal float GetEffectStringHeight(float str)
        {
            return GetStringHeight(str);
        }

        internal void DrawEffectVerticalImage(UIImage image, float fretCenter, float timeCenter, float heightOffset, in UIColor color, float imageScale)
        {
            DrawVerticalImage(image, fretCenter, timeCenter, heightOffset, color, imageScale);
        }

        internal void RenderActiveSustainHalos(float intensity)
        {
            if (currentStringNotes == null || intensity <= 0.001f)
                return;

            UIImage px = Layout.Current.GetImage("GuitarDetected");
            if (px == null)
                return;

            for (int str = 0; str < numStrings; str++)
            {
                if (!currentStringNotes[str].HasValue || !currentStringDetected[str])
                    continue;

                SongNote note = currentStringNotes[str].Value;
                if (note.TimeLength <= 0.05f || note.EndTime <= currentTime)
                    continue;

                float drawFret = (note.Fret == 0) ? (note.HandFret + 1.5f) : (note.Fret - 0.5f);
                if (note.SlideFret != -1 && note.TimeOffset < currentTime)
                {
                    drawFret = GetSlideFret(note, currentTime) - 0.5f;
                }

                UIColor haloColor = GetStringColor(str);
                haloColor.A = (byte)Math.Clamp(intensity * 95.0f, 0.0f, 255.0f);
                DrawFlatImage(px, drawFret, currentTime, note.EndTime, GetStringHeight(GetStringOffset(str)), haloColor, 0.055f);
            }
        }

        internal void RenderStreakAuraRails(float warmth, float intensity)
        {
            if (!firstNote.HasValue)
                return;

            int handFret = firstNote.Value.HandFret;
            UIColor baseTint = new UIColor(0.35f, 0.8f, 1.0f, 1.0f);
            UIColor hotTint = new UIColor(1.0f, 0.72f, 0.2f, 1.0f);
            UIColor railTint = UIColor.Lerp(baseTint, hotTint, warmth);
            railTint.A = (byte)Math.Clamp(warmth * intensity * 120.0f, 0.0f, 255.0f);

            float bottomY = GetStringHeight(0);
            float topY = GetStringHeight(numStrings - 1);
            DrawFretVerticalLine(handFret - 1, startTime, bottomY, topY, railTint, 0.09f);
            DrawFretVerticalLine(handFret + 3, startTime, bottomY, topY, railTint, 0.09f);
        }

        void DrawStylishFretNumber(int fret, int stringIndex, float timeOffset, float scale = 0.095f, byte alpha = 235)
        {
            if (fret <= 0 || fret >= numberStrings.Length)
                return;

            UIColor labelColor = (stringIndex >= 0 && stringIndex < numStrings)
                ? GetStringColor(stringIndex)
                : UIColor.White;

            labelColor.A = alpha;

            DrawVerticalText(numberStrings[fret], fret - 0.5f, 0, timeOffset, labelColor, scale);
        }

        void DrawAnchorZone(int handFret, float fromTime, float toTime, UIColor fillColor, UIColor borderColor, float pulse = 0f)
        {
            UIImage px = Layout.Current.GetImage("SingleWhitePixel");

            float leftEdge = handFret - 1;
            float rightEdge = handFret + 3;
            float borderHalfWidth = 0.045f;

            // Translucent blue anchor fill
            DrawFlatImage(px, leftEdge, rightEdge, fromTime, toTime, 0, fillColor);

            // Outer pulse glow halo flanking each rail
            if (pulse > 0.01f)
            {
                float glowHalfWidth = borderHalfWidth + 0.05f + (pulse * 0.14f);
                UIColor glowColor = new UIColor(0.35f, 0.85f, 1.0f, 1.0f);
                glowColor.A = (byte)(pulse * 115 * effectOpacity);

                DrawFlatImage(px, leftEdge - glowHalfWidth, leftEdge + glowHalfWidth, fromTime, toTime, 0, glowColor);
                DrawFlatImage(px, rightEdge - glowHalfWidth, rightEdge + glowHalfWidth, fromTime, toTime, 0, glowColor);
            }

            // Crisp left and right edge rails on top
            DrawFlatImage(px, leftEdge - borderHalfWidth, leftEdge + borderHalfWidth, fromTime, toTime, 0, borderColor);
            DrawFlatImage(px, rightEdge - borderHalfWidth, rightEdge + borderHalfWidth, fromTime, toTime, 0, borderColor);
        }

        void DrawAnchorShiftConnector(int fromHandFret, int toHandFret, float shiftTime, UIColor borderColor)
        {
            if (fromHandFret == toHandFret)
                return;

            UIImage px = Layout.Current.GetImage("SingleWhitePixel");

            float oldLeft = fromHandFret - 1;
            float oldRight = fromHandFret + 3;
            float newLeft = toHandFret - 1;
            float newRight = toHandFret + 3;

            float minX = Math.Min(oldLeft, newLeft);
            float maxX = Math.Max(oldRight, newRight);
            float borderHalfWidth = 0.045f;

            // Convert fret-unit rail thickness into time units using the active timeScale
            float halfTimeThickness = borderHalfWidth / Math.Max(timeScale, 0.001f);

            DrawFlatImage(
                px,
                minX - borderHalfWidth,
                maxX + borderHalfWidth,
                shiftTime - halfTimeThickness,
                shiftTime + halfTimeThickness,
                0,
                borderColor
            );
        }

        void DrawNote(SongNote note)
        {
            if (note.Techniques.HasFlag(ESongNoteTechnique.Chord))
            {
                //if ((note.TimeOffset <= currentTime) && !currentChordNote.HasValue)
                //    currentChordNote = note;

                if (!note.Techniques.HasFlag(ESongNoteTechnique.ChordNote))
                {
                    DrawChordNotes(note, player.SongInstrumentNotes.Chords[note.ChordID]);
                }

                if (note.TimeOffset > currentTime)
                {
                    DrawChordOutline(note);
                }
            }
            else
            {
                if ((note.TimeOffset > currentTime) && (note.Fret > 0) && nonRepeatNotes.ContainsKey(note.TimeOffset))
                {
                    if (ShowNotes)
                    {
                        DrawStylishFretNumber(note.Fret, note.String, note.TimeOffset, 0.095f, 235);
                        if (ShowGrid)
                            DrawVerticalText(numberStrings[note.Fret], note.Fret - 0.5f, 0, note.TimeOffset, UIColor.White, 0.12f);
                    }
                }
                DrawSingleNote(note);
            }

            if (note.FingerID != -1)
            {
                if (note.TimeOffset <= currentTime)
                {
                    //if (!currentFingerNote.HasValue)
                    //    currentFingerNote = note;
                }
                else
                {
                    if (nonRepeatChords.ContainsKey(note.TimeOffset))
                    {
                        SongChord fingerChord = player.SongInstrumentNotes.Chords[note.FingerID];

                        DrawChordNotes(note, fingerChord, drawCurrent: false, isGhost: true);

                        DrawChordOutline(note);
                    }
                }
            }
        }

        void DrawChordNotes(SongNote note, SongChord chord)
        {
            DrawChordNotes(note, chord, drawCurrent: false, isGhost: false);
        }

        void DrawChordNotes(SongNote note, SongChord chord, bool drawCurrent, bool isGhost)
        {
            for (int str = 0; str < chord.Fingers.Count; str++)
            {
                if ((chord.Fingers[str] != -1) || (chord.Frets[str] != -1) && (chord.Frets[str] < numFrets))
                {
                    SongNote chordNote = new SongNote()
                    {
                        ChordID = note.ChordID,
                        TimeOffset = note.TimeOffset,
                        TimeLength = note.TimeLength,
                        Fret = chord.Frets[str],
                        String = str,
                        Techniques = note.Techniques,
                        HandFret = note.HandFret
                    };

                    if (nonRepeatChords.ContainsKey(note.TimeOffset) || (note.TimeOffset <= currentTime))
                    {
                        if ((note.TimeOffset > currentTime) && (chord.Frets[str] > 0))
                        {
                            if (ShowNotes)
                            {
                                DrawStylishFretNumber(chord.Frets[str], str, note.TimeOffset, 0.085f, 210);
                                if (ShowGrid)
                                    DrawVerticalText(numberStrings[chord.Frets[str]], chord.Frets[str] - 0.5f, 0, note.TimeOffset, UIColor.White, 0.12f);
                            }
                        }

                        DrawSingleNote(chordNote, drawCurrent, isGhost);
                    }
                }
            }
        }

        void DrawChordOutline(SongNote note)
        {
            int chordID = note.ChordID;

            if (chordID == -1)
                chordID = note.FingerID;

            SongChord chord = player.SongInstrumentNotes.Chords[chordID];

            float timeOffset = Math.Max(note.TimeOffset, currentTime);

            UIColor color = UIColor.White;
            color.A = 64;

            if (note.Techniques.HasFlag(ESongNoteTechnique.Accent))
            {
                color.A = 255;
            }

            if (nonRepeatChords.ContainsKey(note.TimeOffset) || (timeOffset == currentTime))
            {
                int minStrOffset = numStrings;
                int maxStrOffset = -1;
                for (int str = 0; str < chord.Frets.Count && str < numStrings; str++)
                {
                    if (chord.Frets[str] >= 0)
                    {
                        int offset = GetStringOffset(str);
                        minStrOffset = Math.Min(minStrOffset, offset);
                        maxStrOffset = Math.Max(maxStrOffset, offset);
                    }
                }

                if (minStrOffset <= maxStrOffset)
                {
                    UIImage panePx = Layout.Current.GetImage("SingleWhitePixel");
                    if (panePx != null)
                    {
                        UIColor paneColor = new UIColor(0.25f, 0.55f, 0.95f, 1.0f);
                        paneColor.A = isDetected ? (byte)42 : (byte)22;
                        DrawVerticalImage(panePx, note.HandFret - 1, note.HandFret + 3, timeOffset,
                            GetStringHeight(minStrOffset) - 1.5f, GetStringHeight(maxStrOffset) + 1.5f, paneColor);
                    }
                }

                DrawVerticalNinePatch(Layout.Current.GetImage("ChordOutline"), note.HandFret - 1, note.HandFret + 3, timeOffset, 0, GetStringHeight(numStrings), isDetected ? UIColor.White : color);

                if (!String.IsNullOrEmpty(chord.Name))
                    DrawVerticalText(chord.Name, note.HandFret - 1.02f, GetStringHeight(numStrings - 1), timeOffset, UIColor.White, 0.09f, rightAlign: true);
            }
            else
            {
                DrawVerticalNinePatch(Layout.Current.GetImage("ChordOutline"), note.HandFret - 1, note.HandFret + 3, timeOffset, 0, GetStringHeight(2), isDetected ? UIColor.White : color);

                if (note.Techniques.HasFlag(ESongNoteTechnique.PalmMute) || note.Techniques.HasFlag(ESongNoteTechnique.FretHandMute))
                {
                    DrawVerticalImage(Layout.Current.GetImage(note.Techniques.HasFlag(ESongNoteTechnique.PalmMute) ? "NotePalmMute" : "NoteMute"), note.HandFret + 1, timeOffset, GetStringHeight(.5f), whiteHalfAlpha, 0.15f);
                }
            }
        }

        void DrawSingleNote(SongNote note)
        {
            DrawSingleNote(note, drawCurrent: false, isGhost: false);
        }

        void DrawSingleNote(SongNote note, bool drawCurrent, bool isGhost)
        {
            bool isCurrent = (note.TimeOffset <= currentTime);

            //if ((isCurrent && !drawCurrent) && (!note.Techniques.HasFlag(ESongNoteTechnique.Chord) || note.Techniques.HasFlag(ESongNoteTechnique.ChordNote)))
            //{
            //    if (!currentStringNotes[note.String].HasValue)
            //        currentStringNotes[note.String] = note;
            //}

            UIColor stringColor = UIColor.White;

            if (!isDetected)
            {
                float dimAmount = 0.25f;

                float timeDiff = currentTime - note.TimeOffset;

                if ((timeDiff > 0) && (timeDiff < 0.1f))
                {
                    dimAmount -= (0.1f - timeDiff) * 2;
                }

                stringColor = UIColor.Lerp(UIColor.White, GetStringColor(note.String), dimAmount);
                stringColor = UIColor.Lerp(stringColor, UIColor.Black, dimAmount);
            }

            if (isGhost)
            {
                stringColor.A = 32;
            }

            float noteHeadTime = Math.Max(note.TimeOffset, currentTime);
            float noteSustain = note.TimeLength - (noteHeadTime - note.TimeOffset);

            if (noteSustain < 0)
                noteSustain = 0;

            UIImage modifierImage = null;

            bool isMuted = false;
            bool isSlide = false;
            int slideTo = 0;

            if (note.Techniques.HasFlag(ESongNoteTechnique.HammerOn))
            {
                modifierImage = Layout.Current.GetImage("NoteHammerOn");
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.PullOff))
            {
                modifierImage = Layout.Current.GetImage("NotePullOff");
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.FretHandMute))
            {
                modifierImage = Layout.Current.GetImage("NoteMute");

                isMuted = true;
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.PalmMute))
            {
                modifierImage = Layout.Current.GetImage("NotePalmMute");

                isMuted = true;
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.Harmonic))
            {
                modifierImage = Layout.Current.GetImage("NoteHarmonic");
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.PinchHarmonic))
            {
                modifierImage = Layout.Current.GetImage("NotePinchHarmonic");
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.Slide))
            {
                isSlide = true;
                slideTo = note.SlideFret;
            }

            if (isMuted && !isDetected)
            {
                stringColor = UIColor.Lerp(stringColor, UIColor.Black, 0.5f);
            }

            if (note.Techniques.HasFlag(ESongNoteTechnique.Accent))
            {
                stringColor = UIColor.Lerp(stringColor, UIColor.White, 0.75f);
            }

            int stringOffset = GetStringOffset(note.String);

            float drawFret = note.Fret;

            if (note.Fret == 0)   // Open string
            {
                drawFret = (float)note.HandFret + 1 + 0.5f;

                if (!(drawCurrent && isCurrent) && (note.TimeOffset + note.TimeLength > currentTime))
                {
                    minFret = Math.Min(minFret, note.HandFret);
                    maxFret = Math.Max(maxFret, note.HandFret + 3);

                    // Sustain note tail
                    DrawFlatImage(stringNoteTrailImages[note.String], drawFret - 0.5f, noteHeadTime, noteHeadTime + noteSustain, GetStringHeight(stringOffset), stringColor, .05f);
                }

                if (!isCurrent || drawCurrent)
                {
                    // Note head
                    if (isDetected)
{
                        float timingError = noteHitTimingError.TryGetValue(note.TimeOffset, out float lockedError)
                            ? lockedError
                            : (currentTime - note.TimeOffset);

                        UIColor detectedColor = (Math.Abs(timingError) < TimingOnTime)
                            ? UIColor.Green
                            : (timingError < 0 ? UIColor.Yellow : UIColor.Orange);

                        detectedColor.A = (byte)(255 * effectOpacity);
                        DrawVerticalImage(Layout.Current.GetImage("GuitarDetected"), note.HandFret - 1, note.HandFret + 3, noteHeadTime, GetStringHeight(stringOffset), detectedColor, 0.06f);
                    }

                    DrawVerticalImage(stringNoteImages[note.String], note.HandFret - 1, note.HandFret + 3, noteHeadTime, GetStringHeight(stringOffset), stringColor, 0.04f);
                }
            }
            else    // Fretted note
            {
                if (isSlide && (note.TimeOffset < currentTime))
                {
                    drawFret = GetSlideFret(note, currentTime);
                }

                if (!(drawCurrent && isCurrent) && (note.TimeOffset + note.TimeLength > currentTime))
                {
                    minFret = Math.Min(minFret, drawFret);
                    maxFret = Math.Max(maxFret, drawFret);

                    // Sustain note tail
                    if (isSlide)
                    {
                        //DrawSkewedFlatImage(PixGame.Instance.GetImage(trailImageName), note.Fret - 0.5f, slideTo - 0.5f, noteHeadTime, noteHeadTime + noteSustain, GetStringHeight(note.String), stringColor);

                        DrawImageTrail(stringNoteTrailImages[note.String], stringColor, 0.03f,
                            new Vector3(drawFret - 0.5f, GetStringHeight(stringOffset), noteHeadTime), new Vector3(slideTo - 0.5f, GetStringHeight(stringOffset), noteHeadTime + noteSustain));
                    }
                    else
                    {
                        if ((note.CentsOffsets != null) && (note.CentsOffsets.Length > 0))
                        {
                            DrawBend(stringNoteTrailImages[note.String], note.Fret - 0.5f, note.TimeOffset, note.TimeLength, stringOffset, note.CentsOffsets, stringColor);
                        }
                        else
                        {
                            if (note.Techniques.HasFlag(ESongNoteTechnique.Vibrato))
                            {
                                DrawVibrato(stringNoteTrailImages[note.String], note.Fret - 0.5f, note.TimeOffset, note.TimeOffset + note.TimeLength, GetStringHeight(stringOffset), stringColor);
                            }
                            else
                            {
                                DrawFlatImage(stringNoteTrailImages[note.String], note.Fret - 0.5f, noteHeadTime, noteHeadTime + noteSustain, GetStringHeight(stringOffset), stringColor, .03f);
                            }
                        }
                    }
                }

                if (!isCurrent || drawCurrent)
                {
                    float noteHeadHeight = GetNoteHeadHeight(note);

                    // Note head
                    if (!note.Techniques.HasFlag(ESongNoteTechnique.Continued) || (note.TimeOffset < currentTime))
                    //if (nonReapeatDict.ContainsKey(note.TimeOffset) || (note.TimeOffset < currentTime))
                    {
                        if (isDetected)
                        {
                            float timingError = noteHitTimingError.TryGetValue(note.TimeOffset, out float lockedError)
                                ? lockedError
                                : (currentTime - note.TimeOffset);

                            UIColor detectedColor = (Math.Abs(timingError) < TimingOnTime)
                                ? UIColor.Green
                                : (timingError < 0 ? UIColor.Yellow : UIColor.Orange);
    
                            detectedColor.A = 145;
                            DrawVerticalImage(Layout.Current.GetImage("GuitarDetected"), note.HandFret - 1, note.HandFret + 3, noteHeadTime, GetStringHeight(stringOffset), detectedColor, 0.06f);
                        }

                        DrawVerticalImage(stringNoteImages[note.String], drawFret - 0.5f, noteHeadTime, noteHeadHeight, stringColor, 0.08f);
                    }
                }
            }

            if (!isCurrent || drawCurrent)
            {
                // Note Modifier
                if (modifierImage != null)
                    DrawVerticalImage(modifierImage, drawFret - 0.5f, noteHeadTime, GetStringHeight(stringOffset), UIColor.White, 0.08f);
            }

            if (!isCurrent)
            {
                // Note "shadow" on fretboard (hidden with the grid)
                UIColor shadowColor = whiteHalfAlpha;
                if (!ShowGrid)
                {
                    shadowColor = UIColor.White;
                    shadowColor.A = 0;
                }

                DrawFretHorizontalLine(drawFret - 1, drawFret, noteHeadTime, 0, shadowColor, 0.08f);

                // Small lines for lower strings (hidden with the grid)
                for (int prevString = 0; prevString < stringOffset; prevString++)
                {
                    DrawFretHorizontalLine(drawFret - 0.6f, drawFret - 0.4f, noteHeadTime, GetStringHeight(prevString), shadowColor, .04f);
                }
            }

            // Vertical line from fretboard up to note head (hidden with the grid)
            UIColor noteLineColor = whiteHalfAlpha;
            if (!ShowGrid)
            {
                noteLineColor = UIColor.White;
                noteLineColor.A = 0;
            }
            DrawFretVerticalLine(drawFret - 0.5f, noteHeadTime, 0, GetStringHeight(stringOffset), noteLineColor, 0.03f);

            if (note.TimeOffset > currentTime)
                firstNote = note;
        }

        static float scaleLength = 300.0f;

        public static float GetFretPosition(float fret)
        {
            return scaleLength - (scaleLength / (float)(Math.Pow(2, (double)fret / 12.0)));
        }

        UIColor GetStringColor(int str)
        {
            return stringColors[str + stringColorOffset];
        }

        string GetStringColorName(int str)
        {
            return stringColorNames[str + stringColorOffset];
        }

        int GetStringOffset(int str)
        {
            if (ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.InvertStrings)
                return numStrings - str - 1;

            return str;
        }

        float GetStringHeight(float str)
        {
            return 3.0f + (str * 4.0f);
        }

        void DrawFretHorizontalLine(float startFret, float endFret, float time, float heightOffset, UIColor color, float imageScale)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            time *= -timeScale;

            UIImage image = Layout.Current.GetImage("HorizontalFretLine");

            float minZ = time + (image.LogicalHeight * imageScale);
            float maxZ = time - (image.LogicalHeight * imageScale);

            DrawQuad(image, new Vector3(startFret, heightOffset, minZ), color, new Vector3(startFret, heightOffset, maxZ), color, new Vector3(endFret, heightOffset, maxZ), color, new Vector3(endFret, heightOffset, minZ), color);
        }

        void DrawFretVerticalLine(float fretCenter, float time, float startHeight, float endEndHeight, in UIColor color, float imageScale)
        {
            fretCenter = GetFretPosition(fretCenter);
            time *= -timeScale;

            UIImage image = Layout.Current.GetImage("VerticalFretLine");

            float minX = (float)fretCenter - (image.LogicalWidth * imageScale);
            float maxX = (float)fretCenter + (image.LogicalWidth * imageScale);

            DrawQuad(image, new Vector3(minX, startHeight, time), color, new Vector3(minX, endEndHeight, time), color, new Vector3(maxX, endEndHeight, time), color, new Vector3(maxX, startHeight, time), color);
        }

        void DrawFretTimeLine(float fretCenter, float height, float startTime, float endTime, in UIColor color)
        {
            fretCenter = GetFretPosition(fretCenter);
            startTime *= -timeScale;
            endTime *= -timeScale;

            UIImage image = Layout.Current.GetImage("VerticalFretLine");

            float imageScale = 0.03f;

            float minX = (float)fretCenter - (image.LogicalWidth * imageScale);
            float maxX = (float)fretCenter + (image.LogicalWidth * imageScale);

            DrawQuad(image, new Vector3(minX, height, startTime), color, new Vector3(minX, height, endTime), color, new Vector3(maxX, height, endTime), color, new Vector3(maxX, height, startTime), color);
        }

        void DrawVerticalImage(UIImage image, float startFret, float endFret, float time, float heightOffset, in UIColor color, float imageScale)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            time *= -timeScale;

            float minY = heightOffset - (image.LogicalHeight * imageScale);
            float maxY = heightOffset + (image.LogicalHeight * imageScale);

            DrawQuad(image, new Vector3(startFret, minY, time), color, new Vector3(startFret, maxY, time), color, new Vector3(endFret, maxY, time), color, new Vector3(endFret, minY, time), color);
        }

        void DrawVerticalImage(UIImage image, float fretCenter, float timeCenter, float heightOffset, in UIColor color, float imageScale)
        {
            fretCenter = GetFretPosition(fretCenter);
            timeCenter *= -timeScale;

            float minX = fretCenter - (image.LogicalWidth * imageScale);
            float maxX = fretCenter + (image.LogicalWidth * imageScale);

            float minY = heightOffset - (image.LogicalHeight * imageScale);
            float maxY = heightOffset + (image.LogicalHeight * imageScale);

            DrawQuad(image, new Vector3(minX, minY, timeCenter), color, new Vector3(minX, maxY, timeCenter), color, new Vector3(maxX, maxY, timeCenter), color, new Vector3(maxX, minY, timeCenter), color);
        }

        void DrawVerticalImage(UIImage image, float startFret, float endFret, float time, float startHeight, float endHeight, in UIColor color)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            time *= -timeScale;

            DrawQuad(image, new Vector3(startFret, startHeight, time), color, new Vector3(startFret, endHeight, time), color, new Vector3(endFret, endHeight, time), color, new Vector3(endFret, startHeight, time), color);
        }

        void DrawVerticalNinePatch(UIImage image, float startFret, float endFret, float time, float startHeight, float endHeight, in UIColor color)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            time *= -timeScale;

            DrawNinePatch(image, image.Width / 2, image.Height / 2, new Vector3(startFret, startHeight, time), new Vector3(startFret, endHeight, time), new Vector3(endFret, endHeight, time), new Vector3(endFret, startHeight, time), color);
        }

        void DrawFlatImage(UIImage image, float fretCenter, float startTime, float endTime, float heightOffset, in UIColor color, float imageScale)
        {
            fretCenter = GetFretPosition(fretCenter);
            startTime *= -timeScale;
            endTime *= -timeScale;

            float minX = fretCenter - (image.LogicalWidth * imageScale);
            float maxX = fretCenter + (image.LogicalWidth * imageScale);

            DrawQuad(image, new Vector3(minX, heightOffset, startTime), color, new Vector3(minX, heightOffset, endTime), color, new Vector3(maxX, heightOffset, endTime), color, new Vector3(maxX, heightOffset, startTime), color);
        }

        void DrawFlatImage(UIImage image, float startFret, float endFret, float startTime, float endTime, float heightOffset, in UIColor color)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            startTime *= -timeScale;
            endTime *= -timeScale;

            DrawQuad(image, new Vector3(startFret, heightOffset, startTime), color, new Vector3(startFret, heightOffset, endTime), color, new Vector3(endFret, heightOffset, endTime), color, new Vector3(endFret, heightOffset, startTime), color);
        }

        void DrawSkewedFlatImage(UIImage image, float startFret, float endFret, float startTime, float endTime, float heightOffset, in UIColor color)
        {
            startFret = GetFretPosition(startFret);
            endFret = GetFretPosition(endFret);
            startTime *= -timeScale;
            endTime *= -timeScale;

            float imageScale = .03f;

            DrawQuad(image, new Vector3(startFret - (image.LogicalWidth * imageScale), heightOffset, startTime), color, new Vector3(endFret - (image.LogicalWidth * imageScale), heightOffset, endTime), color,
                new Vector3(endFret + (image.LogicalWidth * imageScale), heightOffset, endTime), color, new Vector3(startFret + (image.LogicalWidth * imageScale), heightOffset, startTime), color);
        }

        void DrawImageTrail(UIImage image, UIColor color, float imageScale, params Vector3[] trailPoints)
        {
            Vector3? lastPoint = null;

            foreach (Vector3 point in trailPoints)
            {
                if (lastPoint.HasValue)
                {
                    DrawQuad(image, new Vector3(GetFretPosition(lastPoint.Value.X) - (image.LogicalWidth * imageScale), lastPoint.Value.Y, lastPoint.Value.Z * -timeScale), color,
                        new Vector3(GetFretPosition(point.X) - (image.LogicalWidth * imageScale), point.Y, point.Z * -timeScale), color,
                        new Vector3(GetFretPosition(point.X) + (image.LogicalWidth * imageScale), point.Y, point.Z * -timeScale), color,
                        new Vector3(GetFretPosition(lastPoint.Value.X) + (image.LogicalWidth * imageScale), lastPoint.Value.Y, lastPoint.Value.Z * -timeScale), color);
                }

                lastPoint = point;
            }
        }

        void DrawVibrato(UIImage image, float fretCenter, float startTime, float endTime, float heightOffset, in UIColor color)
        {
            float imageScale = .03f;

            fretCenter = GetFretPosition(fretCenter);

            float minX = fretCenter - (image.LogicalWidth * imageScale);
            float maxX = fretCenter + (image.LogicalWidth * imageScale);

            float lastTime = startTime;
            float lastHeight = heightOffset;

            int numPoints = (int)((endTime - startTime) / 0.02f);

            for (int i = 1; i <= numPoints; i++)
            {
                float time = MathUtil.Lerp(startTime, endTime, (float)i / (float)numPoints);

                if (time < currentTime)
                {
                    lastTime = currentTime;

                    continue;
                }

                float height = heightOffset + ((float)Math.Sin((time - startTime) * 50) * 1);

                DrawQuad(image, new Vector3(minX, lastHeight, lastTime * -timeScale), color,
                    new Vector3(minX, height, time * -timeScale), color,
                    new Vector3(maxX, height, time * -timeScale), color,
                    new Vector3(maxX, lastHeight, lastTime * -timeScale), color);

                lastHeight = height;
                lastTime = time;
            }
        }

        float GetSlideFret(in SongNote note, float refTime)
        {
            return MathUtil.Lerp(note.Fret, note.SlideFret, MathUtil.Saturate((refTime - note.TimeOffset) / note.TimeLength));
        }

        float GetCentsOffset(float strng, float cents)
        {
            if (strng < 2)
                return cents / 30.0f;

            return cents / -30.0f;
        }

        float GetBendCents(float startTime, float strng, in CentsOffset[] bendOffsets)
        {
            if (startTime > currentTime)
            {
                return (bendOffsets[0].TimeOffset == startTime) ? bendOffsets[0].Cents : 0;
            }

            int lastCents = 0;
            float lastTime = startTime;

            foreach (CentsOffset offset in bendOffsets)
            {
                if (offset.TimeOffset >= currentTime)
                {
                    float timePercent = (offset.TimeOffset - currentTime) / (offset.TimeOffset - lastTime);

                    return MathUtil.Lerp((float)offset.Cents, (float)lastCents, timePercent);
                }

                lastCents = offset.Cents;
                lastTime = offset.TimeOffset;
            }

            return lastCents;
        }

        float GetNoteHeadHeight(in SongNote note)
        {
            float noteHeadHeight = GetStringHeight(GetStringOffset(note.String));

            if ((note.CentsOffsets != null) && (note.CentsOffsets.Length > 0))
            {
                float bendOffset = GetCentsOffset(note.String, GetBendCents(note.TimeOffset, note.String, note.CentsOffsets));

                if (ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.InvertStrings)
                    noteHeadHeight -= bendOffset;
                else
                    noteHeadHeight += bendOffset;
            }

            return noteHeadHeight;
        }

        void DrawBend(UIImage image, float fretCenter, float startTime, float sustain, float strng, in CentsOffset[] bendOffsets, in UIColor color)
        {
            float endTime = startTime + sustain;

            if (endTime < currentTime)
                return;

            fretCenter = GetFretPosition(fretCenter);

            float heightOffset = GetStringHeight(strng);

            float imageScale = .03f;

            float minX = fretCenter - (image.LogicalWidth * imageScale);
            float maxX = fretCenter + (image.LogicalWidth * imageScale);

            float lastTime = startTime;
            float lastHeight = heightOffset;

            foreach (CentsOffset offset in bendOffsets)
            {
                float height = heightOffset + GetCentsOffset(strng, offset.Cents);

                if ((offset.TimeOffset >= currentTime) && (offset.TimeOffset > lastTime))
                {
                    if (lastTime < currentTime)
                    {
                        float timePercent = (currentTime - lastTime) / (offset.TimeOffset - lastTime);

                        lastHeight = MathUtil.Lerp(lastHeight, height, timePercent);

                        lastTime = currentTime;
                    }

                    DrawQuad(image, new Vector3(minX, lastHeight, lastTime * -timeScale), color,
                        new Vector3(minX, height, offset.TimeOffset * -timeScale), color,
                        new Vector3(maxX, height, offset.TimeOffset * -timeScale), color,
                        new Vector3(maxX, lastHeight, lastTime * -timeScale), color);
                }

                lastHeight = height;
                lastTime = offset.TimeOffset;
            }

            if (lastTime < endTime)
            {
                lastTime = Math.Max(lastTime, currentTime);

                DrawQuad(image, new Vector3(minX, lastHeight, lastTime * -timeScale), color,
                    new Vector3(minX, lastHeight, endTime * -timeScale), color,
                    new Vector3(maxX, lastHeight, endTime * -timeScale), color,
                    new Vector3(maxX, lastHeight, lastTime * -timeScale), color);
            }
        }

        void DrawFlatText(string text, float fretCenter, float timeCenter, float heightOffset, in UIColor color, float imageScale)
        {
            fretCenter = GetFretPosition(fretCenter);
            timeCenter *= -timeScale;

            UIFont font = Layout.Current.GetFont("LargeFont");

            float textWidth;
            float textHeight;

            font.SpriteFont.MeasureString(text, out textWidth, out textHeight);

            textWidth *= imageScale;
            textHeight *= imageScale;

            float x = fretCenter - (textWidth / 2);

            Rectangle drawRect = Rectangle.Empty;

            int start = 0;
            int end = text.Length;
            int inc = 1;

            if (LeftyMode)
            {
                start = text.Length - 1;
                end = -1;
                inc = -1;
            }

            for (int i = start; i != end; i += inc)
            {
                float z = timeCenter - (textHeight / 2);

                char c = text[i];

                SpriteFontGlyph glyph = font.SpriteFont.GetGlyph(c);

                drawRect.X = glyph.X;
                drawRect.Y = glyph.Y;
                drawRect.Width = glyph.Width;
                drawRect.Height = glyph.Height;

                if (LeftyMode)
                {
                    DrawQuad(font.SpriteFont.FontImage, drawRect, new Vector3(x + ((float)glyph.Width * imageScale), heightOffset, z), color, new Vector3(x + ((float)glyph.Width * imageScale), heightOffset, z + ((float)glyph.Height * imageScale)), color,
                        new Vector3(x, heightOffset, z + ((float)glyph.Height * imageScale)), color,
                        new Vector3(x, heightOffset, z), color);
                }
                else
                {
                    DrawQuad(font.SpriteFont.FontImage, drawRect, new Vector3(x, heightOffset, z), color, new Vector3(x, heightOffset, z + ((float)glyph.Height * imageScale)), color,
                        new Vector3(x + ((float)glyph.Width * imageScale), heightOffset, z + ((float)glyph.Height * imageScale)), color,
                        new Vector3(x + ((float)glyph.Width * imageScale), heightOffset, z), color);

                }

                x += (glyph.Width + font.SpriteFont.Spacing) * imageScale;
            }
        }

        void DrawVerticalText(string text, float fretCenter, float verticalCenter, float timeCenter, in UIColor color, float imageScale)
        {
            DrawVerticalText(text, fretCenter, verticalCenter, timeCenter, color, imageScale, rightAlign: false);
        }

        void DrawVerticalText(string text, float fretCenter, float verticalCenter, float timeCenter, in UIColor color, float imageScale, bool rightAlign)
        {
            fretCenter = GetFretPosition(fretCenter);
            timeCenter *= -timeScale;

            UIFont font = Layout.Current.GetFont("LargeFont");

            float textWidth;
            float textHeight;

            font.SpriteFont.MeasureString(text, imageScale, out textWidth, out textHeight);

            float x = 0;
            
            if (rightAlign)
            {
                x = fretCenter - textWidth;
            }
            else
            {
                x = fretCenter - (textWidth / 2);
            }

            Rectangle drawRect = Rectangle.Empty;

            int start = 0;
            int end = text.Length;
            int inc = 1;

            if (LeftyMode)
            {
                start = text.Length - 1;
                end = -1;
                inc = -1;
            }

            for (int i = start; i != end; i += inc)
            {
                float y = verticalCenter - (textHeight / 2);

                char c = text[i];

                SpriteFontGlyph glyph = font.SpriteFont.GetGlyph(c);

                drawRect.X = glyph.X;
                drawRect.Y = glyph.Y;
                drawRect.Width = glyph.Width;
                drawRect.Height = glyph.Height;

                if (LeftyMode)
                {
                    DrawQuad(font.SpriteFont.FontImage, drawRect, new Vector3(x + ((float)glyph.Width * imageScale), y, timeCenter), color, new Vector3(x + ((float)glyph.Width * imageScale), y + ((float)glyph.Height * imageScale), timeCenter), color,
                        new Vector3(x, y + ((float)glyph.Height * imageScale), timeCenter), color, new Vector3(x, y, timeCenter), color);
                }
                else
                {
                    DrawQuad(font.SpriteFont.FontImage, drawRect, new Vector3(x, y, timeCenter), color, new Vector3(x, y + ((float)glyph.Height * imageScale), timeCenter), color,
                        new Vector3(x + ((float)glyph.Width * imageScale), y + ((float)glyph.Height * imageScale), timeCenter), color, new Vector3(x + ((float)glyph.Width * imageScale), y, timeCenter), color);
                }
                

                x += (glyph.Width + font.SpriteFont.Spacing) * imageScale;
            }
        }

        double GetStringNote(int strng, double fret)
        {
            int safeIndex = Math.Clamp(strng, 0, openStringMidi.Length - 1);
            return openStringMidi[safeIndex] + Math.Max(fret, CapoFret);
        }

        static readonly int[] GuitarStringNotes = { 40, 45, 50, 55, 59, 64 };
        static readonly int[] Bass4StringNotes = { 28, 33, 38, 43 };
        static readonly int[] Bass5StringNotes = { 23, 28, 33, 38, 43 };
        static readonly int[] Bass6StringNotes = { 23, 28, 33, 38, 43, 48 };

        double GetNoteFrequency(int strng, double fret, double semitoneOffset)
        {
            int safeStr = Math.Clamp(strng, 0, stringOffsetSemitones.Length - 1);
            semitoneOffset += stringOffsetSemitones[safeStr] + player.PitchShiftSemitones;

            return NoteUtil.GetMidiNoteFrequency(GetStringNote(safeStr, fret) + semitoneOffset);
        }

        double[] freqs = new double[6];

        bool NoteDetect(in SongNote note)
        {                
            if (note.ChordID != -1)
            {
                SongChord chord = player.SongInstrumentNotes.Chords[note.ChordID];

                int numNotes = 0;

                for (int str = 0; str < chord.Fingers.Count; str++)
                {
                    if ((chord.Fingers[str] != -1) || (chord.Frets[str] != -1))
                    {
                        numNotes++;
                    }
                }

                int pos = 0;

                for (int str = 0; str < chord.Fingers.Count; str++)
                {
                    if ((chord.Fingers[str] != -1) || (chord.Frets[str] != -1))
                    {
                        double freq = GetNoteFrequency(str, chord.Frets[str], DetectSemitoneOffset);

                        freqs[pos++] = freq;
                    }
                }

                bool detected = NoteDetector.NoteDetect(freqs, pos);

                return detected;
            }

            if (note.Techniques.HasFlag(ESongNoteTechnique.FretHandMute) || note.Techniques.HasFlag(ESongNoteTechnique.PalmMute))
            {
                return NoteDetector.NoteDetect(0);
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.Slide))
            {
                double freq1 = GetNoteFrequency(note.String, GetSlideFret(note, currentTime - 0.5f), DetectSemitoneOffset);
                double freq2 = GetNoteFrequency(note.String, GetSlideFret(note, currentTime + 0.5f), DetectSemitoneOffset);

                return NoteDetector.NoteDetect(Math.Min(freq1, freq2), Math.Max(freq1, freq2));
            }
            else if (note.Techniques.HasFlag(ESongNoteTechnique.Bend))
            {
                float centsOffset = GetBendCents(note.TimeOffset, note.SlideFret, note.CentsOffsets);

                double freq = GetNoteFrequency(note.String, note.Fret, DetectSemitoneOffset + (centsOffset / 100));

                return NoteDetector.NoteDetect(freq);
            }

            return NoteDetector.NoteDetect(GetNoteFrequency(note.String, note.Fret, DetectSemitoneOffset));
        }
    }
}
