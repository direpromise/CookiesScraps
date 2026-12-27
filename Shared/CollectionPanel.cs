using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;

namespace CookiesShared
{
    // Created only from LethalConfig. Eight visible entries at most, no prefab
    // spawns, camera, HUD changes or idle Update after the panel closes.
    internal sealed class CollectionPanel : MonoBehaviour
    {
        internal sealed class Entry
        {
            internal string Group, Label, Search = null;
            internal Action<Entry> Prepare = null;
            internal Texture Map = null;
            internal Rect Crop = new Rect(0, 0, 1, 1);
            internal Action Hear = null, Toggle = null;
            internal Func<bool> Blocked = null;
        }

        private const int Size = 8;
        private static readonly Color Ink = new Color(.055f,.064f,.082f);
        private static readonly Color Slate = new Color(.115f,.137f,.171f);
        private static readonly Color Gold = new Color(1f,.75f,.34f);
        private static readonly Color Muted = new Color(.69f,.76f,.82f);
        private static CollectionPanel active;
        private Font font;
        private RectTransform panel, page;
        private IList<Entry> all;
        private readonly List<Entry> filtered = new List<Entry>();
        private readonly List<string> groups = new List<string> { "All" };
        private int first, group;
        private string query = "";
        private bool blockedOnly, sounds;
        private Action onClose;
        private sealed class Row
        {
            internal RectTransform Root;
            internal Text Category, Title, Toggle;
            internal RawImage Icon;
            internal Entry Model;
        }
        private readonly Row[] rows = new Row[Size];
        private Text category, mode, empty, summary;
        private InputField search;
        private bool fromPause;
        private GameNetcodeStuff.PlayerControllerB opener;

        internal static void Open(string title, IList<Entry> entries, Action close = null)
        {
            if (active) active.Close();
            var go = new GameObject("Cookies collection", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            active = go.AddComponent<CollectionPanel>();
            try { active.Build(title, entries, close); }
            catch { active.Close(); throw; }
        }

        private void Build(string title, IList<Entry> entries, Action close)
        {
            all = entries;
            opener = ClientRuntime.Local;
            fromPause = opener && opener.quickMenuManager && opener.quickMenuManager.isMenuOpen;
            onClose = close;
            sounds = close != null;
            foreach (var e in entries) if (!groups.Contains(e.Group)) groups.Add(e.Group);
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvas = GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            var scaler = GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1200, 800);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var veil = Box((RectTransform)transform, 0,0,0,0,new Color(.01f,.015f,.03f,.89f));
            veil.anchorMin = Vector2.zero; veil.anchorMax = Vector2.one;
            panel = Box(veil, 0,0,1100,710,Ink);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f,.5f);
            Label(panel, 30,16,820,54,title,31,Gold,TextAnchor.MiddleLeft);
            Button(panel, 970,23,100,42,"Close",Close);
            if (sounds)
            {
                var field = Box(panel,492,76,266,40,Slate);
                var input = search = field.gameObject.AddComponent<InputField>();
                input.targetGraphic=field.GetComponent<Image>();
                input.textComponent=Label(field,10,0,246,40,"",18,Color.white,TextAnchor.MiddleLeft);
                input.placeholder=Label(field,10,0,246,40,"Search recordings",18,Muted,TextAnchor.MiddleLeft);
                input.caretColor=Gold;
                input.characterLimit=60;
                input.onValueChanged.AddListener(value=>{query=value.Trim();first=0;Draw();});
            }
            page = Rect(panel,0,76,1100,634);
            Button(page,30,0,52,40,"<",()=>Filter(-1));
            category = Button(page,88,0,334,40,groups[group],()=>Filter(1));
            Button(page,428,0,52,40,">",()=>Filter(1));
            if (sounds)
                mode = Button(page,770,0,300,40,"",()=>{blockedOnly=!blockedOnly;group=first=0;Draw();});
            else Label(page,580,0,490,40,"Preview only    /    No changes to your rolls",17,Muted,TextAnchor.MiddleRight);
            empty = Label(page,40,250,1020,70,sounds ? "No matching recordings" : "No designs available",26,Muted);
            for (int i=0;i<Size;i++)
            {
                var row = rows[i] = new Row();
                if (sounds)
                {
                    row.Root = Box(page,30,55+i*63,1040,57,Slate);
                    row.Category = Label(row.Root,14,1,229,55,"",17,Muted,TextAnchor.MiddleLeft);
                    row.Title = Label(row.Root,248,1,520,55,"",19,Color.white,TextAnchor.MiddleLeft);
                    Button(row.Root,779,8,93,41,"Play",()=>row.Model?.Hear?.Invoke());
                    row.Toggle = Button(row.Root,882,8,148,41,"",()=>{row.Model?.Toggle?.Invoke();Draw();});
                }
                else
                {
                    row.Root = Box(page,30+i%4*263,56+i/4*253,251,240,Slate);
                    row.Icon = Rect(row.Root,43,4,165,165).gameObject.AddComponent<RawImage>();
                    row.Icon.raycastTarget = false;
                    row.Title = Label(row.Root,6,165,239,38,"",21,Color.white);
                    row.Category = Label(row.Root,4,201,243,32,"",16,Gold);
                }
            }
            Button(page,30,570,156,43,"Previous",()=>{first=first>0?first-Size:Math.Max(0,(filtered.Count-1)/Size*Size);Draw();});
            summary = Label(page,200,570,700,43,"",19,Muted);
            Button(page,914,570,156,43,"Next",()=>{first=first+Size<filtered.Count?first+Size:0;Draw();});
            Draw();
        }

        private void Draw()
        {
            filtered.Clear();
            int count = 0;
            foreach (var e in all)
            {
                bool blocked = e.Blocked != null && e.Blocked();
                if (blocked) count++;
                if (query.Length>0 && e.Label.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0 &&
                    e.Group.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0 &&
                    (e.Search == null || e.Search.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)) continue;
                if ((group == 0 || groups[group] == e.Group) && (!blockedOnly || blocked)) filtered.Add(e);
            }
            first = Mathf.Clamp(first,0,Math.Max(0,(filtered.Count-1)/Size*Size));
            category.text = groups[group];
            if (mode) mode.text = blockedOnly ? "Show all recordings" : "Blocked only  ("+count+")";
            empty.enabled = filtered.Count == 0;
            for (int i=0;i<Size;i++)
            {
                var row = rows[i];
                var e = row.Model = first+i < filtered.Count ? filtered[first+i] : null;
                if (row.Root.gameObject.activeSelf != (e != null)) row.Root.gameObject.SetActive(e != null);
                if (e == null) continue;
                row.Title.text = e.Label;
                row.Category.text = e.Group;
                if (sounds)
                {
                    bool blocked = e.Blocked();
                    row.Toggle.text = blocked ? "Unblock" : "Block";
                    row.Toggle.color = blocked ? Gold : Color.white;
                }
                else
                {
                    e.Prepare?.Invoke(e);
                    row.Icon.enabled = e.Map;
                    row.Icon.texture = e.Map;
                    row.Icon.uvRect = e.Crop;
                }
            }
            summary.text = filtered.Count+" entries    /    Page "+(first/Size+1)+" of "+Math.Max(1,(filtered.Count+Size-1)/Size);
        }

        private void Filter(int delta) { group=(group+delta+groups.Count)%groups.Count;first=0;Draw(); }
        private static RectTransform Rect(RectTransform parent,float x,float y,float w,float h)
        {
            var node=(RectTransform)new GameObject("Cell",typeof(RectTransform)).transform;
            node.SetParent(parent,false);
            node.anchorMin=node.anchorMax=node.pivot=new Vector2(0,1);
            node.anchoredPosition=new Vector2(x,-y);
            node.sizeDelta=new Vector2(w,h);
            return node;
        }
        private static RectTransform Box(RectTransform parent,float x,float y,float w,float h,Color c)
        {
            var node=Rect(parent,x,y,w,h);
            node.gameObject.AddComponent<Image>().color=c;
            return node;
        }
        private Text Label(RectTransform parent,float x,float y,float w,float h,string label,int size,Color c,TextAnchor align=TextAnchor.MiddleCenter)
        {
            var text=Rect(parent,x,y,w,h).gameObject.AddComponent<Text>();
            text.font=font; text.fontSize=size; text.color=c; text.text=label;
            text.alignment=align; text.supportRichText=false; text.raycastTarget=false;
            text.resizeTextForBestFit=true; text.resizeTextMaxSize=size; text.resizeTextMinSize=11;
            return text;
        }
        private Text Button(RectTransform parent,float x,float y,float w,float h,string title,Action action,bool accent=false)
        {
            var root=Box(parent,x,y,w,h,Color.white);
            var button=root.gameObject.AddComponent<Button>();
            button.targetGraphic=root.GetComponent<Image>();
            var colors=button.colors;
            colors.normalColor=accent?Gold:new Color(.21f,.26f,.33f);
            colors.highlightedColor=accent?Color.white:new Color(.33f,.41f,.5f);
            colors.selectedColor=colors.normalColor;
            colors.pressedColor=new Color(.47f,.55f,.63f);
            colors.fadeDuration=.06f;
            button.colors=colors;
            button.onClick.AddListener(() =>
            {
                try { action(); }
                catch (Exception error) { ClientRuntime.WarnOnce("Gallery action unavailable.", error); }
            });
            return Label(root,3,0,w-6,h,title,19,accent?Ink:Color.white);
        }
        private void Update()
        {
            if (fromPause && (!opener || opener != ClientRuntime.Local ||
                !opener.quickMenuManager || !opener.quickMenuManager.isMenuOpen))
            {
                Close();
                return;
            }
            if (Keyboard.current == null || !Keyboard.current.escapeKey.wasPressedThisFrame) return;
            if (search && search.isFocused) search.DeactivateInputField();
            else Close();
        }
        internal static void Dismiss() { if (active) active.Close(); }
        private void Close()
        {
            if (active == this) active = null;
            var stop = onClose;
            onClose = null;
            gameObject.SetActive(false);
            Destroy(gameObject);
            stop?.Invoke();
        }
        private void OnDestroy() { if (active==this) active=null; onClose?.Invoke(); }
    }
}
