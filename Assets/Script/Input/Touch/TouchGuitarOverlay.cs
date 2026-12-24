#if UNITY_IOS || YARG_TOUCH_OVERLAY || YARG_MOBILE_UI
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.OnScreen;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace YARG.Input.Touch
{
    /// <summary>
    /// YARG iOS port: an on-screen five-fret guitar for playing without a controller.
    /// <para>
    /// Every pad is an Input System <see cref="OnScreenButton"/>, so the overlay shows up
    /// as an ordinary virtual Gamepad. YARG's "Default Gamepad as 5F Guitar" bindings then
    /// apply as-is: frets = South/East/North/West/Left Shoulder, strum = D-pad Up/Down,
    /// star power = Select, pause = Start. Pressing any pad connects the profile bound to it.
    /// </para>
    /// <para>
    /// The pads show during gameplay and hide in the menus (which take taps directly).
    /// They are hidden rather than disabled: disabling the last on-screen control removes
    /// the virtual gamepad, which would disconnect its player. The "PADS" pill at the top
    /// centre shows or hides them by hand.
    /// </para>
    /// </summary>
    public sealed class TouchGuitarOverlay : MonoBehaviour
    {
        private const string GAMEPLAY_SCENE = "Gameplay";
        private const int SORTING_ORDER = 30000;

        private static readonly (string Path, Color Color)[] FRETS =
        {
            ("<Gamepad>/buttonSouth",  new Color(0.15f, 0.75f, 0.25f)), // green
            ("<Gamepad>/buttonEast",   new Color(0.85f, 0.15f, 0.15f)), // red
            ("<Gamepad>/buttonNorth",  new Color(0.95f, 0.85f, 0.10f)), // yellow
            ("<Gamepad>/buttonWest",   new Color(0.15f, 0.40f, 0.90f)), // blue
            ("<Gamepad>/leftShoulder", new Color(0.95f, 0.55f, 0.10f)), // orange
        };

        private RectTransform _safeArea;
        private CanvasGroup _pads;
        private Text _toggleLabel;
        private Rect _lastSafeArea;
        private bool _visible;
        private bool _userOverride;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var go = new GameObject("[Touch Guitar Overlay]");
            DontDestroyOnLoad(go);
            go.AddComponent<TouchGuitarOverlay>();
        }

        private void Awake()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SORTING_ORDER;

            var scaler = gameObject.AddComponent<CanvasScaler>();
            _scaler = scaler;
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1f;

            gameObject.AddComponent<GraphicRaycaster>();

            _safeArea = NewRect("Safe Area", transform);
            Stretch(_safeArea);

            // The classic on-screen pads are retired: Touch Tap Mode (the highway itself) is the
            // touch controller, and a connected guitar or gamepad takes over by itself.
            BuildToggle();
            BuildArrow();
            BuildPauseButton();
            YARG.Gameplay.HUD.AccuracyMeter.Create(_safeArea, (RectTransform) _pauseButton.transform);

            // Tap mode: invisible lanes over the highway (the pads above stay hidden then).
            _tapLanes = gameObject.AddComponent<TouchTapLanes>();
            _tapLanes.SetSurface((RectTransform) transform);

            // The PADS pill and its arrow are retired: Touch Tap Mode plays on the highway
            // itself, and the classic pads show by themselves when that mode is off.
            // Removed outright (not just hidden), so no "PADS" label can show again.
            SetPillShown(false, animate: false);
            Destroy(_toggleRect.gameObject);
            Destroy(transform.Find("Pads Arrow").gameObject);
            _toggleRect = null;
            _toggleLabel = null;

            ApplySafeArea();
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            SetVisible(IsGameplayLoaded());
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private void Update()
        {
            if (Screen.safeArea != _lastSafeArea)
            {
                ApplySafeArea();
            }


            // The pause button shows during gameplay and hides while the game is paused
            // (the pause menu is tapped directly).
            if (_gameManager == null && IsGameplayLoaded())
            {
                _gameManager = FindAnyObjectByType<YARG.Gameplay.GameManager>();
            }
            // Portrait: sized by the screen's width (by its height, the buttons would be huge).
            if (_scaler != null)
            {
                bool portrait = Screen.height > Screen.width;
                var reference = portrait ? new Vector2(1080, 1920) : new Vector2(1920, 1080);
                if (_scaler.referenceResolution != reference)
                {
                    _scaler.referenceResolution = reference;
                    _scaler.matchWidthOrHeight = portrait ? 0f : 1f;
                }
            }

            bool showPause = _gameManager != null && _gameManager.IsSongStarted && !_gameManager.Paused;
            if (_pauseButton.activeSelf != showPause)
            {
                _pauseButton.SetActive(showPause);
            }
            PlacePauseButton();
        }

        private const float PAUSE_TOP = -100f; // Below the FPS / clock line.
        private const float TABLET_PAUSE_TOP = -190f; // Below the lyric bar, above the rock meter.
        private const float PAUSE_SIDE = 24f;

        /// <summary>Portrait with lyrics: the pause button sits just under the (bigger) lyric bar.</summary>
        private void PlacePauseButton()
        {
            var rect = (RectTransform) _pauseButton.transform;

            // An iPad has no room beside the score box, so there it goes to the empty left side.
            if (YARG.Gameplay.Visuals.HighwayCameraRendering.IsTabletLandscape)
            {
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = new Vector2(PAUSE_SIDE, TABLET_PAUSE_TOP);
                return;
            }
            if (rect.pivot.x < 1f)
            {
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 1f);
                rect.anchoredPosition = new Vector2(-PAUSE_SIDE, PAUSE_TOP);
            }

            float y = PAUSE_TOP;
            float lyricBottom = YARG.Gameplay.HUD.LyricBar.PortraitBottom;
            if (!float.IsNaN(lyricBottom) &&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_safeArea, new Vector2(0f, lyricBottom), null, out var local))
            {
                y = Mathf.Min(PAUSE_TOP, local.y - _safeArea.rect.yMax - 14f);
            }
            if (!Mathf.Approximately(rect.anchoredPosition.y, y))
            {
                rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, y);
            }
        }

        private GameObject _pauseButton;
        private CanvasScaler _scaler;
        private TouchTapLanes _tapLanes;
        private YARG.Gameplay.GameManager _gameManager;

        /// <summary>
        /// A pause button near the top right that always works: it calls the game directly
        /// rather than going through a controller profile, so it also pauses a bot-only song.
        /// </summary>
        private void BuildPauseButton()
        {
            var rect = NewRect("Pause Button", _safeArea);
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.sizeDelta = new Vector2(120f, 80f);
            rect.anchoredPosition = new Vector2(-PAUSE_SIDE, PAUSE_TOP);

            YARG.Menu.IosTouchStyle.AddRoundedImage(rect.gameObject, YARG.Menu.IosTouchStyle.OutlineColor);
            var fill = NewRect("Fill", rect);
            Stretch(fill);
            fill.offsetMin = new Vector2(4f, 4f);
            fill.offsetMax = new Vector2(-4f, -4f);
            YARG.Menu.IosTouchStyle.AddRoundedImage(fill.gameObject, new Color(0.03f, 0.07f, 0.13f, 0.92f))
                .raycastTarget = false;
            AddLabel(rect, "II").fontSize = 44;

            var button = rect.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() =>
            {
                if (_gameManager != null && !_gameManager.Paused)
                {
                    _gameManager.Pause();
                }
            });

            _pauseButton = rect.gameObject;
            _pauseButton.SetActive(false);
        }

        private void BuildPads()
        {
            var root = NewRect("Pads", _safeArea);
            Stretch(root);
            _pads = root.gameObject.AddComponent<CanvasGroup>();

            // Frets: a row along the bottom-left, held with the left hand.
            // "bottom" hugs the lower screen edge; "margin" keeps the pads off the side edges.
            const float fretSize = 120f, fretGap = 14f, margin = 30f, bottom = 8f; // Clear of the highway.
            for (int i = 0; i < FRETS.Length; i++)
            {
                var pad = NewPad($"Fret {i + 1}", root, FRETS[i].Path, FRETS[i].Color);
                Anchor(pad, new Vector2(0f, 0f));
                pad.sizeDelta = new Vector2(fretSize, fretSize * 1.6f);
                pad.anchoredPosition = new Vector2(margin + i * (fretSize + fretGap), bottom);
            }

            // Strum bar: two halves on the bottom-right, tapped with the right hand.
            var strumColor = new Color(0.85f, 0.85f, 0.85f);
            var up = NewPad("Strum Up", root, "<Gamepad>/dpad/up", strumColor);
            Anchor(up, new Vector2(1f, 0f));
            up.sizeDelta = new Vector2(420f, 180f);
            up.anchoredPosition = new Vector2(-margin - 420f, bottom + 180f + 12f);

            var down = NewPad("Strum Down", root, "<Gamepad>/dpad/down", strumColor);
            Anchor(down, new Vector2(1f, 0f));
            down.sizeDelta = new Vector2(420f, 180f);
            down.anchoredPosition = new Vector2(-margin - 420f, bottom);

            // Star power above the strum bar. (Pause is its own button: see BuildPauseButton.)
            var star = NewPad("Star Power", root, "<Gamepad>/select", new Color(0.55f, 0.85f, 1f));
            Anchor(star, new Vector2(1f, 0f));
            star.sizeDelta = new Vector2(200f, 120f);
            star.anchoredPosition = new Vector2(-margin - 200f, bottom + 2 * 180f + 40f);
            AddLabel(star, "STAR");
        }

        private const float TOGGLE_WIDTH = 230f, TOGGLE_HEIGHT = 76f, TOGGLE_TOP = 40f;

        private void BuildToggle()
        {
            // A pill at the top centre: in landscape the Dynamic Island and the rounded
            // corners are on the sides, so nothing covers it there.
            var toggle = NewRect("Pads Toggle", transform);
            _toggleRect = toggle;
            _toggleGroup = toggle.gameObject.AddComponent<CanvasGroup>();
            toggle.anchorMin = toggle.anchorMax = new Vector2(0.5f, 1f);
            toggle.pivot = new Vector2(0.5f, 1f);
            toggle.sizeDelta = new Vector2(TOGGLE_WIDTH, TOGGLE_HEIGHT);
            toggle.anchoredPosition = new Vector2(0f, -TOGGLE_TOP);

            // Cyan outline, with the dark fill inset inside it.
            YARG.Menu.IosTouchStyle.AddRoundedImage(toggle.gameObject, YARG.Menu.IosTouchStyle.OutlineColor);
            var fill = NewRect("Fill", toggle);
            Stretch(fill);
            fill.offsetMin = new Vector2(4f, 4f);
            fill.offsetMax = new Vector2(-4f, -4f);
            YARG.Menu.IosTouchStyle.AddRoundedImage(fill.gameObject, new Color(0.03f, 0.07f, 0.13f, 0.92f))
                .raycastTarget = false;

            var button = toggle.gameObject.AddComponent<Button>();
            button.onClick.AddListener(() =>
            {
                _userOverride = true;
                SetVisible(!_visible);
                _collapseAt = Time.unscaledTime + PILL_AUTO_HIDE;
            });
            _toggleLabel = AddLabel(toggle, "PADS");
        }

        // ---- The PADS pill tucks away behind a faint arrow ----

        private const float PILL_FIRST_SHOW = 3f;
        private const float PILL_AUTO_HIDE = 4f;
        private const float PILL_SLIDE_TIME = 0.25f;
        private const float ARROW_ALPHA = 0.2f;

        private RectTransform _toggleRect;
        private CanvasGroup _toggleGroup;
        private CanvasGroup _arrowGroup;
        private Image _arrowHitArea;
        private bool _pillShown;
        private float _collapseAt;
        private Coroutine _slide;

        /// <summary>
        /// A faint down arrow at the top centre. Tapping it, or swiping down on it, brings the
        /// PADS pill back down; the pill slides away again after a few seconds.
        /// </summary>
        private void BuildArrow()
        {
            var arrow = NewRect("Pads Arrow", transform);
            arrow.anchorMin = arrow.anchorMax = new Vector2(0.5f, 1f);
            arrow.pivot = new Vector2(0.5f, 1f);
            arrow.sizeDelta = new Vector2(280f, 110f); // A generous touch target.
            arrow.anchoredPosition = Vector2.zero;

            _arrowHitArea = arrow.gameObject.AddComponent<Image>();
            _arrowHitArea.color = Color.clear;
            arrow.gameObject.AddComponent<ArrowHandle>().Overlay = this;

            // A chevron ("v") from two bars.
            var chevron = NewRect("Chevron", arrow);
            chevron.anchorMin = chevron.anchorMax = new Vector2(0.5f, 1f);
            chevron.sizeDelta = new Vector2(90f, 40f);
            chevron.anchoredPosition = new Vector2(0f, -34f);
            _arrowGroup = chevron.gameObject.AddComponent<CanvasGroup>();
            _arrowGroup.blocksRaycasts = false;
            for (int side = -1; side <= 1; side += 2)
            {
                var bar = NewRect("Bar", chevron);
                bar.sizeDelta = new Vector2(52f, 11f);
                bar.anchoredPosition = new Vector2(side * 19f, 0f);
                bar.localRotation = Quaternion.Euler(0f, 0f, side * 32f);
                var image = bar.gameObject.AddComponent<Image>();
                image.color = Color.white;
                image.raycastTarget = false;
            }
        }

        private void ShowPill()
        {
            _collapseAt = Time.unscaledTime + PILL_AUTO_HIDE;
            if (!_pillShown)
            {
                SetPillShown(true, animate: true);
            }
        }

        private void SetPillShown(bool shown, bool animate)
        {
            if (_toggleRect == null || _arrowGroup == null)
            {
                return; // The pill is retired.
            }
            _pillShown = shown;
            _toggleGroup.interactable = shown;
            _toggleGroup.blocksRaycasts = shown;
            _arrowHitArea.raycastTarget = !shown;

            if (_slide != null)
            {
                StopCoroutine(_slide);
            }

            // Hidden: slid up above the top edge and faded out; the arrow fades in.
            float targetY = shown ? -TOGGLE_TOP : TOGGLE_HEIGHT + 10f;
            float targetAlpha = shown ? 1f : 0f;
            float targetArrow = shown ? 0f : ARROW_ALPHA;
            if (!animate || !isActiveAndEnabled)
            {
                _toggleRect.anchoredPosition = new Vector2(0f, targetY);
                _toggleGroup.alpha = targetAlpha;
                _arrowGroup.alpha = targetArrow;
                return;
            }

            _slide = StartCoroutine(Slide(targetY, targetAlpha, targetArrow));
        }

        private System.Collections.IEnumerator Slide(float targetY, float targetAlpha, float targetArrow)
        {
            float startY = _toggleRect.anchoredPosition.y;
            float startAlpha = _toggleGroup.alpha;
            float startArrow = _arrowGroup.alpha;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / PILL_SLIDE_TIME)
            {
                float e = Mathf.SmoothStep(0f, 1f, t);
                _toggleRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(startY, targetY, e));
                _toggleGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, e);
                _arrowGroup.alpha = Mathf.Lerp(startArrow, targetArrow, e);
                yield return null;
            }
            _toggleRect.anchoredPosition = new Vector2(0f, targetY);
            _toggleGroup.alpha = targetAlpha;
            _arrowGroup.alpha = targetArrow;
            _slide = null;
        }

        /// <summary>Brings the PADS pill back on a tap or a downward swipe.</summary>
        private sealed class ArrowHandle : MonoBehaviour, IPointerClickHandler, IBeginDragHandler, IDragHandler
        {
            public TouchGuitarOverlay Overlay;

            public void OnPointerClick(PointerEventData eventData) => Overlay.ShowPill();

            public void OnBeginDrag(PointerEventData eventData)
            {
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (eventData.delta.y < 0f)
                {
                    Overlay.ShowPill();
                }
            }
        }

        private RectTransform NewPad(string name, Transform parent, string controlPath, Color color)
        {
            var rect = NewRect(name, parent);
            rect.gameObject.SetActive(false);

            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(color.r, color.g, color.b, 0.35f);

            // Set the path while inactive so the control binds once, when it is enabled.
            var button = rect.gameObject.AddComponent<OnScreenButton>();
            button.controlPath = controlPath;

            var feedback = rect.gameObject.AddComponent<PadFeedback>();
            feedback.Image = image;
            feedback.Idle = image.color;
            feedback.Pressed = new Color(color.r, color.g, color.b, 0.8f);

            rect.gameObject.SetActive(true);
            return rect;
        }

        private void SetVisible(bool visible)
        {
            _visible = visible;
            if (_pads == null)
            {
                return;
            }
            _pads.alpha = visible ? 1f : 0f;
            _pads.interactable = visible;
            _pads.blocksRaycasts = visible;
            if (_toggleLabel != null)
            {
                _toggleLabel.text = visible ? "HIDE" : "PADS";
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == GAMEPLAY_SCENE)
            {
                _userOverride = false;
                // In tap mode the highway itself is the controller; the pads are optional.
                SetVisible(!TouchTapLanes.Enabled);
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (scene.name == GAMEPLAY_SCENE)
            {
                _gameManager = null;
                if (!_userOverride)
                {
                    SetVisible(false);
                }
            }
        }

        private static bool IsGameplayLoaded()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).name == GAMEPLAY_SCENE)
                {
                    return true;
                }
            }
            return false;
        }

        private void ApplySafeArea()
        {
            _lastSafeArea = Screen.safeArea;
            if (Screen.width <= 0 || Screen.height <= 0)
            {
                return;
            }

            // The bottom inset (home indicator) is ignored so the pads sit at the very bottom:
            // taps there are fine, only an upward swipe from the edge leaves the app.
            _safeArea.anchorMin = new Vector2(_lastSafeArea.xMin / Screen.width, 0f);
            _safeArea.anchorMax = new Vector2(_lastSafeArea.xMax / Screen.width, _lastSafeArea.yMax / Screen.height);
        }

        private static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform) go.transform;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private static void Anchor(RectTransform rect, Vector2 corner)
        {
            rect.anchorMin = corner;
            rect.anchorMax = corner;
            rect.pivot = Vector2.zero;
        }

        private static Text AddLabel(RectTransform parent, string text)
        {
            var rect = NewRect("Label", parent);
            Stretch(rect);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 34;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        /// <summary>Brightens a pad while a finger is on it.</summary>
        private sealed class PadFeedback : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
        {
            public Image Image;
            public Color Idle;
            public Color Pressed;

            public void OnPointerDown(PointerEventData eventData) => Image.color = Pressed;
            public void OnPointerUp(PointerEventData eventData) => Image.color = Idle;
        }
    }
}
#endif
