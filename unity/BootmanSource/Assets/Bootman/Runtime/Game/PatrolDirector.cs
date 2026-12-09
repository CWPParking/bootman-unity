using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Bootman.Contracts;
using Bootman.Domain;
using Bootman.Game.Ui;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Front-lot patrol prototype: landing screen, lot, inspection, two driver-side boots, removal call, one atomic
    /// payment and removal of both boots. Every rule change goes through PatrolEngine first (committed + saved), then
    /// this class plays the animation as presentation. Closing the app mid-animation never loses or duplicates money
    /// or boots: the reloaded save already holds the committed result.
    /// </summary>
    public class PatrolDirector : MonoBehaviour
    {
        enum Mode { Landing, Playing }

        const float WalkMps = 3.3f;           // installation.js uses distance / 3.3 for its walking legs
        const float DriverWalkMps = 1.5f;

        Mode _mode = Mode.Landing;
        GameState _s; IRandom _rng; ISaveStore _store; Hud _hud; Camera _cam;
        Transform _world, _carsRoot; PersonView _bootman; WorkVanView _van; GameObject _selectRing;
        readonly Dictionary<int, VehicleView> _cars = new Dictionary<int, VehicleView>();
        readonly HashSet<int> _animating = new HashSet<int>();      // serials driven by a coroutine (install/removal/departure/arrival)
        readonly Dictionary<string, Driver> _drivers = new Dictionary<string, Driver>();
        string _selected; bool _busy; long _savedRevision = -1; float _saveTimer; float _orbit;
        int _awaitingPickup, _notYetStowed; Coroutine _stow; readonly List<GameObject> _handClamps = new List<GameObject>();

        Light _sun; MonoBehaviour _mini; // the running mini game (tavern / ballpark), if any
        public static readonly Vector3 BallparkOrigin = new Vector3(-800, 0, 0);
        public static readonly Vector3 TavernOrigin = new Vector3(800, 0, 0); // the tavern interior, well outside the lot camera

        class Driver { public PersonView View; public List<P2> Path; public float T; public int Serial; }

        public static PatrolDirector Boot()
        {
            var existing = FindAnyObjectByType<PatrolDirector>();
            if (existing != null) return existing;
            return new GameObject("BootmanGame").AddComponent<PatrolDirector>();
        }

        void Start()
        {
            Application.targetFrameRate = 60;
            _rng = new SystemRandom();
            Commands = new PatrolCommands(() => _s, _rng, () => { if (_mode == Mode.Playing) Save(); }, () => NowMs, () => DailyBoots.Key(System.DateTime.Now));
            Commands.Changed += ApplyUniform;
            _store ??= BackendServices.CreateSaveStore();
            _world = new GameObject("World").transform; _world.SetParent(transform, false);
            SetupLighting();
            _lotRoot = LotScenes.Build(FrontLot.AreaId, _world);
            _carsRoot = new GameObject("Vehicles").transform; _carsRoot.SetParent(_world, false);
            _van = WorkVanView.Build(_world);
            _bootman = PersonView.Build(_world, PersonView.Look.Bootman);
            PlaceBootmanAtVan();
            _selectRing = Shapes.Cyl("SelectionRing", _world, new Vector3(0, .02f, 0), 1, .02f, Mats.Get(new Color(.2f, .95f, .85f), .2f, false, true));
            _selectRing.SetActive(false);
            SetupCamera();
            _hud = Hud.Create(transform);
            _menus = new GameMenus(_hud.Root, new MenuContext { State = () => _s, Commands = Commands, NowMs = () => NowMs, Toast = (t, c) => _hud.Toast(t, c, 3f) });
            _menus.SetVisible(false);
            _hud.WorldTapped += OnWorldTapped;
            _hud.WorldDragged += d => { if (_mode == Mode.Playing && !Blocked) _patrolCam?.Pan(d); };
            _hud.WorldZoomed += z => { if (_mode == Mode.Playing && !Blocked) _patrolCam?.Zoom(z); };
            _hud.ViewToggled += () => { if (_mode == Mode.Playing) _patrolCam?.ToggleOverview(); };
            _hud.BeerPongRequested += OpenBeerPong;
            _hud.DerbyRequested += OpenDerby;
            _hud.TravelRequested += ShowTravelPicker;

            var loaded = _store.TryLoad(out var saved, out var note);
            _s = loaded ? saved : PatrolEngine.Fresh();
            ShowLot(_s.Area);
            ShowLanding(loaded, note);
            if (_store is CloudBackedSaveStore cloud)
            {
                var ui = CloudSaveUi.Attach(gameObject, _hud, cloud, ReplaceState);
                if (!loaded) ui.OfferRestore();
            }
        }

        // ---------------------------------------------------------------- automation hooks (Play Mode smoke tests)
        /// <summary>What the shop, equipment, Alex, rival, community and tally screens call. Never change State directly.</summary>
        public PatrolCommands Commands { get; private set; }
        public GameState State => _s;
        public bool Busy => _busy || _stow != null;
        public bool Animating => _animating.Count > 0;
        public Hud Hud => _hud;
        public WorkVanView Van => _van;
        public bool OnLanding => _mode == Mode.Landing;
        public string Selected => _selected;
        public void TestBegin(bool fresh) => BeginPatrol(fresh);
        public void TestSelect(string id) => _selected = id;
        public void TestInspect(string id) { _selected = id; DoInspect(id); }
        public void TestInstall(string id) { _selected = id; DoInstall(id); }
        public void TestGreet(string id) => DoGreet(id, null);
        /// <summary>Collects at the normal fee; a customer's story (one in four) is answered "no" so tests stay deterministic.</summary>
        public void TestCollect(string id) { _selected = id; DoCollect(id); if (Appeals.Pending(_s.Job(id)?.Customer) && Appeals.Answer(_s, id, false)) DoCollect(id); }
        public void TestCrash(string id) { _selected = id; DoCrash(id); }
        /// <summary>Repaints a parked car (e.g. VehicleLooks.Black) so a test or screenshot can put that paint in frame.</summary>
        public bool TestPaint(string id, int colorIndex)
        {
            var job = _s.Job(id);
            if (job == null || job.Status == JobStatus.Vacant || colorIndex < 0 || colorIndex >= VehicleLooks.ColorHex.Length || _animating.Contains(job.Vehicle.Serial)) return false;
            job.Vehicle.ColorIndex = colorIndex; _s.Revision++;
            if (_cars.TryGetValue(job.Vehicle.Serial, out var view)) { if (view) Destroy(view.gameObject); _cars.Remove(job.Vehicle.Serial); } // rebuilt by SyncCars this frame
            return true;
        }
        public void TestUniform(string colour) { _s.Shop.Uniform = colour; ApplyUniform(); }
        public bool TestTravel(string area) => TravelTo(area);
        /// <summary>Test only: hold the work camera on a car's driver side (null releases it), e.g. to photograph Alex's clamps.</summary>
        public void TestFrameCar(string id) => _testFrameId = id;
        string _testFrameId;
        public void TestUseStore(ISaveStore store) => _store = store;
        public BeerPongDirector TestOpenBeerPong() { OpenBeerPong(); return _mini as BeerPongDirector; }
        public BeerPongDirector BeerPong => _mini as BeerPongDirector;
        public DerbyDirector TestOpenDerby() { OpenDerby(); return _mini as DerbyDirector; }
        public DerbyDirector Derby => _mini as DerbyDirector;
        public bool MiniGameOpen => _mini != null;
        public int VisibleClampsOn(string id)
        {
            var job = _s.Job(id); if (job == null || !_cars.TryGetValue(job.Vehicle.Serial, out var v) || !v) return 0;
            return v.GetComponentsInChildren<Transform>().Count(t => t.name == "WheelClamp");
        }

        // ---------------------------------------------------------------- setup

        void SetupLighting()
        {
            var sun = _sun = new GameObject("Sun").AddComponent<Light>();
            sun.transform.SetParent(_world, false);
            sun.type = LightType.Directional; sun.color = new Color(1f, .91f, .78f); sun.intensity = 1.25f; sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(48, -35, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.62f, .70f, .82f);
            RenderSettings.ambientEquatorColor = new Color(.55f, .52f, .48f);
            RenderSettings.ambientGroundColor = new Color(.25f, .24f, .22f);
        }

        void SetupCamera()
        {
            _cam = Camera.main;
            if (_cam == null) { var go = new GameObject("Main Camera") { tag = "MainCamera" }; _cam = go.AddComponent<Camera>(); go.AddComponent<AudioListener>(); }
            _cam.fieldOfView = 40; _cam.nearClipPlane = .3f; _cam.farClipPlane = 300;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(.47f, .62f, .72f);
        }

        void OrbitLandingCamera()
        {
            _orbit += Time.deltaTime * 6f;
            var rot = Quaternion.Euler(38, -25 + Mathf.Sin(_orbit * Mathf.Deg2Rad) * 25, 0);
            var target = new Vector3(-4, 1, -6);
            _cam.transform.SetPositionAndRotation(target - rot * Vector3.forward * 24, rot);
        }

        // ---------------------------------------------------------------- landing / flow

        void ShowLanding(bool hasSave, string note)
        {
            _mode = Mode.Landing; _selected = null; _hud.SetGameplayVisible(false); _menus?.SetVisible(false);
            var st = PatrolEngine.Stats(_s);
            string summary = hasSave
                ? $"Level {_s.Level} · {Rules.FormatCredits(_s.Credits)} credits · {_s.Paid} paid collections · {st.Ready} boots in the trunk"
                : $"Level 1 · {Rules.FormatCredits(Rules.StartingCredits)} credits · {Rules.Capacity} boots in the trunk";
            _hud.ShowLanding(hasSave, summary, note, () => BeginPatrol(false), () => BeginPatrol(true));
        }

        void BeginPatrol(bool fresh)
        {
            if (fresh)
            {
                StopAllCoroutines(); ClearPresentation();
                _store.Delete(); _s = PatrolEngine.Fresh(); _savedRevision = -1;
                ShowLot(_s.Area);
            }
            PatrolEngine.StartShift(_s);
            Save();
            _hud.HideLanding(); _hud.SetGameplayVisible(true); _menus.SetVisible(true); ApplyUniform();
            _mode = Mode.Playing; _patrolCam ??= new PatrolCamera(_cam); _patrolCam.Geometry = _geo; _patrolCam.EnterPatrol(_bootman.transform.position);
            _hud.Toast(fresh ? "Shift started. Tap a car to inspect it." : "Welcome back. Your shift continues.");
        }

        /// <summary>Swaps in another validated save (cloud restore / conflict choice) and returns to the landing screen.</summary>
        public void ReplaceState(GameState s)
        {
            if (s == null || PatrolEngine.Validate(s) != null || _mini != null) return;
            StopAllCoroutines(); ClearPresentation();
            _s = s; _savedRevision = -1; _store.Save(_s);
            ShowLot(_s.Area);
            ShowLanding(true, "Cloud save restored.");
        }

        void ClearPresentation()
        {
            foreach (var v in _cars.Values) if (v) Destroy(v.gameObject);
            _cars.Clear(); _animating.Clear();
            foreach (var t in _tickets.Values) if (t) Destroy(t);
            _tickets.Clear();
            foreach (var d in _drivers.Values) if (d.View) Destroy(d.View.gameObject);
            _drivers.Clear(); DropHandClamps(); _busy = false; _awaitingPickup = _notYetStowed = 0; _stow = null;
            PlaceBootmanAtVan();
        }

        void PlaceBootmanAtVan()
        {
            _bootman.transform.localPosition = Shapes.V(_geo.VanTrunkStand + new P2(1.2f, -.4f));
            _bootman.transform.localRotation = Quaternion.Euler(0, 200, 0);
        }

        void Save() { _store.Save(_s); _savedRevision = _s.Revision; _saveTimer = 0; }

        void OnApplicationPause(bool paused) { if (paused && _s != null && _mode == Mode.Playing) Save(); }
        void OnApplicationQuit() { if (_s != null && _mode == Mode.Playing) Save(); }

        // ---------------------------------------------------------------- frame loop

        void Update()
        {
            if (_s == null || _mini != null) return; // a mini game owns the screen; the patrol is frozen (timeScale 0)
            if (_mode == Mode.Landing) OrbitLandingCamera();
            else
            {
                UpdateWorkCamera();
                if (!Blocked)
                {
                    var ready = PatrolEngine.Tick(_s, Time.deltaTime, _rng); // Unity caps deltaTime, so no background farming
                    foreach (var id in ready)
                    {
                        _hud.Toast($"Removal call: {VehicleLooks.Describe(_s.Job(id).Vehicle)} driver is back.", Hud.Cream);
                        if (EquipmentRules.TryCalmCustomer(_s, id, _rng)) _hud.Toast("The customer-service handbook worked: the driver calmed down.", Hud.Green, 3f);
                    }
                    if (AlexPatrol.Assigned(_s))
                        foreach (var e in Commands.AlexPatrolStep(Time.deltaTime, AlexBlockedSlots())) AlexToast(e);
                    _upgradeTimer += Time.deltaTime;
                    if (_upgradeTimer >= 1f)
                    {
                        _upgradeTimer = 0;
                        foreach (var done in Commands.FinishUpgrades()) _hud.Toast($"{EquipmentRules.Item(done.Id).Name} upgraded to tier {done.Tier}.", Hud.Gold, 3f);
                    }
                    if (_s.Remaining <= 0 && !_busy) ShowShiftEnd();
                }
                _saveTimer += Time.deltaTime;
                if (_s.Revision != _savedRevision || _saveTimer > 5f) Save();
            }
            SyncCars();
            SyncTickets();
            UpdateDrivers();
            if (!_busy && _stow == null) _bootman.Pose(0, 0, 0, 0, 0, Time.deltaTime);
            _van.ShowReady(Mathf.Clamp(PatrolEngine.Stats(_s).Ready + _awaitingPickup - _notYetStowed, 0, Rules.Capacity));
            if (_mode == Mode.Playing) { UpdateHud(); UpdateChips(); _menus.Tick(); SyncToolbar(); _hud.SetTravelAvailable(Commands.LotRows().Count(r => r.unlocked) > 1); }
        }
        PatrolCamera _patrolCam;
        float _upgradeTimer;
        /// <summary>Real wall-clock time for upgrade and energy-drink timers (never the pausable game clock).</summary>
        GameMenus _menus;

        // ---------------------------------------------------------------- lots and travel

        LotGeometry _geo = LotGeometry.Front; Transform _lotRoot; string _shownArea = FrontLot.AreaId;
        public LotGeometry Geometry => _geo;
        public string ShownArea => _shownArea;
        /// <summary>Jobs drawn on the current lot. The secret limo has no model yet and is skipped.</summary>
        IEnumerable<Job> LotJobs() => _s.JobsIn(_s.Area).Where(j => j.SlotId != Secret.LimoId);
        bool ArrivalHere => string.IsNullOrEmpty(_s.Arrival.Area) || _s.Arrival.Area == _s.Area;

        /// <summary>Builds the 3D view of a lot (destroying the previous one) and moves the hatchback, Bootman and the
        /// camera limits there. Car and driver views are rebuilt from the state by SyncCars/UpdateDrivers.</summary>
        void ShowLot(string area)
        {
            area = string.IsNullOrEmpty(area) ? FrontLot.AreaId : area;
            _geo = LotGeometry.For(area);
            if (_lotRoot == null || area != _shownArea)
            {
                if (_lotRoot != null) Destroy(_lotRoot.gameObject);
                _lotRoot = LotScenes.Build(area, _world);
            }
            _shownArea = area;
            _van.PlaceAt(_geo);
            if (_patrolCam != null) _patrolCam.Geometry = _geo;
            ClearPresentation();
        }

        bool _toolbarHiddenForSheet;
        /// <summary>The menu toolbar steps aside while the vehicle/driver sheet is open (it would cover the sheet).</summary>
        void SyncToolbar()
        {
            bool sheet = _hud.SheetVisible;
            if (sheet == _toolbarHiddenForSheet) return;
            _toolbarHiddenForSheet = sheet; if (!_hud.OverlayVisible) _menus.SetVisible(!sheet);
        }

        // ---------------------------------------------------------------- Alex's own patrol (rules in AlexPatrol)

        /// <summary>Cars Alex must leave alone this frame: the one Bootman is working on or has selected, and moving cars.</summary>
        List<string> AlexBlockedSlots()
        {
            var ids = new List<string>();
            if (_busyId != null) ids.Add(_busyId);
            if (_selected != null) ids.Add(_selected);
            foreach (var job in LotJobs()) if (_animating.Contains(job.Vehicle.Serial)) ids.Add(job.SlotId);
            return ids;
        }

        void AlexToast(AlexPatrolEvent e)
        {
            string where = e.Area == _s.Area ? "" : $" in the {Areas.Get(e.Area)?.Name ?? e.Area}";
            string car = _s.Job(e.SlotId) is Job j ? VehicleLooks.Describe(j.Vehicle) : "a car";
            string text = e.Type switch
            {
                "installed" => $"Alex booted the {car}{where}.",
                "collected" => $"Alex collected from the {car} driver{where}.",
                "handoff" => $"Alex needs you at the {car}{where}.",
                _ => null,
            };
            if (text != null) _hud.Toast(text, e.Type == "handoff" ? Hud.Gold : Hud.Cream, 3f);
        }

        /// <summary>Why Bootman can't drive off right now, or null.</summary>
        string TravelBlockedReason()
        {
            if (_mode != Mode.Playing || _mini != null) return "Not on patrol.";
            if (_busy || _stow != null) return "Finish the job in hand first.";
            if (_animating.Count > 0) return "Wait for the cars to finish moving.";
            if (_s.Arrival.Active && ArrivalHere) return "A car is pulling in.";
            return null;
        }

        void ShowTravelPicker()
        {
            if (Blocked) return;
            var blocked = TravelBlockedReason();
            if (blocked != null) { _hud.Toast(blocked, Hud.Cream, 2.5f); return; }
            var buttons = new List<SheetButton>();
            foreach (var (area, unlocked, here) in Commands.LotRows())
            {
                if (here || !unlocked) continue;
                var id = area.Id;
                buttons.Add(new SheetButton { Label = area.Name.ToUpperInvariant(), Style = ButtonStyle.Primary, OnClick = () => { _hud.HideOverlay(); TravelTo(id); } });
            }
            buttons.Add(new SheetButton { Label = "STAY HERE", Style = ButtonStyle.Secondary, OnClick = _hud.HideOverlay });
            var hereDef = Areas.Get(_s.Area);
            _hud.ShowChoices("Drive to another lot", buttons.Count > 1
                ? $"You're at the {hereDef?.Name ?? _s.Area}. Waiting drivers stay put until you come back."
                : "Unlock another lot in the shop first.", buttons.ToArray());
        }

        /// <summary>Drives Bootman to another unlocked lot (the rules decide arrivals); false when blocked or refused.</summary>
        public bool TravelTo(string area)
        {
            if (TravelBlockedReason() != null || Blocked) return false;
            var r = Commands.VisitLot(area);
            if (!r.Changed) { if (r.Reason == "locked") _hud.Toast("That lot isn't unlocked yet.", Hud.Cream, 2.5f); return false; }
            _selected = null; _selectRing.SetActive(false); _hud.HideSheet();
            ShowLot(_s.Area);
            _patrolCam?.EnterPatrol(_bootman.transform.position); _patrolCam?.ShowOverview();
            _hud.ClearToasts();
            foreach (var id in r.Arrivals ?? new List<string>()) { var j = _s.Job(id); if (j != null) _refillDriveIn.Add(j.Vehicle.Serial); }
            _refillStagger = 0;
            _hud.Toast($"Arrived at the {Areas.Get(area)?.Detail ?? area}.", Hud.Cream, 1.8f); // short, so the roof signs read
            return true;
        }

        /// <summary>Bootman wears the shirt colour bought in the shop (navy by default; cap and polo change together).</summary>
        // Shirt colour and any Santa Patrol costume pieces marked as worn (Chris approved showing them on the lot, 2026-12-09)
        void ApplyUniform() { if (_bootman != null && _s != null) _bootman.SetLook(_s.Shop?.Uniform ?? "navy", _s.Shop?.Holiday?.Equipped); }
        /// <summary>A modal is up (sheet overlay or menu screen): no taps, camera gestures or patrol tick.</summary>
        bool Blocked => _hud.OverlayVisible || (_menus != null && _menus.IsOpen);
        public GameMenus Menus => _menus;

        static long NowMs => System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Work camera (as in the web game's work-camera.js): the patrol camera follows Bootman, and while he installs or
        // removes boots it swings in to the driver's side of that car so both clamps are readable (see PatrolCamera).
        void UpdateWorkCamera()
        {
            bool framing = !_busy && _stow == null && _testFrameId != null; bool working = _busy || _stow != null || framing;
            _patrolCam.WorkCarOnly = framing;
            var slot = _busy && _busyId != null ? Lots.Get(_busyId) : _testFrameId != null ? Lots.Get(_testFrameId) : null;
            if (slot != null)
            {
                var o = LotPaths.Left(slot.HeadingDeg); var f = LotPaths.Forward(slot.HeadingDeg);
                _patrolCam.SetWork(_world.TransformPoint(Shapes.V(LotPaths.Center(slot))), _world.TransformDirection(new Vector3(o.X, 0, o.Z)), _world.TransformDirection(new Vector3(f.X, 0, f.Z)), 1.9f);
            }
            else _patrolCam.ClearWork();
            var sel = _selected != null ? Lots.Get(_selected) : null;
            _patrolCam.SetSelection(sel != null ? _world.TransformPoint(Shapes.V(LotPaths.Center(sel))) : (Vector3?)null);
            _patrolCam.Tick(Time.unscaledDeltaTime, _bootman.transform.position, working);
        }

        // ---------------------------------------------------------------- mini game: Red Door Beer Pong

        /// <summary>Pauses the patrol (Time.timeScale = 0 freezes the shift clock, removal calls, arrivals and any
        /// install/removal animation) and opens the tavern. Closing it restores everything exactly as it was.</summary>
        void OpenBeerPong() => OpenMiniGame(host => BeerPongDirector.Open(transform, TavernOrigin, host));
        void OpenDerby() => OpenMiniGame(host => DerbyDirector.Open(transform, BallparkOrigin, host));

        /// <summary>Opens a town mini game. It holds a TimeScalePauseService token from Begin until it exits, so the
        /// patrol is frozen meanwhile and resumes exactly as it was.</summary>
        void OpenMiniGame(System.Func<IMiniGameHost, MonoBehaviour> open)
        {
            if (_mini != null || _mode != Mode.Playing || Blocked) return;
            Save(); _selected = null; _selectRing.SetActive(false); _hud.HideSheet();
            _cam.enabled = false; _sun.enabled = false; _hud.SetVisible(false); _menus.SetVisible(false);
            _mini = open(new PatrolMiniGameHost(this));
        }

        /// <summary>IMiniGameHost the patrol gives to a mini game: shared pause, device records, single exit.</summary>
        sealed class PatrolMiniGameHost : IMiniGameHost, IPongRecordHost
        {
            readonly PatrolDirector _p; readonly BeerPongLocalHost _records = new BeerPongLocalHost(null, false, BeerPongDirector.RecordsDirOverride);
            public PatrolMiniGameHost(PatrolDirector p) { _p = p; }
            public IPauseService Pause => TimeScalePauseService.Instance;
            public int BestScore(string gameId) => _records.BestScore(gameId);
            public int TimesPlayed(string gameId) => _records.TimesPlayed(gameId);
            public bool Record(MiniGameResult result) => _records.Record(result);
            public void Exit(MiniGameResult result) => _p.CloseMiniGame(result);
            public PongRound PongBest => _records.PongBest;
            public int PongPlayed => _records.PongPlayed;
            public bool RecordPong(PongGame game) => _records.RecordPong(game);
        }

        void CloseMiniGame(MiniGameResult result)
        {
            if (_mini == null) return;
            Destroy(_mini.gameObject); _mini = null; // releases its pause token; timeScale returns to normal
            _cam.enabled = true; _sun.enabled = true; _hud.SetVisible(true); _menus.SetVisible(true);
            var summary = result != null && result.Outcome == MiniGameOutcome.Finished && !string.IsNullOrEmpty(result.Summary) ? result.Summary + ". " : "";
            _hud.Toast(summary + "Back on patrol. Nothing moved while you were away.", Hud.Cream, 3f);
        }

        void OnDestroy() { if (_mini != null) TimeScalePauseService.Instance.ResetAll(); }

        void ShowShiftEnd()
        {
            _menus.SetVisible(false);
            _hud.ShowOverlay("Shift complete",
                $"Paid collections: {_s.Paid} · Credits: {Rules.FormatCredits(_s.Credits)}. Booted cars keep their boots and calls until your next shift.",
                new SheetButton { Label = "START NEXT SHIFT", Style = ButtonStyle.Gold, OnClick = () => { PatrolEngine.StartShift(_s); _s.Revision++; Save(); _hud.HideOverlay(); _menus.SetVisible(true); } },
                new SheetButton { Label = "BACK TO TITLE", Style = ButtonStyle.Secondary, OnClick = () => { _hud.HideOverlay(); Save(); ShowLanding(true, null); } });
        }

        // ---------------------------------------------------------------- vehicles

        VehicleView EnsureCar(Vehicle v, string slotId)
        {
            if (_cars.TryGetValue(v.Serial, out var view) && view) return view;
            view = VehicleView.Build(_carsRoot, v, slotId); _cars[v.Serial] = view; return view;
        }

        void SyncCars()
        {
            var live = new HashSet<int>();
            foreach (var job in LotJobs())
            {
                if (job.Status == JobStatus.Vacant) continue;
                live.Add(job.Vehicle.Serial);
                var slot = Lots.Get(job.SlotId);
                bool isNew = !_cars.ContainsKey(job.Vehicle.Serial);
                var view = EnsureCar(job.Vehicle, job.SlotId);
                if (isNew && _mode == Mode.Playing && _refillDriveIn.Remove(job.Vehicle.Serial)) { StartCoroutine(DriveIn(view, slot, _refillStagger)); _refillStagger += .7f; continue; }
                if (_animating.Contains(job.Vehicle.Serial)) continue;
                view.Place(LotPaths.Center(slot), slot.HeadingDeg);
                view.SetClamps(job.Status == JobStatus.Booted, job.Status == JobStatus.Booted);
            }
            if (_s.Arrival.Active && ArrivalHere)
            {
                var a = _s.Arrival; var slot = Lots.Get(a.SlotId); live.Add(a.Vehicle.Serial);
                var view = EnsureCar(a.Vehicle, a.SlotId); view.SetClamps(false, false);
                var path = LotPaths.DriveIn(slot);
                float t = Mathf.SmoothStep(0, 1, a.Elapsed / Rules.DriveInSeconds);
                var p = LotPaths.Sample(path, t, out var dir);
                view.transform.localPosition = Shapes.V(p);
                if (t < .985f) view.transform.localRotation = Quaternion.LookRotation(new Vector3(dir.X, 0, dir.Z));
                else view.Place(LotPaths.Center(slot), slot.HeadingDeg);
            }
            foreach (var serial in _cars.Keys.ToList())
                if (!live.Contains(serial) && !_animating.Contains(serial)) { if (_cars[serial]) Destroy(_cars[serial].gameObject); _cars.Remove(serial); }
            _refillStagger = Mathf.Max(0, _refillStagger - Time.deltaTime);
        }
        readonly HashSet<int> _refillDriveIn = new HashSet<int>(); float _refillStagger;

        IEnumerator DriveIn(VehicleView view, SlotDef slot, float delay)
        {
            _animating.Add(view.Serial);
            var path = LotPaths.DriveIn(slot); float dur = Mathf.Max(3.5f, LotPaths.Length(path) / 9f);
            view.transform.localPosition = Shapes.V(path[0]);
            yield return new WaitForSeconds(delay);
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                var p = LotPaths.Sample(path, Mathf.SmoothStep(0, 1, t / dur), out var dir);
                view.transform.localPosition = Shapes.V(p); view.transform.localRotation = Quaternion.LookRotation(new Vector3(dir.X, 0, dir.Z));
                yield return null;
            }
            view.Place(LotPaths.Center(slot), slot.HeadingDeg);
            _animating.Remove(view.Serial);
        }

        IEnumerator DriveOut(VehicleView view, SlotDef slot)
        {
            _animating.Add(view.Serial);
            var path = LotPaths.DriveOut(slot); float dur = Mathf.Max(3f, LotPaths.Length(path) / 9f);
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(0, 1, t / dur);
                var p = LotPaths.Sample(path, k, out var dir);
                view.transform.localPosition = Shapes.V(p);
                // first leg is a reverse out of the bay: keep the nose pointing into the bay
                bool reversing = (p - path[0]).Length < (path[1] - path[0]).Length - .05f;
                var look = new Vector3(dir.X, 0, dir.Z) * (reversing ? -1 : 1);
                view.transform.localRotation = Quaternion.Slerp(view.transform.localRotation, Quaternion.LookRotation(look), .15f);
                yield return null;
            }
            _animating.Remove(view.Serial);
            _cars.Remove(view.Serial); Destroy(view.gameObject);
        }

        // ---------------------------------------------------------------- drivers

        void UpdateDrivers()
        {
            foreach (var job in LotJobs())
            {
                bool wants = job.Status == JobStatus.Booted && job.Wait <= 0 && job.Customer.Present;
                if (wants && !_drivers.ContainsKey(job.SlotId))
                {
                    var slot = Lots.Get(job.SlotId);
                    var door = _geo.DriverDoor;
                    var shirts = new[] { "#7a4b8c", "#b5523b", "#3a7d6b", "#c99a2e", "#4f6fae", "#8c3b52" };
                    var v = PersonView.Build(_world, PersonView.Look.Driver, Mats.Hex(shirts[job.Customer.Number % shirts.Length]));
                    var path = _geo.DriverWalk(LotPaths.DriverWaitPoint(slot, job.Vehicle.Type));
                    v.transform.localPosition = Shapes.V(door);
                    _drivers[job.SlotId] = new Driver { View = v, Path = path, T = 0, Serial = job.Vehicle.Serial };
                }
            }
            foreach (var kv in _drivers.ToList())
            {
                var d = kv.Value; if (d.View == null) { _drivers.Remove(kv.Key); continue; }
                var job = _s.Job(kv.Key);
                bool stillWaiting = job.Status == JobStatus.Booted && job.Vehicle.Serial == d.Serial;
                if (!stillWaiting && !_animating.Contains(d.Serial)) { Destroy(d.View.gameObject); _drivers.Remove(kv.Key); continue; }
                float len = Mathf.Max(.01f, LotPaths.Length(d.Path));
                float speed = d.T < 1 ? DriverWalkMps : 0;
                d.T = Mathf.Min(1, d.T + Time.deltaTime * DriverWalkMps / len);
                var p = LotPaths.Sample(d.Path, d.T, out var dir);
                d.View.transform.localPosition = Shapes.V(p);
                if (d.T < 1) d.View.Face(new Vector3(dir.X, 0, dir.Z));
                else if (_cars.TryGetValue(d.Serial, out var car) && car) d.View.Face(_bootman.transform.position - d.View.transform.position);
                d.View.Pose(speed, 0, 0, 0, 0, Time.deltaTime);
            }
        }

        // ---------------------------------------------------------------- input / selection

        // ---------------------------------------------------------------- found scratch tickets

        /// <summary>False (default): a picked-up ticket opens the scratch-card screen (GameMenus, MenuScreen.Scratch).
        /// True: it is revealed at once and its prize shown as a toast (tests, or a build without the screen).</summary>
        public bool AutoRevealTickets = false;
        readonly Dictionary<int, GameObject> _tickets = new Dictionary<int, GameObject>();

        /// <summary>Shows a TicketView for every drop in the lot being shown.</summary>
        void SyncTickets()
        {
            var here = _mode == Mode.Playing ? Commands.TicketsOnGround : new List<TicketDrop>();
            foreach (var drop in here)
            {
                if (_tickets.TryGetValue(drop.Id, out var go) && go) continue;
                _tickets[drop.Id] = TicketView.Build(_carsRoot, drop); // hovering ticket over a pulsing ring (art/UI)
            }
            foreach (var id in _tickets.Keys.ToList())
                if (!here.Any(d => d.Id == id)) { if (_tickets[id]) Destroy(_tickets[id]); _tickets.Remove(id); }
        }

        void PickUpTicket(int dropId)
        {
            var picked = Commands.TicketPickup(dropId);
            if (!picked.Ok) return;
            _hud.Toast("You found a scratch ticket!", Hud.Gold, 2.4f);
            if (!AutoRevealTickets) { _menus.Open(Bootman.Game.Ui.MenuScreen.Scratch); return; } // the player scratches it on the card screen
            for (int guard = 0; guard < 50 && Commands.ScratchWaiting > 0; guard++)
            {
                if (Commands.ScratchTicket.Revealed && !Commands.ScratchOpenNext().Ok) break;
                var r = Commands.ScratchRevealAll(); if (!r.Ok) break;
                if (r.HolidayPrize != null) _hud.Toast(r.NewParts.Count > 0 ? $"Scratch ticket #{r.Number}: {Holiday.Prize(r.HolidayPrize).Name}!" : $"Scratch ticket #{r.Number}: a {Holiday.Prize(r.HolidayPrize).Name} you already own.", Hud.Gold, 3.2f);
                else if (r.Credits > 0) _hud.Toast($"Scratch ticket #{r.Number}: +{Rules.FormatCredits(r.Credits)} credits!", Hud.Green, 3f);
                else _hud.Toast($"Scratch ticket #{r.Number}: no prize this time.", Hud.Cream, 2.6f);
            }
        }

        /// <summary>Test hook: picks up the first ticket lying in the current lot. False when there is none.</summary>
        public bool TestPickUpTicket() { var d = Commands.TicketsOnGround.FirstOrDefault(); if (d == null) return false; PickUpTicket(d.Id); return true; }
        public int TestTicketMarkers => _tickets.Count(t => t.Value);

        void OnWorldTapped(Vector2 screen)
        {
            if (_mode != Mode.Playing || Blocked) return;
            var ray = _cam.ScreenPointToRay(screen);
            if (Physics.Raycast(ray, out var hit, 500f))
            {
                var ticket = hit.collider.GetComponentInParent<TicketMarker>();
                if (ticket != null) { if (!_busy) PickUpTicket(ticket.DropId); return; }
                var view = hit.collider.GetComponentInParent<VehicleView>();
                if (view != null && view.SlotId != "van")
                {
                    var job = _s.Job(view.SlotId);
                    if (job != null && job.Status != JobStatus.Vacant && job.Vehicle.Serial == view.Serial && (!_animating.Contains(view.Serial) || _busyId == view.SlotId))
                    { _selected = view.SlotId; return; }
                }
            }
            _selected = null;
        }
        string _busyId;

        // ---------------------------------------------------------------- HUD

        void UpdateHud()
        {
            var st = PatrolEngine.Stats(_s);
            _hud.SetStats(_s.Credits, st.Ready, _s.Paid, _s.Level, _s.Remaining);

            if (_s.Arrival.Active && ArrivalHere) _hud.SetFooter("A car is pulling in…", null, null);
            else if (PatrolEngine.CanStartPatrolRound(_s) && !_busy) _hud.SetFooter(null, "NEXT PATROL ROUND", StartPatrolRound);
            else if (PatrolEngine.TrafficEligible(_s)) _hud.SetFooter($"Next car in {Mathf.CeilToInt(PatrolEngine.SecondsUntilArrival(_s))}s", null, null);
            else if (st.Calls > 0) _hud.SetFooter($"{st.Calls} removal call{(st.Calls == 1 ? "" : "s")} waiting", null, null);
            else _hud.SetFooter(null, null, null);

            var job = _selected != null ? _s.Job(_selected) : null;
            if (job == null || job.Status == JobStatus.Vacant) { if (_selected != null && !_busy) _selected = null; _hud.HideSheet(); _selectRing.SetActive(false); return; }
            var slot = Lots.Get(job.SlotId);
            _selectRing.SetActive(true);
            _selectRing.transform.localPosition = new Vector3(slot.X, .03f, slot.Z);
            var dims = VehicleDims.For(job.Vehicle.Type);
            _selectRing.transform.localScale = new Vector3(dims.Length + 1f, .01f, dims.Length + 1f);
            _hud.SetSheet(BuildSheet(job, slot));
        }

        SheetModel BuildSheet(Job job, SlotDef slot)
        {
            var profile = PatrolEngine.Profile(job);
            var name = VehicleLooks.Describe(job.Vehicle);
            string where = slot.InFireLane ? "Fire lane" : $"Bay {slot.Bay}";
            var m = new SheetModel { Title = name };
            string busyNote = _busy ? "Bootman is finishing another job." : null;
            if (job.Status == JobStatus.Parked && !job.Inspected)
            {
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:new:{_busy}";
                m.Subtitle = $"{where} · not inspected";
                m.Note = "Check the evidence before deciding. Never boot without a verified violation.";
                m.Buttons.Add(new SheetButton { Label = "INSPECT VEHICLE", Style = ButtonStyle.Secondary, OnClick = () => DoInspect(job.SlotId) });
            }
            else if (job.Status == JobStatus.Parked)
            {
                bool can = PatrolEngine.CanInstall(_s, job.SlotId, out var why) && !_busy;
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:inspected:{can}:{_busy}";
                m.Subtitle = $"{where} · inspected";
                m.Headline = profile.Eligible ? "VIOLATION · " + profile.Reason : profile.Reason;
                m.HeadlineTone = profile.Eligible ? Tone.Bad : job.Vehicle.CaseId == "unknown" ? Tone.Unknown : Tone.Good;
                m.Checks.AddRange(profile.Checks);
                m.Note = profile.Note + (profile.Eligible ? "" : " Enforcement is disabled for this vehicle.");
                if (profile.Eligible)
                {
                    m.Art = "Art/clamp-closeup"; m.ArtHeight = 110;
                    if (!can) m.Note = busyNote ?? why;
                    m.Buttons.Add(new SheetButton { Label = "INSTALL 2 DRIVER-SIDE BOOTS", Enabled = can, Style = ButtonStyle.Danger, OnClick = () => DoInstall(job.SlotId) });
                }
                else m.Buttons.Add(new SheetButton { Label = "LEAVE VEHICLE", Style = ButtonStyle.Secondary, OnClick = () => _selected = null });
            }
            else if (job.Wait > 0)
            {
                int secs = Mathf.CeilToInt(job.Wait);
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:wait:{secs}";
                m.Subtitle = $"{where} · booted";
                m.Headline = $"Removal call in {secs}s"; m.HeadlineTone = Tone.Neutral;
                m.Note = "Both driver-side boots are on. The driver will call when they come back.";
                m.Art = "Art/sedan-two-clamps"; m.ArtHeight = 100;
            }
            else if (job.Customer.CrashCase && job.Customer.CrashStage != CrashStage.Ready && !job.Customer.NeedsGreeting)
            {
                bool crashed = job.Customer.CrashStage == CrashStage.Crashed;
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:crash:{crashed}:{_busy}";
                m.Subtitle = $"{where} · crash";
                m.Headline = crashed ? "The car hit the wall" : "The driver is trying to leave booted!"; m.HeadlineTone = Tone.Bad;
                m.Note = busyNote ?? "Both boots are damaged. Assess the damage before collecting the 15-credit repair and removal fee.";
                m.Buttons.Add(new SheetButton { Label = "ASSESS THE DAMAGE", Enabled = !_busy, Style = ButtonStyle.Danger, OnClick = () => DoCrash(job.SlotId) });
            }
            else if (job.Customer.NeedsGreeting)
            {
                var c = job.Customer; bool late = c.LateQuipIndex >= 0 && !c.LateRemarkDone;
                var quip = late ? Dialogue.WaitingQuips[c.LateQuipIndex] : c.QuipIndex >= 0 ? Dialogue.DriverQuips[c.QuipIndex] : null;
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:greet:{c.LateQuipIndex}:{_busy}";
                m.Subtitle = $"{where} · driver needs a word";
                m.Headline = late ? "Driver has been waiting" : "Driver is upset"; m.HeadlineTone = Tone.Unknown;
                m.Quote = quip?.Line; m.QuoteBy = "Driver";
                m.Buttons.Add(new SheetButton { Label = "LISTEN & RESPOND", Style = ButtonStyle.Secondary, OnClick = () => DoGreet(job.SlotId, quip) });
            }
            else if (Appeals.Pending(job.Customer))
            {
                // The customer asks for a break (appeals.js). Bootman's choice sets the fee; both boots return either way.
                var a = job.Customer.Appeal; var story = Appeals.Get(a.Id); string id = job.SlotId;
                m.Key = $"{id}:{job.Vehicle.Serial}:appeal:{a.Stage}:{_busy}";
                m.Subtitle = story.Eyebrow; m.Quote = story.Lines[0].Text; m.QuoteBy = "Driver";
                m.Headline = a.Stage == AppealStage.Question ? "Give this driver a break?" : "How would you like to help?"; m.HeadlineTone = Tone.Neutral;
                m.Note = string.Join("\n", story.Lines.Skip(1).Select(l => l.Speaker + ": “" + l.Text + "”"));
                if (a.Stage == AppealStage.Question)
                {
                    m.Buttons.Add(new SheetButton { Label = "YES · OFFER A BREAK", Style = ButtonStyle.Primary, OnClick = () => { if (Appeals.Answer(_s, id, true)) Save(); } });
                    m.Buttons.Add(new SheetButton { Label = "NO · CHARGE 7.5 CREDITS", Style = ButtonStyle.Secondary, OnClick = () => { if (Appeals.Answer(_s, id, false)) Save(); } });
                }
                else
                {
                    m.Buttons.Add(new SheetButton { Label = "CHARGE 3 CREDITS", Style = ButtonStyle.Primary, OnClick = () => { if (Appeals.ChooseRelief(_s, id, Relief.Discount)) Save(); } });
                    m.Buttons.Add(new SheetButton { Label = "REMOVE FOR FREE", Style = ButtonStyle.Gold, OnClick = () => { if (Appeals.ChooseRelief(_s, id, Relief.Free)) Save(); } });
                    m.Buttons.Add(new SheetButton { Label = "CHARGE THE NORMAL 7.5 CREDITS", Style = ButtonStyle.Secondary, OnClick = () => { if (Appeals.Answer(_s, id, false)) Save(); } });
                }
            }
            else
            {
                var c = job.Customer; var quip = c.PatientQuipIndex >= 0 ? Dialogue.PatientQuips[c.PatientQuipIndex] : null;
                int fee = PatrolEngine.RemovalFee(_s, job.SlotId);
                bool can = PatrolEngine.CanCollect(_s, job.SlotId) && !_busy;
                m.Key = $"{job.SlotId}:{job.Vehicle.Serial}:collect:{can}";
                m.Subtitle = "Driver ready to pay";
                m.Quote = quip?.Line; m.QuoteBy = quip != null ? "Driver" : null;
                m.Note = quip?.Reply != null ? "Bootman: “" + quip.Reply + "”" : busyNote;
                if (c.CrashCase) m.Note = busyNote ?? "The driver owes 15 credits for boot repair and removal.";
                if (c.Appeal.Present) m.Note = fee == 0 ? "Bootman waived the fee." : fee < Rules.Payment ? "Bootman offered a 3-credit removal." : "Bootman kept the normal 7.5-credit fee.";
                m.Buttons.Add(new SheetButton { Label = fee == 0 ? "REMOVE BOTH BOOTS FOR FREE" : $"COLLECT {Rules.FormatCredits(fee)} & REMOVE BOTH", Enabled = can, Style = ButtonStyle.Primary, OnClick = () => DoCollect(job.SlotId) });
            }
            return m;
        }

        void UpdateChips()
        {
            var chips = new List<(Vector2, string, Color)>();
            foreach (var job in LotJobs())
            {
                if (job.Status == JobStatus.Vacant || !_cars.TryGetValue(job.Vehicle.Serial, out var view) || !view) continue;
                if (_animating.Contains(job.Vehicle.Serial) && _busyId != job.SlotId) continue;
                if (job.SlotId == _selected && _hud.SheetVisible) continue; // the sheet already says it
                string text = null; Color c = Hud.Cream;
                if (job.Status == JobStatus.Booted) { if (job.Wait > 0) { text = $"Booted · {Mathf.CeilToInt(job.Wait)}s"; c = Hud.Gold; } else { text = job.Customer.NeedsGreeting ? "Driver upset" : job.Customer.CrashCase && job.Customer.CrashStage != CrashStage.Ready ? "Crash!" : "Driver ready"; c = Hud.Cream; } }
                else if (job.Inspected) { var p = PatrolEngine.Profile(job); text = p.Eligible ? "Violation" : "Leave it"; c = p.Eligible ? Mats.Hex("#ff8a7f") : Mats.Hex("#7fe09a"); }
                if (text == null) continue;
                var sp = _cam.WorldToScreenPoint(view.transform.position + Vector3.up * (view.Dims.Height + .9f));
                if (sp.z > 0) chips.Add((new Vector2(sp.x, sp.y), text, c));
            }
            _hud.SetChips(chips);
        }

        // ---------------------------------------------------------------- actions (commit first, then animate)

        void DoInspect(string id)
        {
            if (!PatrolEngine.Inspect(_s, id)) return;
            Save();
        }

        void DoGreet(string id, Quip quip)
        {
            if (!PatrolEngine.Greet(_s, id)) return;
            Save();
            if (quip?.Reply != null) _hud.Toast("Bootman: “" + quip.Reply + "”", Hud.Cream, 3.5f);
        }

        void StartPatrolRound()
        {
            var arrivals = PatrolEngine.NextPatrolRound(_s, _rng);
            if (arrivals.Count == 0) return;
            foreach (var id in arrivals) _refillDriveIn.Add(_s.Job(id).Vehicle.Serial);
            _refillStagger = 0; Save();
            _hud.Toast($"{arrivals.Count} car{(arrivals.Count == 1 ? "" : "s")} pulling in.");
        }

        void DoInstall(string id)
        {
            if (_busy) return;
            var job = _s.Job(id); var vehicle = job.Vehicle.Clone();
            var speed = ShopRules.Speed(_s, SpeedKind.Installation); // read before the commit uses up an energy-boost job
            if (!PatrolEngine.Install(_s, id, "install-" + vehicle.Serial, DailyBoots.Key(System.DateTime.Now))) return;
            Save(); // committed: two boots have left stock
            StartCoroutine(InstallRoutine(id, vehicle, speed));
        }

        void DoCollect(string id)
        {
            if (_busy) return;
            var job = _s.Job(id); var vehicle = job.Vehicle.Clone();
            // One removal call in four comes with a story: it has to be answered before the fee is taken.
            if (Appeals.Prepare(_s, id, _rng)) { Save(); if (Appeals.Pending(job.Customer)) return; }
            var speed = ShopRules.Speed(_s, SpeedKind.Collection);
            int levelBefore = _s.Level;
            if (!PatrolEngine.Collect(_s, id, _rng, "collect-" + vehicle.Serial)) return;
            Save(); // committed: one payment, both boots returned to stock
            var lc = _s.LastCollection;
            if (lc.Free) _hud.Toast("Fee waived. Both boots are coming off.", Hud.Cream, 2.6f);
            else _hud.Toast($"CHA-CHING!  +{Rules.FormatCredits(lc.Fee)} credits", Hud.Gold, 2.6f);
            if (lc.Tip > 0) _hud.Toast($"Tip! +{Rules.FormatCredits(lc.Tip)} credits", Hud.Green, 3f);
            if (lc.JokeIndex >= 0) _hud.Toast("Bootman: “" + Jokes.Lines[lc.JokeIndex] + "”", Hud.Cream, 3.5f);
            if (lc.UpgradeTip > 0) _hud.Toast($"Bonus tip! +{Rules.FormatCredits(lc.UpgradeTip)} credits", Hud.Green, 3f);
            if (_s.Level > levelBefore) _hud.Toast($"Level {_s.Level} reached!", Hud.Gold, 3.5f);
            StartCoroutine(RemovalRoutine(id, vehicle, speed));
        }

        /// <summary>Crash event (every 20th customer). The rule stages are committed and saved as they happen, so closing
        /// the app mid-scene resumes from the committed stage. First-pass presentation: Bootman walks over and the
        /// incident is narrated from the source timeline; the car driving into the wall and the jack are not animated yet.</summary>
        void DoCrash(string id)
        {
            if (_busy) return;
            var job = _s.Job(id); if (job == null || !job.Customer.CrashCase) return;
            bool already = job.Customer.CrashStage == CrashStage.Crashed;
            if (!already) { if (!PatrolEngine.RecordCrash(_s, id)) return; Save(); }
            StartCoroutine(CrashRoutine(id, job.Vehicle.Clone(), already));
        }

        IEnumerator CrashRoutine(string id, Vehicle vehicle, bool alreadyCrashed)
        {
            _busy = true; _busyId = id; CancelStow();
            var slot = Lots.Get(id);
            var stand = LotPaths.KneelPoint(slot, vehicle.Type, true);
            var path = _geo.Walk(BootmanPos, stand); float approach = CrashTimelines.ApproachSeconds(LotPaths.Length(path));
            var toCar = LotPaths.Left(slot.HeadingDeg) * -1f; string stage = null;
            for (float t = 0; ; t += Time.deltaTime)
            {
                var f = CrashTimelines.Incident(t, alreadyCrashed, approach);
                if (f.Stage != stage) { stage = f.Stage; _hud.Toast(f.Message, f.Stage == "impact" ? Hud.Gold : Hud.Cream, 2.6f); }
                if (f.Stage == "approach") { var p = LotPaths.Sample(path, f.Progress, out var d); MoveBootman(p, d, WalkMps, 0, 0, 0, 0); }
                else if (f.Stage == "shock" || f.Stage == "ready") MoveBootman(stand, toCar, 0, 0, 0, 0, 0);
                if (f.Complete) break;
                yield return null;
            }
            if (PatrolEngine.AcknowledgeCrash(_s, id)) Save();
            _busy = false; _busyId = null;
        }

        // ---------------------------------------------------------------- animation routines

        P2 BootmanPos => new P2(_bootman.transform.localPosition.x, _bootman.transform.localPosition.z);

        void MoveBootman(P2 p, P2 dir, float speed, float kneel, float reach, float carry, float pickup)
        {
            _bootman.transform.localPosition = Shapes.V(p);
            if (dir.Length > .001f) _bootman.Face(new Vector3(dir.X, 0, dir.Z));
            _bootman.Pose(speed, kneel, reach, carry, pickup, Time.deltaTime);
        }

        void CancelStow() { if (_stow != null) { StopCoroutine(_stow); _stow = null; } _notYetStowed = 0; DropHandClamps(); }

        void HoldClamps(int count)
        {
            while (_handClamps.Count < 2)
            {
                var hand = _handClamps.Count == 0 ? _bootman.HandL : _bootman.HandR;
                var c = ClampView.Build(hand, .3f); c.transform.localScale = Vector3.one * .75f; c.transform.localPosition = new Vector3(0, -.22f, .05f); c.transform.localEulerAngles = new Vector3(0, 90, 0);
                _handClamps.Add(c);
            }
            for (int i = 0; i < _handClamps.Count; i++) _handClamps[i].SetActive(i < count);
        }
        void DropHandClamps() { foreach (var c in _handClamps) if (c) Destroy(c); _handClamps.Clear(); }

        IEnumerator InstallRoutine(string id, Vehicle vehicle, SpeedProfile speed)
        {
            _busy = true; _busyId = id; CancelStow(); _awaitingPickup = 2;
            var slot = Lots.Get(id); var view = EnsureCar(vehicle, id); _animating.Add(vehicle.Serial);
            view.Place(LotPaths.Center(slot), slot.HeadingDeg); view.SetClamps(false, false);
            var van = _geo.VanTrunkStand; var front = LotPaths.KneelPoint(slot, vehicle.Type, true); var rear = LotPaths.KneelPoint(slot, vehicle.Type, false);
            var pVan = _geo.Walk(BootmanPos, van); var pCar = _geo.Walk(van, front); var pRear = _geo.Walk(front, rear);
            // Source timing structure (installation.js) with walking legs at a steady 3.3 m/s for this larger lot.
            var timing = new WorkTiming { WalkVan = Mathf.Max(.6f, LotPaths.Length(pVan) / WalkMps), WalkCar = Mathf.Max(1.1f, LotPaths.Length(pCar) / WalkMps), RearWalk = Mathf.Max(1.05f, LotPaths.Length(pRear) / WalkMps), WalkSpeed = 1, WorkSpeed = 1 };
            timing = ShopRules.Apply(timing, speed); // shoes, toolkit, gloves and the energy boost shorten the job
            float total = Timelines.InstallationDuration(timing);
            var toCar = LotPaths.Left(slot.HeadingDeg) * -1f;
            for (float t = 0; ; t += Time.deltaTime)
            {
                var f = Timelines.Installation(t, timing);
                if (f.PickedUp) _awaitingPickup = 0;
                HoldClamps((f.CarryFront ? 1 : 0) + (f.CarryRear ? 1 : 0));
                view.SetClamps(f.Front, f.Rear);
                switch (f.Stage)
                {
                    case "walkVan": { var p = LotPaths.Sample(pVan, f.Progress, out var d); MoveBootman(p, d, WalkMps, 0, 0, 0, 0); break; }
                    case "pickup": MoveBootman(van, new P2(0, 1), 0, 0, 0, 0, f.Pickup); break;
                    case "carry": { var p = LotPaths.Sample(pCar, f.Progress, out var d); MoveBootman(p, d, WalkMps, 0, 0, 1, 0); break; }
                    case "rearWalk": { var p = LotPaths.Sample(pRear, f.Progress, out var d); MoveBootman(p, d, WalkMps, 0, 0, f.CarryRear ? 1 : 0, 0); break; }
                    default:
                        bool atRear = f.Stage.StartsWith("rear") || f.Stage == "finish";
                        MoveBootman(atRear ? rear : front, toCar, 0, f.Kneel, f.Reach, 0, 0); break;
                }
                if (f.Complete || t > total + 1) break;
                yield return null;
            }
            DropHandClamps(); _awaitingPickup = 0;
            _animating.Remove(vehicle.Serial); _busy = false; _busyId = null;
            _hud.Toast("Both driver-side boots installed.", Hud.Cream);
        }

        IEnumerator RemovalRoutine(string id, Vehicle vehicle, SpeedProfile speed)
        {
            _busy = true; _busyId = id; CancelStow(); _notYetStowed = 2;
            var slot = Lots.Get(id); var view = EnsureCar(vehicle, id); _animating.Add(vehicle.Serial);
            view.Place(LotPaths.Center(slot), slot.HeadingDeg); view.SetClamps(true, true);
            var front = LotPaths.KneelPoint(slot, vehicle.Type, true); var rear = LotPaths.KneelPoint(slot, vehicle.Type, false);
            var toCar = LotPaths.Left(slot.HeadingDeg) * -1f;
            // Presentation-only approach walk (the removal timeline itself starts at the front tyre).
            var approach = _geo.Walk(BootmanPos, front); float aDur = Mathf.Max(.3f, LotPaths.Length(approach) / (WalkMps * (float)speed.WalkSpeed));
            for (float t = 0; t < aDur; t += Time.deltaTime)
            {
                var p = LotPaths.Sample(approach, t / aDur, out var d); MoveBootman(p, d, WalkMps, 0, 0, 0, 0); yield return null;
            }
            var timing = WorkTiming.Default; timing.RearWalk = Mathf.Max(1.2f, (rear - front).Length / WalkMps);
            timing = ShopRules.Apply(timing, speed);
            for (float t = 0; ; t += Time.deltaTime)
            {
                var f = Timelines.Removal(t, timing);
                view.SetClamps(f.FrontOn, f.RearOn);
                HoldClamps(f.Recovered);
                var p = front + (rear - front) * f.Travel;
                bool walking = f.Travel > 0 && f.Travel < 1;
                MoveBootman(p, walking ? (rear - front) : toCar, walking ? WalkMps : 0, f.Kneel, f.Reach, f.Recovered > 0 && f.Kneel < .1f ? 1 : 0, 0);
                if (f.Complete) break;
                yield return null;
            }
            view.SetClamps(false, false);
            _busy = false; _busyId = null;
            // Driver leaves, Bootman stows both boots in the trunk (cancellable if a new job starts).
            if (_drivers.TryGetValue(id, out var drv) && drv.View) { Destroy(drv.View.gameObject); _drivers.Remove(id); }
            StartCoroutine(DriveOut(view, slot));
            _stow = StartCoroutine(StowRoutine());
            if (_selected == id) _selected = null;
        }

        IEnumerator StowRoutine()
        {
            var path = _geo.Walk(BootmanPos, _geo.VanTrunkStand); float dur = Mathf.Max(.3f, LotPaths.Length(path) / WalkMps);
            for (float t = 0; t < dur; t += Time.deltaTime)
            {
                var p = LotPaths.Sample(path, t / dur, out var d); MoveBootman(p, d, WalkMps, 0, 0, 1, 0); HoldClamps(2); yield return null;
            }
            for (float t = 0; t < .9f; t += Time.deltaTime) { MoveBootman(_geo.VanTrunkStand, new P2(0, 1), 0, 0, 0, 0, Mathf.Sin(t / .9f * Mathf.PI)); yield return null; }
            DropHandClamps(); _notYetStowed = 0; _stow = null;
        }
    }

    /// <summary>Marks the ground object for one found scratch ticket (TicketDrop.Id).</summary>
    public class TicketMarker : MonoBehaviour { public int DropId; }
}
