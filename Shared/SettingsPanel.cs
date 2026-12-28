using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Option = CookiesShared.ModMenu.Option;

namespace CookiesShared
{
    // Only save fields the player changed here. Pending edits to other mods in
    // LethalConfig belong to its Apply/Cancel buttons, not to this screen.
    internal sealed class SettingsPanel : CompanyMenu
    {
        private const int PageSize = 8;
        private readonly List<string> sections = new List<string>();
        private readonly Dictionary<string, List<Option>> groups = new Dictionary<string, List<Option>>();
        private readonly Dictionary<Option, object> values = new Dictionary<Option, object>();
        private readonly List<MenuButton> tabs = new List<MenuButton>();
        private static SettingsPanel active;
        internal static SettingsPanel Current => active;
        private RectTransform content, choiceList, choicePager;
        private TextMeshProUGUI choiceCount;
        private readonly MenuButton[] choiceRows = new MenuButton[PageSize];
        // Pages are built once on first visit, owned by this panel and released
        // with it. Refresh without firing any listeners when revisiting a page.
        private readonly Dictionary<(int, int), RectTransform> pagesBySection = new Dictionary<(int, int), RectTransform>();
        private readonly Dictionary<Option, Action> refresh = new Dictionary<Option, Action>();
        private TextMeshProUGUI help, title, status;
        private int section, page, choicePage;
        private Option choosing;
        private bool restartNeeded;
        private readonly Dictionary<Option, object> baseline = new Dictionary<Option, object>();
        private string CurrentGroup => sections[section];
        private List<Option> Rows => groups[CurrentGroup];

        internal static void Open()
        {
            if (active || ModMenu.Options.Count == 0) return;
            var m = active = Create<SettingsPanel>("Cookies settings");
            try { m.Build(); }
            catch { m.Close(); throw; }
        }

        internal static object Draft(ConfigEntryBase entry)
        {
            if (active)
                foreach (var pair in active.values)
                    if (pair.Key.Entry == entry) return pair.Value;
            return null;
        }

        private void Build()
        {
            foreach (var opt in ModMenu.Options)
            {
                if (!groups.TryGetValue(opt.Section, out var group))
                {
                    sections.Add(opt.Section);
                    groups.Add(opt.Section, group = new List<Option>());
                }
                group.Add(opt);
                restartNeeded |= opt.Restart && !Equals(opt.AtStartup, opt.Entry.BoxedValue);
                values.Add(opt, opt.Pending()); baseline.Add(opt, values[opt]);
            }
            string name = typeof(SettingsPanel).Assembly.GetName().Name;
            Begin(name.Replace("Cookies", "Cookies ").ToUpperInvariant(), "[ Settings ]", () =>
            {
                if (active == this) active = null;
                ModMenu.Stop?.Invoke();
            });
            var nav = Box(panel, 0, 83, 322, 462, Dark);
            Outline(nav, Muted);
            Text(nav, 18, 9, 280, 46, "SECTIONS", 31, Red);
            for (int i = 0; i < sections.Count; i++)
            {
                int index = i;
                tabs.Add(Button(nav, 11, 62 + i * 45, 300, 41, "> " + sections[i], () => SelectTab(index), true));
            }
            if (ModMenu.Browse != null)
            {
                Box(nav, 14, 390, 294, 1, Line);
                Button(nav, 12, 401, 298, 48, "[ " + ModMenu.BrowseName + " ]", () =>
                {
                    ModMenu.Stop?.Invoke();
                    ModMenu.Browse();
                }, false, 25);
            }
            var body = Box(panel, 346, 83, 834, 462, Dark);
            Outline(body, White);
            title = Text(body, 20, 8, 506, 45, "", 30, Red);
            help = Text(panel, 348, 548, 831, 62, "", 18, Muted, TextAlignmentOptions.MidlineLeft, true);
            status = Text(panel, 0, 549, 330, 60, "", 19, Orange);
            Button(panel, 0, 612, 322, 44, "> Back", Back, true, 26);
            Button(panel, 346, 612, 396, 44, "> Confirm changes", Save, true, 26);
            Button(panel, 806, 612, 374, 44, "> Reset section", ResetSection, true, 24);
            SelectTab(0);
            Focus(tabs[0]);
        }

        private void SelectTab(int next)
        {
            choosing = null; section = next; page = 0;
            for (int i = 0; i < tabs.Count; i++) tabs[i].Marked = i == next;
            Draw();
        }

        private void ShowHelp(Option opt)
        {
            help.text = (opt.Restart ? "Restart required. " : "") + opt.Entry.Description.Description;
        }
        private void ShowStatus()
        {
            int edits = 0;
            foreach (var p in values) if (!Equals(baseline[p.Key], p.Value)) edits++;
            status.text = edits != 0 ? edits + (edits == 1 ? " unsaved change" : " unsaved changes") :
                restartNeeded ? "Restart to finish applying" : "";
        }
        private void Set(Option opt, object value)
        {
            values[opt] = value;
            ShowHelp(opt);
            ShowStatus();
        }

        private void Draw()
        {
            if (content) content.gameObject.SetActive(false);
            title.text = (choosing == null ? CurrentGroup : choosing.Key).ToUpperInvariant();
            if (choosing != null) { DrawChoices(); return; }
            int count = Rows.Count;
            int pages = (count + PageSize - 1) / PageSize;
            int start = page * PageSize;
            if (pagesBySection.TryGetValue((section, page), out content))
            {
                for (int i = start; i < Math.Min(count, start + PageSize); i++) refresh[Rows[i]]();
                content.gameObject.SetActive(true);
                ShowHelp(Rows[start]);
                ShowStatus();
                return;
            }
            content = Rect(panel, 346, 83, 834, 462, "Controls");
            pagesBySection.Add((section, page), content);
            if (pages > 1) Pager(page, pages, i => { page = i; Draw(); });
            for (int i = start; i < Math.Min(count, start + PageSize); i++)
            {
                var opt = Rows[i];
                var row = Box(content, 14, 59 + (i - start) * 49, 806, 46, (i - start) % 2 == 0 ? Shade : Dark);
                var hint = row.gameObject.AddComponent<RowHint>();
                hint.Show = () => ShowHelp(opt);
                row.GetComponent<Image>().raycastTarget = true;
                string label = opt.Key.Replace(" (%)", "").Replace(" (seconds)", "");
                Text(row, 14, 0, 365, 48, label + (opt.Restart ? " *" : ""), 24, White);
                if (values[opt] is bool flag)
                {
                    var check = Button(row, 746, 6, 40, 36, flag ? "X" : "", null, false, 27);
                    Outline((RectTransform)check.transform, White, 2);
                    check.Hint = hint.Show;
                    refresh.Add(opt, () => check.Label = (bool)values[opt] ? "X" : "");
                    check.onClick.AddListener(() =>
                    {
                        bool set = !(bool)values[opt];
                        Set(opt, set); check.Label = set ? "X" : "";
                    });
                }
                else if (values[opt] is string choice)
                {
                    var b = Button(row, 380, 4, 409, 40, choice + "   >", () =>
                    {
                        choosing = opt;
                        choicePage = Math.Max(0, Array.IndexOf(Choices(), values[opt])) / PageSize;
                        Draw();
                    }, false, 23);
                    Outline((RectTransform)b.transform, White);
                    b.Hint = hint.Show;
                    refresh.Add(opt, () => b.Label = (string)values[opt] + "   >");
                }
                else AddSlider(row, opt, hint);
            }
            if (CurrentGroup == "Preview" && ModMenu.Preview != null)
            {
                Button(content, 21, 190, 312, 43, "[ Play next ]", () =>
                {
                    string cue = null; int volume = 0;
                    foreach (var opt in Rows)
                        if (values[opt] is string s) cue = s; else if (values[opt] is int v) volume = v;
                    ModMenu.Preview(cue, volume);
                });
                Button(content, 350, 190, 190, 43, "[ Stop ]", () => ModMenu.Stop?.Invoke());
            }
            ShowHelp(Rows[start]);
            ShowStatus();
        }

        private void AddSlider(RectTransform row, Option opt, RowHint hint)
        {
            var holder = Rect(row, 380, 0, 304, 48, "Slider");
            var hit = holder.gameObject.AddComponent<Image>(); hit.color = Color.clear;
            var rail = Rect(holder, 0, 18, 304, 12); Outline(rail, White, 2);
            var track = Rect(holder, 9, 13, 286, 22);
            // Slider stretches the handle across the track's full height.
            var handle = Box(track, 0, 0, 21, 0, White);
            Box(handle, 6, 5, 9, 12, Dark);
            handle.pivot = new Vector2(.5f, .5f);
            var slider = holder.gameObject.AddComponent<MenuSlider>();
            slider.Hover = hint.Show;
            slider.handleRect = handle;
            slider.targetGraphic = handle.GetComponent<Image>();
            var palette = slider.colors;
            palette.highlightedColor = palette.selectedColor = Orange;
            palette.pressedColor = Red;
            slider.colors = palette;
            var bounds = opt.Entry.Description.AcceptableValues;
            if (bounds is AcceptableValueRange<int> ints)
            {
                slider.minValue = ints.MinValue;
                slider.maxValue = ints.MaxValue;
                slider.wholeNumbers = true;
            }
            else if (bounds is AcceptableValueRange<float> floats)
            {
                slider.minValue = floats.MinValue;
                slider.maxValue = floats.MaxValue;
            }
            slider.SetValueWithoutNotify(Convert.ToSingle(values[opt]));
            string suffix = opt.Key.EndsWith("(%)") ? "%" : opt.Key.EndsWith("(seconds)") ? "s" : "";
            var edit = Box(row, 700, 4, 75, 38, Dark);
            var number = Input(edit, Format(opt), null, 22, TextAlignmentOptions.Center, 8);
            if (slider.wholeNumbers) number.characterValidation = TMP_InputField.CharacterValidation.Integer;
            else number.onValidateInput = DecimalCharacter;
            refresh.Add(opt, () =>
            {
                slider.SetValueWithoutNotify(Convert.ToSingle(values[opt]));
                number.SetTextWithoutNotify(Format(opt));
            });
            Text(row, 779, 4, 24, 38, suffix, 21, Muted);
            number.onEndEdit.AddListener(text =>
            {
                if (!number.wasCanceled && float.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint |
                    NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) && !float.IsNaN(v) && !float.IsInfinity(v))
                    slider.value = v;
                number.SetTextWithoutNotify(Format(opt));
            });
            slider.onValueChanged.AddListener(v =>
            {
                if (slider.wholeNumbers) Set(opt, Mathf.RoundToInt(v));
                else Set(opt, (float)Math.Round(v, 2));
                number.SetTextWithoutNotify(Format(opt));
            });
        }
        private static char DecimalCharacter(string text, int index, char c)
        {
            if (c >= '0' && c <= '9') return c;
            if ((c == '.' || c == ',') && text.IndexOf('.') < 0) return '.';
            return '\0';
        }

        private string Format(Option opt) =>
            Convert.ToString(values[opt], CultureInfo.InvariantCulture);

        private void Pager(int index, int pages, Action<int> change)
        {
            Button(content, 537, 10, 64, 40, "<", () => change((index + pages - 1) % pages));
            Text(content, 606, 10, 138, 40, (index + 1) + " / " + pages, 23, White, TextAlignmentOptions.Center);
            Button(content, 749, 10, 64, 40, ">", () => change((index + 1) % pages));
        }
        private string[] Choices() =>
            ((AcceptableValueList<string>)choosing.Entry.Description.AcceptableValues).AcceptableValues;
        private void DrawChoices()
        {
            if (!choiceList)
            {
                choiceList = Rect(panel, 346, 83, 834, 462, "Choices");
                choicePager = Rect(choiceList, 0, 0, 834, 56, "Pages");
                Button(choicePager, 537, 10, 64, 40, "<", () => MoveChoice(-1));
                choiceCount = Text(choicePager, 606, 10, 138, 40, "", 23, White, TextAlignmentOptions.Center);
                Button(choicePager, 749, 10, 64, 40, ">", () => MoveChoice(1));
                for (int i = 0; i < PageSize; i++)
                {
                    int slot = i;
                    choiceRows[i] = Button(choiceList, 14, 59 + i * 49, 806, 46, "", () =>
                    {
                        Set(choosing, Choices()[choicePage * PageSize + slot]);
                        choosing = null;
                        Draw();
                        Focus(tabs[section]);
                    }, true);
                }
            }
            content = choiceList;
            content.gameObject.SetActive(true);
            MoveChoice(0);
            Focus(choiceRows[0]);
            help.text = "Choose a value or go back to keep your selection.";
        }

        private void MoveChoice(int direction)
        {
            var list = Choices();
            int pages = Math.Max(1, (list.Length + PageSize - 1) / PageSize);
            choicePage = (choicePage + direction + pages) % pages;
            choicePager.gameObject.SetActive(pages > 1);
            choiceCount.text = (choicePage + 1) + " / " + pages;
            for (int i = 0; i < PageSize; i++)
            {
                int index = choicePage * PageSize + i;
                var b = choiceRows[i];
                b.gameObject.SetActive(index < list.Length);
                if (index >= list.Length) continue;
                b.Label = "> " + list[index];
                b.Marked = Equals(values[choosing], list[index]);
            }
        }

        private void ResetSection()
        {
            choosing = null;
            foreach (var opt in Rows) values[opt] = opt.Entry.DefaultValue;
            Draw();
        }

        private void Save()
        {
            int failed = 0;
            restartNeeded = false;
            foreach (var pair in values)
            {
                var option = pair.Key;
                if (!Equals(baseline[option], pair.Value))
                {
                    try
                    {
                        option.Commit(pair.Value);
                        baseline[option] = pair.Value;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        ClientRuntime.WarnOnce("Could not save " + option.Key + ".", e);
                    }
                }
                restartNeeded |= option.Restart && !Equals(option.AtStartup, option.Entry.BoxedValue);
            }
            choosing = null;
            Draw();
            if (failed > 0) status.text = failed == 1 ? "1 change failed to save" : failed + " changes failed to save";
            else if (!restartNeeded) status.text = "Changes saved";
        }

        private void Back()
        {
            if (choosing == null) { Close(); return; }
            choosing = null; Draw(); Focus(tabs[section]);
        }
        private void Update()
        {
            if (LostOwner) { Close(); return; }
            if (CollectionPanel.Visible) return;
            KeepFocus(tabs[section]);
            if (Escape()) Back();
        }
    }

    internal sealed class RowHint : MonoBehaviour, IPointerEnterHandler
    {
        internal Action Show;
        public void OnPointerEnter(PointerEventData e) => Show?.Invoke();
    }
    internal sealed class MenuSlider : Slider
    {
        internal Action Hover;
        public override void OnSelect(BaseEventData e) { base.OnSelect(e); Hover?.Invoke(); }
    }
}
