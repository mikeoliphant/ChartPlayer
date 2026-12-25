using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UILayout;
using SongFormat;
using System.Text.RegularExpressions;
using System.IO;
using System.Collections.Concurrent;

namespace ChartPlayer
{
    public class SongListDisplay : HorizontalStack, IPopup, IMidiHandler
    {
        public Action CloseAction { get; set; }
        public ESongInstrumentType CurrentInstrument { get; private set; } = ESongInstrumentType.LeadGuitar;

        public MultiColumnItemDisplay<SongIndexEntry> SongList { get; private set; }

        SongIndexEntry selectedSong;

        // The selected song's audio (a SongAudioVersion's name): what plays, and what the user chose, if anything
        string selectedAudio;
        string chosenAudio;

        SongIndex songIndex;
        List<SongIndexEntry> allSongs;
        List<SongIndexEntry> currentSongs;
        ItemDisplayColum<SongIndexEntry> tuningColumn;
        HorizontalStack songDisplayStack;
        BackgroundImage albumImage;
        TextBlock songTitleText;
        TextBlock songArtistText;
        TextBlock songAlbumText;
        TextToggleButton songFavoriteButton;
        HorizontalStack tagStack;
        HorizontalStack audioStack;
        HorizontalStack arrangementStack;
        DialogInputStack buttonInputStack;
        List<(ESongInstrumentType Type, TextButton Button)> instrumentButtons = new List<(ESongInstrumentType, TextButton)>();
        HorizontalStack filterStack;
        TextToggleButton globalTagButton;
        TextButton filterButton;
        Frame bottomInterface;
        string currentFilterTag = null;
        // Instead of a tag: only these songs
        HashSet<SongIndexEntry> currentFilterSongs = null;

        public SongListDisplay()
        {
            HorizontalAlignment = EHorizontalAlignment.Stretch;
            VerticalAlignment = EVerticalAlignment.Stretch;

            SongList = new MultiColumnItemDisplay<SongIndexEntry>(UIColor.Black);

            Children.Add(SongList);

            SongList.ListDisplay.SelectAction = SongSelected;

            ItemDisplayColum<SongIndexEntry> titleColumn = new ItemDisplayColum<SongIndexEntry> { DisplayName = "Title", PropertyName = "SongName" };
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
                DisplayName = "Diff",
                ValueFunc = delegate (SongIndexEntry entry) { return entry.SongDifficulty[(int)CurrentInstrument].ToString("0.0"); },
                RequestedDisplayWidth = 40,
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

            // As high as the rows beside it with the audio row, so the panel's height is the same for every song
            albumImage = new BackgroundImage
            {
                DesiredWidth = 200,
                DesiredHeight = 200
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

            audioStack = new HorizontalStack { ChildSpacing = 2 };
            songInfoStack.Children.Add(audioStack);

            arrangementStack = new HorizontalStack { ChildSpacing = 2 };
            songInfoStack.Children.Add(arrangementStack);

            HorizontalStack buttonStack = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Padding = new LayoutPadding(0, 5),
                ChildSpacing = 2
            };

            buttonInputStack = new DialogInputStack(this, buttonStack) { VerticalAlignment = EVerticalAlignment.Top };
            bottomStack.Children.Add(buttonInputStack);

            // The instruments: the current one's button stays on
            AddInstrumentButton(buttonStack, "Lead", ESongInstrumentType.LeadGuitar);
            AddInstrumentButton(buttonStack, "Rhythm", ESongInstrumentType.RhythmGuitar);
            AddInstrumentButton(buttonStack, "Bass", ESongInstrumentType.BassGuitar);
            AddInstrumentButton(buttonStack, "Drums", ESongInstrumentType.Drums);
            AddInstrumentButton(buttonStack, "Keys", ESongInstrumentType.Keys);

            UpdateInstrumentButtons();

            buttonInputStack.AddInput(new DialogInput { Text = "ReScan", Action = delegate { SongPlayerInterface.Instance.RescanSongIndex(); } });
            buttonInputStack.AddInput(new DialogInput
            {
                Text = "?",
                Action = delegate
                {
                    Layout.Current.ShowPopup(new HelpDialog(
                        new HelpSection("Choosing a song")
                            .Add("Click", "Select (again to play)")
                            .Add("Enter", "Play")
                            .Add("Play", "Play that arrangement")
                            .Add("Audio", "Which recording to play it with")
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
                            .Add("Instrument", "This instrument's tags, or all"),
                        new HelpSection("Voice (\"check one two\" first if a song plays)")
                            .Add("Play ...", "A title, an artist, or \"title by artist\"")
                            .Add("Next / previous page", "Page down / up")
                            .Add("First / last page", "First / last")
                            .Add("Sort by ...", "A column (again to reverse)")
                            .Add("Show tag ...", "Only that tag (\"favorite\" too)")
                            .Add("All songs", "No filter")
                            .Add("Close", "Close the list")));
                }
            });
            buttonInputStack.AddInput(new DialogInput { Text = "Close", Action = Close });

            bottomStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            filterStack = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Right,
                VerticalAlignment = EVerticalAlignment.Top,
                Padding = new LayoutPadding(0, 5),
                ChildSpacing = 2
            };

            bottomStack.Children.Add(filterStack);

            filterStack.Children.Add(new TextBlock("Filter:")
            {
                VerticalAlignment = EVerticalAlignment.Center
            });

            filterStack.Children.Add(filterButton = new TextButton("All")
            {
                VerticalAlignment = EVerticalAlignment.Center
            });

            filterStack.Children.Add(new TextBlock(" Instrument: ") { VerticalAlignment = EVerticalAlignment.Center });

            // A choice of two, not on or off: no highlight
            globalTagButton = new TextToggleButton("Current", "All", highlightOn: false)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                PressAction = delegate
                {
                    // "Current" and "All" differ in width
                    bottomInterface.UpdateContentLayout();

                    SetCurrentSongs();
                }
            };
            filterStack.Children.Add(globalTagButton);

            SongList.SetSortColumn("Artist");

            CloseAction = Close;
        }

        IMidiHandler midiHandlerBak = null;

        public virtual void Opened()
        {
            midiHandlerBak = ChartPlayerGame.Instance.Plugin.MidiHandler;

            ChartPlayerGame.Instance.Plugin.MidiHandler = this;
        }

        public void Close()
        {
            ChartPlayerGame.Instance.Plugin.MidiHandler = midiHandlerBak;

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
            base.HandleTouch(touch);

            return true;
        }

        public override void HandleInput(InputManager inputManager)
        {
            base.HandleInput(inputManager);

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

            // They were the old index's
            if (currentFilterSongs != null)
                ShowAllSongs();
            else
                SetCurrentSongs();

            UpdateTagFilter();

            SongsChanged?.Invoke();
        }

        /// <summary>Called when InstrumentSongs changes.</summary>
        public Action SongsChanged { get; set; }

        /// <summary>Called when AllTags changes.</summary>
        public Action TagsChanged { get; set; }

        /// <summary>Every tag there is, "*" (favorite) included.</summary>
        public IEnumerable<string> AllTags
        {
            get { return songIndex.AllTags; }
        }

        /// <summary>The songs with a part for the current instrument, whatever the filter.</summary>
        public IEnumerable<SongIndexEntry> InstrumentSongs
        {
            get
            {
                IEnumerable<SongIndexEntry> songs = allSongs ?? new List<SongIndexEntry>();

                switch (CurrentInstrument)
                {
                    case ESongInstrumentType.LeadGuitar:
                        return songs.Where(s => s.Arrangements.Contains('L'));
                    case ESongInstrumentType.RhythmGuitar:
                        return songs.Where(s => s.Arrangements.Contains('R'));
                    case ESongInstrumentType.BassGuitar:
                        return songs.Where(s => s.Arrangements.Contains('B'));
                    case ESongInstrumentType.Drums:
                        return songs.Where(s => s.Arrangements.Contains('D'));
                    case ESongInstrumentType.Keys:
                        return songs.Where(s => s.Arrangements.Contains('K'));
                    case ESongInstrumentType.Vocals:
                        return songs.Where(s => s.Arrangements.Contains('V'));
                    default:
                        return songs;
                }
            }
        }

        /// <summary>Shows only some songs, until another filter is chosen. The name is shown as the filter.</summary>
        public void ShowOnlySongs(string filterName, IEnumerable<SongIndexEntry> songs)
        {
            SetFilter(filterName, tag: null, songs: new HashSet<SongIndexEntry>(songs));
        }

        public void ShowTag(string tag)
        {
            SetFilter(GetTagName(tag), tag, songs: null);
        }

        public static string GetTagName(string tag)
        {
            return (tag == "*") ? "Favorite" : tag;
        }

        /// <summary>Shows songs' tags as they are now, after a change from outside the list.</summary>
        public void UpdateTags()
        {
            SetCurrentSongs();
        }

        public void ShowAllSongs()
        {
            SetFilter("All", tag: null, songs: null);
        }

        /// <summary>As clicking the column's title: the current one again reverses the order.</summary>
        public void SortBy(string columnName)
        {
            SongList.SetSortColumn(SongList.GetColumn(columnName), toggleReverse: true);

            SongList.Sort(goToFirstItem: true);
        }

        void SetFilter(string name, string tag, HashSet<SongIndexEntry> songs)
        {
            filterButton.Text = name;
            bottomInterface.UpdateContentLayout();

            currentFilterTag = tag;
            currentFilterSongs = songs;

            SetCurrentSongs();
        }

        void SetCurrentSongs()
        {
            SongIndexEntry topSong = null;

            if ((allSongs == null) || (allSongs.Count == 0))
            {
                SongList.SetItems(allSongs);

                return;
            }

            IEnumerable<SongIndexEntry> songs = InstrumentSongs;

            if ((currentSongs != null) && (currentSongs.Count > 0))
                topSong = currentSongs[SongList.ListDisplay.CurrentTopItemIndex];

            if (currentFilterSongs != null)
            {
                songs = songs.Where(currentFilterSongs.Contains);
            }

            if (currentFilterTag != null)
            {
                songs = songs.Where(s => globalTagButton.IsPressed ? s.HasTag(currentFilterTag, CurrentInstrument) : s.HasTag(currentFilterTag));
            }

            currentSongs = songs.ToList();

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
            if (CurrentInstrument != type)
            {
                CurrentInstrument = type;

                tuningColumn.PropertyName = type.ToString() + "Tuning";

                if (typeof(SongIndexEntry).GetProperty(tuningColumn.PropertyName) == null)
                {
                    tuningColumn.PropertyName = "LeadGuitarTuning";
                }

                SetCurrentSongs();

                SongsChanged?.Invoke();
            }

            // Also when it didn't change: pressing the current instrument's button toggled it off
            UpdateInstrumentButtons();
        }

        void AddInstrumentButton(ListUIElement container, string text, ESongInstrumentType type)
        {
            TextButton button = new TextButton(text)
            {
                IsToggleButton = true,
                PressAction = delegate { SetCurrentInstrument(type); }
            };

            instrumentButtons.Add((type, button));

            container.Children.Add(button);
        }

        void UpdateInstrumentButtons()
        {
            foreach ((ESongInstrumentType type, TextButton button) in instrumentButtons)
                button.SetPressed(type == CurrentInstrument);
        }

        public void Play()
        {
            if (selectedSong != null)
            {
                Close();

                SongPlayerInterface.Instance.SetSong(selectedSong, CurrentInstrument, null, selectedAudio);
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
                chosenAudio = null;

                songDisplayStack.Visible = true;

                UpdateSelectedSongDisplay();
            }
        }

        void UpdateTagFilter()
        {
            List<MenuItem> items = new List<MenuItem>();

            items.Add(new ContextMenuItem()
            {
                Text = "All",
                AfterCloseAction = delegate
                {
                    ShowAllSongs();
                }
            });

            foreach (string tag in songIndex.AllTags)
            {
                items.Add(new ContextMenuItem()
                {
                    Text = GetTagName(tag),
                    AfterCloseAction = delegate
                    {
                        ShowTag(tag);
                    }
                });
            }

            Menu menu = new Menu(items);

            filterButton.ClickAction = delegate
            {
                Layout.Current.ShowPopup(menu, filterButton.ContentBounds.Center);
            };

            TagsChanged?.Invoke();
        }

        void UpdateSelectedSongDisplay()
        {
            albumImage.LoadImage(songIndex.GetAlbumPath(selectedSong));

            songTitleText.Text = selectedSong.SongName;
            songArtistText.Text = selectedSong.ArtistName;
            songAlbumText.Text = selectedSong.AlbumName;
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

            UpdateAudioVersions(songData, parts);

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

                            SongPlayerInterface.Instance.SetSong(selectedSong, CurrentInstrument, part.InstrumentName, selectedAudio);
                        }
                    });
                }
            }

            UpdateContentLayout();
        }

        // Shows the audio the song's parts can be played with, if there is a choice
        void UpdateAudioVersions(SongData songData, IEnumerable<SongInstrumentPart> parts)
        {
            audioStack.Children.Clear();

            selectedAudio = null;

            // The one that Play plays: the others have the same audio to choose from, if they line up
            SongInstrumentPart firstPart = parts.OrderBy(p => p.InstrumentName).FirstOrDefault();

            if (firstPart == null)
                return;

            List<SongAudioVersion> versions = SongAudioVersion.GetVersions(songIndex.GetSongPath(selectedSong), songData, firstPart);

            if (versions.Count < 2)
                return;

            SongAudioVersion selected = versions.FirstOrDefault(v => v.Name == chosenAudio) ?? SongAudioVersion.GetDefault(versions);

            selectedAudio = selected.Name;

            audioStack.Children.Add(new TextBlock("Audio:")
            {
                VerticalAlignment = EVerticalAlignment.Center
            });

            foreach (SongAudioVersion version in versions)
            {
                TextButton button = new TextButton(version.Name + (version.HasStems ? " (Stems)" : ""))
                {
                    IsToggleButton = true,
                    PressAction = delegate
                    {
                        chosenAudio = version.Name;

                        UpdateSelectedSongDisplay();
                    }
                };

                button.SetPressed(version == selected);

                audioStack.Children.Add(button);
            }
        }

        void AddTag()
        {
            List<MenuItem> items = new List<MenuItem>();

            foreach (string tag in songIndex.AllTags)
            {
                if (tag == "*")
                    continue;

                items.Add(new ContextMenuItem()
                {
                    Text = tag,
                    AfterCloseAction = delegate
                    {
                        SongStatsEntry stats = songIndex.GetSongStats(selectedSong, CurrentInstrument);

                        stats.AddTag(tag);

                        songIndex.SaveStats(CurrentInstrument);

                        UpdateSelectedSongDisplay();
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

                            songIndex.AddTag(text);

                            UpdateTagFilter();

                            SongStatsEntry stats = songIndex.GetSongStats(selectedSong, CurrentInstrument);

                            stats.AddTag(text);

                            songIndex.SaveStats(CurrentInstrument);

                            UpdateSelectedSongDisplay();
                        }
                    });
                }
            });

            items.Add(new ContextMenuItem()
            {
                Text = "Cancel"
            });

            Layout.Current.ShowPopup(new Menu(items), tagStack.ContentBounds.Center);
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

        protected override void DrawContents()
        {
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
            foreach (ItemDisplayColum<T> column in parentDisplay.DisplayColumns)
            {
                Layout.Current.GraphicsContext.DrawText(column.GetDisplayValue((T)Items[item]), Font, (int)(x + column.DisplayOffset), (int)y, TextColor, FontScale);
            }
        }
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

            HorizontalStack leftButtonStack = new HorizontalStack
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Bottom,
                Padding = new LayoutPadding(0, 5),
                ChildSpacing = 2
            };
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

        public IEnumerable<string> ColumnNames
        {
            get { return DisplayColumns.Select(column => column.DisplayName); }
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
