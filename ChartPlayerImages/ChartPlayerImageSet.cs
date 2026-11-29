using System.IO;
using ImageSheetProcessor;

namespace ChartPlayerImages
{
    /// <summary>
    /// ChartPlayer's images, added to UILayout's and AudioPlugSharpUILayout's (the controls are UILayout's default
    /// theme). The note highway's PNGs are drawn for density 1 and scaled for the others; its notes, trails and drum
    /// pieces get a drop shadow.
    /// </summary>
    public class ChartPlayerImageSet : ImageSet
    {
        public override void AddImages(ImageSetBuilder images)
        {
            images.AddFont("LargeFont", "Inter_18pt-Bold.ttf", 32);

            images.AddSvg("Play");
            images.AddSvg("Pause");
            images.AddSvg("Rewind");

            images.AddSvg("LevelDisplay");

            // Drawn on the 3D note highway
            images.AddPng("VerticalFretLine");
            images.AddPng("HorizontalFretLine");

            images.AddPng("ChordOutline");

            images.AddPng("FingerOutline");

            var guitarColors = new string[] { "Red", "Yellow", "Cyan", "Orange", "Green", "Purple" };

            foreach (string color in guitarColors)
                AddWithShadow(images, "Guitar" + color);

            AddWithShadow(images, "GuitarDetected");

            foreach (string color in guitarColors)
                AddWithShadow(images, "NoteTrail" + color);

            AddWithShadow(images, "NoteTrailWhite");
            AddWithShadow(images, "NoteTrailBlack");

            AddWithShadow(images, "NoteHammerOn");
            AddWithShadow(images, "NotePullOff");
            AddWithShadow(images, "NoteMute");
            AddWithShadow(images, "NotePalmMute");
            AddWithShadow(images, "NoteHarmonic");
            AddWithShadow(images, "NotePinchHarmonic");

            AddWithShadow(images, "DrumRed");
            AddWithShadow(images, "DrumYellow");
            AddWithShadow(images, "DrumBlue");
            AddWithShadow(images, "DrumGreen");

            AddWithShadow(images, "DrumRedStick");

            AddWithShadow(images, "CymbalYellow");
            AddWithShadow(images, "CymbalYellowFoot");
            AddWithShadow(images, "CymbalYellowOpen");

            AddWithShadow(images, "CymbalGreen");

            AddWithShadow(images, "CymbalBlue");
            AddWithShadow(images, "CymbalBlueBell");

            AddWithShadow(images, "CymbalChoke");
        }

        static void AddWithShadow(ImageSetBuilder images, string name)
        {
            byte[] data = images.ReadSource(name + ".png");

            images.AddGenerated(name, density =>
                ImageRendering.WithShadow(ImageRendering.Scale(new ProcImage(new MemoryStream(data)), density)));
        }
    }
}
