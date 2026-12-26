using System;
using System.Collections.Generic;
using System.Linq;
using UILayout;

namespace ChartPlayer
{
    public sealed class VisualEffectsSettingsPanel : VerticalStack
    {
        readonly SongPlayerSettings settings;
        readonly VerticalStack effectsListContainer;
        readonly HorizontalStack addRow;

        public VisualEffectsSettingsPanel(SongPlayerSettings settings)
        {
            this.settings = settings;
            this.settings.VisualEffects = VisualEffectStack.NormalizeConfigs(settings.VisualEffects);
            ChildSpacing = 10;
            HorizontalAlignment = EHorizontalAlignment.Stretch;

            Children.Add(new TextBlock("Visual Effects:")
            {
                TextColor = UIColor.Yellow,
                HorizontalAlignment = EHorizontalAlignment.Left
            });

            effectsListContainer = new VerticalStack
            {
                ChildSpacing = 6,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            Children.Add(effectsListContainer);

            addRow = new HorizontalStack
            {
                ChildSpacing = 10,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };
            Children.Add(addRow);

            Refresh();
        }

        void EnsureEffectsList()
        {
            if (settings.VisualEffects == null)
                settings.VisualEffects = VisualEffectStack.CreateDefaultConfigs();
        }

        void ApplyEffectsLive()
        {
            EnsureEffectsList();
            if (ChartPlayerGame.Instance.Scene3D is FretPlayerScene3D fretScene)
            {
                fretScene.EffectStack.ApplyConfigs(settings.VisualEffects);
            }
        }

        public void Refresh()
        {
            EnsureEffectsList();
            effectsListContainer.Children.Clear();
            addRow.Children.Clear();

            List<VisualEffectConfig> effects = settings.VisualEffects;

            if (effects.Count == 0)
            {
                effectsListContainer.Children.Add(new TextBlock("No effects installed (bare highway).")
                {
                    TextColor = Layout.Current.Theme.MutedText
                });
            }
            else
            {
                for (int i = 0; i < effects.Count; i++)
                {
                    effectsListContainer.Children.Add(CreateEffectRow(effects, i));
                }
            }

            BuildAddRow(effects);
        }

        UIElement CreateEffectRow(List<VisualEffectConfig> effects, int index)
        {
            VisualEffectConfig config = effects[index];
            VisualEffectDescriptor desc = VisualEffectStack.Catalog.FirstOrDefault(d => d.Id == config.Id);
            string displayName = desc != null ? desc.DisplayName : config.Id;

            HorizontalStack row = new HorizontalStack
            {
                ChildSpacing = 8,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            };

            TextToggleButton enableBtn = new TextToggleButton("On", "Off")
            {
                DesiredWidth = 48,
                VerticalAlignment = EVerticalAlignment.Center
            };
            enableBtn.SetPressed(config.Enabled);
            enableBtn.ClickAction = delegate
            {
                config.Enabled = enableBtn.IsPressed;
                ApplyEffectsLive();
            };
            row.Children.Add(enableBtn);

            row.Children.Add(new TextBlock(displayName)
            {
                VerticalAlignment = EVerticalAlignment.Center,
                HorizontalAlignment = EHorizontalAlignment.Stretch
            });

            TextBlock pctText = new TextBlock($"{Math.Round(config.Intensity * 100)}%")
            {
                DesiredWidth = 42,
                VerticalAlignment = EVerticalAlignment.Center,
                TextColor = UIColor.Yellow
            };
            Slider intensitySlider = new Slider
            {
                DesiredWidth = 80,
                Value = Math.Clamp(config.Intensity, 0.0f, 1.0f),
                DefaultValue = 1.0f
            };
            intensitySlider.ValueChanged = delegate
            {
                config.Intensity = Math.Clamp((float)intensitySlider.Value, 0.0f, 1.0f);
                pctText.Text = $"{Math.Round(config.Intensity * 100)}%";
                ApplyEffectsLive();
            };
            row.Children.Add(intensitySlider);
            row.Children.Add(pctText);

            row.Children.Add(new TextButton("Up")
            {
                ClickAction = delegate
                {
                    if (index > 0)
                    {
                        var item = effects[index];
                        effects.RemoveAt(index);
                        effects.Insert(index - 1, item);
                        ApplyEffectsLive();
                        Refresh();
                        Layout.Current.UpdateLayout();
                    }
                }
            });

            row.Children.Add(new TextButton("Down")
            {
                ClickAction = delegate
                {
                    if (index < effects.Count - 1)
                    {
                        var item = effects[index];
                        effects.RemoveAt(index);
                        effects.Insert(index + 1, item);
                        ApplyEffectsLive();
                        Refresh();
                        Layout.Current.UpdateLayout();
                    }
                }
            });

            row.Children.Add(new TextButton("Remove")
            {
                ClickAction = delegate
                {
                    effects.RemoveAt(index);
                    ApplyEffectsLive();
                    Refresh();
                    Layout.Current.UpdateLayout();
                }
            });

            return row;
        }

        void BuildAddRow(List<VisualEffectConfig> effects)
        {
            var installedIds = new HashSet<string>(effects.Select(e => e.Id));
            var available = VisualEffectStack.Catalog.Where(d => !installedIds.Contains(d.Id)).ToList();

            if (available.Count > 0)
            {
                DropDown<string> picker = new DropDown<string>
                {
                    DesiredWidth = 180,
                    HorizontalAlignment = EHorizontalAlignment.Left
                };
                picker.SetItems(available.Select(d => (d.DisplayName, d.Id)));
                picker.SelectValue(id => id == available[0].Id);
                addRow.Children.Add(picker);

                addRow.Children.Add(new TextButton("Add Effect")
                {
                    ClickAction = delegate
                    {
                        string idToAdd = picker.Value;
                        if (!string.IsNullOrEmpty(idToAdd) && !installedIds.Contains(idToAdd))
                        {
                            effects.Add(new VisualEffectConfig(idToAdd, enabled: true, intensity: 1.0f));
                            ApplyEffectsLive();
                            Refresh();
                            Layout.Current.UpdateLayout();
                        }
                    }
                });
            }

            addRow.Children.Add(new UIElement { HorizontalAlignment = EHorizontalAlignment.Stretch });

            if (effects.Count > 0)
            {
                addRow.Children.Add(new TextButton("Remove All")
                {
                    ClickAction = delegate
                    {
                        effects.Clear();
                        ApplyEffectsLive();
                        Refresh();
                        Layout.Current.UpdateLayout();
                    }
                });
            }
        }
    }
}
