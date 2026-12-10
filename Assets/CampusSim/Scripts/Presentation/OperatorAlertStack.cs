using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace InhaExpress.Client.Presentation
{
    public enum OperatorAlertLevel { Info, Success, Warning, Error }

    /// <summary>
    /// Short-lived alert cards at the top centre of the screen. Presentation only: an alert never
    /// changes server state, and the same text shown twice refreshes the existing card.
    /// Newest card on top, at most three; each fades out on its own timer or when clicked.
    /// </summary>
    public sealed class OperatorAlertStack : MonoBehaviour
    {
        private const int MaxAlerts = 3;
        private const float FadeSeconds = .18f, Gap = 8, CardHeight = 52, MultiLineCardHeight = 58, SlidePixels = 14;
        private const int MaxFontSize = 14, MinFontSize = 9;

        private sealed class Entry
        {
            public RectTransform rect;
            public CanvasGroup group;
            public string message;
            public float height, shownAt, until, closingAt = -1, y;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private RectTransform stack;
        private float width;

        public int Count => entries.Count;

        /// <summary>Builds the stack as the last child of the root canvas so it draws above the HUD.</summary>
        public static OperatorAlertStack Create(Transform canvasRoot, float topOffset, float maxWidth)
        {
            var rect = FixtureUiFactory.Rect(canvasRoot, "Operator Alerts", new Vector2(.5f, 1), new Vector2(.5f, 1),
                Vector2.zero, Vector2.zero);
            rect.pivot = new Vector2(.5f, 1);
            rect.anchoredPosition = new Vector2(0, -topOffset);
            var alerts = rect.gameObject.AddComponent<OperatorAlertStack>();
            alerts.stack = rect;
            alerts.width = maxWidth;
            return alerts;
        }

        public void Show(string message, OperatorAlertLevel level = OperatorAlertLevel.Info, float seconds = 4f)
        {
            if (string.IsNullOrWhiteSpace(message)) return;
            float now = Time.unscaledTime;
            stack.SetAsLastSibling();
            var same = entries.Find(e => e.message == message && e.closingAt < 0);
            if (same != null) { same.until = now + seconds; return; }
            while (entries.Count >= MaxAlerts) Remove(entries[entries.Count - 1]);
            var entry = Build(message, level);
            entry.shownAt = now;
            entry.until = now + seconds;
            entry.y = SlidePixels;
            entries.Insert(0, entry);
        }

        private Entry Build(string message, OperatorAlertLevel level)
        {
            Color accent = level switch
            {
                OperatorAlertLevel.Success => FixtureUiPalette.Green,
                OperatorAlertLevel.Warning => FixtureUiPalette.Amber,
                OperatorAlertLevel.Error => FixtureUiPalette.Red,
                _ => FixtureUiPalette.Blue
            };
            string iconName = level switch
            {
                OperatorAlertLevel.Success => "success",
                OperatorAlertLevel.Warning => "warning",
                OperatorAlertLevel.Error => "error",
                _ => "info"
            };
            bool multiline = message.IndexOf('\n') >= 0;
            float cardHeight = multiline ? MultiLineCardHeight : CardHeight;
            var card = FixtureUiFactory.Rect(stack, "Alert", new Vector2(.5f, 1), new Vector2(.5f, 1), Vector2.zero, Vector2.zero);
            card.pivot = new Vector2(.5f, 1);
            card.sizeDelta = new Vector2(width, cardHeight);
            var group = card.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0;
            var surface = card.gameObject.AddComponent<Image>();
            surface.sprite = FixtureUiFactory.RoundedSprite(); surface.type = Image.Type.Sliced;
            surface.color = Color.white;
            var shadow = card.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(.06f, .14f, .25f, .22f); shadow.effectDistance = new Vector2(0, -3);
            var outline = card.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(accent.r, accent.g, accent.b, .55f); outline.effectDistance = new Vector2(1, -1);

            var bar = FixtureUiFactory.Rect(card, "Accent", Vector2.zero, new Vector2(0, 1), new Vector2(0, 6), new Vector2(5, -6));
            var barImage = bar.gameObject.AddComponent<Image>(); barImage.color = accent; barImage.raycastTarget = false;

            var badge = FixtureUiFactory.Rect(card, "Icon", new Vector2(0, .5f), new Vector2(0, .5f), new Vector2(16, -13), new Vector2(42, 13));
            var badgeImage = badge.gameObject.AddComponent<Image>();
            badgeImage.sprite = FixtureUiFactory.RoundedSprite(); badgeImage.type = Image.Type.Sliced;
            badgeImage.color = accent; badgeImage.raycastTarget = false;
            var iconSprite = Resources.Load<Sprite>("inha-icon-alert-" + iconName);
            if (iconSprite != null)
            {
                var glyph = FixtureUiFactory.Rect(badge, "Glyph", Vector2.one * .5f, Vector2.one * .5f, new Vector2(-11, -11), new Vector2(11, 11));
                var glyphImage = glyph.gameObject.AddComponent<Image>();
                glyphImage.sprite = iconSprite; glyphImage.color = Color.white;
                glyphImage.preserveAspect = true; glyphImage.raycastTarget = false;
            }
            else
            {
                string fallback = level switch
                {
                    OperatorAlertLevel.Success => "✓",
                    OperatorAlertLevel.Warning => "!",
                    OperatorAlertLevel.Error => "×",
                    _ => "i"
                };
                FixtureUiFactory.Text(badge, "Glyph", fallback, 15, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold);
            }

            float boxWidth = Mathf.Max(40f, width - 68f);
            float boxHeight = cardHeight - 8f;
            var text = FixtureUiFactory.Text(FixtureUiFactory.Rect(card, "Message", Vector2.zero, Vector2.one,
                new Vector2(54, 4), new Vector2(-14, -4)), "Label", message, MaxFontSize, FixtureUiPalette.Ink, TextAnchor.MiddleLeft);
            // Never wrap implicitly; only explicit '\n' breaks lines, and font size scales down to fit.
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            text.resizeTextForBestFit = false;
            text.lineSpacing = 1.14f;
            text.supportRichText = false;
            FitFontSize(text, boxWidth, boxHeight);

            var entry = new Entry { rect = card, group = group, message = message, height = cardHeight };
            var button = card.gameObject.AddComponent<Button>();
            button.targetGraphic = surface;
            button.transition = Selectable.Transition.None;
            button.onClick.AddListener(() => Close(entry));
            return entry;
        }

        private static void FitFontSize(Text text, float maxWidth, float maxHeight)
        {
            for (int size = MaxFontSize; size >= MinFontSize; size--)
            {
                text.fontSize = size;
                if (text.preferredWidth <= maxWidth && text.preferredHeight <= maxHeight)
                    return;
            }
            text.fontSize = MinFontSize;
        }

        private void Close(Entry entry)
        {
            if (entry.closingAt < 0) entry.closingAt = Time.unscaledTime;
        }

        private void Remove(Entry entry)
        {
            entries.Remove(entry);
            if (entry.rect != null) Destroy(entry.rect.gameObject);
        }

        private void Update()
        {
            float now = Time.unscaledTime, target = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.closingAt < 0 && now >= entry.until) entry.closingAt = now;
                float fadeIn = Mathf.Clamp01((now - entry.shownAt) / FadeSeconds);
                float fadeOut = entry.closingAt < 0 ? 1 : 1 - Mathf.Clamp01((now - entry.closingAt) / FadeSeconds);
                if (fadeOut <= 0) { Remove(entry); i--; continue; }
                entry.group.alpha = Mathf.Min(fadeIn, fadeOut);
                entry.group.blocksRaycasts = entry.closingAt < 0;
                // Cards ease toward their stacked slot; a new card also slides down into place.
                float goal = -target + (entry.closingAt < 0 ? 0 : SlidePixels * (1 - fadeOut));
                entry.y = Mathf.Lerp(entry.y, goal, 1 - Mathf.Exp(-18 * Time.unscaledDeltaTime));
                entry.rect.anchoredPosition = new Vector2(0, entry.y);
                target += entry.height + Gap;
            }
        }
    }
}
