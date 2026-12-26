using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Serialization;
using UILayout;
using SongFormat;
using AudioPlugSharp;
using System.Numerics;

namespace ChartPlayer
{
    public class SongPlayerInterface : Dock
    {
        public static SongPlayerInterface Instance { get; private set; }

        public const float LoopLeadInSeconds = 0.5f;
        public const float LoopEndPauseSeconds = 0.2f;

        public float LoopMarkerStartSecond { get; set; } = -1;
        public float LoopMarkerEndSecond { get; set; } = -1;

        long loopPauseUntilTimestamp = 0;

        SongListDisplay songList = new SongListDisplay();
        SongIndex songIndex;

        SongPlayer songPlayer;
        SongIndexEntry currentSong;
        ESongInstrumentType currentInstrumentType;
        string currentPartName;
        string currentAudioName;
        SongSectionInterface sectionInterface;
        ImageElement waveFormDisplay;
        WaveFormRenderer waveFormRenderer;
        SongPlayerSettingsInterface settingsInterface;
        SongVoiceControl voiceControl;

        AudioLevelDisplay inputLevelDisplay;
        Frame tunerWrapper;
        TextButton tunerButton;
        TunerInterface tunerInterface;

        SongData songData;
        VocalDisplay vocalText;

        TextBlock songNameText;
        TextBlock songArtistText;
        TextBlock songInstrumentText;

        TextButton speedButton;
        Slider speedSlider;

        Frame tuningInterface;
        TextBlock tuningText;

        TextToggleButton hideNotesButton;

        UIElementWrapper scoreTextWrapper;
        StringBuilderTextBlock scoreText;
        int lastTotalNotes = -1;
        int lastDetectedNotes = -1;

        bool endMenuShown = false;
        EndSongDialog endMenu;

        bool needSeek = false;
        float seekSecs = 0;

        UIElementWrapper playTimeTextWrapper;
        StringBuilderTextBlock playTimeText;

        int currentMinute = 0;
        int currentSecond = 0;

        TextBlock songLengthText;

        Frame bpmInterface;
        StringBuilderTextBlock bpmText;
        float lastBPM = 0;

        int songBPM = 0;

        Slider playTimeSlider;

        ImageToggleButton pauseButton;

        string globalSaveFolder;
        string globalOptionsFile;

        string songBasePath = null;
        VerticalStack topStack;
        VerticalStack bottomVstack;

        public SongPlayerInterface()
        {
            Instance = this;

            globalSaveFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ChartPlayer");
            globalOptionsFile = Path.Combine(globalSaveFolder, "DefaultOptions.xml");

            if (!Directory.Exists(globalSaveFolder))
            {
                try
                {
                    Directory.CreateDirectory(globalSaveFolder);
                }
                catch { }
            }

            if (ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings == null)
            {
                ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings = LoadDefaultOptions();
            }

            if (!string.IsNullOrEmpty(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn))
            {
                songList.SetCurrentInstrument(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.CurrentInstrument);
                songList.SongList.SetSortColumn(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn);
                songList.SetSortDirection(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortReversed);
            }

            ChartPlayerGame.Instance.Scale = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.InterfaceSize;

            if (!string.IsNullOrEmpty(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.DrumMidiMapName))
            {
                try
                {
                    var map = DrumMidiDeviceConfiguration.LoadFromXml(
                        Path.Combine(MidiEditor.ConfigPath, "MidiMaps", ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.DrumMidiMapName + ".xml"));

                    if (map != null)
                        DrumMidiDeviceConfiguration.CurrentMap = map;
                }
                catch { }
            }

            settingsInterface = new SongPlayerSettingsInterface(ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings) { ApplyAction = ApplySettings };

            songBasePath = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongPath;

            songIndex = new SongIndex(songBasePath, forceRescan: false);

            songList.SetSongIndex(songIndex);

            topStack = new VerticalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Top,
                AbsorbAllInput = true
            };
            Children.Add(topStack);

            Dock topDock = new Dock()
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Top
            };
            topStack.Children.Add(topDock);

            waveFormRenderer = new WaveFormRenderer(512, 64);

            waveFormDisplay = new ImageElement(waveFormRenderer.Image)
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
            };
            topDock.Children.Add(waveFormDisplay);

            sectionInterface = new SongSectionInterface()
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Top,
                Padding = new LayoutPadding(0, 5)
            };
            topDock.Children.Add(sectionInterface);

            vocalText = new VocalDisplay()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                Margin = new LayoutPadding(20, 5)
            };
            topStack.Children.Add(vocalText);

            bottomVstack = new VerticalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Padding = 5
            };
            Children.Add(bottomVstack);

            Dock tunerInfoDock = new Dock()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
            };
            bottomVstack.Children.Add(tunerInfoDock);

            tunerWrapper = new Frame
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Visible = false
            };
            tunerInfoDock.Children.Add(tunerWrapper);

            HorizontalStack tunerLevelStack = new HorizontalStack()
            {
                ChildSpacing = 5
            };
            tunerWrapper.Content = tunerLevelStack;

            inputLevelDisplay = new AudioLevelDisplay();
            tunerLevelStack.Children.Add(inputLevelDisplay);

            tunerInterface = new TunerInterface();
            tunerLevelStack.Children.Add(tunerInterface);

            VerticalStack songInfoStack = new VerticalStack()
            {
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.5f),
                Margin = new LayoutPadding(20, 0, 0, 0),
                Padding = new LayoutPadding(10),
                HorizontalAlignment = EHorizontalAlignment.Right,
                VerticalAlignment = EVerticalAlignment.Bottom,
                ChildSpacing = 2,
                AbsorbAllInput = true
            };
            tunerInfoDock.Children.Add(songInfoStack);

            songNameText = new TextBlock();
            songInfoStack.Children.Add(songNameText);

            songArtistText = new TextBlock();
            songInfoStack.Children.Add(songArtistText);

            songInstrumentText = new TextBlock();
            songInfoStack.Children.Add(songInstrumentText);

            HorizontalStack bottomStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
            };
            bottomVstack.Children.Add(bottomStack);

            HorizontalStack bottomHorizontalStack = new HorizontalStack()
            {
                BackgroundColor = UIColor.Black.MultiplyAlpha(0.5f),
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                ChildSpacing = 2,
                AbsorbAllInput = true
            };
            bottomStack.Children.Add(bottomHorizontalStack);

            Frame leftButtonWrapper = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(leftButtonWrapper);

            HorizontalStack leftButtonStack = new HorizontalStack()
            {
                ChildSpacing = 2
            };
            leftButtonWrapper.Content = leftButtonStack;

            TextButton songsButton = new TextButton("Songs")
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = ShowSongs
            };
            leftButtonStack.Children.Add(songsButton);

            TextButton optionsButton = new TextButton("Options")
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = delegate
                {
                    ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

                    if (songPlayer != null)
                    {
                        if (!songPlayer.Paused)
                            TogglePaused();
                    }

                    Layout.Current.ShowPopup(settingsInterface);
                }
            };
            leftButtonStack.Children.Add(optionsButton);

            TextButton helpButton = new TextButton("?")
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = delegate
                {
                    ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

                    // As for Options: the song waits while the help is read
                    if ((songPlayer != null) && !songPlayer.Paused)
                        TogglePaused();

                    Layout.Current.ShowPopup(new HelpDialog(
                        new HelpSection("Playback")
                            .Add("Space, click", "Pause / resume")
                            .Add("Drag", "Scrub")
                            .Add("Left / Right", "Step back / forward")
                            .Add("Wheel", "Step back / forward")
                            .Add("Esc", "Song list"),
                        new HelpSection("Song outline (top)")
                            .Add("Click", "Go to a section")
                            .Add("Shift+click", "Go to that point")
                            .Add("Double-click", "Set loop start / end at cursor"),
                        new HelpSection("Looping")
                            .Add("[", "Loop start (set / clear)")
                            .Add("]", "Loop end (set / clear)"),
                        new HelpSection("Bottom bar")
                            .Add("Speed", "Slow down (same pitch)")
                            .Add("- 0 +", "Transpose (semitones)")
                            .Add("Notes", "Hide notes (guitar, bass)")
                            .Add("Tuner", "Tuner (guitar, bass)")
                            .Add("Score", "Notes hit / played")
                            .Add("Options", "Song folder, display, audio"),
                        new HelpSection("Window")
                            .Add("F11, Alt+Enter", "Fullscreen"),
                        new HelpSection("Voice (say \"check one two\" first)")
                            .Add("Play ...", "A title, an artist, or \"title by artist\"")
                            .Add("Pause / continue", "Pause / resume")
                            .Add("Restart", "Play from the beginning")
                            .Add("Loop start / end", "Set / clear")
                            .Add("Add / remove tag ...", "Tag this song (\"favorite\" too)")
                            .Add("Show tag ...", "Song list, only that tag")
                            .Add("Show songs", "Song list")));
                }
            };
            leftButtonStack.Children.Add(helpButton);

            hideNotesButton = new TextToggleButton("Notes", "Notes")
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = ToggleNotes
            };
            leftButtonStack.Children.Add(hideNotesButton);

            leftButtonStack.Children.Add(tunerButton = new TextButton("Tuner")
            {
                Visible = false,
                ClickAction = delegate ()
                {
                    tunerWrapper.Visible = !tunerWrapper.Visible;
                    UpdateContentLayout();
                }
            });

            leftButtonStack.Children.Add(speedButton = new ("100%")
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = delegate
                {
                    Layout.Current.ShowPopup(new PopupWrapper(speedSlider), new System.Numerics.Vector2(speedButton.ContentBounds.Left, bottomHorizontalStack.ContentBounds.Top));
                }
            });

            // 50% at the bottom to 100% at the top
            speedSlider = new Slider(vertical: true)
            {
                DesiredHeight = 100,
                Value = 1,
                DefaultValue = 1
            };

            speedSlider.ValueChanged = delegate
            {
                SpeedChanged((float)speedSlider.Value);
            };

            tuningInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(tuningInterface);

            HorizontalStack tuningStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            tuningInterface.Content = tuningStack;

            tuningStack.Children.Add(new TextButton("-")
            {
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        SetPitchShift(songPlayer.PitchShiftSemitones - 1);
                    }
                }
            });

            tuningStack.Children.Add(new UIElementWrapper
            {
                Child = tuningText = new TextBlock("0")
                {
                    HorizontalAlignment = EHorizontalAlignment.Center,
                    VerticalAlignment = EVerticalAlignment.Center
                },
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 40
            });

            tuningStack.Children.Add(new TextButton("+")
            {
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        SetPitchShift(songPlayer.PitchShiftSemitones + 1);
                    }
                }
            });

            bpmInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(bpmInterface);

            HorizontalStack bpmStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bpmInterface.Content = bpmStack;

            bpmStack.Children.Add(bpmText = new StringBuilderTextBlock("BPM:")
            {
                DesiredWidth = 170,
                VerticalAlignment = EVerticalAlignment.Center
            });

            Frame scoreInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(scoreInterface);

            HorizontalStack scoreStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 210,
                ChildSpacing = 10
            };
            scoreInterface.Content = scoreStack;

            scoreTextWrapper = new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Center,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            scoreStack.Children.Add(scoreTextWrapper);

            scoreText = new StringBuilderTextBlock("0/0")
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };
            scoreTextWrapper.Child = scoreText;

            Frame playTimeInterface = new Frame
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            bottomHorizontalStack.Children.Add(playTimeInterface);

            HorizontalStack playTimeStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 5
            };
            playTimeInterface.Content = playTimeStack;

            var rewindButton = new ImageButton(Icons.Restart)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = delegate
                {
                    if (songPlayer != null)
                    {
                        songPlayer.SeekTime(0);
                    }
                }
            };

            // More room around the icon than an image button's frame gives, closer to the text buttons
            LayoutPadding transportPadding = new LayoutPadding(10, 6);

            rewindButton.Frame.ContentPadding = transportPadding;
            playTimeStack.Children.Add(rewindButton);

            pauseButton = new ImageToggleButton(Icons.Play, Icons.Pause)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                ClickAction = TogglePaused
            };

            pauseButton.Frame.ContentPadding = transportPadding;
            playTimeStack.Children.Add(pauseButton);

            playTimeTextWrapper = new UIElementWrapper()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                DesiredWidth = 80
            };
            playTimeStack.Children.Add(playTimeTextWrapper);

            playTimeText = new StringBuilderTextBlock("0:00")
            {
                HorizontalAlignment = EHorizontalAlignment.Center,
                VerticalAlignment = EVerticalAlignment.Center,
            };
            playTimeTextWrapper.Child = playTimeText;

            playTimeSlider = new Slider()
            {
                Value = 0,
                DefaultValue = 0
            };

            playTimeSlider.ValueChanged = delegate
            {
                PlayTimeChanged((float)playTimeSlider.Value);
            };

            playTimeStack.Children.Add(playTimeSlider);

            playTimeStack.Children.Add(songLengthText = new TextBlock("0:00") { VerticalAlignment = EVerticalAlignment.Center });

            voiceControl = new SongVoiceControl(this, songList);

            // No song is loaded yet: keep the player chrome hidden until one is chosen
            if (topStack != null) topStack.Visible = false;
            if (bottomVstack != null) bottomVstack.Visible = false;

            ShowSongs();
        }

        public void UpdateVoiceControl(float secondsElapsed)
        {
            voiceControl.Update(secondsElapsed);
        }

        public void ShowSongs()
        {
            if (topStack != null) topStack.Visible = false;
            if (bottomVstack != null) bottomVstack.Visible = false;

            if (songIndex.Songs.Count == 0)
            {
                Logger.Log("No songs found - rescanning");

                RescanSongIndex();
                
                if (songIndex.Songs.Count == 0)
                    ChartPlayerGame.Instance.ShowContinuePopup("No songs found.\n\nMake sure you have configured your Song Path in \"Options\".");

                return;
            }

            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            songList.ResetSongSelection();
            Layout.Current.ShowPopup(songList);
        }

        public void ShowOptions()
        {
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            if (songPlayer != null && !songPlayer.Paused)
            {
                TogglePaused();
            }

            Layout.Current.ShowPopup(settingsInterface);
        }

        void ToggleNotes()
        {
            if ((ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D) != null)
            {
                (ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D).DisplayNotes = !hideNotesButton.IsPressed;
            }
        }

        void PlayTimeChanged(float newPlayPercent)
        {
            if (songPlayer != null)
            {
                SeekTime(songPlayer.SongLengthSeconds * newPlayPercent);
            }
        }

        void SpeedChanged(float newSpeed)
        {
            newSpeed = 0.5f + (newSpeed * 0.5f);

            if (songPlayer != null)
            {
                songPlayer.SetPlaybackSpeed(newSpeed);
            }

            string speedText = (newSpeed * 100).ToString("0") + "%";

            // "100%" and "75%" differ in width, which moves the bar's other controls
            if (speedText != speedButton.Text)
            {
                speedButton.Text = speedText;

                UpdateContentLayout();
            }
        }

        void SetPitchShift(double pitchShift)
        {
            pitchShift = Math.Clamp(pitchShift, -12, 12);

            songPlayer.SetPitchShiftSemitones(pitchShift);

            tuningText.Text = ((int)pitchShift).ToString();
            tuningInterface.UpdateContentLayout();
        }

        // The tuning shift CC last sent (its channel, controller and value for no shift): set back to no shift when the
        // setting is turned off or the CC moves
        (int Channel, int Controller, int NoShiftValue)? sentTuningShift = null;

        // Sends the guitar's shift for the loaded song (none without one) when re-tuning by shifting the guitar
        void UpdateTuningShift()
        {
            ChartPlayerPlugin plugin = ChartPlayerGame.Instance.Plugin;
            SongPlayerSettings settings = plugin.ChartPlayerSaveState.SongPlayerSettings;

            int channel = settings.TuningMidiChannel - 1;
            int controller = settings.TuningMidiCC;

            if (sentTuningShift is { } sent)
            {
                if (!settings.TuningShiftByMidi || (sent.Channel != channel) || (sent.Controller != controller))
                {
                    plugin.SendMidiCC(sent.Channel, sent.Controller, sent.NoShiftValue);

                    sentTuningShift = null;
                }
            }

            if (!settings.TuningShiftByMidi)
                return;

            int semitones = (songPlayer != null) ? songPlayer.GuitarShiftSemitones : 0;

            plugin.SendMidiCC(channel, controller, settings.GetTuningMidiValue(semitones));

            sentTuningShift = (channel, controller, settings.GetTuningMidiValue(0));
        }

        public void RescanSongIndex()
        {
            try
            {
                songIndex = new SongIndex(songBasePath, forceRescan: true);

                songList.SetSongIndex(songIndex);
            }
            catch (Exception ex)
            {
                Logger.Log("Error scanning songs: " + ex.ToString());
            }
        }

        public SongPlayerSettings LoadDefaultOptions()
        {
            SongPlayerSettings settings = null;

            if (File.Exists(globalOptionsFile))
            {
                try
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(SongPlayerSettings));

                    using (Stream inputStream = File.OpenRead(globalOptionsFile))
                    {
                        settings = serializer.Deserialize(inputStream) as SongPlayerSettings;
                    }
                }
                catch
                {

                }
            }

            if (settings == null)
            {
                settings = new SongPlayerSettings();
                settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
                SaveDefaultOptions(settings);
            }
            else
            {
                settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
            }

            return settings;
        }

        public void SaveDefaultOptions(SongPlayerSettings settings)
        {
            settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
            XmlSerializer serializer = new XmlSerializer(typeof(SongPlayerSettings));

            try
            {
                using (Stream outputStream = File.Create(globalOptionsFile))
                {
                    serializer.Serialize(outputStream, settings);
                }
            }
            catch { }
        }

        public void Exit()
        {
            voiceControl?.Stop(); // null if this failed while being made

            if (ChartPlayerGame.Instance.Scene3D != null)
            {
                ChartPlayerGame.Instance.Scene3D.Stop();
                ChartPlayerGame.Instance.Scene3D.Dispose();
                ChartPlayerGame.Instance.Scene3D = null;
            }
        }

        public void ResizeScreen()
        {
        }

        /// <summary>audioName: the SongAudioVersion to play, or null for the default</summary>
        public void SetSong(SongIndexEntry song, ESongInstrumentType instrumentType, string partName, string audioName = null)
        {
            LoadSong(song, instrumentType, partName, audioName, previous: null);
        }

        /// <summary>
        /// Loads the current song again, where it was: for what only takes effect on load (a new sample rate, the
        /// tuning mode, muted stems).
        /// </summary>
        public void ReloadSong()
        {
            if ((currentSong == null) || (songPlayer == null))
                return;

            LoadSong(currentSong, currentInstrumentType, currentPartName, currentAudioName, previous: songPlayer);
        }

        // With a previous player, a reload: its position, pause and pitch shift carry over, and it isn't counted as a play
        void LoadSong(SongIndexEntry song, ESongInstrumentType instrumentType, string partName, string audioName, SongPlayer previous)
        {
            if (topStack != null) topStack.Visible = true;
            if (bottomVstack != null) bottomVstack.Visible = true;

            HideEndSongMenu();

            currentSong = song;
            currentInstrumentType = instrumentType;
            currentPartName = partName;
            currentAudioName = audioName;

            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.CurrentInstrument = songList.CurrentInstrument;
            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortColumn = (songList.SongList.CurrentSortColumn != null) ? songList.SongList.CurrentSortColumn.DisplayName : null;
            ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongListSortReversed = songList.SongList.CurrentSortReverse;

            try
            {
                string songPath = songIndex.GetSongPath(song);

                using (Stream songStream = File.OpenRead(Path.Combine(songPath, "song.json")))
                {
                    songData = JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);
                }

                SongInstrumentPart part = null;

                if (!string.IsNullOrEmpty(partName))
                {
                    part = songData.InstrumentParts.Where(p => p.InstrumentName == partName).FirstOrDefault();
                }
                else
                {
                    part = songData.InstrumentParts.OrderBy(p => p.InstrumentName).Where(p => p.InstrumentType == instrumentType).FirstOrDefault();
                }

                List<SongAudioVersion> audioVersions = SongAudioVersion.GetVersions(songPath, songData, part);

                SongAudioVersion audioVersion = audioVersions.FirstOrDefault(v => v.Name == audioName) ?? SongAudioVersion.GetDefault(audioVersions);

                songPlayer = new SongPlayer();

                songPlayer.BasePath = songIndex.BasePath;
                songPlayer.SetPlaybackSampleRate(ChartPlayerGame.Instance.Plugin.Host.SampleRate);
                SpeedChanged((float)speedSlider.Value);
                songPlayer.SongTuningMode = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.SongTuningMode;
                songPlayer.MutePartStems = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.MutePartStems;
                songPlayer.ShiftGuitar = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings.TuningShiftByMidi;
                SetPitchShift((previous != null) ? previous.PitchShiftSemitones : 0);

                songPlayer.SetSong(songPath, songData, part, audioVersion);

                UpdateTuningShift();

                // Where the previous one was, before the audio thread gets it
                if (previous != null)
                {
                    songPlayer.SeekTime(previous.CurrentSecond);
                    songPlayer.Paused = previous.Paused;
                }

                if (ChartPlayerGame.Instance.Scene3D != null)
                {
                    ChartPlayerGame.Instance.Scene3D.Stop();
                    ChartPlayerGame.Instance.Scene3D.Dispose();
                    ChartPlayerGame.Instance.Scene3D = null;
                }

                //songPlayer.SeekTime(Math.Max(songPlayer.SongInstrumentNotes.Notes[0].TimeOffset - 2, 0));

                ChartPlayerGame.Instance.Plugin.SetSongPlayer(songPlayer);

                sectionInterface.SetSongPlayer(songPlayer);

                vocalText.SongPlayer = songPlayer;
                SongPlayerSettings settings = ChartPlayerGame.Instance.Plugin.ChartPlayerSaveState.SongPlayerSettings;

                if (part.InstrumentType == ESongInstrumentType.Drums)
                {
                    ChartPlayerGame.Instance.Scene3D = new DrumPlayerScene3D(songPlayer);
                    tunerButton.Visible = false;
                }
                else if (part.InstrumentType == ESongInstrumentType.Keys)
                {
                    ChartPlayerGame.Instance.Scene3D = new KeysPlayerScene3D(songPlayer);
                    tunerButton.Visible = false;
                }
                else
                {
                    FretPlayerScene3D fretScene = new FretPlayerScene3D(songPlayer)
                    {
                        DetectSemitoneOffset = (settings.BassUsingGuitar && (part.InstrumentType == ESongInstrumentType.BassGuitar)) ? 12 : 0,
                        DisplayNotes = !hideNotesButton.IsPressed,
                        CapoFret = part.CapoFret
                    };

                    ChartPlayerGame.Instance.Scene3D = fretScene;
                    tunerButton.Visible = true;
                }

                settings.ApplyToScene(ChartPlayerGame.Instance.Scene3D as ChartScene3D);

                if (previous != null)
                {
                    (ChartPlayerGame.Instance.Scene3D as ChartScene3D)?.ResetScore(previous.CurrentSecond);
                }
                else
                {
                    // A new song: the last one's repeat section doesn't apply (a reload keeps it)
                    ClearLoopMarkers();

                    SongStatsEntry stats = songIndex.GetSongStats(song, songList.CurrentInstrument);

                    stats.LastPlayed = DateTime.Now;
                    stats.NumPlays++;

                    songIndex.SaveStats(songList.CurrentInstrument);
                }

                // A new song plays, also when the last one was paused
                pauseButton.SetPressed(songPlayer.Paused);

                songNameText.Text = song.SongName;
                songArtistText.Text = song.ArtistName;
                songInstrumentText.Text = songPlayer.SongInstrumentPart.ToString();

                float lastBeatTime = 0;

                Dictionary<int, int> beatHistogram = new();

                foreach (SongBeat beat in songPlayer.SongStructure.Beats)
                {
                    if (lastBeatTime > 0)
                    {
                        float delta = beat.TimeOffset - lastBeatTime;

                        int currentCount = 0;

                        int bpm = (int)Math.Round((1.0 / delta) * 60);

                        beatHistogram.TryGetValue(bpm, out currentCount);

                        beatHistogram[bpm] = currentCount + 1;
                    }

                    lastBeatTime = beat.TimeOffset;
                }

                songBPM = beatHistogram.OrderByDescending(b => b.Value).FirstOrDefault().Key;

                bpmText.StringBuilder.Clear();
                bpmText.StringBuilder.Append("BPM: ");
                bpmText.StringBuilder.AppendNumber(songBPM);

                // Whole seconds, as the play time: rounding them would make 3:59.6 "3:60"
                int songLengthSeconds = (int)songPlayer.SongLengthSeconds;

                songLengthText.Text = (songLengthSeconds / 60).ToString() + ":" + (songLengthSeconds % 60).ToString("00");

                UpdateContentLayout();

                GC.Collect();
            }
            catch (Exception ex)
            {
                Layout.Current.ShowContinuePopup("Failed to create song player: " + ex.ToString(), null);
            }
        }

        public void ClearLoopMarkers()
        {
            LoopMarkerStartSecond = -1;
            LoopMarkerEndSecond = -1;
            loopPauseUntilTimestamp = 0;
        }

        public float GetLoopLeadInStart()
        {
            return Math.Max(0.0f, LoopMarkerStartSecond - LoopLeadInSeconds);
        }

#if WINDOWS
        [DllImport("kernel32.dll")]
        public static extern uint SetThreadExecutionState(uint esFlags);
        public const uint ES_CONTINUOUS = 0x80000000;
        public const uint ES_SYSTEM_REQUIRED = 0x00000001;
        public const uint ES_DISPLAY_REQUIRED = 0x00000002;
#endif

        Vector2 lastMousePosition;
        int mouseIdleFrames = 0;

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            if (inputManager.WasPressed("PauseGame"))
            {
                TogglePaused();
            }

            if (inputManager.WasClicked("Exit", this))
            {
                ShowExitMenu();
            }

            Vector2 mousePosition = inputManager.MousePosition;

            if (Vector2.Distance(mousePosition, lastMousePosition) > 10)
            {
                mouseIdleFrames = 0;

                ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

                lastMousePosition = mousePosition;
            }
            else if (Layout.Current.ActiveUIElement != this)
            {
                // A popup is open (the song list, which doesn't pause the song, shows the pointer): it keeps the
                // pointer, and the idle time starts again when it closes
                mouseIdleFrames = 0;
            }
            else
            {
                if ((songPlayer != null) && (!songPlayer.Paused))
                {
                    mouseIdleFrames++;

                    if (mouseIdleFrames > 200)
                        ChartPlayerGame.Instance.Plugin.IsMouseVisible = false;
                }
            }

            // Keep the monitor from turning off
#if WINDOWS
            SetThreadExecutionState(ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
#endif

            //vocalText.FontScale = (float)PixGame.Instance.ScreenHeight / 800f;
            if (inputManager.WasPressed("LoopMarkerStart") && (songPlayer != null))
            {
                ToggleLoopStart(songPlayer.CurrentSecond);               
            }
            if (inputManager.WasPressed("LoopMarkerEnd") && (songPlayer != null))
            {
                ToggleLoopEnd(songPlayer.CurrentSecond);
            }
        }

        public void ToggleLoopStart(float second)
        {
            loopPauseUntilTimestamp = 0;
            if (LoopMarkerStartSecond == -1)
            {
                if ((LoopMarkerEndSecond == -1) || (LoopMarkerEndSecond > second))
                {
                    LoopMarkerStartSecond = second;
                }
            }
            else
            {
                LoopMarkerStartSecond = -1;
            }
        }

        public void ToggleLoopEnd(float second)
        {
            if (LoopMarkerEndSecond == -1)
            {
                if ((LoopMarkerStartSecond == -1) || (LoopMarkerStartSecond < second))
                {
                    LoopMarkerEndSecond = second;
                }
            }
            else
            {
                LoopMarkerEndSecond = -1;
            }
        }

        bool didPause = false;
        float startDragSecs = 0;

        public override bool HandleTouch(in Touch touch)
        {
            if (!base.HandleTouch(touch))
            {
                if (songPlayer != null)
                {
                    if (IsTap(touch, this) && !didPause)
                    {
                        TogglePaused();
                    }

                    switch (touch.TouchState)
                    {
                        case ETouchState.Pressed:
                            CaptureTouch(touch);

                            startDragSecs = songPlayer.CurrentSecond;

                            if (!songPlayer.Paused)
                            {
                                TogglePaused();

                                didPause = true;
                            }
                            break;
                        case ETouchState.Moved:
                            float delta = (touch.Position.X - TouchCaptureStartPosition.X) + (touch.Position.Y - TouchCaptureStartPosition.Y);

                            songPlayer.SeekTime(startDragSecs + (delta / 100));

                            break;
                        case ETouchState.Released:
                        case ETouchState.Invalid:
                            didPause = false;
                            ReleaseTouch();
                            break;
                        default:
                            break;
                    }
                }
            }

            return true;
        }

        public void Pause()
        {
            if (songPlayer != null)
            {
                if (!songPlayer.Paused)
                    TogglePaused();
            }
        }

        /// <summary>Whether a song is loaded and not paused.</summary>
        public bool IsPlaying
        {
            get { return (songPlayer != null) && !songPlayer.Paused; }
        }

        public void Resume()
        {
            if ((songPlayer != null) && songPlayer.Paused)
                TogglePaused();
        }

        /// <summary>Adds a tag to the current song, for the instrument it's played on, or removes it.</summary>
        public void SetTag(string tag, bool isSet)
        {
            if (currentSong == null)
                return;

            SongStatsEntry stats = songIndex.GetSongStats(currentSong, currentInstrumentType);

            if (isSet)
                stats.AddTag(tag);
            else
                stats.RemoveTag(tag);

            songIndex.SaveStats(currentInstrumentType);

            songList.UpdateTags();
        }

        /// <summary>Plays the song from the beginning.</summary>
        public void Restart()
        {
            if (songPlayer == null)
                return;

            SeekTime(0);

            Resume();
        }

        public void TogglePaused()
        {
            loopPauseUntilTimestamp = 0;
            if (songPlayer != null)
            {
                songPlayer.Paused = !songPlayer.Paused;
            }

            pauseButton.SetPressed(songPlayer.Paused);
        }

        // The exit menu, shown when Escape is pressed in the song: restart the song from the start, or quit it,
        // coming back to the song list
        void ShowExitMenu()
        {
            Pause();

            List<MenuItem> items = new List<MenuItem>();

            items.Add(new ContextMenuItem()
            {
                Text = "Restart",
                SelectAction = ReplaySong
            });

            items.Add(new ContextMenuItem()
            {
                Text = "Quit",
                SelectAction = QuitSong
            });

            Menu menu = new Menu(items);

            Layout.Current.ShowPopup(menu, ContentBounds.Center);
        }

        // The end menu, shown when the song reaches its end: its score is the final accuracy, and replay restarts
        // the song from the start, quit returns to the song list
        void ShowEndSongMenu()
        {
            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            int totalNotes = (chartScene != null) ? chartScene.NumNotesTotal : 0;
            int detectedNotes = (chartScene != null) ? chartScene.NumNotesDetected : 0;

            // Persist the best (highest accuracy) score for this song/instrument.
            if ((currentSong != null) && (totalNotes > 0))
            {
                try
                {
                    SongStatsEntry stats = songIndex.GetSongStats(currentSong, currentInstrumentType);

                    float currentPercent = (float)detectedNotes / (float)totalNotes;
                    float bestPercent = (stats.BestTotalNotes > 0)
                        ? ((float)stats.BestDetectedNotes / (float)stats.BestTotalNotes)
                        : -1.0f;

                    if (currentPercent > bestPercent)
                    {
                        stats.BestDetectedNotes = detectedNotes;
                        stats.BestTotalNotes = totalNotes;
                        songIndex.SaveStats(currentInstrumentType);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log("Couldn't save best score: " + ex.Message);
                }
            }

            endMenu = new EndSongDialog(detectedNotes, totalNotes, currentSong != null ? currentSong.SongName : null,
                ReplaySong, QuitSong);

            endMenuShown = true;

            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            Layout.Current.ShowPopup(endMenu);
        }

        void HideEndSongMenu()
        {
            if (endMenu != null)
            {
                Layout.Current.ClosePopup(endMenu);
            }

            endMenuShown = false;

            endMenu = null;
        }

        void ReplaySong()
        {
            if (songPlayer != null)
            {
                if (songPlayer.Paused)
                    TogglePaused();

                songPlayer.SeekTime(0);
            }

            HideEndSongMenu();
        }

        void QuitSong()
        {
            HideEndSongMenu();

            Pause();

            // Stop the song's playback and release its resources before returning to the song list
            if (songPlayer != null)
            {
                songPlayer.Paused = true;
            }

            if (ChartPlayerGame.Instance.Scene3D != null)
            {
                ChartPlayerGame.Instance.Scene3D.Stop();
            }

            ShowSongs();
        }

        void ApplySettings(SongPlayerSettings settings)
        {
            // Muted stems and the tuning offset take effect when a song loads: reloaded only if they change for this song
            // (E Standard to None changes nothing for a song in E Standard at A440)
            if ((songPlayer != null) &&
                ((songPlayer.MutePartStems != settings.MutePartStems) ||
                 (songPlayer.GetTuningOffsetSemitones(settings.SongTuningMode) != songPlayer.TuningOffsetSemitones)))
            {
                ReloadSong();
            }
            else
            {
                if (songPlayer != null)
                {
                    songPlayer.SongTuningMode = settings.SongTuningMode;
                    songPlayer.ShiftGuitar = settings.TuningShiftByMidi;
                }

                // Loading a song sends it otherwise
                UpdateTuningShift();
            }

            settings.ApplyToScene(ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            // Check if song path changed
            if (settings.SongPath != songBasePath)
            {
                songBasePath = settings.SongPath;

                songIndex = new SongIndex(songBasePath, forceRescan: false);

                songList.SetSongIndex(songIndex);
            }

            ChartPlayerGame.Instance.Scale = settings.InterfaceSize;
            Layout.Current.UpdateLayout();
        }

        public void SeekTime(float secs)
        {
            seekSecs = secs;
            needSeek = true;
        }

        void DoSeekTime(float secs)
        {
            songPlayer.SeekTime(secs);

            ChartScene3D fretScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            if (fretScene != null)
            {
                fretScene.ResetScore(secs);
            }
        }

        public void CheckLoopMarkers()
        {
            if (LoopMarkerStartSecond == -1 || LoopMarkerEndSecond == -1 || LoopMarkerEndSecond <= LoopMarkerStartSecond)
            {
                loopPauseUntilTimestamp = 0;
                return;
            }

            if (loopPauseUntilTimestamp > 0)
            {
                if (System.Diagnostics.Stopwatch.GetTimestamp() >= loopPauseUntilTimestamp)
                {
                    loopPauseUntilTimestamp = 0;
                    SeekTime(GetLoopLeadInStart());

                    if (songPlayer.Paused)
                    {
                        songPlayer.Paused = false;
                        pauseButton.SetPressed(false);
                    }
                }

                return;
            }

            if (!songPlayer.Paused && songPlayer.CurrentSecond >= LoopMarkerEndSecond)
            {
                songPlayer.Paused = true;
                pauseButton.SetPressed(true);
                loopPauseUntilTimestamp = System.Diagnostics.Stopwatch.GetTimestamp() +
                    (long)(LoopEndPauseSeconds * System.Diagnostics.Stopwatch.Frequency);
            }
        }

        
        List<int> lastStringOffsets;
        float lastA440CentsOffset = float.NaN;
        float lastSemitoneOffset = float.NaN;
        bool lastIsBass;

        public void SyncTunerWithSongPlayer(SongPlayer songPlayer)
        {
            SongInstrumentPart part = songPlayer?.SongInstrumentPart;
            SongData song = songPlayer?.Song;

            if ((part == null) ||
                (song == null) ||
                (part.InstrumentType == ESongInstrumentType.Drums) ||
                (part.InstrumentType == ESongInstrumentType.Keys) ||
                (part.InstrumentType == ESongInstrumentType.Vocals))
            {
                if (!float.IsNaN(lastA440CentsOffset))
                {
                    tunerInterface.ClearSongTuning();
                    lastStringOffsets = null;
                    lastA440CentsOffset = float.NaN;
                    lastSemitoneOffset = float.NaN;
                }
                return;
            }

            List<int> offsets = part.Tuning?.StringSemitoneOffsets;
            bool isBass = ((offsets != null) && (offsets.Count == 4)) ||
                part.InstrumentType.ToString().Contains("Bass", StringComparison.OrdinalIgnoreCase);

            float a440Cents;
            float semitoneOffset;

            if (songPlayer.SongTuningMode == ESongTuningMode.None)
            {
                a440Cents = (float)song.A440CentsOffset;
                semitoneOffset = 0;
            }
            else
            {
                a440Cents = 0;
                semitoneOffset = (float)(
                    songPlayer.PitchShiftSemitones -
                    songPlayer.TuningOffsetSemitones +
                    (song.A440CentsOffset / 100.0));
            }

            bool changed =
                !ReferenceEquals(offsets, lastStringOffsets) ||
                (a440Cents != lastA440CentsOffset) ||
                (semitoneOffset != lastSemitoneOffset) ||
                (isBass != lastIsBass);

            if (changed)
            {
                tunerInterface.SetSongTuning(offsets, a440Cents, semitoneOffset, isBass);
                lastStringOffsets = offsets;
                lastA440CentsOffset = a440Cents;
                lastSemitoneOffset = semitoneOffset;
                lastIsBass = isBass;
            }
        }
        int lastLoadedLoudness = 0;

        protected override void DrawContents()
        {
            if (ChartPlayerGame.Instance.Plugin.SongReloadNeeded)
            {
                ChartPlayerGame.Instance.Plugin.SongReloadNeeded = false;

                ReloadSong();
            }

            if (songPlayer != null)
            {
                if (lastLoadedLoudness != songPlayer.LoadedLoudness)
                {
                    waveFormRenderer.RenderImage(songPlayer.Loudness, songPlayer.LoadedLoudness, (songPlayer.SongRMS > 0) ? songPlayer.SongRMS : 0.25f);

                    lastLoadedLoudness = songPlayer.LoadedLoudness;
                }

                if (needSeek)
                {
                    DoSeekTime(seekSecs);

                    needSeek = false;
                }

                if (songPlayer.FinishedPlaying)
                {
                    if (!songPlayer.Paused)
                    {
                        TogglePaused();

                        songPlayer.SeekTime(0);
                    }

                    if (!endMenuShown)
                    {
                        ShowEndSongMenu();
                    }
                }

                float newSecondFloat = songPlayer.CurrentSecond;

                int newMinute = (int)(newSecondFloat / 60);
                int newSecond = (int)newSecondFloat % 60;

                if ((newMinute != currentMinute) || (newSecond != currentSecond))
                {
                    currentMinute = newMinute;
                    currentSecond = newSecond;

                    playTimeText.StringBuilder.Clear();
                    playTimeText.StringBuilder.AppendNumber(currentMinute);
                    playTimeText.StringBuilder.Append(':');
                    playTimeText.StringBuilder.AppendNumber(currentSecond, 2);

                    // Centered, and digits differ in width
                    playTimeTextWrapper.UpdateContentLayout();
                }

                // Not while the user drags it (the drag seeks)
                if (!playTimeSlider.IsEditing)
                    playTimeSlider.Value = newSecondFloat / songPlayer.SongLengthSeconds;

                CheckLoopMarkers();
            }

            FretPlayerScene3D fretScene = (ChartPlayerGame.Instance.Scene3D as FretPlayerScene3D);

            if ((fretScene != null) && tunerInterface.Visible)
            {
                SyncTunerWithSongPlayer(songPlayer);
                inputLevelDisplay.SetValue(ChartPlayerGame.Instance.Plugin.CurrentInputLevel);
                tunerInterface.UpdateTuner(fretScene.NoteDetector.CurrentPitch);
            }

            ChartScene3D chartScene = (ChartPlayerGame.Instance.Scene3D as ChartScene3D);

            if (chartScene != null)
            {
                int totalNotes = chartScene.NumNotesTotal;
                int detectedNotes = chartScene.NumNotesDetected;

                if ((totalNotes != lastTotalNotes) || (detectedNotes != lastDetectedNotes))
                {
                    lastTotalNotes = totalNotes;
                    lastDetectedNotes = detectedNotes;

                    scoreText.StringBuilder.Clear();
                    scoreText.StringBuilder.AppendNumber(detectedNotes);
                    scoreText.StringBuilder.Append("/");
                    scoreText.StringBuilder.AppendNumber(totalNotes);

                    if (totalNotes > 0)
                    {
                        scoreText.StringBuilder.Append(" (");

                        float percent = (float)detectedNotes / (float)totalNotes;

                        if (percent == 1)
                        {
                            scoreText.StringBuilder.Append("100%)");
                        }
                        else
                        {
                            int evenPercent = (int)(percent * 100);

                            scoreText.StringBuilder.AppendNumber(evenPercent);
                            scoreText.StringBuilder.Append('.');

                            percent -= evenPercent / 100.0f;

                            scoreText.StringBuilder.AppendNumber((int)(percent * 1000));
                            scoreText.StringBuilder.Append("%)");
                        }
                    }

                    scoreTextWrapper.UpdateContentLayout();
                }

                float bpm = chartScene.CurrentBPM * songPlayer.PlaybackSpeed;

                bpm = ((int)(bpm * 10)) / 10.0f;

                if (bpm != lastBPM)
                {
                    bpmText.StringBuilder.Clear();
                    bpmText.StringBuilder.Append("BPM: ");
                    bpmText.StringBuilder.AppendNumber((int)(Math.Round(songBPM * songPlayer.PlaybackSpeed)));
                    bpmText.StringBuilder.Append(" (");
                    bpmText.StringBuilder.AppendNumber((int)bpm);
                    bpmText.StringBuilder.Append('.');
                    bpmText.StringBuilder.AppendNumber((int)((bpm - Math.Floor(bpm)) * 10));
                    bpmText.StringBuilder.Append(')');

                    lastBPM = bpm;

                    bpmInterface.UpdateContentLayout();
                }
            }                      

            base.DrawContents();
        }
    }

    public class SongSectionInterface : Dock
    {
        SongPlayer songPlayer;
        List<float> sectionDensity = new List<float>();
        float maxDensity;
        float endTime;
        List<SongSection> sections;

        public SongSectionInterface()
        {
        }

        public void SetSongPlayer(SongPlayer songPlayer)
        {
            this.songPlayer = songPlayer;

            sectionDensity.Clear();

            sections = songPlayer.SongInstrumentNotes.Sections;

            int minUsefulSections = 3;

            if (sections.Count < minUsefulSections)
            {
                sections = songPlayer.SongStructure.Sections;
            }

            if (sections.Count < minUsefulSections)
            {
                sections = new();
                endTime = songPlayer.SongLengthSeconds;

                return;
            }

            foreach (SongSection section in sections)
            {
                int density = 0;

                switch (songPlayer.SongInstrumentPart.InstrumentType)
                {
                    case ESongInstrumentType.LeadGuitar:
                    case ESongInstrumentType.RhythmGuitar:
                    case ESongInstrumentType.BassGuitar:
                        density = GetDensity(section, songPlayer.SongInstrumentNotes.Notes);
                        break;
                    case ESongInstrumentType.Keys:
                        density = GetDensity(section, songPlayer.SongKeyboardNotes.Notes);
                        break;
                    case ESongInstrumentType.Drums:
                        density = GetDensity(section, songPlayer.SongDrumNotes.Notes);
                        break;
                    case ESongInstrumentType.Vocals:
                        break;
                }

                sectionDensity.Add((float)density / (section.EndTime - section.StartTime));
            }

            maxDensity = sectionDensity.Max();

            endTime = sections.Last().EndTime;
        }

        int GetDensity<T>(SongSection section, IEnumerable<T> notes) where T : struct, ISongEvent
        {
            T? lastNote = null;

            int density = 0;

            var blah = notes.Where(n => ((n.TimeOffset >= section.StartTime) && (n.TimeOffset < section.EndTime))).ToList();

            foreach (var note in notes.Where(n => ((n.TimeOffset >= section.StartTime) && (n.TimeOffset < section.EndTime))))
            {
                if ((note is SongNote songNote) && (lastNote is SongNote lastSongNote))
                {
                    if (songNote.Techniques.HasFlag(ESongNoteTechnique.Chord))
                    {
                        density += (songNote.ChordID != lastSongNote.ChordID) ? 5 : 1;
                    }
                    else
                    {
                        density += (songNote.Fret != lastSongNote.Fret) ? 5 : 1;
                    }
                }
                else if ((note is SongDrumNote drumNote) && (lastNote is SongDrumNote lastDrumNote))
                {
                    density += ((drumNote.KitPiece != lastDrumNote.KitPiece) || (drumNote.Articulation != lastDrumNote.Articulation)) ? 5 : 1;
                }
                else if ((note is SongKeyboardNote keyNote) && (lastNote is SongKeyboardNote lastKeyNote))
                {
                    density += (keyNote.Note == lastKeyNote.Note) ? 5 : 1;
                }

                lastNote = note;
            }

            return density;
        }

        protected override void GetContentSize(out float width, out float height)
        {
            width = Layout.Current.Bounds.Width * .9f;
            height = Layout.Current.Bounds.Height * .1f;
        }

public override bool HandleTouch(in Touch touch)
        {
            if (songPlayer == null)
                return false;

            float time = Math.Clamp(endTime * ((touch.Position.X - ContentBounds.X) / ContentBounds.Width), 0.0f, endTime);

            if (IsDoubleTap(touch, this))
            {
                SongPlayerInterface playerUi = SongPlayerInterface.Instance;

                if (playerUi.LoopMarkerStartSecond == -1)
                {
                    playerUi.LoopMarkerStartSecond = time;
                    playerUi.LoopMarkerEndSecond = -1;
                }
                else if (playerUi.LoopMarkerEndSecond == -1)
                {
                    if (Math.Abs(time - playerUi.LoopMarkerStartSecond) < 0.25f)
                    {
                        playerUi.ClearLoopMarkers();
                    }
                    else if (time < playerUi.LoopMarkerStartSecond)
                    {
                        playerUi.LoopMarkerEndSecond = playerUi.LoopMarkerStartSecond;
                        playerUi.LoopMarkerStartSecond = time;
                        playerUi.SeekTime(playerUi.GetLoopLeadInStart());
                    }
                    else
                    {
                        playerUi.LoopMarkerEndSecond = time;
                        playerUi.SeekTime(playerUi.GetLoopLeadInStart());
                    }
                }
                else
                {
                    // Loop already defined: start a fresh selection at the cursor
                    playerUi.ClearLoopMarkers();
                    playerUi.LoopMarkerStartSecond = time;
                }

                return true;
            }
            else
            {
                if ((touch.TouchState == ETouchState.Pressed) || (touch.TouchState == ETouchState.Moved))
                {
                    if (Layout.Current.InputManager.IsDown("PreciseClick") || (sections.Count == 0))
                    {
                        SongPlayerInterface.Instance.SeekTime(time);
                    }
                    else if (touch.TouchState == ETouchState.Pressed)
                    {
                        foreach (SongSection section in sections)
                        {
                            if ((time >= section.StartTime) && (time < section.EndTime))
                            {
                                SongPlayerInterface.Instance.SeekTime(section.StartTime);

                                break;
                            }
                        }
                    }
                }

                return true;
            }
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            int wheelDelta = inputManager.MouseWheelDelta;

            if (wheelDelta != 0)
            {
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond + (0.2f * Math.Sign(wheelDelta)));
            }

            if (inputManager.WasClicked("FastForward", this))
            {
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond + 0.2f);
            }
            else if (inputManager.WasClicked("Rewind", this))
            {
                SongPlayerInterface.Instance.SeekTime(songPlayer.CurrentSecond - 0.2f);
            }
            
        }

        protected override void DrawContents()
        {
            base.DrawContents();

            if (songPlayer == null)
                return;

            UIColor color = UIColor.Orange;

            UIColor lineColor = UIColor.White;
            lineColor.A = 128;

            UIColor loopMarkerStartColor = UIColor.Green;
            loopMarkerStartColor.A = 128;
            UIColor loopMarkerEndColor = UIColor.Red;
            loopMarkerStartColor.A = 128;
            float currentTime = songPlayer.CurrentSecond;

            for (int i = 0; i < sections.Count; i++)
            {
                SongSection section = sections[i];

                bool isCurrent = (currentTime >= section.StartTime) && (currentTime < section.EndTime);

                if (isCurrent)
                    color.A = 235;
                else
                    color.A = 180;

                float startPercent = section.StartTime / endTime;
                float endPercent = section.EndTime / endTime;

                int startX = (int)(ContentBounds.X + (ContentBounds.Width * startPercent));

                int endX = (int)(ContentBounds.X + (ContentBounds.Width * endPercent));

                float height = ContentBounds.Height * ((float)sectionDensity[i] / (float)maxDensity);

                Layout.Current.GraphicsContext.DrawRectangle(new RectF((int)startX, (int)(ContentBounds.Bottom - (int)height), endX - startX - 2, (int)height), color);
            }

            int playPixel = (int)(((float)currentTime / endTime) * ContentBounds.Width);
            int loopMarkerStartPixel = (int)(((float)SongPlayerInterface.Instance.LoopMarkerStartSecond / endTime) * ContentBounds.Width);
            int loopMarkerEndPixel = (int)(((float)SongPlayerInterface.Instance.LoopMarkerEndSecond / endTime) * ContentBounds.Width);

            Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + playPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), lineColor);

            if (SongPlayerInterface.Instance.LoopMarkerStartSecond != -1)
            {
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + loopMarkerStartPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), loopMarkerStartColor);
            }
            if (SongPlayerInterface.Instance.LoopMarkerEndSecond != -1)
            {
                Layout.Current.GraphicsContext.DrawRectangle(new RectF(ContentBounds.X + loopMarkerEndPixel - 1, (int)ContentBounds.Top, 2, (int)ContentBounds.Height), loopMarkerEndColor);
            }          
        }
    }

    public class WaveFormRenderer
    {
        public UIImage Image { get; private set; }
        EditableImage editImage;
        UIColor drawColor = new UIColor(100, 100, 100);

        public WaveFormRenderer(int imageWidth, int imageHeight)
        {
            Image = new UIImage(imageWidth, imageHeight);
            editImage = new EditableImage(Image);
        }

        public void RenderImage(ReadOnlySpan<float> audioLevelData, int numPoints, float maxRMS)
        {
            editImage.Clear(UIColor.Transparent);

            int halfHeight = editImage.ImageHeight / 2;

            for (int i = 0; i < numPoints; i++)
            {
                int pixels = (int)(audioLevelData[i] * halfHeight * 0.8f / maxRMS);

                editImage.DrawLine(new System.Numerics.Vector2(i, halfHeight - pixels), new System.Numerics.Vector2(i, halfHeight + pixels), drawColor);
            }

            editImage.UpdateImageData();
        }
    }
}
