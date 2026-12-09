using System;
using System.Collections.Generic;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.UIElements;

namespace Bootman.Game.Ui
{
    public enum MenuScreen { Shop, Gear, Alex, Phone, Today, Settings, Scratch }

    /// <summary>What the menus need from the patrol. The menus only read State; every purchase or choice goes through
    /// PatrolDirector.Commands (PatrolCommands), which runs the rule, saves and raises Changed.</summary>
    public sealed class MenuContext
    {
        public Func<GameState> State;
        /// <summary>PatrolDirector.Commands: the only way the menus change anything.</summary>
        public PatrolCommands Commands;
        /// <summary>Real wall-clock milliseconds (upgrade and energy-drink timers), never the pausable game clock.</summary>
        public Func<long> NowMs = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        /// <summary>Optional: called after a successful action (Commands has already saved) so the HUD can refresh.</summary>
        public Action Changed;
        public Action<string, Color> Toast;
        public Func<string> Area = () => FrontLot.AreaId;
        public Func<DateTime> Today = () => DateTime.Now;
    }

    /// <summary>
    /// Menu screens for rules that already exist: shop, equipment upgrades with timers, Alex, phone (community requests
    /// and Boot Girl sightings), today's tally and settings, opened from a toolbar. Built in code with UI Toolkit in the
    /// web game's style (navy cards, teal borders, cream text, gold and green buttons).
    /// Wiring (integration lead): var menus = new GameMenus(hudRoot, ctx); call menus.Tick() from Update while
    /// patrolling; treat menus.IsOpen like Hud.OverlayVisible; menus.SetVisible(false) on the landing screen and in
    /// mini games. NOT YET RUN IN UNITY: layout is compile-checked only.
    /// </summary>
    public sealed class GameMenus
    {
        static Color Navy => Hud.Navy; static Color Deep => Hud.NavyDeep; static Color Teal => Hud.Teal; static Color Cream => Hud.Cream;
        static Color Gold => Hud.Gold; static Color Green => Hud.Green; static Color Red => Hud.Red; static Color Muted => Hud.Muted;
        static readonly Color CardBg = new Color(.09f, .22f, .30f), Track = new Color(.04f, .12f, .17f);

        readonly MenuContext _ctx; readonly VisualElement _root, _toolbar, _modal, _scrollBody, _plain, _wrap, _card; VisualElement _body; readonly Label _title, _wallet;
        readonly Dictionary<MenuScreen, Button> _tools = new Dictionary<MenuScreen, Button>();
        readonly Dictionary<MenuScreen, VisualElement> _badges = new Dictionary<MenuScreen, VisualElement>();
        readonly List<Action> _live = new List<Action>();   // per-frame updaters of the open screen (timers, progress bars)
        ScrollView _scroll; Label _more;
        string _gearOwner = EquipmentRules.Bootman; long _seenRevision = -1; float _nextTick;

        public VisualElement Toolbar => _toolbar;
        public bool IsOpen { get; private set; }
        public MenuScreen Current { get; private set; }
        public event Action<bool> OpenChanged;

        GameState S => _ctx.State();

        public GameMenus(VisualElement root, MenuContext ctx)
        {
            _root = root; _ctx = ctx;

            // Toolbar: a rail of cream buttons down the left edge, clear of the vehicle sheet and the bottom buttons
            _toolbar = Hud.S(new VisualElement { name = "menu-toolbar", pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 8; s.top = 104; s.flexDirection = FlexDirection.Column; });
            // TICKET only appears while a found scratch ticket is waiting to be scratched
            foreach (var (screen, label) in new[] { (MenuScreen.Shop, "SHOP"), (MenuScreen.Gear, "GEAR"), (MenuScreen.Alex, "ALEX"), (MenuScreen.Phone, "PHONE"), (MenuScreen.Today, "TODAY"), (MenuScreen.Settings, "SET"), (MenuScreen.Scratch, "TICKET") })
            {
                var sc = screen;
                var b = new Button(() => Open(sc)) { name = "menu-" + label.ToLowerInvariant() };
                Hud.S(b, s => { s.width = 58; s.height = 46; s.marginBottom = 4; s.marginLeft = 0; s.backgroundColor = Cream; s.color = Deep; s.fontSize = 12; s.unityFontStyleAndWeight = FontStyle.Bold; Hud.Radius(s, 12); Hud.Border(s, 2, Teal); Hud.Pad(s, 0, 0); s.alignItems = Align.Center; s.justifyContent = Justify.Center; });
                // Icon art (Resources/Ui/Icons) over a small caption; the caption alone remains if the icon is missing
                var icon = Resources.Load<Texture2D>("Ui/Icons/menu_" + label.ToLowerInvariant());
                if (icon != null)
                {
                    var img = Hud.S(new VisualElement { name = "menu-icon", pickingMode = PickingMode.Ignore }, s => { s.width = 28; s.height = 28; s.backgroundImage = new StyleBackground(icon); s.flexShrink = 0; });
                    b.Add(img);
                    b.Add(Hud.S(Hud.L(label == "SET" ? "SETTINGS" : label, 8, Deep, true), s => { s.unityTextAlign = TextAnchor.MiddleCenter; s.marginTop = -1; }));
                }
                else b.text = label;
                var badge = Hud.S(new VisualElement { pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.right = -4; s.top = -4; s.width = 14; s.height = 14; s.backgroundColor = Red; Hud.Radius(s, 7); Hud.Border(s, 2, Cream); s.display = DisplayStyle.None; });
                b.Add(badge); _toolbar.Add(b); _tools[sc] = b; _badges[sc] = badge;
            }
            _tools[MenuScreen.Scratch].style.display = DisplayStyle.None;
            _root.Add(_toolbar);

            // Modal: dimmed backdrop, one card with header, scrolling body
            _modal = Hud.S(new VisualElement { name = "menu-modal" }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.top = 0; s.bottom = 0; s.backgroundColor = new Color(0, 0, 0, .55f); s.alignItems = Align.Center; s.justifyContent = Justify.Center; s.display = DisplayStyle.None; });
            var card = Hud.S(new VisualElement { name = "menu-card" }, s => { s.backgroundColor = Navy; Hud.Radius(s, 18); Hud.Border(s, 2, Teal); Hud.Pad(s, 12, 14); s.width = Length.Percent(94); s.maxWidth = 520; s.height = Length.Percent(74); s.marginBottom = 28; });
            var head = Hud.S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; s.marginBottom = 8; s.flexShrink = 0; });
            _title = Hud.L("", 22, Gold, true); _title.style.flexGrow = 1;
            _wallet = Hud.L("", 14, Cream, true);
            Hud.S(_wallet, s => { s.backgroundColor = Deep; Hud.Radius(s, 10); Hud.Pad(s, 5, 10); s.marginRight = 8; });
            var close = new Button(Close) { text = "X", name = "menu-close" };
            Hud.S(close, s => { s.width = 40; s.height = 40; s.backgroundColor = Teal; s.color = Color.white; s.fontSize = 16; s.unityFontStyleAndWeight = FontStyle.Bold; Hud.Radius(s, 12); Hud.Border(s, 0, Teal); s.marginLeft = 0; s.marginRight = 0; });
            head.Add(_title); head.Add(_wallet); head.Add(close); card.Add(head);
            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "menu-scroll" }; scroll.style.flexGrow = 1;
            // Drag to scroll; Unity's default grey scrollbar is hidden because it clashes with the navy theme
            scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden; scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll = scroll; _scrollBody = _body = scroll.contentContainer; _body.style.paddingBottom = 18;
            // Soft edges: rows fade into the card instead of being sliced by the scroll area's clip line
            var wrap = Hud.S(new VisualElement { name = "menu-scroll-wrap" }, s => { s.flexGrow = 1; s.flexShrink = 1; s.overflow = Overflow.Hidden; });
            wrap.Add(scroll); _fadeTop = Fade(true); _fadeBottom = Fade(false); wrap.Add(_fadeTop); wrap.Add(_fadeBottom); card.Add(wrap);
            _wrap = wrap;
            // The scratch card is dragged on, so it lives outside the scroll view (which would take the drag on a phone)
            _plain = Hud.S(new VisualElement { name = "menu-plain" }, s => { s.flexGrow = 1; s.display = DisplayStyle.None; }); card.Add(_plain);
            scroll.verticalScroller.valueChanged += _ => UpdateFades();
            _scrollBody.RegisterCallback<GeometryChangedEvent>(_ => UpdateFades());
            // With the scrollbar hidden, say plainly when there is more below
            _more = Hud.S(Hud.L("SCROLL FOR MORE", 11, Gold, true), s => { s.unityTextAlign = TextAnchor.MiddleCenter; s.marginTop = 4; s.flexShrink = 0; s.backgroundColor = Deep; Hud.Radius(s, 8); Hud.Pad(s, 3, 8); s.alignSelf = Align.Center; s.visibility = Visibility.Hidden; });
            _more.name = "menu-more"; _more.pickingMode = PickingMode.Ignore; card.Add(_more);
            _card = card;
            _modal.Add(card); _root.Add(_modal);
            _modal.RegisterCallback<PointerDownEvent>(e => { if (e.target == _modal) Close(); }); // tap outside the card closes
            UpdateBadges();
        }

        VisualElement _fadeTop, _fadeBottom;

        // UI Toolkit has no gradient fill without a texture, so the fade is a stack of thin strips of the card colour.
        static VisualElement Fade(bool top)
        {
            const int strips = 8; const float h = 3f;
            var f = Hud.S(new VisualElement { name = top ? "menu-fade-top" : "menu-fade-bottom", pickingMode = PickingMode.Ignore }, s => { s.position = Position.Absolute; s.left = 0; s.right = 0; s.height = strips * h; if (top) s.top = 0; else s.bottom = 0; s.visibility = Visibility.Hidden; });
            for (int i = 0; i < strips; i++)
            {
                float a = top ? 1f - i / (float)strips : (i + 1) / (float)strips;
                var strip = new VisualElement { pickingMode = PickingMode.Ignore };
                strip.style.height = h; strip.style.backgroundColor = new Color(Navy.r, Navy.g, Navy.b, a * a);
                f.Add(strip);
            }
            return f;
        }

        void UpdateFades()
        {
            float y = _scroll.scrollOffset.y, hidden = _scrollBody.layout.height - _scroll.contentViewport.layout.height - y;
            _fadeTop.style.visibility = y > 2 ? Visibility.Visible : Visibility.Hidden;
            _fadeBottom.style.visibility = hidden > 6 ? Visibility.Visible : Visibility.Hidden;
        }

        bool _visible = true;
        public void SetVisible(bool on) { _visible = on; if (!on) Close(); _toolbar.style.display = on && !IsOpen ? DisplayStyle.Flex : DisplayStyle.None; }

        public void Open(MenuScreen screen)
        {
            Current = screen; bool was = IsOpen; IsOpen = true; _modal.style.display = DisplayStyle.Flex; _modal.BringToFront();
            _toolbar.style.display = DisplayStyle.None; // one thing at a time: the rail returns when the menu closes
            Rebuild();
            if (!was) OpenChanged?.Invoke(true);
        }

        public void Close()
        {
            if (!IsOpen) return;
            FlushScratch(); // keep what was scratched before the card closes
            IsOpen = false; _modal.style.display = DisplayStyle.None; _live.Clear(); if (_visible) _toolbar.style.display = DisplayStyle.Flex; OpenChanged?.Invoke(false);
        }

        /// <summary>Call every frame while the patrol HUD is showing. Timers refresh four times a second; the open
        /// screen is rebuilt when the game state changed underneath it.</summary>
        public void Tick()
        {
            if (Time.unscaledTime < _nextTick) return;
            _nextTick = Time.unscaledTime + .25f;
            var s = S; if (s == null) return;
            UpdateBadges();
            if (!IsOpen) return;
            // The scratch card is rebuilt only when the ticket itself changes, so a drag is never interrupted
            if (Current == MenuScreen.Scratch) { if (ScratchSignature(s) != _scratchSig) Rebuild(); else FlushScratch(); }
            else if (s.Revision != _seenRevision) Rebuild(); else foreach (var f in _live) f();
            float hidden = Current == MenuScreen.Scratch ? 0 : _scrollBody.layout.height - _scroll.contentViewport.layout.height - _scroll.scrollOffset.y;
            _more.style.visibility = hidden > 6 ? Visibility.Visible : Visibility.Hidden; UpdateFades();
            _wallet.text = MenuText.Credits(s.Credits);
        }

        void UpdateBadges()
        {
            var s = _ctx.State?.Invoke(); if (s == null) return;
            long now = _ctx.NowMs();
            bool gear = false; foreach (var e in s.Equipment.Entries) if (e.Pending && now >= e.ReadyAt) gear = true;
            var req = Community.Current(s);
            Badge(MenuScreen.Gear, gear);
            Badge(MenuScreen.Alex, s.Rookie.ReportOpen || s.Rookie.ExplanationPending || Alex.Unlocked(s) && !s.Rookie.Hired);
            Badge(MenuScreen.Phone, req != null && req.Stage == "asking" || Rival.Current(s) != null);
            Badge(MenuScreen.Shop, ShopRules.EnergyIntroAvailable(s));
            int tickets = ScratchTickets.Waiting(s);
            Badge(MenuScreen.Scratch, tickets > 0);
            _tools[MenuScreen.Scratch].style.display = tickets > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }
        void Badge(MenuScreen m, bool on) { _badges[m].style.display = on ? DisplayStyle.Flex : DisplayStyle.None; }

        // ------------------------------------------------------------------ building blocks

        void Rebuild()
        {
            var s = S; _seenRevision = s.Revision; _live.Clear(); _scrollBody.Clear(); _plain.Clear();
            bool scratch = Current == MenuScreen.Scratch;
            _body = scratch ? _plain : _scrollBody; _scratchSig = ScratchSignature(s); _scratchPending.Clear();
            _wrap.style.display = scratch ? DisplayStyle.None : DisplayStyle.Flex; _plain.style.display = scratch ? DisplayStyle.Flex : DisplayStyle.None;
            _wallet.text = MenuText.Credits(s.Credits);
            switch (Current)
            {
                case MenuScreen.Shop: _title.text = "SHOP"; BuildShop(s); break;
                case MenuScreen.Gear: _title.text = "EQUIPMENT"; BuildGear(s); break;
                case MenuScreen.Alex: _title.text = "ALEX"; BuildAlex(s); break;
                case MenuScreen.Phone: _title.text = "PHONE"; BuildPhone(s); break;
                case MenuScreen.Today: _title.text = "TODAY"; BuildToday(s); break;
                case MenuScreen.Scratch: _title.text = "SCRATCH TICKET"; BuildScratch(s); break;
                default: _title.text = "SETTINGS"; BuildSettings(); break;
            }
        }

        void Done(string toast, Color? color = null) { _ctx.Toast?.Invoke(toast, color ?? Cream); _ctx.Changed?.Invoke(); Rebuild(); }
        void Refuse(string why) { _ctx.Toast?.Invoke(why, Cream); }

        VisualElement Card(string title, string subtitle = null, string tag = null)
        {
            var c = Hud.S(new VisualElement(), s => { s.backgroundColor = CardBg; Hud.Radius(s, 14); Hud.Pad(s, 10, 12); s.marginBottom = 8; Hud.Border(s, 1, new Color(Teal.r, Teal.g, Teal.b, .6f)); });
            var row = Hud.S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; });
            var t = Hud.L(title, 16, Cream, true); t.style.flexGrow = 1; t.style.flexShrink = 1; row.Add(t);
            if (tag != null) row.Add(Hud.S(Hud.L(tag, 11, Deep, true), s => { s.backgroundColor = Gold; Hud.Radius(s, 8); Hud.Pad(s, 2, 7); s.flexShrink = 0; }));
            c.Add(row);
            if (!string.IsNullOrEmpty(subtitle)) c.Add(Hud.S(Hud.L(subtitle, 13, Muted), s => s.marginTop = 3));
            _body.Add(c); return c;
        }

        void Section(string text) => _body.Add(Hud.S(Hud.L(text.ToUpperInvariant(), 12, Gold, true), s => { s.marginTop = 6; s.marginBottom = 5; }));
        static Label Note(VisualElement card, string text, Color? c = null) { var l = Hud.S(Hud.L(text, 13, c ?? Cream), s => s.marginTop = 5); card.Add(l); return l; }

        static Button Btn(VisualElement card, string label, ButtonStyle style, bool enabled, Action onClick)
        { var b = Hud.MakeButton(new SheetButton { Label = label, Style = style, Enabled = enabled, OnClick = onClick }); card.Add(b); return b; }

        /// <summary>Progress bar; returns a setter taking 0..1.</summary>
        static Action<float> Bar(VisualElement card, Color fill)
        {
            var track = Hud.S(new VisualElement(), s => { s.height = 12; s.backgroundColor = Track; Hud.Radius(s, 6); s.marginTop = 6; s.overflow = Overflow.Hidden; });
            var f = Hud.S(new VisualElement(), s => { s.height = Length.Percent(100); s.width = Length.Percent(0); s.backgroundColor = fill; Hud.Radius(s, 6); });
            track.Add(f); card.Add(track);
            return v => f.style.width = Length.Percent(Mathf.Clamp01(v) * 100);
        }

        static void Stat(VisualElement card, string caption, string value)
        {
            var row = Hud.S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.marginTop = 4; });
            var c = Hud.L(caption, 13, Muted); c.style.flexGrow = 1; row.Add(c); row.Add(Hud.L(value, 14, Cream, true)); card.Add(row);
        }

        /// <summary>Row of choice chips; the selected one is gold.</summary>
        static void Choices(VisualElement card, IEnumerable<(string label, bool selected, Action pick)> options)
        {
            var row = Hud.S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.flexWrap = Wrap.Wrap; s.marginTop = 6; });
            foreach (var o in options)
            {
                var pick = o.pick; var b = new Button(() => pick()) { text = o.label };
                bool sel = o.selected;
                Hud.S(b, s => { s.backgroundColor = sel ? Gold : Deep; s.color = sel ? Deep : Cream; s.fontSize = 13; s.unityFontStyleAndWeight = FontStyle.Bold; Hud.Radius(s, 10); Hud.Pad(s, 7, 12); Hud.Border(s, 1, sel ? Gold : Teal); s.marginLeft = 0; s.marginRight = 6; s.marginTop = 4; s.minHeight = 36; });
                row.Add(b);
            }
            card.Add(row);
        }

        // ------------------------------------------------------------------ shop

        void Buy(string id)
        {
            var r = _ctx.Commands.Buy(id, _ctx.Area(), "shop:" + id + ":" + S.Revision);
            if (r.Ok) Done(ShopRules.Item(id).Name + " bought.", Gold);
            else Refuse(MenuText.ShopReason(r.Reason, ShopRules.Item(id), r.NextAt > 0 ? r.NextAt - _ctx.NowMs() : 0));
        }

        void BuildShop(GameState s)
        {
            string area = _ctx.Area(); var areaDef = Areas.Get(area);
            // Energy drink
            Section("Boost");
            var xs = ShopRules.Item("xs"); var energy = s.Shop.Energy;
            var drink = Card(xs.Name, xs.Description, MenuText.Credits(xs.Price));
            if (energy.BootsRemaining > 0 || energy.CollectionsRemaining > 0) Note(drink, "Active: " + energy.BootsRemaining + " boosted installs and " + energy.CollectionsRemaining + " boosted collections left.", Gold);
            var avail = Note(drink, "");
            var buyDrink = Btn(drink, "BUY " + xs.Name.ToUpperInvariant(), ButtonStyle.Gold, true, () => Buy("xs"));
            Action liveDrink = () =>
            {
                var st = S; var a = ShopRules.EnergyAvailable(st, _ctx.NowMs());
                avail.text = a.Remaining > 0 ? a.Remaining + " of " + ShopRules.EnergyDailyLimit + " left today." : "Daily limit reached. Next one in " + MenuText.Duration(a.NextAt - a.Clock) + ".";
                buyDrink.SetEnabled(a.Remaining > 0 && st.Credits >= xs.Price);
            };
            liveDrink(); _live.Add(liveDrink);

            Section("Lots");
            foreach (var item in ShopRules.Items)
            {
                if (item.Kind != "lot") continue;
                bool open = ShopRules.LotUnlocked(s, item.Id);
                var c = Card(item.Name, item.Description, open ? "OPEN" : item.Price == 0 ? "FREE" : MenuText.Credits(item.Price));
                if (open) continue;
                string why = s.Level < item.MinLevel ? MenuText.ShopReason("level", item) : item.MinCollections > 0 && s.Paid < item.MinCollections ? s.Paid + " of " + item.MinCollections + " paid collections."
                    : item.Requires != null && !ShopRules.LotUnlocked(s, item.Requires) ? MenuText.ShopReason("prerequisite", item) : s.Credits < item.Price ? MenuText.ShopReason("credits", item) : null;
                if (why != null) Note(c, why, Muted);
                if (item.MinCollections > 0 && s.Paid < item.MinCollections) Bar(c, Gold)(s.Paid / (float)item.MinCollections);
                string id = item.Id; Btn(c, item.Price == 0 ? "UNLOCK" : "BUY LOT ACCESS", ButtonStyle.Primary, why == null, () => Buy(id));
            }

            // Shirt colours: approved by Chris on 2026-12-08. Navy stays the default; cap and polo change together.
            Section("Uniform");
            var uni = ShopRules.Item("uniform"); bool ownsUni = s.Shop.Owned.Contains("uniform");
            var uc = Card(uni.Name, uni.Description, ownsUni ? "OWNED" : MenuText.Credits(uni.Price));
            if (!ownsUni) Btn(uc, "BUY UNIFORM COLORS", ButtonStyle.Primary, s.Credits >= uni.Price, () => Buy("uniform"));
            else
            {
                var shirts = new List<(string, bool, Action)>();
                foreach (var col in ShopRules.Uniforms) { string cc = col; shirts.Add((cc.ToUpperInvariant(), s.Shop.Uniform == cc, () => { if (_ctx.Commands.WearUniform(cc)) Done("Uniform set to " + cc + "."); })); }
                Choices(uc, shirts);
            }

            // Santa Patrol costume: pieces come only from found scratch tickets. A wardrobe of collectibles: the approved
            // navy uniform is what Bootman wears on the lot (docs/GAME_REQUIREMENTS.md), so nothing here changes the rig.
            var w = _ctx.Commands.Wardrobe;
            var santa = Card("Santa Patrol costume", w.Unlocked.Count + " of " + Holiday.Parts.Length + " pieces collected. Pieces turn up in lucky tickets you find on the lot.", Holiday.Complete(s) ? "COMPLETE" : null);
            foreach (var part in Holiday.Parts)
            {
                string id = part.Id, name = part.Name; bool owned = w.Unlocked.Contains(id), worn = w.Equipped.Contains(id);
                Btn(santa, name.ToUpperInvariant() + ": " + (worn ? "WEARING" : owned ? "TAP TO WEAR" : "FIND IN LUCKY TICKETS"), worn ? ButtonStyle.Gold : ButtonStyle.Secondary, owned,
                    () => { bool was = _ctx.Commands.Wardrobe.Equipped.Contains(id); if (_ctx.Commands.HolidayWear(id)) Done(was ? name + " put away." : name + " picked out."); });
            }
            if (Holiday.Complete(s) && w.Equipped.Count < Holiday.Parts.Length) Btn(santa, "WEAR COMPLETE COSTUME", ButtonStyle.Primary, true, () => { if (_ctx.Commands.HolidayWear(Holiday.Full)) Done("Complete Santa costume picked out.", Gold); });
            if (w.Equipped.Count > 0) Btn(santa, "BACK TO WORK UNIFORM", ButtonStyle.Secondary, true, () => { if (_ctx.Commands.HolidayWear(Holiday.None)) Done("Back to the work uniform."); });
            if (w.Unlocked.Count > 0) Note(santa, "Your pick is saved in the wardrobe. On patrol Bootman stays in his work uniform.", Muted);

            Section("Company car");
            var decal = ShopRules.Item("decal"); bool ownsDecal = s.Shop.Owned.Contains("decal");
            var dc = Card(decal.Name, decal.Description, ownsDecal ? "OWNED" : MenuText.Credits(decal.Price));
            if (!ownsDecal) Btn(dc, "BUY DECAL", ButtonStyle.Primary, s.Credits >= decal.Price, () => Buy("decal"));
            else
            {
                var opts = new List<(string, bool, Action)> { ("OFF", !s.Shop.Decal, () => { if (_ctx.Commands.SetDecal(false)) Done("Decal removed."); }) };
                foreach (var col in ShopRules.DecalColors) { string cc = col; opts.Add((cc.ToUpperInvariant(), s.Shop.Decal && s.Shop.DecalColor == cc, () => { if (_ctx.Commands.SetDecal(true, cc)) Done("Decal set to " + cc + "."); })); }
                Choices(dc, opts);
            }

            Section("Scenery for " + (areaDef != null ? areaDef.Name : "this lot"));
            foreach (var item in ShopRules.Items)
            {
                if (item.Kind != "scenery") continue;
                bool owned = ShopRules.Owns(s, item.Id, area);
                var c = Card(item.Name, item.Description, owned ? "PLACED" : MenuText.Credits(item.Price));
                string id = item.Id; if (!owned) Btn(c, "BUY", ButtonStyle.Primary, s.Credits >= item.Price && ShopRules.LotUnlocked(s, area), () => Buy(id));
            }
        }

        // ------------------------------------------------------------------ equipment

        void BuildGear(GameState s)
        {
            long now = _ctx.NowMs();
            if (s.Rookie.Hired)
            {
                var pick = Hud.S(new VisualElement(), st => st.marginBottom = 6); _body.Add(pick);
                Choices(pick, new (string, bool, Action)[] {
                    ("BOOTMAN", _gearOwner == EquipmentRules.Bootman, () => { _gearOwner = EquipmentRules.Bootman; Rebuild(); }),
                    ("ALEX", _gearOwner == Alex.Id, () => { _gearOwner = Alex.Id; Rebuild(); }) });
            }
            else _gearOwner = EquipmentRules.Bootman;
            string owner = _gearOwner, lastCategory = null;
            _body.Add(Hud.S(Hud.L("Upgrades top out at your level (tier " + EquipmentRules.LevelCap(s) + " now). Timers keep running while the game is closed.", 12, Muted), st => st.marginBottom = 4));
            var items = new List<EquipmentItem>(EquipmentRules.Items); items.Sort((a, b) => string.CompareOrdinal(a.Category, b.Category));
            foreach (var item in items)
            {
                var st = EquipmentRules.Status(s, owner, item.Id, now); if (st == null) continue;
                if (item.Category != lastCategory) { Section(item.Category); lastCategory = item.Category; }
                var c = Card(item.Name, item.Description, st.Owned ? "TIER " + st.Tier : MenuText.Credits(st.PurchasePrice));
                string id = item.Id;
                if (!st.Owned)
                {
                    Btn(c, "BUY FOR " + MenuText.Credits(st.PurchasePrice).ToUpperInvariant(), ButtonStyle.Primary, st.CanBuy, () =>
                    {
                        var r = _ctx.Commands.BuyEquipment(owner, id, "gear-buy:" + owner + ":" + id + ":" + S.Revision);
                        if (r.Ok) Done(item.Name + " bought.", Gold); else Refuse(r.Reason == "credits" ? "Not enough credits yet." : r.Reason == "hire" ? "Hire Alex first." : "Not available right now.");
                    });
                    continue;
                }
                if (st.Pending)
                {
                    var label = Note(c, "", Gold); var set = Bar(c, Gold);
                    Action live = () =>
                    {
                        var cur = EquipmentRules.Status(S, owner, id, _ctx.NowMs()); if (cur == null) return;
                        label.text = cur.RemainingMs > 0 ? "Upgrading to tier " + cur.NextTier + ". Ready in " + MenuText.Duration(cur.RemainingMs) + "." : "Upgrade finished. It will be fitted in a moment.";
                        set((float)(cur.RemainingMs > 0 ? cur.Progress : 1));
                    };
                    // While pending, NextTier is one past the current tier, which is the tier being built.
                    live(); _live.Add(live);
                    continue;
                }
                Note(c, "+" + Mathf.RoundToInt((float)((st.NextGain / st.Gain - 1) * 100)) + "% at tier " + st.NextTier + " · takes " + MenuText.Duration(st.UpgradeDurationMs), Muted);
                if (!st.CanUpgrade) Note(c, MenuText.GearReason(st), Muted);
                Btn(c, "UPGRADE FOR " + MenuText.Credits(st.UpgradePrice).ToUpperInvariant(), ButtonStyle.Gold, st.CanUpgrade, () =>
                {
                    var r = _ctx.Commands.UpgradeEquipment(owner, id, "gear-up:" + owner + ":" + id + ":" + S.Revision);
                    if (r.Ok) Done(item.Name + " upgrade started: " + MenuText.Duration(r.DurationMs) + ".", Gold);
                    else Refuse(MenuText.GearReason(EquipmentRules.Status(S, owner, id, _ctx.NowMs())));
                });
            }
        }

        // ------------------------------------------------------------------ Alex

        void BuildAlex(GameState s)
        {
            var r = s.Rookie;
            if (!Alex.Unlocked(s))
            {
                var c = Card("Alex, the rookie", "Alex can be hired at Level 3, after " + Rules.LevelThreeCollections + " paid collections.");
                Note(c, s.Paid + " of " + Rules.LevelThreeCollections + " paid collections.");
                Bar(c, Gold)(s.Paid / (float)Rules.LevelThreeCollections);
                return;
            }
            if (!r.Hired)
            {
                int cost = s.FastPass.Active ? 0 : Alex.HiringCost;
                var c = Card("Hire Alex", "He inspects cars and asks you before booting. He brings his own " + Alex.BootCapacity + " boots and keeps a " + MenuText.Credits(Alex.Commission) + " commission on each collection. He is slower than you and sometimes gives discounts or free removals, with an excuse.", cost == 0 ? "FREE" : MenuText.Credits(cost));
                if (s.Credits < cost && s.Credits >= 0) Note(c, "You can hire him now and borrow the difference: your wallet goes negative until he works it off.", Muted);
                if (s.Credits < 0) Note(c, "Clear your debt before hiring.", Muted);
                Btn(c, "HIRE ALEX", ButtonStyle.Gold, s.Credits >= 0, () =>
                {
                    if (_ctx.Commands.HireAlex("alex-hire:" + S.Revision)) Done("Alex is on the team.", Gold); else Refuse("Alex cannot be hired right now.");
                });
                return;
            }
            if (r.ReportOpen)
            {
                bool hasResult = r.Coaching == "" && r.LastResult != null && r.LastResult.Present;
                var c = Card(hasResult ? "Alex's report" : "Coaching", null, "NEW");
                if (hasResult)
                {
                    Note(c, MenuText.AlexResult(r.LastResult));
                    int i = r.LastResult.ExcuseIndex;
                    if (i >= 0 && i < Alex.Excuses.Length) { Note(c, "Alex: “" + Alex.Excuses[i].Line + "”", Gold); Note(c, "Bootman: “" + Alex.Excuses[i].Reply + "”"); }
                }
                else Note(c, MenuText.Coaching(r.Coaching));
                Btn(c, "GOT IT", ButtonStyle.Primary, true, () => { if (_ctx.Commands.AlexCloseReport()) Done("Alex is back on patrol."); });
            }
            BuildAlexPatrol(s);
            var status = Card("On the job", AlexPatrol.Assigned(s) ? "Alex is patrolling on his own. He settles every job himself and keeps his commission." : r.Pending.Present ? (r.Pending.Stage == AlexStage.Question ? "Alex is asking about a car. Answer him on the lot." : "Alex booted a car and is waiting for the driver.") : r.Help.Present ? "Alex is calling you for help." : "Alex is looking for his next car.");
            var stock = Alex.BootStock(s);
            Stat(status, "Alex's boots ready", stock.Ready + " of " + stock.Capacity);
            Bar(status, Gold)(stock.Capacity > 0 ? stock.Ready / (float)stock.Capacity : 0);
            if (Alex.Debt(s) > 0) Stat(status, "Debt to work off", MenuText.Credits(Alex.Debt(s)));
            var totals = Card("Alex's record");
            Stat(totals, "Paid collections", r.PaidCollections.ToString());
            Stat(totals, "Discounts given", r.Discounts.ToString());
            Stat(totals, "Free removals", r.FreeRemovals.ToString());
            Stat(totals, "Collected", MenuText.Credits(r.Gross));
            Stat(totals, "Commission paid (" + MenuText.Credits(Alex.Commission) + " each)", MenuText.Credits(r.CommissionTotal));
            Stat(totals, "Kept by you", MenuText.Credits(r.Gross - r.CommissionTotal));
            var gear = Card("Alex's equipment", "His own shoes, toolkit and training clipboard make him faster and sharper.");
            Btn(gear, "OPEN ALEX'S EQUIPMENT", ButtonStyle.Secondary, true, () => { _gearOwner = Alex.Id; Open(MenuScreen.Gear); });
        }

        static string AlexStageText(GameState s)
        {
            var a = s.Rookie.Autopilot; var slot = Lots.Get(a.SlotId);
            string bay = slot == null ? "" : slot.Bay > 0 ? " at bay " + slot.Bay : " in the fire lane";
            switch (a.Stage)
            {
                case "inspecting": return "Inspecting a car" + bay + ".";
                case "installing": return "Fitting boots" + bay + ".";
                case "waiting": return "Booted a car" + bay + " and waiting for the driver's call.";
                case "collecting": return "Talking to the driver" + bay + ".";
                case "help": return "Explaining himself to the driver" + bay + ".";
                default: return "Looking for a violation.";
            }
        }

        void AlexRefused(string reason) => Refuse(reason == "finish-job" ? "Alex has to finish the job in hand first." : reason == "locked" ? "That lot is not unlocked yet." : "Alex cannot do that right now.");

        // Alex patrolling a lot by himself: send him, move him, call him back, and hear his excuses.
        void BuildAlexPatrol(GameState s)
        {
            var r = s.Rookie; var cmd = _ctx.Commands; bool solo = AlexPatrol.Assigned(s);
            if (r.ExplanationPending)
            {
                var e = Card("Alex has some explaining to do", null, "NEW");
                if (r.LastResult != null && r.LastResult.Present)
                {
                    Note(e, MenuText.AlexResult(r.LastResult));
                    int i = r.LastResult.ExcuseIndex;
                    if (i >= 0 && i < Alex.Excuses.Length) { Note(e, "Alex: “" + Alex.Excuses[i].Line + "”", Gold); Note(e, "Bootman: “" + Alex.Excuses[i].Reply + "”"); }
                }
                Note(e, "He stays put until you have heard him out.", Muted);
                Btn(e, "HEAR HIM OUT", ButtonStyle.Primary, true, () => { if (cmd.AlexHearExplanation()) Done("Alex is back on patrol."); });
            }
            var area = solo ? Areas.Get(r.AssignedLot) : null;
            var c = Card("Solo patrol", solo
                ? "Alex is patrolling the " + (area != null ? area.Name : r.AssignedLot) + " (" + Businesses.ForArea(r.AssignedLot) + ") on his own."
                : "Alex is working beside you and asks before he boots. Send him to a lot and he patrols it alone.", solo ? "ON" : null);
            if (solo)
            {
                var line = Note(c, AlexStageText(s), Gold);
                _live.Add(() => line.text = AlexStageText(S));
                Btn(c, "STOP PATROL", ButtonStyle.Secondary, true, () => { var res = cmd.AlexStopPatrol(); if (res.Ok) Done("Alex is back at your side."); else AlexRefused(res.Reason); });
            }
            else
                Btn(c, "START PATROL HERE", ButtonStyle.Gold, true, () => { var res = cmd.AlexStartPatrol(); if (res.Ok) Done("Alex is patrolling on his own.", Gold); else AlexRefused(res.Reason); });
            foreach (var (lot, unlocked, here) in cmd.LotRows())
            {
                if (!unlocked || solo && lot.Id == r.AssignedLot) continue;
                var row = Card(lot.Name, Businesses.ForArea(lot.Id) + (here ? ". You are here." : "."));
                var id = lot.Id; var name = lot.Name;
                Btn(row, solo ? "MOVE ALEX HERE" : "SEND ALEX HERE", ButtonStyle.Primary, true, () => { var res = cmd.AlexAssign(id); if (res.Ok) Done("Alex is heading to the " + name + "."); else AlexRefused(res.Reason); });
            }
        }

        // ------------------------------------------------------------------ scratch ticket (found on the ground only)

        string _scratchSig = ""; readonly List<int> _scratchPending = new List<int>();
        VisualElement[] _foil; Action<float> _scratchBar; Vector2 _scratchLast; bool _scratching;

        static string ScratchSignature(GameState s) { var t = s.Scratch.Active; return t.Present + ":" + t.Number + ":" + t.Revealed + ":" + s.Scratch.Queued.Count; }
        static string PrizeText(int prizeIndex) { int c = ScratchTickets.Prizes[prizeIndex].credits; return c > 0 ? MenuText.Credits(c).ToUpperInvariant() : "NO PRIZE"; }

        void BuildScratch(GameState s)
        {
            var g = s.Scratch; var t = g.Active; _foil = null; _scratchBar = null; _scratching = false;
            if (!t.Present)
            {
                Card("No ticket yet", "Scratch tickets turn up on the ground near cars you have booted. Tap one on the lot to pick it up.");
                return;
            }
            // Fixed sizes, nothing flexes: stacked on a tall screen, ticket beside the buttons on a wide (landscape) one
            bool wide = _root.resolvedStyle.width > _root.resolvedStyle.height * 1.2f;
            var c = Card("Ticket #" + t.Number, t.Revealed || wide ? null : "Rub the silver panel to scratch it off.", g.Queued.Count > 0 ? "+" + g.Queued.Count + " MORE" : null);
            c.style.flexShrink = 0; foreach (var child in c.Children()) child.style.flexShrink = 0;
            var layout = Hud.S(new VisualElement { name = "scratch-layout" }, st => { st.flexDirection = wide ? FlexDirection.Row : FlexDirection.Column; st.marginTop = 8; st.flexShrink = 0; });
            var side = Hud.S(new VisualElement { name = "scratch-side" }, st => { st.flexShrink = 0; if (wide) { st.width = Length.Percent(40); st.marginLeft = 12; st.justifyContent = Justify.Center; } });

            // The ticket: gold paper, cream prize window, silver foil on top
            var paper = Hud.S(new VisualElement { name = "scratch-ticket" }, st => { st.backgroundColor = Gold; Hud.Radius(st, 12); Hud.Pad(st, 8, 8); Hud.Border(st, 2, Deep); st.flexShrink = 0; if (wide) { st.flexGrow = 1; st.flexBasis = 0; } });
            paper.Add(Hud.S(Hud.L("LUCKY BOOT", 15, Deep, true), st => { st.unityTextAlign = TextAnchor.MiddleCenter; st.marginBottom = 5; st.flexShrink = 0; }));
            var window = Hud.S(new VisualElement { name = "scratch-window" }, st => { st.height = wide ? 112 : 132; st.flexShrink = 0; st.backgroundColor = Cream; Hud.Radius(st, 6); st.justifyContent = Justify.Center; st.alignItems = Align.Center; st.overflow = Overflow.Hidden; });
            int credits = ScratchTickets.Prizes[t.PrizeIndex].credits;
            // A quarter of found tickets carry a piece of the Santa Patrol costume instead of credits
            var clothing = string.IsNullOrEmpty(t.HolidayPrize) ? null : Holiday.Prize(t.HolidayPrize);
            if (clothing != null)
            {
                window.Add(Hud.S(Hud.L(clothing.Name.ToUpperInvariant(), clothing.Name.Length > 12 ? 20 : 28, Red, true), st => st.unityTextAlign = TextAnchor.MiddleCenter));
                window.Add(Hud.L("WINNER: SANTA PATROL COSTUME", 12, Deep, true));
            }
            else
            {
                window.Add(Hud.L(PrizeText(t.PrizeIndex), 30, credits > 0 ? Green : Deep, true));
                window.Add(Hud.L(credits > 0 ? "WINNER" : "Better luck next time", 13, Deep, credits > 0));
            }
            foreach (var line in window.Children()) line.style.flexShrink = 0;
            paper.Add(window); layout.Add(paper); layout.Add(side); c.Add(layout);

            if (t.Revealed)
            {
                if (clothing != null) Note(side, "You won the " + clothing.Name + ". It is in your wardrobe: Shop, Uniform.", Gold);
                else Note(side, credits > 0 ? "You won " + MenuText.Credits(credits) + ". It is already in your wallet." : "Nothing on this one.", credits > 0 ? Green : Cream);
                if (g.Queued.Count > 0) Btn(side, "NEXT TICKET", ButtonStyle.Gold, true, () => { if (_ctx.Commands.ScratchOpenNext().Ok) { _ctx.Changed?.Invoke(); Rebuild(); } });
                Btn(side, "DONE", g.Queued.Count > 0 ? ButtonStyle.Secondary : ButtonStyle.Primary, true, Close);
            }
            else
            {
                var foil = Hud.S(new VisualElement { name = "scratch-foil" }, st => { st.position = Position.Absolute; st.left = 0; st.right = 0; st.top = 0; st.bottom = 0; });
                _foil = new VisualElement[ScratchTickets.Cells];
                var silverA = new Color(.75f, .78f, .81f); var silverB = new Color(.70f, .73f, .77f);
                for (int row = 0; row < ScratchTickets.Rows; row++)
                {
                    var line = Hud.S(new VisualElement { pickingMode = PickingMode.Ignore }, st => { st.flexDirection = FlexDirection.Row; st.flexGrow = 1; });
                    for (int col = 0; col < ScratchTickets.Cols; col++)
                    {
                        var cell = new VisualElement { pickingMode = PickingMode.Ignore };
                        cell.style.flexGrow = 1; cell.style.backgroundColor = (row + col / 2) % 2 == 0 ? silverA : silverB;
                        line.Add(cell); _foil[row * ScratchTickets.Cols + col] = cell;
                    }
                    foil.Add(line);
                }
                foreach (int done in t.Cells) if (done >= 0 && done < _foil.Length) _foil[done].style.visibility = Visibility.Hidden;
                foil.RegisterCallback<PointerDownEvent>(e => { _scratching = true; foil.CapturePointer(e.pointerId); _scratchLast = e.localPosition; ScratchAt(foil, e.localPosition, e.localPosition); e.StopPropagation(); });
                foil.RegisterCallback<PointerMoveEvent>(e => { if (!_scratching) return; ScratchAt(foil, _scratchLast, e.localPosition); _scratchLast = e.localPosition; e.StopPropagation(); });
                foil.RegisterCallback<PointerUpEvent>(e => { _scratching = false; if (foil.HasPointerCapture(e.pointerId)) foil.ReleasePointer(e.pointerId); FlushScratch(); });
                foil.RegisterCallback<PointerCaptureOutEvent>(_ => { _scratching = false; FlushScratch(); });
                window.Add(foil);
                _scratchBar = Bar(side, Gold); _scratchBar(Mathf.Min(1f, t.Cells.Count / (float)ScratchTickets.RevealCells));
                Btn(side, "REVEAL IT FOR ME", ButtonStyle.Secondary, true, () => ScratchFinished(_ctx.Commands.ScratchRevealAll()));
            }
            Stat(side, "Tickets found", g.Found.ToString());
            Stat(side, "Won so far", MenuText.Credits(ScratchTickets.Winnings(g)));
            foreach (var child in side.Children()) child.style.flexShrink = 0;
        }

        // Scratches every foil cell within a thumb's width of the stroke from a to b (local points on the foil).
        void ScratchAt(VisualElement foil, Vector2 a, Vector2 b)
        {
            if (_foil == null) return;
            float w = foil.layout.width, h = foil.layout.height; if (w < 1 || h < 1) return;
            // Brush of 1.3 cells each way, measured in cells so a wide foil is no easier: one pass clears about three of
            // the twelve rows, and 40% takes two or three passes.
            float cw = w / ScratchTickets.Cols, ch = h / ScratchTickets.Rows; const float brush = 1.3f;
            int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(Mathf.Abs(b.x - a.x) / cw, Mathf.Abs(b.y - a.y) / ch) * 2f));
            for (int i = 0; i <= steps; i++)
            {
                var p = Vector2.Lerp(a, b, i / (float)steps);
                float px = p.x / cw, py = p.y / ch; // stroke point in cell units
                int c0 = Mathf.FloorToInt(px - brush), c1 = Mathf.FloorToInt(px + brush), r0 = Mathf.FloorToInt(py - brush), r1 = Mathf.FloorToInt(py + brush);
                for (int row = Mathf.Max(0, r0); row <= Mathf.Min(ScratchTickets.Rows - 1, r1); row++)
                    for (int col = Mathf.Max(0, c0); col <= Mathf.Min(ScratchTickets.Cols - 1, c1); col++)
                    {
                        float dx = col + .5f - px, dy = row + .5f - py;
                        int id = row * ScratchTickets.Cols + col;
                        if (dx * dx + dy * dy > brush * brush || _foil[id].style.visibility == Visibility.Hidden) continue;
                        _foil[id].style.visibility = Visibility.Hidden; _scratchPending.Add(id);
                    }
            }
            if (_scratchPending.Count >= 12) FlushScratch();
        }

        // Reports scratched cells to the rules; at 40% the rules reveal the ticket and pay the prize once.
        void FlushScratch()
        {
            if (_scratchPending.Count == 0 || Current != MenuScreen.Scratch) return;
            var cells = _scratchPending.ToArray(); _scratchPending.Clear();
            var r = _ctx.Commands.ScratchCells(cells);
            _seenRevision = S.Revision;
            if (r.Ok && !r.NewlyRevealed) _scratchBar?.Invoke(r.Progress);
            if (r.NewlyRevealed) ScratchFinished(r);
        }

        void ScratchFinished(ScratchResult r)
        {
            if (!r.Ok) { Rebuild(); return; }
            _scratching = false;
            var clothing = string.IsNullOrEmpty(r.HolidayPrize) ? null : Holiday.Prize(r.HolidayPrize);
            if (clothing != null) Done("Scratch ticket #" + r.Number + ": you won the " + clothing.Name + "!", Gold);
            else Done(r.Credits > 0 ? "Scratch ticket #" + r.Number + ": +" + MenuText.Credits(r.Credits) + "!" : "Scratch ticket #" + r.Number + ": no prize this time.", r.Credits > 0 ? Green : Cream);
        }

        // ------------------------------------------------------------------ phone: community and rival

        void BuildPhone(GameState s)
        {
            Section("Community");
            var req = Community.Current(s);
            var c = Card("Neighborhood request", MenuText.CommunityStage(req), req != null && req.Stage == "asking" ? "NEW" : null);
            if (req != null && req.Stage == "asking")
            {
                Btn(c, "DONATE " + MenuText.Credits(Community.Donation).ToUpperInvariant(), ButtonStyle.Gold, s.Credits >= Community.Donation, () =>
                { if (_ctx.Commands.Donate(true, "donate:" + req.Id)) Done("Thank you. A helper will look out for your boots.", Gold); else Refuse("Not enough credits for a donation."); });
                Btn(c, "NOT TODAY", ButtonStyle.Secondary, true, () => { if (_ctx.Commands.Donate(false, "decline:" + req.Id)) Done("Maybe next time."); });
            }
            Stat(c, "Donated so far", MenuText.Credits(s.Community.Donated));
            Stat(c, "Helpers on your side", s.Community.Helpers.Count.ToString());
            Stat(c, "Cars booted in total", s.Community.TotalBooted.ToString());
            Note(c, "A neighbor asks about once every " + Community.Every + " booted cars.", Muted);

            Section("Boot Girl");
            if (s.RivalQueue.Count == 0)
            {
                var none = Card("No sightings", "Your rival turns up after every " + Rival.Every + " paid collections and tries to walk off with boots from a waiting customer's car.");
                Stat(none, "Schemes stopped", s.RivalsCompleted.ToString());
                Stat(none, "Next sighting after", "collection " + (s.Paid / Rival.Every + 1) * Rival.Every);
            }
            for (int i = 0; i < s.RivalQueue.Count; i++)
            {
                var e = s.RivalQueue[i]; int idx = Rival.StageIndex(e.Stage);
                string where = string.IsNullOrEmpty(e.TargetSlot) ? "She is waiting for a customer to come back to a booted car." : idx >= 0 ? Rival.Stages[idx].Message : "She is up to something.";
                var rc = Card(i == 0 ? "Boot Girl is on the lot" : "Another visit is queued", i == 0 ? where : "She will be back once the current scheme is dealt with.", "AFTER #" + e.At);
                if (i == 0 && idx >= 0) Bar(rc, Red)((idx + 1) / (float)Rival.Stages.Length);
            }
            if (s.RivalQueue.Count > 0) { var done = Card("Record"); Stat(done, "Schemes stopped", s.RivalsCompleted.ToString()); }
        }

        // ------------------------------------------------------------------ today

        void BuildToday(GameState s)
        {
            var today = _ctx.Today().Date; int count = DailyBoots.Booted(s, DailyBoots.Key(today));
            var c = Card("Cars booted today", null);
            c.Add(Hud.S(Hud.L(count.ToString(), 44, Gold, true), st => st.unityTextAlign = TextAnchor.MiddleCenter));
            Section("Last 7 days, newest first");
            var week = Card("Daily tally", null); int max = 1; var counts = new int[7];
            for (int i = 0; i < 7; i++) { counts[i] = DailyBoots.Booted(s, DailyBoots.Key(today.AddDays(i - 6))); max = Math.Max(max, counts[i]); }
            for (int i = 6; i >= 0; i--)
            {
                var day = today.AddDays(i - 6);
                var row = Hud.S(new VisualElement(), st => { st.flexDirection = FlexDirection.Row; st.alignItems = Align.Center; st.marginTop = 4; });
                row.Add(Hud.S(Hud.L(i == 6 ? "Today" : day.ToString("ddd d", System.Globalization.CultureInfo.InvariantCulture), 12, Muted), st => st.width = 58));
                var track = Hud.S(new VisualElement(), st => { st.flexGrow = 1; st.height = 12; st.backgroundColor = Track; Hud.Radius(st, 6); st.overflow = Overflow.Hidden; });
                int n = counts[i]; float share = n / (float)max;
                track.Add(Hud.S(new VisualElement(), st => { st.height = Length.Percent(100); st.width = Length.Percent(share * 100); st.backgroundColor = i == 6 ? Gold : Teal; Hud.Radius(st, 6); }));
                row.Add(track); row.Add(Hud.S(Hud.L(n.ToString(), 13, Cream, true), st => { st.width = 30; st.unityTextAlign = TextAnchor.MiddleRight; }));
                week.Add(row);
            }
            Section("Career");
            var p = ShopRules.Progression(s);
            var career = Card("Level " + s.Level, s.Level < 2 ? p.Collections + " of " + p.Target + " paid collections to Level 2." : s.Level < 3 ? s.Paid + " of " + Rules.LevelThreeCollections + " paid collections to Level 3." : "Top level reached.");
            if (s.Level < 3) Bar(career, Gold)(s.Level < 2 ? (float)p.Progress : s.Paid / (float)Rules.LevelThreeCollections);
            Stat(career, "Paid collections", s.Paid.ToString());
            Stat(career, "Inspections", s.Inspections.ToString());
            Stat(career, "Tips", MenuText.Credits(s.TipsTotal));
            Stat(career, "Crash repairs collected", s.RepairsPaid.ToString());
            Stat(career, "Joke book and bobblehead tips", MenuText.Credits(EquipmentRules.RewardTotal(s.UpgradeRewards)));
            Stat(career, "Spent on equipment", MenuText.Credits(EquipmentRules.Spending(s.Equipment)));
            Stat(career, "Spent in the shop", MenuText.Credits(ShopRules.Spending(s.Shop)));
        }

        // ------------------------------------------------------------------ settings

        void BuildSettings()
        {
            Toggle("Sound", "Effects in the patrol and the mini games.", () => GameSettings.Sound, v => GameSettings.Sound = v);
            Toggle("Haptics", "Short buzzes on phones and tablets.", () => GameSettings.Haptics, v => GameSettings.Haptics = v);
            Toggle("Reduced motion", "Calmer cameras and fewer moving effects in the mini games.", () => GameSettings.ReducedMotion, v => GameSettings.ReducedMotion = v);
            _body.Add(Hud.S(Hud.L("These settings are kept on this device.", 12, Muted), s => s.marginTop = 4));
        }

        void Toggle(string title, string detail, Func<bool> get, Action<bool> set)
        {
            var c = Card(title, detail);
            var sw = new Button { name = "toggle-" + title.ToLowerInvariant().Replace(' ', '-') };
            var knob = new VisualElement { pickingMode = PickingMode.Ignore };
            Action paint = () =>
            {
                bool on = get(); sw.text = "";
                Hud.S(sw, s => { s.width = 64; s.height = 34; s.backgroundColor = on ? Green : Track; Hud.Radius(s, 17); Hud.Border(s, 1, on ? Green : Teal); s.marginTop = 8; s.marginLeft = 0; Hud.Pad(s, 0, 0); });
                Hud.S(knob, s => { s.position = Position.Absolute; s.top = 3; s.left = on ? 33 : 3; s.width = 26; s.height = 26; s.backgroundColor = Cream; Hud.Radius(s, 13); });
            };
            sw.clicked += () => { set(!get()); paint(); };
            sw.Add(knob); paint();
            var row = Hud.S(new VisualElement(), s => { s.flexDirection = FlexDirection.Row; s.alignItems = Align.Center; });
            var state = Hud.L("", 13, Cream, true); state.style.marginLeft = 10; state.style.marginTop = 8;
            Action label = () => state.text = get() ? "On" : "Off"; label(); sw.clicked += label;
            row.Add(sw); row.Add(state); c.Add(row);
        }
    }
}
