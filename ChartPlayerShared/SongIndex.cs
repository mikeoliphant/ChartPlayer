using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Web;
using System.Xml.Serialization;
using AudioPlugSharp;
using SongFormat;
using UILayout;

namespace ChartPlayer
{
    public class SongIndexEntry
    {
        public string SongName { get; set; }
        public string ArtistName { get; set; }
        public string AlbumName { get; set; }
        public string FolderPath { get; set; }
        public string Arrangements { get; set; } = "";
        public float LengthSeconds { get; set; }
        public string LeadGuitarTuning { get; set; }
        public string RhythmGuitarTuning { get; set; }
        public string BassGuitarTuning { get; set; }
        public int BestDetectedNotes { get; set; } = 0;
        public int BestTotalNotes { get; set; } = 0;
        public float[] SongDifficulty { get; set; }
        [XmlIgnore]
        [JsonIgnore]
        public SongStatsEntry[] Stats { get; set; } = new SongStatsEntry[Enum.GetValues(typeof(ESongInstrumentType)).Length];

        public bool HasTag(string tag)
        {
            foreach (ESongInstrumentType type in Enum.GetValues(typeof(ESongInstrumentType)))
            {
                if (HasTag(tag, type))
                    return true;
            }

            return false;
        }

        public bool HasTag(string tag, ESongInstrumentType instrument)
        {
            if (Stats[(int)instrument] == null)
                return false;

            if (Stats[(int)instrument].Tags == null)
                return false;

            return Stats[(int)instrument].Tags.Contains(tag);
        }
    }

    public class SongIndex
    {   public List<SongIndexEntry> Songs { get; private set; } = new();
        public SongStats[] Stats = new SongStats[Enum.GetValues(typeof(ESongInstrumentType)).Length];
        public string BasePath { get; private set; }

        Dictionary<string, int> tagDict = new Dictionary<string, int>();

        static int numInstrumentTypes = Enum.GetValues(typeof(ESongInstrumentType)).Length;

        public IEnumerable<string> AllTags
        {
            get
            {
                return tagDict.OrderByDescending(t => t.Value).Select(t => t.Key);
            }
        }

        public void AddTag(string tag)
        {
            if (tagDict.ContainsKey(tag))
                tagDict[tag]++;
            else
                tagDict[tag] = 1;
        }

        public SongIndex(string basePath, bool forceRescan)
        {
            this.BasePath = basePath;

            Logger.Log("Song path is: " + basePath);

            if (!string.IsNullOrEmpty(basePath))
            {
                string indexFile = Path.Combine(basePath, "index.json");

                if (File.Exists(indexFile) && !forceRescan)
                {
                    Logger.Log("Loading songs from index.json");

                    using (Stream indexStream = File.OpenRead(indexFile))
                    {
                        Songs = JsonSerializer.Deserialize<List<SongIndexEntry>>(indexStream);

                        if (Songs != null)
                        {
                            // Quick check for valid values
                            foreach (var song in Songs)
                            {
                                if (song.SongDifficulty == null)
                                {
                                    song.SongDifficulty = new float[numInstrumentTypes];
                                }
                                else if (song.SongDifficulty.Length != numInstrumentTypes)
                                {
                                    var old = song.SongDifficulty;

                                    song.SongDifficulty = new float[numInstrumentTypes];

                                    Array.Copy(old, song.SongDifficulty, old.Length);
                                }
                            }
                        }
                    }
                }
                else
                {
                    Logger.Log("Initiating rescan");

                    if (Directory.Exists(basePath))
                    {
                        IndexFolder(basePath);

                        using (Stream indexStream = File.Create(indexFile))
                        {
                            JsonSerializer.Serialize(indexStream, Songs);
                        }
                    }
                    else
                    {
                        Logger.Log("Song folder does not exist");
                    }
                }

                tagDict["*"] = 1;

                foreach (ESongInstrumentType type in Enum.GetValues(typeof(ESongInstrumentType)))
                {
                    Stats[(int)type] = SongStats.Load(basePath, type);

                    Dictionary<string, SongStatsEntry> statsDict = new();

                    foreach (SongStatsEntry entry in Stats[(int)type].Songs)
                    {
                        statsDict[entry.Song] = entry;

                        if (entry.Tags != null)
                        {
                            foreach (string tag in entry.Tags)
                            {
                                AddTag(tag);
                            }
                        }
                    }

                    foreach (SongIndexEntry indexEntry in Songs)
                    {
                        if (statsDict.ContainsKey(indexEntry.FolderPath))
                        {
                            indexEntry.Stats[(int)type] = statsDict[indexEntry.FolderPath];
                        }
                    }
                }
            }

            Logger.Log("Loaded " + Songs.Count + " songs");
        }

        public SongStatsEntry GetSongStats(SongIndexEntry song, ESongInstrumentType instrumentType)
        {
            SongStatsEntry stats = Stats[(int)instrumentType].Songs.Where(s => s.Song == song.FolderPath).FirstOrDefault();

            if (stats == null)
            {
                stats = new SongStatsEntry { Song = song.FolderPath };

                Stats[(int)instrumentType].Songs.Add(stats);
            }

            if (song.Stats[(int)instrumentType] == null)
            {
                song.Stats[(int)instrumentType] = stats;
            }

            return stats;
        }

        void IndexFolder(string folderPath)
        {
            foreach (string subfolder in Directory.GetDirectories(folderPath))
            {
                IndexFolder(subfolder);
            }

            string songFile = Path.Combine(folderPath, "song.json");

            if (File.Exists(songFile))
            {
                try
                {
                    AddSong(folderPath);
                }
                catch (Exception ex)
                {
                    Logger.Log("Failed to add song [" + folderPath + "] with error: " + ex.ToString());
                }
            }
        }

        void AddSong(string songPath)
        {
            using (Stream songStream = File.OpenRead(Path.Combine(songPath, "song.json")))
            {
                SongData song = JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);

                if (song != null)
                {
                    SongIndexEntry indexEntry = new SongIndexEntry()
                    {
                        SongName = song.SongName,
                        ArtistName = song.ArtistName,
                        AlbumName = song.AlbumName,
                        FolderPath = Path.GetRelativePath(BasePath, songPath),
                        LengthSeconds = song.SongLengthSeconds,
                        SongDifficulty = new float[numInstrumentTypes]
                    };

                    foreach (SongInstrumentPart part in song.InstrumentParts.OrderBy(s => s.InstrumentType))
                    {
                        char partChar = '\0';

                        if (indexEntry.SongDifficulty[(int)part.InstrumentType] == 0)
                        {
                            indexEntry.SongDifficulty[(int)part.InstrumentType] = part.SongDifficulty;
                        }

                        if (part.InstrumentType == ESongInstrumentType.LeadGuitar)
                        {
                            partChar = 'L';

                            if (string.IsNullOrEmpty(indexEntry.LeadGuitarTuning))
                            {
                                indexEntry.LeadGuitarTuning = GetTuning(song, part);
                            }
                        }
                        else if (part.InstrumentType == ESongInstrumentType.RhythmGuitar)
                        {
                            partChar = 'R';

                            indexEntry.RhythmGuitarTuning = GetTuning(song, part);
                        }
                        else if (part.InstrumentType == ESongInstrumentType.BassGuitar)
                        {
                            partChar = 'B';

                            if (string.IsNullOrEmpty(indexEntry.BassGuitarTuning))
                            {
                                indexEntry.BassGuitarTuning = GetTuning(song, part);
                            }
                        }
                        else if (part.InstrumentType == ESongInstrumentType.Drums)
                        {
                            partChar = 'D';
                        }
                        else if (part.InstrumentType == ESongInstrumentType.Keys)
                        {
                            partChar = 'K';
                        }
                        else if (part.InstrumentType == ESongInstrumentType.Vocals)
                        {
                            partChar = 'V';
                        }

                        if (!indexEntry.Arrangements.Contains(partChar))
                        {
                            indexEntry.Arrangements += partChar;
                        }
                    }

                    Songs.Add(indexEntry);
                }
            }
        }

        string GetTuning(SongData song, SongInstrumentPart part)
        {
            return part.Tuning.GetTuning() + ((part.CapoFret > 0) ? (" C" + part.CapoFret) : "") + ((song.A440CentsOffset != 0) ? "*" : "");
        }

        public string GetSongPath(SongIndexEntry indexEntry)
        {
            string folder = indexEntry.FolderPath;

            if (Path.DirectorySeparatorChar != '\\')
            {
                folder = folder.Replace('\\', Path.DirectorySeparatorChar);
            }           

            return Path.Combine(BasePath, folder);
        }

        public string GetAlbumPath(SongIndexEntry indexEntry)
        {
            return Path.Combine(GetSongPath(indexEntry), "albumart.png");
        }

        public UIImage GetAlbumImage(SongIndexEntry indexEntry)
        {
            UIImage image = null;

            try
            {
                using (Stream inputStream = File.OpenRead(GetAlbumPath(indexEntry)))
                {
                    image = new UIImage(inputStream);
                }
            }
            catch
            {
                image = new UIImage(Layout.Current.GetImage("SingleWhitePixel"));
            }

            return image;
        }

        public SongData GetSongData(SongIndexEntry indexEntry)
        {
            try
            {
                using (Stream songStream = File.OpenRead(Path.Combine(GetSongPath(indexEntry), "song.json")))
                {
                    return JsonSerializer.Deserialize<SongData>(songStream, SerializationUtil.CondensedSerializerOptions);
                }
            }
            catch
            {

            }

            return null;
        }

        public void SaveStats(ESongInstrumentType type)
        {
            Stats[(int)type].Save();
        }

        public void SaveStats()
        {
            for (int i = 0; i < Stats.Length; i++)
            {
                if (Stats[i].Songs.Count > 0)
                    Stats[i].Save();
            }
        }
    }

    public class SongStatsEntry
    {
        public string Song { get; set; }
        public DateTime LastPlayed { get; set; } = DateTime.MinValue;
        public int NumPlays { get; set; } = 0;
        public int BestDetectedNotes { get; set; } = 0;
        public int BestTotalNotes { get; set; } = 0;
        public List<string> Tags { get; set; } = null;

        public void AddTag(string tag)
        {
            if (Tags == null)
                Tags = new List<string>();

            if (!Tags.Contains(tag))
                Tags.Add(tag);
        }

        public void RemoveTag(string tag)
        {
            if (Tags == null)
                return;

            Tags.Remove(tag);

            if (Tags.Count == 0)
                Tags = null;
        }
    }

    public class SongStats
    {
        public List<SongStatsEntry> Songs { get; set; } = new List<SongStatsEntry>();

        string filename = null;

        public static SongStats Load(string basePath, ESongInstrumentType instrumentType)
        {
            SongStats stats = new SongStats();

            string statsFile = Path.Combine(basePath, "stats" + instrumentType + ".json");

            SongStats loaded = TryLoad(statsFile);

            // Unreadable: moved aside (so the next save doesn't back it up over the good backup), then the backup
            if ((loaded == null) && File.Exists(statsFile))
            {
                try
                {
                    File.Move(statsFile, statsFile + ".bad", overwrite: true);

                    Logger.Log("Stats file " + statsFile + " unreadable: kept as .bad, trying the backup");
                }
                catch (Exception ex)
                {
                    Logger.Log("Stats file " + statsFile + " unreadable and couldn't be moved aside: " + ex.Message);
                }

                loaded = TryLoad(statsFile + ".bak");
            }

            if (loaded != null)
                stats = loaded;

            stats.filename = statsFile;

            return stats;
        }

        static SongStats TryLoad(string file)
        {
            if (!File.Exists(file))
                return null;

            try
            {
                using (Stream statStream = File.OpenRead(file))
                {
                    return JsonSerializer.Deserialize<SongStats>(statStream);
                }
            }
            catch (Exception ex)
            {
                Logger.Log("Couldn't read stats file " + file + ": " + ex.Message);

                return null;
            }
        }

        /// <summary>
        /// Writes a new file, flushed to disk, then renames it over the old one, which is kept as a backup first: a write
        /// cut short leaves the last good stats in one of them.
        /// </summary>
        public void Save()
        {
            if (string.IsNullOrEmpty(filename))
            {
                throw new InvalidOperationException();
            }

            string tempFile = filename + ".tmp";

            try
            {
                using (FileStream tempStream = new FileStream(tempFile, FileMode.Create, FileAccess.Write))
                {
                    JsonSerializer.Serialize(tempStream, this);

                    tempStream.Flush(flushToDisk: true);
                }

                if (File.Exists(filename))
                    File.Copy(filename, filename + ".bak", overwrite: true);

                File.Move(tempFile, filename, overwrite: true);
            }
            catch (Exception ex)
            {
                // Not saving stats isn't worth failing what saved them (loading a song)
                Logger.Log("Couldn't save stats file " + filename + ": " + ex.Message);
            }
        }
    }
}
