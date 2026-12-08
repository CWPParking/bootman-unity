using System;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using static Bootman.Game.Hud;

namespace Bootman.Game
{
    /// <summary>
    /// Home Run Derby HUD after Chris's first-person layout: navy title plate with a LONGEST chip under it, the call
    /// ("PERFECT!" / exit velocity) top centre, a TIME / HR / OUTS panel top right, the POWER slider (CONTROL to MAX)
    /// bottom left and one round SWING button bottom right. Tapping the field or pressing Space also swings.
    /// Keys: Left / Right nudge the power 5%, C = full control, P = max power.
    /// </summary>
    public class DerbyHud : MonoBehaviour
    {
        static readonly Color Plate = new Color(.04f, .11f, .2f, .93f), Brass = Mats.Hex("#f2c230"), ControlTeal = Mats.Hex("#18b3a0"), PowerGold = Mats.Hex("#f6c21c"), Ink = Mats.Hex("#0b2236");

        UIDocument _doc;
        VisualElement _root, _field, _banner, _overlay, _bottom;
        Label _time, _homers, _outs, _longest, _streak, _pitch, _message, _bannerText, _bannerSub, _bannerPlate, _bannerRibbon, _tap; VisualElement _bannerStars;
        Button _swing, _mute; VisualElement _track, _trackDim, _knob; Label _powerPct, _powerTitle; VisualElement _powerPanel; float _lockNudge, _swingPulse;
        static Texture2D _gradient; bool _dragging; float _powerShown = -1;

        public event Action Swing, ToggleMute, Exit;
        /// <summary>The player moved the power slider: 0 (control) to 1 (max).</summary>
        public event Action<float> PowerChanged;
        public float PowerShown => _powerShown;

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
        { s.backgroundColor = Plate; Radius(s, 10); Pad(s, pv, ph); Border(s, 1.5f, Brass); });

        static Label Stat(VisualElement parent, string caption, string name, bool divider)
        {
            var box = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingLeft = 9; s.paddingRight = 9; if (divider) { s.borderLeftWidth = 1; s.borderLeftColor = new Color(1, 1, 1, .35f); } });
            box.Add(S(L(caption, 10, Color.white, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic));
            var v = S(L("-", 21, Brass, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic); v.name = name; box.Add(v); parent.Add(box);
            return v;
        }

        /// <summary>Teal (control) to yellow (max) strip for the power track.</summary>
        static Texture2D Gradient
        {
            get
            {
                if (_gradient != null) return _gradient;
                _gradient = new Texture2D(64, 1, TextureFormat.RGBA32, false) { name = "DerbyPowerGradient", wrapMode = TextureWrapMode.Clamp };
                for (int x = 0; x < 64; x++) { float t = x / 63f; _gradient.SetPixel(x, 0, t < .5f ? Color.Lerp(ControlTeal, Mats.Hex("#8fd14a"), t * 2) : Color.Lerp(Mats.Hex("#8fd14a"), PowerGold, t * 2 - 1)); }
                _gradient.Apply(); return _gradient;
            }
        }

        void PowerFromPointer(Vector2 local)
        {
            float w = _track.resolvedStyle.width; if (float.IsNaN(w) || w <= 1) return;
            PowerChanged?.Invoke(Mathf.Clamp01(local.x / w));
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
                    case KeyCode.LeftArrow: PowerChanged?.Invoke(Mathf.Clamp01(Mathf.Round(_powerShown * 20 - 1) / 20f)); break;
                    case KeyCode.RightArrow: PowerChanged?.Invoke(Mathf.Clamp01(Mathf.Round(_powerShown * 20 + 1) / 20f)); break;
                    case KeyCode.C: PowerChanged?.Invoke(0); break;
                    case KeyCode.P: PowerChanged?.Invoke(1); break;
                }
            });
            _root.Add(_field);

            // Top left: title plate, with the LONGEST and STREAK chips under it
            var topLeft = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.top = 8; s.alignItems = Align.FlexStart; });
            var title = PlateBox(6, 10); title.style.flexDirection = FlexDirection.Row; title.style.alignItems = Align.Center;
            var shoe = S(L("U", 26, Brass, true), s => { s.paddingRight = 8; s.marginRight = 8; s.borderRightWidth = 1; s.borderRightColor = new Color(1, 1, 1, .35f); });
            var names = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { });
            names.Add(S(L("THE BOOTMAN", 15, Cream, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic));
            names.Add(S(L("HOME RUN DERBY", 12, Brass, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic));
            title.Add(shoe); title.Add(names); topLeft.Add(title);
            var chips = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.marginTop = 5; });
            Label Chip(string caption, string name)
            {
                var c = PlateBox(3, 9); c.style.flexDirection = FlexDirection.Row; c.style.alignItems = Align.Center; c.style.marginRight = 5;
                c.Add(S(L(caption, 10, Color.white, true), s => { s.marginRight = 6; s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; }));
                var v = S(L("-", 15, Brass, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic); v.name = name; c.Add(v); chips.Add(c); return v;
            }
            _longest = Chip("LONGEST", "derby-longest"); _streak = Chip("STREAK", "derby-streak");
            _streak.parent.name = "derby-streak-chip";
            topLeft.Add(chips); _root.Add(topLeft);
            var small = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.marginTop = 5; });
            _mute = MakeButton(new SheetButton { Label = "SOUND ON", Style = ButtonStyle.Secondary, OnClick = () => ToggleMute?.Invoke() }); _mute.style.marginRight = 5; _mute.style.marginTop = 0; _mute.style.fontSize = 10; _mute.style.minHeight = 26;
            var exit = MakeButton(new SheetButton { Label = "EXIT", Style = ButtonStyle.Secondary, OnClick = () => Exit?.Invoke() }); exit.style.marginTop = 0; exit.style.fontSize = 10; exit.style.minHeight = 26; exit.name = "derby-exit";
            small.Add(_mute); small.Add(exit); topLeft.Add(small); // on the left, clear of the outfield wall and scoreboard


            // Top right: TIME / HOME RUNS / OUTS, then the pitch readout and the small sound / exit buttons
            var stats = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.right = 8; s.top = 8; s.alignItems = Align.FlexEnd; });
            var row1 = PlateBox(5, 3); row1.style.flexDirection = FlexDirection.Row;
            _time = Stat(row1, "TIME", "derby-time", false); _homers = Stat(row1, "HR", "derby-homers", true); _outs = Stat(row1, "OUTS", "derby-outs", true);
            stats.Add(row1);
            _pitch = S(L("", 12, Cream, true), s => { s.backgroundColor = Plate; Radius(s, 9); Pad(s, 3, 9); Border(s, 1, Brass); s.marginTop = 5; });
            _pitch.pickingMode = PickingMode.Ignore; _pitch.name = "derby-pitch"; stats.Add(_pitch);
            _root.Add(stats);

            // Top centre: the call
            _banner = S(new VisualElement { pickingMode = PickingMode.Ignore, name = "derby-banner" }, s => { s.position = Position.Absolute; s.top = new Length(11, LengthUnit.Percent); s.left = new Length(50, LengthUnit.Percent); s.translate = new Translate(new Length(-50, LengthUnit.Percent), 0); s.alignItems = Align.Center; s.backgroundColor = new Color(.03f, .08f, .15f, .86f); Radius(s, 10); Pad(s, 4, 16); Border(s, 1.5f, Brass); });
            _bannerStars = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.FlexEnd; s.marginBottom = 4; });
            foreach (var size in new[] { 9f, 13f, 9f }) _bannerStars.Add(S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.width = size; s.height = size; s.backgroundColor = Brass; s.rotate = new Rotate(45); s.marginLeft = 7; s.marginRight = 7; }));
            _banner.Add(_bannerStars);
            _bannerText = L("", 30, Brass, true); _bannerText.style.unityTextAlign = TextAnchor.MiddleCenter; _bannerText.style.unityFontStyleAndWeight = FontStyle.BoldAndItalic; _banner.Add(_bannerText);
            _bannerPlate = S(L("", 22, Brass, true), s => { s.backgroundColor = Plate; Radius(s, 9); Pad(s, 1, 16); Border(s, 1.5f, Brass); s.unityTextAlign = TextAnchor.MiddleCenter; s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; s.marginTop = 2; s.marginBottom = 3; });
            _bannerPlate.name = "derby-banner-distance"; _banner.Add(_bannerPlate);
            _bannerRibbon = S(L("", 12, Ink, true), s => { s.backgroundColor = PowerGold; Radius(s, 4); Pad(s, 2, 12); s.unityTextAlign = TextAnchor.MiddleCenter; s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; s.marginBottom = 3; });
            _bannerRibbon.name = "derby-banner-ribbon"; _banner.Add(_bannerRibbon);
            _bannerSub = S(L("", 12, Color.white, true), s => { s.unityTextAlign = TextAnchor.MiddleCenter; s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; s.borderTopWidth = 1.5f; s.borderTopColor = Brass; s.paddingTop = 2; }); _banner.Add(_bannerSub);
            _banner.style.display = DisplayStyle.None; _root.Add(_banner);

            // Bottom: POWER slider in the left corner, the round SWING button in the right, the message between them
            _bottom = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 10; s.right = 10; s.bottom = 10; s.flexDirection = FlexDirection.Row; s.alignItems = Align.FlexEnd; s.justifyContent = Justify.SpaceBetween; });
            var power = PlateBox(8, 12); power.name = "derby-power"; power.pickingMode = PickingMode.Position; power.style.width = new Length(46, LengthUnit.Percent); power.style.maxWidth = 270; Radius(power.style, 14);
            var head = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; s.marginBottom = 6; });
            _powerPanel = power;
            head.Add(_powerTitle = S(L("POWER", 15, Color.white, true), s => { s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; s.paddingRight = 10; s.marginRight = 10; s.borderRightWidth = 1; s.borderRightColor = new Color(1, 1, 1, .4f); }));
            _powerTitle.name = "derby-power-title";
            _powerPct = S(L("100%", 19, Brass, true), s => { s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; s.flexGrow = 1; s.unityTextAlign = TextAnchor.MiddleCenter; }); _powerPct.name = "derby-power-pct"; head.Add(_powerPct);
            power.Add(head);
            // The track: gradient underneath, a dark cover over the part beyond the knob. A tall hit area makes it easy to grab.
            var hit = S(new VisualElement { name = "derby-power-track" }, s => { s.height = 30; s.justifyContent = Justify.Center; s.marginLeft = 12; s.marginRight = 12; });
            _track = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.height = 14; Radius(s, 7); s.overflow = Overflow.Hidden; s.backgroundImage = new StyleBackground(Gradient); Border(s, 1.5f, new Color(1, 1, 1, .8f)); });
            _trackDim = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.top = 0; s.bottom = 0; s.right = 0; s.backgroundColor = new Color(.04f, .1f, .17f, 1f); });
            _track.Add(_trackDim); hit.Add(_track);
            _knob = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.width = 26; s.height = 26; s.top = 2; s.marginLeft = -13; Radius(s, 13); s.backgroundColor = PowerGold; Border(s, 2, Mats.Hex("#b8860b")); });
            hit.Add(_knob);
            hit.RegisterCallback<PointerDownEvent>(e => { if (e.button != 0) return; _dragging = true; hit.CapturePointer(e.pointerId); PowerFromPointer(e.localPosition); e.StopPropagation(); });
            hit.RegisterCallback<PointerMoveEvent>(e => { if (_dragging) PowerFromPointer(e.localPosition); });
            hit.RegisterCallback<PointerUpEvent>(e => { if (!_dragging) return; _dragging = false; hit.ReleasePointer(e.pointerId); _field.Focus(); });
            hit.RegisterCallback<PointerCaptureOutEvent>(e => _dragging = false);
            power.RegisterCallback<PointerDownEvent>(e => e.StopPropagation()); // a tap on the panel is never a swing
            power.Add(hit);
            var ends = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.marginTop = 2; });
            ends.Add(S(L("CONTROL", 10, Color.white, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic)); ends.Add(S(L("MAX", 10, Color.white, true), s => s.unityFontStyleAndWeight = FontStyle.BoldAndItalic));
            power.Add(ends);

            var centre = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexGrow = 1; s.flexShrink = 1; s.alignItems = Align.Center; s.marginLeft = 6; s.marginRight = 6; });
            _message = S(L("", 11, Cream, true), s => { s.backgroundColor = new Color(.03f, .08f, .15f, .7f); Radius(s, 8); Pad(s, 3, 8); s.unityTextAlign = TextAnchor.MiddleCenter; });
            _message.pickingMode = PickingMode.Ignore; _message.name = "derby-message"; centre.Add(_message);

            var right = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; });
            var tap = _tap = S(L("TAP TO SWING", 11, Color.white, true), s => { s.backgroundColor = Plate; Radius(s, 9); Pad(s, 3, 10); Border(s, 1.5f, Brass); s.marginBottom = 6; s.unityFontStyleAndWeight = FontStyle.BoldAndItalic; });
            tap.pickingMode = PickingMode.Ignore; right.Add(tap);
            _swing = new Button(() => Swing?.Invoke()) { name = "derby-swing" };
            S(_swing, s => { s.width = 112; s.height = 112; Radius(s, 56); s.backgroundColor = PowerGold; Border(s, 4, Ink); s.alignItems = Align.Center; s.justifyContent = Justify.Center; s.marginLeft = 0; s.marginRight = 0; s.marginTop = 0; s.marginBottom = 0; Pad(s, 0, 0); });
            // bat icon: a white barrel and a thin handle, tilted
            var bat = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; s.rotate = new Rotate(-28); s.marginBottom = 4; });
            bat.Add(S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.width = 18; s.height = 4; s.backgroundColor = Color.white; Radius(s, 2); }));
            bat.Add(S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.width = 30; s.height = 9; s.backgroundColor = Color.white; Radius(s, 4.5f); }));
            _swing.Add(bat);
            var sl = L("SWING", 22, Ink, true); sl.pickingMode = PickingMode.Ignore; sl.style.unityFontStyleAndWeight = FontStyle.BoldAndItalic; sl.style.unityTextAlign = TextAnchor.MiddleCenter; _swing.Add(sl);
            right.Add(_swing);
            _bottom.Add(power); _bottom.Add(centre); _bottom.Add(right); _root.Add(_bottom);
        }

        public void FocusInput() => _field?.Focus();

        public void SetStats(DerbyGame g)
        {
            int sec = Mathf.CeilToInt((float)g.Remaining);
            _time.text = $"{sec / 60:00}:{sec % 60:00}"; _time.style.color = g.Remaining <= 10 ? Mats.Hex("#ff8a7f") : Brass;
            _homers.text = g.HomeRuns.ToString(); _outs.text = $"{g.OutCount}/{DerbyGame.Outs}";
            _longest.text = g.LongestText.ToUpperInvariant(); _streak.text = g.Streak.ToString();
            _pitch.text = g.Phase == DerbyPhase.Playing ? $"{g.Pitch.Kind} · {g.Pitch.Mph} mph" : "";
            _pitch.style.display = g.Phase == DerbyPhase.Playing ? DisplayStyle.Flex : DisplayStyle.None;
            if (_message.text != g.Message) _message.text = g.Message ?? "";
            _message.style.display = string.IsNullOrEmpty(g.Message) ? DisplayStyle.None : DisplayStyle.Flex;
            bool can = g.CanSwing; _swing.SetEnabled(can); _swing.style.opacity = can ? 1 : .6f;
            string tap = can ? "TAP TO SWING" : "NEXT PITCH..."; if (_tap.text != tap) _tap.text = tap;
            SetPower((float)g.PowerLevel);
            // The slider locks from the windup until the pitch resolves.
            bool locked = g.PowerLocked; string title = locked ? "POWER · LOCKED" : "POWER";
            if (_powerTitle.text != title) _powerTitle.text = title;
            _powerPanel.style.opacity = locked ? (Time.unscaledTime < _lockNudge ? 1f : .72f) : 1f;
            _knob.style.backgroundColor = locked ? Mats.Hex("#9a8a55") : PowerGold;
            float pulse = Mathf.Clamp01((_swingPulse - Time.unscaledTime) / .14f); _swingScale = 1 - .1f * pulse;
            _swing.style.scale = new Scale(new Vector3(_swingScale, _swingScale, 1));
        }
        float _swingScale = 1;

        public bool PowerLockedShown => _powerTitle.text.EndsWith("LOCKED");
        /// <summary>The player tried to move the slider while it is locked: flash the panel.</summary>
        public void NudgeLock() => _lockNudge = Time.unscaledTime + .25f;
        /// <summary>Press feedback on the SWING button.</summary>
        public void PulseSwing() => _swingPulse = Time.unscaledTime + .14f;

        void SetPower(float p)
        {
            if (Mathf.Approximately(p, _powerShown)) return;
            _powerShown = p;
            _powerPct.text = Mathf.RoundToInt(p * 100) + "%";
            _trackDim.style.width = new Length((1 - p) * 100, LengthUnit.Percent);
            _knob.style.left = new Length(p * 100, LengthUnit.Percent);
        }

        public void SetMute(bool muted) => _mute.text = muted ? "SOUND OFF" : "SOUND ON";

        float _bannerUntil;
        public string BannerText => _banner.style.display == DisplayStyle.Flex ? _bannerText.text : null;
        public string BannerDistance => _banner.style.display == DisplayStyle.Flex && _bannerPlate.style.display == DisplayStyle.Flex ? _bannerPlate.text : null;
        public string BannerRibbon => _banner.style.display == DisplayStyle.Flex && _bannerRibbon.style.display == DisplayStyle.Flex ? _bannerRibbon.text : null;

        /// <summary>The call at the top of the screen. plate (a distance) and ribbon ("NEW PERSONAL BEST!") and the
        /// stars belong to the home-run celebration.</summary>
        public void ShowBanner(string text, bool good, float seconds, string sub = null, string plate = null, string ribbon = null, bool stars = false)
        {
            _bannerText.text = text; _bannerText.style.color = good ? Brass : Mats.Hex("#ffb3a6"); _bannerText.style.fontSize = stars ? 36 : 30;
            _bannerSub.text = sub ?? ""; _bannerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            _bannerPlate.text = plate ?? ""; _bannerPlate.style.display = string.IsNullOrEmpty(plate) ? DisplayStyle.None : DisplayStyle.Flex;
            _bannerRibbon.text = ribbon ?? ""; _bannerRibbon.style.display = string.IsNullOrEmpty(ribbon) ? DisplayStyle.None : DisplayStyle.Flex;
            _bannerStars.style.display = stars ? DisplayStyle.Flex : DisplayStyle.None;
            _banner.style.display = DisplayStyle.Flex; _bannerUntil = Time.unscaledTime + seconds;
        }

        void Update() { if (_banner.style.display == DisplayStyle.Flex && Time.unscaledTime > _bannerUntil) _banner.style.display = DisplayStyle.None; }

        public void SetPlayVisible(bool on) { _bottom.style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        public void ShowCard(string title, string tag, string body, string footnote, SheetButton primary, SheetButton secondary)
        {
            HideOverlay(); _banner.style.display = DisplayStyle.None; // no stale call behind the card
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
