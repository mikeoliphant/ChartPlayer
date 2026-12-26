using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Linq;
using System.Media;
using System.Reflection;
using AudioPlugSharp;
using SongFormat;
using UILayout;

namespace ChartPlayer
{
    public enum ESongTuningMode
    {
        None,
        A440,
        EStandard,
        EbStandard,
        DStandard,
        CSharpStandard,
        CStandard,
        BStandard
    }

    public class SongPlayerSettings
    {
        public string SongPath { get; set; } = null;
        public bool InvertStrings { get; set; } = false;
        public bool LeftyMode { get; set; } = false;
        public bool MutePartStems { get; set; } = false;
        public ESongTuningMode SongTuningMode { get; set; } = ESongTuningMode.A440;
        public bool BassUsingGuitar { get; set; } = false;
        public bool ShowGrid { get; set; } = true;
        public bool ShowNotes { get; set; } = true;
        public EHighwayCameraMode HighwayCameraMode { get; set; } = EHighwayCameraMode.Dynamic;
        public List<VisualEffectConfig> VisualEffects { get; set; }
        public float NoteDisplaySeconds { get; set; } = 3;
        public float DrumsNoteDisplaySeconds { get; set; } = 3;
        public float KeysNoteDisplaySeconds { get; set; } = 3;
        public ESongInstrumentType CurrentInstrument { get; set; } = ESongInstrumentType.LeadGuitar;
        public string SongListSortColumn { get; set; } = null;
        public bool SongListSortReversed { get; set; } = false;
        // The layout's scale, one of the sizes its images are made for (Layout.ScaleSteps). Replaces UIScale, a free
        // scale from before the layout followed the display's scale.
        public float InterfaceSize { get; set; } = 1.0f;
        public string DrumMidiMapName { get; set; } = null;

        // Re-tuning by shifting the guitar, not the song: a MIDI CC sent when a song loads tells a pitch shifter after
        // the guitar (such as Stompbox's PitchShift) the song's tuning in whole semitones
        public bool TuningShiftByMidi { get; set; } = false;
        public int TuningMidiChannel { get; set; } = 1;     // 1 to 16
        public int TuningMidiCC { get; set; } = 20;
        // The receiving parameter's range: CC value 0 is the minimum, 127 the maximum. It should be in whole semitones (a
        // continuous parameter lands up to half a CC step off: about 9 cents for -12 to 12).
        public int TuningMidiMinSemitones { get; set; } = -12;
        public int TuningMidiMaxSemitones { get; set; } = 12;

        // Voice commands, from a microphone on one of the input's channels. ChartPlayer reads the guitar from the left one.
        public bool VoiceControl { get; set; } = false;
        public bool VoiceInputRight { get; set; } = true;
        public string VoiceModelPath { get; set; } = null;

        public void ApplyToScene(ChartScene3D scene)
        {
            if (scene == null)
                return;

            scene.LeftyMode = LeftyMode;
            scene.ShowGrid = ShowGrid;
            scene.ShowNotes = ShowNotes;

            if (scene is FretPlayerScene3D fretScene)
            {
                scene.NoteDisplaySeconds = NoteDisplaySeconds;
                fretScene.HighwayCamera.Mode = HighwayCameraMode;
                VisualEffects = VisualEffectStack.NormalizeConfigs(VisualEffects);
                fretScene.EffectStack.ApplyConfigs(VisualEffects);
            }
            else if (scene is KeysPlayerScene3D)
            {
                scene.NoteDisplaySeconds = KeysNoteDisplaySeconds;
            }
            else
            {
                scene.NoteDisplaySeconds = DrumsNoteDisplaySeconds;
            }
        }

        /// <summary>The CC value for a shift in semitones, over the receiving parameter's range.</summary>
        public int GetTuningMidiValue(int semitones)
        {
            int range = TuningMidiMaxSemitones - TuningMidiMinSemitones;

            if (range <= 0)
                return 0;

            int value = (int)Math.Round((semitones - TuningMidiMinSemitones) * 127.0 / range);

            return Math.Clamp(value, 0, 127);
        }
    }

    public class SongPlayerSettingsInterface : InputDialog
    {
        public Action<SongPlayerSettings> ApplyAction { get; set; }

        SongPlayerSettings oldSettings;
        SongPlayerSettings newSettings = new SongPlayerSettings();

        TextBlock songPathText;
        MidiEditor midiEditor = new MidiEditor();

        public SongPlayerSettingsInterface(SongPlayerSettings settings)
        {
            oldSettings = settings;

            CopySettings(oldSettings, newSettings);

            UpdateDisplay();

            AddInput(new DialogInput { Text = "Apply", Action = Apply, CloseOnInput = true });
            AddInput(new DialogInput { Text = "Save as Default", Action = SaveDefault, CloseOnInput = false });
            AddInput(new DialogInput { Text = "Restore Default", Action = RestoreDefault, CloseOnInput = false });
            AddInput(new DialogInput { Text = "Cancel", Action = Cancel, CloseOnInput = true, IsCancel = true });
        }

        void UpdateDisplay()
        {
            TabPanel tabPanel = new TabPanel();
            SetContents(tabPanel);

            tabPanel.AddTab("General", WrapScrollable(GeneralTab()));
            tabPanel.AddTab("Guitar", WrapScrollable(GuitarTab()));
            tabPanel.AddTab("Drums", WrapScrollable(DrumsTab()));
            tabPanel.AddTab("Voice", WrapScrollable(VoiceTab()));
            tabPanel.AddTab("Visual", WrapScrollable(VisualTab()));
        }

        UIElement WrapScrollable(UIElement content)
        {
            float maxHeight = Math.Clamp(Layout.Current.Bounds.Height * 0.56f, 260f, 520f);
            return new ScrollableVerticalPanel(content, maxHeight);
        }

        UIElement GeneralTab()
        {
            VerticalStack vStack = new VerticalStack() { ChildSpacing = 10, HorizontalAlignment = EHorizontalAlignment.Stretch };

            HorizontalStack songPathStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };
            vStack.Children.Add(songPathStack);

            songPathStack.Children.Add(new TextBlock("Song Path:") { VerticalAlignment = EVerticalAlignment.Center });
            songPathStack.Children.Add(songPathText = new TextBlock(newSettings.SongPath)
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Center,
                TextColor = UIColor.Yellow
            });
            songPathStack.Children.Add(new TextButton("Select")
            {
                ClickAction = SelectSongPath
            });

            vStack.Children.Add(CreateTextToggleOption("LeftyMode", newSettings, "Guitar Orientation:", "Left Handed", "Right Handed", highlightOn: false));
            vStack.Children.Add(CreateInterfaceSizeOption(newSettings));
            vStack.Children.Add(CreateTextToggleOption("MutePartStems", newSettings, "Mute current part stems: ", "Yes", "No"));

            // Running as an app of its own (not in a DAW): the audio device is ours to choose
            if (ChartPlayerGame.Instance.Plugin.Host is IStandaloneHost standaloneHost)
            {
                vStack.Children.Add(new TextButton("Audio Settings")
                {
                    HorizontalAlignment = EHorizontalAlignment.Right,
                    ClickAction = standaloneHost.ShowAudioSettings
                });
            }

            return vStack;
        }

        UIElement GuitarTab()
        {
            VerticalStack vStack = new VerticalStack() { ChildSpacing = 10, HorizontalAlignment = EHorizontalAlignment.Stretch };

            vStack.Children.Add(CreateTextToggleOption("InvertStrings", newSettings, "String Orientation:", "Low On Top", "Low On Bottom", highlightOn: false));
            vStack.Children.Add(CreateEnumOption("SongTuningMode", newSettings, "Song Re-Tuning"));
            vStack.Children.Add(CreateTextToggleOption("TuningShiftByMidi", newSettings, "Re-Tune by Shifting:", "Guitar (MIDI CC)", "Song", highlightOn: false));
            vStack.Children.Add(CreateOptionRow("MIDI Channel / CC:",
                CreateIntOption("TuningMidiChannel", newSettings, Enumerable.Range(1, 16)),
                CreateIntOption("TuningMidiCC", newSettings, Enumerable.Range(0, 128))));
            vStack.Children.Add(CreateOptionRow("CC Range (semitones):",
                CreateIntOption("TuningMidiMinSemitones", newSettings, Enumerable.Range(-24, 25)),
                CreateIntOption("TuningMidiMaxSemitones", newSettings, Enumerable.Range(0, 25))));
            vStack.Children.Add(CreateTextToggleOption("BassUsingGuitar", newSettings, "Play bass using a guitar: ", "Yes", "No"));
            vStack.Children.Add(CreateFloatOption("NoteDisplaySeconds", newSettings, "Note Display Length (secs):", 1, 5, 1));

            return vStack;
        }

        // A description on the left, the controls on the right
        UIElement CreateOptionRow(string description, params UIElement[] controls)
        {
            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock(description) { VerticalAlignment = EVerticalAlignment.Center });

            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            foreach (UIElement control in controls)
            {
                hStack.Children.Add(control);
            }

            return hStack;
        }

        // A drop-down of whole numbers
        UIElement CreateIntOption(string property, object obj, IEnumerable<int> values)
        {
            PropertyInfo prop = obj.GetType().GetProperty(property);

            DropDown<int> dropDown = new DropDown<int>()
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                DesiredWidth = 80
            };

            dropDown.SetItems(values.Select(value => (value.ToString(), value)));
            dropDown.SelectValue(value => value == (int)prop.GetValue(obj));

            dropDown.SelectAction = delegate
            {
                prop.SetValue(obj, dropDown.Value);
            };

            return dropDown;
        }

        UIElement DrumsTab()
        {
            VerticalStack vStack = new VerticalStack() { ChildSpacing = 10, HorizontalAlignment = EHorizontalAlignment.Stretch };

            vStack.Children.Add(CreateFloatOption("DrumsNoteDisplaySeconds", newSettings, "Note Display Length (secs):", 1, 5, 1));
            vStack.Children.Add(new TextButton("Configure Kit Midi")
            {
                HorizontalAlignment = EHorizontalAlignment.Right,
                VerticalAlignment = EVerticalAlignment.Stretch,
                ClickAction = ShowDrumMidiConfig
            });

            return vStack;
        }

        UIElement VoiceTab()
        {
            VerticalStack vStack = new VerticalStack() { ChildSpacing = 10, HorizontalAlignment = EHorizontalAlignment.Stretch };

            vStack.Children.Add(CreateTextToggleOption("VoiceControl", newSettings, "Voice Control:", "On", "Off"));
            vStack.Children.Add(CreateTextToggleOption("VoiceInputRight", newSettings, "Microphone Input Channel:", "Right", "Left", highlightOn: false));

            HorizontalStack modelStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };
            vStack.Children.Add(modelStack);

            modelStack.Children.Add(new TextBlock("Speech Model:") { VerticalAlignment = EVerticalAlignment.Center });

            // The end of the path has the model's name
            FittedTextBlock modelText = new FittedTextBlock()
            {
                Text = newSettings.VoiceModelPath ?? "(none)",
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                VerticalAlignment = EVerticalAlignment.Center,
                TextColor = UIColor.Yellow,
                CutPosition = ETextCutPosition.Start,
                RequestTextWidth = false
            };
            modelStack.Children.Add(modelText);

            modelStack.Children.Add(new TextButton("Select")
            {
                ClickAction = delegate
                {
                    string newPath = Layout.Current.GetFolder(newSettings.VoiceModelPath);

                    if (!string.IsNullOrEmpty(newPath))
                    {
                        newSettings.VoiceModelPath = newPath;
                        modelText.Text = newPath;
                    }
                }
            });

            vStack.Children.Add(CreateOptionRow("Download and unpack a small Vosk model:", new TextButton("View Models")
            {
                ClickAction = delegate
                {
                    Process.Start(new ProcessStartInfo("https://alphacephei.com/vosk/models") { UseShellExecute = true });
                }
            }));

            vStack.Children.Add(new TextBlock("Say \"check one two\", then a command (see \"?\").")
            {
                TextColor = Layout.Current.Theme.MutedText,
                TextFont = Layout.Current.Theme.SmallFont
            });

            return vStack;
        }

        UIElement VisualTab()
        {
            VerticalStack vStack = new VerticalStack() { ChildSpacing = 10, HorizontalAlignment = EHorizontalAlignment.Stretch };

            vStack.Children.Add(CreateTextToggleOption("ShowGrid", newSettings, "Show grid on highway: ", "Show", "Hide"));
            vStack.Children.Add(CreateTextToggleOption("ShowNotes", newSettings, "Show fret numbers under notes: ", "Show", "Hide"));
            vStack.Children.Add(CreateCameraModeOption(newSettings));
            vStack.Children.Add(new VisualEffectsSettingsPanel(newSettings));

            return vStack;
        }

        UIElement CreateCameraModeOption(SongPlayerSettings settings)
        {
            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock("Camera Mode:") { VerticalAlignment = EVerticalAlignment.Center });
            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            DropDown<EHighwayCameraMode> dropDown = new DropDown<EHighwayCameraMode>()
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                DesiredWidth = 140
            };

            dropDown.SetItems(Enum.GetValues<EHighwayCameraMode>().Select(mode => (mode.ToString(), mode)));
            dropDown.SelectValue(mode => mode == settings.HighwayCameraMode);

            dropDown.SelectAction = delegate
            {
                settings.HighwayCameraMode = dropDown.Value;
                if (ChartPlayerGame.Instance.Scene3D is FretPlayerScene3D fretScene)
                {
                    fretScene.HighwayCamera.Mode = dropDown.Value;
                }
            };

            hStack.Children.Add(dropDown);
            return hStack;
        }

        void ShowDrumMidiConfig()
        {
            ChartPlayerGame.Instance.Plugin.IsMouseVisible = true;

            midiEditor.CloseAction = Test;

            Layout.Current.ShowPopup(midiEditor);
        }

        void Cancel()
        {
            // Revert the immediately-applied visual settings if the user cancels
            if (ChartPlayerGame.Instance.Scene3D is ChartScene3D scene)
            {
                oldSettings.ApplyToScene(scene);
            }
        }

        void Test()
        {

        }

        // highlightOn: false for a choice between two values (an orientation), true for yes or no
        UIElement CreateTextToggleOption(string property, object obj, string description, string option1, string option2,
            bool highlightOn = true)
        {
            PropertyInfo prop = obj.GetType().GetProperty(property);

            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock(description) { VerticalAlignment = EVerticalAlignment.Center });

            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            TextToggleButton button = new TextToggleButton(option1, option2, highlightOn)
            {
                ClickAction = delegate
                {
                    prop.SetValue(obj, !(bool)prop.GetValue(obj));

                    // Apply visual toggles immediately, without needing "Apply"
                    if (ChartPlayerGame.Instance.Scene3D is ChartScene3D scene)
                    {
                        if (property == "ShowGrid")
                            scene.ShowGrid = (bool)prop.GetValue(obj);
                        else if (property == "ShowNotes")
                            scene.ShowNotes = (bool)prop.GetValue(obj);
                    }

                    // The two texts can differ in width
                    Layout.Current.UpdateLayout();
                }
            };
            button.SetPressed((bool)prop.GetValue(obj));
            hStack.Children.Add(button);

            return hStack;
        }

        UIElement CreateEnumOption(string property, object obj, string description)
        {
            PropertyInfo prop = obj.GetType().GetProperty(property);

            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock(description) { VerticalAlignment = EVerticalAlignment.Center });

            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            Type enumType = prop.PropertyType;

            TextButton button = new TextButton(Enum.GetName(enumType, prop.GetValue(obj)));

            List<MenuItem> items = new List<MenuItem>();

            foreach (int value in Enum.GetValues(enumType))
            {
                items.Add(new ContextMenuItem()
                {
                    Text = Enum.GetName(enumType, value),
                    AfterCloseAction = delegate
                    {
                        prop.SetValue(obj, value);
                        button.Text = Enum.GetName(enumType, prop.GetValue(obj));

                        Layout.Current.UpdateLayout();
                    }
                });
            }

            Menu menu = new Menu(items);

            button.ClickAction = delegate
            {
                Layout.Current.ShowPopup(menu, button.ContentBounds.Center);
            };
            hStack.Children.Add(button);

            return hStack;
        }

        // On top of the display's scale: 100% is the display's size. The sizes from 100% up are the ones the images are
        // made for (Layout.ScaleSteps); below them, the 100% images are drawn smaller.
        static readonly float[] InterfaceSizes = { 0.5f, 0.75f, 1, 1.25f, 1.5f, 2 };

        UIElement CreateInterfaceSizeOption(SongPlayerSettings settings)
        {
            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock("Interface Size:") { VerticalAlignment = EVerticalAlignment.Center });

            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            // As wide as the sliders
            DropDown<float> sizes = new DropDown<float>()
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                DesiredWidth = 100
            };

            sizes.SetItems(InterfaceSizes.Select(size => ((size * 100).ToString("0") + "%", size)));
            sizes.SelectValue(size => size == settings.InterfaceSize);

            sizes.SelectAction = delegate
            {
                settings.InterfaceSize = sizes.Value;
            };

            hStack.Children.Add(sizes);

            return hStack;
        }

        UIElement CreateFloatOption(string property, object obj, string description, float minValue, float maxValue, int numDecimals)
        {
            PropertyInfo prop = obj.GetType().GetProperty(property);

            HorizontalStack hStack = new HorizontalStack()
            {
                HorizontalAlignment = EHorizontalAlignment.Stretch,
                ChildSpacing = 20
            };

            hStack.Children.Add(new TextBlock(description) { VerticalAlignment = EVerticalAlignment.Center });

            hStack.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            TextBlock numberText = new TextBlock { TextColor = UIColor.Yellow };
            hStack.Children.Add(numberText);

            string format = "n" + numDecimals;

            Slider hSlider = new Slider()
            {
                HorizontalAlignment = EHorizontalAlignment.Left,
                DesiredWidth = 100
            };

            hSlider.ValueChanged = delegate
            {
                float value = minValue + ((maxValue - minValue) * (float)hSlider.Value);

                float pow = (int)Math.Pow(10, numDecimals);

                value = (int)(value * pow);

                value /= pow;

                prop.SetValue(obj, value);
                numberText.Text = value.ToString(format);
            };

            float currentValue = (float)prop.GetValue(obj);

            numberText.Text = currentValue.ToString(format);
            hSlider.Value = (currentValue - minValue) / (maxValue - minValue);
            hSlider.DefaultValue = hSlider.Value;

            hStack.Children.Add(hSlider);

            return hStack;
        }

        void CopySettings(SongPlayerSettings fromSettings, SongPlayerSettings toSettings)
        {
            foreach (PropertyInfo property in typeof(SongPlayerSettings).GetProperties().Where(p => p.CanWrite))
            {
                if (property.Name == nameof(SongPlayerSettings.VisualEffects))
                {
                    toSettings.VisualEffects = VisualEffectStack.NormalizeConfigs(fromSettings.VisualEffects);
                    continue;
                }

                property.SetValue(toSettings, property.GetValue(fromSettings, null), null);
            }
        }

        void Apply()
        {
            newSettings.DrumMidiMapName = DrumMidiDeviceConfiguration.CurrentMap.Name;

            CopySettings(newSettings, oldSettings);

            if (ApplyAction != null)
                ApplyAction(newSettings);
        }

        void SaveDefault()
        {
            Apply();

            SongPlayerInterface.Instance.SaveDefaultOptions(newSettings);

            Layout.Current.UpdateLayout();
        }

        void RestoreDefault()
        {
            SongPlayerSettings defaults = SongPlayerInterface.Instance.LoadDefaultOptions();
            SongPlayerSettingsInterface replacement = new SongPlayerSettingsInterface(defaults)
            {
                ApplyAction = ApplyAction
            };

            Layout.Current.ClosePopup(this);
            Layout.Current.ShowPopup(replacement);
        }

        void SelectSongPath()
        {
            string newPath = Layout.Current.GetFolder(newSettings.SongPath);

            if (!string.IsNullOrEmpty(newPath))
            {
                newSettings.SongPath = newPath;
                songPathText.Text = newPath;

                Layout.Current.UpdateLayout();
            }
        }
    }
}
