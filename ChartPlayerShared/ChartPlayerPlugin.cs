using System;
using System.Collections.Concurrent;
using System.IO;
using System.Speech.AudioFormat;
using AudioPlugSharp;
using AudioPlugSharpUILayout;
using UILayout;
using AudioDsp;

namespace ChartPlayer
{
    /// <summary>
    /// The editor is a UILayout layout (ChartPlayerGame) drawn into the window the CLAP/VST3 adapter provides
    /// (AudioPluginUILayout), rendering on a thread of its own with vsync (the host's UI timer is too coarse).
    /// </summary>
    public class ChartPlayerPlugin : AudioPluginUILayout
    {
        public ChartPlayerSaveState ChartPlayerSaveState { get { return (SaveStateData as ChartPlayerSaveState) ?? new ChartPlayerSaveState(); } }
        public SongPlayer SongPlayer { get; private set; } = null;
        public SampleHistory<float> SampleHistory { get; private set; } = new SampleHistory<float>();
        public IMidiHandler MidiHandler { get; set; } = null;
        public float CurrentInputLevel { get; private set; } = 0;

        /// <summary>The loaded song was decoded for another sample rate: the song player reloads it (and clears this).</summary>
        public volatile bool SongReloadNeeded;

        /// <summary>Where the microphone's audio goes for voice control, or null when it's off.</summary>
        public volatile SpeechAudioSource VoiceInput;

        /// <summary>The input channel the microphone is on: 0 (the guitar's) or 1.</summary>
        public volatile int VoiceInputChannel = 1;

        FloatAudioIOPort stereoInput;
        FloatAudioIOPort stereoOutput;
        AudioPluginParameter pedalParameter;
        // The input level: its power (x squared), rising at once, falling over 100 ms
        readonly EnvelopeFollower<float> levelEnv = new();
        // MIDI CCs from the UI, sent at the start of the next audio block
        readonly ConcurrentQueue<(int Channel, int Controller, int Value)> pendingCCs = new();

        public ChartPlayerPlugin()
        {
            Company = "Nostatic Software";
            Website = "www.nostaticsoftware.com";
            Contact = "contact@nostatic.org";
            PluginName = "ChartPlayer";
            PluginCategory = "Fx";

            // The version this was built as (the plugin project's <Version>, or CI's)
            PluginVersion = typeof(ChartPlayerPlugin).Assembly.GetName().Version.ToString(3);

            // Unique 64bit ID for the plugin
            LegacyPluginID = 0x5DE6625BF8214E2F;

            // Drum kits play ChartPlayer through MIDI note input
            HasMidiInput = true;

            //Logger.ImmediateMode = true;

            EditorWidth = 1024;
            EditorHeight = 720;

            UseEditorRenderThread = true;

            // ChartPlayer is used like an application of its own: its keys (space to pause, ...) win over the
            // host's shortcuts while it has focus
            EditorClaimsAllKeys = true;

            SampleFormatsSupported = EAudioBitsPerSample.Bits32;

            SaveStateData = new ChartPlayerSaveState();
        }

        public override void Initialize()
        {
            base.Initialize();

            InputPorts = new AudioIOPort[]
            {
                stereoInput = new FloatAudioIOPort("Stereo Input", EAudioChannelConfiguration.Stereo),
            };

            OutputPorts = new AudioIOPort[]
            {
                stereoOutput = new FloatAudioIOPort("Stereo Output", EAudioChannelConfiguration.Stereo)
            };

            pedalParameter = new AudioPluginParameter
            {
                ID = "hihat-pedal",
                Name = "HiHat Pedal",
                MinValue = 0,
                MaxValue = 1,
                DefaultValue = 0,
                ValueFormat = "{0:0.0}"
            };

            AddParameter(pedalParameter);
            SetHiHatPedalController(4);
        }

        ChartPlayerGame game;

        // The host may resize the editor window; the layout follows (AudioPluginUILayout.SetEditorSize)
        public override bool CanResizeEditor
        {
            get { return true; }
        }

        protected override GpuLayout CreateEditorLayout()
        {
            Logger.Log("Create editor");

            game = new ChartPlayerGame();
            game.Plugin = this;

            return game;
        }

        protected override UIElement CreateEditorUI()
        {
            // ChartPlayerGame builds its interface when it gets its host (SetHost)
            return game.RootUIElement;
        }

        protected override void EditorOpened()
        {
            isMouseVisible = true;

            // Like the standalone app: open fullscreen if it was fullscreen when last used
            if (ChartPlayerSaveState.IsFullscreen)
                Host.SetEditorFullscreen(true);
        }

        protected override void EditorClosing()
        {
            game = null;
        }

        bool isMouseVisible = true;

        /// <summary>
        /// Cursor visibility over the editor (editor window services; applied by the host on its UI thread).
        /// </summary>
        public bool IsMouseVisible
        {
            get { return isMouseVisible; }
            set
            {
                if (value == isMouseVisible)
                    return;

                isMouseVisible = value;

                Host.SetEditorCursorVisible(value);
            }
        }

        public void Debug(String debugStr)
        {
            Logger.Log(debugStr);
        }

        public override void InitializeProcessing()
        {
            base.InitializeProcessing();

            // A song is decoded for the rate it was loaded at: on a new rate, silence until the song player reloads it
            if ((SongPlayer != null) && (SongPlayer.PlaybackSampleRate != Host.SampleRate))
            {
                SongPlayer = null;

                SongReloadNeeded = true;
            }

            SampleHistory.SetSize((int)Host.SampleRate);

            levelEnv.Init(Host.SampleRate, 0, 100, EnvelopeDetection.Squared);
            levelEnv.Reset();
        }

        public void SetHiHatPedalController(uint controller)
        {
            AddMidiControllerMapping(pedalParameter, (uint)controller);
        }

        public void ToggleFullScreen()
        {
            // The editor window moves out of the DAW into a borderless window covering the monitor, and back (editor
            // window services; the host applies it on its UI thread and resizes the editor)
            bool fullscreen = !Host.IsEditorFullscreen;

            Host.SetEditorFullscreen(fullscreen);

            ChartPlayerSaveState.IsFullscreen = fullscreen;
        }

        public void SetSongPlayer(SongPlayer songPlayer)
        {
            this.SongPlayer = songPlayer;
        }

        /// <summary>Sends a MIDI CC (channel 0 to 15) at the start of the next audio block. From any thread.</summary>
        public void SendMidiCC(int channel, int controller, int value)
        {
            pendingCCs.Enqueue((channel, controller, value));
        }

        public override void HandleNoteOn(int channel, int noteNumber, float velocity, int sampleOffset)
        {
            if (MidiHandler != null)
                MidiHandler.HandleNoteOn(channel, noteNumber, velocity, sampleOffset);
        }

        public override void HandlePolyPressure(int channel, int noteNumber, float pressure, int sampleOffset)
        {
            if (MidiHandler != null)
                MidiHandler.HandlePolyPressure(channel, noteNumber, pressure, sampleOffset);
        }

        public override void Process()
        {
            base.Process();

#if RELEASE
            try
            {
#endif

            var input = stereoInput.GetAudioBuffer(0);

            var left = stereoOutput.GetAudioBuffer(0);
            var right = stereoOutput.GetAudioBuffer(1);

            int currentSample = 0;
            int nextSample = 0;

            CurrentInputLevel = levelEnv.Process(input);

            SampleHistory.CopyFrom(input);

            VoiceInput?.Write(stereoInput.GetAudioBuffer(VoiceInputChannel));

            DrumMidiDeviceConfiguration.CurrentMap.SetHiHatPedalValue((float)pedalParameter.ProcessValue);

            while (pendingCCs.TryDequeue(out var cc))
            {
                Host.SendCC(cc.Channel, cc.Controller, cc.Value, 0);
            }

            do
            {
                nextSample = Host.ProcessEvents();

                if (SongPlayer != null)
                {
                    SongPlayer.ReadSamples(left.Slice(currentSample, nextSample - currentSample), right.Slice(currentSample, nextSample - currentSample));

                    float gain = 0.25f;

                    for (; currentSample < nextSample; currentSample++)
                    {
                        left[currentSample] *= gain;// + input[i];
                        right[currentSample] *= gain;// + input[i];
                    }
                }
            }
            while (nextSample < Host.CurrentAudioBufferSize);

            if (SongPlayer == null)
            {
                left.Clear();
                right.Clear();
            }
#if RELEASE
            }
            catch (Exception ex)
            {
                Logger.Log("Process failed with: " + ex.ToString());
            }
#endif
        }
    }

    public class ChartPlayerSaveState : AudioPluginSaveState
    {
        public bool IsFullscreen { get; set; } = false;
        public SongPlayerSettings SongPlayerSettings { get; set; } = null;

        public ChartPlayerSaveState()
        {
        }
    }
}
