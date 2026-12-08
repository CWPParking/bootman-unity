using System;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using static Bootman.Game.Hud;

namespace Bootman.Game
{
    /// <summary>
    /// Home Run Derby HUD in the same plate style as beer pong: title plate, TIME / HOMERS / OUTS, LONGEST HR / STREAK,
    /// the pitch readout, Contact / Power swing styles and one big SWING button. Tapping the field or pressing Space
    /// also swings; C and P (or the arrow keys) pick the style.
    /// </summary>
    public class DerbyHud : MonoBehaviour
    {
        static readonly Color Plate = new Color(.06f, .09f, .1f, .9f), Brass = Mats.Hex("#d8b25a");

        UIDocument _doc;
        VisualElement _root, _field, _banner, _overlay, _bottom;
        Label _time, _homers, _outs, _longest, _streak, _pitch, _message, _bannerText, _bannerSub;
        Button _swing, _contact, _power, _mute;

        public event Action Swing, ToggleMute, Exit;
        public event Action<DerbyMode> ModeChosen;

        public bool OverlayVisible => _overlay != null;

        public static DerbyHud Create(Transform parent)
        {
            var go = new GameObject("DerbyHUD"); go.transform.SetParent(parent, false);
            var hud = go.AddComponent<DerbyHud>();
            hud._doc = go.AddComponent<UIDocument>();
            var ps = Resources.Load<PanelSettings>("BootmanPanelSettings");
            if (ps == null)
            {
                ps = ScriptableObject.CreateInstance<PanelSettings>();
                ps.scaleMode = PanelScaleMode.ScaleWithScreenSize; ps.referenceResolution = new Vector2Int(540, 960);
                ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight; ps.match = .5f;
            }
            hud._doc.panelSettings = ps; hud._doc.sortingOrder = 10;
            hud.BuildTree();
            return hud;
        }

        static VisualElement PlateBox(float pv = 6, float ph = 12) => S(new VisualElement { pickingMode = PickingMode.Ignore }, s =>
        { s.backgroundColor = Plate; Radius(s, 12); Pad(s, pv, ph); Border(s, 1.5f, Brass); });

        static Label Stat(VisualElement parent, string caption, string name, bool divider)
        {
            var box = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingLeft = 8; s.paddingRight = 8; if (divider) { s.borderLeftWidth = 1; s.borderLeftColor = Brass; } });
            box.Add(L(caption, 10, Cream, true));
            var v = L("-", 20, Cream, true); v.name = name; box.Add(v); parent.Add(box);
            return v;
        }

        Button ModeButton(string title, string sub, DerbyMode mode)
        {
            var b = new Button(() => ModeChosen?.Invoke(mode)) { name = "derby-mode-" + title.ToLowerInvariant() };
            S(b, s => { Radius(s, 12); Pad(s, 6, 10); s.flexGrow = 1; s.flexBasis = 0; s.marginLeft = 0; s.marginRight = 0; s.marginTop = 0; s.minHeight = 44; s.alignItems = Align.Center; });
            var t = L(title, 15, Color.white, true); t.pickingMode = PickingMode.Ignore; var d = L(sub, 10, Cream); d.pickingMode = PickingMode.Ignore;
            t.style.unityTextAlign = TextAnchor.MiddleCenter; d.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.Add(t); b.Add(d);
            return b;
        }

        void BuildTree()
        {
            _root = _doc.rootVisualElement; _root.style.flexGrow = 1; _root.pickingMode = PickingMode.Ignore;
            if (Shapes.Font != null) _root.style.unityFontDefinition = FontDefinition.FromFont(Shapes.Font);

            // Whole-field tap surface: a tap anywhere on the park is a swing.
            _field = S(new VisualElement { name = "derby-field", focusable = true }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; });
            _field.RegisterCallback<PointerDownEvent>(e => { _field.Focus(); if (e.button == 0 && !OverlayVisible) Swing?.Invoke(); });
            _field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (OverlayVisible) return;
                switch (e.keyCode)
                {
                    case KeyCode.Space: case KeyCode.Return: case KeyCode.KeypadEnter: Swing?.Invoke(); break;
                    case KeyCode.C: case KeyCode.LeftArrow: ModeChosen?.Invoke(DerbyMode.Contact); break;
                    case KeyCode.P: case KeyCode.RightArrow: ModeChosen?.Invoke(DerbyMode.Power); break;
                }
            });
            _root.Add(_field);

            var title = PlateBox(); title.style.position = Position.Absolute; title.style.left = 8; title.style.top = 8; title.style.flexDirection = FlexDirection.Row; title.style.alignItems = Align.Center;
            var left = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingRight = 8; s.borderRightWidth = 1; s.borderRightColor = Brass; });
            left.Add(L("THE", 9, Cream, true)); left.Add(L("BOOTMAN", 14, Cream, true));
            var right = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.paddingLeft = 8; });
            right.Add(L("HOME RUN", 13, Cream, true)); right.Add(L("DERBY", 13, Brass, true));
            title.Add(left); title.Add(right); _root.Add(title);

            var stats = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.right = 8; s.top = 8; s.alignItems = Align.FlexEnd; });
            var row1 = PlateBox(5, 4); row1.style.flexDirection = FlexDirection.Row;
            _time = Stat(row1, "TIME", "derby-time", false); _homers = Stat(row1, "HOMERS", "derby-homers", true); _outs = Stat(row1, "OUTS", "derby-outs", true);
            var row2 = PlateBox(4, 4); row2.style.flexDirection = FlexDirection.Row; row2.style.marginTop = 4;
            _longest = Stat(row2, "LONGEST HR", "derby-longest", false); _streak = Stat(row2, "STREAK", "derby-streak", true);
            foreach (var l in new[] { _longest, _streak }) l.style.fontSize = 15;
            stats.Add(row1); stats.Add(row2); _root.Add(stats);

            _pitch = S(L("", 14, Cream, true), s => { s.position = Position.Absolute; s.top = 66; s.left = 8; s.backgroundColor = Plate; Radius(s, 10); Pad(s, 4, 10); Border(s, 1, Brass); });
            _pitch.pickingMode = PickingMode.Ignore; _pitch.name = "derby-pitch"; _root.Add(_pitch);

            _banner = PlateBox(8, 18); _banner.style.position = Position.Absolute; _banner.style.top = new Length(26, LengthUnit.Percent);
            _banner.style.left = new Length(50, LengthUnit.Percent); _banner.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            _bannerText = L("", 26, Brass, true); _bannerText.style.unityTextAlign = TextAnchor.MiddleCenter; _banner.Add(_bannerText);
            _bannerSub = L("", 13, Cream, true); _bannerSub.style.unityTextAlign = TextAnchor.MiddleCenter; _banner.Add(_bannerSub);
            _banner.style.display = DisplayStyle.None; _banner.name = "derby-banner"; _root.Add(_banner);

            _bottom = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.right = 8; s.bottom = 8; s.alignItems = Align.Center; });
            _message = S(L("", 13, Cream, true), s => { s.backgroundColor = Plate; Radius(s, 12); Pad(s, 5, 12); s.marginBottom = 6; s.unityTextAlign = TextAnchor.MiddleCenter; s.maxWidth = 480; });
            _message.pickingMode = PickingMode.Ignore; _message.name = "derby-message"; _bottom.Add(_message);
            var panel = S(new VisualElement(), s => { s.width = new Length(100, LengthUnit.Percent); s.maxWidth = 460; });
            var modes = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.marginBottom = 6; });
            _contact = ModeButton("CONTACT", "Wider timing · Less distance", DerbyMode.Contact); _contact.style.marginRight = 6;
            _power = ModeButton("POWER", "Tighter timing · Longer hits", DerbyMode.Power);
            modes.Add(_contact); modes.Add(_power); panel.Add(modes);
            _swing = MakeButton(new SheetButton { Label = "SWING", Style = ButtonStyle.Gold, OnClick = () => Swing?.Invoke() }); _swing.name = "derby-swing"; _swing.style.marginTop = 0; _swing.style.minHeight = 56; _swing.style.fontSize = 22;
            panel.Add(_swing);
            var small = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.marginTop = 6; });
            _mute = MakeButton(new SheetButton { Label = "SOUND ON", Style = ButtonStyle.Secondary, OnClick = () => ToggleMute?.Invoke() }); _mute.style.flexGrow = 1; _mute.style.marginRight = 6; _mute.style.marginTop = 0; _mute.style.fontSize = 12; _mute.style.minHeight = 34;
            var exit = MakeButton(new SheetButton { Label = "EXIT", Style = ButtonStyle.Secondary, OnClick = () => Exit?.Invoke() }); exit.style.flexGrow = 1; exit.style.marginTop = 0; exit.style.fontSize = 12; exit.style.minHeight = 34; exit.name = "derby-exit";
            small.Add(_mute); small.Add(exit); panel.Add(small);
            _bottom.Add(panel); _root.Add(_bottom);
        }

        public void FocusInput() => _field?.Focus();

        public void SetStats(DerbyGame g)
        {
            int sec = Mathf.CeilToInt((float)g.Remaining);
            _time.text = $"{sec / 60:00}:{sec % 60:00}"; _time.style.color = g.Remaining <= 10 ? Mats.Hex("#ff8a7f") : Cream;
            _homers.text = g.HomeRuns.ToString(); _outs.text = $"{g.OutCount}/{DerbyGame.Outs}";
            _longest.text = g.LongestText; _streak.text = g.Streak.ToString();
            _pitch.text = g.Phase == DerbyPhase.Playing ? $"●  {g.Pitch.Kind} · {g.Pitch.Mph} mph" : "";
            _pitch.style.display = g.Phase == DerbyPhase.Playing ? DisplayStyle.Flex : DisplayStyle.None;
            if (_message.text != g.Message) _message.text = g.Message ?? "";
            bool can = g.CanSwing; _swing.SetEnabled(can); _swing.text = can ? "SWING" : "NEXT PITCH…";
            Paint(_contact, g.Mode == DerbyMode.Contact); Paint(_power, g.Mode == DerbyMode.Power);
        }

        static void Paint(Button b, bool on)
        {
            b.style.backgroundColor = on ? Teal : new Color(.16f, .2f, .23f, .95f);
            Border(b.style, 2, on ? Mats.Hex("#f6c945") : new Color(1, 1, 1, .15f));
        }

        public void SetMute(bool muted) => _mute.text = muted ? "SOUND OFF" : "SOUND ON";

        float _bannerUntil;
        public string BannerText => _banner.style.display == DisplayStyle.Flex ? _bannerText.text : null;
        public void ShowBanner(string text, bool good, float seconds, string sub = null)
        {
            _bannerText.text = text; _bannerText.style.color = good ? Brass : Mats.Hex("#ff9d8f");
            _bannerSub.text = sub ?? ""; _bannerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            _banner.style.display = DisplayStyle.Flex; _bannerUntil = Time.unscaledTime + seconds;
        }

        void Update() { if (_banner.style.display == DisplayStyle.Flex && Time.unscaledTime > _bannerUntil) _banner.style.display = DisplayStyle.None; }

        public void SetPlayVisible(bool on) { _bottom.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        public void ShowCard(string title, string tag, string body, string footnote, SheetButton primary, SheetButton secondary)
        {
            HideOverlay();
            _overlay = S(new VisualElement { name = "derby-overlay" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.justifyContent = Justify.Center; s.alignItems = Align.Center; s.backgroundColor = new Color(0, 0, 0, .35f); });
            var card = S(new VisualElement(), s => { s.backgroundColor = new Color(.07f, .1f, .11f, .96f); Radius(s, 18); Pad(s, 16, 18); s.maxWidth = 440; s.marginLeft = 16; s.marginRight = 16; Border(s, 1.5f, Brass); });
            card.Add(L(tag, 11, Brass, true));
            card.Add(S(L(title, 26, Cream, true), s => s.marginTop = 2));
            card.Add(S(L(body, 14, Cream), s => s.marginTop = 8));
            if (!string.IsNullOrEmpty(footnote)) card.Add(S(L(footnote, 13, Brass, true), s => s.marginTop = 8));
            var p = MakeButton(primary); p.name = "derby-primary"; card.Add(p);
            if (secondary != null) { var b = MakeButton(secondary); b.name = "derby-secondary"; card.Add(b); }
            _overlay.Add(card); _root.Add(_overlay);
            p.Focus();
        }

        public void HideOverlay() { _overlay?.RemoveFromHierarchy(); _overlay = null; }
    }
}
