using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Vocals;
using YARG.Core.Input;
using YARG.Core.IO.Ini;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Scores;
using YARG.Song;
using YARG.Playlists;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Core.Engine;
using YARG.Settings;


namespace YARG.Menu.ScoreScreen
{
    public class ScoreScreenMenu : MonoBehaviour
    {
        [SerializeField]
        private Transform _cardContainer;
        [SerializeField]
        private Image _sourceIcon;
        [SerializeField]
        private RawImage _albumCover;
        [SerializeField]
        private TextMeshProUGUI _songTitle;
        [SerializeField]
        private TextMeshProUGUI _artistName;
        [SerializeField]
        private StarView _bandStarView;
        [SerializeField]
        private TextMeshProUGUI _bandScore;
        [FormerlySerializedAs("_bandScoreNotSavedPill")]
        [SerializeField]
        private ColoredPillElement _scoreStatusPill;
        [SerializeField]
        private ScrollRect _cardScrollRect;
        [SerializeField]
        private float _horizontalScrollDuration = 0.25f;
        [SerializeField]
        private Ease _horizontalScrollEase = Ease.OutCubic;
        [SerializeField]
        private float _verticalScrollRate = 15f;

        [Space]
        [SerializeField]
        private GuitarScoreCard _guitarCardPrefab;
        [SerializeField]
        private DrumsScoreCard _drumsCardPrefab;
        [SerializeField]
        private VocalsScoreCard _vocalsCardPrefab;
        [SerializeField]
        private ProKeysScoreCard _keysCardPrefab;

        private enum ScrollDirection
        {
            Left,
            Right
        }

        private bool _analyzingReplay;
        private bool _restartingSong;
        private bool _showAdvancedStats;
        private bool _offsetModified;
        private int _humanPlayerCount;
        private string _songHashKey;
        private Dictionary<string, long> _offsets;

        private float                   _horizontalScrollStep;
        private Tween                   _horizontalScrollTween;
        private CancellationTokenSource _cancellationToken;

        private readonly List<IScoreCard<BaseStats>> _scoreCards = new();


        private void OnEnable()
        {
            var song = GlobalVariables.State.CurrentSong;

            if (GlobalVariables.State.ScoreScreenStats is null)
            {
                YargLogger.LogError("Score screen stats was null!");
                return;
            }

            var scoreScreenStats = GlobalVariables.State.ScoreScreenStats.Value;

            ShowReplayAnalysis(song, scoreScreenStats);

            _humanPlayerCount = scoreScreenStats.PlayerScores.Count(p => !p.Player.Profile.IsBot);
            _songHashKey = song.Hash.ToString();
            _offsets = SongOffsetContainer.LoadOffsets();
            // Play audience chatter, unless we are viewing a replay score
            if (SettingsManager.Settings.UseCrowdCheering.Value &&
                !GlobalVariables.State.CrowdSfxVenueOverride && !GlobalVariables.State.IsReplay)
            {
                GlobalAudioHandler.PlaySoundEffect(SfxSample.Chatter, 1.0);
            }

            // Set text
            _songTitle.text = song.Name;
            _artistName.text = song.Artist;

            var isReplay = GlobalVariables.State.IsReplay;
            var songSpeed = GlobalVariables.State.SongSpeed;
            var players = scoreScreenStats.PlayerScores.Select(static card => card.Player);
            if (!isReplay && !ScoreContainer.IsBandScoreValid(songSpeed, players))
            {
                var text = Localize.Key("Menu.ScoreScreen.BandScoreNotSaved");
                _scoreStatusPill.SetValues(text,
                    ColoredPillElement.ColoredPillPreset.HarderModifier);
                _scoreStatusPill.gameObject.SetActive(true);
            }
            else if (isReplay && GlobalVariables.State.ScoreScreenStats is {ReplayWasConsistent: false})
            {
                var text = Localize.Key("Menu.ScoreScreen.InconsistentReplay");
                _scoreStatusPill.SetValues(text,
                    ColoredPillElement.ColoredPillPreset.HarderModifier);
                _scoreStatusPill.gameObject.SetActive(true);
            }
            else
            {
                _scoreStatusPill.gameObject.SetActive(false);
            }
            // Set speed text (if not at 100% speed)
            if (!Mathf.Approximately(GlobalVariables.State.SongSpeed, 1f))
            {
                var speed = Localize.Percent(GlobalVariables.State.SongSpeed);

                _songTitle.text += $" ({speed})";
            }

            // Set the band score and stars
            _bandStarView.SetStars(scoreScreenStats.BandStars);
            _bandScore.text = scoreScreenStats.BandScore.ToString("N0");

            // Put the scores in!
            // (Without the navigation scheme below there is no way off this screen.)
            try
            {
                CreateScoreCards(scoreScreenStats);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to show the score cards!");
            }

            SetNavigationScheme();

            _sourceIcon.sprite = SongSources.SourceToIcon(song.Source);

            _cancellationToken = new CancellationTokenSource();
            _albumCover.LoadAlbumCover(song, _cancellationToken.Token, 0.2f);

            //set restarting state
            _restartingSong = false;
        }

        private void OnDisable()
        {
            // Only write back if an offset was actually toggled here; otherwise there's nothing
            // to persist and re-saving unmodified data risks clobbering entries that couldn't be
            // recovered from a corrupted file on load.
            if (_offsetModified)
            {
                SongOffsetContainer.SaveOffsets(_offsets);
            }
            MusicLibraryMenu.CurrentlyPlaying = GlobalVariables.State.CurrentSong;
            if (!Setlist.IsPlaying && !_restartingSong)
            {
                GlobalVariables.State = PersistentState.Default;
            }

            GlobalAudioHandler.StopSoundEffect(SfxSample.Chatter, 1.0);

            KillScrollTween();

            _cancellationToken?.Cancel();
            _cancellationToken?.Dispose();
            Navigator.Instance.PopScheme();
        }

        private void CreateScoreCards(ScoreScreenStats scoreScreenStats)
        {
            int fcCount = 0;
            int highScoreCount = 0;

            foreach (var score in scoreScreenStats.PlayerScores)
            {
                // Bots don't get vox
                if (!score.Player.Profile.IsBot)
                {
                    // We intentionally don't count both high score and full combo
                    if (score.Stats.IsFullCombo)
                    {
                        fcCount++;
                    }
                    else if (score.IsHighScore)
                    {
                        highScoreCount++;
                    }
                }

                IScoreCard<BaseStats> card = null;

                switch (score.Player.Profile.GameMode)
                {
                    case GameMode.FiveFretGuitar:
                    case GameMode.SixFretGuitar:
                    {
                        card = Instantiate(_guitarCardPrefab, _cardContainer);
                        ((ScoreCard<GuitarStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as GuitarStats, score.IsReplay);
                        break;
                    }
                    case GameMode.FourLaneDrums:
                    case GameMode.FiveLaneDrums:
                    case GameMode.EliteDrums:
                    {
                        card = Instantiate(_drumsCardPrefab, _cardContainer);
                        ((ScoreCard<DrumsStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as DrumsStats, score.IsReplay);
                        break;
                    }
                    case GameMode.Vocals:
                    {
                        card = Instantiate(_vocalsCardPrefab, _cardContainer);
                        ((ScoreCard<VocalsStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as VocalsStats, score.IsReplay);
                        break;
                    }
                    case GameMode.ProKeys:
                    {
                        card = Instantiate(_keysCardPrefab, _cardContainer);
                        ((ScoreCard<KeysStats>) card).Initialize(score.IsHighScore, score.Player, score.Stats as KeysStats, score.IsReplay);
                        break;
                    }
                }

                Debug.Assert(card != null, $"ScoreCard not initialized for GameMode: {score.Player.Profile.GameMode}");
                card.SetCardContents();
                _scoreCards.Add(card);
            }

            // Mark that the music library should refresh when next opened
            if (GlobalVariables.State.ScoreScreenStats.Value.PlayerScores.Any(e => !e.Player.Profile.IsBot))
            {
                MusicLibraryMenu.NeedsReload();
            }

            // Make sure to update the canvases since we *just* added the score cards
            Canvas.ForceUpdateCanvases();

            // If the scroll bar is active, make it all the way to the left
            InitializeScrollRect();

            // As a final bonus, play the appropriate full combo/high score vox samples, if we are not in a replay
            if (!GlobalVariables.State.IsReplay)
            {
                PlayScoreVox(fcCount, highScoreCount);
            }
        }

        private void KillScrollTween()
        {
            _horizontalScrollTween?.Kill();
            _horizontalScrollTween = null;
        }

        private void InitializeScrollRect()
        {
            KillScrollTween();
            _cardScrollRect.horizontalNormalizedPosition = 0f;
            SetupScrollStep();
        }

        private void SetupScrollStep()
        {
            var cardRect = _cardContainer.GetChild(0) as RectTransform;
            var layoutGroup = _cardContainer.GetComponent<HorizontalLayoutGroup>();
            _horizontalScrollStep = cardRect.rect.width + layoutGroup.spacing;
        }

        private static void PlayScoreVox(int fcCount, int highScoreCount)
        {
            if (fcCount > 0)
            {
                GlobalAudioHandler.PlayVoxSample(VoxSample.FullCombo);
                YargLogger.LogInfo("Playing full combo vox sample");
            }

            if (fcCount > 1)
            {
                YargLogger.LogDebug($"Playing full combo vox sample for {fcCount} times");
                switch (fcCount)
                {
                    case 2:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times2);
                        break;
                    case 3:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times3);
                        break;
                    case 4:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times4);
                        break;
                    case 5:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times5);
                        break;
                    case 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times6);
                        break;
                    case > 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.TimesMany);
                        break;
                }
            }

            if (highScoreCount > 0)
            {
                GlobalAudioHandler.PlayVoxSample(VoxSample.HighScore);
                YargLogger.LogInfo("Playing high score vox sample");
            }

            if (highScoreCount > 1)
            {
                switch (highScoreCount)
                {
                    case 2:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times2);
                        break;
                    case 3:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times3);
                        break;
                    case 4:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times4);
                        break;
                    case 5:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times5);
                        break;
                    case 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times6);
                        break;
                    case > 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.TimesMany);
                        break;
                }
            }
        }

#nullable enable
        private bool AnalyzeReplay(SongEntry songEntry, ReplayInfo? replayEntry)
#nullable disable
        {
            _analyzingReplay = true;

            var chart = songEntry.LoadChart();
            if (chart == null)
            {
                YargLogger.LogError("Chart did not load");
                _analyzingReplay = false;
                return true;
            }

            if (GlobalVariables.State.ScoreScreenStats.Value.PlayerScores.All(e => e.Player.Profile.IsBot))
            {
                YargLogger.LogInfo("No human players in ReplayEntry.");
                _analyzingReplay = false;
                return true;
            }

            if (replayEntry == null)
            {
                YargLogger.LogError("ReplayEntry is null");
                _analyzingReplay = false;
                return true;
            }

            if (replayEntry.CensorshipEnabled)
            {
                chart.ApplyCensorship();
            }

            var replayOptions = new ReplayReadOptions
            {
                KeepFrameTimes = GlobalVariables.VerboseReplays
            };
            var (result, data) = ReplayIO.TryLoadData(replayEntry, replayOptions);
            if (result != ReplayReadResult.Valid)
            {
                YargLogger.LogFormatError("Replay did not load. {0}", result);
                _analyzingReplay = false;
                return true;
            }

            var results = ReplayAnalyzer.AnalyzeReplay(chart, replayEntry, data);
            bool allPass = true;

            for (int i = 0; i < results.Length; i++)
            {
                var analysisResult = results[i];

                // Always print the stats in debug mode
#if UNITY_EDITOR || YARG_DEV_BUILD
                YargLogger.LogFormatInfo("({0}, {1}/{2}) Verification Result: {3}. Stats:\n{4}",
                    data.Frames[i].Profile.Name, data.Frames[i].Profile.CurrentInstrument,
                    data.Frames[i].Profile.CurrentDifficulty, item4: analysisResult.Passed ? "Passed" : "Failed",
                    item5: analysisResult.StatLog);
#endif

                if (!analysisResult.Passed)
                {
#if !(UNITY_EDITOR || YARG_DEV_BUILD)
                    YargLogger.LogFormatWarning("({0}, {1}/{2}) FAILED verification. Stats:\n{3}",
                        data.Frames[i].Profile.Name, data.Frames[i].Profile.CurrentInstrument,
                        data.Frames[i].Profile.CurrentDifficulty, item4: analysisResult.StatLog);
#endif
                    _analyzingReplay = false;
                    allPass = false;
                }
            }

            _analyzingReplay = false;
            return allPass;
        }

        private NavigationScheme.Entry _continueButtonEntry;
        private NavigationScheme.Entry _endEarlyButtonEntry;
        private NavigationScheme.Entry _restartButtonEntry;
        private NavigationScheme.Entry _viewReplayButtonEntry;
        private NavigationScheme.Entry _showAdvancedButtonEntry;
        private NavigationScheme.Entry _removeFavoriteButtonEntry;
        private NavigationScheme.Entry _addFavoriteButtonEntry;
        private NavigationScheme.Entry _toggleOffsetEntry;
        private NavigationScheme.Entry _scrollLeftEntry;
        private NavigationScheme.Entry _scrollRightEntry;
        private NavigationScheme.Entry _scrollUpEntry;
        private NavigationScheme.Entry _scrollDownEntry;

        private void SetNavigationScheme()
        {
            var song = GlobalVariables.State.CurrentSong;
            _continueButtonEntry = new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Continue", () =>
                {
                    if (!_analyzingReplay)
                    {
                        if (Setlist.TryAdvance(out var nextSong))
                        {
                            // Reset CurrentSong and launch back into the Gameplay scene
                            GlobalVariables.State.SetPlaybackSong(nextSong);
                            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
                        }
                        else
                        {
                            if (GlobalVariables.State.IsReplay)
                            {
                                GlobalVariables.State.CurrentReplay = null;
                            }

                            Setlist.EndShow();
                            GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
                        }
                    }
                });

            _endEarlyButtonEntry = new NavigationScheme.Entry(MenuAction.Red, "Menu.ScoreScreen.EndSetlistEarly", () =>
            {
                Setlist.EndShow();
                GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
            });

            _viewReplayButtonEntry = new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ScoreScreen.ViewReplay", () =>
            {
                        _restartingSong = true;
                        // Not null, isReplay is only true if CurrentReplay is defined.
                        GlobalVariables.State.SongSpeed = GlobalVariables.State.CurrentReplay!.SongSpeed;
                        GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
            });

            _restartButtonEntry = new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ScoreScreen.RestartSong", () =>
            {
                _restartingSong = true;
                GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
            });

            _addFavoriteButtonEntry = new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.Popup.Item.AddToFavorites", () =>
                {
                    YargLogger.LogInfo("added favorite");
                    PlaylistContainer.FavoritesPlaylist.AddSong(song);
                    UpdateNavigationScheme(true);
                });

            _removeFavoriteButtonEntry = new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.Popup.Item.RemoveFromFavorites", () =>
                {
                    YargLogger.LogInfo("removed favorite");
                    PlaylistContainer.FavoritesPlaylist.RemoveSong(song);
                    UpdateNavigationScheme(true);
                });

            UpdateShowAdvancedButton();

            UpdateAddOffsetButton();

            _scrollLeftEntry = new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.Scroll", context =>
                {
                    ScrollScoresHorizontal(ScrollDirection.Left, context.IsRepeat);
                });

            _scrollRightEntry = new NavigationScheme.Entry(MenuAction.Right, "Menu.Common.Scroll", context =>
                {
                    ScrollScoresHorizontal(ScrollDirection.Right, context.IsRepeat);
                });

            _scrollUpEntry = new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Scroll", context =>
                {
                    ScrollScoreCard(context.Player, _verticalScrollRate);
                });

            _scrollDownEntry = new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Scroll", context =>
                {
                    ScrollScoreCard(context.Player, -1 * _verticalScrollRate);
                });

            UpdateNavigationScheme();
        }
        private void ScrollScoresHorizontal(ScrollDirection direction, bool isHeld)
        {
            float scrollableWidth = _cardScrollRect.ScrollableWidth();
            bool canScroll = scrollableWidth > 0f;
            if (!canScroll)
            {
                return;
            }

            // If dpad is held, ignore repeated inputs while tween is active
            bool isTweenActive = _horizontalScrollTween != null;
            if (isHeld && isTweenActive)
            {
                return;
            }

            float startPos = _cardScrollRect.horizontalNormalizedPosition;
            float directionMultiplier = direction == ScrollDirection.Right ? 1f : -1f;
            float targetPos = Mathf.Clamp(startPos + directionMultiplier * _horizontalScrollStep / scrollableWidth, 0f, 1f);

            if (targetPos == startPos)
            {
                return;
            }

            SmoothScrollTo(targetPos);
        }

        private void SmoothScrollTo(float targetPos)
        {
            KillScrollTween();
            _horizontalScrollTween = _cardScrollRect
                .DOHorizontalNormalizedPos(targetPos, _horizontalScrollDuration)
                .SetEase(_horizontalScrollEase)
                .SetUpdate(true)
                .OnComplete(() => _horizontalScrollTween = null);
        }

        private void ScrollScoreCard(Player.YargPlayer player, float delta)
        {
            var card = _scoreCards.FirstOrDefault(card => card.Player == player);
            card?.ScrollStats(delta);
        }

        private void ToggleAdvancedStats()
        {
            _showAdvancedStats = !_showAdvancedStats;
            UpdateShowAdvancedButton();

            foreach (var scoreCard in _scoreCards)
            {
                scoreCard.SetAdvancedStatsShown(_showAdvancedStats);
            }

            UpdateNavigationScheme(true);
        }

        private void UpdateShowAdvancedButton()
        {
            var key = _showAdvancedStats ? "Menu.ScoreScreen.HideAdvanced" : "Menu.ScoreScreen.ShowAdvanced";
            _showAdvancedButtonEntry = new NavigationScheme.Entry(MenuAction.Orange, key, ToggleAdvancedStats);
        }

        private void ToggleOffsetToJson()
        {
            var offset = GlobalVariables.State.ScoreScreenStats.Value.MeanAverageOffset;

            var offsetMs = (long)Math.Round(offset * 1000);

            if (_offsetModified)
            {
                ToastManager.ToastSuccess($"{offsetMs}ms offset removed");
                AddSongOffsetJson(_songHashKey, -offsetMs);
            }
            else
            {
                ToastManager.ToastSuccess($"{offsetMs}ms offset added");
                AddSongOffsetJson(_songHashKey, offsetMs);
            }
            _offsetModified = !_offsetModified;
            UpdateAddOffsetButton();
            UpdateNavigationScheme(true);
        }

        private void AddSongOffsetJson(string hashKey, long offsetMilliseconds)
        {
            _offsets.TryGetValue(hashKey, out var existing);
            var newValue = existing + offsetMilliseconds;

            if (newValue == 0)
            {
                _offsets.Remove(hashKey);
            }
            else
            {
                _offsets[hashKey] = newValue;
            }
        }


        private void UpdateAddOffsetButton()
        {
            var key = _offsetModified ? "Menu.ScoreScreen.RemoveSongOffset" : "Menu.ScoreScreen.AddSongOffset";
            // Make offset button holdable, 1 second
            _toggleOffsetEntry = new NavigationScheme.Entry(
                MenuAction.Select,
                key,
                () => { }, // tap does nothing
                holdSeconds: 1f,
                onHoldHandler: ToggleOffsetToJson
            );
        }

        private void UpdateNavigationScheme(bool reset = false)
        {
            if (reset)
            {
                Navigator.Instance.PopScheme();
            }

            List<NavigationScheme.Entry> buttons = new()
            {
                _continueButtonEntry,
            };

            var isReplay = GlobalVariables.State.IsReplay;
            var song = GlobalVariables.State.CurrentSong;
            var isFavorited = PlaylistContainer.FavoritesPlaylist.ContainsSong(song);

            if (isReplay)
            {
                buttons.Add(_viewReplayButtonEntry);
            }
            else
            {
                buttons.Add(_restartButtonEntry);
            }

            if (isFavorited)
            {
                buttons.Add(_removeFavoriteButtonEntry);
            }
            else
            {
                buttons.Add(_addFavoriteButtonEntry);
            }

            if (_scoreCards.Any(card => card is not ScoreCard<VocalsStats>))
            {
                buttons.Add(_showAdvancedButtonEntry);
            }

            if (Setlist.HasNext)
            {
                buttons.Insert(1, _endEarlyButtonEntry);
            }

            // Now doesn't look so great when changing quickly quickly between advanced stats
            var showMeanOffset = SettingsManager.Settings.ShowMeanSongOffsetCalibration.Value switch
            {
                ShowMeanSongOffsetCalibrationMode.Always        => true,
                ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer => _humanPlayerCount == 1,
                _                                                => false,
            };

            if (showMeanOffset && _showAdvancedStats)
            {
                buttons.Add(_toggleOffsetEntry);
            }

#if UNITY_IOS || UNITY_ANDROID || YARG_MOBILE_UI
            // Enter and Escape on a keyboard (Start and Red) leave this screen too
            buttons.Add(new NavigationScheme.Entry(MenuAction.Start, "Menu.Common.Continue",
                () => _continueButtonEntry.Invoke(), hide: true));
            if (!Setlist.HasNext)
            {
                buttons.Add(new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Continue",
                    () => _continueButtonEntry.Invoke(), hide: true));
            }
#endif

            buttons.Add(_scrollLeftEntry);
            buttons.Add(_scrollRightEntry);
            buttons.Add(_scrollUpEntry);
            buttons.Add(_scrollDownEntry);
            _ = Navigator.Instance.PushScheme(new(buttons, true));
#if UNITY_IOS || UNITY_ANDROID || YARG_MOBILE_UI
            RebuildTouchRow(buttons);
#endif
        }

        private void ShowReplayAnalysis(SongEntry song, ScoreScreenStats scoreScreenStats)
        {
#if UNITY_EDITOR || YARG_NIGHTLY_BUILD || YARG_TEST_BUILD
            if (GlobalVariables.State.IsReplay)
            {
                return;
            }
            try
            {
                if (!AnalyzeReplay(song, scoreScreenStats.ReplayInfo))
                {
                    var dialog = DialogManager.Instance.ShowMessage("Inconsistent Replay Results!",
                        "The replay analysis for this run produced inconsistent results to the actual gameplay.\n" +
                        "Please report this issue to the YARG developers on GitHub or Discord.\n\n" +
                        $"Chart Hash: {song.Hash}");
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Failed to analyze replay! Song hash: {song.Hash}");
                DialogManager.Instance.ShowMessage("Failed To Analyze Replay!",
                    "The replay analysis for this run resulted in an unexpected error.\n" +
                    "Please report this issue to the YARG developers on GitHub or Discord.\n\n" +
                    $"Chart Hash: {song.Hash}");
            }
#endif
        }

#if UNITY_IOS || UNITY_ANDROID || YARG_MOBILE_UI
        // ---- Mobile ports: portrait layout ----
        // The score screen is laid out for a wide screen: in portrait the score cards are
        // enlarged to fill the width (their stats scroll inside), the band score stays on one
        // line, and a big Continue button sits under the cards.

        private const float PORTRAIT_CARD_WIDTH = 485f;
        private const float PORTRAIT_BUTTON_HEIGHT = 150f;
        private const float PORTRAIT_ROW_HEIGHT = 120f;
        private const float LANDSCAPE_BUTTON_HEIGHT = 100f;
        private const float LANDSCAPE_BUTTON_BOTTOM = 95f;

        private RectTransform _touchRow;
        private RectTransform _accuracyLine;
        private const float PORTRAIT_ACCURACY_HEIGHT = 96f;

        /// <summary>Timing accuracy and grade counts of the first (human) player, under the cards.</summary>
        private void EnsureAccuracyLine(RectTransform scroll)
        {
            if (_accuracyLine != null)
            {
                return;
            }
            var text = new GameObject("[Accuracy]", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            _accuracyLine = text.rectTransform;
            _accuracyLine.SetParent(scroll.parent, false);
            _accuracyLine.pivot = new Vector2(0.5f, 0f);
            _accuracyLine.sizeDelta = new Vector2(0f, PORTRAIT_ACCURACY_HEIGHT);
            text.font = _songTitle.font;
            text.enableAutoSizing = true;
            text.fontSizeMin = 14f;
            text.fontSizeMax = 34f;
            text.alignment = TextAlignmentOptions.Center;
            text.raycastTarget = false;
            text.richText = true;
            var scores = GlobalVariables.State.ScoreScreenStats?.PlayerScores;
            var stats = scores?.FirstOrDefault(card => card.Player != null && !card.Player.Profile.IsBot).Stats
                ?? scores?.FirstOrDefault().Stats;
            text.text = YARG.Gameplay.HUD.TimingGrades.Summary(stats);
        }

        /// <summary>
        /// Big buttons for the score screen's other actions (the help bar's are too small to
        /// tap): every entry of the navigation scheme except Continue and scrolling.
        /// </summary>
        private void RebuildTouchRow(List<NavigationScheme.Entry> entries)
        {
            if (_cardScrollRect == null)
            {
                return;
            }
            if (_touchRow == null)
            {
                _touchRow = new GameObject("[Touch Buttons]", typeof(RectTransform)).GetComponent<RectTransform>();
                _touchRow.SetParent(_cardScrollRect.transform.parent, false);
                _touchRow.pivot = new Vector2(0.5f, 0f);
                _touchRow.sizeDelta = new Vector2(0f, PORTRAIT_ROW_HEIGHT);
                var layout = _touchRow.gameObject.AddComponent<HorizontalLayoutGroup>();
                layout.spacing = 18f;
                layout.childControlWidth = layout.childControlHeight = true;
                layout.childForceExpandWidth = layout.childForceExpandHeight = true;
                _touchRow.gameObject.SetActive(Screen.height > Screen.width);
                _portraitParentSize = Vector2.zero; // Lay it out with the rest.
            }
            foreach (Transform child in _touchRow)
            {
                Destroy(child.gameObject);
            }

            foreach (var entry in entries)
            {
                if (entry.Hide)
                {
                    continue;
                }

                var color = entry.Action switch
                {
                    MenuAction.Red    => new Color(0.92f, 0.25f, 0.3f),
                    MenuAction.Yellow => new Color(0.98f, 0.7f, 0.18f),
                    MenuAction.Blue   => new Color(0.2f, 0.5f, 1f),
                    MenuAction.Orange => new Color(1f, 0.5f, 0.15f),
                    _                 => Color.clear,
                };
                if (color.a == 0f)
                {
                    continue; // Continue (its own big button), scrolling, and the like.
                }

                var go = new GameObject("[Touch Button] " + entry.LocalizationKey, typeof(RectTransform));
                go.transform.SetParent(_touchRow, false);
                var image = go.AddComponent<Image>();
                image.color = color;
                var button = go.AddComponent<Button>();
                button.targetGraphic = image;
                var captured = entry;
                button.onClick.AddListener(() => captured.Invoke());

                var label = new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
                label.rectTransform.SetParent(go.transform, false);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = new Vector2(10f, 6f);
                label.rectTransform.offsetMax = new Vector2(-10f, -6f);
                label.font = _songTitle.font;
                label.enableAutoSizing = true;
                label.fontSizeMin = 18f;
                label.fontSizeMax = 40f;
                label.fontStyle = FontStyles.Bold;
                label.alignment = TextAlignmentOptions.Center;
                label.color = new Color(0.08f, 0.06f, 0.16f);
                label.raycastTarget = false;
                label.text = entry.DisplayName.ToUpperInvariant();
            }
        }

        private bool _portraitApplied;
        private Vector2 _portraitParentSize;
        private Vector2 _portraitAnchorMin;
        private bool _portraitSaved;
        private Vector2 _scrollOffsetMin, _scrollOffsetMax, _scrollPivot;
        private TextWrappingModes _bandScoreWrap;
        private HorizontalAlignmentOptions _bandScoreAlign;
        private Vector2 _scoreBoxPosition;
        private const float PORTRAIT_SCORE_SHIFT = 45f;
        private GameObject _bigContinue;

        private void LateUpdate()
        {
            bool portrait = Screen.height > Screen.width;
            if (_cardScrollRect == null)
            {
                return;
            }
            var scroll = (RectTransform) _cardScrollRect.transform;
            var parentSize = ((RectTransform) scroll.parent).rect.size;
            // Redone when the screen turns or the canvas is resized (it is not laid out yet
            // on the first frames).
            if (portrait == _portraitApplied && parentSize == _portraitParentSize && scroll.anchorMin == _portraitAnchorMin)
            {
                return;
            }
            _portraitApplied = portrait;
            _portraitParentSize = parentSize;
            _portraitAnchorMin = scroll.anchorMin;
            if (!_portraitSaved)
            {
                _portraitSaved = true;
                _scrollOffsetMin = scroll.offsetMin;
                _scrollOffsetMax = scroll.offsetMax;
                _scrollPivot = scroll.pivot;
                _bandScoreWrap = _bandScore.textWrappingMode;
                _bandScoreAlign = _bandScore.horizontalAlignment;
                if (_bandScore.transform.parent is RectTransform box)
                {
                    _scoreBoxPosition = box.anchoredPosition;
                }
            }

            scroll.offsetMin = _scrollOffsetMin;
            scroll.offsetMax = _scrollOffsetMax;
            scroll.pivot = _scrollPivot;
            scroll.localScale = Vector3.one;
            _bandScore.textWrappingMode = portrait ? TextWrappingModes.NoWrap : _bandScoreWrap;
            // The squeezed score box has no width: the score reads leftward from the stars.
            _bandScore.horizontalAlignment = portrait ? HorizontalAlignmentOptions.Right : _bandScoreAlign;
            EnsureBigContinue(scroll);
            // Kept just under the cards (the safe-area fitting may move the scroll view's anchors).
            // (Placed through the safe-area fitter, which owns the anchors of this canvas's
            // children, from the scroll view's own unfitted anchor.)
            float bottomAnchor = IosMenuLayout.TryGetPlacement(scroll, out var scrollMin, out _) ? scrollMin.y : scroll.anchorMin.y;
            var buttonRect = (RectTransform) _bigContinue.transform;
            if (portrait)
            {
                IosMenuLayout.Place(buttonRect, new Vector2(0.06f, bottomAnchor), new Vector2(0.94f, bottomAnchor));
                buttonRect.sizeDelta = new Vector2(0f, PORTRAIT_BUTTON_HEIGHT);
                buttonRect.anchoredPosition = new Vector2(0f, _scrollOffsetMin.y + 15f);
            }
            else
            {
                // Bottom right, above the help bar
                IosMenuLayout.Place(buttonRect, new Vector2(0.78f, 0f), new Vector2(0.98f, 0f));
                buttonRect.sizeDelta = new Vector2(0f, LANDSCAPE_BUTTON_HEIGHT);
                buttonRect.anchoredPosition = new Vector2(0f, LANDSCAPE_BUTTON_BOTTOM);
            }
            if (_touchRow != null)
            {
                // The other actions (restart, favourite, advanced...) in a row above it.
                _touchRow.gameObject.SetActive(portrait);
                IosMenuLayout.Place(_touchRow, new Vector2(0.06f, bottomAnchor), new Vector2(0.94f, bottomAnchor));
                _touchRow.anchoredPosition = new Vector2(0f, _scrollOffsetMin.y + 15f + PORTRAIT_BUTTON_HEIGHT + 20f);
            }
            EnsureAccuracyLine(scroll);
            _accuracyLine.gameObject.SetActive(portrait);
            IosMenuLayout.Place(_accuracyLine, new Vector2(0.04f, bottomAnchor), new Vector2(0.96f, bottomAnchor));
            _accuracyLine.anchoredPosition = new Vector2(0f,
                _scrollOffsetMin.y + 15f + PORTRAIT_BUTTON_HEIGHT + 20f + PORTRAIT_ROW_HEIGHT + 12f);
            // Its box was laid out for a wide header: in portrait the score sits further left,
            // clear of the band stars.
            if (_bandScore.transform.parent is RectTransform scoreBox)
            {
                scoreBox.anchoredPosition = _scoreBoxPosition + (portrait ? new Vector2(-PORTRAIT_SCORE_SHIFT, 0f) : Vector2.zero);
            }
            if (!portrait)
            {
                return;
            }

            // Room for the button below; the rest is filled by the scaled-up cards.
            // (The card's result banner hangs below its bottom edge: leave room for it too.)
            scroll.offsetMin += new Vector2(0f, PORTRAIT_BUTTON_HEIGHT + PORTRAIT_ROW_HEIGHT + PORTRAIT_ACCURACY_HEIGHT + 140f);
            // The scroll view's size, worked out from its anchors (its rect may not be updated yet).
            var size = Vector2.Scale(parentSize, scroll.anchorMax - scroll.anchorMin) + scroll.offsetMax - scroll.offsetMin;
            if (size.x < 100f || size.y < 100f)
            {
                return;
            }
            float scale = Mathf.Clamp(0.94f * size.x / PORTRAIT_CARD_WIDTH, 1f, 2.2f);
            var shrink = size - size / scale;
            scroll.offsetMin += shrink / 2f;
            scroll.offsetMax -= shrink / 2f;
            scroll.pivot = new Vector2(0.5f, 0.5f);
            scroll.localScale = new Vector3(scale, scale, 1f);
        }

        private void EnsureBigContinue(RectTransform scroll)
        {
            if (_bigContinue != null)
            {
                return;
            }

            _bigContinue = new GameObject("[Big Continue]", typeof(RectTransform));
            var rect = (RectTransform) _bigContinue.transform;
            rect.SetParent(scroll.parent, false);
            rect.anchorMin = new Vector2(0.06f, scroll.anchorMin.y);
            rect.anchorMax = new Vector2(0.94f, scroll.anchorMin.y);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.anchoredPosition = new Vector2(0f, _scrollOffsetMin.y + 15f);
            rect.sizeDelta = new Vector2(0f, PORTRAIT_BUTTON_HEIGHT);

            var image = _bigContinue.AddComponent<Image>();
            image.color = new Color(0.98f, 0.8f, 0.2f);
            var button = _bigContinue.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => _continueButtonEntry.Invoke());

            var label = new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.rectTransform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.font = _songTitle.font;
            label.enableAutoSizing = true;
            label.fontSizeMin = 24f;
            label.fontSizeMax = 64f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = new Color(0.08f, 0.06f, 0.16f);
            label.raycastTarget = false;
            label.text = Localize.Key("Menu.Common.Continue").ToUpperInvariant();
        }
#endif
    }
}
