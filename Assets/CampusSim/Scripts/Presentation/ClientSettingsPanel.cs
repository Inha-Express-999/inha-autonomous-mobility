using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace InhaExpress.Client.Presentation
{
    internal sealed class ClientSettingsPanel : MonoBehaviour
    {
        private static readonly int[] FrameRates = { 0, 30, 60 };
        private readonly Button[] frameButtons = new Button[FrameRates.Length];
        private readonly Button[] textureButtons = new Button[2];
        private RectTransform overlay, settings, quitDialog, quitExplanation;
        private CanvasGroup dialogFade;
        private CanvasGroup content;
        private Button close, cancel, confirm;
        private Text confirmTitle, confirmExplanation, confirmLabel;
        private Action confirmAction;
        private Text volumeValue;
        private Button mute;
        private Slider volumeSlider;
        private Action<bool> setModal;
        private Func<bool> ownsServer;
        // Mobile only: the PC server connection and map display live here, not on the call screen.
        private readonly Button[] vegetationButtons = new Button[2];
        private GameObject previousSelection;
        private string preferences;
        private bool mobile, savedChanges, muted, reducedTextures;
        private int frameRate, defaultRate, defaultVsync, defaultTextureLimit;
        private float volume, defaultVolume;

        public static ClientSettingsPanel Create(RectTransform parent, CanvasGroup content, bool mobile, Action<bool> setModal,
            Func<bool> ownsServer)
        {
            var panel = parent.gameObject.AddComponent<ClientSettingsPanel>();
            panel.content = content;
            panel.mobile = mobile;
            panel.setModal = setModal;
            panel.ownsServer = ownsServer;
            panel.preferences = mobile ? "InhaMobil.Settings.Mobile." : "InhaMobil.Settings.PC.";
            panel.defaultRate = Application.targetFrameRate;
            panel.defaultVsync = QualitySettings.vSyncCount;
            panel.defaultTextureLimit = QualitySettings.globalTextureMipmapLimit;
            panel.defaultVolume = AudioListener.volume;
            panel.Build(parent);
            panel.Load();
            return panel;
        }

        public bool IsOpen => overlay != null && overlay.gameObject.activeSelf;

        public void OpenSettings()
        {
            Open(settings, close.gameObject);
        }
        public void ConfirmQuit() =>
            ShowConfirm("앱을 종료할까요?", !mobile && ownsServer() ? "이 앱에서 시작한 로컬 서버도 함께 종료됩니다." : null,
                "앱 종료", Quit, danger: true);

        public void ConfirmRestart() =>
            ShowConfirm("앱을 다시 시작할까요?", mobile
                    ? "로딩 화면부터 다시 시작하고 서버에 다시 연결합니다."
                    : "로딩 화면부터 다시 시작합니다. 새 운행이 시작되어 현재 차량·요청 상태가 초기화됩니다.",
                "다시 시작", Restart, danger: false);

        // The quit and restart confirmations share one dialog.
        private void ShowConfirm(string title, string explanation, string action, Action onConfirm, bool danger)
        {
            confirmTitle.text = title;
            confirmExplanation.text = explanation ?? "";
            quitExplanation.gameObject.SetActive(!string.IsNullOrEmpty(explanation));
            confirmLabel.text = action;
            ((Image)confirm.targetGraphic).color = danger ? FixtureUiPalette.DangerStrong : FixtureUiPalette.BlueStrong;
            confirmAction = onConfirm;
            Open(quitDialog, cancel.gameObject);
        }

        private void Build(RectTransform parent)
        {
            var dim = FixtureUiPalette.Navy;
            dim.a = .42f;
            overlay = FixtureUiFactory.Rect(parent, "Client Dialogs", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            dialogFade = overlay.gameObject.AddComponent<CanvasGroup>();
            var shade = FixtureUiFactory.Panel(overlay, "Backdrop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, dim);
            var backdrop = shade.gameObject.AddComponent<Button>();
            backdrop.transition = Selectable.Transition.None;
            backdrop.navigation = new Navigation { mode = Navigation.Mode.None };
            backdrop.onClick.AddListener(Close);
            settings = CreatePanel("Settings Panel");
            quitDialog = CreatePanel("Quit Dialog");
            var gearBadge = Row(settings, "Settings Badge", 18, 44, 20, 0);
            gearBadge.anchorMax = Vector2.up;
            gearBadge.offsetMax = new Vector2(64, -18);
            Badge(gearBadge, "settings", FixtureUiPalette.BlueWash, FixtureUiPalette.BlueStrong);
            Label(Row(settings, "Title", 18, 44, 76, 84), "설정", 26, bold: true);
            close = MakeButton(Right(settings, "Close Settings", 18, 60, 44, 20), "닫기", Close);
            Divider(settings, 76);
            BuildSettings();
            var powerBadge = Row(quitDialog, "Quit Badge", 20, 48, 20, 0);
            powerBadge.anchorMax = Vector2.up;
            powerBadge.offsetMax = new Vector2(68, -20);
            Badge(powerBadge, "power", FixtureUiPalette.DangerWash, FixtureUiPalette.DangerStrong);
            confirmTitle = Label(Row(quitDialog, "Title", 20, 48, 80, 20), "", 23, bold: true);
            quitExplanation = Row(quitDialog, "Quit Explanation", 80, 64, 20, 20);
            confirmExplanation = Label(quitExplanation, "", 15);
            confirmExplanation.horizontalOverflow = HorizontalWrapMode.Wrap;
            var actions = FixtureUiFactory.Rect(quitDialog, "Quit Actions", Vector2.zero, Vector2.right,
                new Vector2(20, 20), new Vector2(-20, 72));
            cancel = MakeButton(Segment(actions, "Cancel Quit", 0, 2), "취소", Close);
            confirm = MakeButton(Segment(actions, "Confirm Quit", 1, 2), "", () => confirmAction?.Invoke(), danger: true);
            confirmLabel = confirm.GetComponentInChildren<Text>(true);
            overlay.gameObject.SetActive(false);
        }

        private RectTransform CreatePanel(string name)
        {
            var rect = FixtureUiFactory.Panel(overlay, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
                FixtureUiPalette.Surface);
            Round(rect.GetComponent<Image>(), mobile ? .34f : .5f);
            return rect;
        }

        private void BuildSettings()
        {
            var viewport = FixtureUiFactory.Rect(settings, "Settings Scroll", Vector2.zero, Vector2.one,
                new Vector2(20, 20), new Vector2(-20, -94));
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.viewport = viewport;
            bool connection = mobile;
            float top = connection ? 112 : 0;
            var rows = Row(viewport, "Settings Content", 0, 556 + top, 0, 0);
            rows.pivot = new Vector2(.5f, 1);
            rows.anchoredPosition = Vector2.zero;
            scroll.content = rows;
            if (connection) BuildMobileSections(rows);

            var graphics = Section(rows, "그래픽", top, 232);
            Label(Row(graphics, "Frame Rate Title", 50, 24, 16, 16), "프레임 제한", 15);
            var fps = Row(graphics, "Frame Rate Options", 78, 44, 16, 16);
            string[] fpsLabels = { "기본", "30 FPS", "60 FPS" };
            for (int i = 0; i < FrameRates.Length; i++)
            {
                int rate = FrameRates[i];
                frameButtons[i] = MakeButton(Segment(fps, "FPS " + rate, i, FrameRates.Length),
                    fpsLabels[i], () => { frameRate = rate; SaveValues(); });
            }
            Label(Row(graphics, "Texture Title", 138, 24, 16, 16), "텍스처 품질", 15);
            var texture = Row(graphics, "Texture Options", 166, 44, 16, 16);
            textureButtons[0] = MakeButton(Segment(texture, "Texture Default", 0, 2), "기본",
                () => { reducedTextures = false; SaveValues(); });
            textureButtons[1] = MakeButton(Segment(texture, "Texture Reduced", 1, 2), "절약",
                () => { reducedTextures = true; SaveValues(); });

            var sound = Section(rows, "사운드", top + 244, 142);
            Label(Row(sound, "Volume Title", 48, 24, 16, 100), "전체 음량", 15);
            volumeValue = Label(Right(sound, "Volume Value", 48, 72, 24, 16), "", 15, bold: true);
            volumeValue.alignment = TextAnchor.MiddleRight;
            BuildSlider(Row(sound, "Master Volume", 78, 44, 16, 128));
            mute = MakeButton(Right(sound, "Mute", 78, 100, 44, 16), "",
                () => { muted = !muted; SaveValues(); });

            var other = Section(rows, "기타", top + 398, 158);
            Label(Row(other, "App Version", 48, 44, 16, 138), $"앱 버전  v{Application.version}", 15);
            MakeButton(Right(other, "Reset Settings", 48, 108, 44, 16), "기본값 복원", ResetSettings);
            Label(Row(other, "Restart Title", 102, 44, 16, 138), "앱 다시 시작", 15);
            MakeButton(Right(other, "Restart App", 102, 108, 44, 16), "재시작", ConfirmRestart);
        }

        private void BuildMobileSections(RectTransform rows)
        {
            var display = Section(rows, "지도 표시", 0, 100);
            Label(Row(display, "Vegetation Title", 50, 36, 16, 196), "나무·잔디", 15);
            var options = Right(display, "Vegetation Options", 46, 176, 40, 16);
            vegetationButtons[0] = MakeButton(Segment(options, "Vegetation On", 0, 2), "표시", () => SetVegetation(true));
            vegetationButtons[1] = MakeButton(Segment(options, "Vegetation Off", 1, 2), "숨김", () => SetVegetation(false));
            RefreshVegetation();
        }

        private void SetVegetation(bool visible)
        {
            InhaExpress.Client.MapClient.VegetationDisplaySettings.SetMobileVisible(visible);
            RefreshVegetation();
        }

        private void RefreshVegetation()
        {
            bool visible = InhaExpress.Client.MapClient.VegetationDisplaySettings.MobileVisible;
            if (vegetationButtons[0] == null) return;
            SetChoice(vegetationButtons[0], visible);
            SetChoice(vegetationButtons[1], !visible);
        }

        private void BuildSlider(RectTransform rect)
        {
            volumeSlider = rect.gameObject.AddComponent<Slider>();
            var track = FixtureUiFactory.Panel(rect, "Track", new Vector2(0, .5f), new Vector2(1, .5f),
                new Vector2(0, -3), new Vector2(0, 3), FixtureUiPalette.Line);
            Round(track.GetComponent<Image>(), 1);
            track.GetComponent<Image>().raycastTarget = false;
            var fill = FixtureUiFactory.Panel(track, "Fill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
                FixtureUiPalette.Blue);
            Round(fill.GetComponent<Image>(), 1);
            fill.GetComponent<Image>().raycastTarget = false;
            var handleArea = FixtureUiFactory.Rect(rect, "Handle Area", Vector2.zero, Vector2.one,
                new Vector2(11, 0), new Vector2(-11, 0));
            var handle = FixtureUiFactory.Panel(handleArea, "Handle", new Vector2(0, .5f), new Vector2(0, .5f),
                new Vector2(-11, -11), new Vector2(11, 11), FixtureUiPalette.BlueStrong);
            Round(handle.GetComponent<Image>(), .75f);
            var hit = rect.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            volumeSlider.targetGraphic = handle.GetComponent<Image>();
            volumeSlider.fillRect = fill;
            volumeSlider.handleRect = handle;
            volumeSlider.onValueChanged.AddListener(value => { volume = value; SaveValues(); });
        }

        private void Load()
        {
            frameRate = PlayerPrefs.GetInt(preferences + "FrameRate", 0);
            if (Array.IndexOf(FrameRates, frameRate) < 0) frameRate = 0;
            reducedTextures = PlayerPrefs.GetInt(preferences + "ReducedTextures", 0) == 1;
            muted = PlayerPrefs.GetInt(preferences + "Muted", 0) == 1;
            volume = PlayerPrefs.GetFloat(preferences + "Volume", defaultVolume);
            volume = float.IsFinite(volume) ? Mathf.Clamp01(volume) : defaultVolume;
            Apply();
        }

        private void SaveValues()
        {
            Apply();
            PlayerPrefs.SetInt(preferences + "FrameRate", frameRate);
            PlayerPrefs.SetInt(preferences + "ReducedTextures", reducedTextures ? 1 : 0);
            PlayerPrefs.SetInt(preferences + "Muted", muted ? 1 : 0);
            PlayerPrefs.SetFloat(preferences + "Volume", volume);
            savedChanges = true;
        }

        private void Apply()
        {
            int sync = frameRate == 0 ? defaultVsync : 0;
            int target = frameRate == 0 ? defaultRate : frameRate;
            if (QualitySettings.vSyncCount != sync) QualitySettings.vSyncCount = sync;
            if (Application.targetFrameRate != target) Application.targetFrameRate = target;
            int limit = defaultTextureLimit + (reducedTextures ? 1 : 0);
            if (QualitySettings.globalTextureMipmapLimit != limit) QualitySettings.globalTextureMipmapLimit = limit;
            AudioListener.volume = muted ? 0 : volume;
            for (int i = 0; i < FrameRates.Length; i++)
                SetChoice(frameButtons[i], frameRate == FrameRates[i]);
            SetChoice(textureButtons[0], !reducedTextures);
            SetChoice(textureButtons[1], reducedTextures);
            volumeSlider.SetValueWithoutNotify(volume);
            volumeValue.text = Mathf.RoundToInt(volume * 100) + "%";
            mute.GetComponentInChildren<Text>(true).text = muted ? "음소거 해제" : "음소거";
            SetChoice(mute, muted);
        }

        private void ResetSettings()
        {
            frameRate = 0;
            reducedTextures = muted = false;
            volume = defaultVolume;
            SaveValues();
        }

        private void Open(RectTransform panel, GameObject selection)
        {
            if (!overlay.gameObject.activeSelf)
            {
                previousSelection = EventSystem.current?.currentSelectedGameObject;
                dialogFade.alpha = 0;
            }
            settings.gameObject.SetActive(panel == settings);
            quitDialog.gameObject.SetActive(panel == quitDialog);
            overlay.gameObject.SetActive(true);
            Layout();
            content.interactable = content.blocksRaycasts = false;
            setModal(true);
            EventSystem.current?.SetSelectedGameObject(selection);
        }

        private void Close()
        {
            overlay.gameObject.SetActive(false);
            content.interactable = content.blocksRaycasts = true;
            setModal(false);
            EventSystem.current?.SetSelectedGameObject(previousSelection);
            FlushPreferences();
        }

        private void LateUpdate()
        {
            if (overlay == null || !overlay.gameObject.activeSelf) return;
            if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) Close();
            else dialogFade.alpha = Mathf.MoveTowards(dialogFade.alpha, 1, Time.unscaledDeltaTime / .16f);
        }

        private void OnRectTransformDimensionsChange()
        {
            if (overlay != null && settings != null && quitDialog != null && overlay.gameObject.activeSelf) Layout();
        }

        private void Layout()
        {
            // Mobile: a taller bottom sheet so the sections read without cramped scrolling.
            Place(settings, 484, mobile ? Mathf.Max(672, overlay.rect.height * .86f) : 672);
            Place(quitDialog, 416, quitExplanation.gameObject.activeSelf ? 232 : 152);
        }

        private void Place(RectTransform panel, float width, float height)
        {
            height = Mathf.Min(height, Mathf.Max(1, overlay.rect.height - 24));
            width = Mathf.Min(width, Mathf.Max(1, overlay.rect.width - 24));
            panel.anchorMin = panel.anchorMax = mobile ? new Vector2(.5f, 0) : new Vector2(.5f, .5f);
            panel.pivot = mobile ? new Vector2(.5f, 0) : new Vector2(.5f, .5f);
            panel.sizeDelta = new Vector2(mobile ? Mathf.Max(1, overlay.rect.width - 24) : width, height);
            panel.anchoredPosition = mobile ? new Vector2(0, 12) : Vector2.zero;
        }

        private void Quit()
        {
            FlushPreferences();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.ExitPlaymode();
#else
            Application.Quit();
#endif
        }

        private void Restart()
        {
            FlushPreferences();
            if (!ClientBootstrap.Restart())
            {
                Debug.LogWarning("CAMPUS_CLIENT_RESTART unavailable: no client bootstrap");
                Close();
            }
        }

        private void FlushPreferences()
        {
            if (!savedChanges) return;
            PlayerPrefs.Save();
            savedChanges = false;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) FlushPreferences();
        }

        private void OnDestroy()
        {
            FlushPreferences();
            if (preferences == null) return;
            AudioListener.volume = defaultVolume;
            if (Application.targetFrameRate != defaultRate) Application.targetFrameRate = defaultRate;
            if (QualitySettings.vSyncCount != defaultVsync) QualitySettings.vSyncCount = defaultVsync;
            if (QualitySettings.globalTextureMipmapLimit != defaultTextureLimit)
                QualitySettings.globalTextureMipmapLimit = defaultTextureLimit;
        }

        private static RectTransform Row(Transform root, string name, float y, float height, float left, float right) =>
            FixtureUiFactory.Rect(root, name, Vector2.up, Vector2.one,
                new Vector2(left, -y - height), new Vector2(-right, -y));

        private static RectTransform Right(Transform root, string name, float y, float width, float height, float right) =>
            FixtureUiFactory.Rect(root, name, Vector2.one, Vector2.one,
                new Vector2(-right - width, -y - height), new Vector2(-right, -y));

        private static Text Label(RectTransform rect, string value, int size, bool bold = false) =>
            FixtureUiFactory.Text(rect, "Label", value, size, bold ? FixtureUiPalette.Navy : FixtureUiPalette.Ink,
                TextAnchor.MiddleLeft, bold ? FontStyle.Bold : FontStyle.Normal);

        private static RectTransform Section(RectTransform rows, string value, float top, float height)
        {
            var card = Row(rows, value, top, height, 0, 0);
            var edge = card.gameObject.AddComponent<Image>();
            edge.color = FixtureUiPalette.Line;
            edge.raycastTarget = false;
            Round(edge, .6f);
            var surface = FixtureUiFactory.Panel(card, "Surface", Vector2.zero, Vector2.one, Vector2.one, -Vector2.one,
                FixtureUiPalette.Canvas);
            var paper = surface.GetComponent<Image>();
            paper.raycastTarget = false;
            Round(paper, .65f);
            Label(Row(card, "Section Title", 12, 30, 16, 16), value, 18, bold: true);
            return card;
        }

        private static void Divider(RectTransform parent, float top)
        {
            var line = Row(parent, "Divider", top, 1, 20, 20).gameObject.AddComponent<Image>();
            line.color = FixtureUiPalette.Line;
            line.raycastTarget = false;
        }

        private static RectTransform Segment(Transform row, string name, int index, int count) =>
            FixtureUiFactory.Rect(row, name, new Vector2((float)index / count, 0), new Vector2((float)(index + 1) / count, 1),
                new Vector2(index == 0 ? 0 : 4, 0), new Vector2(index == count - 1 ? 0 : -4, 0));

        private static void SetChoice(Button button, bool selected)
        {
            ((Image)button.targetGraphic).color = selected ? FixtureUiPalette.BlueStrong : FixtureUiPalette.Surface;
            button.GetComponentInChildren<Text>(true).color = selected ? Color.white : FixtureUiPalette.Ink;
        }

        internal static Button MakeIconButton(RectTransform rect, string icon, string fallbackLabel, Action onClick, bool danger = false)
        {
            var button = MakeButton(rect, fallbackLabel, onClick);
            ((Image)button.targetGraphic).color = danger ? FixtureUiPalette.DangerWash : FixtureUiPalette.BlueWash;
            var tint = danger ? FixtureUiPalette.DangerStrong : FixtureUiPalette.BlueStrong;
            if (AddIcon(button.transform, icon, tint, 20)) button.GetComponentInChildren<Text>().enabled = false;
            else button.GetComponentInChildren<Text>().color = tint;
            return button;
        }

        private static void Badge(RectTransform rect, string icon, Color fill, Color tint)
        {
            var surface = rect.gameObject.AddComponent<Image>();
            surface.color = fill;
            surface.raycastTarget = false;
            Round(surface, .55f);
            AddIcon(rect, icon, tint, 21);
        }

        private static bool AddIcon(Transform parent, string name, Color tint, float size)
        {
            var sprite = Resources.Load<Sprite>("inha-icon-" + name);
            if (sprite == null) return false;
            var rect = FixtureUiFactory.Rect(parent, "Icon", Vector2.one * .5f, Vector2.one * .5f,
                Vector2.one * (-size * .5f), Vector2.one * (size * .5f));
            var icon = rect.gameObject.AddComponent<Image>();
            icon.sprite = sprite;
            icon.color = tint;
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            return true;
        }

        private static Button MakeButton(RectTransform rect, string text, Action onClick, bool danger = false)
        {
            var button = FixtureUiFactory.Button(rect, "Button", text, Color.white, out var label);
            var image = (Image)button.targetGraphic;
            image.color = danger ? FixtureUiPalette.DangerStrong : FixtureUiPalette.Canvas;
            Round(image, .55f);
            var colors = button.colors;
            colors.highlightedColor = colors.selectedColor = Color.Lerp(Color.white, FixtureUiPalette.Navy, .07f);
            colors.pressedColor = Color.Lerp(Color.white, FixtureUiPalette.Navy, .17f);
            button.colors = colors;
            label.color = danger ? Color.white : FixtureUiPalette.Ink;
            button.onClick.AddListener(() => onClick());
            return button;
        }

        private static void Round(Image image, float scale)
        {
            image.sprite = FixtureUiFactory.RoundedSprite();
            image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = scale;
        }
    }
}
