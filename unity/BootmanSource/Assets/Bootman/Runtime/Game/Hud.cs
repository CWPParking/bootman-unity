using System;
using System.Collections.Generic;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Bootman.Game
{
    public enum ButtonStyle { Primary, Gold, Secondary, Danger }

    public sealed class SheetButton
    {
        public string Label; public bool Enabled = true; public ButtonStyle Style = ButtonStyle.Primary; public Action OnClick;
    }

    public sealed class SheetModel
    {
        public string Key, Title, Subtitle, Headline, Quote, QuoteBy, Note; public Tone HeadlineTone = Tone.Neutral;
        /// <summary>Optional close-up picture (Resources path, e.g. "Art/clamp-closeup") and its height in UI points.</summary>
        public string Art; public float ArtHeight = 120;
        public List<EvidenceCheck> Checks = new List<EvidenceCheck>();
        public List<SheetButton> Buttons = new List<SheetButton>();
    }

    /// <summary>Runtime UI Toolkit HUD built in code: landing screen, stat bar, vehicle sheet, chips, toasts.
    /// Branding follows the web game: navy/teal/cream/gold, compact controls, the map dominates play.</summary>
    public class Hud : MonoBehaviour
    {
        public static readonly Color Navy = Mats.Hex("#0f2b3c"), NavyDeep = Mats.Hex("#0a1f2c"), Teal = Mats.Hex("#1f6f6a"), Cream = Mats.Hex("#f7f1e1"),
            Gold = Mats.Hex("#f6c945"), Green = Mats.Hex("#2fa84f"), Red = Mats.Hex("#d8463b"), Muted = Mats.Hex("#9fb3bf");

        UIDocument _doc;
        VisualElement _root, _world, _chips, _sheet, _landing, _overlay, _toastBox, _footer;
        Label _credits, _boots, _paid, _level, _clock, _footerText; Button _footerButton;
        string _sheetKey;
        readonly List<Label> _chipPool = new List<Label>();
        Vector2 _downPos; bool _down;
        public event Action<Vector2> WorldTapped; // screen coordinates (origin bottom-left)
        /// <summary>Camera gestures on the map: drag delta in screen pixels (y up), zoom factor (above 1 = zoom out),
        /// and the view button that switches between following Bootman and the whole lot.</summary>
        public event Action<Vector2> WorldDragged; public event Action<float> WorldZoomed; public event Action ViewToggled;
        readonly Dictionary<int, Vector3> _pointers = new Dictionary<int, Vector3>(); bool _dragging; float _pinch;
        float PinchSpan() { Vector3 a = default, b = default; int i = 0; foreach (var p in _pointers.Values) { if (i == 0) a = p; else if (i == 1) b = p; i++; } return i >= 2 ? (a - b).magnitude : 0; }
        public event Action BeerPongRequested, DerbyRequested, TravelRequested;
        Button _pongButton, _derbyButton, _viewButton, _travelButton;

        public static Hud Create(Transform parent)
        {
            var go = new GameObject("HUD"); go.transform.SetParent(parent, false);
            var hud = go.AddComponent<Hud>();
            hud._doc = go.AddComponent<UIDocument>();
            var ps = Resources.Load<PanelSettings>("BootmanPanelSettings");
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize; ps.referenceResolution = new Vector2Int(540, 960);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; ps.match = .5f;
            }
            hud._doc.panelSettings = ps;
            hud.BuildTree();
            return hud;
        }

        internal static T S<T>(T e, Action<IStyle> f) where T : VisualElement { f(e.style); return e; }
        internal static Label L(string text, int size, Color c, bool bold = false) => S(new Label(text), s => { s.fontSize = size; s.color = c; if (bold) s.unityFontStyleAndWeight = FontStyle.Bold; s.whiteSpace = WhiteSpace.Normal; s.marginBottom = 0; s.marginTop = 0; s.paddingLeft = 0; s.paddingRight = 0; });
        internal static void Radius(IStyle s, float r) { s.borderTopLeftRadius = r; s.borderTopRightRadius = r; s.borderBottomLeftRadius = r; s.borderBottomRightRadius = r; }
        internal static void Pad(IStyle s, float v, float h) { s.paddingTop = v; s.paddingBottom = v; s.paddingLeft = h; s.paddingRight = h; }
        internal static void Border(IStyle s, float w, Color c) { s.borderTopWidth = w; s.borderBottomWidth = w; s.borderLeftWidth = w; s.borderRightWidth = w; s.borderTopColor = c; s.borderBottomColor = c; s.borderLeftColor = c; s.borderRightColor = c; }

        void BuildTree()
        {
            _root = _doc.rootVisualElement;
            _root.style.flexGrow = 1;
            if (Shapes.Font != null) _root.style.unityFontDefinition = FontDefinition.FromFont(Shapes.Font);
            _root.pickingMode = PickingMode.Ignore;

            _world = S(new VisualElement { name = "world-input" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; });
            _world.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.isPrimary) _pointers.Clear(); // drop any finger whose release was never delivered
                _pointers[e.pointerId] = e.position;
                if (_pointers.Count == 1) { _down = true; _dragging = false; _downPos = e.position; }
                else { _down = false; _pinch = PinchSpan(); } // a second finger turns the gesture into a pinch, never a tap
            });
            _world.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (!_pointers.ContainsKey(e.pointerId)) return;
                var size = _root.layout.size; if (size.x <= 0) return;
                var last = _pointers[e.pointerId]; _pointers[e.pointerId] = e.position;
                if (_pointers.Count >= 2)
                {
                    float span = PinchSpan();
                    if (_pinch > 1 && span > 1) WorldZoomed?.Invoke(_pinch / span);
                    _pinch = span; return;
                }
                if (!_down) return;
                if (!_dragging && ((Vector2)e.position - _downPos).magnitude > 14f) { _dragging = true; last = _downPos; }
                if (_dragging) WorldDragged?.Invoke(new Vector2((e.position.x - last.x) * Screen.width / size.x, -(e.position.y - last.y) * Screen.height / size.y));
            });
            _world.RegisterCallback<PointerUpEvent>(e =>
            {
                _pointers.Remove(e.pointerId);
                if (!_down) return; _down = false;
                if (_dragging || ((Vector2)e.position - _downPos).magnitude > 14f) return; // a drag is not a tap
                var size = _root.layout.size; if (size.x <= 0) return;
                var screen = new Vector2(e.position.x * Screen.width / size.x, Screen.height - e.position.y * Screen.height / size.y);
                WorldTapped?.Invoke(screen);
            });
            _world.RegisterCallback<PointerCancelEvent>(e => { _pointers.Remove(e.pointerId); _down = false; });
            _world.RegisterCallback<WheelEvent>(e => WorldZoomed?.Invoke(e.delta.y > 0 ? 1.12f : 1 / 1.12f));
            _root.Add(_world);

            _chips = S(new VisualElement { name = "chips", pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; });
            _root.Add(_chips);

            // Top bar
            var top = S(new VisualElement { name = "top-bar", pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.right = 8; s.top = 8; s.flexDirection = FlexDirection.Row; s.flexWrap = Wrap.Wrap; s.alignItems = Align.Center; });
            var brand = Chip(null); brand.style.backgroundColor = NavyDeep;
            var logo = Resources.Load<Texture2D>("company-logo");
            if (logo != null) brand.Add(S(new Image { image = logo, scaleMode = ScaleMode.ScaleToFit }, s => { s.width = 22; s.height = 22; s.marginRight = 6; }));
            brand.Add(L("THE BOOTMAN", 15, Gold, true));
            top.Add(brand);
            _credits = StatChip(top, "Credits"); _boots = StatChip(top, "Boots"); _paid = StatChip(top, "Paid"); _level = StatChip(top, "Level"); _clock = StatChip(top, "Shift");
            _root.Add(top);

            // Town mini game: Red Door Tavern is next door (pauses the patrol while open)
            _pongButton = MakeButton(new SheetButton { Label = "RED DOOR BEER PONG", Style = ButtonStyle.Danger, OnClick = () => BeerPongRequested?.Invoke() });
            _pongButton.name = "open-beer-pong";
            S(_pongButton, s => { s.position = Position.Absolute; s.right = 8; s.bottom = 8; s.fontSize = 12; s.minHeight = 36; Pad(s, 6, 10); s.marginTop = 0; });
            _root.Add(_pongButton);
            _derbyButton = MakeButton(new SheetButton { Label = "HOME RUN DERBY", Style = ButtonStyle.Secondary, OnClick = () => DerbyRequested?.Invoke() });
            _derbyButton.name = "open-derby";
            S(_derbyButton, s => { s.position = Position.Absolute; s.right = 8; s.bottom = 50; s.fontSize = 12; s.minHeight = 36; Pad(s, 6, 10); s.marginTop = 0; });
            _root.Add(_derbyButton);

            // Camera: switch between the close view that follows Bootman and the whole lot
            _viewButton = MakeButton(new SheetButton { Label = "LOT VIEW", Style = ButtonStyle.Secondary, OnClick = () => ViewToggled?.Invoke() });
            _viewButton.name = "toggle-view";
            S(_viewButton, s => { s.position = Position.Absolute; s.right = 8; s.top = 100; s.fontSize = 12; s.minHeight = 34; Pad(s, 5, 10); s.marginTop = 0; });
            _root.Add(_viewButton);
            // Drive to another lot (only lots unlocked in the shop are offered)
            _travelButton = MakeButton(new SheetButton { Label = "TRAVEL", Style = ButtonStyle.Secondary, OnClick = () => TravelRequested?.Invoke() });
            _travelButton.name = "open-travel";
            S(_travelButton, s => { s.position = Position.Absolute; s.right = 8; s.top = 142; s.fontSize = 12; s.minHeight = 34; Pad(s, 5, 10); s.marginTop = 0; });
            _root.Add(_travelButton);

            _toastBox = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.top = 92; s.left = 0; s.right = 0; s.alignItems = Align.Center; });
            _root.Add(_toastBox);

            _footer = S(new VisualElement { name = "footer", pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.bottom = 8; s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; });
            _footerText = L("", 13, Cream); var ft = Chip(null); ft.Add(_footerText); _footer.Add(ft);
            _footerButton = MakeButton(new SheetButton { Label = "", Style = ButtonStyle.Gold }); _footerButton.style.marginLeft = 6; _footer.Add(_footerButton);
            _root.Add(_footer);

            _sheet = S(new VisualElement { name = "vehicle-sheet" }, s =>
            {
                s.position = Position.Absolute; s.left = 8; s.right = 8; s.bottom = 52; s.maxWidth = 560; s.alignSelf = Align.Center;
                s.backgroundColor = new Color(Navy.r, Navy.g, Navy.b, .96f); Radius(s, 16); Pad(s, 12, 14); Border(s, 1, Teal);
            });
            _sheet.style.display = DisplayStyle.None;
            _root.Add(_sheet);
        }

        VisualElement Chip(string name) => S(new VisualElement { name = name, pickingMode = PickingMode.Ignore }, s =>
        { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; s.backgroundColor = new Color(Navy.r, Navy.g, Navy.b, .9f); Radius(s, 10); Pad(s, 5, 9); s.marginRight = 5; s.marginBottom = 5; });

        Label StatChip(VisualElement parent, string caption)
        {
            var c = Chip("stat-" + caption.ToLowerInvariant());
            c.Add(S(L(caption.ToUpperInvariant() + " ", 10, Muted, true), s => s.marginRight = 3));
            var v = L("-", 14, Cream, true); c.Add(v); parent.Add(c); return v;
        }

        internal static Button MakeButton(SheetButton b)
        {
            var btn = new Button(() => b.OnClick?.Invoke()) { text = b.Label };
            var bg = b.Style == ButtonStyle.Gold ? Gold : b.Style == ButtonStyle.Secondary ? Teal : b.Style == ButtonStyle.Danger ? Red : Green;
            var fg = b.Style == ButtonStyle.Gold ? NavyDeep : Color.white;
            S(btn, s => { s.backgroundColor = b.Enabled ? bg : new Color(.35f, .4f, .44f); s.color = b.Enabled ? fg : new Color(.8f, .82f, .84f); Radius(s, 12); Pad(s, 10, 14); s.fontSize = 15; s.unityFontStyleAndWeight = FontStyle.Bold; Border(s, 0, bg); s.marginTop = 6; s.marginLeft = 0; s.marginRight = 0; s.minHeight = 44; });
            btn.SetEnabled(b.Enabled);
            return btn;
        }

        public void SetStats(int credits, int ready, int paid, int level, float remaining)
        {
            _credits.text = Rules.FormatCredits(credits);
            _boots.text = $"{ready}/{Rules.Capacity}";
            _paid.text = paid.ToString();
            _level.text = level.ToString();
            int sec = Mathf.CeilToInt(remaining); _clock.text = $"{sec / 60}:{sec % 60:00}";
        }

        public void SetFooter(string text, string buttonLabel, Action onClick)
        {
            _footerText.parent.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
            _footerText.text = text ?? "";
            _footerButton.style.display = buttonLabel == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (buttonLabel != null && _footerButton.text != buttonLabel)
            {
                var nb = MakeButton(new SheetButton { Label = buttonLabel, Style = ButtonStyle.Gold, OnClick = onClick }); nb.style.marginLeft = 6; nb.style.marginTop = 0;
                _footer.Remove(_footerButton); _footerButton = nb; _footer.Add(nb);
            }
        }

        /// <summary>Hides the whole patrol HUD (while a mini game owns the screen).</summary>
        /// <summary>The HUD's UI Toolkit root, for screens layered on the patrol HUD (GameMenus).</summary>
        public VisualElement Root => _root;
        public void SetVisible(bool on) { _root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        public bool SheetVisible => _sheet.style.display == DisplayStyle.Flex;
        /// <summary>Removes every toast on screen (arriving at another lot).</summary>
        public void ClearToasts() => _toastBox.Clear();
        public void HideSheet() { _sheet.style.display = DisplayStyle.None; _sheetKey = null; }

        public void SetSheet(SheetModel m)
        {
            if (m == null) { HideSheet(); return; }
            if (m.Key != null && m.Key == _sheetKey && _sheet.style.display == DisplayStyle.Flex) return;
            _sheetKey = m.Key; _sheet.Clear(); _sheet.style.display = DisplayStyle.Flex;
            var head = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.alignItems = Align.FlexStart; });
            var titles = new VisualElement(); titles.Add(L(m.Title, 20, Cream, true));
            if (!string.IsNullOrEmpty(m.Subtitle)) titles.Add(S(L(m.Subtitle.ToUpperInvariant(), 11, Muted, true), s => s.marginTop = 2));
            head.Add(titles); _sheet.Add(head);
            var art = string.IsNullOrEmpty(m.Art) ? null : Resources.Load<Texture2D>(m.Art);
            if (art != null) _sheet.Add(S(new Image { image = art, scaleMode = ScaleMode.ScaleToFit, name = "sheet-art" }, s => { s.height = m.ArtHeight; s.marginTop = 8; Radius(s, 10); }));
            if (!string.IsNullOrEmpty(m.Headline))
            {
                var c = m.HeadlineTone == Tone.Bad ? Red : m.HeadlineTone == Tone.Good ? Green : m.HeadlineTone == Tone.Unknown ? Gold : Teal;
                _sheet.Add(S(L(m.Headline, 14, Color.white, true), s => { s.backgroundColor = c; Radius(s, 8); Pad(s, 5, 9); s.marginTop = 8; s.alignSelf = Align.FlexStart; }));
            }
            foreach (var ch in m.Checks)
            {
                var row = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.marginTop = 5; s.borderBottomWidth = 1; s.borderBottomColor = new Color(1, 1, 1, .08f); s.paddingBottom = 4; });
                row.Add(L(ch.Label, 12, Muted));
                var c = ch.Tone == Tone.Bad ? Mats.Hex("#ff8a7f") : ch.Tone == Tone.Good ? Mats.Hex("#7fe09a") : ch.Tone == Tone.Unknown ? Gold : Cream;
                var mark = ch.Tone == Tone.Bad ? "✕ " : ch.Tone == Tone.Good ? "✓ " : ch.Tone == Tone.Unknown ? "? " : "";
                row.Add(S(L(mark + ch.Value, 12, c, true), s => { s.unityTextAlign = TextAnchor.MiddleRight; s.maxWidth = new Length(62, LengthUnit.Percent); }));
                _sheet.Add(row);
            }
            if (!string.IsNullOrEmpty(m.Quote))
            {
                var q = S(new VisualElement(), s => { s.backgroundColor = Cream; Radius(s, 12); Pad(s, 8, 10); s.marginTop = 8; });
                if (!string.IsNullOrEmpty(m.QuoteBy)) q.Add(L(m.QuoteBy.ToUpperInvariant(), 10, Teal, true));
                q.Add(L("“" + m.Quote + "”", 14, NavyDeep, true));
                _sheet.Add(q);
            }
            if (!string.IsNullOrEmpty(m.Note)) _sheet.Add(S(L(m.Note, 12, Cream), s => s.marginTop = 7));
            foreach (var b in m.Buttons) _sheet.Add(MakeButton(b));
        }

        public void Toast(string text, Color? color = null, float seconds = 2.2f)
        {
            var t = S(L(text, 16, NavyDeep, true), s => { s.backgroundColor = color ?? Gold; Radius(s, 14); Pad(s, 8, 14); s.marginBottom = 6; });
            t.pickingMode = PickingMode.Ignore;
            _toastBox.Add(t);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn((long)(seconds * 1000));
        }

        /// <summary>World-anchored labels, positioned each frame (screen coordinates, origin bottom-left).</summary>
        const float ChipTopLimit = 86; // below the top stat bar (toasts start at 92)
        public void SetChips(List<(Vector2 screen, string text, Color color)> chips)
        {
            var size = _root.layout.size; if (size.x <= 0 || float.IsNaN(size.x)) return;
            while (_chipPool.Count < chips.Count)
            {
                var l = S(L("", 11, NavyDeep, true), s => { s.position = Position.Absolute; Radius(s, 8); Pad(s, 3, 7); s.unityTextAlign = TextAnchor.MiddleCenter; });
                l.pickingMode = PickingMode.Ignore; _chips.Add(l); _chipPool.Add(l);
            }
            for (int i = 0; i < _chipPool.Count; i++)
            {
                var l = _chipPool[i];
                if (i >= chips.Count) { l.style.display = DisplayStyle.None; continue; }
                var c = chips[i]; l.style.display = DisplayStyle.Flex; l.text = c.text; l.style.backgroundColor = c.color;
                float x = c.screen.x * size.x / Screen.width, y = (Screen.height - c.screen.y) * size.y / Screen.height;
                if (y - 12 < ChipTopLimit) { l.style.display = DisplayStyle.None; continue; } // off the top: never over the stat bar or toasts
                l.style.left = x - 50; l.style.top = y - 12; l.style.width = 100;
            }
        }

        // ---------- Landing / overlays ----------

        public void ShowLanding(bool hasSave, string summary, string note, Action onContinue, Action onNew)
        {
            HideLanding();
            _landing = S(new VisualElement { name = "landing" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.justifyContent = Justify.FlexEnd; s.alignItems = Align.Center; s.backgroundColor = new Color(0, 0, 0, .15f); });
            var card = S(new VisualElement(), s => { s.backgroundColor = new Color(Navy.r, Navy.g, Navy.b, .97f); Radius(s, 20); Pad(s, 18, 20); s.marginBottom = 18; s.marginLeft = 10; s.marginRight = 10; s.maxWidth = 520; Border(s, 1, Teal); });
            var hero = Resources.Load<Texture2D>("intro-bootman");
            if (hero != null) card.Add(S(new Image { image = hero, scaleMode = ScaleMode.ScaleAndCrop }, s => { s.height = 170; Radius(s, 14); s.marginBottom = 12; }));
            var tag = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; });
            var logo = Resources.Load<Texture2D>("company-logo");
            if (logo != null) tag.Add(S(new Image { image = logo, scaleMode = ScaleMode.ScaleToFit }, s => { s.width = 26; s.height = 26; s.marginRight = 8; }));
            tag.Add(L("YOUR PARKING EMPIRE STARTS HERE", 11, Muted, true));
            card.Add(tag);
            // Title block with the canonical Bootman cutout standing beside it.
            var titleRow = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.FlexEnd; });
            var titleCol = S(new VisualElement(), s => { s.flexGrow = 1; s.flexShrink = 1; });
            titleCol.Add(S(L("THE", 18, Cream, true), s => s.marginTop = 10));
            titleCol.Add(L("BOOTMAN.", 52, Gold, true));
            titleCol.Add(S(L("Welcome to the only business where repeat customers pretend we’ve never met.", 19, Color.white, true), s => s.marginTop = 4));
            titleRow.Add(titleCol);
            var cutout = Resources.Load<Texture2D>("Art/bootman-cutout");
            if (cutout != null) titleRow.Add(S(new Image { image = cutout, scaleMode = ScaleMode.ScaleToFit, name = "landing-bootman" }, s => { s.width = 96; s.height = 168; s.flexShrink = 0; s.marginLeft = 6; }));
            card.Add(titleRow);
            card.Add(S(L("Spot the violation. Fit the boots. Handle the drama. Build your parking empire, one car at a time.", 14, Muted), s => s.marginTop = 8));
            var status = S(new VisualElement(), s => { s.backgroundColor = new Color(1, 1, 1, .06f); Radius(s, 12); Pad(s, 10, 12); s.marginTop = 12; Border(s, 1, new Color(1, 1, 1, .1f)); });
            status.Add(L(hasSave ? "Your shift is waiting." : "Your first contract: the " + Bootman.Domain.Businesses.FrontLotCafe + " front lot.", 15, Cream, true));
            status.Add(L(summary, 12, Muted));
            card.Add(status);
            if (!string.IsNullOrEmpty(note)) card.Add(S(L(note, 12, Gold), s => s.marginTop = 6));
            if (hasSave) card.Add(MakeButton(new SheetButton { Label = "CONTINUE GAME  ▶", Style = ButtonStyle.Gold, OnClick = onContinue }));
            card.Add(MakeButton(new SheetButton { Label = hasSave ? "NEW GAME" : "START PATROL  ▶", Style = hasSave ? ButtonStyle.Secondary : ButtonStyle.Gold, OnClick = onNew }));
            card.Add(S(L("Unity prototype · placeholder 3D art · local save on this device only", 10, Muted), s => { s.marginTop = 8; s.unityTextAlign = TextAnchor.MiddleCenter; }));
            _landing.Add(card);
            _root.Add(_landing);
        }

        public void HideLanding() { _landing?.RemoveFromHierarchy(); _landing = null; }
        public bool LandingVisible => _landing != null;

        public void ShowOverlay(string title, string body, SheetButton primary, SheetButton secondary = null)
            => ShowChoices(title, body, secondary == null ? new[] { primary } : new[] { primary, secondary });

        /// <summary>A modal card with any number of buttons (lot picker).</summary>
        public void ShowChoices(string title, string body, params SheetButton[] buttons)
        {
            HideOverlay();
            _overlay = S(new VisualElement(), s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.justifyContent = Justify.Center; s.alignItems = Align.Center; s.backgroundColor = new Color(0, 0, 0, .45f); });
            var card = S(new VisualElement(), s => { s.backgroundColor = Navy; Radius(s, 18); Pad(s, 16, 18); s.maxWidth = 460; s.marginLeft = 16; s.marginRight = 16; Border(s, 1, Teal); });
            card.Add(L(title, 22, Gold, true)); card.Add(S(L(body, 14, Cream), s => s.marginTop = 6));
            foreach (var b in buttons) if (b != null) card.Add(MakeButton(b));
            _overlay.Add(card); _root.Add(_overlay);
        }
        public void HideOverlay() { _overlay?.RemoveFromHierarchy(); _overlay = null; }
        public bool OverlayVisible => _overlay != null;
        /// <summary>The TRAVEL button is shown once a second lot is unlocked.</summary>
        public void SetTravelAvailable(bool on) { if (_travelButton != null) _travelButton.style.visibility = on ? Visibility.Visible : Visibility.Hidden; }

        public void SetGameplayVisible(bool on)
        {
            foreach (var e in new VisualElement[] { _chips, _footer, _pongButton, _derbyButton, _viewButton, _travelButton }) e.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) HideSheet();
        }
    }
}
