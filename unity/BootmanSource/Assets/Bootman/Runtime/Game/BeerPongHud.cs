using System;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using static Bootman.Game.Hud;

namespace Bootman.Game
{
    /// <summary>
    /// Beer-pong HUD, laid out after Chris's renderings: title plate top-left (THE BOOTMAN | RED DOOR BEER PONG),
    /// TIME / CUPS / SHOTS top-right, DISTANCE / POWER bottom-left, "PULL BACK • AIM • RELEASE", a distance tag on the
    /// landing ring and GREAT SHOT / PERFECT ARC banners. Sliders, THROW BALL and arrow/space keys are the
    /// precise alternatives to dragging.
    /// </summary>
    public class BeerPongHud : MonoBehaviour
    {
        static readonly Color Plate = new Color(.06f, .09f, .1f, .9f), Brass = Mats.Hex("#d8b25a");

        UIDocument _doc;
        VisualElement _root, _drag, _banner, _overlay, _controls, _bottom;
        Label _time, _cups, _shots, _message, _distance, _power, _distanceChip, _bannerText, _bannerSub, _hint;
        Slider _angle, _powerSlider; Button _throw, _mute;
        bool _dragging; int _pointer = -1; Vector2 _start;

        public event Action<Vector2> DragBegin;          // panel position
        public event Action<Vector2> DragMove;           // delta from the start, panel units, y down
        public event Action<bool> DragEnd;               // true = cancelled
        public event Action<float> AngleChanged, PowerChanged;
        public event Action Throw, ToggleMute, Exit;
        public event Action<KeyCode> Key;

        public bool OverlayVisible => _overlay != null;
        public bool IsDragging => _dragging;

        public static BeerPongHud Create(Transform parent)
        {
            var go = new GameObject("BeerPongHUD"); go.transform.SetParent(parent, false);
            var hud = go.AddComponent<BeerPongHud>();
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

        static (VisualElement box, Label value) Stat(string caption)
        {
            var box = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingLeft = 8; s.paddingRight = 8; });
            box.Add(L(caption, 10, Cream, true));
            var v = L("-", 20, Cream, true); box.Add(v);
            return (box, v);
        }

        void BuildTree()
        {
            _root = _doc.rootVisualElement; _root.style.flexGrow = 1; _root.pickingMode = PickingMode.Ignore;
            if (Shapes.Font != null) _root.style.unityFontDefinition = FontDefinition.FromFont(Shapes.Font);

            // Full-screen drag surface (behind everything else)
            _drag = S(new VisualElement { name = "pong-drag", focusable = true }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; });
            _drag.RegisterCallback<PointerDownEvent>(OnDown);
            _drag.RegisterCallback<PointerMoveEvent>(OnMove);
            _drag.RegisterCallback<PointerUpEvent>(e => End(e.pointerId, false));
            _drag.RegisterCallback<PointerCancelEvent>(e => End(e.pointerId, true));
            _drag.RegisterCallback<PointerCaptureOutEvent>(e => End(_pointer, true));
            _drag.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode != KeyCode.None) Key?.Invoke(e.keyCode); });
            _root.Add(_drag);

            // Title plate
            var title = PlateBox(); title.style.position = Position.Absolute; title.style.left = 8; title.style.top = 8; title.style.flexDirection = FlexDirection.Row; title.style.alignItems = Align.Center;
            var left = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingRight = 8; s.borderRightWidth = 1; s.borderRightColor = Brass; });
            left.Add(L("THE", 9, Cream, true)); left.Add(L("BOOTMAN", 14, Cream, true));
            var right = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.paddingLeft = 8; });
            right.Add(L("RED DOOR", 13, Cream, true)); right.Add(L("BEER PONG", 13, Brass, true));
            title.Add(left); title.Add(right); _root.Add(title);

            // Stats plate
            var stats = PlateBox(5, 4); stats.style.position = Position.Absolute; stats.style.right = 8; stats.style.top = 8; stats.style.flexDirection = FlexDirection.Row;
            var t = Stat("TIME"); var c = Stat("CUPS"); var sh = Stat("SHOTS");
            c.box.style.borderLeftWidth = 1; c.box.style.borderLeftColor = Brass; c.box.style.borderRightWidth = 1; c.box.style.borderRightColor = Brass;
            stats.Add(t.box); stats.Add(c.box); stats.Add(sh.box); _time = t.value; _cups = c.value; _shots = sh.value; _time.name = "pong-time"; _cups.name = "pong-cups"; _shots.name = "pong-shots";
            _root.Add(stats);

            _message = S(L("", 12, Cream, true), s => { s.position = Position.Absolute; s.top = 66; s.left = 8; s.maxWidth = new Length(44, LengthUnit.Percent); s.backgroundColor = Plate; Radius(s, 10); Pad(s, 4, 10); }); // under the title, clear of the neon sign
            _message.pickingMode = PickingMode.Ignore; _message.name = "pong-message"; _root.Add(_message);

            _banner = PlateBox(8, 18); _banner.style.position = Position.Absolute; _banner.style.top = new Length(30, LengthUnit.Percent); _banner.style.alignSelf = Align.Center;
            _banner.style.left = new Length(50, LengthUnit.Percent); _banner.style.translate = new Translate(new Length(-50, LengthUnit.Percent), 0);
            _bannerText = L("", 24, Brass, true); _bannerText.style.unityTextAlign = TextAnchor.MiddleCenter; _banner.Add(_bannerText);
            _bannerSub = L("", 13, Cream, true); _bannerSub.style.unityTextAlign = TextAnchor.MiddleCenter; _bannerSub.style.marginTop = 2; _banner.Add(_bannerSub); _banner.style.display = DisplayStyle.None; _banner.name = "pong-banner";
            _root.Add(_banner);

            _distanceChip = S(L("", 13, NavyDeep, true), s => { s.position = Position.Absolute; s.backgroundColor = Cream; Radius(s, 8); Pad(s, 3, 8); Border(s, 1, Brass); });
            _distanceChip.pickingMode = PickingMode.Ignore; _distanceChip.name = "pong-distance-chip"; _root.Add(_distanceChip);

            // Bottom: hint, aim sliders, distance/power plate, throw / sound / exit
            _bottom = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.right = 8; s.bottom = 8; });
            _hint = S(L("PULL BACK  •  AIM  •  RELEASE", 13, Cream, true), s => { s.alignSelf = Align.Center; s.backgroundColor = Plate; Radius(s, 14); Pad(s, 5, 14); Border(s, 1.5f, Brass); s.marginBottom = 6; });
            _hint.pickingMode = PickingMode.Ignore; _bottom.Add(_hint);

            // The fine-aim sliders sit on the bottom edge between the distance plate and the buttons, clear of the table.
            _controls = PlateBox(3, 8); _controls.pickingMode = PickingMode.Position; _controls.style.flexGrow = 1; _controls.style.flexShrink = 1; _controls.style.flexBasis = 0; _controls.style.maxWidth = 340; _controls.style.marginLeft = 8; _controls.style.marginRight = 8;
            _angle = new Slider("Direction", -(float)PongGame.MaxAngle, (float)PongGame.MaxAngle) { name = "pong-angle" };
            _powerSlider = new Slider("Power", 0, 100) { name = "pong-power" };
            foreach (var sl in new[] { _angle, _powerSlider }) { sl.style.marginTop = 2; sl.style.marginBottom = 2; sl.labelElement.style.color = Cream; sl.labelElement.style.minWidth = 64; sl.labelElement.style.fontSize = 11; _controls.Add(sl); }
            _angle.RegisterValueChangedCallback(e => AngleChanged?.Invoke(e.newValue));
            _powerSlider.RegisterValueChangedCallback(e => PowerChanged?.Invoke(e.newValue / 100f));

            var row = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.FlexEnd; s.justifyContent = Justify.SpaceBetween; });
            var dp = PlateBox(6, 12); dp.style.minWidth = 150;
            var dRow = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; });
            dRow.Add(L("DISTANCE ", 12, Cream, true)); _distance = L("-", 17, Brass, true); _distance.name = "pong-distance"; dRow.Add(_distance); dp.Add(dRow);
            var pRow = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; });
            pRow.Add(L("POWER ", 12, Cream, true)); _power = L("-", 17, Brass, true); _power.name = "pong-power-value"; pRow.Add(_power); dp.Add(pRow);
            row.Add(dp);
            row.Add(_controls);
            var buttons = S(new VisualElement(), s => { s.alignItems = Align.Stretch; s.minWidth = 150; });
            _throw = MakeButton(new SheetButton { Label = "THROW BALL", Style = ButtonStyle.Gold, OnClick = () => Throw?.Invoke() }); _throw.name = "pong-throw"; _throw.style.marginTop = 0;
            buttons.Add(_throw);
            var small = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; });
            _mute = MakeButton(new SheetButton { Label = "SOUND ON", Style = ButtonStyle.Secondary, OnClick = () => ToggleMute?.Invoke() }); _mute.style.flexGrow = 1; _mute.style.marginRight = 4; _mute.style.fontSize = 12; _mute.style.minHeight = 34;
            var exit = MakeButton(new SheetButton { Label = "EXIT", Style = ButtonStyle.Secondary, OnClick = () => Exit?.Invoke() }); exit.style.flexGrow = 1; exit.style.fontSize = 12; exit.style.minHeight = 34; exit.name = "pong-exit";
            small.Add(_mute); small.Add(exit); buttons.Add(small);
            row.Add(buttons);
            _bottom.Add(row);
            _root.Add(_bottom);
        }

        // ---------------------------------------------------------------- pointer drag

        void OnDown(PointerDownEvent e)
        {
            _drag.Focus();
            if (_dragging || e.button != 0 || OverlayVisible) return;
            _dragging = true; _pointer = e.pointerId; _start = e.localPosition;
            _drag.CapturePointer(e.pointerId);
            DragBegin?.Invoke(_start);
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!_dragging || e.pointerId != _pointer) return;
            DragMove?.Invoke((Vector2)e.localPosition - _start);
        }

        void End(int pointerId, bool cancel)
        {
            if (!_dragging || pointerId != _pointer) return;
            _dragging = false; if (_drag.HasPointerCapture(_pointer)) _drag.ReleasePointer(_pointer); _pointer = -1;
            DragEnd?.Invoke(cancel);
        }

        /// <summary>Drops an in-progress drag (app lost focus, overlay opened). The game restores the previous aim.</summary>
        public void CancelDrag() { if (_dragging) End(_pointer, true); }

        public void FocusInput() => _drag?.Focus();

        // ---------------------------------------------------------------- updates

        public void SetStats(double remaining, int cleared, int shots)
        {
            int sec = Mathf.CeilToInt((float)remaining);
            _time.text = $"{sec / 60:00}:{sec % 60:00}";
            _cups.text = $"{cleared}/{PongGame.CupCount}";
            _shots.text = $"{shots}/{PongGame.Shots}";
            _time.style.color = remaining <= 10 ? Mats.Hex("#ff8a7f") : Cream;
        }

        public void SetAim(double angle, double power, string distance, bool interactive, bool dragging, bool flying = true)
        {
            _distance.text = distance; _power.text = $"{Mathf.RoundToInt((float)power * 100)}%";
            if (_angle.focusController?.focusedElement != _angle) _angle.SetValueWithoutNotify((float)angle);
            if (_powerSlider.focusController?.focusedElement != _powerSlider) _powerSlider.SetValueWithoutNotify((float)power * 100);
            _angle.label = $"Direction {Mathf.Abs((float)angle):0}° {(angle < -.5 ? "left" : angle > .5 ? "right" : "center")}";
            _angle.SetEnabled(interactive); _powerSlider.SetEnabled(interactive); _throw.SetEnabled(interactive);
            _throw.text = interactive ? "THROW BALL" : flying ? "BALL IN FLIGHT…" : "NEXT BALL…";
            // While the player pulls the ball back the sliders step aside so the hand and ball stay in view.
            _controls.style.visibility = dragging ? Visibility.Hidden : Visibility.Visible;
            _hint.text = dragging ? "RELEASE TO THROW  •  MORE PULL = MORE DISTANCE" : "PULL BACK  •  AIM  •  RELEASE";
        }

        public void SetMessage(string text) { if (_message.text != text) _message.text = text ?? ""; }

        public void SetMute(bool muted) => _mute.text = muted ? "SOUND OFF" : "SOUND ON";

        float _bannerUntil;
        public string BannerText => _banner.style.display == DisplayStyle.Flex ? _bannerText.text : null;
        public void ShowBanner(string text, bool good, float seconds = 1.3f, string sub = null)
        {
            _bannerSub.text = sub ?? ""; _bannerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            _bannerText.text = text; _bannerText.style.color = good ? Brass : Mats.Hex("#ff9d8f");
            _banner.style.display = DisplayStyle.Flex; _bannerUntil = Time.unscaledTime + seconds;
        }

        void Update() { if (_banner.style.display == DisplayStyle.Flex && Time.unscaledTime > _bannerUntil) _banner.style.display = DisplayStyle.None; }

        /// <summary>Positions the "7.2 ft" tag next to the landing ring (screen coordinates, origin bottom-left).</summary>
        public void SetDistanceChip(Vector3? screen, string text)
        {
            var size = _root.layout.size;
            if (screen == null || screen.Value.z <= 0 || size.x <= 0 || float.IsNaN(size.x)) { _distanceChip.style.display = DisplayStyle.None; return; }
            _distanceChip.style.display = DisplayStyle.Flex; _distanceChip.text = text;
            float x = screen.Value.x * size.x / Screen.width, y = (Screen.height - screen.Value.y) * size.y / Screen.height;
            _distanceChip.style.left = x + 14; _distanceChip.style.top = y - 34;
        }

        public void SetPlayVisible(bool on)
        {
            _bottom.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            _message.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) { _distanceChip.style.display = DisplayStyle.None; CancelDrag(); }
        }

        // ---------------------------------------------------------------- overlays

        public void ShowCard(string title, string tag, string body, string footnote, SheetButton primary, SheetButton secondary)
        {
            HideOverlay(); CancelDrag(); _banner.style.display = DisplayStyle.None; // no stale call showing through the card
            _overlay = S(new VisualElement { name = "pong-overlay" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.justifyContent = Justify.Center; s.alignItems = Align.Center; s.backgroundColor = new Color(0, 0, 0, .35f); });
            var card = S(new VisualElement(), s => { s.backgroundColor = new Color(.07f, .1f, .11f, .96f); Radius(s, 18); Pad(s, 16, 18); s.maxWidth = 440; s.marginLeft = 16; s.marginRight = 16; Border(s, 1.5f, Brass); });
            card.Add(L(tag, 11, Brass, true));
            card.Add(S(L(title, 26, Cream, true), s => s.marginTop = 2));
            card.Add(S(L(body, 14, Cream), s => s.marginTop = 8));
            if (!string.IsNullOrEmpty(footnote)) card.Add(S(L(footnote, 13, Brass, true), s => s.marginTop = 8));
            var p = MakeButton(primary); p.name = "pong-primary"; card.Add(p);
            if (secondary != null) { var b = MakeButton(secondary); b.name = "pong-secondary"; card.Add(b); }
            _overlay.Add(card); _root.Add(_overlay);
            p.Focus();
        }

        public void HideOverlay() { _overlay?.RemoveFromHierarchy(); _overlay = null; }
    }
}
