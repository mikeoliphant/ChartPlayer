using System;
using System.Collections.Generic;
using System.Linq;
using AudioPlugSharp;
using UILayout;

namespace ChartPlayer
{
    /// <summary>
    /// ChartPlayer's voice commands (VoiceControl): the ones for playing and for the song list, set up from the settings.
    /// </summary>
    public class SongVoiceControl
    {
        SongPlayerInterface playerInterface;
        SongListDisplay songList;
        ChartPlayerPlugin plugin;

        VoiceControl voiceControl;
        VoiceCommands playerCommands;
        VoiceCommands songListCommands;
        ListeningPopup listeningPopup;

        bool resumeSong = false;

        // What it was last started with (also if that failed: tried again when they change)
        bool isEnabled = false;
        string modelPath = null;
        int sampleRate = 0;

        public SongVoiceControl(SongPlayerInterface playerInterface, SongListDisplay songList)
        {
            this.playerInterface = playerInterface;
            this.songList = songList;

            plugin = ChartPlayerGame.Instance.Plugin;

            voiceControl = new VoiceControl()
            {
                ListeningChanged = ListeningChanged,
                Failed = message => Layout.Current.ShowContinuePopup(message),
                Log = message => Logger.Log("Voice control: " + message)
            };

            listeningPopup = new ListeningPopup(voiceControl);

            InputManager inputManager = Layout.Current.InputManager;

            playerCommands = voiceControl.CreateCommands();
            playerCommands.Add("show songs", ShowSongs);
            playerCommands.Add("pause", playerInterface.Pause);
            // How "pause" is heard when a song's name has the word
            playerCommands.Add("paws", playerInterface.Pause);
            playerCommands.Add("stop", playerInterface.Pause);
            playerCommands.Add("continue", playerInterface.Resume);
            playerCommands.Add("restart", playerInterface.Restart);
            playerCommands.AddMapping(inputManager, "LoopMarkerStart", "loop start");
            playerCommands.AddMapping(inputManager, "LoopMarkerEnd", "loop end");

            songListCommands = voiceControl.CreateCommands();
            songListCommands.Add("close", songList.Close);
            songListCommands.Add("all songs", songList.ShowAllSongs);
            songListCommands.AddMapping(inputManager, "NextPage", "next page");
            songListCommands.AddMapping(inputManager, "PreviousPage", "previous page");
            songListCommands.AddMapping(inputManager, "FirstItem", "first page");
            songListCommands.AddMapping(inputManager, "LastItem", "last page");

            foreach (string column in songList.SongList.ColumnNames)
            {
                songListCommands.Add("sort by " + GetSpokenColumn(column), () => songList.SortBy(column));
            }

            songList.SongsChanged = UpdateSongs;
            songList.TagsChanged = UpdateTags;

            UpdateSongs();
            UpdateTags();
        }

        /// <summary>Does what was said. Before the layout's update.</summary>
        public void Update(float secondsElapsed)
        {
            UpdateRunning();

            UIElement active = Layout.Current.ActiveUIElement;

            if (active == playerInterface)
            {
                voiceControl.ActiveCommands = playerCommands;
            }
            else if (active == songList)
            {
                voiceControl.ActiveCommands = songListCommands;
            }
            else if (!listeningPopup.IsOpen)
            {
                // Another popup (options, a question): it's in the way of any command
                voiceControl.ActiveCommands = null;
            }

            // Choosing a song with nothing playing: there is nothing to mistake for a command
            voiceControl.RequireWakePhrase = (voiceControl.ActiveCommands != songListCommands) || playerInterface.IsPlaying ||
                resumeSong;

            voiceControl.Update(secondsElapsed);
        }

        public void Stop()
        {
            plugin.VoiceInput = null;

            voiceControl.Stop();
        }

        void UpdateRunning()
        {
            SongPlayerSettings settings = plugin.ChartPlayerSaveState.SongPlayerSettings;

            int hostSampleRate = (int)plugin.Host.SampleRate;

            // Not known until the host has started audio
            if ((settings == null) || (hostSampleRate <= 0))
                return;

            plugin.VoiceInputChannel = settings.VoiceInputRight ? 1 : 0;

            if ((settings.VoiceControl == isEnabled) && (settings.VoiceModelPath == modelPath) && (hostSampleRate == sampleRate))
                return;

            isEnabled = settings.VoiceControl;
            modelPath = settings.VoiceModelPath;
            sampleRate = hostSampleRate;

            Stop();

            if (!isEnabled)
                return;

            try
            {
                voiceControl.Start(modelPath, sampleRate);

                plugin.VoiceInput = voiceControl.AudioSource;
            }
            catch (Exception ex)
            {
                Logger.Log("Voice control failed to start: " + ex);

                Layout.Current.ShowContinuePopup("Voice control could not start.\n\n" + ex.Message +
                    "\n\nChoose the speech model's folder in \"Options\", under \"Voice\".");
            }
        }

        // The song waits while listening, and goes on if nothing (or nothing about that) is said
        void ListeningChanged()
        {
            if (voiceControl.IsListening)
            {
                resumeSong = playerInterface.IsPlaying;

                playerInterface.Pause();

                Layout.Current.ShowPopup(listeningPopup, closeOnOutsideClick: true, dimBehind: true);
            }
            else
            {
                Layout.Current.ClosePopup(listeningPopup);

                if (resumeSong)
                    playerInterface.Resume();

                resumeSong = false;
            }
        }

        void ShowSongs()
        {
            playerInterface.Pause();

            playerInterface.ShowSongs();
        }

        // "play" with a title, an artist, or both: what several songs share shows them in the list
        void UpdateSongs()
        {
            Dictionary<string, List<SongIndexEntry>> songsByPhrase = new Dictionary<string, List<SongIndexEntry>>();

            foreach (SongIndexEntry song in songList.InstrumentSongs)
            {
                string title = SpokenText.FromName(song.SongName ?? "");
                string artist = SpokenText.FromName(song.ArtistName ?? "");

                AddSong(songsByPhrase, title, song);
                AddSong(songsByPhrase, artist, song);

                if ((title.Length > 0) && (artist.Length > 0))
                    AddSong(songsByPhrase, title + " by " + artist, song);
            }

            var choices = songsByPhrase.Select(p => ("play " + p.Key, (Action)(() => PlaySongs(p.Key, p.Value)))).ToList();

            playerCommands.SetChoices("songs", choices, allowSimilar: true);
            songListCommands.SetChoices("songs", choices, allowSimilar: true);
        }

        // Exactly as they are, as a mistake could remove another tag
        void UpdateTags()
        {
            List<(string Phrase, Action Action)> playerChoices = new List<(string, Action)>();
            List<(string Phrase, Action Action)> songListChoices = new List<(string, Action)>();

            // Favorites are the usual ones to show
            playerChoices.Add(("show favorites", () => ShowTag("*")));
            songListChoices.Add(("show favorites", () => songList.ShowTag("*")));

            HashSet<string> names = new HashSet<string>();

            // Favorite first: a tag of that name doesn't take its place
            foreach (string tag in songList.AllTags.OrderByDescending(t => t == "*"))
            {
                string name = SpokenText.FromCompoundName(SongListDisplay.GetTagName(tag));

                if ((name.Length == 0) || !names.Add(name))
                    continue;

                playerChoices.Add(("show tag " + name, () => ShowTag(tag)));
                playerChoices.Add(("add tag " + name, () => playerInterface.SetTag(tag, isSet: true)));
                playerChoices.Add(("remove tag " + name, () => playerInterface.SetTag(tag, isSet: false)));

                songListChoices.Add(("show tag " + name, () => songList.ShowTag(tag)));
            }

            playerCommands.SetChoices("tags", playerChoices);
            songListCommands.SetChoices("tags", songListChoices);
        }

        void ShowTag(string tag)
        {
            songList.ShowTag(tag);

            ShowSongs();
        }

        static void AddSong(Dictionary<string, List<SongIndexEntry>> songsByPhrase, string phrase, SongIndexEntry song)
        {
            if (phrase.Length == 0)
                return;

            if (!songsByPhrase.TryGetValue(phrase, out List<SongIndexEntry> songs))
            {
                songs = songsByPhrase[phrase] = new List<SongIndexEntry>();
            }

            // A title can be the artist's name too
            if (!songs.Contains(song))
                songs.Add(song);
        }

        void PlaySongs(string name, List<SongIndexEntry> songs)
        {
            bool inSongList = (voiceControl.ActiveCommands == songListCommands);

            if (songs.Count > 1)
            {
                songList.ShowOnlySongs("\"" + name + "\"", songs);

                if (!inSongList)
                    ShowSongs();

                return;
            }

            if (inSongList)
                songList.Close();

            playerInterface.SetSong(songs[0], songList.CurrentInstrument, null);
        }

        static string GetSpokenColumn(string column)
        {
            switch (column)
            {
                case "Diff":
                    return "difficulty";

                case "Last Play":
                    return "last played";

                default:
                    return column.ToLowerInvariant();
            }
        }
    }

    /// <summary>
    /// Shown while a command is awaited. Escape or a click outside it stops listening.
    /// </summary>
    public class ListeningPopup : Frame, IPopup
    {
        public Action CloseAction { get; set; }
        public bool IsOpen { get; private set; } = false;

        VoiceControl voiceControl;

        public ListeningPopup(VoiceControl voiceControl)
        {
            this.voiceControl = voiceControl;

            SetPopupStyle();

            HorizontalAlignment = EHorizontalAlignment.Center;
            VerticalAlignment = EVerticalAlignment.Center;

            VerticalStack stack = new VerticalStack()
            {
                Padding = new LayoutPadding(20, 12),
                ChildSpacing = 4
            };
            Content = stack;

            stack.Children.Add(new TextBlock("Listening...")
            {
                HorizontalAlignment = EHorizontalAlignment.Center
            });

            stack.Children.Add(new TextBlock("Say a command, or \"play\" and a song or artist")
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                TextColor = Layout.Current.Theme.MutedText,
                TextFont = Layout.Current.Theme.SmallFont
            });
        }

        public void Opened()
        {
            IsOpen = true;
        }

        public void Closed()
        {
            IsOpen = false;

            voiceControl.StopListening();
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            if (inputManager.WasPressed("Cancel"))
                CloseAction?.Invoke();
        }
    }
}
