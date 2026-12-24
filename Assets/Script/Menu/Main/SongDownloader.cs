#if UNITY_IOS || YARG_MOBILE_UI
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;
using YARG.Helpers;

namespace YARG.Menu.Main
{
    /// <summary>
    /// YARG iOS port: searches Chorus Encore (enchor.us) for songs with a guitar part and downloads
    /// them into the Songs folder as .sng files, the same way its desktop app (Bridge) does.
    /// </summary>
    public static class SongDownloader
    {
        private const string SEARCH_URL = "https://api.enchor.us/search";
        private const string FILES_URL = "https://files.enchor.us/";
        private const string SNG_HEADER = "SNGPKG";
        private const int SEARCH_TIMEOUT = 20;
        private const int MAX_NAME_BYTES = 180; // The file system allows 255 for the whole name

        private static readonly Regex _md5 = new("^[a-f0-9]{32}$");
        private static readonly char[] _badCharacters = { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };

        public sealed class Song
        {
            public string Md5;
            public string Name;
            public string Artist;
            public string Charter;
            public int LengthSeconds;
            public int Difficulty; // -1 when not given
            public bool HasVideo;

            public string FilePath => Path.Combine(SongsFolder, FileName(this));
            public bool IsDownloaded => File.Exists(FilePath);
        }

        public static string SongsFolder => Path.Combine(PathHelper.RealPersistentDataPath, "Songs");

        /// <summary>One page of results. An empty page means there are no more.</summary>
        public static async UniTask<(List<Song> Songs, int Found, bool More)> Search(string text, int page,
            CancellationToken token)
        {
            var query = new JObject
            {
                ["search"] = text,
                ["page"] = page,
                ["instrument"] = "guitar",
                ["difficulty"] = null,
                ["drumType"] = null,
                ["drumsReviewed"] = false,
                ["sort"] = null,
                ["source"] = "website",
            };

            using var request = new UnityWebRequest(SEARCH_URL, UnityWebRequest.kHttpVerbPOST);
            request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(query.ToString(Formatting.None)));
            request.downloadHandler = new DownloadHandlerBuffer();
            request.SetRequestHeader("Content-Type", "application/json");
            request.timeout = SEARCH_TIMEOUT;
            await request.SendWebRequest().WithCancellation(token);

            var response = JObject.Parse(request.downloadHandler.text);
            var data = response["data"] as JArray ?? new JArray();
            var songs = new List<Song>();
            foreach (var item in data.OfType<JObject>())
            {
                string md5 = Text(item["md5"]);
                bool hasGuitar = (item["notesData"] as JObject)?["instruments"] is JArray instruments &&
                    instruments.Any(i => Text(i) == "guitar");
                if (!hasGuitar || !_md5.IsMatch(md5))
                {
                    continue;
                }

                songs.Add(new Song
                {
                    Md5 = md5,
                    Name = Clean(Text(item["name"]), "Unknown song"),
                    Artist = Clean(Text(item["artist"]), "Unknown artist"),
                    Charter = Clean(Text(item["charter"]), "Unknown charter"),
                    LengthSeconds = (int) (Number(item["song_length"], 0) / 1000),
                    Difficulty = (int) Number(item["diff_guitar"], -1),
                    HasVideo = Text(item["hasVideoBackground"]) == bool.TrueString,
                });
            }

            return (songs, (int) Number(response["found"], songs.Count), data.Count > 0);
        }

        /// <summary>
        /// Downloads a song. It only appears in the Songs folder once it is complete, so a download
        /// that is cut off never leaves a broken song behind.
        /// </summary>
        public static async UniTask Download(Song song, IProgress<float> progress, CancellationToken token)
        {
            string target = song.FilePath;
            string temp = Path.Combine(Application.temporaryCachePath, song.Md5 + ".download");

            // Videos can be many times the size of the song, and there is a version without
            string url = FILES_URL + song.Md5 + (song.HasVideo ? "_novideo" : "") + ".sng";

            try
            {
                using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET))
                {
                    request.downloadHandler = new DownloadHandlerFile(temp, false);
                    await request.SendWebRequest().ToUniTask(progress, PlayerLoopTiming.Update, token);
                }

                await UniTask.RunOnThreadPool(() =>
                {
                    if (!IsSongFile(temp))
                    {
                        throw new InvalidDataException("The downloaded file is not a song");
                    }

                    Directory.CreateDirectory(SongsFolder);
                    if (!File.Exists(target))
                    {
                        File.Move(temp, target);
                    }
                });
            }
            finally
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
        }

        private static bool IsSongFile(string path)
        {
            using var stream = File.OpenRead(path);
            foreach (char expected in SNG_HEADER)
            {
                if (stream.ReadByte() != expected)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// "Artist - Name (Charter) [id].sng". The id keeps two versions of a song apart.
        /// </summary>
        public static string FileName(Song song)
        {
            var name = new StringBuilder();
            int bytes = 0;
            string full = $"{song.Artist} - {song.Name} ({song.Charter})";
            for (int i = 0; i < full.Length; i++)
            {
                // Emoji and the like take two chars, which must not be split
                int length = char.IsHighSurrogate(full[i]) && i + 1 < full.Length ? 2 : 1;
                string character = full.Substring(i, length);
                i += length - 1;
                if (char.IsControl(character[0]) || Array.IndexOf(_badCharacters, character[0]) >= 0)
                {
                    character = "_";
                }

                bytes += Encoding.UTF8.GetByteCount(character);
                if (bytes > MAX_NAME_BYTES)
                {
                    break;
                }
                name.Append(character);
            }

            // Files starting with a dot are hidden
            return $"{name.ToString().Trim().TrimStart('.')} [{song.Md5.Substring(0, 8)}].sng";
        }

        /// <summary>Names can contain colour tags, which are not part of the name.</summary>
        internal static string Clean(string text, string fallback)
        {
            text = Regex.Replace(text, "<[^<>]*>", "").Trim();
            return text.Length > 0 ? text : fallback;
        }

        private static string Text(JToken token)
        {
            return token is JValue { Value: not null } value ? value.Value.ToString() : "";
        }

        private static double Number(JToken token, double fallback)
        {
            return token is { Type: JTokenType.Integer or JTokenType.Float } ? token.Value<double>() : fallback;
        }
    }
}
#endif
