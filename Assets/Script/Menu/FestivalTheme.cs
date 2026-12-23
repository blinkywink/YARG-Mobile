using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using YARG.Core.Engine;
using YARG.Settings;

namespace YARG.Menu
{
    /// <summary>
    /// The "Festival" theme, ported from the Festival Skin mod by Claude Strife - X
    /// (Settings > Graphics > Festival Theme):
    /// <list type="bullet">
    /// <item>the YARG FESTIVAL logo on the main menu and the loading screen,</item>
    /// <item>the purple and gold Festival stage behind the menus,</item>
    /// <item>Overdrive (Star Power) can be set off with any amount in the bar.</item>
    /// </list>
    /// Turning it off puts YARG's own look back straight away.
    /// </summary>
    public sealed class FestivalTheme : MonoBehaviour
    {
        private const string LOGO_NAME = "Festival Logo";
        private const float LOGO_ASPECT = 1101f / 606f;
        private const float SCAN_INTERVAL = 0.25f;

        private static Sprite _logo;
        private static Texture2D _menuBackground;

        private readonly Dictionary<Image, GameObject> _swappedLogos = new();
        private readonly List<Image> _gone = new();
        private GameObject _background;
        private bool _wasOn;
        private float _nextScan;

        /// <summary>Off: this build keeps YARG's own look, Star Power rules and star thresholds.</summary>
        public static bool On => false;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            var go = new GameObject("[Festival Theme]");
            DontDestroyOnLoad(go);
            go.AddComponent<FestivalTheme>();
        }

        private void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

        private void OnDisable() => SceneManager.sceneLoaded -= OnSceneLoaded;

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => _nextScan = 0f;

        private void LateUpdate()
        {
            bool on = On;
            BaseEngine.StarPowerAtAnyAmount = on;

            if (on != _wasOn)
            {
                _wasOn = on;
                if (!on)
                {
                    RestoreLogos();
                    RemoveBackground();
                    ShowStartup(false);
                }
                _nextScan = 0f;
            }

            if (!on || Time.unscaledTime < _nextScan)
            {
                return;
            }
            _nextScan = Time.unscaledTime + SCAN_INTERVAL;

            // The logo scan looks at every UI image: menus only (no logos in a song).
            if (GlobalVariables.Instance == null || GlobalVariables.Instance.CurrentScene != SceneIndex.Gameplay)
            {
                SwapLogos();
                CentreLogosInPortrait();
            }
            UpdateBackground();
            UpdateStartupScreen();
        }

        // ---- Logo ----

        private static Sprite Logo
        {
            get
            {
                if (_logo == null)
                {
                    var texture = Resources.Load<Texture2D>("Festival/logo");
                    if (texture != null)
                    {
                        _logo = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                            new Vector2(0.5f, 0.5f), 100f);
                    }
                }
                return _logo;
            }
        }

        private void SwapLogos()
        {
            _gone.Clear();
            foreach (var (original, replacement) in _swappedLogos)
            {
                if (original == null || replacement == null)
                {
                    _gone.Add(original);
                }
            }
            foreach (var original in _gone)
            {
                if (_swappedLogos.TryGetValue(original, out var replacement) && replacement != null)
                {
                    Destroy(replacement);
                }
                if (original != null)
                {
                    original.enabled = true;
                }
                _swappedLogos.Remove(original);
            }

            var logo = Logo;
            if (logo == null)
            {
                return;
            }

            foreach (var image in Resources.FindObjectsOfTypeAll<Image>())
            {
                if (image == null || image.sprite == null || _swappedLogos.ContainsKey(image) ||
                    !image.gameObject.scene.IsValid())
                {
                    continue;
                }

                // YARG's white logo (main menu and the other menus) and the splash logo (loading).
                string name = image.sprite.name;
                bool menuLogo = name == "Logo_White";
                if (menuLogo || name == "Splash_Logo")
                {
                    Swap(image, logo, menuLogo);
                }
            }
        }

        private void Swap(Image original, Sprite logo, bool menuLogo)
        {
            var go = new GameObject(LOGO_NAME, typeof(RectTransform));
            go.layer = original.gameObject.layer;
            var rect = (RectTransform) go.transform;
            rect.SetParent(original.transform, false);
            rect.SetAsFirstSibling();

            if (menuLogo && original.transform.Find("Version") != null)
            {
                // The logo with the version under it: the Festival logo keeps the original's
                // top-left corner and fits its box.
                var box = original.rectTransform.rect;
                float width = Mathf.Min(box.width * 0.75f, box.height * 0.92f * LOGO_ASPECT);
                if (width < 40f)
                {
                    width = 365f;
                }
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = Vector2.zero;
                rect.sizeDelta = new Vector2(width, width / LOGO_ASPECT);
            }
            else if (menuLogo)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            else
            {
                // Where the splash logo's wordmark sits.
                rect.anchorMin = new Vector2(0.242f, 0.362f);
                rect.anchorMax = new Vector2(0.742f, 0.851f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }

            var image = go.AddComponent<Image>();
            image.sprite = logo;
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.color = original.color;
            original.enabled = false;
            _swappedLogos[original] = go;
        }

        /// <summary>Portrait: the menu logo is centred in its box (landscape keeps it at the left).</summary>
        private void CentreLogosInPortrait()
        {
            bool portrait = IosMenuLayout.IsPortrait;
            foreach (var (original, replacement) in _swappedLogos)
            {
                if (original == null || replacement == null || original.transform.Find("Version") == null)
                {
                    continue;
                }
                var rect = (RectTransform) replacement.transform;
                var anchor = portrait ? new Vector2(0.5f, 1f) : new Vector2(0f, 1f);
                if (rect.anchorMin != anchor)
                {
                    rect.anchorMin = rect.anchorMax = anchor;
                    rect.pivot = anchor;
                    rect.anchoredPosition = Vector2.zero;
                }
            }
        }

        private void RestoreLogos()
        {
            foreach (var (original, replacement) in _swappedLogos)
            {
                if (replacement != null)
                {
                    Destroy(replacement);
                }
                if (original != null)
                {
                    original.enabled = true;
                }
            }
            _swappedLogos.Clear();
        }

        // ---- Portrait loading screen ----

        private static Texture2D _startupTexture;
        private GameObject _startup;

        /// <summary>
        /// Portrait: the loading screen shows the Festival stage picture (with its logo) full
        /// screen instead of the splash logo; the loading text stays on top.
        /// </summary>
        private void UpdateStartupScreen()
        {
            var screen = LoadingScreen.Instance;
            if (screen == null || !screen.gameObject.activeInHierarchy)
            {
                return;
            }
            bool portrait = IosMenuLayout.IsPortrait;
            if (portrait && _startup == null)
            {
                _startupTexture ??= Resources.Load<Texture2D>("Festival/startup_portrait");
                if (_startupTexture == null)
                {
                    return;
                }
                _startup = new GameObject("Festival Startup", typeof(RectTransform)) { layer = screen.gameObject.layer };
                var rect = (RectTransform) _startup.transform;
                rect.SetParent(screen.transform, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = new Vector2(1080f, 1920f);
                var raw = _startup.AddComponent<RawImage>();
                raw.texture = _startupTexture;
                raw.raycastTarget = false;
            }
            if (_startup != null && screen.transform.parent is RectTransform screenArea)
            {
                // The loading panel is a wide 16:9 box; the picture covers the screen instead.
                var area = screenArea.rect.size;
                float scale = Mathf.Max(area.x / _startupTexture.width, area.y / _startupTexture.height);
                ((RectTransform) _startup.transform).sizeDelta =
                    new Vector2(_startupTexture.width * scale, _startupTexture.height * scale);
            }
            ShowStartup(portrait);
        }

        private void ShowStartup(bool show)
        {
            if (_startup == null)
            {
                return;
            }
            _startup.SetActive(show);
            // The picture has the logo in it: the splash logo is hidden while it shows.
            foreach (var (original, replacement) in _swappedLogos)
            {
                if (original != null && replacement != null && original.transform.Find("Version") == null &&
                    original.GetComponentInParent<LoadingScreen>(true) != null)
                {
                    replacement.SetActive(!show);
                }
            }
        }

        // ---- Menu background ----

        private void UpdateBackground()
        {
            var menu = GameObject.Find("MenuBackground");
            if (menu == null)
            {
                RemoveBackground();
                return;
            }
            if (_background != null)
            {
                return;
            }

            if (_menuBackground == null)
            {
                _menuBackground = Resources.Load<Texture2D>("Festival/menu_bg");
                if (_menuBackground == null)
                {
                    return;
                }
            }

            // A canvas behind every menu, in the menu scene (so it goes when the scene does).
            _background = new GameObject("Festival Menu Background") { layer = 5 };
            SceneManager.MoveGameObjectToScene(_background, menu.scene);
            var canvas = _background.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -100;
            var scaler = _background.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            var picture = new GameObject("Picture", typeof(RectTransform)) { layer = 5 };
            var rect = (RectTransform) picture.transform;
            rect.SetParent(_background.transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(1920f, 1080f);
            var raw = picture.AddComponent<RawImage>();
            raw.texture = _menuBackground;
            raw.raycastTarget = false;
            var fitter = picture.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = (float) _menuBackground.width / _menuBackground.height;
        }

        private void RemoveBackground()
        {
            if (_background != null)
            {
                Destroy(_background);
            }
            _background = null;
        }
    }
}
