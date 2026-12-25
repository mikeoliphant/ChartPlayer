using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SongFormat;

namespace ChartPlayer
{
    /// <summary>
    /// A recording of a song that a part can be played with: the song's main audio (Rocksmith's), or alternate audio that some
    /// of its parts have (Rock Band's, <see cref="SongInstrumentPart.SongAudio"/>), with how the part's times fit it
    /// </summary>
    public class SongAudioVersion
    {
        const string MainName = "Rocksmith";
        const string AlternateName = "Rock Band";

        // Smaller pitch differences than this aren't worth correcting
        const double MinCents = 1;

        static readonly string[] excludedFiles = { "preview.ogg", "crowd.ogg" };

        public string Name { get; private set; }

        /// <summary>The folder with its audio files</summary>
        public string FolderPath { get; private set; }

        /// <summary>Whether it's the audio the part was made for</summary>
        public bool IsPartsOwn { get; private set; }

        /// <summary>Whether it has separate files for the instruments</summary>
        public bool HasStems { get; private set; }

        /// <summary>How much higher it sounds than the main audio, if that is known</summary>
        public double CentsOffset { get; private set; } = 0;

        // audioTime = offset + (scale * partTime)
        double offset = 0;
        double scale = 1;

        public double ToAudioTime(double partTime) => offset + (scale * partTime);
        public double ToAudioLength(double partLength) => scale * partLength;

        /// <summary>
        /// The audio a part can be played with: its own, and what is known to line up with it (ChartConverter finds that out)
        /// </summary>
        public static List<SongAudioVersion> GetVersions(string songPath, SongData song, SongInstrumentPart part)
        {
            List<SongAudioVersion> versions = new();

            bool partHasMain = string.IsNullOrEmpty(part.SongAudio);

            if (partHasMain || part.CanSyncAudio)
            {
                SongAudioVersion main = new() { Name = MainName, FolderPath = songPath, IsPartsOwn = partHasMain };

                if (!partHasMain)
                {
                    main.offset = -part.AudioTimeOffset / part.AudioTimeScale;
                    main.scale = 1 / part.AudioTimeScale;
                }

                versions.Add(main);
            }

            int alternateNumber = 0;

            foreach (SongInstrumentPart alternatePart in song.InstrumentParts.Where(p => !string.IsNullOrEmpty(p.SongAudio)).DistinctBy(p => p.SongAudio))
            {
                alternateNumber++;

                bool isPartsOwn = alternatePart.SongAudio == part.SongAudio;

                if (!isPartsOwn && !(partHasMain && alternatePart.CanSyncAudio))
                    continue;

                SongAudioVersion alternate = new()
                {
                    Name = AlternateName + ((alternateNumber > 1) ? (" " + alternateNumber) : ""),
                    FolderPath = Path.Combine(songPath, alternatePart.SongAudio).Replace('\\', Path.DirectorySeparatorChar),
                    IsPartsOwn = isPartsOwn
                };

                if (!isPartsOwn)
                {
                    alternate.offset = alternatePart.AudioTimeOffset;
                    alternate.scale = alternatePart.AudioTimeScale;
                }

                if (alternatePart.CanSyncAudio)
                {
                    if (Math.Abs(alternatePart.AudioCentsOffset) >= MinCents)
                        alternate.CentsOffset = alternatePart.AudioCentsOffset;
                }

                versions.Add(alternate);
            }

            foreach (SongAudioVersion version in versions)
                version.HasStems = version.CountFiles() > 1;

            // The part's own stays even without files: playing it then says what's missing
            versions.RemoveAll(v => !v.IsPartsOwn && (v.CountFiles() == 0));

            return versions;
        }

        /// <summary>The one with stems, or else the part's own (which goes first if both have stems)</summary>
        public static SongAudioVersion GetDefault(List<SongAudioVersion> versions)
        {
            return versions.OrderByDescending(v => v.HasStems).ThenByDescending(v => v.IsPartsOwn).First();
        }

        int CountFiles()
        {
            DirectoryInfo folder = new(FolderPath);

            if (!folder.Exists)
                return 0;

            return folder.GetFiles("*.ogg").Count(f => (f.Length > 0) && !excludedFiles.Contains(f.Name, StringComparer.OrdinalIgnoreCase));
        }
    }
}
