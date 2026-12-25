using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UILayout;
using System.Drawing;
using SongFormat;
using System.Text.RegularExpressions;
using System.IO;
using System.Collections.Concurrent;

namespace ChartPlayer
{

    public class SongListDisplay : VerticalStack, IPopup, IMidiHandler
    {
        public Action CloseAction { get; set; }
        public ESongInstrumentType CurrentInstrument { get; private set; } = ESongInstrumentType.LeadGuitar;

        public MultiColumnItemDisplay<SongIndexEntry> SongList { get; private set; }
        TextBlock songCountText;
        DropDown<string> sortDropdown;
        DropDown<string> sortDirectionDropdown;
        DropDown<string> instrumentSelect;
        DropDown<string> filterSelect;
        DropDown<string> tuningSelect;
        DropDown<string> tagSelect;

        SongIndexEntry selectedSong;
        HorizontalStack songSelectionArea;
        Frame songDetailsPanel;
        VerticalStack songDetailsContent;

        SongIndex songIndex;
        List<SongIndexEntry> allSongs;
        List<SongIndexEntry> currentSongs;
        ItemDisplayColum<SongIndexEntry> tuningColumn;
        HorizontalStack songDisplayStack;
        BackgroundImage albumImage;
        TextBlock songTitleText;
        TextBlock songArtistText;
        TextBlock songAlbumText;
        TextBlock songBestScoreText;
        TextToggleButton songFavoriteButton;
        HorizontalStack tagStack;
        HorizontalStack arrangementStack;
        DialogInputStack headerInputStack;
        TextBox searchBox;
        string currentSearchText = "";
        string currentFilterMode = "All";
        string currentTagMode = "All";
        string currentTuning = null;
        Frame bottomInterface;
        bool filterByInstrument = true;
        Dictionary<string, UIImage> albumImageCache = new Dictionary<string, UIImage>();
        TunerInterface songTuner;
        AudioLevelDisplay songListInputLevelDisplay;
        Frame tunerCorner;
        DateTime lastTunerUpdate = DateTime.MinValue;
        bool ShowSongTuner(SongIndexEntry song)
        {
            bool isBass = (CurrentInstrument == ESongInstrumentType.BassGuitar);
            bool isTunable = isBass ||
                (CurrentInstrument == ESongInstrumentType.LeadGuitar) ||
                (CurrentInstrument == ESongInstrumentType.RhythmGuitar);

            if (!isTunable)
            {
                if (tunerCorner != null)
                    tunerCorner.Visible = false;
                return false;
            }

            SongData data = songIndex.GetSongData(song);
            SongInstrumentPart part = data?.InstrumentParts?
                .FirstOrDefault(p => p.InstrumentType == CurrentInstrument);

            if (part?.Tuning == null)
            {
                if (tunerCorner != null)
                    tunerCorner.Visible = false;
                return false;
            }

            if (songTuner == null)
            {
                songTuner = new TunerInterface();
                songListInputLevelDisplay = new AudioLevelDisplay
                {
                    DesiredWidth = 20,
                    DesiredHeight = 218
                };
                HorizontalStack tunerLevelStack = new HorizontalStack
                {
                    ChildSpacing = 5,
                    VerticalAlignment = EVerticalAlignment.Center
                };
                tunerLevelStack.Children.Add(songListInputLevelDisplay);
                tunerLevelStack.Children.Add(songTuner);
                tunerCorner = new Frame
                {
                    HorizontalAlignment = EHorizontalAlignment.Center,
                    VerticalAlignment = EVerticalAlignment.Center,
                    Padding = new LayoutPadding(8),
                    Content = tunerLevelStack
                };
            }

            tunerCorner.Visible = true;

            lastTunerUpdate = DateTime.MinValue;
            songTuner.SetSongTuning(
                part.Tuning.StringSemitoneOffsets,
                (float)data.A440CentsOffset,
                userSemitoneOffset: 0,
                isBass: isBass);
            return true;
        }

        void CloseSongTuner()
        {
            StopPreviewDetector();
            if (songTuner != null)
            {
                songTuner = null;
            }
        }

        NoteDetector previewNoteDetector;
        public static NoteDetector SongListNoteDetector { get; private set; }
        Thread previewDetectThread;

        void EnsureSongListDetector(bool isBass)
        {
            if (FretPlayerScene3D.ActiveNoteDetector != null)
                return;

            if (SongListNoteDetector == null)
            {
                var detector = new NoteDetector((int)ChartPlayerGame.Instance.Plugin.Host.SampleRate)
                {
                    MaxFrequency = isBass ? 330 : 2637
                };
                SongListNoteDetector = detector;
                previewDetectThread = new Thread(new ThreadStart(detector.Run))
                {
                    Name = "SongListNoteDetect"
                };
                previewDetectThread.Start();
            }

            SongListNoteDetector.MaxFrequency = isBass ? 330 : 2637;
        }

        void RefreshTuningDropdown(List<SongIndexEntry> _songs)
        {
            if (tuningSelect == null)
                return;

            List<(string, string)> tuningItems = new List<(string, string)>
            {
                ("All Tunings", "All")
            };

            foreach (string tuning in GetAvailableTunings(_songs))
            {
                tuningItems.Add((tuning, tuning));
            }

            int selectedIndex = 0;
            if (!string.IsNullOrEmpty(currentTuning))
            {
                int match = tuningItems.FindIndex(item =>
                    string.Equals(item.Item2, currentTuning, StringComparison.OrdinalIgnoreCase));

                if (match >= 0)
                    selectedIndex = match;
                else
                    currentTuning = null;
            }

            tuningSelect.SetItems(tuningItems, selectedIndex);
        }

        float GetCurrentPitchHz(bool isBass)
        {
            NoteDetector detector = FretPlayerScene3D.ActiveNoteDetector ?? SongListNoteDetector;
            if (detector == null)
            {
                EnsureSongListDetector(isBass);
                detector = SongListNoteDetector;
            }

            if (detector == null)
                return 0f;

            detector.MaxFrequency = isBass ? 330 : 2637;
            return detector.CurrentPitch;
        }


        void StopPreviewDetector()
        {
            NoteDetector detector = SongListNoteDetector;
            SongListNoteDetector = null;

            if (detector != null)
            {
                detector.Stop();
            }
            if (previewNoteDetector != null)
            {
                previewNoteDetector.Stop();
                previewDetectThread?.Join();
                previewNoteDetector = null;
                previewDetectThread = null;
            }
        }


        public SongListDisplay()
        {
            HorizontalAlignment = EHorizontalAlignment.Stretch;
            VerticalAlignment = EVerticalAlignment.Stretch;

            HorizontalStack header = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Top,
                DesiredHeight = 42,
                Padding = new LayoutPadding(12, 6),
                ChildSpacing = 10,
                BackgroundColor = ChartPlayerGame.PanelBackgroundColorDarkest
            };
            Children.Add(header);

            HorizontalStack buttonStack = new HorizontalStack
            {
                VerticalAlignment = EVerticalAlignment.Center,
                Padding = new LayoutPadding(0, 5),
                ChildSpacing = 2
            };

            headerInputStack = new DialogInputStack(this, buttonStack);
            
            headerInputStack.AddInput(new DialogInput { Text = "ReScan", Action = delegate { SongPlayerInterface.Instance.RescanSongIndex(); } });
            headerInputStack.AddInput(new DialogInput { Text = "Options", Action = delegate { SongPlayerInterface.Instance.ShowOptions(); } });
            headerInputStack.AddInput(new DialogInput
            {
                Text = "?",
                Action = delegate
                {
                    Layout.Current.ShowPopup(new HelpDialog(
                        new HelpSection("Choosing a song")
                            .Add("Click", "Select (again to play)")
                            .Add("Enter", "Play")
                            .Add("Play", "Play that arrangement")
                            .Add("Lead ... Keys", "Songs for that instrument")
                            .Add("ReScan", "Find new songs"),
                        new HelpSection("Moving through the list")
                            .Add("Drag, wheel", "Scroll")
                            .Add("Up / Down", "Previous / next")
                            .Add("PgUp / PgDn", "Page up / down")
                            .Add("Home / End", "First / last")
                            .Add("Tom 1 / Tom 2", "Page up / down (drums)")
                            .Add("Column title", "Sort (again to reverse)"),
                        new HelpSection("Columns")
                            .Add("Parts", "Instruments in the song")
                            .Add("Diff, Plays", "For this instrument")
                            .Add("Tuning", "C2: capo 2. *: not A440"),
                        new HelpSection("Favorites and tags")
                            .Add("* or Shift+8", "Favorite on / off")
                            .Add("+Tag", "Add a tag")
                            .Add("Tag", "Click to remove")
                            .Add("Filter", "Favorites or a tag only")
                            .Add("Instrument", "This instrument's tags, or all")));
                }
            });
            header.Children.Add(buttonStack);

            header.Children.Add(new TextBlock("Songs")
            {
                VerticalAlignment = EVerticalAlignment.Center,
                TextColor = ChartPlayerGame.PanelForegroundColor
            });
            header.Children.Add(songCountText = new TextBlock("0 songs")
            {
                VerticalAlignment = EVerticalAlignment.Center,
                TextColor = new UIColor(160, 170, 190)
            });
            header.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            header.Children.Add(sortDropdown = CreateSortDropdown());
            header.Children.Add(sortDirectionDropdown = CreateSortDirectionDropdown());

            SongList = new MultiColumnItemDisplay<SongIndexEntry>(ChartPlayerGame.PanelBackgroundColorDark);

            songSelectionArea = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            Children.Add(songSelectionArea);

            SongList.HorizontalAlignment = EHorizontalAlignment.Stretch;
            SongList.VerticalAlignment = EVerticalAlignment.Stretch;
            songSelectionArea.Children.Add(SongList);

            songDetailsContent = new VerticalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                Padding = new LayoutPadding(20),
                ChildSpacing = 8
            };
            songDetailsPanel = new Frame
            {
                DesiredWidth = Layout.Current.Bounds.Width * 0.45f,
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                BackgroundColor = ChartPlayerGame.PanelBackgroundColorDark,
                Visible = false,
                Content = songDetailsContent
            };
            songSelectionArea.Children.Add(songDetailsPanel);

            SongList.ListDisplay.SelectAction = SongSelected;

            ItemDisplayColum<SongIndexEntry> titleColumn = new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Album - Song",
                PropertyName = "SongName",
                ValueFunc = delegate (SongIndexEntry entry)
                {
                    return string.IsNullOrWhiteSpace(entry.AlbumName) ? entry.SongName : entry.AlbumName + " - " + entry.SongName;
                },
                SortValueFunc = delegate (SongIndexEntry entry) { return entry.SongName ?? ""; }
            };
            ItemDisplayColum<SongIndexEntry> artistColumn = new ItemDisplayColum<SongIndexEntry> { DisplayName = "Artist", PropertyName = "ArtistName", SecondarySortColumn = titleColumn };

            SongList.AddColumn(titleColumn);
            SongList.AddColumn(artistColumn);
            SongList.AddColumn(new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Parts",
                PropertyName = "Arrangements",
                RequestedDisplayWidth = 80,
                SecondarySortColumn = artistColumn
            });
            SongList.AddColumn(new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Length",
                ValueFunc = delegate (SongIndexEntry entry) { return TimeSpan.FromSeconds(entry.LengthSeconds).ToString("m\\:ss"); },
                SortValueFunc = delegate (SongIndexEntry entry) { return entry.LengthSeconds; },
                RequestedDisplayWidth = 60,
                SecondarySortColumn = artistColumn
            });
            SongList.AddColumn(new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Plays",
                ValueFunc = delegate (SongIndexEntry entry) { return (entry.Stats[(int)CurrentInstrument] == null) ? 0 : entry.Stats[(int)CurrentInstrument].NumPlays; },
                RequestedDisplayWidth = 50,
                StartReversed = true,
                SecondarySortColumn = artistColumn
            });
            SongList.AddColumn(new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Favorite",
                ValueFunc = delegate (SongIndexEntry entry) { return entry.HasTag("*", CurrentInstrument) ? "♥" : ""; },
                RequestedDisplayWidth = 45,
                SecondarySortColumn = artistColumn
            });
            SongList.AddColumn(new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Last Play",
                ValueFunc = delegate (SongIndexEntry entry) { return (entry.Stats[(int)CurrentInstrument] == null) ? "" : GetDayString(entry.Stats[(int)CurrentInstrument].LastPlayed); },
                SortValueFunc = delegate (SongIndexEntry entry) { return (entry.Stats[(int)CurrentInstrument] == null) ? DateTime.MinValue : entry.Stats[(int)CurrentInstrument].LastPlayed; },
                RequestedDisplayWidth = 90,
                StartReversed = true,
                SecondarySortColumn = artistColumn
            });

            float width = 0;
            float height = 0;

            SongList.ListDisplay.Font.SpriteFont.MeasureString("EbEbEbEbEbEb C8", out width, out height);
            SongList.AddColumn(tuningColumn = new ItemDisplayColum<SongIndexEntry>
            {
                DisplayName = "Tuning",
                PropertyName = "LeadGuitarTuning",
                RequestedDisplayWidth = width,
                SecondarySortColumn = artistColumn
            });

            SongList.ShowColumnHeaders = false;
            SongList.ListDisplay.FontScale = 2.8f;
            SongList.ListDisplay.ItemDisplayAction = DrawSongCard;

            bottomInterface = new Frame
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            SongList.BottomDock.Children.Add(bottomInterface);

            HorizontalStack bottomStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            bottomInterface.Content = bottomStack;

            songDisplayStack = new HorizontalStack()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                ChildSpacing = 10,
                Visible = false
            };
            bottomStack.Children.Add(songDisplayStack);

            albumImage = new BackgroundImage
            {
                DesiredWidth = 192,
                DesiredHeight = 192
            };
            songDisplayStack.Children.Add(albumImage);

            VerticalStack songInfoStack = new VerticalStack()
            {
                DesiredWidth = 400,
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            songDisplayStack.Children.Add(songInfoStack);

            songInfoStack.Children.Add(songTitleText = new TextBlock());
            songInfoStack.Children.Add(songArtistText = new TextBlock());
            songInfoStack.Children.Add(songAlbumText = new TextBlock());
            songInfoStack.Children.Add(songBestScoreText = new TextBlock());

            HorizontalStack favoriteStack = new HorizontalStack()
            {
                ChildSpacing = 2
            };
            songInfoStack.Children.Add(favoriteStack);

            favoriteStack.Children.Add(new TextBlock("Favorite:")
            {
                VerticalAlignment = EVerticalAlignment.Center
            });
            favoriteStack.Children.Add(songFavoriteButton = new TextToggleButton("Yes", "No")
            {
                VerticalAlignment = EVerticalAlignment.Center
            });

            tagStack = new HorizontalStack()
            {
                ChildSpacing = 2
            };
            songInfoStack.Children.Add(tagStack);

            songInfoStack.Children.Add(new UIElement { VerticalAlignment = EVerticalAlignment.Stretch });

            arrangementStack = new HorizontalStack { ChildSpacing = 2 };
            songInfoStack.Children.Add(arrangementStack);

            // Bottom bar (mockup): instrument select, search, filter select, tuning select, tag select
            HorizontalStack bottomBar = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Center,
                ChildSpacing = 6
            };
            bottomStack.Children.Add(bottomBar);

            // Instrument select: All Instruments, Guitar, Rhythm, Bass, Drums, Keys, Vocals
            instrumentSelect = new DropDown<string>();
            List<(string, string)> instrumentItems = new List<(string, string)>
            {
                ("All Instruments", "All"),
                ("Guitar", "Guitar"),
                ("Rhythm", "Rhythm"),
                ("Bass", "Bass"),
                ("Drums", "Drums"),
                ("Keys", "Keys"),
                ("Vocals", "Vocals")
            };
            instrumentSelect.SetItems(instrumentItems, 0);
            instrumentSelect.SelectAction = delegate
            {
                string value = instrumentSelect.Value;

                if (value == "All")
                {
                    filterByInstrument = false;
                }
                else
                {
                    switch (value)
                    {
                        case "Guitar": CurrentInstrument = ESongInstrumentType.LeadGuitar; break;
                        case "Rhythm": CurrentInstrument = ESongInstrumentType.RhythmGuitar; break;
                        case "Bass": CurrentInstrument = ESongInstrumentType.BassGuitar; break;
                        case "Drums": CurrentInstrument = ESongInstrumentType.Drums; break;
                        case "Keys": CurrentInstrument = ESongInstrumentType.Keys; break;
                        case "Vocals": CurrentInstrument = ESongInstrumentType.Vocals; break;
                    }

                    filterByInstrument = true;
                }

                SetCurrentSongs();
            };
            bottomBar.Children.Add(instrumentSelect);

            searchBox = new TextBox(64)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                DesiredWidth = 140
            };
            bottomBar.Children.Add(searchBox);

            // Filter select: All, Favorites, Song, Artist, Album
            filterSelect = new DropDown<string>();
            List<(string, string)> filterItems = new List<(string, string)>
            {
                ("All", "All"),
                ("Favorites", "Favorites"),
                ("Song", "Song"),
                ("Artist", "Artist"),
                ("Album", "Album")
            };
            filterSelect.SetItems(filterItems, 0);
            filterSelect.SelectAction = delegate
            {
                currentFilterMode = filterSelect.Value;
                SetCurrentSongs();
            };
            bottomBar.Children.Add(filterSelect);

            // Tuning select: All Tunings, plus each tuning found in the songs
            tuningSelect = new DropDown<string>();
            List<(string, string)> tuningItems = new List<(string, string)> { ("All Tunings", "All") };
            foreach (string tuning in GetAvailableTunings(allSongs))
                tuningItems.Add((tuning, tuning));
            tuningSelect.SetItems(tuningItems, 0);
            tuningSelect.SelectAction = delegate
            {
                currentTuning = (tuningSelect.Value == "All") ? null : tuningSelect.Value;
                SetCurrentSongs();
            };
            bottomBar.Children.Add(tuningSelect);

            tagSelect = new DropDown<string>();
            RefreshTagDropdown();
            tagSelect.SelectAction = delegate
            {
                currentTagMode = tagSelect.Value;
                SetCurrentSongs();
            };
            bottomBar.Children.Add(tagSelect);

            SongList.SetSortColumn("Last Play");

            CloseAction = Close;
        }

        IMidiHandler midiHandlerBak = null;

        public virtual void Opened()
        {
            CloseSongDetails();
            midiHandlerBak = ChartPlayerGame.Instance.Plugin.MidiHandler;

            ChartPlayerGame.Instance.Plugin.MidiHandler = this;
        }

        public void Close()
        {
            ChartPlayerGame.Instance.Plugin.MidiHandler = midiHandlerBak;

            CloseSongTuner();
            Layout.Current.ClosePopup(this);
        }

        public void HandleNoteOn(int channel, int noteNumber, float velocity, int sampleOffset)
        {
            DrumHit? hit = DrumMidiDeviceConfiguration.CurrentMap.HandleNoteOn(channel, noteNumber, velocity, sampleOffset, isLive: true);

            if (hit != null)
            {
                DrumUIMapping.AddHit(hit.Value.Voice);
            }
        }

        public void HandlePolyPressure(int channel, int noteNumber, float pressure, int sampleOffset)
        {
            DrumHit? hit = DrumMidiDeviceConfiguration.CurrentMap.HandlePolyPressure(channel, noteNumber, pressure, sampleOffset, isLive: true);

            if (hit != null)
            {
                DrumUIMapping.AddHit(hit.Value.Voice);
            }
        }

        public override bool HandleTouch(in Touch touch)
        {
            if (base.HandleTouch(touch))
                return true;

            if ((touch.TouchState == ETouchState.Pressed) && !ContentBounds.Contains(touch.Position))
            {
                CloseAction?.Invoke();
            }

            return true;
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            if (inputManager.WasPressed("Exit"))
            {
                CloseAction?.Invoke();
                return;
            }

            if (searchBox != null)
            {
                string searchText = searchBox.GetText();

                if (searchText != currentSearchText)
                {
                    currentSearchText = searchText;

                    SetCurrentSongs();
                }
            }

            if (selectedSong != null)
            {
                if (inputManager.WasClicked("ToggleFavorite", this))
                {
                    SongStatsEntry stats = songIndex.GetSongStats(selectedSong, CurrentInstrument);

                    songFavoriteButton.Toggle();

                    if (songFavoriteButton.IsPressed)
                        selectedSong.Stats[(int)CurrentInstrument].AddTag("*");
                    else
                        selectedSong.Stats[(int)CurrentInstrument].RemoveTag("*");

                    UpdateSelectedSongDisplay();

                    songIndex.SaveStats(CurrentInstrument);
                }

                if (inputManager.WasClicked("PlayCurrent", this))
                {
                    Play();
                }
            }

            DrumUIMapping.ClearHits();
        }

        public void SetSongIndex(SongIndex songIndex)
        {
            this.songIndex = songIndex;

            this.allSongs = songIndex.Songs;

            RefreshTagDropdown();

            SetCurrentSongs();

            // UpdateTagFilter();
        }

        void SetCurrentSongs()
        {
            SongIndexEntry topSong = null;

            if ((allSongs == null) || (allSongs.Count == 0))
            {
                if (songCountText != null)
                    songCountText.Text = "0 songs";

                SongList.SetItems(allSongs);

                return;
            }

            IEnumerable<SongIndexEntry> songs = allSongs;

            int topIdx = SongList.ListDisplay.CurrentTopItemIndex;
            if (currentSongs != null && topIdx >= 0 && topIdx < currentSongs.Count)
                topSong = currentSongs[topIdx];

            if (filterByInstrument)
            {
                switch (CurrentInstrument)
                {
                    case ESongInstrumentType.LeadGuitar:
                        songs = songs.Where(s => s.Arrangements.Contains('L'));
                        break;
                    case ESongInstrumentType.RhythmGuitar:
                        songs = songs.Where(s => s.Arrangements.Contains('R'));
                        break;
                    case ESongInstrumentType.BassGuitar:
                        songs = songs.Where(s => s.Arrangements.Contains('B'));
                        break;
                    case ESongInstrumentType.Drums:
                        songs = songs.Where(s => s.Arrangements.Contains('D'));
                        break;
                    case ESongInstrumentType.Keys:
                        songs = songs.Where(s => s.Arrangements.Contains('K'));
                        break;
                    case ESongInstrumentType.Vocals:
                        songs = songs.Where(s => s.Arrangements.Contains('V'));
                        break;
                    default:
                        break;
                }
            }

            if (!string.IsNullOrWhiteSpace(currentSearchText))
            {
                string query = currentSearchText.Trim();

                string searchField = "All";

                if (currentFilterMode == "Song")
                    searchField = "Song";
                else if (currentFilterMode == "Artist")
                    searchField = "Artist";
                else if (currentFilterMode == "Album")
                    searchField = "Album";

                songs = songs.Where(s => MatchesSearch(s, query, searchField));
            }

            if (currentFilterMode == "Favorites")
            {
                songs = songs.Where(s => s.HasTag("*", CurrentInstrument));
            }

            switch (currentTagMode)
            {
                case "All":
                    break;
                default:
                    songs = songs.Where(s => s.HasTag(currentTagMode, CurrentInstrument));
                    break;
            }

            // before tunning is filtered out
            RefreshTuningDropdown(songs.ToList());

            if (currentTuning != null)
            {
                songs = songs.Where(s => GetSongTuning(s) == currentTuning);
            }

            currentSongs = songs.ToList();

            if (songCountText != null)
                songCountText.Text = currentSongs.Count + " / " + allSongs.Count + " songs";

            SongList.SetItems(currentSongs);

            SongList.Sort();
            

            int songIndex = -1;

            if (selectedSong != null)
            {
                songIndex = SongList.GetIndexOf(selectedSong);
            }

            if (songIndex != -1)
            {
                SongList.ListDisplay.SetTopItem(songIndex);
                SongList.ListDisplay.LastSelectedItem = songIndex;
            }
            else
            {
                if (topSong != null)
                {
                    int topIndex = SongList.GetIndexOf(topSong);

                    SongList.ListDisplay.SetTopItem(topIndex);

                    SongList.ListDisplay.LastSelectedItem = -1;
                }
            }

            if (selectedSong != null)
                UpdateSelectedSongDisplay();
        }

        public void SetCurrentInstrument(ESongInstrumentType type)
        {
            CurrentInstrument = type;

            tuningColumn.PropertyName = type.ToString() + "Tuning";

            if (typeof(SongIndexEntry).GetProperty(tuningColumn.PropertyName) == null)
            {
                tuningColumn.PropertyName = "LeadGuitarTuning";
            }

            filterByInstrument = true;

            SetCurrentSongs();
        }

        void AddSortOption(List<MenuItem> options, string label, string columnName)
        {
            options.Add(new ContextMenuItem
            {
                Text = label,
                AfterCloseAction = delegate
                {
                    SongList.SetSortColumn(columnName);
                    SongList.Sort();
                }
            });
        }

        void DrawSongCard(int index, SongIndexEntry song, float x, float y)
        {
            UITheme theme = Layout.Current.Theme;
            float scale = 0.9f;
            float coverSize = 48;
            float textX = x + coverSize + 12;
            float lineHeight = 17;
            float textWidth = SongList.ListDisplay.ContentBounds.Width - coverSize - 72;
            float rowHeight = SongList.ListDisplay.Font.SpriteFont.LineSpacing * SongList.ListDisplay.FontScale;

            UIColor cardColor = (index == SongList.ListDisplay.LastSelectedItem)
                ? ChartPlayerGame.PanelBackgroundColorLight
                : ChartPlayerGame.PanelBackgroundColor;
            Layout.Current.GraphicsContext.DrawRectangle(
                new RectF(x, y, SongList.ListDisplay.ContentBounds.Width - 4, rowHeight - 3), cardColor);

            Layout.Current.GraphicsContext.DrawRectangle(
                new RectF(x + 2, y + 2, coverSize, coverSize), ChartPlayerGame.PanelBackgroundColorLight);

            UIImage albumImg = GetAlbumImageForSong(song);

            if (albumImg != null)
            {
                float imgScale = coverSize / (float)Math.Max(1, albumImg.Width);
                Layout.Current.GraphicsContext.DrawImage(albumImg, x + 2, y + 2,
                    new Rectangle(0, 0, albumImg.Width, albumImg.Height),
                    UIColor.White, imgScale);
            }
            else
            {
                string initial = string.IsNullOrEmpty(song.SongName) ? "\u266a" : song.SongName.Substring(0, 1).ToUpperInvariant();
                Layout.Current.GraphicsContext.DrawText(initial, SongList.ListDisplay.Font,
                    (int)(x + 19), (int)(y + 15), theme.Text, 1.2f);
            }

            string title = string.IsNullOrWhiteSpace(song.AlbumName)
                ? (song.SongName ?? "Unknown song")
                : song.AlbumName + " - " + song.SongName;
            int maxCharacters = Math.Max(12, (int)(textWidth / 8));
            if (title.Length > maxCharacters)
                title = title.Substring(0, maxCharacters - 1) + "…";

            Layout.Current.GraphicsContext.DrawText(title, SongList.ListDisplay.Font,
                (int)textX, (int)y, theme.Text, scale);
            Layout.Current.GraphicsContext.DrawText(song.ArtistName ?? "", SongList.ListDisplay.Font,
                (int)textX, (int)(y + lineHeight), theme.MutedText, scale);

            var stats = song?.Stats;
            int plays = (stats != null && index >= 0 && index < stats.Length)
                ? stats[index]?.NumPlays ?? 0
                : 0;
            string length = TimeSpan.FromSeconds(song.LengthSeconds).ToString("m\\:ss");
            SongStatsEntry bestStats = GetStats(song);
            string bestScore = (bestStats != null && bestStats.BestTotalNotes > 0)
                ? ((float)bestStats.BestDetectedNotes / (float)bestStats.BestTotalNotes * 100.0f).ToString("0") + "%"
                : "—";
            string metadata = "Played: " + plays + "    Best: " + bestScore + "    " + length + "    " + GetSongTuning(song);
            Layout.Current.GraphicsContext.DrawText(metadata, SongList.ListDisplay.Font,
                (int)textX, (int)(y + lineHeight * 2), new UIColor(125, 190, 220), scale);

            float favoriteX = x + SongList.ListDisplay.ContentBounds.Width - 36;
            UIColor favoriteColor = song.HasTag("*", CurrentInstrument) ? theme.Accent : theme.MutedText;
            Layout.Current.GraphicsContext.DrawText("♥", SongList.ListDisplay.Font,
                (int)favoriteX, (int)(y + 14), favoriteColor, 1.0f);
        }

        public void Play()
        {
            if (selectedSong != null)
            {
                Close();

                SongPlayerInterface.Instance.SetSong(selectedSong, CurrentInstrument, null);
            }
        }

        public void SongSelected(int index)
        {
            if (currentSongs[index] == selectedSong)
            {
                Play();
            }
            else
            {
                selectedSong = currentSongs[index];
                UpdateSelectedSongDisplay();
            }
        }

        void ShowSongDetails(SongIndexEntry song)
        {
            songDetailsContent.Children.Clear();
            songDetailsPanel.Visible = true;
            UITheme theme = Layout.Current.Theme;
            HorizontalStack headerRow = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Top,
                ChildSpacing = 14
            };
            BackgroundImage jacket = new BackgroundImage
            {
                DesiredWidth = 180,
                DesiredHeight = 180,
                VerticalAlignment = EVerticalAlignment.Center
            };
            jacket.LoadImage(songIndex.GetAlbumPath(song));
            headerRow.Children.Add(jacket);

            VerticalStack metaStack = new VerticalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Center,
                ChildSpacing = 6
            };
            metaStack.Children.Add(new TextBlock(song.SongName ?? "Unknown song")
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                TextColor = theme.Text,
                TextFont = theme.Font
            });
            metaStack.Children.Add(new TextBlock(song.AlbumName ?? "")
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                TextColor = theme.MutedText,
                TextFont = theme.SmallFont
            });
            metaStack.Children.Add(new TextBlock(song.ArtistName ?? "")
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                TextColor = theme.MutedText,
                TextFont = theme.SmallFont
            });

            string duration = TimeSpan.FromSeconds(song.LengthSeconds).ToString("m\\:ss");
            int plays = song.Stats[(int)CurrentInstrument]?.NumPlays ?? 0;
            metaStack.Children.Add(new TextBlock("Played: " + plays + "  ·  " + duration + "  ·  " + GetSongTuning(song))
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                TextColor = theme.MutedText,
                TextFont = theme.SmallFont
            });

            TextToggleButton favorite = new TextToggleButton("♥ Favorite", "♡ Favorite")
            {
                HorizontalAlignment = EHorizontalAlignment.Left
            };
            favorite.SetPressed(song.HasTag("*", CurrentInstrument));
            favorite.ClickAction = delegate
            {
                SongStatsEntry stats = songIndex.GetSongStats(song, CurrentInstrument);
                if (favorite.IsPressed)
                    stats.AddTag("*");
                else
                    stats.RemoveTag("*");
                songIndex.SaveStats(CurrentInstrument);
                UpdateSelectedSongDisplay();
            };
            HorizontalStack detailTags = new HorizontalStack { ChildSpacing = 4 };
            HorizontalStack tagAndFavoriteRow = new HorizontalStack
            {
                ChildSpacing = 8,
                HorizontalAlignment = EHorizontalAlignment.Left
            };
            tagAndFavoriteRow.Children.Add(favorite);
            tagAndFavoriteRow.Children.Add(detailTags);
            metaStack.Children.Add(tagAndFavoriteRow);
            RefreshSongDetailTags(detailTags, song);

            headerRow.Children.Add(metaStack);
            songDetailsContent.Children.Add(headerRow);

            bool hasTuner = ShowSongTuner(song);
            if (hasTuner)
            {
                TextToggleButton tunerToggle = new TextToggleButton("Hide tuner", "Show tuner")
                {
                    HorizontalAlignment = EHorizontalAlignment.Center
                };
                tunerToggle.SetPressed(true);
                tunerCorner.Visible = true;
                tunerToggle.ClickAction = delegate
                {
                    tunerCorner.Visible = tunerToggle.IsPressed;
                    songDetailsContent.UpdateContentLayout();
                    songSelectionArea.UpdateContentLayout();
                    UpdateContentLayout();
                };
                songDetailsContent.Children.Add(tunerToggle);
                songDetailsContent.Children.Add(tunerCorner);
            }

            SongData data = songIndex.GetSongData(song);
            HorizontalStack actionStack = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 8
            };
            foreach (SongInstrumentPart part in data.InstrumentParts.Where(p => p.InstrumentType == CurrentInstrument))
            {
                string partName = part.InstrumentName;
                actionStack.Children.Add(new TextButton("Play" + (string.IsNullOrEmpty(partName) ? "" : " \"" + partName + "\""))
                {
                    HorizontalAlignment = EHorizontalAlignment.Stretch,
                    DesiredHeight = 46,
                    Padding = new LayoutPadding(16, 10),
                    TextColor = theme.Text,
                    BackgroundColor = theme.Accent,
                    ClickAction = delegate
                    {
                        Close();
                        SongPlayerInterface.Instance.SetSong(song, CurrentInstrument, partName);
                    }
                });
            }
            actionStack.Children.Add(new TextButton("Back")
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                DesiredHeight = 46,
                Padding = new LayoutPadding(16, 10),
                TextColor = theme.Text,
                BackgroundColor = ChartPlayerGame.PanelBackgroundColorLight,
                ClickAction = delegate
                {
                    CloseSongDetails();
                }
            });
            songDetailsContent.Children.Add(actionStack);
            songDetailsContent.UpdateContentLayout();
            songSelectionArea.UpdateContentLayout();
            UpdateContentLayout();
        }

        public void ResetSongSelection()
        {
            CloseSongDetails();
        }

        void CloseSongDetails()
        {
            selectedSong = null;
            if (songDetailsPanel != null)
                songDetailsPanel.Visible = false;
            if (tunerCorner != null)
                tunerCorner.Visible = false;
            if (songSelectionArea != null)
                songSelectionArea.UpdateContentLayout();
            UpdateContentLayout();
        }

        string GetSongTuning(SongIndexEntry song)
        {
            string propertyName = CurrentInstrument + "Tuning";
            var property = typeof(SongIndexEntry).GetProperty(propertyName);
            return (property == null ? song.LeadGuitarTuning : property.GetValue(song))?.ToString() ?? "";
        }

        void UpdateTagFilter()
        {
            // Tag filtering is now handled by the tag select drop-down.
        }

        void RefreshTagDropdown()
        {
            List<(string, string)> tagItems = new List<(string, string)> { ("All tags", "All") };
            if (songIndex != null)
            {
                foreach (string tag in songIndex.AllTags)
                {
                    if (!string.IsNullOrWhiteSpace(tag) && tag != "*")
                        tagItems.Add((tag, tag));
                }
            }

            int selectedIndex = tagItems.FindIndex(item => item.Item2 == currentTagMode);
            tagSelect.SetItems(tagItems, selectedIndex >= 0 ? selectedIndex : 0);
            if (selectedIndex < 0)
                currentTagMode = "All";
        }

        SongStatsEntry GetStats(SongIndexEntry entry)
        {
            var stats = entry?.Stats;
            int idx = (int)CurrentInstrument;
            return (stats != null && idx >= 0 && idx < stats.Length) ? stats[idx] : null;
        }

        void UpdateSelectedSongDisplay()
        {
            albumImage.LoadImage(songIndex.GetAlbumPath(selectedSong));

            songTitleText.Text = selectedSong.SongName;
            songArtistText.Text = selectedSong.ArtistName;
            songAlbumText.Text = selectedSong.AlbumName;
            SongStatsEntry bottomStats = GetStats(selectedSong);
            if (bottomStats != null && bottomStats.BestTotalNotes > 0)
            {
                songBestScoreText.Text = "Best score: " + bottomStats.BestDetectedNotes + " / " + bottomStats.BestTotalNotes +
                    " (" + ((float)bottomStats.BestDetectedNotes / (float)bottomStats.BestTotalNotes * 100.0f).ToString("0.0") + "%)";
            }
            else
            {
                songBestScoreText.Text = "Best score: —";
            }
            songFavoriteButton.SetPressed(selectedSong.HasTag("*", CurrentInstrument));
            songFavoriteButton.ClickAction = delegate
            {
                SongStatsEntry stats = songIndex.GetSongStats(selectedSong, CurrentInstrument);

                if (songFavoriteButton.IsPressed)
                    selectedSong.Stats[(int)CurrentInstrument].AddTag("*");
                else
                    selectedSong.Stats[(int)CurrentInstrument].RemoveTag("*");

                songIndex.SaveStats(CurrentInstrument);
            };

            tagStack.Children.Clear();

            if (selectedSong.Stats[(int)CurrentInstrument] != null)
            {
                var tags = selectedSong.Stats[(int)CurrentInstrument].Tags;

                if (tags != null)
                {
                    foreach (string tag in tags)
                    {
                        if (tag != "*")
                        {
                            tagStack.Children.Add(new TextButton(tag)
                            {
                                ClickAction = delegate
                                {
                                    Layout.Current.ShowConfirmationPopup("Remove \"" + tag + "\" tag?", delegate
                                    {
                                        SongStatsEntry stats = songIndex.GetSongStats(selectedSong, CurrentInstrument);

                                        stats.RemoveTag(tag);

                                        songIndex.SaveStats(CurrentInstrument);

                                        UpdateSelectedSongDisplay();
                                    });
                                }
                            });
                        }
                    }
                }
            }

            tagStack.Children.Add(new TextButton("+Tag")
            {
                ClickAction = AddTag
            });

            arrangementStack.Children.Clear();

            SongData songData = songIndex.GetSongData(selectedSong);

            var parts = songData.InstrumentParts.Where(p => p.InstrumentType == CurrentInstrument);

            int count = parts.Count();

            if (count > 0)
            {
                foreach (SongInstrumentPart part in parts)
                {
                    arrangementStack.Children.Add(new TextButton((count == 1) ? "Play" : "Play \"" + part.InstrumentName + "\"")
                    {
                        ClickAction = delegate
                        {
                            Close();

                            SongPlayerInterface.Instance.SetSong(selectedSong, CurrentInstrument, part.InstrumentName);
                        }
                    });
                }
            }

            UpdateContentLayout();
            ShowSongDetails(selectedSong);
        }

        void AddTag()
        {
            AddTag(selectedSong, tagStack, UpdateSelectedSongDisplay);
        }

        void AddTag(SongIndexEntry song, HorizontalStack anchor, Action afterChanged)
        {
            List<MenuItem> items = new List<MenuItem>();
            SongStatsEntry currentStats = songIndex.GetSongStats(song, CurrentInstrument);

            foreach (string tag in songIndex.AllTags)
            {
                if (tag == "*" || (currentStats.Tags != null && currentStats.Tags.Contains(tag)))
                    continue;

                items.Add(new ContextMenuItem()
                {
                    Text = tag,
                    AfterCloseAction = delegate
                    {
                        SongStatsEntry stats = songIndex.GetSongStats(song, CurrentInstrument);

                        stats.AddTag(tag);

                        songIndex.SaveStats(CurrentInstrument);

                        afterChanged();
                    }
                });
            }

            items.Add(new ContextMenuItem()
            {
                Text = "New Tag",
                AfterCloseAction = delegate
                {
                    Layout.Current.ShowTextInputPopup("New Tag:", "", delegate (string text)
                    {
                        if (!string.IsNullOrEmpty(text))
                        {
                            text = Regex.Replace(text, "[^A-Za-z0-9 -_]", "");
                            if (string.IsNullOrWhiteSpace(text))
                                return;

                            songIndex.AddTag(text);
                            RefreshTagDropdown();

                            SongStatsEntry stats = songIndex.GetSongStats(song, CurrentInstrument);

                            stats.AddTag(text);

                            songIndex.SaveStats(CurrentInstrument);

                            afterChanged();
                        }
                    });
                }
            });

            items.Add(new ContextMenuItem()
            {
                Text = "Cancel"
            });

            Layout.Current.ShowPopup(new Menu(items), anchor.ContentBounds.Center);
        }

        void RefreshSongDetailTags(HorizontalStack detailTags, SongIndexEntry song)
        {
            detailTags.Children.Clear();
            SongStatsEntry stats = songIndex.GetSongStats(song, CurrentInstrument);
            if (stats.Tags != null)
            {
                foreach (string tag in stats.Tags.Where(tag => tag != "*").ToList())
                {
                    detailTags.Children.Add(new TextButton(tag)
                    {
                        ClickAction = delegate
                        {
                            Layout.Current.ShowConfirmationPopup("Remove \"" + tag + "\" tag?", delegate
                            {
                                songIndex.GetSongStats(song, CurrentInstrument).RemoveTag(tag);
                                songIndex.SaveStats(CurrentInstrument);
                                RefreshSongDetailTags(detailTags, song);
                                if (song == selectedSong)
                                    UpdateSelectedSongDisplay();
                            });
                        }
                    });
                }
            }

            detailTags.Children.Add(new TextButton("+Tag")
            {
                ClickAction = delegate
                {
                    AddTag(song, detailTags, delegate
                    {
                        RefreshSongDetailTags(detailTags, song);
                        if (song == selectedSong)
                            UpdateSelectedSongDisplay();
                    });
                }
            });
        }


        DropDown<string> CreateSortDropdown()
        {
            DropDown<string> dropdown = new DropDown<string>();
            List<(string, string)> items = new List<(string, string)>
            {
                ("Recently played", "Last Play"),
                ("Title", "SongName"),
                ("Artist", "Artist"),
                ("Length", "Length"),
                ("Tuning", "LeadGuitarTuning")
            };
            dropdown.SetItems(items, 0);
            dropdown.SelectAction = delegate
            {
                SongList.SetSortColumn(dropdown.Value);
                SongList.CurrentSortReverse = sortDirectionDropdown.Value == "DESC";
                SongList.Sort();
            };
            return dropdown;
        }

        DropDown<string> CreateSortDirectionDropdown()
        {
            DropDown<string> dirDropdown = new DropDown<string>();
            dirDropdown.SetItems(new List<(string, string)> { ("ASC", "ASC"), ("DESC", "DESC") }, 0);
            dirDropdown.SelectAction = delegate
            {
                SongList.CurrentSortReverse = dirDropdown.Value == "DESC";
                SongList.Sort();
            };
            return dirDropdown;
        }

        public void SetSortDirection(bool reversed)
        {
            SongList.CurrentSortReverse = reversed;
            sortDirectionDropdown.SetItems(
                new List<(string, string)> { ("ASC", "ASC"), ("DESC", "DESC") },
                reversed ? 1 : 0);
        }

        bool MatchesSearch(SongIndexEntry s, string query, string searchField)
        {
            if (searchField == "Song")
                return s.SongName != null && s.SongName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            if (searchField == "Artist")
                return s.ArtistName != null && s.ArtistName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            if (searchField == "Album")
                return s.AlbumName != null && s.AlbumName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            return (s.SongName != null && s.SongName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                || (s.ArtistName != null && s.ArtistName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                || (s.AlbumName != null && s.AlbumName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static bool HasAnyTag(SongIndexEntry s)
        {
            for (int i = 0; i < s.Stats.Length; i++)
            {
                SongStatsEntry stats = s.Stats[i];
                if ((stats != null) && (stats.Tags != null) && (stats.Tags.Count > 0))
                    return true;
            }
            return false;
        }

        List<string> GetAvailableTunings(List<SongIndexEntry> _songs)
        {
            List<string> tunings = new List<string>();
            HashSet<string> seen = new HashSet<string>();

            if (_songs != null)
            {
                foreach (SongIndexEntry s in _songs)
                {
                    string tuning = GetSongTuning(s);
                    if (!string.IsNullOrEmpty(tuning) && seen.Add(tuning))
                        tunings.Add(tuning);
                }
            }

            return tunings;
        }

        UIImage GetAlbumImageForSong(SongIndexEntry song)
        {
            try
            {
                string path = songIndex.GetAlbumPath(song);

                if (albumImageCache.TryGetValue(path, out UIImage cached))
                    return cached;

                if (!File.Exists(path))
                    return null;

                using (Stream inputStream = File.OpenRead(path))
                {
                    UIImage image = new UIImage(inputStream);
                    albumImageCache[path] = image;
                    return image;
                }
            }
            catch
            {
                return null;
            }
        }

        DateTime currentDate = DateTime.Now;

        string GetDayString(DateTime date)
        {
            int days = (currentDate.Date - date.Date).Days;

            if (days == 0)
                return "Today";

            if (days > 365)
            {
                return (days / 365 + "y");
            }
                
            if (days > 30)
            {
                return (days / 30) + "mo";
            }

            return days + "d";
        }

        DateTime lastAutoUpdate = DateTime.MinValue;
        protected override void DrawContents()
        {
            if (songTuner != null && tunerCorner != null && tunerCorner.Visible)
            {
                DateTime now = DateTime.UtcNow;
                if ((now - lastAutoUpdate).TotalMilliseconds >= 33.0)
                {
                    lastAutoUpdate = now;
                    bool isBass = (CurrentInstrument == ESongInstrumentType.BassGuitar);
                    songListInputLevelDisplay.SetValue(ChartPlayerGame.Instance.Plugin.CurrentInputLevel);
                    songTuner.UpdateTuner(GetCurrentPitchHz(isBass));
                }
            }
            base.DrawContents();
        }
    }

    public class VerticalStackWidthDrawBehind : VerticalStack
    {
        public UIElement DrawBehindElement { get; set; }

        protected override void DrawContents()
        {
            if (!Visible)
                return;

            if (DrawBehindElement != null)
            {
                DrawBehindElement.Draw();
            }

            if (DrawInReverse)
            {
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    if (children[i] != DrawBehindElement)
                    {
                        children[i].Draw();
                    }
                }
            }
            else
            {
                foreach (UIElement child in children)
                {
                    if (child != DrawBehindElement)
                    {
                        child.Draw();
                    }
                }
            }
        }
    }

    public class ItemDisplayColum<T>
    {
        public string PropertyName { get; set; }
        public Func<T, object> ValueFunc { get; set; }
        public string SortPropertyName { get; set; }
        public Func<T, object> SortValueFunc { get; set; }
        public bool StartReversed { get; set; }
        public ItemDisplayColum<T> SecondarySortColumn { get; set; }
        public string DisplayName { get; set; }
        public float DisplayOffset { get; set; }
        public float DisplayWidth { get; set; }
        public float RequestedDisplayWidth { get; set; }

        public object GetSortValue(T obj)
        {
            if (SortValueFunc != null)
                return SortValueFunc(obj);

            if (ValueFunc != null)
                return ValueFunc(obj);

            return obj.GetType().GetProperty(SortPropertyName ?? PropertyName).GetValue(obj, null);
        }

        public object GetValue(T obj)
        {
            if (ValueFunc != null)
                return ValueFunc(obj);

            return obj.GetType().GetProperty(PropertyName).GetValue(obj, null);
        }

        public string GetDisplayValue(T obj)
        {
            object prop = GetValue(obj);

            if (prop == null)
                return "";

            return prop.ToString();
        }

        public int Compare(T a, T b)
        {
            object aObj = GetSortValue(a);
            object bObj = GetSortValue(b);

            if (aObj == null)
            {
                if (bObj == null)
                    return 0;

                return 1;
            }

            if (bObj == null)
                return -1;

            int compare = ((IComparable)aObj).CompareTo((IComparable)bObj);

            if ((aObj is string) && ((aObj as string).StartsWith("Men")) && ((bObj as string).StartsWith("Men")))
            {

            }

            if ((compare == 0) && (SecondarySortColumn != null))
            {
                return SecondarySortColumn.Compare(a, b);
            }

            return compare;
        }

        public int CompareReverse(T a, T b)
        {
            return Compare(b, a);
        }
    }

    public class MultiColumnItemDisplaySwipeList<T> : SwipeList
    {
        MultiColumnItemDisplay<T> parentDisplay;

        public MultiColumnItemDisplaySwipeList(MultiColumnItemDisplay<T> parentDisplay)
        {
            this.parentDisplay = parentDisplay;
        }

        public override void DrawItemContents(int item, float x, float y)
        {
            if (ItemDisplayAction != null)
            {
                ItemDisplayAction(item, (T)Items[item], x, y);
                return;
            }

            foreach (ItemDisplayColum<T> column in parentDisplay.DisplayColumns)
            {
                Layout.Current.GraphicsContext.DrawText(column.GetDisplayValue((T)Items[item]), Font, (int)(x + column.DisplayOffset), (int)y, TextColor, FontScale);
            }
        }

        public Action<int, T, float, float> ItemDisplayAction { get; set; }
    }

    public class MultiColumnItemDisplay<T> : Dock
    {
        public MultiColumnItemDisplaySwipeList<T> ListDisplay { get; private set; }
        internal List<ItemDisplayColum<T>> DisplayColumns { get; private set; }
        public Dock BottomDock { get; private set; }
        public ItemDisplayColum<T> CurrentSortColumn { get; private set; }
        public bool CurrentSortReverse { get; set; }

        List<T> items;
        Dock topDock;
        HorizontalStack headerStack;
        public bool ShowColumnHeaders
        {
            get { return topDock.Visible; }
            set { topDock.Visible = value; }
        }

        public MultiColumnItemDisplay(UIColor backgroundColor)
        {
            this.BackgroundColor = backgroundColor;

            DisplayColumns = new List<ItemDisplayColum<T>>();

            VerticalStackWidthDrawBehind swipeStack = new VerticalStackWidthDrawBehind()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch
            };
            Children.Add(swipeStack);

            swipeStack.Children.Add(topDock = new Dock
            {
                VerticalAlignment = EVerticalAlignment.Top,
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                Padding = new LayoutPadding(0, 5),
                BackgroundColor = backgroundColor
            });

            headerStack = new HorizontalStack { HorizontalAlignment = EHorizontalAlignment.Stretch };
            topDock.Children.Add(headerStack);

            HorizontalStack scrollStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Stretch,
                Padding = new LayoutPadding(5)
            };
            swipeStack.Children.Add(scrollStack);
            swipeStack.DrawBehindElement = scrollStack;

            ListDisplay = new MultiColumnItemDisplaySwipeList<T>(this);
            ListDisplay.HorizontalAlignment = EHorizontalAlignment.Stretch;
            ListDisplay.VerticalAlignment = EVerticalAlignment.Stretch;
            scrollStack.Children.Add(ListDisplay);

            VerticalScrollBarWithArrows scrollBar = new VerticalScrollBarWithArrows()
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
            };
            scrollStack.Children.Add(scrollBar);

            ListDisplay.SetScrollBar(scrollBar.ScrollBar);
            scrollBar.ScrollBar.Scrollable = ListDisplay;

            swipeStack.Children.Add(BottomDock = new Dock
            {
                VerticalAlignment = EVerticalAlignment.Top,
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                BackgroundColor = backgroundColor
            });

            // Make sure the bottom dock covers scrolling
            BottomDock.Children.Add(new UIElement
            {
                DesiredHeight = 15
            });
        }

        public override void UpdateContentLayout()
        {
            UpdateColumnLayout();

            base.UpdateContentLayout();
        }

        public void SetItems(List<T> items)
        {
            this.items = items;

            ListDisplay.Items = items;
            ListDisplay.GoToFirstItem();
        }

        public void AddColumn(ItemDisplayColum<T> column)
        {
            DisplayColumns.Add(column);

            headerStack.Children.Add(new TextButton(column.DisplayName)
            {
                Padding = new LayoutPadding(1, 0),
                ClickAction = delegate {
                    SetSortColumn(column, toggleReverse: true);
                    Sort();
                },
                DoubleClickAction = delegate
                {
                    SetSortColumn(column, toggleReverse: false);
                    Sort(goToFirstItem: true);
                }
            });

            UpdateColumnLayout();
        }

        public ItemDisplayColum<T> GetColumn(string displayOrPropertyName)
        {
            foreach (ItemDisplayColum<T> column in DisplayColumns)
            {
                if ((column.DisplayName == displayOrPropertyName) || (column.PropertyName == displayOrPropertyName))
                {
                    return column;
                }
            }

            return null;
        }

        void UpdateColumnLayout()
        {
            float widthRemaining = ContentBounds.Width - 20;
            int numDivideColumns = 0;

            foreach (ItemDisplayColum<T> column in DisplayColumns)
            {
                if (column.RequestedDisplayWidth == 0)
                {
                    numDivideColumns++;
                }
                else
                {
                    column.DisplayWidth = column.RequestedDisplayWidth + (ListDisplay.ItemXOffset * 2);
                    widthRemaining -= column.DisplayWidth;
                }
            }

            if (widthRemaining < 0)
                widthRemaining = 0;

            float divdeWidth = (numDivideColumns > 0) ? widthRemaining / (float)numDivideColumns : 0;

            float offset = 0;

            foreach (ItemDisplayColum<T> column in DisplayColumns)
            {
                if (column.RequestedDisplayWidth == 0)
                {
                    column.DisplayWidth = divdeWidth;
                }

                column.DisplayOffset = offset;
                offset += column.DisplayWidth;
            }

            int columnPos = 0;

            foreach (ItemDisplayColum<T> column in DisplayColumns)
            {
                headerStack.Children[columnPos].DesiredWidth = (int)(column.DisplayWidth - (headerStack.Children[columnPos].Padding.Left + headerStack.Children[columnPos].Padding.Right));

                columnPos++;
            }
        }

        public void SetSortColumn(string columnName)
        {
            SetSortColumn(GetColumn(columnName));
        }

        public void SetSortColumn(ItemDisplayColum<T> column)
        {
            SetSortColumn(column, toggleReverse: false);
        }

        public void SetSortColumn(ItemDisplayColum<T> column, bool toggleReverse)
        {
            if (column == null)
                return;

            if (toggleReverse && (column == CurrentSortColumn))
            {
                CurrentSortReverse = !CurrentSortReverse;
            }
            else
            {
                CurrentSortReverse = column.StartReversed;
            }

            CurrentSortColumn = column;
        }

        public void Sort()
        {
            if (CurrentSortColumn != null)
            {
                Sort(goToFirstItem: false);
            }
        }

        public void Sort(bool goToFirstItem)
        {
            T selectedItem = default;

            if (ListDisplay.LastSelectedItem != -1)
            {
                if (ListDisplay.LastSelectedItem < items.Count)
                {
                    selectedItem = items[ListDisplay.LastSelectedItem];
                }
            }

            if (CurrentSortReverse)
            {
                items.Sort(CurrentSortColumn.CompareReverse);
            }
            else
            {
                items.Sort(CurrentSortColumn.Compare);
            }

            if (selectedItem != null)
                ListDisplay.LastSelectedItem = items.IndexOf(selectedItem);

            if (goToFirstItem || (selectedItem == null))
            {
                ListDisplay.GoToFirstItem();
            }
            else
            {
                ListDisplay.SetTopItem(ListDisplay.LastSelectedItem);
            }
        }

        public int GetFirstMatchIndex(ReadOnlySpan<char> text)
        {
            if (CurrentSortColumn != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    object val = CurrentSortColumn.GetSortValue(items[i]);

                    if (val is string)
                    {
                        if (MemoryExtensions.StartsWith((val as string), text, StringComparison.InvariantCultureIgnoreCase))
                        {
                            return i;
                        }
                    }
                }
            }

            return -1;
        }

        public int GetIndexOf(T item)
        {
            Comparison<T> compare = CurrentSortReverse ? CurrentSortColumn.CompareReverse : CurrentSortColumn.Compare;

            for (int i = 0; i < items.Count; i++)
            {
                if (compare(item, items[i]) <= 0)
                {
                    return i;
                }
            }

            return -1;
        }

        char[] textMatch = new char[100];
        int textMatchCharPos = 0;
        DateTime lastCharTime = DateTime.MinValue;

        public override bool HandleTextInput(char c)
        {
            double secsElapsed = (DateTime.Now - lastCharTime).TotalSeconds;

            if (secsElapsed > 1)
            {
                textMatchCharPos = 0;
            }

            textMatch[textMatchCharPos] = c;

            if (textMatchCharPos < (textMatch.Length - 1))
                textMatchCharPos++;

            int index = GetFirstMatchIndex(new ReadOnlySpan<char>(textMatch, 0, textMatchCharPos));

            if (index != -1)
                ListDisplay.SetTopItem(index);

            lastCharTime = DateTime.Now;

            return true;
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

            int wheelDelta = inputManager.MouseWheelDelta;

            //if (wheelDelta > 0)
            //{
            //    ListDisplay.ScrollBackward();
            //}
            //else if (wheelDelta < 0)
            //{
            //    ListDisplay.ScrollForward();
            //}

            if (inputManager.WasPressed("NextPage"))
            {
                ListDisplay.NextPage();
            }

            if (inputManager.WasPressed("PreviousPage"))
            {
                ListDisplay.PreviousPage();
            }

            if (inputManager.WasPressed("NextItem"))
            {
                ListDisplay.NextItem();
            }

            if (inputManager.WasPressed("PreviousItem"))
            {
                ListDisplay.PreviousItem();
            }

            if (inputManager.WasPressed("FirstItem"))
            {
                ListDisplay.GoToFirstItem();
            }

            if (inputManager.WasPressed("LastItem"))
            {
                ListDisplay.GoToLastItem();
            }
        }
    }

    public class BackgroundImage : ImageElement
    {
        ConcurrentQueue<string> loadQueue = new ConcurrentQueue<string>();

        Thread loadThread = null;
        UIImage toDelete = null;

        public BackgroundImage()
            : base("SingleWhitePixel")
        {

        }

        public void LoadImage(string imagePath)
        {
            loadQueue.Enqueue(imagePath);

            if (loadThread != null)
            {
                if (!loadThread.IsAlive)
                {
                    loadThread.Join();

                    loadThread = null;
                }
            }

            if (loadThread == null)
            {
                loadThread = new Thread(new ThreadStart(BackgroundLoad));
                loadThread.Start();
            }
        }

        public void ClearImage()
        {
            LoadImage(null);
        }

        void Delete()
        {
            if ((toDelete != null) && (toDelete.Width > 1))
            {
                if (toDelete.Texture != null)
                {
                    toDelete.Texture.Dispose();
                }
            }

            toDelete = null;
        }

        void BackgroundLoad()
        {
            string toLoad = null;

            if (loadQueue.Count > 0)
            {
                string tryLoad;

                while (loadQueue.TryDequeue(out tryLoad))
                {
                    toLoad = tryLoad;
                }

                Delete();

                if (toLoad == null)
                {
                    toDelete = Image;

                    Image = Layout.Current.GetImage("SingleWhitePixel");
                }
                else
                {
                    UIImage loadImage = null;

                    try
                    {
                        Delete();

                        using (Stream inputStream = File.OpenRead(toLoad))
                        {
                            loadImage = new UIImage(inputStream);

                            toDelete = Image;

                            Image = loadImage;
                        }
                    }
                    catch
                    {
                        toDelete = Image;

                        Image = Layout.Current.GetImage("SingleWhitePixel");
                    }
                }
            }
        }
    }
}
