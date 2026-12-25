using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using UILayout;

namespace ChartPlayer
{
    /// <summary>
    /// One group of help: a heading, and rows of a key or control with what it does.
    /// </summary>
    public class HelpSection
    {
        public string Title { get; set; }
        public List<(string Control, string Action)> Rows { get; } = new List<(string, string)>();

        public HelpSection(string title)
        {
            Title = title;
        }

        public HelpSection Add(string control, string action)
        {
            Rows.Add((control, action));

            return this;
        }
    }

    /// <summary>
    /// The version and copyright, then help sections in two columns (split to balance their rows), each a heading and
    /// a table of controls and what they do.
    /// </summary>
    public class HelpDialog : InputDialog
    {
        // All in the small font, so the dialog fits short screens and large UI scales
        const float ControlSpacing = 18;
        const float ColumnSpacing = 36;
        const float SectionSpacing = 12;
        const float RowSpacing = 1;

        public HelpDialog(params HelpSection[] sections)
        {
            UITheme theme = Layout.Current.Theme;

            VerticalStack contents = new VerticalStack()
            {
                ChildSpacing = 14
            };

            // The version this was built as (the plugin project's <Version>, or CI's)
            Version version = typeof(HelpDialog).Assembly.GetName().Version;

            VerticalStack header = new VerticalStack();
            contents.Children.Add(header);

            header.Children.Add(SmallText("ChartPlayer " + version.ToString(3), theme.Text));
            header.Children.Add(SmallText("Copyright (c) 2024-2026 Mike Oliphant", theme.MutedText));

            HorizontalStack columns = new HorizontalStack()
            {
                ChildSpacing = ColumnSpacing
            };
            contents.Children.Add(columns);

            // The first column takes sections until it has about half the rows
            int totalRows = sections.Sum(s => s.Rows.Count + 1);
            int leftRows = 0;

            VerticalStack left = new VerticalStack() { VerticalAlignment = EVerticalAlignment.Top, ChildSpacing = SectionSpacing };
            VerticalStack right = new VerticalStack() { VerticalAlignment = EVerticalAlignment.Top, ChildSpacing = SectionSpacing };

            columns.Children.Add(left);
            columns.Children.Add(right);

            // Each column's controls, to give them one width
            List<TextBlock> leftControls = new List<TextBlock>();
            List<TextBlock> rightControls = new List<TextBlock>();

            foreach (HelpSection section in sections)
            {
                int rows = section.Rows.Count + 1;

                // In order: left while most of the section fits in the first half of the rows
                bool toLeft = (right.Children.Count == 0) && (leftRows + (rows / 2) <= (totalRows / 2));

                (toLeft ? left : right).Children.Add(CreateSection(section, theme, toLeft ? leftControls : rightControls));

                if (toLeft) leftRows += rows;
            }

            AlignControls(leftControls);
            AlignControls(rightControls);

            SetContents(contents);

            AddInput(new DialogInput()
            {
                Text = "Close",
                CloseOnInput = true,
                IsCancel = true
            });

            AddInput(new DialogInput()
            {
                Text = "View Github Project",
                CloseOnInput = false,
                Action = () => { Process.Start(new ProcessStartInfo("https://github.com/mikeoliphant/ChartPlayer") { UseShellExecute = true }); }
            });
        }

        // A column's actions line up after its widest control
        static void AlignControls(List<TextBlock> controls)
        {
            float controlWidth = 0;

            foreach (TextBlock control in controls)
            {
                control.GetSize(out float width, out _);

                controlWidth = Math.Max(controlWidth, width);
            }

            foreach (TextBlock control in controls)
                control.DesiredWidth = controlWidth;
        }

        static UIElement CreateSection(HelpSection section, UITheme theme, List<TextBlock> controls)
        {
            VerticalStack stack = new VerticalStack()
            {
                ChildSpacing = RowSpacing
            };

            stack.Children.Add(SmallText(section.Title, theme.Accent));

            foreach ((string control, string action) in section.Rows)
            {
                HorizontalStack row = new HorizontalStack()
                {
                    ChildSpacing = ControlSpacing
                };

                TextBlock controlText = SmallText(control, theme.Text);

                controls.Add(controlText);
                row.Children.Add(controlText);

                row.Children.Add(SmallText(action, theme.MutedText));

                stack.Children.Add(row);
            }

            return stack;
        }

        static TextBlock SmallText(string text, UIColor color)
        {
            return new TextBlock(text)
            {
                TextColor = color,
                TextFont = Layout.Current.Theme.SmallFont
            };
        }
    }
}
