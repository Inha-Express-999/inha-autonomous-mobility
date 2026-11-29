using System;
using UnityEngine;
using UnityEngine.UI;

namespace InhaExpress.Client.Presentation
{
    internal sealed class ClientStartupScreen : MonoBehaviour
    {
        private RawImage artwork;
        private AspectRatioFitter artworkFit;
        private Texture2D startupTexture, fadeTexture;
        private Text title, detail, percentage;
        private RectTransform status, progressFill;
        private Button action;
        private InputField address;
        private bool mobile, showAddress;
        private int displayedProgress = -1;

        public static ClientStartupScreen Create(Transform parent, bool mobile)
        {
            var root = new GameObject("Inha Mobil Startup", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(parent, false);
            // A Player can reach the startup canvas before any of the world cameras are loaded.
            var camera = new GameObject("Startup Camera", typeof(Camera)).GetComponent<Camera>();
            camera.transform.SetParent(root.transform, false);
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = FixtureUiPalette.Navy;
            camera.cullingMask = 0;
            camera.depth = -100;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = mobile ? new Vector2(390, 390 * 16f / 9) : new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            FixtureUiFactory.EnsureEventSystem(parent);
            var screen = root.AddComponent<ClientStartupScreen>();
            screen.Build(mobile);
            return screen;
        }

        private void Build(bool mobile)
        {
            this.mobile = mobile;
            var background = FixtureUiFactory.Panel(transform, "Background", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, FixtureUiPalette.Navy);
            var image = FixtureUiFactory.Rect(background, "Startup Artwork", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            artwork = image.gameObject.AddComponent<RawImage>();
            startupTexture = Resources.Load<Texture2D>(mobile ? "inha-mobil-startup-mobile" : "inha-mobil-startup-pc");
            artwork.texture = startupTexture;
            artwork.raycastTarget = false;
            if (startupTexture != null)
            {
                artworkFit = image.gameObject.AddComponent<AspectRatioFitter>();
                artworkFit.aspectRatio = (float)startupTexture.width / startupTexture.height;
                FitArtwork();
            }
            else artwork.enabled = false;

            AddBottomFade(mobile ? 320 : 192);
            var safe = FixtureUiFactory.Rect(transform, "Safe Area", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero);
            safe.gameObject.AddComponent<SafeAreaPanel>();
            var version = FixtureUiFactory.Text(safe, "Startup Version", $"v{Application.version}", 12,
                FixtureUiPalette.Line, TextAnchor.MiddleRight);
            version.rectTransform.anchorMin = version.rectTransform.anchorMax = Vector2.right;
            version.rectTransform.offsetMin = new Vector2(-160, 2);
            version.rectTransform.offsetMax = new Vector2(-24, 22);
            var footer = FixtureUiFactory.Rect(safe, "Startup Footer",
                new Vector2(mobile ? 0 : .04f, 0), new Vector2(mobile ? 1 : .96f, 0),
                new Vector2(mobile ? 24 : 0, mobile ? 24 : 28),
                new Vector2(mobile ? -24 : 0, mobile ? 24 : 28));
            status = FixtureUiFactory.Rect(footer, "Startup Status", Vector2.zero, Vector2.right, Vector2.zero, Vector2.zero);
            var alignment = mobile ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            title = FixtureUiFactory.Text(status, "Startup Stage", "", mobile ? 24 : 26,
                FixtureUiPalette.Surface, alignment, FontStyle.Bold);
            Position(title.rectTransform, 0, 0, 58, 92);
            detail = FixtureUiFactory.Text(status, "Startup Detail", "", 16, FixtureUiPalette.Line, alignment);
            Position(detail.rectTransform, 0, mobile ? 0 : 152, 18, 56);
            detail.resizeTextForBestFit = true;
            detail.resizeTextMinSize = 14;
            detail.resizeTextMaxSize = 16;

            var railColor = FixtureUiPalette.Line;
            railColor.a = .34f;
            var track = FixtureUiFactory.Panel(status, "Progress Track", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, railColor);
            Position(track, 0, 56, mobile ? 5 : 4, mobile ? 11 : 12);
            percentage = FixtureUiFactory.Text(status, "Startup Percentage", "", 16, FixtureUiPalette.Surface,
                TextAnchor.MiddleRight, FontStyle.Bold);
            var percentageRect = percentage.rectTransform;
            percentageRect.anchorMin = percentageRect.anchorMax = Vector2.right;
            percentageRect.offsetMin = new Vector2(-48, -4);
            percentageRect.offsetMax = new Vector2(0, 20);
            progressFill = FixtureUiFactory.Panel(track, "Progress", Vector2.zero, Vector2.one,
                Vector2.zero, Vector2.zero, FixtureUiPalette.Blue);
            Round(track.GetComponent<Image>(), raycastTarget: false);
            Round(progressFill.GetComponent<Image>(), raycastTarget: false);

            action = FixtureUiFactory.Button(footer, "Startup Connect", mobile ? "연결" : "다시 시도",
                FixtureUiPalette.Surface, out var actionLabel);
            actionLabel.fontSize = 17;
            Round(action.GetComponent<Image>(), radiusScale: mobile ? .5f : 1f);
            var colors = action.colors;
            colors.normalColor = colors.pressedColor = FixtureUiPalette.BlueStrong;
            colors.highlightedColor = colors.selectedColor = FixtureUiPalette.Blue;
            action.colors = colors;
            var actionRect = (RectTransform)action.transform;
            actionRect.anchorMin = actionRect.anchorMax = Vector2.right;
            actionRect.offsetMin = new Vector2(mobile ? -88 : -128, mobile ? 0 : 18);
            actionRect.offsetMax = new Vector2(0, mobile ? 52 : 70);
            action.gameObject.SetActive(false);

            if (!mobile) return;
            var field = FixtureUiFactory.Panel(footer, "Startup Server Address", Vector2.zero, Vector2.right,
                Vector2.zero, new Vector2(-100, 52), FixtureUiPalette.Surface);
            address = field.gameObject.AddComponent<InputField>();
            address.targetGraphic = field.GetComponent<Image>();
            Round((Image)address.targetGraphic, radiusScale: .5f);
            address.keyboardType = TouchScreenKeyboardType.URL;
            address.textComponent = FixtureUiFactory.Text(field, "Address", "", 16, FixtureUiPalette.Ink, TextAnchor.MiddleLeft);
            address.placeholder = FixtureUiFactory.Text(field, "Address Hint", "192.168.0.10:8765", 16,
                FixtureUiPalette.Muted, TextAnchor.MiddleLeft);
            foreach (var label in new[] { address.textComponent, (Text)address.placeholder })
            {
                label.rectTransform.offsetMin = new Vector2(16, 0);
                label.rectTransform.offsetMax = new Vector2(-16, 0);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            address.gameObject.SetActive(false);
        }

        public void ConfigureConnection(string initialAddress, Action<string> connect)
        {
            if (address != null) address.SetTextWithoutNotify(initialAddress ?? string.Empty);
            action.onClick.AddListener(() => connect(address != null ? address.text : null));
        }

        public void Show(string heading, int progress, string message = "", bool canRetry = false)
        {
            title.text = heading;
            detail.text = message;
            bool hasDetail = !string.IsNullOrEmpty(message);
            if (detail.gameObject.activeSelf != hasDetail)
            {
                detail.gameObject.SetActive(hasDetail);
                Position(title.rectTransform, 0, 0, hasDetail ? 58 : 27, hasDetail ? 92 : 61);
            }
            if (displayedProgress != progress)
            {
                displayedProgress = progress;
                progressFill.anchorMax = new Vector2(progress / 100f, 1);
                percentage.text = progress + "%";
            }
            if (address != null && canRetry && !showAddress)
            {
                showAddress = true;
                status.anchoredPosition = Vector2.up * 68;
                title.alignment = detail.alignment = TextAnchor.MiddleLeft;
                address.gameObject.SetActive(true);
            }
            action.gameObject.SetActive(canRetry || showAddress);
        }

        private void OnRectTransformDimensionsChange() => FitArtwork();

        private void FitArtwork()
        {
            if (artworkFit == null) return;
            var viewport = ((RectTransform)transform).rect;
            float aspect = viewport.height > 0 ? viewport.width / viewport.height : 0;
            var mode = mobile && aspect >= .4f && aspect <= .7f
                ? AspectRatioFitter.AspectMode.EnvelopeParent
                : AspectRatioFitter.AspectMode.FitInParent;
            if (artworkFit.aspectMode != mode) artworkFit.aspectMode = mode;
        }

        private void AddBottomFade(float height)
        {
            var band = FixtureUiFactory.Rect(transform, "Bottom Fade", Vector2.zero, Vector2.right,
                Vector2.zero, Vector2.up * height).gameObject.AddComponent<RawImage>();
            fadeTexture = new Texture2D(1, 4, TextureFormat.RGBA32, false)
            {
                name = "Startup bottom fade",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            fadeTexture.SetPixels(new[] { Color.white, new Color(1, 1, 1, .94f),
                new Color(1, 1, 1, .72f), Color.clear });
            fadeTexture.Apply(false, true);
            band.texture = fadeTexture;
            band.color = FixtureUiPalette.Navy;
            band.raycastTarget = false;
        }

        private static void Round(Image image, float radiusScale = 1, bool raycastTarget = true)
        {
            image.sprite = FixtureUiFactory.RoundedSprite();
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = radiusScale;
            image.raycastTarget = raycastTarget;
        }

        private static void Position(RectTransform rect, float left, float right, float bottom, float top)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.right;
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, top);
        }

        private void OnDestroy()
        {
            if (artwork != null) artwork.texture = null;
            if (startupTexture != null) Resources.UnloadAsset(startupTexture);
            if (fadeTexture != null) Destroy(fadeTexture);
        }
    }
}
