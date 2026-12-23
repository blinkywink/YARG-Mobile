#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Menu.MusicLibrary;

namespace YARG.Song
{
    /// <summary>
    /// Rescans the songs when coming back to the game after the Songs folder was changed in the
    /// Files app. (Every start of the game does a full scan too, see LoadingScreen.)
    /// </summary>
    public sealed class IosSongFolderWatcher : MonoBehaviour
    {
        private static (int Count, long Newest) _scanned;
        private bool _checking;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var go = new GameObject("[Song Folder Watcher]");
            DontDestroyOnLoad(go);
            go.AddComponent<IosSongFolderWatcher>();
        }

        /// <summary>Called right before every scan, so changes made during it are still noticed.</summary>
        public static async UniTask MarkScanned()
        {
            string folder = SongsFolder;
            _scanned = await UniTask.RunOnThreadPool(() => ReadFolder(folder));
        }

        private static string SongsFolder => Path.Combine(PathHelper.RealPersistentDataPath, "Songs");

        private void OnApplicationPause(bool paused)
        {
            if (!paused && !_checking)
            {
                Check().Forget();
            }
        }

        private async UniTaskVoid Check()
        {
            _checking = true;
            try
            {
                // Mid-song or still starting up; the next return to the game checks again
                if (GlobalVariables.Instance.CurrentScene != SceneIndex.Menu)
                {
                    return;
                }

                string folder = SongsFolder;
                var current = await UniTask.RunOnThreadPool(() => ReadFolder(folder));
                if (current == _scanned || LoadingScreen.IsActive ||
                    GlobalVariables.Instance.CurrentScene != SceneIndex.Menu)
                {
                    return;
                }

                // The open music library has to stop its preview and refresh its list as well
                var library = FindAnyObjectByType<MusicLibraryMenu>();
                if (library != null)
                {
                    library.RefreshSongs();
                    return;
                }

                using var context = new LoadingContext();
                await SongContainer.RunRefresh(false, context);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to check the Songs folder for changes!");
            }
            finally
            {
                _checking = false;
            }
        }

        private static (int Count, long Newest) ReadFolder(string folder)
        {
            int count = 0;
            long newest = 0;
            var info = new DirectoryInfo(folder);
            if (info.Exists)
            {
                foreach (var entry in info.EnumerateFileSystemInfos("*", PathHelper.SafeSearchOptions))
                {
                    count++;
                    newest = Math.Max(newest, entry.LastWriteTimeUtc.Ticks);
                }
            }
            return (count, newest);
        }
    }
}
#endif
