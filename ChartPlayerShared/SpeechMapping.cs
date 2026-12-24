using UILayout;

namespace ChartPlayer
{
    /// <summary>
    /// A spoken phrase as an input, like a key: named inputs react to it through the usual InputManager checks. Made by
    /// VoiceCommands.AddMapping, which also listens for the phrase.
    /// </summary>
    public class SpeechMapping : InputMappingBase
    {
        public string Phrase { get; private set; }

        VoiceControl voiceControl;

        public SpeechMapping(VoiceControl voiceControl, string phrase)
        {
            this.voiceControl = voiceControl;
            this.Phrase = phrase;
        }

        // A phrase is there for one update, pressed and released at once
        public override bool IsDown(InputManager inputManager)
        {
            return voiceControl.CurrentPhrase == Phrase;
        }

        public override bool WasPressed(InputManager inputManager)
        {
            return IsDown(inputManager);
        }

        public override bool WasReleased(InputManager inputManager)
        {
            return IsDown(inputManager);
        }
    }
}
