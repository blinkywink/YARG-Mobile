#if UNITY_IOS || YARG_MOBILE_UI
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Song;

namespace YARG.Menu.Main
{
    /// <summary>
    /// YARG iOS port: the "Get Songs" screen. Search, tap a song, and it is in the library when the
    /// screen is closed. "My Songs" switches to the installed songs, to delete them.
    /// Built in code and shown on top of the main menu.
    /// </summary>
    public sealed class SongSearchMenu : MonoBehaviour
    {
        // Under the help bar (105), over the main menu.
        private const int SORTING_ORDER = 50;
        private const float SIDE = 50f;
        private const float HEADER_HEIGHT = 110f;
        private const float STATUS_HEIGHT = 50f;
        private const float ROW_HEIGHT = 120f;
        private const float ROW_BUTTON_WIDTH = 230f;
        private const float BOTTOM = 135f; // Clear of the help bar, which is taller in portrait

        private static readonly Color _background = new(0.02f, 0.04f, 0.09f, 0.98f);
        private static readonly Color _rowColor = new(0.08f, 0.14f, 0.24f, 1f);
        private static readonly Color _selectedColor = new(0.14f, 0.3f, 0.46f, 1f);
        private static readonly Color _accent = new(0.98f, 0.8f, 0.2f, 1f);
        private static readonly Color _done = new(0.35f, 0.8f, 0.45f, 1f);
        private static readonly Color _delete = new(0.75f, 0.2f, 0.25f, 1f);
        private static readonly Color _sure = new(1f, 0.35f, 0.25f, 1f);
        private static readonly Color _dark = new(0.08f, 0.06f, 0.16f, 1f);
        private static readonly Color _faded = new(1f, 1f, 1f, 0.65f);

        // Showing thousands of songs at once would be slow
        private const int INSTALLED_PAGE = 50;
        // Pages searched in one go while every song on them is already installed
        private const int MAX_EMPTY_PAGES = 5;

        private sealed class Row
        {
            public SongDownloader.Song Song; // In the search
            public InstalledSongs.Song Installed; // In "My Songs"
            public Image Card;
            public Image Button;
            public TextMeshProUGUI ButtonText;
        }

        private static SongSearchMenu _open;

        private readonly List<Row> _rows = new();
        private readonly CancellationTokenSource _closed = new();
        private CancellationTokenSource _search;

        private TMP_FontAsset _font;
        private TMP_InputField _input;
        private TextMeshProUGUI _status;
        private ScrollRect _scroll;
        private RectTransform _list;
        private GameObject _moreButton;

        private string _searched = "";
        private int _page;
        private int _selected = -1;
        private readonly HashSet<string> _downloading = new();
        private bool _changedAny;
        private bool _closing;

        private InstalledSongs _installed;
        private List<InstalledSongs.Song> _shownInstalled = new();
        private bool _showInstalled;
        private TextMeshProUGUI _modeText;
        private TextMeshProUGUI _placeholder;
        private Row _confirming; // Its button was pressed once, the next press deletes it

        /// <summary>
        /// Adds the "Get Songs" entry to the main menu, under Quickplay. Call before the menu is styled.
        /// </summary>
        public static void AddMenuEntry(Transform mainMenu)
        {
            if (mainMenu.Find("Menu Options") is not { } options || options.Find("Quickplay") is not { } quickplay)
            {
                YargLogger.LogError("Could not add the song search to the main menu");
                return;
            }

            var entry = Instantiate(quickplay.gameObject, options);
            entry.name = "Get Songs";
            entry.transform.SetSiblingIndex(quickplay.GetSiblingIndex() + 1);

            TMP_FontAsset font = null;
            foreach (var localized in entry.GetComponentsInChildren<LocalizeText>(true))
            {
                if (localized.transform.parent != entry.transform)
                {
                    continue; // A badge
                }

                var label = localized.GetComponent<TextMeshProUGUI>();
                Destroy(localized);
                label.text = "Get Songs";
                font = label.font;
            }

            entry.GetComponent<NavigatableButton>().ReplaceOnClickEvent(() => Open(font));

            // Up and down go through the entries in the order they were added
            if (options.GetComponent<NavigationGroup>() is { } group)
            {
                group.ClearNavigatables();
                foreach (Transform child in options)
                {
                    if (child.gameObject.activeSelf)
                    {
                        group.AddNavigatable(child.gameObject);
                    }
                }
                group.SelectFirst();
            }
        }

        private static void Open(TMP_FontAsset font)
        {
            if (_open != null)
            {
                return;
            }

            var go = new GameObject("[Song Search]", typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SORTING_ORDER;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 |
                AdditionalCanvasShaderChannels.TexCoord2 | AdditionalCanvasShaderChannels.TexCoord3;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0f;
            go.AddComponent<GraphicRaycaster>();

            _open = go.AddComponent<SongSearchMenu>();
            _open._font = font != null ? font : TMP_Settings.defaultFontAsset;
            _open._installed = new InstalledSongs();
            _open.Build();
            _open.StartSearch();
        }

        private void Build()
        {
            // IosMenuLayout keeps everything but the background inside the safe area
            var background = NewRect("Background", transform);
            Stretch(background, 0f, 0f, 0f, 0f);
            background.gameObject.AddComponent<Image>().color = _background;

            var panel = NewRect("Panel", transform);
            Stretch(panel, SIDE, BOTTOM, SIDE, 30f);

            var header = NewRect("Header", panel);
            PlaceTop(header, 0f, HEADER_HEIGHT);
            AddButton(header, "Back", new Color(1f, 1f, 1f, 0.15f), Color.white, 0f, 200f, Close);
            AddButton(header, "Search", _accent, _dark, 1f, 240f, StartSearch);
            _modeText = AddButton(header, "My Songs", new Color(1f, 1f, 1f, 0.15f), Color.white, 1f, 260f,
                SwitchMode, 260f);
            BuildInput(header);

            var status = NewRect("Status", panel);
            PlaceTop(status, HEADER_HEIGHT, STATUS_HEIGHT);
            _status = AddText(status, "", 30f, _faded, TextAlignmentOptions.MidlineLeft);

            BuildList(panel);

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", ConfirmSelected),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Close),
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", () => Select(_selected - 1)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", () => Select(_selected + 1)),
            }, false));
        }

        private void BuildInput(RectTransform header)
        {
            var box = NewRect("Search Box", header);
            Stretch(box, 220f, 10f, 540f, 10f);
            var image = IosTouchStyle.AddRoundedImage(box.gameObject, new Color(1f, 1f, 1f, 0.12f));

            var area = NewRect("Text Area", box);
            Stretch(area, 30f, 6f, 30f, 6f);
            area.gameObject.AddComponent<RectMask2D>();

            _placeholder = AddText(area, "Song or artist", 40f, new Color(1f, 1f, 1f, 0.4f),
                TextAlignmentOptions.MidlineLeft);
            var text = AddText(area, "", 40f, Color.white, TextAlignmentOptions.MidlineLeft);

            text.overflowMode = TextOverflowModes.Overflow; // Scrolls sideways instead

            // Set up while inactive: the field looks for its parts as soon as it is enabled
            box.gameObject.SetActive(false);
            _input = box.gameObject.AddComponent<TMP_InputField>();
            _input.targetGraphic = image;
            _input.textViewport = area;
            _input.textComponent = text;
            _input.placeholder = _placeholder;
            _input.fontAsset = _font;
            _input.pointSize = 40f;
            _input.lineType = TMP_InputField.LineType.SingleLine;
            _input.characterLimit = 100;
            _input.richText = false;
            _input.onSubmit.AddListener(_ => StartSearch());
            box.gameObject.SetActive(true);
        }

        private void BuildList(RectTransform panel)
        {
            var view = NewRect("Results", panel);
            Stretch(view, 0f, 0f, 0f, HEADER_HEIGHT + STATUS_HEIGHT + 10f);
            view.gameObject.AddComponent<RectMask2D>();
            view.gameObject.AddComponent<Image>().color = Color.clear; // Lets the gaps be dragged too

            _list = NewRect("Content", view);
            _list.anchorMin = new Vector2(0f, 1f);
            _list.anchorMax = Vector2.one;
            _list.pivot = new Vector2(0.5f, 1f);
            _list.sizeDelta = Vector2.zero;

            var layout = _list.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 12f;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            _list.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scroll = view.gameObject.AddComponent<ScrollRect>();
            _scroll.viewport = view;
            _scroll.content = _list;
            _scroll.horizontal = false;
            _scroll.scrollSensitivity = 40f;
        }

        private void StartSearch()
        {
            if (_closing)
            {
                return;
            }

            _searched = _input.text.Trim();
            if (_showInstalled)
            {
                ShowInstalled();
                return;
            }

            _page = 0;
            LoadPage().Forget();
        }

        /// <summary>Between searching for new songs and the list of installed ones.</summary>
        private void SwitchMode()
        {
            if (_closing)
            {
                return;
            }

            // A search that is still going must not fill the other list
            _search?.Cancel();
            _showInstalled = !_showInstalled;
            _modeText.text = _showInstalled ? "Get Songs" : "My Songs";
            _placeholder.text = _showInstalled ? "Find in my songs" : "Song or artist";
            _input.text = "";
            ClearRows();
            StartSearch();
        }

        private void ShowInstalled()
        {
            ClearRows();
            _shownInstalled = _installed.Find(_searched);
            AddInstalledPage();
            ShowInstalledCount();
        }

        private void ShowInstalledCount()
        {
            _status.text = _shownInstalled.Count > 0
                ? $"{_shownInstalled.Count:N0} songs installed. Press Delete twice to remove one."
                : _searched.Length > 0 ? "None of your songs match" : "No songs installed";
        }

        private void AddInstalledPage()
        {
            if (_moreButton != null)
            {
                Destroy(_moreButton);
                _moreButton = null;
            }

            foreach (var song in _shownInstalled.Skip(_rows.Count).Take(INSTALLED_PAGE).ToList())
            {
                AddInstalledRow(song);
            }
            if (_rows.Count < _shownInstalled.Count)
            {
                AddMoreButton();
            }
        }

        private void LoadMore()
        {
            if (_showInstalled)
            {
                AddInstalledPage();
            }
            else
            {
                LoadPage().Forget();
            }
        }

        private async UniTaskVoid LoadPage()
        {
            // Only the newest search counts
            _search?.Cancel();
            _search?.Dispose();
            _search = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
            var token = _search.Token;

            int page = _page + 1;
            bool first = page == 1;
            _status.text = first ? "Searching..." : "Loading more...";
            try
            {
                List<SongDownloader.Song> songs;
                int found;
                bool more;
                for (int tries = 1;; tries++, page++)
                {
                    (songs, found, more) = await SongDownloader.Search(_searched, page, token);
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    songs.RemoveAll(song => song.IsDownloaded || _installed.Has(song.Name, song.Artist));
                    if (songs.Count > 0 || !more || tries == MAX_EMPTY_PAGES)
                    {
                        break;
                    }
                }

                _page = page;
                if (first)
                {
                    ClearRows();
                }
                if (_moreButton != null)
                {
                    Destroy(_moreButton);
                    _moreButton = null;
                }

                foreach (var song in songs)
                {
                    AddRow(song);
                }
                if (more)
                {
                    AddMoreButton();
                }

                _status.text = _rows.Count == 0 && !more
                    ? found > 0 ? "No new songs found. You already have these." : "No songs found"
                    : $"{found:N0} songs with guitar. Songs you have are hidden. Tap one to download it.";
            }
            catch (OperationCanceledException)
            {
                // Closed, or searching for something else already
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Song search failed!");
                if (!token.IsCancellationRequested)
                {
                    _status.text = "Search failed. Check your internet and try again.";
                }
            }
        }

        private void ClearRows()
        {
            foreach (Transform child in _list)
            {
                Destroy(child.gameObject);
            }
            _rows.Clear();
            _moreButton = null;
            _confirming = null;
            _selected = -1;
            _list.anchoredPosition = Vector2.zero;
        }

        private void AddRow(SongDownloader.Song song)
        {
            string details = song.Artist;
            if (song.LengthSeconds > 0)
            {
                details += $"  |  {song.LengthSeconds / 60}:{song.LengthSeconds % 60:00}";
            }
            if (song.Difficulty >= 0)
            {
                details += $"  |  Guitar {song.Difficulty}/6";
            }
            details += $"  |  by {song.Charter}";
            AddRow(new Row { Song = song }, song.Name, details);
        }

        private void AddInstalledRow(InstalledSongs.Song song)
        {
            AddRow(new Row { Installed = song }, song.Name, $"{song.Artist}  |  by {song.Charter}");
        }

        private void AddRow(Row row, string name, string about)
        {
            var rect = NewRect("Song", _list);
            var size = rect.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = ROW_HEIGHT;

            row.Card = IosTouchStyle.AddRoundedImage(rect.gameObject, _rowColor);

            var title = NewRect("Title", rect);
            title.anchorMin = new Vector2(0f, 0.48f);
            title.anchorMax = Vector2.one;
            title.offsetMin = new Vector2(30f, 0f);
            title.offsetMax = new Vector2(-ROW_BUTTON_WIDTH - 30f, -8f);
            AddText(title, name, 38f, Color.white, TextAlignmentOptions.MidlineLeft);

            var details = NewRect("Details", rect);
            details.anchorMin = Vector2.zero;
            details.anchorMax = new Vector2(1f, 0.48f);
            details.offsetMin = new Vector2(30f, 10f);
            details.offsetMax = new Vector2(-ROW_BUTTON_WIDTH - 30f, 0f);
            AddText(details, about, 28f, _faded, TextAlignmentOptions.MidlineLeft);

            var button = NewRect("Get", rect);
            button.anchorMin = new Vector2(1f, 0f);
            button.anchorMax = Vector2.one;
            button.offsetMin = new Vector2(-ROW_BUTTON_WIDTH - 15f, 20f);
            button.offsetMax = new Vector2(-15f, -20f);
            row.Button = IosTouchStyle.AddRoundedImage(button.gameObject, _accent);
            row.Button.raycastTarget = row.Installed != null; // To download, the whole row is the button
            row.ButtonText = AddText(button, "", 32f, _dark, TextAlignmentOptions.Center);

            var click = rect.gameObject.AddComponent<Button>();
            click.targetGraphic = row.Card;
            click.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            click.onClick.AddListener(() =>
            {
                Select(_rows.IndexOf(row), false);
                if (row.Song != null)
                {
                    Download(row).Forget();
                }
            });

            if (row.Installed != null)
            {
                // Only the button deletes, so that touching a song while scrolling is harmless
                var delete = button.gameObject.AddComponent<Button>();
                delete.targetGraphic = row.Button;
                delete.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                delete.onClick.AddListener(() =>
                {
                    Select(_rows.IndexOf(row), false);
                    Delete(row);
                });
            }

            _rows.Add(row);
            ShowState(row);
        }

        private void ShowState(Row row)
        {
            if (row.Installed != null)
            {
                bool sure = row == _confirming;
                row.Button.color = sure ? _sure : _delete;
                row.ButtonText.color = Color.white;
                row.ButtonText.text = sure ? "Sure?" : "Delete";
                return;
            }

            bool have = row.Song.IsDownloaded;
            row.Button.color = have ? _done : _accent;
            row.ButtonText.text = have ? "In library" : "Download";
        }

        private void AddMoreButton()
        {
            var rect = NewRect("More", _list);
            var size = rect.gameObject.AddComponent<LayoutElement>();
            size.minHeight = size.preferredHeight = ROW_HEIGHT * 0.8f;
            var image = IosTouchStyle.AddRoundedImage(rect.gameObject, new Color(1f, 1f, 1f, 0.15f));
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(LoadMore);
            AddText(rect, "More songs", 34f, Color.white, TextAlignmentOptions.Center);
            _moreButton = rect.gameObject;
        }

        /// <summary>The first press asks, the second one deletes.</summary>
        private void Delete(Row row)
        {
            if (_closing)
            {
                return;
            }

            if (_confirming != row)
            {
                StopConfirming();
                _confirming = row;
                ShowState(row);
                return;
            }

            StopConfirming();
            string problem;
            try
            {
                problem = _installed.Delete(row.Installed);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to delete a song!");
                problem = $"Could not delete {row.Installed.Name}";
            }

            // Even a failed delete may have removed some of its files
            _changedAny = true;
            if (problem != null)
            {
                ToastManager.ToastError(problem);
                return;
            }

            int index = _rows.IndexOf(row);
            _rows.RemoveAt(index);
            _shownInstalled.Remove(row.Installed);
            Destroy(row.Card.gameObject);
            _selected = -1;
            if (_rows.Count == 0)
            {
                AddInstalledPage();
            }
            Select(index, false);
            ShowInstalledCount();
        }

        private void StopConfirming()
        {
            var row = _confirming;
            _confirming = null;
            if (row != null && row.ButtonText != null)
            {
                ShowState(row);
            }
        }

        private async UniTaskVoid Download(Row row)
        {
            if (_closing || row.Song.IsDownloaded || !_downloading.Add(row.Song.Md5))
            {
                return;
            }

            try
            {
                row.ButtonText.text = "0%";
                var progress = Progress.Create<float>(value =>
                {
                    // The row is gone after a new search, but its download goes on
                    if (row.ButtonText != null)
                    {
                        row.ButtonText.text = $"{Mathf.RoundToInt(value * 100f)}%";
                    }
                });
                await SongDownloader.Download(row.Song, progress, _closed.Token);
                _changedAny = true;
                _installed.Add(row.Song);
                if (_showInstalled && !_closing)
                {
                    ShowInstalled();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Song download failed!");
                ToastManager.ToastError($"Could not download {row.Song.Name}");
            }
            finally
            {
                _downloading.Remove(row.Song.Md5);
            }

            if (row.ButtonText != null)
            {
                ShowState(row);
            }
        }

        private void Select(int index, bool scroll = true)
        {
            if (_rows.Count == 0)
            {
                return;
            }

            // Going down past the last song loads the next ones
            if (index >= _rows.Count && _moreButton != null)
            {
                LoadMore();
            }

            if (_selected >= 0 && _selected < _rows.Count)
            {
                _rows[_selected].Card.color = _rowColor;
            }
            _selected = Mathf.Clamp(index, 0, _rows.Count - 1);
            if (_confirming != null && _confirming != _rows[_selected])
            {
                StopConfirming();
            }
            var card = _rows[_selected].Card;
            card.color = _selectedColor;

            if (!scroll)
            {
                return;
            }

            // Just far enough to see all of the row
            var row = card.rectTransform;
            float top = -row.anchoredPosition.y - row.rect.height * (1f - row.pivot.y);
            float bottom = top + row.rect.height;
            float view = _scroll.viewport.rect.height;
            float position = Mathf.Clamp(_list.anchoredPosition.y, Mathf.Max(0f, bottom - view), Mathf.Max(0f, top));
            _scroll.velocity = Vector2.zero;
            _list.anchoredPosition = new Vector2(_list.anchoredPosition.x, position);
        }

        private void ConfirmSelected()
        {
            if (_selected >= 0 && _selected < _rows.Count)
            {
                var row = _rows[_selected];
                if (row.Installed != null)
                {
                    Delete(row);
                }
                else
                {
                    Download(row).Forget();
                }
            }
        }

        private void Close()
        {
            if (_closing)
            {
                return;
            }

            if (_downloading.Count > 0)
            {
                ToastManager.ToastInformation("Still downloading. Wait for it to finish first.");
                return;
            }

            _closing = true;
            bool rescan = _changedAny;
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
            Destroy(gameObject);

            if (rescan)
            {
                Rescan().Forget();
            }
        }

        private static async UniTaskVoid Rescan()
        {
            try
            {
                using var context = new LoadingContext();
                await SongContainer.RunRefresh(false, context);
                MusicLibrary.MusicLibraryMenu.SetReload(MusicLibrary.MusicLibraryReloadState.Full);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to update the song library!");
            }
        }

        private void OnDestroy()
        {
            _open = null;
            _closed.Cancel();
            _search?.Dispose();
            _closed.Dispose();
            if (Navigator.Instance != null)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var rect = (RectTransform) new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Stretch(RectTransform rect, float left, float bottom, float right, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>Full width, a fixed distance from the top.</summary>
        private static void PlaceTop(RectTransform rect, float top, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(0f, -top - height);
            rect.offsetMax = new Vector2(0f, -top);
        }

        private TextMeshProUGUI AddText(RectTransform parent, string text, float size, Color color,
            TextAlignmentOptions alignment)
        {
            var rect = NewRect("Text", parent);
            Stretch(rect, 0f, 0f, 0f, 0f);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.richText = false; // Names come from the internet
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        /// <summary>A button at the left (0) or right (1) end of its parent.</summary>
        private TextMeshProUGUI AddButton(RectTransform parent, string text, Color color, Color textColor, float side,
            float width, Action onClick, float inset = 0f)
        {
            var rect = NewRect(text, parent);
            rect.anchorMin = new Vector2(side, 0f);
            rect.anchorMax = new Vector2(side, 1f);
            rect.pivot = new Vector2(side, 0.5f);
            rect.sizeDelta = new Vector2(width, -20f);
            rect.anchoredPosition = new Vector2(side > 0f ? -inset : inset, 0f);
            var image = IosTouchStyle.AddRoundedImage(rect.gameObject, color);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(() => onClick());
            return AddText(rect, text, 36f, textColor, TextAlignmentOptions.Center);
        }
    }
}
#endif
