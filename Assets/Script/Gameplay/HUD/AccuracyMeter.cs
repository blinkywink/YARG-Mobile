#if UNITY_IOS || UNITY_ANDROID || YARG_TOUCH_OVERLAY || YARG_MOBILE_UI
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Gameplay.Player;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// YARG mobile ports: how precisely notes were hit. Every hit gets a timing grade from how
    /// far it was from the note (Perfect, Great, Good, OK); a miss counts as nothing. Accuracy
    /// is the average, so a full combo can still be bettered by hitting dead on.
    /// </summary>
    public static class TimingGrades
    {
        /// <summary>Grade limits in seconds (either side of the note).</summary>
        public static readonly double[] LIMITS = { 0.035, 0.070, 0.110 };
        /// <summary>Points per grade: Perfect, Great, Good, OK.</summary>
        public static readonly int[] POINTS = { 100, 70, 40, 20 };
        public static readonly string[] NAMES = { "PERFECT", "GREAT", "GOOD", "OK" };
        public static readonly Color[] COLORS =
        {
            new(1f, 0.84f, 0.25f), new(0.35f, 0.9f, 1f), new(0.45f, 1f, 0.5f), new(0.75f, 0.7f, 0.9f),
        };

        public static int Grade(double offset)
        {
            double distance = System.Math.Abs(offset);
            for (int i = 0; i < LIMITS.Length; i++)
            {
                if (distance <= LIMITS[i])
                {
                    return i;
                }
            }
            return LIMITS.Length;
        }

        /// <summary>Accuracy (0 to 100) and the count of each grade, from hit offsets and misses.</summary>
        public static float Accuracy(IReadOnlyList<double> offsets, int misses, int[] counts = null)
        {
            long points = 0;
            foreach (double offset in offsets)
            {
                int grade = Grade(offset);
                points += POINTS[grade];
                if (counts != null)
                {
                    counts[grade]++;
                }
            }
            int notes = offsets.Count + misses;
            return notes > 0 ? points / (float) notes : 100f;
        }

        /// <summary>One line for the results screen: accuracy and the grade counts.</summary>
        public static string Summary(BaseStats stats)
        {
            if (stats == null)
            {
                return "";
            }
            var counts = new int[POINTS.Length];
            var offsets = stats.GetOffsetSamples();
            int misses = System.Math.Max(0, stats.TotalNotes - stats.NotesHit);
            float accuracy = Accuracy(offsets, misses, counts);
            string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
            var parts = new List<string>();
            for (int i = 0; i < counts.Length; i++)
            {
                parts.Add($"<color=#{Hex(COLORS[i])}>{counts[i]} {NAMES[i]}</color>");
            }
            parts.Add($"<color=#FF6E7A>{misses} MISS</color>");
            return $"<size=130%><b>ACCURACY {accuracy:0.00}%</b></size>\n{string.Join("  ", parts)}";
        }
    }

    /// <summary>
    /// The live accuracy under the pause button, with a short grade flash for each hit.
    /// Shown for the first player on five-fret guitar who is not a bot.
    /// </summary>
    public sealed class AccuracyMeter : MonoBehaviour
    {
        private const float WIDTH = 220f;
        private const float FLASH_TIME = 0.45f;

        private RectTransform _root;
        private RectTransform _below;
        private TextMeshProUGUI _value;
        private TextMeshProUGUI _caption;
        private TextMeshProUGUI _flash;

        private GameManager _gameManager;
        private FiveFretGuitarPlayer _player;
        private float _nextSearch;
        private long _points;
        private int _notes;
        private float _flashAt = -10f;

        /// <summary>Builds the meter in <paramref name="parent"/>, placed under <paramref name="below"/>.</summary>
        public static AccuracyMeter Create(RectTransform parent, RectTransform below)
        {
            var go = new GameObject("Accuracy Meter", typeof(RectTransform));
            var root = (RectTransform) go.transform;
            root.SetParent(parent, false);
            root.anchorMin = root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(1f, 1f);
            root.sizeDelta = new Vector2(WIDTH, 120f);

            var meter = go.AddComponent<AccuracyMeter>();
            meter._root = root;
            meter._below = below;
            meter._caption = meter.AddText("Caption", 20f, new Vector2(0f, -4f), 26f);
            meter._caption.text = "ACCURACY";
            meter._caption.color = new Color(0.78f, 0.72f, 1f, 0.9f);
            meter._value = meter.AddText("Value", 44f, new Vector2(0f, -28f), 50f);
            meter._flash = meter.AddText("Grade", 30f, new Vector2(0f, -80f), 36f);
            go.SetActive(true);
            return meter;
        }

        private TextMeshProUGUI AddText(string name, float size, Vector2 position, float height)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(_root, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = position;
            rect.sizeDelta = new Vector2(0f, height);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold | FontStyles.Italic;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.color = Color.white;
            text.outlineWidth = 0.15f;
            text.outlineColor = new Color32(20, 10, 40, 200);
            return text;
        }

        private void Update()
        {
            bool show = FindPlayer();
            SetVisible(show);
            if (!show)
            {
                return;
            }

            // Just under the pause button.
            if (_below != null)
            {
                // (which is on the left on an iPad)
                _root.anchorMin = _below.anchorMin;
                _root.anchorMax = _below.anchorMax;
                _root.pivot = _below.pivot;
                _root.anchoredPosition = new Vector2(_below.anchoredPosition.x,
                    _below.anchoredPosition.y - _below.rect.height - 12f);
            }

            float accuracy = _notes > 0 ? _points / (float) _notes : 100f;
            _value.text = $"{accuracy:0.0}%";

            float age = Time.unscaledTime - _flashAt;
            float alpha = Mathf.Clamp01(1f - age / FLASH_TIME);
            var color = _flash.color;
            _flash.color = new Color(color.r, color.g, color.b, alpha);
            _flash.rectTransform.localScale = Vector3.one * (1f + 0.25f * Mathf.Clamp01(1f - age / 0.12f));
        }

        private void SetVisible(bool visible)
        {
            foreach (var text in new[] { _value, _caption, _flash })
            {
                if (text.enabled != visible)
                {
                    text.enabled = visible;
                }
            }
        }

        private bool FindPlayer()
        {
            if (_gameManager == null)
            {
                Unsubscribe();
                if (Time.unscaledTime < _nextSearch)
                {
                    return false;
                }
                _nextSearch = Time.unscaledTime + 0.5f;
                _gameManager = FindAnyObjectByType<GameManager>();
            }
            if (_gameManager == null || !_gameManager.IsSongStarted || _gameManager.Paused)
            {
                return false;
            }
            if (_player == null)
            {
                _player = _gameManager.Players.OfType<FiveFretGuitarPlayer>()
                    .FirstOrDefault(p => p.Player != null && !p.Player.Profile.IsBot);
                if (_player == null || _player.Engine == null)
                {
                    _player = null;
                    return false;
                }
                _points = 0;
                _notes = 0;
                _player.Engine.OnNoteHit += OnNoteHit;
                _player.Engine.OnNoteMissed += OnNoteMissed;
            }
            return true;
        }

        private void Unsubscribe()
        {
            if (_player != null && _player.Engine != null)
            {
                _player.Engine.OnNoteHit -= OnNoteHit;
                _player.Engine.OnNoteMissed -= OnNoteMissed;
            }
            _player = null;
        }

        private void OnDestroy() => Unsubscribe();

        private void OnNoteHit(int index, GuitarNote note)
        {
            if (note.IsAnyLane)
            {
                return; // No timing (YARG does not time lane notes either).
            }
            var offsets = _player.Engine.BaseStats.GetOffsetSamples();
            if (offsets.Count == 0)
            {
                return;
            }
            int grade = TimingGrades.Grade(offsets[offsets.Count - 1]);
            _points += TimingGrades.POINTS[grade];
            _notes++;
            _flash.text = TimingGrades.NAMES[grade];
            _flash.color = TimingGrades.COLORS[grade];
            _flashAt = Time.unscaledTime;
        }

        private void OnNoteMissed(int index, GuitarNote note)
        {
            _notes++;
            _flash.text = "MISS";
            _flash.color = new Color(1f, 0.43f, 0.48f);
            _flashAt = Time.unscaledTime;
        }
    }
}
#endif
