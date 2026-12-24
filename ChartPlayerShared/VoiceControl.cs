using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using UILayout;

namespace ChartPlayer
{
    // VoiceControl, VoiceCommands, SpeechMapping and SpokenText know nothing about ChartPlayer, only UILayout and
    // SpeechRecognition: they could move to a library of their own when another app wants them.

    /// <summary>
    /// The phrases one screen listens for, and what they do. Made by VoiceControl.CreateCommands, and in use while it is
    /// VoiceControl.ActiveCommands.
    /// </summary>
    public class VoiceCommands
    {
        // The phrases that change together (a grammar each)
        class Group
        {
            public List<(string Phrase, Action Action)> Choices = new List<(string, Action)>();
            public Grammar Grammar;
            public bool AllowSimilar = false;
        }

        const string FixedGroup = "";

        // Measured with 82 spoken song names among 2,188 songs: 60 were heard exactly, 77 found this way, none mistaken for
        // another song (3 of 25 songs that weren't there were)
        const float MinSimilarity = 0.7f;
        const float MinLead = 0.1f;

        VoiceControl voiceControl;
        Dictionary<string, Group> groups = new Dictionary<string, Group>();

        internal VoiceCommands(VoiceControl voiceControl)
        {
            this.voiceControl = voiceControl;
        }

        /// <summary>Does the action when the phrase is heard.</summary>
        public void Add(string phrase, Action action)
        {
            if (!groups.TryGetValue(FixedGroup, out Group group))
            {
                group = groups[FixedGroup] = new Group();
            }

            group.Choices.Add((phrase, action));

            Reload(group);
        }

        /// <summary>Makes the phrase press a named input, like a key mapped to it.</summary>
        public void AddMapping(InputManager inputManager, string inputName, string phrase)
        {
            inputManager.AddMapping(inputName, new SpeechMapping(voiceControl, phrase));

            Add(phrase, null);
        }

        /// <summary>
        /// Sets a group of phrases made from data (such as the songs there are), replacing the group's earlier ones.
        /// </summary>
        /// <param name="allowSimilar">Also find them when they're heard a little differently, as names with words the speech
        /// model doesn't know are. For long phrases, where a mistake does no harm.</param>
        public void SetChoices(string groupName, IEnumerable<(string Phrase, Action Action)> choices, bool allowSimilar = false)
        {
            if (!groups.TryGetValue(groupName, out Group group))
            {
                group = groups[groupName] = new Group();
            }

            group.Choices = choices.ToList();
            group.AllowSimilar = allowSimilar;

            Reload(group);
        }

        internal void Load()
        {
            foreach (Group group in groups.Values)
            {
                Load(group);
            }
        }

        // The engine they were loaded in is gone
        internal void Forget()
        {
            foreach (Group group in groups.Values)
            {
                group.Grammar = null;
            }
        }

        internal void SetEnabled(bool enabled)
        {
            foreach (Group group in groups.Values)
            {
                // Setting it makes the engine build its recognizer again, also when it doesn't change
                if ((group.Grammar != null) && (group.Grammar.Enabled != enabled))
                    group.Grammar.Enabled = enabled;
            }
        }

        // Whether the result is one of these commands, and which
        internal bool Find(RecognitionResult result, out string phrase, out Action action)
        {
            phrase = null;
            action = null;

            foreach (Group group in groups.Values)
            {
                if ((group.Grammar != null) && (group.Grammar == result.Grammar))
                {
                    (phrase, action) = group.Choices[(int)result.Semantics.Value];

                    return true;
                }
            }

            return false;
        }

        // The phrase from data that is most like what was heard, when it isn't quite any of them
        internal bool FindClosest(string text, out string phrase, out Action action)
        {
            phrase = null;
            action = null;

            foreach (Group group in groups.Values)
            {
                if (!group.AllowSimilar)
                    continue;

                List<(string Phrase, Action Action)> choices = group.Choices;

                int closest = SpokenText.FindClosest(text, choices.Select(c => c.Phrase).ToList(), MinSimilarity, MinLead);

                if (closest != -1)
                {
                    (phrase, action) = choices[closest];

                    return true;
                }
            }

            return false;
        }

        void Reload(Group group)
        {
            if (group.Grammar != null)
            {
                voiceControl.Engine.UnloadGrammar(group.Grammar);

                group.Grammar = null;
            }

            Load(group);
        }

        void Load(Group group)
        {
            if ((voiceControl.Engine == null) || (group.Choices.Count == 0))
                return;

            Choices choices = new Choices();

            for (int i = 0; i < group.Choices.Count; i++)
            {
                choices.Add(new SemanticResultValue(group.Choices[i].Phrase, i).ToGrammarBuilder());
            }

            // VoiceControl enables it when it's wanted
            group.Grammar = new Grammar(choices) { Enabled = false };

            voiceControl.Engine.LoadGrammar(group.Grammar);
        }
    }

    /// <summary>
    /// Voice commands: listens for a wake phrase, then for a few seconds for one of the active commands. The audio comes
    /// from AudioSource, which an audio thread writes. Everything else is for the UI thread, where commands are done too
    /// (from Update).
    /// </summary>
    public class VoiceControl : IDisposable
    {
        /// <summary>Said first, so that talking and singing don't do anything.</summary>
        public string WakePhrase { get; set; } = "check one two";

        /// <summary>How long to wait for a command after the wake phrase.</summary>
        public float ListenSeconds { get; set; } = 5;

        /// <summary>Off: commands are heard at any time.</summary>
        public bool RequireWakePhrase { get; set; } = true;

        /// <summary>The commands to listen for now, or null for none.</summary>
        public VoiceCommands ActiveCommands { get; set; } = null;

        /// <summary>The wake phrase was heard, and a command is awaited.</summary>
        public bool IsListening { get; private set; } = false;

        /// <summary>The command heard in this update, or null. For SpeechMapping.</summary>
        public string CurrentPhrase { get; private set; } = null;

        /// <summary>Where the microphone's audio goes, or null while stopped.</summary>
        public SpeechAudioSource AudioSource { get; private set; } = null;

        public bool IsRunning { get { return Engine != null; } }

        /// <summary>Called when IsListening changes: before the command is done, when one was heard.</summary>
        public Action ListeningChanged { get; set; }

        /// <summary>Called with a message for the user when recognition stopped by itself.</summary>
        public Action<string> Failed { get; set; }

        public Action<string> Log { get; set; }

        internal SpeechRecognitionEngine Engine { get; private set; } = null;

        List<VoiceCommands> allCommands = new List<VoiceCommands>();
        Grammar wakeGrammar;
        float listenedSeconds;

        // From the recognizer's thread to Update. Emptied when stopping, so they're always this engine's.
        ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();

        public VoiceCommands CreateCommands()
        {
            VoiceCommands commands = new VoiceCommands(this);

            allCommands.Add(commands);

            return commands;
        }

        /// <summary>
        /// Starts with the Vosk model in the folder, or in a folder in it (as some archives unpack). The model loads in
        /// the background.
        /// </summary>
        /// <exception cref="Exception">It can't start. The message is for the user.</exception>
        public void Start(string modelFolder, int sampleRate)
        {
            Stop();

            string modelPath = FindModel(modelFolder) ??
                throw new DirectoryNotFoundException("There is no speech model in the chosen folder.");

            SpeechRecognitionEngine engine = new SpeechRecognitionEngine(modelPath);

            try
            {
                AudioSource = new SpeechAudioSource(sampleRate);

                engine.SetInputToAudioSource(AudioSource);

                wakeGrammar = new Grammar(new GrammarBuilder(WakePhrase));
                engine.LoadGrammar(wakeGrammar);

                Engine = engine;

                foreach (VoiceCommands commands in allCommands)
                {
                    commands.Load();
                }

                UpdateGrammars();

                engine.SpeechHypothesized += (sender, e) => events.Enqueue(() => HandleHypothesis(e.Result));
                engine.SpeechRecognized += (sender, e) => events.Enqueue(() => HandleResult(e.Result));
                engine.SpeechRecognitionRejected += (sender, e) => events.Enqueue(() => HandleRejected(e.Result));
                engine.RecognizeCompleted += (sender, e) => events.Enqueue(() => HandleCompleted(e));

                engine.RecognizeAsync(RecognizeMode.Multiple);
            }
            catch
            {
                Engine = engine;

                Stop();

                throw;
            }
        }

        public void Stop()
        {
            if (Engine == null)
                return;

            Engine.Dispose();
            Engine = null;

            AudioSource = null;

            events.Clear();

            foreach (VoiceCommands commands in allCommands)
            {
                commands.Forget();
            }

            CurrentPhrase = null;

            StopListening();
        }

        /// <summary>Does what was heard since the last update. Before the layout's own update, which reads the input.</summary>
        public void Update(float secondsElapsed)
        {
            CurrentPhrase = null;

            if (Engine == null)
                return;

            // One command an update, so that SpeechMapping's are all seen
            while ((CurrentPhrase == null) && events.TryDequeue(out Action action))
            {
                action();
            }

            // A command can have stopped it
            if (Engine == null)
                return;

            if (IsListening)
            {
                listenedSeconds += secondsElapsed;

                // Someone still speaking gets to finish, but noise doesn't keep it listening
                float limit = (Engine.AudioState == AudioState.Speech) ? (ListenSeconds * 2) : ListenSeconds;

                if ((listenedSeconds > limit) || (ActiveCommands == null))
                    StopListening();
            }

            UpdateGrammars();
        }

        /// <summary>Goes back to waiting for the wake phrase.</summary>
        public void StopListening()
        {
            if (!IsListening)
                return;

            IsListening = false;

            ListeningChanged?.Invoke();
        }

        public void Dispose()
        {
            Stop();
        }

        bool WantCommands
        {
            get { return IsListening || !RequireWakePhrase; }
        }

        void UpdateGrammars()
        {
            bool wantCommands = WantCommands;
            bool wantWakePhrase = !wantCommands && (ActiveCommands != null);

            if (wakeGrammar.Enabled != wantWakePhrase)
                wakeGrammar.Enabled = wantWakePhrase;

            foreach (VoiceCommands commands in allCommands)
            {
                commands.SetEnabled(wantCommands && (commands == ActiveCommands));
            }
        }

        // The wake phrase counts as soon as it's in the text so far: the final result waits for a pause, and is missed
        // more often with music playing
        void HandleHypothesis(RecognitionResult result)
        {
            if (IsListening || !wakeGrammar.Enabled || !result.Text.Contains(WakePhrase))
                return;

            Log?.Invoke("Heard the wake phrase");

            listenedSeconds = 0;
            IsListening = true;

            ListeningChanged?.Invoke();
        }

        void HandleResult(RecognitionResult result)
        {
            // Not enabled: from before the active commands changed
            if ((ActiveCommands == null) || !result.Grammar.Enabled)
                return;

            if (!ActiveCommands.Find(result, out string phrase, out Action action))
                return;

            DoCommand(result, phrase, action);
        }

        // Not one of the phrases: the recognizer uses their words, but not only in their order
        void HandleRejected(RecognitionResult result)
        {
            if ((ActiveCommands == null) || !WantCommands)
                return;

            if (ActiveCommands.FindClosest(result.Text, out string phrase, out Action action))
                DoCommand(result, phrase, action);
        }

        void DoCommand(RecognitionResult result, string phrase, Action action)
        {
            Log?.Invoke("Heard \"" + result.Text + "\" (confidence " + result.Confidence.ToString("0.00") + "), for \"" + phrase + "\"");

            StopListening();

            CurrentPhrase = phrase;

            action?.Invoke();
        }

        void HandleCompleted(RecognizeCompletedEventArgs e)
        {
            if (e.Error != null)
                Log?.Invoke("Speech recognition failed: " + e.Error);

            Stop();

            Failed?.Invoke("Voice control stopped: speech recognition failed. See the log for details.");
        }

        static string FindModel(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                return null;

            return Directory.GetDirectories(folder).Prepend(folder).FirstOrDefault(IsModel);
        }

        static bool IsModel(string folder)
        {
            return File.Exists(Path.Combine(folder, "am", "final.mdl")) || File.Exists(Path.Combine(folder, "final.mdl"));
        }
    }
}
