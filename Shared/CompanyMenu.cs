using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem;

namespace CookiesShared
{
    // Private overlay. All fonts are borrowed from the running game. Nothing on
    // the game's canvas or on LethalConfig's prefabs is edited.
    internal abstract class CompanyMenu : MonoBehaviour
    {
        protected static readonly Color White = Hex(255, 238, 222);
        protected static readonly Color Orange = Hex(255, 144, 0);
        protected static readonly Color Red = Hex(235, 76, 63);
        protected static readonly Color Muted = Hex(212, 167, 144);
        protected static readonly Color Dark = Hex(30, 3, 3);
        protected static readonly Color Shade = Hex(55, 7, 5);
        protected static readonly Color Line = Hex(147, 57, 38);
        internal static Color Hex(byte r, byte g, byte b, byte a = 255) => new Color32(r, g, b, a);
        protected RectTransform panel;
        protected TMP_FontAsset font;
        private GameObject previous;
        private Selectable last;
        private bool openedInRound;
        private GameNetcodeStuff.PlayerControllerB opener;
        private bool closing;
        private CanvasGroup parentGroup;
        private Action afterClose;
        private static int backFrame = -1;
        private TMP_InputField editing;
        private string editStart;
        private static TMP_FontAsset companyFont;
        protected const float Width = 1180f;

        protected static T Create<T>(string name) where T : CompanyMenu
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            return root.AddComponent<T>();
        }

        protected void Begin(string heading, string subtitle, Action finish = null, CompanyMenu parent = null)
        {
            afterClose = finish;
            opener = ClientRuntime.Local;
            openedInRound = StartOfRound.Instance;
            var es = EventSystem.current;
            previous = es ? es.currentSelectedGameObject : null;
            if (parent)
            {
                parentGroup = parent.GetComponent<CanvasGroup>();
                parentGroup.interactable = parentGroup.blocksRaycasts = false;
                parentGroup.alpha = 0;
            }
            // Unity unloads unused assets on a scene change. Reacquire only on opening.
            if (!companyFont)
                foreach (var f in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                    if (f && f.name == "3270-Regular SDF") { companyFont = f; break; }
            font = companyFont ? companyFont : TMP_Settings.defaultFontAsset;
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = (short)(parent ? 32761 : 32760);
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280, 720);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var veil = Box((RectTransform)transform, 0, 0, 0, 0, Hex(14, 1, 1));
            veil.anchorMax = Vector2.one;
            veil.anchorMin = Vector2.zero;
            veil.GetComponent<Image>().raycastTarget = true;
            panel = Rect(veil, 0, 0, Width, 656, "Settings");
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, .5f);
            Text(panel, 0, 0, 730, 54, heading, 39, Red);
            Text(panel, 730, 3, 450, 50, subtitle, 23, Orange, TextAlignmentOptions.MidlineRight);
            Box(panel, 0, 58, Width, 2, Line);
        }

        protected static RectTransform Rect(RectTransform parent, float x, float y, float w, float h, string name = "Cell")
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        protected static RectTransform Box(RectTransform p, float x, float y, float w, float h, Color c)
        {
            var rect = Rect(p, x, y, w, h, "Fill");
            var image = rect.gameObject.AddComponent<Image>();
            image.color = c;
            image.raycastTarget = false;
            return rect;
        }

        protected static void Outline(RectTransform p, Color c, float weight = 1.35f)
        {
            var size = p.sizeDelta;
            Box(p, 0, 0, size.x, weight, c);
            Box(p, 0, size.y - weight, size.x, weight, c);
            Box(p, 0, weight, weight, size.y - weight * 2, c);
            Box(p, size.x - weight, weight, weight, size.y - weight * 2, c);
        }

        protected TextMeshProUGUI Text(RectTransform p, float x, float y, float w, float h, string content,
            float size, Color c, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft, bool wrap = false)
        {
            var label = Rect(p, x, y, w, h, "Label").gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.color = c;
            label.alignment = align;
            label.richText = false;
            label.raycastTarget = false;
            label.enableWordWrapping = wrap;
            label.enableAutoSizing = true;
            label.fontSize = label.fontSizeMax = size;
            label.fontSizeMin = Math.Min(16, size);
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.text = content;
            return label;
        }

        protected MenuButton Button(RectTransform p, float x, float y, float w, float h, string label, Action click,
            bool left = false, float size = 24, bool boxed = false)
        {
            var rect = Box(p, x, y, w, h, Color.clear);
            rect.name = label;
            var image = rect.GetComponent<Image>();
            image.raycastTarget = true;
            var t = Text(rect, 7, 0, w - 14, h, label, size, Orange, left ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center);
            if (boxed) Outline(rect, Line);
            var b = rect.gameObject.AddComponent<MenuButton>();
            b.Setup(t, image, click);
            return b;
        }

        protected static void Focus(Selectable target)
        {
            if (target && target.isActiveAndEnabled && EventSystem.current && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(target.gameObject);
        }

        // Unity's default directional navigation also sees the covered menu.
        // Recover focus if the new target is behind the overlay.
        protected void KeepFocus(Selectable fallback)
        {
            var system = EventSystem.current;
            if (!system || system.alreadySelecting) return;
            var selected = system.currentSelectedGameObject;
            if (selected && selected.transform.IsChildOf(transform))
            {
                if (!last || last.gameObject != selected) last = selected.GetComponent<Selectable>();
                return;
            }
            if (selected || !last || !last.isActiveAndEnabled || Gamepad.current != null)
                Focus(last && last.isActiveAndEnabled ? last : fallback);
        }

        protected TMP_InputField Input(RectTransform field, string value, string placeholder,
            float size, TextAlignmentOptions align, int limit)
        {
            var rect = Rect(field, 6, 1, field.sizeDelta.x - 12, field.sizeDelta.y - 2, "Text area");
            rect.gameObject.AddComponent<RectMask2D>();
            var label = Text(rect, 0, 0, rect.sizeDelta.x, rect.sizeDelta.y, "", size, White, align);
            label.enableAutoSizing = false;
            label.overflowMode = TextOverflowModes.Overflow;
            var image = field.GetComponent<Image>();
            image.raycastTarget = true;
            var input = field.gameObject.AddComponent<TMP_InputField>();
            input.textViewport = rect;
            input.textComponent = label;
            input.targetGraphic = image;
            input.customCaretColor = true;
            input.caretColor = Orange;
            input.richText = false;
            input.characterLimit = limit;
            input.onSelect.AddListener(value => { editing = input; editStart = value; });
            input.onEndEdit.AddListener(_ =>
            {
                if (input.wasCanceled) backFrame = Time.frameCount;
                if (editing == input) editing = null;
            });
            if (!string.IsNullOrEmpty(placeholder))
                input.placeholder = Text(rect, 0, 0, rect.sizeDelta.x, rect.sizeDelta.y, placeholder, size, Muted);
            input.SetTextWithoutNotify(value);
            return input;
        }

        protected bool Escape()
        {
            var keys = Keyboard.current;
            var pad = Gamepad.current;
            if (backFrame == Time.frameCount ||
                !((keys != null && keys.escapeKey.wasPressedThisFrame) ||
                  (pad != null && pad.buttonEast.wasPressedThisFrame))) return false;
            backFrame = Time.frameCount;
            // TMP may process cancel either before or after this Update.
            var field = editing;
            if (!field || !field.isFocused) return true;
            field.text = editStart;
            field.DeactivateInputField();
            editing = null;
            return false;
        }
        protected bool LostOwner => openedInRound && (!opener || opener != ClientRuntime.Local ||
            !opener.quickMenuManager || !opener.quickMenuManager.isMenuOpen);

        protected void Close()
        {
            if (closing) return;
            closing = true;
            gameObject.SetActive(false);
            Destroy(gameObject);
            Finish();
        }
        protected virtual void OnDestroy() => Finish();

        private void Finish()
        {
            if (parentGroup)
            {
                parentGroup.interactable = parentGroup.blocksRaycasts = true;
                parentGroup.alpha = 1;
                parentGroup = null;
            }
            var es = EventSystem.current;
            if (!closing) previous = null;
            if (previous && previous.activeInHierarchy && es && !es.alreadySelecting && !LostOwner)
                es.SetSelectedGameObject(previous);
            previous = null;
            var callback = afterClose;
            afterClose = null;
            callback?.Invoke();
        }
    }

    internal sealed class MenuButton : Button
    {
        private Image fill;
        private TextMeshProUGUI caption;
        private bool marked;
        internal Action Hint;
        internal string Label { get => caption.text; set { if (caption.text != value) { caption.text = value; gameObject.name = value; } } }
        internal void Setup(TextMeshProUGUI text, Image image, Action action)
        {
            transition = Transition.None;
            caption = text; fill = image; targetGraphic = image;
            if (action != null) onClick.AddListener(() =>
            {
                try { action(); }
                catch (Exception e) { ClientRuntime.WarnOnce("Menu action unavailable.", e); }
            });
            Style();
        }
        internal bool Marked { set { marked = value; Style(); } }
        internal void Style() => DoStateTransition(currentSelectionState, true);
        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            if (!fill || !caption) return;
            bool selected = state == SelectionState.Selected || state == SelectionState.Highlighted || state == SelectionState.Pressed;
            fill.color = selected ? CompanyMenu.Hex(255, 80, 9) : marked ? CompanyMenu.Hex(113, 32, 9) : Color.clear;
            caption.color = selected ? CompanyMenu.Hex(16, 0, 0) : marked ? CompanyMenu.Hex(255, 230, 192) : CompanyMenu.Hex(255, 144, 0);
        }
        public override void OnPointerEnter(PointerEventData e) { base.OnPointerEnter(e); Hint?.Invoke(); }
        public override void OnSelect(BaseEventData e) { base.OnSelect(e); Hint?.Invoke(); }
    }
}
