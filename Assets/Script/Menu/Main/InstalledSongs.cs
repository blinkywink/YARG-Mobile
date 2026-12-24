#if UNITY_IOS || YARG_MOBILE_UI
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core.Song;
using YARG.Song;

namespace YARG.Menu.Main
{
    /// <summary>
    /// YARG iOS port: the songs on this device, for the "Get Songs" screen. Starts as the song library
    /// and follows the downloads and deletions made since, which the library only learns of in the next scan.
    /// </summary>
    public sealed class InstalledSongs
    {
        public sealed class Song
        {
            public string Name;
            public string Artist;
            public string Charter;
            public string Location; // A file, or the folder of the song
            public bool IsPack; // One of the songs in a Rock Band file
            public string Key;
        }

        private readonly List<Song> _songs = new();
        private readonly HashSet<string> _keys = new();

        public InstalledSongs()
        {
            foreach (var entry in SongContainer.UnfilteredSongs)
            {
                _songs.Add(new Song
                {
                    Name = Shown(entry.Name),
                    Artist = Shown(entry.Artist),
                    Charter = Shown(entry.Charter),
                    Location = Path.GetFullPath(entry.ActualLocation),
                    IsPack = entry.SubType is EntryType.CON or EntryType.ExCON,
                    Key = MakeKey(entry.Name.Original, entry.Artist.Original),
                });
            }
            Changed();
        }

        /// <summary>Whether a song of that name by that artist is installed, whoever charted it.</summary>
        public bool Has(string name, string artist) => _keys.Contains(MakeKey(name, artist));

        /// <summary>The songs with all of the words in their name, artist or charter, by name.</summary>
        public List<Song> Find(string text)
        {
            string[] words = Simplify(text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return _songs.Where(song =>
            {
                string all = $"{song.Key}\n{Simplify(song.Charter)}";
                return words.All(word => all.IndexOf(word, StringComparison.Ordinal) >= 0);
            }).ToList();
        }

        public void Add(SongDownloader.Song song)
        {
            string location = Path.GetFullPath(song.FilePath);
            if (_songs.Any(other => other.Location == location))
            {
                return;
            }

            _songs.Add(new Song
            {
                Name = song.Name,
                Artist = song.Artist,
                Charter = song.Charter,
                Location = location,
                Key = MakeKey(song.Name, song.Artist),
            });
            Changed();
        }

        /// <summary>Deletes the song from the device. Returns why not when it can't be.</summary>
        public string Delete(Song song)
        {
            // Never anything but what is inside of the Songs folder
            string folder = Path.GetFullPath(SongDownloader.SongsFolder).TrimEnd(Path.DirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            string inside = song.Location + Path.DirectorySeparatorChar;
            if (!song.Location.StartsWith(folder, StringComparison.Ordinal) || inside == folder)
            {
                return "This song is not in a folder of its own. Delete it in the Files app.";
            }
            if (song.IsPack || _songs.Any(other => other != song &&
                (other.Location == song.Location || other.Location.StartsWith(inside, StringComparison.Ordinal))))
            {
                return "This song is stored together with others. Delete it in the Files app.";
            }

            if (Directory.Exists(song.Location))
            {
                Directory.Delete(song.Location, true);
            }
            else if (File.Exists(song.Location))
            {
                File.Delete(song.Location);
            }

            _songs.Remove(song);
            Changed();
            return null;
        }

        private void Changed()
        {
            _songs.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            _keys.Clear();
            foreach (var song in _songs)
            {
                _keys.Add(song.Key);
            }
        }

        private static string Shown(SortString text) => SongDownloader.Clean(text.Original, "Unknown");

        private static string MakeKey(string name, string artist) => $"{Simplify(name)}\n{Simplify(artist)}";

        // Without tags, accents, capitals and extra spaces, which differ between charts of a song
        private static string Simplify(string text)
        {
            return new SortString(text ?? "").SearchStr.Replace('\u2019', '\'').Trim().ToLowerInvariant();
        }
    }
}
#endif
