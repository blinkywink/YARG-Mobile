using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG
{
    /// <summary>
    /// YARG iOS port: writes down what the game was doing when its main thread stops responding.
    /// A frozen game can't log anything itself, so a background thread watches it.
    /// </summary>
    /// <remarks>
    /// The report goes to "freeze.log" (in the logs folder) before the normal log, as the normal
    /// log could be part of what is stuck.
    /// </remarks>
    public sealed class FreezeWatchdog : MonoBehaviour
    {
        private const int CHECK_INTERVAL = 500;
        private const long FREEZE_TIME = 4000;

        private static readonly Stopwatch _clock = Stopwatch.StartNew();
        private static long _lastFrame;
        private static volatile bool _suspended;
        private static volatile bool _stopped;
        private static int _mainThread;
        private static string _logPath;

        private static volatile string _step = "starting";
        private static volatile string _audioCall;
        private static volatile string _audioName;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
#if UNITY_IOS && !UNITY_EDITOR
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            _logPath = Path.Combine(PathHelper.PersistentDataPath, "logs", "freeze.log");
            Beat();

            var go = new GameObject("[Freeze Watchdog]");
            DontDestroyOnLoad(go);
            go.AddComponent<FreezeWatchdog>();

            new Thread(Watch) { Name = "Freeze Watchdog", IsBackground = true }.Start();
#endif
        }

        /// <summary>What the main thread is about to do. Pass constants, this is called every frame.</summary>
        public static void Step(string step) => _step = step;

        /// <summary>
        /// Call before anything that can wait for the audio thread, and <see cref="AudioDone"/> after.
        /// Only calls from the main thread count.
        /// </summary>
        public static void Audio(string call, string name = null)
        {
            if (Thread.CurrentThread.ManagedThreadId == _mainThread)
            {
                _audioName = name;
                _audioCall = call;
            }
        }

        public static void AudioDone()
        {
            if (Thread.CurrentThread.ManagedThreadId == _mainThread)
            {
                _audioCall = null;
            }
        }

        private static void Beat() => Interlocked.Exchange(ref _lastFrame, _clock.ElapsedMilliseconds);

        private void Update() => Beat();

        private void OnApplicationPause(bool paused)
        {
            // iOS stops the whole game in the background, which is not a freeze
            Beat();
            _suspended = paused;
        }

        private void OnDestroy() => _stopped = true;

        private static void Watch()
        {
            bool reported = false;
            while (!_stopped)
            {
                Thread.Sleep(CHECK_INTERVAL);

                long stuck = _clock.ElapsedMilliseconds - Interlocked.Read(ref _lastFrame);
                if (_suspended || stuck < FREEZE_TIME)
                {
                    if (reported)
                    {
                        reported = false;
                        Report("The game is running again");
                    }
                    continue;
                }

                if (!reported)
                {
                    reported = true;
                    string call = _audioCall;
                    string audio = call == null ? "none" : $"{call} {_audioName}";
                    Report($"The game has been stuck for {stuck} ms. Step: {_step}. Audio call: {audio}");
                }
            }
        }

        private static void Report(string message)
        {
            try
            {
                File.AppendAllText(_logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
            }
            catch (Exception)
            {
                // The normal log is still tried
            }

            YargLogger.LogWarning("[Freeze] " + message);
        }
    }
}
