using System;
using UILayout;

namespace ChartPlayer
{
    /// <summary>
    /// The dialog shown when a song finishes playing: the final accuracy score, highlighted, with a replay and a quit
    /// (back to the song list) button.
    /// </summary>
    public class EndSongDialog : InputDialog
    {
        public EndSongDialog(int detectedNotes, int totalNotes, string songName, Action replayAction, Action quitAction)
        {
            UITheme theme = Layout.Current.Theme;

            VerticalStack contents = new VerticalStack()
            {
                ChildSpacing = 12,
                HorizontalAlignment = EHorizontalAlignment.Center
            };

            contents.Children.Add(new TextBlock("Song finished")
            {
                TextColor = theme.Accent,
                TextFont = theme.Font,
                HorizontalAlignment = EHorizontalAlignment.Center
            });

            if (!string.IsNullOrEmpty(songName))
            {
                contents.Children.Add(new TextBlock(songName)
                {
                    TextColor = theme.MutedText,
                    TextFont = theme.SmallFont,
                    HorizontalAlignment = EHorizontalAlignment.Center
                });
            }

            VerticalStack scoreStack = new VerticalStack()
            {
                ChildSpacing = 4,
                HorizontalAlignment = EHorizontalAlignment.Center
            };
            contents.Children.Add(scoreStack);

            scoreStack.Children.Add(new TextBlock("Accuracy")
            {
                TextColor = theme.MutedText,
                TextFont = theme.SmallFont,
                HorizontalAlignment = EHorizontalAlignment.Center
            });

            scoreStack.Children.Add(new TextBlock(detectedNotes.ToString() + " / " + totalNotes.ToString())
            {
                TextColor = theme.Accent,
                TextFont = theme.Font,
                HorizontalAlignment = EHorizontalAlignment.Center
            });

            float percent = (totalNotes > 0) ? ((float)detectedNotes / (float)totalNotes) : 0.0f;

            string percentText;

            if (totalNotes <= 0)
                percentText = "—";
            else if (percent >= 1.0f)
                percentText = "100%";
            else
                percentText = (percent * 100.0f).ToString("0.0") + "%";

            scoreStack.Children.Add(new TextBlock(percentText)
            {
                TextColor = theme.Accent,
                TextFont = theme.Font,
                HorizontalAlignment = EHorizontalAlignment.Center
            });

            SetContents(contents);

            AddInput(new DialogInput()
            {
                Text = "Replay",
                IsPrimary = true,
                CloseOnInput = true,
                Action = replayAction
            });

            AddInput(new DialogInput()
            {
                Text = "Quit",
                IsCancel = true,
                CloseOnInput = true,
                Action = quitAction
            });
        }
    }
}
