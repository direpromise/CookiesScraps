using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CookiesShared
{
    // One page of reusable controls. Gallery cards use the hotbar atlas and
    // prepare missing previews lazily. No extra scene, camera or item spawns.
    internal sealed class CollectionPanel : CompanyMenu
    {
        internal sealed class Entry
        {
            internal string Group, Label, Search = null, Alias = null;
            internal Action<Entry> Prepare = null;
            internal Texture Map = null;
            internal Rect Crop = new Rect(0, 0, 1, 1);
            internal Action Hear = null, Toggle = null;
            internal Func<bool> Blocked = null;
        }
        private sealed class Row
        {
            internal RectTransform Root;
            internal TextMeshProUGUI Category, Title;
            internal MenuButton Play, Toggle;
            internal RawImage Icon;
            internal Entry Model;
        }

        private const int Size = 8;
        private static CollectionPanel active;
        internal static bool Visible => active;
        private IList<Entry> all;
        private readonly List<Entry> filtered = new List<Entry>();
        private readonly List<string> groups = new List<string> { "All" };
        private readonly Row[] rows = new Row[Size];
        private readonly List<MenuButton> tabs = new List<MenuButton>();
        private TextMeshProUGUI empty, summary;
        private TMP_InputField search;
        private int first, group;
        private string query = "";
        private bool sounds, blockedOnly, filterDirty;

        internal static void InvalidateFilter()
        {
            if (active && active.sounds) active.filterDirty = true;
        }
        private MenuButton category, mode, previousPage, nextPage, back;
        private Entry playing;
        private Func<bool> running;
        private Action stop;

        internal static void Open(string title, IList<Entry> entries, Action close = null, Func<bool> isPlaying = null)
        {
            Dismiss();
            var m = active = Create<CollectionPanel>("Cookies collection");
            try { m.Build(title, entries, close, isPlaying); }
            catch { m.Close(); throw; }
        }

        private void Build(string title, IList<Entry> entries, Action close, Func<bool> isPlaying)
        {
            all = entries;
            stop = close;
            running = isPlaying;
            sounds = close != null;
            foreach (var e in entries)
            {
                if (!groups.Contains(e.Group)) groups.Add(e.Group);
                if (e.Alias != null && !groups.Contains(e.Alias)) groups.Add(e.Alias);
            }
            Begin(title, sounds ? "[ CookiesSounds ]" : title == "GIFT BOXES" ? "[ CookiesPresents ]" : "[ CookiesScraps ]", () =>
            {
                if (active == this) active = null;
                stop?.Invoke();
            }, SettingsPanel.Current);
            if (sounds) SoundFilters();
            else
            {
                int w = Math.Min(205, 920 / groups.Count);
                for (int i = 0; i < groups.Count; i++)
                {
                    int ix = i;
                    tabs.Add(Button(panel, i * w, 77, w - 7, 41, "> " + groups[i], () => { group = ix; first = 0; Draw(); }, true));
                }
                Text(panel, 925, 76, 255, 43, "Preview only", 21, Muted, TextAlignmentOptions.MidlineRight);
            }
            empty = Text(panel, 28, 308, 1124, 76, sounds ? "No matching recordings" : "No designs available",
                30, Muted, TextAlignmentOptions.Center);
            for (int i = 0; i < Size; i++)
            {
                var row = rows[i] = new Row();
                if (sounds) BuildSoundRow(i, row);
                else BuildCard(i, row);
            }
            Box(panel, 0, 592, Width, 1, Line);
            back = Button(panel, 0, 608, 204, 44, "> Back", Close, true, 26);
            summary = Text(panel, 218, 607, 492, 45, "", 22, Muted);
            previousPage = Button(panel, 728, 607, 221, 45, "[ Previous ]", () => { first = first > 0 ? first - Size : Math.Max(0, (filtered.Count - 1) / Size * Size); ShowPage(); });
            nextPage = Button(panel, 969, 607, 211, 45, "[ Next ]", () => { first = first + Size < filtered.Count ? first + Size : 0; ShowPage(); });
            Draw();
            Focus(back);
        }
        private void SoundFilters()
        {
            Text(panel, 420, 3, 415, 50, "Blocks save immediately", 19, Muted, TextAlignmentOptions.Center);
            Button(panel, 0, 75, 47, 44, "<", () => Filter(-1));
            category = Button(panel, 50, 75, 346, 44, "All", () => Filter(1), false, 23, true);
            category.GetComponentInChildren<TextMeshProUGUI>().enableWordWrapping = true;
            Button(panel, 399, 75, 47, 44, ">", () => Filter(1));
            var field = Box(panel, 461, 75, 394, 44, Dark);
            Outline(field, White, 1.5f);
            search = Input(field, "", "Search recordings...", 22, TextAlignmentOptions.MidlineLeft, 60);
            search.onValueChanged.AddListener(value => { query = value.Trim(); first = 0; Draw(); });
            mode = Button(panel, 870, 75, 310, 44, "", () => { blockedOnly = !blockedOnly; group = first = 0; Draw(); }, false, 22, true);
            Text(panel, 12, 131, 305, 36, "SOUND", 22, Red);
            Text(panel, 325, 131, 521, 36, "RECORDING", 22, Red);
            Box(panel, 0, 168, Width, 1, Line);
        }
        private void BuildSoundRow(int i, Row row)
        {
            row.Root = Box(panel, 0, 174 + i * 51, 1180, 48, i % 2 == 0 ? Shade : Dark);
            row.Category = Text(row.Root, 12, 0, 303, 48, "", 21, Muted, wrap: true);
            row.Title = Text(row.Root, 325, 0, 529, 48, "", 23, White, wrap: true);
            row.Play = Button(row.Root, 866, 4, 128, 40, "Play", () => Play(row.Model));
            row.Toggle = Button(row.Root, 1000, 4, 171, 40, "Block", () =>
            {
                row.Model.Toggle?.Invoke();
                Draw();
            });
        }

        private void BuildCard(int i, Row row)
        {
            row.Root = Box(panel, i % 4 * 299, 133 + i / 4 * 228, 283, 216, Dark);
            Outline(row.Root, Line);
            row.Category = Text(row.Root, 12, 4, 259, 28, "", 18, Orange);
            row.Icon = Rect(row.Root, 68, 23, 147, 147, "Preview").gameObject.AddComponent<RawImage>();
            row.Icon.raycastTarget = false;
            row.Title = Text(row.Root, 8, 167, 267, 41, "", 24, White, TextAlignmentOptions.Center);
        }

        private void Draw()
        {
            filterDirty = false;
            filtered.Clear();
            int count = 0;
            foreach (var e in all)
            {
                bool blocked = e.Blocked != null && e.Blocked();
                if (blocked) count++;
                if (query.Length > 0 && e.Label.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    e.Group.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (e.Search == null || e.Search.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                if ((group == 0 || groups[group] == e.Group || (e.Alias != null && groups[group] == e.Alias)) &&
                    (!blockedOnly || blocked)) filtered.Add(e);
            }
            if (sounds)
            {
                category.Label = groups[group] == "All" ? "All sounds" : groups[group];
                mode.Label = blockedOnly ? "Show all recordings" : "Blocked only (" + count + ")";
                mode.Marked = blockedOnly;
            }
            else for (int i = 0; i < tabs.Count; i++) tabs[i].Marked = i == group;
            ShowPage();
        }

        // Paging rebinds eight visible rows. Only the filter or block state
        // changing requires a full scan of the library.
        private void ShowPage()
        {
            if (filterDirty) { Draw(); return; }
            int pages = Math.Max(1, (filtered.Count + Size - 1) / Size);
            first = Mathf.Clamp(first, 0, (pages - 1) * Size);
            empty.enabled = filtered.Count == 0;
            for (int i = 0; i < Size; i++)
            {
                var row = rows[i];
                var e = row.Model = first + i < filtered.Count ? filtered[first + i] : null;
                if (row.Root.gameObject.activeSelf != (e != null)) row.Root.gameObject.SetActive(e != null);
                if (e == null) continue;
                row.Title.text = e.Label;
                row.Category.text = e.Alias == null ? e.Group :
                    (group == 0 ? e.Group + " / " + e.Alias : groups[group]);
                if (sounds)
                {
                    bool blocked = e.Blocked();
                    row.Toggle.Label = blocked ? "Unblock" : "Block";
                    row.Toggle.Marked = blocked;
                    row.Title.color = blocked ? Muted : White;
                }
                else
                {
                    e.Prepare?.Invoke(e);
                    row.Icon.enabled = e.Map;
                    row.Icon.texture = e.Map;
                    row.Icon.uvRect = e.Crop;
                }
            }
            if (sounds) RefreshPlayback();
            previousPage.gameObject.SetActive(pages > 1);
            nextPage.gameObject.SetActive(pages > 1);
            summary.text = filtered.Count + (filtered.Count == 1 ? (sounds ? " recording" : " design") : (sounds ? " recordings" : " designs")) +
                "     /     Page " + (first / Size + 1) + " of " + pages;
        }
        private void Play(Entry entry)
        {
            if (entry == null) return;
            if (playing == entry) { stop?.Invoke(); playing = null; }
            else { entry.Hear?.Invoke(); playing = entry; }
            RefreshPlayback();
        }
        private void RefreshPlayback()
        {
            bool visible = false;
            foreach (var row in rows)
            {
                bool live = playing != null && playing == row.Model;
                visible |= live;
                row.Play.Label = live ? "Stop" : "Play";
                row.Play.Marked = live;
            }
            if (!visible && playing != null) { stop?.Invoke(); playing = null; }
        }
        private void Filter(int delta) { group = (group + delta + groups.Count) % groups.Count; first = 0; Draw(); }
        private void Update()
        {
            if (LostOwner) { Close(); return; }
            if (filterDirty) Draw();
            KeepFocus(back);
            if (playing != null && running != null && !running()) { playing = null; RefreshPlayback(); }
            if (Escape()) Close();
        }
        internal static void Dismiss() { if (active) active.Close(); }
    }
}
