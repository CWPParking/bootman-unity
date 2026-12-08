using System;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;
using static Bootman.Game.Hud;

namespace Bootman.Game
{
    /// <summary>
    /// Beer-pong HUD, laid out after Chris's renderings: title plate top-left (THE BOOTMAN | RED DOOR BEER PONG),
    /// TIME / CUPS / SHOTS top-right, DISTANCE / POWER bottom-left, "PULL BACK • AIM • RELEASE" before the first throw,
    /// a distance tag at the predicted contact and GREAT SHOT / PERFECT ARC banners. Navy, cream and gold.
    /// Pointer input: press inside the marked aim pad round the ball, drag, release; a second finger is ignored while a
    /// pull is active; releasing on the CANCEL chip (or inside the dead zone) cancels. Keyboard and controller: arrows /
    /// WASD / stick to aim, Space / Enter / submit to throw, Esc / cancel to drop a pull.
    /// </summary>
    public class BeerPongHud : MonoBehaviour
    {
        static readonly Color Plate = new Color(.04f, .1f, .14f, .92f), Brass = Mats.Hex("#d8b25a");
        public const float AimPadRadius = 64;      // panel units round the ball that start a pull

        UIDocument _doc;
        VisualElement _root, _drag, _banner, _overlay, _bottom, _aimPad, _cancel, _guide, _guideFill; readonly VisualElement[] _guideTicks = new VisualElement[5];
        public const float GuideLength = 96;       // drawn length at 100% power (a scaled-down picture of the pull, so it stays clear of the bottom plates)
        Label _time, _cups, _shots, _distance, _power, _distanceChip, _bannerText, _bannerSub, _hint;
        Button _throw, _mute;
        bool _dragging; int _pointer = -1; Vector2 _start, _padCentre; bool _padOn; int _lastKeyFrame = -1;

        public event Action<Vector2> DragBegin;          // panel position
        public event Action<Vector2> DragMove;           // delta from the start, panel units, y down
        public event Action<bool> DragEnd;               // true = cancelled
        public event Action<float, float> Nudge;         // keyboard / controller: (degrees, power)
        public event Action Throw, ToggleMute, Exit, Cancel;

        public bool OverlayVisible => _overlay != null;
        public bool IsDragging => _dragging;
        public int ActivePointer => _pointer;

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
            var v = L("-", 20, Brass, true); box.Add(v);
            return (box, v);
        }

        void BuildTree()
        {
            _root = _doc.rootVisualElement; _root.style.flexGrow = 1; _root.pickingMode = PickingMode.Ignore;
            if (Shapes.Font != null) _root.style.unityFontDefinition = FontDefinition.FromFont(Shapes.Font);

            // Full-screen input surface (behind everything else). A pull only starts inside the aim pad.
            _drag = S(new VisualElement { name = "pong-drag", focusable = true }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; });
            _drag.RegisterCallback<PointerDownEvent>(OnDown);
            _drag.RegisterCallback<PointerMoveEvent>(OnMove);
            _drag.RegisterCallback<PointerUpEvent>(e => End(e.pointerId, _cancel.worldBound.Contains(e.position)));
            _drag.RegisterCallback<PointerCancelEvent>(e => End(e.pointerId, true));
            _drag.RegisterCallback<PointerCaptureOutEvent>(e => End(_pointer, true));
            _drag.RegisterCallback<KeyDownEvent>(OnKey);
            _drag.RegisterCallback<NavigationMoveEvent>(e =>
            {
                if (Time.frameCount == _lastKeyFrame) return;   // the arrow key that caused it was already handled
                Nudge?.Invoke(e.move.x * .5f, e.move.y * .01f);
            });
            _drag.RegisterCallback<NavigationSubmitEvent>(e => { if (Time.frameCount != _lastKeyFrame) Throw?.Invoke(); });
            _drag.RegisterCallback<NavigationCancelEvent>(e => { if (Time.frameCount != _lastKeyFrame) Cancel?.Invoke(); });
            _root.Add(_drag);

            // Marked aiming area round the ball
            _aimPad = S(new VisualElement { pickingMode = PickingMode.Ignore, name = "pong-aim-pad" }, s =>
            {
                s.position = Position.Absolute; s.width = AimPadRadius * 2; s.height = AimPadRadius * 2; Radius(s, AimPadRadius);
                Border(s, 2, new Color(Brass.r, Brass.g, Brass.b, .75f)); s.backgroundColor = new Color(1f, .82f, .3f, .07f); s.display = DisplayStyle.None;
            });
            _root.Add(_aimPad);

            // Pull-back guide: a restrained glowing track from the ball along the pull, a tick every 20% of power.
            _guide = S(new VisualElement { pickingMode = PickingMode.Ignore, name = "pong-pull-guide" }, s => { s.position = Position.Absolute; s.width = 0; s.height = 0; s.display = DisplayStyle.None; });
            _guide.Add(S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = -1.5f; s.top = 0; s.width = 3; s.height = GuideLength; Radius(s, 1.5f); s.backgroundColor = new Color(1f, .82f, .3f, .28f); }));
            _guideFill = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = -1.5f; s.top = 0; s.width = 3; s.height = 0; Radius(s, 1.5f); s.backgroundColor = new Color(1f, .82f, .3f, .9f); });
            _guide.Add(_guideFill);
            for (int i = 0; i < _guideTicks.Length; i++)
            {
                bool end = i == _guideTicks.Length - 1; float w = end ? 16 : 10;
                _guideTicks[i] = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = -w / 2; s.width = w; s.height = 1.5f; s.backgroundColor = Cream; });
                _guideTicks[i].style.top = GuideLength * (i + 1) / _guideTicks.Length - 1; _guide.Add(_guideTicks[i]);
            }
            _root.Add(_guide);

            // Title plate
            var title = PlateBox(); title.style.position = Position.Absolute; title.style.left = 8; title.style.top = 8; title.style.flexDirection = FlexDirection.Row; title.style.alignItems = Align.Center;
            var left = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.alignItems = Align.Center; s.paddingRight = 8; s.borderRightWidth = 1; s.borderRightColor = Brass; });
            left.Add(L("THE", 9, Cream, true)); left.Add(L("BOOTMAN", 14, Cream, true));
            var right = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.paddingLeft = 8; });
            right.Add(L("RED DOOR", 13, Cream, true)); right.Add(L("BEER PONG", 13, Brass, true));
            title.Add(left); title.Add(right); title.name = "pong-title"; _root.Add(title);

            // Stats plate
            var stats = PlateBox(5, 4); stats.style.position = Position.Absolute; stats.style.right = 8; stats.style.top = 8; stats.style.flexDirection = FlexDirection.Row;
            var t = Stat("TIME"); var c = Stat("CUPS"); var sh = Stat("SHOTS");
            c.box.style.borderLeftWidth = 1; c.box.style.borderLeftColor = Brass; c.box.style.borderRightWidth = 1; c.box.style.borderRightColor = Brass;
            stats.Add(t.box); stats.Add(c.box); stats.Add(sh.box); _time = t.value; _cups = c.value; _shots = sh.value; _time.name = "pong-time"; _cups.name = "pong-cups"; _shots.name = "pong-shots";
            _root.Add(stats);

            // Shot feedback: a centred plate under the top plates. Both lines live inside the plate, so wrapped text
            // can never spill outside it.
            var bannerRow = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 64; s.alignItems = Align.Center; });
            _banner = PlateBox(6, 16); _banner.style.backgroundColor = new Color(.04f, .1f, .14f, 1f);   // fully opaque: it passes over the neon sign _banner.style.maxWidth = new Length(70, LengthUnit.Percent); _banner.style.alignItems = Align.Center;
            _bannerText = L("", 22, Brass, true); _bannerText.style.unityTextAlign = TextAnchor.MiddleCenter; _bannerText.name = "pong-banner-text"; _banner.Add(_bannerText);
            _bannerSub = L("", 12, Cream, true); _bannerSub.style.unityTextAlign = TextAnchor.MiddleCenter; _bannerSub.style.whiteSpace = WhiteSpace.Normal; _bannerSub.style.marginTop = 2; _banner.Add(_bannerSub);
            _banner.style.display = DisplayStyle.None; _banner.name = "pong-banner";
            bannerRow.Add(_banner); _root.Add(bannerRow);

            _distanceChip = S(L("", 13, NavyDeep, true), s => { s.position = Position.Absolute; s.backgroundColor = Cream; Radius(s, 8); Pad(s, 3, 8); Border(s, 1, Brass); });
            _distanceChip.pickingMode = PickingMode.Ignore; _distanceChip.name = "pong-distance-chip"; _root.Add(_distanceChip);

            // Cancel area, shown while a pull is held
            _cancel = S(L("✕  CANCEL", 13, Cream, true), s =>
            {
                s.position = Position.Absolute; s.right = 8; s.top = new Length(42, LengthUnit.Percent); s.backgroundColor = new Color(.35f, .08f, .08f, .92f);
                Radius(s, 14); Pad(s, 10, 14); Border(s, 1.5f, Mats.Hex("#ff9d8f")); s.display = DisplayStyle.None;
            });
            _cancel.pickingMode = PickingMode.Ignore; _cancel.name = "pong-cancel"; _root.Add(_cancel);

            // Bottom edge: distance/power plate (left), hint (centre), throw / sound / exit (right). Nothing over the table.
            _bottom = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.right = 8; s.bottom = 8; s.flexDirection = FlexDirection.Row; s.alignItems = Align.FlexEnd; s.justifyContent = Justify.SpaceBetween; });
            var dp = PlateBox(6, 12); dp.style.minWidth = 150;
            var dRow = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.alignItems = Align.Center; });
            dRow.Add(L("DISTANCE ", 12, Cream, true)); _distance = L("-", 17, Brass, true); _distance.name = "pong-distance"; dRow.Add(_distance); dp.Add(dRow);
            var pRow = S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.alignItems = Align.Center; s.borderTopWidth = 1; s.borderTopColor = new Color(Brass.r, Brass.g, Brass.b, .4f); s.marginTop = 3; s.paddingTop = 3; });
            pRow.Add(L("POWER ", 12, Cream, true)); _power = L("-", 17, Brass, true); _power.name = "pong-power-value"; pRow.Add(_power); dp.Add(pRow);
            _bottom.Add(dp);

            _hint = S(L("PULL BACK  •  AIM  •  RELEASE", 13, Cream, true), s => { s.backgroundColor = Plate; Radius(s, 14); Pad(s, 5, 14); Border(s, 1.5f, Brass); s.marginLeft = 8; s.marginRight = 8; s.flexShrink = 1; s.whiteSpace = WhiteSpace.Normal; s.unityTextAlign = TextAnchor.MiddleCenter; });
            _hint.pickingMode = PickingMode.Ignore; _hint.name = "pong-hint"; _bottom.Add(_hint);

            var buttons = S(new VisualElement(), s => { s.alignItems = Align.Stretch; s.minWidth = 132; });
            _throw = MakeButton(new SheetButton { Label = "THROW", Style = ButtonStyle.Gold, OnClick = () => Throw?.Invoke() }); _throw.name = "pong-throw"; _throw.style.marginTop = 0; _throw.style.fontSize = 13; _throw.style.minHeight = 36;
            buttons.Add(_throw);
            var small = S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; });
            _mute = MakeButton(new SheetButton { Label = "SOUND ON", Style = ButtonStyle.Secondary, OnClick = () => ToggleMute?.Invoke() }); _mute.style.flexGrow = 1; _mute.style.marginRight = 4; _mute.style.fontSize = 11; _mute.style.minHeight = 32;
            var exit = MakeButton(new SheetButton { Label = "EXIT", Style = ButtonStyle.Secondary, OnClick = () => Exit?.Invoke() }); exit.style.flexGrow = 1; exit.style.fontSize = 11; exit.style.minHeight = 32; exit.name = "pong-exit";
            small.Add(_mute); small.Add(exit); buttons.Add(small);
            _bottom.Add(buttons);
            _root.Add(_bottom);
        }

        // ---------------------------------------------------------------- pointer pull

        void OnDown(PointerDownEvent e)
        {
            _drag.Focus();
            if (_dragging || e.button != 0 || OverlayVisible) return;      // extra fingers are ignored while one pull is active
            if (!_padOn || ((Vector2)e.localPosition - _padCentre).magnitude > AimPadRadius) return;
            _dragging = true; _pointer = e.pointerId; _start = e.localPosition;
            _drag.CapturePointer(e.pointerId);
            DragBegin?.Invoke(_start);
        }

        void OnMove(PointerMoveEvent e)
        {
            if (!_dragging || e.pointerId != _pointer) return;
            DragMove?.Invoke((Vector2)e.localPosition - _start);
            bool over = _cancel.worldBound.Contains(e.position);
            _cancel.style.backgroundColor = over ? new Color(.75f, .15f, .12f, .96f) : new Color(.35f, .08f, .08f, .92f);
        }

        void End(int pointerId, bool cancel)
        {
            if (!_dragging || pointerId != _pointer) return;
            _dragging = false; if (_drag.HasPointerCapture(_pointer)) _drag.ReleasePointer(_pointer); _pointer = -1;
            DragEnd?.Invoke(cancel);
        }

        /// <summary>Drops an in-progress pull (app lost focus, overlay opened, Esc). The game restores the previous aim.</summary>
        public void CancelDrag() { if (_dragging) End(_pointer, true); }

        public void FocusInput() => _drag?.Focus();

        // Test hooks: the same paths real pointers take.
        public bool TestPointerDown(int pointerId, Vector2 panelPos)
        {
            if (_dragging || OverlayVisible) return false;
            if (!_padOn || (panelPos - _padCentre).magnitude > AimPadRadius) return false;
            _dragging = true; _pointer = pointerId; _start = panelPos; DragBegin?.Invoke(_start); return true;
        }
        public void TestPointerMove(int pointerId, Vector2 panelPos) { if (_dragging && pointerId == _pointer) DragMove?.Invoke(panelPos - _start); }
        public void TestPointerUp(int pointerId, bool onCancel = false) => End(pointerId, onCancel);
        public Vector2 AimPadCentre => _padCentre;
        public bool AimPadVisible => _padOn;
        public bool CancelVisible => _cancel.style.display == DisplayStyle.Flex;
        public bool HintVisible => _hint.style.visibility == Visibility.Visible;
        public string HintText => _hint.text;

        // ---------------------------------------------------------------- keyboard / controller

        void OnKey(KeyDownEvent e)
        {
            float k = e.shiftKey ? 4 : 1; bool used = true;
            switch (e.keyCode)
            {
                case KeyCode.LeftArrow: case KeyCode.A: Nudge?.Invoke(-.5f * k, 0); break;
                case KeyCode.RightArrow: case KeyCode.D: Nudge?.Invoke(.5f * k, 0); break;
                case KeyCode.UpArrow: case KeyCode.W: Nudge?.Invoke(0, .01f * k); break;
                case KeyCode.DownArrow: case KeyCode.S: Nudge?.Invoke(0, -.01f * k); break;
                case KeyCode.Space: case KeyCode.Return: case KeyCode.KeypadEnter: Throw?.Invoke(); break;
                case KeyCode.Escape: Cancel?.Invoke(); break;
                default: used = false; break;
            }
            if (used) _lastKeyFrame = Time.frameCount;
        }

        // ---------------------------------------------------------------- updates

        public void SetStats(double remaining, int cleared, int shots, int totalShots)
        {
            int sec = Mathf.CeilToInt((float)remaining);
            _time.text = $"{sec / 60:00}:{sec % 60:00}";
            _cups.text = $"{cleared}/{PongGame.CupCount}";
            _shots.text = $"{shots}/{totalShots}";
            _time.style.color = remaining <= 10 ? Mats.Hex("#ff8a7f") : Brass;
        }

        public void SetAim(double power, string distance, bool canThrow, bool dragging, bool deadZone, bool firstThrow, bool ballInPlay)
        {
            _distance.text = distance; _power.text = $"{Mathf.RoundToInt((float)power * 100)}%";
            _throw.SetEnabled(canThrow);
            _throw.text = canThrow ? "THROW" : ballInPlay ? "IN FLIGHT…" : "NEXT BALL…";
            _cancel.style.display = dragging ? DisplayStyle.Flex : DisplayStyle.None;
            // The instruction shows before the first throw; while a pull is held it says what letting go will do.
            string hint = dragging ? (deadZone ? "PULL BACK FARTHER  •  RELEASE NOW TO CANCEL" : "RELEASE TO THROW") : "PULL BACK  •  AIM  •  RELEASE";
            if (_hint.text != hint) _hint.text = hint;
            _hint.style.visibility = firstThrow || dragging ? Visibility.Visible : Visibility.Hidden;
        }

        public void SetMute(bool muted) => _mute.text = muted ? "SOUND OFF" : "SOUND ON";

        float _bannerUntil;
        public string BannerText => _banner.style.display == DisplayStyle.Flex ? _bannerText.text : null;
        public string BannerSub => _banner.style.display == DisplayStyle.Flex ? _bannerSub.text : null;
        public void ShowBanner(string text, bool good, float seconds = 1.3f, string sub = null)
        {
            _bannerSub.text = sub ?? ""; _bannerSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            _bannerText.text = text; _bannerText.style.color = good ? Brass : Mats.Hex("#ff9d8f");
            _banner.style.display = DisplayStyle.Flex; _bannerUntil = Time.unscaledTime + seconds;
        }

        void Update() { if (_banner.style.display == DisplayStyle.Flex && Time.unscaledTime > _bannerUntil) _banner.style.display = DisplayStyle.None; }

        bool ToPanel(Vector3 screen, out Vector2 panel)
        {
            var size = _root.layout.size; panel = default;
            if (screen.z <= 0 || size.x <= 0 || float.IsNaN(size.x) || Screen.width <= 0) return false;
            panel = new Vector2(screen.x * size.x / Screen.width, (Screen.height - screen.y) * size.y / Screen.height);
            return true;
        }

        /// <summary>Positions the "7.2 ft" tag next to the predicted contact (screen coordinates, origin bottom-left).</summary>
        public void SetDistanceChip(Vector3? screen, string text)
        {
            if (screen == null || !ToPanel(screen.Value, out var p)) { _distanceChip.style.display = DisplayStyle.None; return; }
            _distanceChip.style.display = DisplayStyle.Flex; _distanceChip.text = text;
            _distanceChip.style.left = p.x + 44; _distanceChip.style.top = p.y - 78;   // up and to the right, clear of the rack
        }
        public string DistanceChipText => _distanceChip.style.display == DisplayStyle.Flex ? _distanceChip.text : null;

        /// <summary>Puts the marked aiming area on the ball in Bootman's hand (null hides it and disables pulls).</summary>
        public void SetAimPad(Vector3? screen, bool pulling)
        {
            if (screen == null || !ToPanel(screen.Value, out var p)) { _padOn = false; _aimPad.style.display = DisplayStyle.None; return; }
            _padOn = true;
            if (!_dragging) _padCentre = p;     // the pad stays where the pull began while the hand draws back
            _aimPad.style.display = DisplayStyle.Flex; _aimPad.style.left = _padCentre.x - AimPadRadius; _aimPad.style.top = _padCentre.y - AimPadRadius;
            _aimPad.style.opacity = pulling ? .45f : 1f;
        }

        /// <summary>Shows the pull-back guide from the aim pad along the current pull (panel units, y down).</summary>
        public void SetPullGuide(bool on, Vector2 pull, float power, bool deadZone)
        {
            GuideVisible = on;
            if (!on || !_padOn) { _guide.style.display = DisplayStyle.None; return; }
            _guide.style.display = DisplayStyle.Flex; _guide.style.left = _padCentre.x; _guide.style.top = _padCentre.y;
            float deg = pull.magnitude > 4 ? Mathf.Atan2(-pull.x, Mathf.Max(pull.y, 1f)) * Mathf.Rad2Deg : 0;
            _guide.style.rotate = new Rotate(new Angle(deg, AngleUnit.Degree));
            _guideFill.style.height = Mathf.Max(3, GuideLength * power);
            _guideFill.style.backgroundColor = deadZone ? new Color(1f, .5f, .4f, .6f) : new Color(1f, .82f, .3f, .85f);
            for (int i = 0; i < _guideTicks.Length; i++)
                _guideTicks[i].style.backgroundColor = power >= (i + 1) / (float)_guideTicks.Length - 1e-4f ? Brass : new Color(Cream.r, Cream.g, Cream.b, .45f);
        }
        public bool GuideVisible { get; private set; }

        public void SetPlayVisible(bool on)
        {
            _bottom.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (!on) { _guide.style.display = DisplayStyle.None; GuideVisible = false; _distanceChip.style.display = DisplayStyle.None; _cancel.style.display = DisplayStyle.None; _padOn = false; _aimPad.style.display = DisplayStyle.None; CancelDrag(); }
        }

        // ---------------------------------------------------------------- overlays

        /// <summary>Ready / results card. lines are (caption, value) rows; extras are small toggle buttons (settings).</summary>
        public void ShowCard(string title, string tag, string body, (string caption, string value)[] lines, string footnote, SheetButton primary, SheetButton secondary, params SheetButton[] extras)
        {
            HideOverlay(); CancelDrag(); _banner.style.display = DisplayStyle.None; // no stale call showing through the card
            _overlay = S(new VisualElement { name = "pong-overlay" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.justifyContent = Justify.Center; s.alignItems = Align.Center; s.backgroundColor = new Color(0, 0, 0, .5f); });
            var card = S(new VisualElement(), s => { s.backgroundColor = new Color(.04f, .1f, .14f, 1f); Radius(s, 18); Pad(s, 16, 18); s.maxWidth = 440; s.minWidth = 300; s.marginLeft = 16; s.marginRight = 16; Border(s, 1.5f, Brass); });
            card.Add(L(tag, 11, Brass, true));
            card.Add(S(L(title, 26, Cream, true), s => s.marginTop = 2));
            if (!string.IsNullOrEmpty(body)) card.Add(S(L(body, 14, Cream), s => { s.marginTop = 8; s.whiteSpace = WhiteSpace.Normal; }));
            if (lines != null)
                foreach (var (caption, value) in lines)
                {
                    var row = S(new VisualElement { name = "pong-result-row" }, s => { s.flexDirection = FlexDirection.Row; s.justifyContent = Justify.SpaceBetween; s.marginTop = 6; s.borderBottomWidth = 1; s.borderBottomColor = new Color(Brass.r, Brass.g, Brass.b, .25f); s.paddingBottom = 3; });
                    row.Add(L(caption, 13, Cream, true)); row.Add(L(value, 15, Brass, true)); card.Add(row);
                }
            if (!string.IsNullOrEmpty(footnote)) card.Add(S(L(footnote, 13, Brass, true), s => { s.marginTop = 8; s.whiteSpace = WhiteSpace.Normal; }));
            var p = MakeButton(primary); p.name = "pong-primary"; card.Add(p);
            if (secondary != null) { var b = MakeButton(secondary); b.name = "pong-secondary"; card.Add(b); }
            if (extras != null && extras.Length > 0)
            {
                var row = S(new VisualElement { name = "pong-settings" }, s => { s.flexDirection = FlexDirection.Row; s.flexWrap = Wrap.Wrap; s.justifyContent = Justify.Center; s.marginTop = 6; });
                foreach (var x in extras) { var b = MakeButton(x); b.style.fontSize = 11; b.style.minHeight = 30; b.style.marginLeft = 3; b.style.marginRight = 3; b.style.flexGrow = 1; row.Add(b); }
                card.Add(row);
            }
            _overlay.Add(card); _root.Add(_overlay);
            p.Focus();
        }

        public void HideOverlay() { _overlay?.RemoveFromHierarchy(); _overlay = null; }
    }
}
