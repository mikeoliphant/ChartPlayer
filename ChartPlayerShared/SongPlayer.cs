using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using AudioDsp;
using SongFormat;

namespace ChartPlayer
{
    public class SongPlayer
    {
        public string BasePath { get; set; } = null;
        public double PlaybackSampleRate { get; private set; } = 48000;
        public double SongSampleRate { get; private set; }
        public float CurrentSecond { get; private set; } = 0;
        public float PlaybackSpeed { get; private set; } = 1.0f;
        public float SongLengthSeconds { get; private set; } = 0;
        public SongData Song { get; private set; }
        public SongInstrumentPart SongInstrumentPart { get; private set; }
        /// <summary>The recording that plays. The notes, beats, sections and vocals are in its time.</summary>
        public SongAudioVersion AudioVersion { get; private set; }
        /// <summary>How far the recording is tuned from A440, in cents</summary>
        public double AudioCentsOffset { get; private set; } = 0;
        public SongInstrumentNotes SongInstrumentNotes { get; private set; }
        public SongDrumNotes SongDrumNotes { get; private set; }
        public SongKeyboardNotes SongKeyboardNotes { get; private set; }
        public List<SongVocal> SongVocals { get; private set; }
        public SongStructure SongStructure { get; private set; } = null;
        public bool Paused { get; set; } = false;
        public bool FinishedPlaying
        {
            get
            {
                return (currentPlaybackSample >= totalSamples);
            }
        }
        /// <summary>None turns the pitch shift off. The tuning offset is set when a song loads (<see cref="GetTuningOffsetSemitones"/>).</summary>
        public ESongTuningMode SongTuningMode
        {
            get { return songTuningMode; }

            set
            {
                songTuningMode = value;

                UpdatePitchShift();
            }
        }
        public double TuningOffsetSemitones { get; private set; } = 0;
        /// <summary>
        /// The guitar is shifted to the song's tuning (by a MIDI CC to a pitch shifter, <see cref="GuitarShiftSemitones"/>)
        /// instead of the song to the guitar's: the song plays in its own key, apart from the A440 correction.
        /// </summary>
        public bool ShiftGuitar
        {
            get { return shiftGuitar; }

            set
            {
                shiftGuitar = value;

                UpdatePitchShift();
            }
        }
        /// <summary>
        /// The whole semitones to shift the guitar by for the loaded song's tuning: the tuning offset without the A440
        /// correction (the song is resampled for that).
        /// </summary>
        public int GuitarShiftSemitones
        {
            get { return (int)Math.Round(TuningOffsetSemitones - (resampleCents / 100.0)); }
        }
        public double PitchShiftSemitones { get; private set; } = 0;
        public float[] Loudness { get; } = new float[512];
        public int LoadedLoudness { get; private set; } = 0;
        public float SongRMS { get; private set; } = 0;
        public bool MutePartStems { get; set; } = false;

        AudioFileMixer audioMixer;
        float seekTime = -1;
        long totalSamples;
        long currentPlaybackSample = 0;
        Thread decodeThread = null;
        float[][] sampleData = new float[2][];
        ESongTuningMode songTuningMode = ESongTuningMode.A440;
        bool shiftGuitar = false;

        // The song's offset from A440, corrected when it's decoded (resampled to play that much lower, so also that much
        // longer: the song's seconds stay proportional to the buffer). Part of TuningOffsetSemitones, so not shifted live.
        double resampleCents = 0;
        float linearGain = 1.0f;
        const float SmoothEpsilon = .0001f;

        // Speed and pitch: AudioDsp's stretcher, playing the decoded song. The UI thread sets what it should play at; the
        // audio thread hands it to the stretcher at the start of a block (it isn't safe to change mid-block).
        TimeStretcher<float> stretcher = null;
        volatile float shiftSemitones = 0;
        bool stretching = false;

        public void SetPlaybackSampleRate(double playbackRate)
        {
            this.PlaybackSampleRate = playbackRate;

            stretcher = new TimeStretcher<float>();
            stretcher.Init(playbackRate);
        }

        public void SetPlaybackSpeed(float speed)
        {
            PlaybackSpeed = speed;
        }

        public void SetPitchShiftSemitones(double semitones)
        {
            PitchShiftSemitones = semitones;

            UpdatePitchShift();
        }

        void UpdatePitchShift()
        {
            // When the guitar takes the tuning's whole semitones, only the user's own shift is left for the song
            double guitarShift = shiftGuitar ? GuitarShiftSemitones : 0;

            // Rounded, so a tuning offset that is all A440 correction (or the guitar's) leaves exactly 0 (and the song
            // isn't stretched)
            double semitones = Math.Round(PitchShiftSemitones - TuningOffsetSemitones + (resampleCents / 100.0) + guitarShift, 6);

            // 0 too for no shift (transposed back to 0, or None)
            shiftSemitones = (SongTuningMode != ESongTuningMode.None) ? (float)semitones : 0;
        }

        /// <summary>
        /// The tuning offset a tuning mode gives the loaded song's part (what <see cref="TuningOffsetSemitones"/> is set
        /// to when it loads): a song needs loading again for a new mode only when this differs.
        /// </summary>
        public double GetTuningOffsetSemitones(ESongTuningMode tuningMode)
        {
            if (SongInstrumentPart.InstrumentType == ESongInstrumentType.Drums)
                return 0;

            double offset = 0;

            if (tuningMode > ESongTuningMode.A440)
            {
                if ((SongInstrumentPart.Tuning != null) && SongInstrumentPart.Tuning.IsOffsetFromStandard())
                    offset = SongInstrumentPart.Tuning.StringSemitoneOffsets[1];
            }

            if (tuningMode != ESongTuningMode.None)
                offset += AudioCentsOffset / 100.0;

            offset %= 12;

            if (offset > 6)
            {
                offset = 12 - offset;
            }
            else if (offset < -6)
            {
                offset += 12;
            }

            if (tuningMode > ESongTuningMode.EStandard)
            {
                offset += (tuningMode - ESongTuningMode.EStandard);  // For tunings lower than E Standard
            }

            return offset;
        }

        public void SetSong(string songPath, SongData song, SongInstrumentPart part, SongAudioVersion audioVersion)
        {
            this.Song = song;
            this.SongInstrumentPart = part;
            this.AudioVersion = audioVersion;

            // The song's is the main audio's
            AudioCentsOffset = song.A440CentsOffset + audioVersion.CentsOffset;

            if (part.InstrumentType == ESongInstrumentType.Drums)
            {
                using (Stream noteStream = File.OpenRead(Path.Combine(songPath, part.InstrumentName + ".json")))
                {
                    SongDrumNotes = JsonSerializer.Deserialize<SongDrumNotes>(noteStream, SerializationUtil.CondensedSerializerOptions);
                }

                SongInstrumentNotes = new SongInstrumentNotes();
            }
            else if (part.InstrumentType == ESongInstrumentType.Keys)
            {
                using (Stream noteStream = File.OpenRead(Path.Combine(songPath, part.InstrumentName + ".json")))
                {
                    SongKeyboardNotes = JsonSerializer.Deserialize<SongKeyboardNotes>(noteStream, SerializationUtil.CondensedSerializerOptions);
                }

                SongInstrumentNotes = new SongInstrumentNotes();
            }
            else
            {
                using (Stream noteStream = File.OpenRead(Path.Combine(songPath, part.InstrumentName + ".json")))
                {
                    SongInstrumentNotes = JsonSerializer.Deserialize<SongInstrumentNotes>(noteStream, SerializationUtil.CondensedSerializerOptions);
                }
            }

            string arrangement = "arrangement";

            if (!string.IsNullOrEmpty(part.ArrangementName))
                arrangement = part.ArrangementName;

            using (Stream structStream = File.OpenRead(Path.Combine(songPath, arrangement + ".json")))
            {
                SongStructure = JsonSerializer.Deserialize<SongStructure>(structStream, SerializationUtil.CondensedSerializerOptions);
            }

            TuningOffsetSemitones = GetTuningOffsetSemitones(SongTuningMode);

            // Where GetTuningOffsetSemitones counts the A440 offset
            resampleCents = ((SongTuningMode != ESongTuningMode.None) && (part.InstrumentType != ESongInstrumentType.Drums)) ? AudioCentsOffset : 0;

            SongInstrumentPart vocalPart = song.InstrumentParts.Where(p => (p.InstrumentType == ESongInstrumentType.Vocals)).Where(p => p.ArrangementName == part.ArrangementName).FirstOrDefault();

            if (vocalPart != null)
            {
                using (Stream vocalStream = File.OpenRead(Path.Combine(songPath, vocalPart.InstrumentName + ".json")))
                {
                    SongVocals = JsonSerializer.Deserialize<List<SongVocal>>(vocalStream, SerializationUtil.CondensedSerializerOptions);
                }
            }
            else
            {
                SongVocals = new List<SongVocal>();
            }

            List<string> excludePatterns = new() { "preview.ogg", "crowd.ogg" };

            if (MutePartStems)
            {
                if (!string.IsNullOrEmpty(part.SongStem))
                {
                    excludePatterns.Add(part.SongStem);
                }
                else if (audioVersion.IsPartsOwn)
                {
                    // Not for other audio, where names can mean something else (Rock Band's "rhythm" is the bass)
                    excludePatterns.Add(part.InstrumentName + "*.ogg");
                    excludePatterns.Add(part.InstrumentType.ToString().ToLowerInvariant() + "*.ogg");
                }
            }

            audioMixer = new AudioFileMixer(audioVersion.FolderPath, excludePatterns.ToArray());

            if (audioMixer == null)
            {
                throw new InvalidOperationException("Song has no audio file");
            }

            SongSampleRate = audioMixer.SampleRate;
            SongLengthSeconds = (float)audioMixer.TotalTime.TotalSeconds;

            if (!audioVersion.IsPartsOwn)
                MoveToAudioTime();

            UpdatePitchShift();

            totalSamples = (long)Math.Ceiling(PlaybackSampleRate * SongLengthSeconds / GetResampleRatio());

            sampleData[0] = new float[totalSamples];
            sampleData[1] = new float[totalSamples];

            decodeThread = new Thread(new ThreadStart(RunDecode));
            decodeThread.Priority = ThreadPriority.BelowNormal;
            decodeThread.Start();
        }

        // Moves everything timed from the audio the part was made for to the audio that plays. What falls outside that (an intro
        // it doesn't have) is dropped.
        void MoveToAudioTime()
        {
            float ToTime(float time) => (float)AudioVersion.ToAudioTime(time);
            float ToLength(float length) => (float)AudioVersion.ToAudioLength(length);
            bool IsInAudio(float time) => (time >= 0) && (time < SongLengthSeconds);

            List<SongSection> MoveSections(List<SongSection> sections)
            {
                foreach (SongSection section in sections)
                {
                    section.StartTime = Math.Clamp(ToTime(section.StartTime), 0, SongLengthSeconds);
                    section.EndTime = Math.Clamp(ToTime(section.EndTime), 0, SongLengthSeconds);
                }

                return sections.Where(s => s.EndTime > s.StartTime).ToList();
            }

            SongStructure.Beats = SongStructure.Beats.Select(b => b with { TimeOffset = ToTime(b.TimeOffset) })
                .Where(b => IsInAudio(b.TimeOffset)).ToList();
            SongStructure.Sections = MoveSections(SongStructure.Sections);

            SongVocals = SongVocals.Select(v => v with { TimeOffset = ToTime(v.TimeOffset) }).Where(v => IsInAudio(v.TimeOffset)).ToList();

            // Empty for drums and keys
            SongInstrumentNotes.Notes = SongInstrumentNotes.Notes.Select(n => n with
            {
                TimeOffset = ToTime(n.TimeOffset),
                TimeLength = ToLength(n.TimeLength),
                CentsOffsets = n.CentsOffsets?.Select(c => c with { TimeOffset = ToTime(c.TimeOffset) }).ToArray()
            }).Where(n => IsInAudio(n.TimeOffset)).ToList();
            SongInstrumentNotes.Sections = MoveSections(SongInstrumentNotes.Sections);

            if (SongDrumNotes != null)
            {
                SongDrumNotes.Notes = SongDrumNotes.Notes.Select(n => n with { TimeOffset = ToTime(n.TimeOffset) })
                    .Where(n => IsInAudio(n.TimeOffset)).ToList();
                SongDrumNotes.Sections = MoveSections(SongDrumNotes.Sections);
            }

            if (SongKeyboardNotes != null)
            {
                SongKeyboardNotes.Notes = SongKeyboardNotes.Notes.Select(n => n with { TimeOffset = ToTime(n.TimeOffset), TimeLength = ToLength(n.TimeLength) })
                    .Where(n => IsInAudio(n.TimeOffset)).ToList();
                SongKeyboardNotes.Sections = MoveSections(SongKeyboardNotes.Sections);
            }
        }

        /// <summary>The pitch ratio the decode applies (below 1 for a song tuned sharp of A440); its length grows by 1 / this.</summary>
        double GetResampleRatio()
        {
            return Math.Pow(2, -resampleCents / 1200.0);
        }

        public void SeekTime(float secs)
        {
            seekTime = secs;
            CurrentSecond = seekTime;
        }

        public void ReadSamples(Span<float> leftChannel, Span<float> rightChannel)
        {
            if (seekTime != -1)
            {
                currentPlaybackSample = (int)((seekTime / SongLengthSeconds) * totalSamples);

                seekTime = -1;

                // The stretcher starts over there, if it's playing
                stretching = false;
            }

            if (Paused || FinishedPlaying)
            {
                leftChannel.Clear();
                rightChannel.Clear();

                return;
            }

            float semitones = shiftSemitones;
            bool stretch = (stretcher != null) && ((semitones != 0) || (PlaybackSpeed != 1.0f));

            // Into the stretcher: it starts where the song is (at speed 1 with no shift it plays the song as it is, so
            // nothing jumps)
            if (stretch && !stretching)
                stretcher.Position = currentPlaybackSample;

            stretching = stretch;

            if (!stretch)
            {
                int samples = (int)Math.Min(leftChannel.Length, totalSamples - currentPlaybackSample);

                for (int i = 0; i < samples; i++)
                {
                    leftChannel[i] = sampleData[0][currentPlaybackSample + i];
                    rightChannel[i] = sampleData[1][currentPlaybackSample + i];
                }

                for (int i = samples; i < leftChannel.Length; i++)
                {
                    leftChannel[i] = 0;
                    rightChannel[i] = 0;
                }

                currentPlaybackSample += samples;
            }
            else
            {
                stretcher.Speed = PlaybackSpeed;
                stretcher.SetSemitones(semitones);

                int played = stretcher.Process(sampleData[0], sampleData[1], leftChannel, rightChannel);

                // Where the song is heard (attacks land on it, so the chart follows the audio); the end once it runs out
                currentPlaybackSample = (played < leftChannel.Length) ? totalSamples :
                    Math.Clamp((long)Math.Round(stretcher.Position), 0, totalSamples);
            }

            if ((LoadedLoudness > (Loudness.Length * .2f)) && (SongRMS > 1e-4f))
            {
                float desiredGain = Math.Clamp(0.25f / SongRMS, 0.05f, 4.0f);

                for (int i = 0; i < leftChannel.Length; i++)
                {
                    if (Math.Abs(linearGain - desiredGain) > SmoothEpsilon)
                    {
                        linearGain = (.99f * linearGain) + (.01f * desiredGain);
                    }

                    leftChannel[i] *= linearGain;
                    rightChannel[i] *= linearGain;
                }
            }

            CurrentSecond = ((float)currentPlaybackSample / (float)totalSamples) * SongLengthSeconds;
        }

        void RunDecode()
        {
            // The song's files stay open only while it decodes
            try
            {
                DecodeSong();
            }
            finally
            {
                audioMixer.Dispose();
            }
        }

        void DecodeSong()
        {
            long currentOutputOffset = 0;

            LoadedLoudness = 0;
            float binLoud = 0;
            int samplesPerBin = (int)Math.Ceiling(totalSamples / (float)Loudness.Length);

            // One decoded frame into the song's buffer (and its loudness); false once the buffer is full
            bool WriteFrame(float left, float right)
            {
                if (currentOutputOffset == totalSamples)
                    return false;

                sampleData[0][currentOutputOffset] = left;
                sampleData[1][currentOutputOffset] = right;

                currentOutputOffset++;

                binLoud += left * left;
                binLoud += right * right;

                if (((currentOutputOffset % samplesPerBin) == 0) && (LoadedLoudness < Loudness.Length))
                {
                    Loudness[LoadedLoudness] = (float)Math.Sqrt(binLoud / (float)(samplesPerBin * 2));

                    // Taking max bin RMS keeps silence from having too much of an impact
                    SongRMS = Math.Max(SongRMS, Loudness[LoadedLoudness]);

                    LoadedLoudness++;

                    binLoud = 0;
                }

                return true;
            }

            const int BlockFrames = 512;

            float[] tempBuffer = new float[BlockFrames * 2];
            long framesLeft = audioMixer.TotalSamples;

            // The song's rate as the resampler takes it: a sharp song read as a slower one plays at A440
            double sourceRate = audioMixer.SampleRate * GetResampleRatio();

            if (Math.Abs(PlaybackSampleRate - sourceRate) < 1e-6)
            {
                while (framesLeft > 0)
                {
                    int samplesRead = audioMixer.ReadSamples(tempBuffer, 0, (int)Math.Min(framesLeft * 2, tempBuffer.Length));

                    // Shouldn't happen, but sanity check
                    if (samplesRead == 0)
                        break;

                    framesLeft -= samplesRead / 2;

                    for (int i = 0; i < samplesRead; i += 2)
                    {
                        if (!WriteFrame(tempBuffer[i], tempBuffer[i + 1]))
                            return;
                    }
                }

                return;
            }

            // Another rate, or an A440 correction: AudioDsp's resampler, a channel each, linear phase (every frequency
            // delayed alike) with its delay trimmed off the start, and the input's end followed by silence until the
            // song's buffer is full
            using Resampler<float> leftResampler = new();
            using Resampler<float> rightResampler = new();

            leftResampler.Init(sourceRate, PlaybackSampleRate, BlockFrames, ResamplerOptions.Default);
            rightResampler.Init(sourceRate, PlaybackSampleRate, BlockFrames, ResamplerOptions.Default);

            int skip = (int)Math.Round(leftResampler.GetLatencySamples());

            float[][] input = { new float[BlockFrames], new float[BlockFrames] };
            float[][] output = { new float[leftResampler.GetMaxOutputSamples(BlockFrames)], new float[leftResampler.GetMaxOutputSamples(BlockFrames)] };

            // Silence after the end: enough to bring the last of the song through the filter
            long flushLeft = (long)Math.Ceiling((skip + 2) * sourceRate / PlaybackSampleRate) + BlockFrames;

            while ((framesLeft > 0) || (flushLeft > 0))
            {
                int frames;

                if (framesLeft > 0)
                {
                    int samplesRead = audioMixer.ReadSamples(tempBuffer, 0, (int)Math.Min(framesLeft * 2, tempBuffer.Length));

                    // Shouldn't happen, but sanity check: on to the silence
                    if (samplesRead == 0)
                    {
                        framesLeft = 0;

                        continue;
                    }

                    frames = samplesRead / 2;
                    framesLeft -= frames;

                    for (int i = 0; i < frames; i++)
                    {
                        input[0][i] = tempBuffer[i * 2];
                        input[1][i] = tempBuffer[(i * 2) + 1];
                    }
                }
                else
                {
                    frames = (int)Math.Min(flushLeft, BlockFrames);
                    flushLeft -= frames;

                    Array.Clear(input[0], 0, frames);
                    Array.Clear(input[1], 0, frames);
                }

                int leftProduced = leftResampler.Process(new ReadOnlySpan<float>(input[0], 0, frames), output[0]);
                int rightProduced = rightResampler.Process(new ReadOnlySpan<float>(input[1], 0, frames), output[1]);
                int produced = Math.Min(leftProduced, rightProduced);

                for (int i = 0; i < produced; i++)
                {
                    if (skip > 0)
                    {
                        skip--;

                        continue;
                    }

                    if (!WriteFrame(output[0][i], output[1][i]))
                        return;
                }
            }
        }
    }
}
