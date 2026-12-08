using System;
using System.Linq;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using V = Bootman.Game.RedDoorTavernView;

namespace Bootman.Game
{
    /// <summary>
    /// Red Door Beer Pong. PongGame (domain) owns the rules and the state machine (Intro, Ready, Aiming, Throwing,
    /// Resolving, Celebration, Results) and PongPhysics owns the ball; this class presents them and never decides an
    /// outcome. The golden preview is PongPhysics.Predict for the current aim, i.e. the same launch and the same steps
    /// the live ball takes, drawn up to its first contact.
    /// Throw sync: Bootman's hand follows a path that ends exactly on PongGame.ReleasePoint when the Throwing state
    /// ends; the held ball rides that path, and on that frame the live ball starts from the same point with the
    /// calculated velocity. The preview starts from that point too.
    /// Runs on unscaled time so the patrol, paused with Time.timeScale = 0 while the player is in the tavern, resumes
    /// exactly as it was left. Implements IMiniGame: the host supplies the pause token and the exit; this class never
    /// touches the patrol save or wallet.
    /// </summary>
    public class BeerPongDirector : MonoBehaviour, IMiniGame
    {
        public const string GameId = "pong";
        public const float PullScale = .5f;         // panel units -> pull units (full power = 170 panel units of pull)
        const int DotCount = 40, TrailCount = 14, SparkCount = 8, TickCount = 5;
        const float GuideLength = .6f, FollowEnd = .4f, PickUp = .75f, ReturnEnd = 1.05f;
        public static string RecordsDirOverride;    // tests use a temp folder
        public static PongTuning TuningOverride;    // tests / tuning sessions; null = the player's chosen mode

        static readonly Vector3 BootmanStand = new Vector3(-.38f, 0, V.TableNear - .2f);
        // Where his throwing hand drops between shots (by his right hip, below the rail) before it comes back with the next ball.
        // The tray on the rail is on his other side, by his resting hand, so the throwing arm never reaches across his body.
        static readonly Vector3 Reload = new Vector3(.3f, .95f, .02f);
        BeerPongArmIK _armIk;
        bool _standalone, _exited;
        IMiniGameHost _host; IPongRecordHost _records; IDisposable _pauseToken; MiniGameResult _lastResult;
        PongGame _g; PongPreview _preview;
        Camera _cam; V.Built _room; PersonView _bootman; BeerPongHud _hud;
        Transform _ball, _handBall; LineRenderer _trail; readonly Vector3[] _trailPts = new Vector3[TrailCount]; int _trailN;
        GameObject _shadow, _landRing, _targetGlow, _guideTrack, _guideFill, _scoreRing;
        readonly GameObject[] _cleared = new GameObject[6], _ticks = new GameObject[TickCount], _sparks = new GameObject[SparkCount];
        readonly Transform[] _dots = new Transform[DotCount];
        Vector3[] _patronBase;
        static readonly Color Gold = new Color(1f, .82f, .25f, 1f), GoldSoft = new Color(1f, .82f, .3f, .28f), Pale = new Color(1f, .95f, .78f, .8f);
        UnityEngine.Rendering.AmbientMode _ambMode; Color _ambSky, _ambEq, _ambGround;
        PongState _seenState; PongFlight _seenFlight; int _seenContacts; bool _seenResolved;
        Vector3 _postPos, _postVel; bool _postActive;
        readonly float[] _clearedAt = Enumerable.Repeat(-1f, 6).ToArray(), _wobbleAt = Enumerable.Repeat(-9f, 6).ToArray();
        readonly Vector3[] _wobbleAxis = new Vector3[6];
        float _clock, _sinceRelease = 99f, _wind, _cheerAt = -9f, _scoreAt = -9f, _lastRimSfx; int _scoreCup = -1;
        Vector3 _throwFrom, _handPos, _lastBallShown; bool _hasLastBall;

        // ---------------------------------------------------------------- automation hooks (Play Mode tests)
        public PongGame Game => _g;
        public BeerPongHud Hud => _hud;
        public Camera Camera => _cam;
        public PersonView Bootman => _bootman;
        public MiniGameResult LastResult => _lastResult;
        public bool Exited => _exited;
        public PongPreview Preview => _preview;
        /// <summary>Distance from Bootman's right wrist to the ball he holds. -1 without the rig.</summary>
        public float HandToBall => _armIk == null ? -1 : (_armIk.Hand.position - _handBall.position).magnitude;
        public bool LandingRingOnTarget => _targetGlow.activeSelf;
        public void Refit() { FitCamera(); _lastAspect = _cam.aspect; }
        /// <summary>The ball the player is looking at: the live ball once thrown, else the one in Bootman's hand.</summary>
        public Vector3 BallLocal => _ball.gameObject.activeSelf ? _ball.localPosition : _handBall.localPosition;
        public Vector3 HandBallLocal => _handBall.localPosition;
        public bool HandBallVisible => _handBall.gameObject.activeSelf;
        public bool LiveBallVisible => _ball.gameObject.activeSelf;
        public bool PreviewVisible => _dots[1].gameObject.activeSelf;
        public int PreviewDotsShown => _dots.Count(d => d.gameObject.activeSelf);
        public Vector3 DotLocal(int i) => _dots[i].localPosition;
        public int PreviewDotCount => DotCount;
        public bool CupVisible(int i) => _room.Cups[i].activeSelf;
        public bool GuideVisible => _guideTrack.activeSelf;
        public bool TrailVisible => _trail.enabled && _trail.positionCount > 1;
        /// <summary>How far the visible ball moved on the frame it left the hand, and that frame's length. A teleport
        /// would show up as a jump far larger than launch speed x frame time.</summary>
        public float ReleaseJump { get; private set; } = -1;
        public float ReleaseFrameSeconds { get; private set; }
        public Vector3 ReleasePointLocal => V.W(_g.ReleasePoint);
        public int PatronCount => _room.Patrons.Count;
        public void TestStart() => StartRound();
        public bool TestAimCup(int i) { var (a, p) = _g.AimFor(i); return _g.Aim(a, p); }
        public bool TestAim(double angle, double power) => _g.Aim(angle, power);
        public bool TestThrow() => DoThrow();
        public void TestDrag(Vector2 pull, bool release) { OnDragBegin(Vector2.zero); OnDragMove(pull / PullScale); OnDragEnd(!release); }
        public void TestExit() => DoExit();
        public void TestHoldDrag(Vector2 pull) { OnDragBegin(Vector2.zero); OnDragMove(pull / PullScale); }
        public void TestCancelDrag() => OnDragEnd(true);
        public void TestReplay() => Replay();
        public void TestNudge(float degrees, float power) => OnNudge(degrees, power);

        public string Id => GameId;

        /// <summary>Opens the tavern for a host (the patrol). The host pauses/resumes the patrol and keeps the records.</summary>
        public static BeerPongDirector Open(Transform parent, Vector3 origin, IMiniGameHost host, bool standalone = false)
        {
            var go = new GameObject("RedDoorBeerPong");
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = origin;
            var d = go.AddComponent<BeerPongDirector>();
            d._standalone = standalone;
            d.Build();
            d.Begin(host);
            return d;
        }

        /// <summary>Opens the tavern without a patrol host: records go to the device file, onExit (or the FrontLot
        /// scene when standalone) is the way out.</summary>
        public static BeerPongDirector Open(Transform parent, Vector3 origin, Action onExit, bool standalone = false)
            => Open(parent, origin, new BeerPongLocalHost(onExit, standalone, RecordsDirOverride), standalone);

        public void Begin(IMiniGameHost host)
        {
            if (_host != null) return;
            _host = host ?? new BeerPongLocalHost(null, _standalone, RecordsDirOverride);
            // The full record (cups, then shots, then time) lives in the same device file as the other mini-game
            // records. A host that does not expose it gets a local store on that file for this visit.
            _records = _host as IPongRecordHost ?? new BeerPongLocalHost(null, false, RecordsDirOverride);
            _pauseToken = _host.Pause?.Pause("mini-game:" + GameId);
            NewGame(); ShowReady();
            FitCamera(); _lastAspect = _cam.aspect;
        }

        void Build()
        {
            _ambMode = RenderSettings.ambientMode; _ambSky = RenderSettings.ambientSkyColor; _ambEq = RenderSettings.ambientEquatorColor; _ambGround = RenderSettings.ambientGroundColor;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.36f, .3f, .28f); RenderSettings.ambientEquatorColor = new Color(.3f, .25f, .22f); RenderSettings.ambientGroundColor = new Color(.14f, .09f, .07f);

            _room = V.Build(transform);
            _patronBase = _room.Patrons.Select(p => p.localPosition).ToArray();
            // Warm overhead key with soft shadows (the room shell does not cast, so it reads as the pendant lamps)
            var key = Shapes.Node("KeyLight", transform, Vector3.zero, new Vector3(68, 18, 0)).AddComponent<Light>();
            key.type = LightType.Directional; key.color = new Color(1f, .92f, .82f); key.intensity = .7f; key.shadows = LightShadows.Soft; key.shadowStrength = .7f;

            _bootman = PersonView.Build(transform, PersonView.Look.Bootman);
            _bootman.transform.localPosition = BootmanStand;
            if (_bootman.UsesRiggedModel) _armIk = BeerPongArmIK.Attach(_bootman.Rig);

            var ballMat = Mats.Get("#f8f6ee", .75f);
            _ball = Shapes.Ball("PongBall", transform, Vector3.zero, Vector3.one * V.BallR * 2, ballMat).transform;
            _handBall = Shapes.Ball("PongBallInHand", transform, Vector3.zero, Vector3.one * V.BallR * 2, ballMat).transform;
            _ball.gameObject.SetActive(false);
            _shadow = BeerPongArt.FlatDecal("BallShadow", transform, Vector3.zero, Vector2.one * .14f, BeerPongArt.SoftDisc, new Color(0, .04f, .04f, .6f), 1);
            _landRing = BeerPongArt.FlatDecal("LandingMarker", transform, Vector3.zero, Vector2.one * .2f, BeerPongArt.Ring, Pale, 3);
            _targetGlow = BeerPongArt.FlatDecal("TargetCupGlow", transform, Vector3.zero, Vector2.one * V.CupTopR * 3.6f, BeerPongArt.Ring, Gold, 2);
            _scoreRing = BeerPongArt.FlatDecal("ScoreRing", transform, Vector3.zero, Vector2.one * .3f, BeerPongArt.Ring, Gold, 4);
            _scoreRing.SetActive(false);
            for (int i = 0; i < SparkCount; i++) { _sparks[i] = BeerPongArt.Billboard("ScoreSparkle", transform, Vector3.zero, Vector2.one * .05f, BeerPongArt.SoftDisc, Gold, 5); _sparks[i].SetActive(false); }

            // Pull-back guide: a restrained glowing track behind the release point with a tick every 20% of power.
            _guideTrack = BeerPongArt.FlatDecal("PullGuideTrack", transform, Vector3.zero, new Vector2(.12f, GuideLength), BeerPongArt.Band, GoldSoft, 2);
            _guideFill = BeerPongArt.FlatDecal("PullGuideFill", transform, Vector3.zero, new Vector2(.12f, GuideLength), BeerPongArt.Band, new Color(1f, .8f, .3f, .8f), 3);
            for (int i = 0; i < TickCount; i++) _ticks[i] = BeerPongArt.FlatDecal("PullGuideTick", transform, Vector3.zero, new Vector2(i == TickCount - 1 ? .16f : .1f, .012f), Texture2D.whiteTexture, Pale, 4);

            for (int i = 0; i < 6; i++)
            {
                _cleared[i] = BeerPongArt.FlatDecal("ClearedCupMark", transform, new Vector3((float)PongGame.Cups[i].X, V.TableTop + .007f, (float)PongGame.Cups[i].Y), Vector2.one * V.CupBottomR * 2.6f, BeerPongArt.DashRing, new Color(1f, .96f, .8f, .55f), 1);
                _cleared[i].SetActive(false);
            }
            var dotMat = Mats.Get(Mats.Hex("#ffd568"), .2f, false, true);
            for (int i = 0; i < DotCount; i++) { _dots[i] = Shapes.Ball("ArcDot", transform, Vector3.zero, Vector3.one * .022f, dotMat).transform; BeerPongArt.NoShadows(_dots[i].gameObject); }

            var trailGo = Shapes.Node("BallTrail", transform, Vector3.zero);
            _trail = trailGo.AddComponent<LineRenderer>();
            _trail.useWorldSpace = true; _trail.sharedMaterial = BeerPongArt.DecalMaterial(Texture2D.whiteTexture, Color.white);
            _trail.widthCurve = AnimationCurve.Linear(0, V.BallR * 1.1f, 1, 0); _trail.numCapVertices = 2;
            _trail.colorGradient = new Gradient
            {
                colorKeys = new[] { new GradientColorKey(new Color(1f, .95f, .8f), 0), new GradientColorKey(new Color(1f, .8f, .3f), 1) },
                alphaKeys = new[] { new GradientAlphaKey(.4f, 0), new GradientAlphaKey(0, 1) }
            };
            _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _trail.receiveShadows = false; _trail.enabled = false;

            var camGo = new GameObject("PongCamera"); camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.fieldOfView = 50; _cam.nearClipPlane = .05f; _cam.farClipPlane = 40; _cam.depth = 5;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(.08f, .05f, .04f);
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>();
            if (_standalone) camGo.tag = "MainCamera";

            _hud = BeerPongHud.Create(transform);
            _hud.DragBegin += OnDragBegin; _hud.DragMove += OnDragMove; _hud.DragEnd += OnDragEnd;
            _hud.Nudge += OnNudge; _hud.Cancel += () => _hud.CancelDrag();
            _hud.Throw += () => DoThrow(); _hud.ToggleMute += () => { Sfx.Muted = !Sfx.Muted; _hud.SetMute(Sfx.Muted); Sfx.Play("click"); };
            _hud.Exit += DoExit;
            _hud.SetMute(Sfx.Muted);
        }

        void OnDestroy()
        {
            _pauseToken?.Dispose(); _pauseToken = null;
            RenderSettings.ambientMode = _ambMode; RenderSettings.ambientSkyColor = _ambSky; RenderSettings.ambientEquatorColor = _ambEq; RenderSettings.ambientGroundColor = _ambGround;
        }

        // ---------------------------------------------------------------- camera

        float _lastAspect;
        /// <summary>Three-quarter view from beside and slightly behind Bootman at the near end: his shoulder and
        /// throwing arm at the left of the frame, the ball, the whole rack and the red door ahead. Portrait pulls
        /// higher and farther back so the full width of the table still fits; in-between aspects blend the two.</summary>
        void FitCamera()
        {
            float k = Mathf.InverseLerp(.8f, 1.35f, _cam.aspect);
            var pos = Vector3.Lerp(new Vector3(.3f, 2.35f, -3.7f), new Vector3(.9f, 1.74f, -1.8f), k);
            var look = Vector3.Lerp(new Vector3(0, .95f, 1.7f), new Vector3(-.05f, 1.0f, 2.0f), k);
            _cam.fieldOfView = Mathf.Lerp(62, 48, k);
            _cam.transform.localPosition = pos; _cam.transform.localRotation = Quaternion.LookRotation(look - pos);
        }

        // ---------------------------------------------------------------- flow

        void NewGame()
        {
            _g = new PongGame(TuningOverride ?? BeerPongSettings.Tuning());
            _seenState = _g.State; _seenFlight = null; _seenContacts = 0; _seenResolved = false; _postActive = false; _sinceRelease = 99f; _wind = 0;
            _scoreAt = -9f; _cheerAt = -9f; _scoreCup = -1; _trailN = 0; _hasLastBall = false; ReleaseJump = -1;
            _ball.gameObject.SetActive(false); _trail.enabled = false; _scoreRing.SetActive(false);
            foreach (var s in _sparks) s.SetActive(false);
            for (int i = 0; i < _room.Patrons.Count; i++) _room.Patrons[i].localPosition = _patronBase[i];
            for (int i = 0; i < _room.Cups.Length; i++)
            {
                _cleared[i].SetActive(false); _clearedAt[i] = -1; _wobbleAt[i] = -9f;
                var cup = _room.Cups[i]; cup.SetActive(true); cup.transform.localScale = Vector3.one; cup.transform.localRotation = Quaternion.identity;
                var p = PongGame.Cups[i]; cup.transform.localPosition = new Vector3((float)p.X, V.TableTop + .005f, (float)p.Y);
            }
        }

        static string BestLine(PongRound b) =>
            b.Cups <= 0 ? "No round on the board yet" : $"{b.Cups} of 6 cups" + (b.Shots > 0 ? $" · {b.Shots} shots" : "") + (b.Ms > 0 ? $" · {PongRound.Clock(b.Ms)}" : "");

        void ShowReady()
        {
            var q = SideQuests.Get(GameId); var best = _records.PongBest; int played = _records.PongPlayed;
            var t = TuningOverride ?? BeerPongSettings.Tuning(); bool pro = t.PreviewFraction < 1;
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag,
                q.Rule + $" Six cups, {t.Shots} shots, {t.Seconds:0} seconds."
                    + (pro ? " PRO MODE: the arc preview stops short and no cup lights up. Same cups, same physics." : ""),
                null,
                played > 0 ? $"Personal best: {BestLine(best)} · Rounds played: {played}" : "First visit. The regulars are watching.",
                new SheetButton { Label = "START  ▶", Style = ButtonStyle.Gold, OnClick = StartRound },
                new SheetButton { Label = _standalone ? "EXIT" : "BACK TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit },
                new SheetButton { Label = pro ? "MODE: PRO" : "MODE: STANDARD", Style = ButtonStyle.Secondary, OnClick = () => { BeerPongSettings.ProMode = !BeerPongSettings.ProMode; NewGame(); ShowReady(); } },
                new SheetButton { Label = Sfx.Muted ? "SOUND: OFF" : "SOUND: ON", Style = ButtonStyle.Secondary, OnClick = () => { Sfx.Muted = !Sfx.Muted; _hud.SetMute(Sfx.Muted); ShowReady(); } },
                new SheetButton { Label = BeerPongSettings.Haptics ? "HAPTICS: ON" : "HAPTICS: OFF", Style = ButtonStyle.Secondary, OnClick = () => { BeerPongSettings.Haptics = !BeerPongSettings.Haptics; ShowReady(); } },
                new SheetButton { Label = BeerPongSettings.ReducedMotion ? "MOTION: REDUCED" : "MOTION: FULL", Style = ButtonStyle.Secondary, OnClick = () => { BeerPongSettings.ReducedMotion = !BeerPongSettings.ReducedMotion; ShowReady(); } });
        }

        void StartRound()
        {
            if (_g.State == PongState.Results) NewGame();
            if (!_g.Start()) return;
            _hud.HideOverlay(); _hud.SetPlayVisible(true); _hud.FocusInput(); Sfx.Play("click");
        }

        void Replay() { NewGame(); StartRound(); }

        void ShowDone()
        {
            var r = _g.Round; bool newBest = _lastResult != null && _lastResult.NewBest;
            _hud.SetPlayVisible(false);
            var lines = new System.Collections.Generic.List<(string, string)>
            {
                ("CUPS CLEARED", $"{r.Cups} / {PongGame.CupCount}"),
                ("SHOTS USED", $"{r.Shots} / {_g.Shots}"),
                ("ACCURACY", $"{Mathf.RoundToInt((float)r.Accuracy * 100)}%")
            };
            if (r.Cleared) lines.Add(("COMPLETION TIME", PongRound.Clock(r.Ms)));
            lines.Add(("PERSONAL BEST", BestLine(_records.PongBest)));
            _hud.ShowCard(r.Cleared ? "TABLE CLEARED!" : _g.Attempts >= _g.Shots ? "OUT OF SHOTS" : "TIME!", "RED DOOR BEER PONG" + (_g.Tuning.PreviewFraction < 1 ? " · PRO MODE" : ""),
                null, lines.ToArray(), newBest ? "NEW PERSONAL BEST!" : null,
                new SheetButton { Label = "REPLAY", Style = ButtonStyle.Gold, OnClick = Replay },
                new SheetButton { Label = _standalone ? "EXIT" : "RETURN TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        MiniGameResult MakeResult(MiniGameOutcome outcome) => new MiniGameResult
        {
            GameId = GameId, Outcome = outcome, Score = _g.Score, MaxScore = PongGame.CupCount * PongGame.PointsPerCup, RulesId = PongGame.RulesId,
            Summary = outcome == MiniGameOutcome.Finished ? $"{_g.CupsCleared} of 6 cups cleared in {_g.Attempts} shots" : "Left the table mid-round"
        };

        /// <summary>A finished round is recorded once, when it ends (before the results card), so every replay counts.</summary>
        void RecordRound()
        {
            if (_g.Recorded) return;
            var r = MakeResult(MiniGameOutcome.Finished);
            r.NewBest = _records.RecordPong(_g); _g.Recorded = true; _lastResult = r;
        }

        void DoExit()
        {
            // Leaving mid-round (even with the ball in the air) abandons it: nothing is recorded.
            // The host is told exactly once; it destroys the tavern and resumes the patrol untouched.
            if (_exited) return;
            _exited = true; _hud.CancelDrag();
            var result = _g.State == PongState.Results && _lastResult != null ? _lastResult : MakeResult(MiniGameOutcome.Abandoned);
            if (result.Outcome == MiniGameOutcome.Abandoned) result.Score = 0;
            _pauseToken?.Dispose(); _pauseToken = null;
            _host.Exit(result);
        }

        // ---------------------------------------------------------------- input (pointer, keys and controller all end in PongGame)

        void OnDragBegin(Vector2 _) { _g.DragStart(); }
        /// <summary>Camera-relative: dragging down the screen is toward the player (more power); dragging sideways
        /// swings the aim to the opposite side, like drawing a slingshot.</summary>
        void OnDragMove(Vector2 delta) { if (_g.Dragging) _g.Drag(delta.x * PullScale, delta.y * PullScale); }
        void OnDragEnd(bool cancel)
        {
            if (!_g.Dragging) return;
            if (cancel) { _g.DragCancel(); return; }
            _g.DragRelease();
        }

        bool DoThrow() => _g.State == PongState.Ready && _g.Throw();

        void OnNudge(float degrees, float power) { if (_g.State == PongState.Ready) _g.Aim(_g.Angle + degrees, _g.Power + power); }

        void OnApplicationFocus(bool focus) { if (!focus) _hud?.CancelDrag(); }
        void OnApplicationPause(bool paused) { if (paused) _hud?.CancelDrag(); }

        // ---------------------------------------------------------------- frame

        static Vector3 Vel(PongVec v) => new Vector3((float)v.X, (float)v.Z, (float)v.Y);
        Vector3 AimDir => Quaternion.Euler(0, (float)_g.Angle, 0) * Vector3.forward;
        bool Calm => BeerPongSettings.ReducedMotion;

        void Update()
        {
            if (_host == null || _exited) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f); _clock += dt;
            if (_cam.aspect != _lastAspect) { _lastAspect = _cam.aspect; FitCamera(); }

            var before = _g.State;
            if (before == PongState.Ready || before == PongState.Aiming) _throwFrom = _handPos;   // where the hand is when a throw is committed
            _g.Step(dt);
            _sinceRelease += dt;

            // Release event: the domain created the flight this frame, starting on the release point.
            if (_g.Flight != null && _g.Flight != _seenFlight)
            {
                _seenFlight = _g.Flight; _seenContacts = 0; _seenResolved = false; _postActive = false; _sinceRelease = (float)_g.Flight.Elapsed;
                _trailN = 0; Sfx.Play("throw");
                var now = V.W(_g.Flight.P);
                ReleaseJump = _hasLastBall ? (now - _lastBallShown).magnitude : 0; ReleaseFrameSeconds = dt;
            }
            if (_g.State == PongState.Throwing && _seenState != PongState.Throwing) Sfx.Play("click", .35f);
            if (_seenFlight != null) Contacts(_seenFlight);
            if (_seenFlight != null && _seenFlight.Resolved && !_seenResolved) { _seenResolved = true; Resolved(_seenFlight); }
            if (_g.State == PongState.Results && _seenState != PongState.Results)
            {
                RecordRound(); Sfx.Play(_g.CupsLeft == 0 ? "cheer" : "buzzer"); ShowDone();
            }
            _seenState = _g.State;

            UpdateHand(dt); UpdateBall(dt); UpdatePreview(); UpdateCups(); UpdateCrowd();
            bool play = _g.Phase == PongPhase.Playing;
            _hud.SetStats(_g.Remaining, _g.CupsCleared, _g.Attempts, _g.Shots);
            _hud.SetAim(_g.Power, _preview != null ? PongGame.Feet(_preview.Distance) : "-", _g.State == PongState.Ready, _g.Dragging, _g.InDeadZone, _g.Attempts == 0, _g.BallInPlay);
            _hud.SetAimPad(play && _g.CanAct && _handBall.gameObject.activeSelf ? _cam.WorldToScreenPoint(_handBall.position) : (Vector3?)null, _g.Dragging);
        }

        void Contacts(PongFlight f)
        {
            for (; _seenContacts < f.Contacts.Count; _seenContacts++)
            {
                var c = f.Contacts[_seenContacts]; float v = Mathf.Clamp01((float)c.Speed / 4f);
                if (c.Surface == PongSurface.Table || c.Surface == PongSurface.Rail) { if (c.Speed > .5) Sfx.Play("table", v); continue; }
                if (c.Cup < 0) continue;
                if (c.Speed > .4 && _clock - _lastRimSfx > .06f) { _lastRimSfx = _clock; Sfx.Play("rim", Mathf.Max(.25f, v)); }
                if (c.Surface != PongSurface.CupInside || c.Speed > 1.5)
                {   // the cup rocks away from the knock
                    var away = new Vector3((float)(PongGame.Cups[c.Cup].X - c.Point.X), 0, (float)(PongGame.Cups[c.Cup].Y - c.Point.Y));
                    if (away.sqrMagnitude > 1e-6f) { _wobbleAxis[c.Cup] = Vector3.Cross(Vector3.up, away.normalized); _wobbleAt[c.Cup] = _clock; }
                }
            }
        }

        void Resolved(PongFlight f)
        {
            string power = $"POWER  {Mathf.RoundToInt((float)f.Power * 100)}%";
            if (f.Hit)
            {
                Sfx.Play("cup"); Sfx.Play("cheer", .45f); BeerPongSettings.Buzz();
                _scoreCup = f.Cup; _scoreAt = _clock; _cheerAt = _clock;
                string call = _g.LastOutcome == PongOutcome.PerfectArc ? "PERFECT ARC!" : _g.LastOutcome == PongOutcome.BounceShot ? "BOUNCE SHOT!"
                    : _g.LastOutcome == PongOutcome.RimIn ? "OFF THE RIM AND IN!" : "GREAT SHOT!";
                _hud.ShowBanner(call, true, 1.3f, power);
                return;
            }
            _postActive = true; _postPos = V.W(f.P); _postVel = Vel(f.V);
            switch (_g.LastOutcome)
            {
                case PongOutcome.RimOut: _hud.ShowBanner("RIM OUT!", false, 1.1f, "A touch closer to the centre"); break;
                case PongOutcome.WideLeft: _hud.ShowBanner("WIDE LEFT", false, 1.1f, "Adjust your aim"); break;
                case PongOutcome.WideRight: _hud.ShowBanner("WIDE RIGHT", false, 1.1f, "Adjust your aim"); break;
                case PongOutcome.Short: _hud.ShowBanner("SHORT", false, 1.1f, "Pull back farther"); break;
                default: _hud.ShowBanner("LONG", false, 1.1f, "Ease off the power"); break;
            }
        }

        // ---------------------------------------------------------------- Bootman: idle, aim, prepare, release, follow through, return

        /// <summary>Where the held ball sits for a given wind-up (0 = idle with the ball, 1 = fully drawn back): behind
        /// and below the release point along the aim, so the forward sweep ends on the release point moving up and out.</summary>
        Vector3 HoldPoint(float wind) => V.W(_g.ReleasePoint) - AimDir * (.07f + .17f * wind) - Vector3.up * (.05f + .15f * wind);

        void UpdateHand(float dt)
        {
            var release = V.W(_g.ReleasePoint); var aim = AimDir;
            float windTarget = _g.Dragging ? .25f + .75f * (float)_g.Power : 0;
            _wind = Mathf.Lerp(_wind, windTarget, 1 - Mathf.Exp(-16 * dt));
            float body = 0;     // 0..1 forward swing of the body pose
            bool inHand;
            if (_g.State == PongState.Throwing)
            {   // preparation (a short cock back), then the forward sweep; the sweep ends exactly on the release point
                float u = (float)_g.ThrowProgress; var cock = _throwFrom - aim * .05f - Vector3.up * .04f;
                if (u < .3f) _handPos = Vector3.Lerp(_throwFrom, cock, Mathf.SmoothStep(0, 1, u / .3f));
                else { float k = (u - .3f) / .7f; _handPos = Vector3.Lerp(cock, release, k * k); body = k; }
                inHand = true; _sinceRelease = 99f;
            }
            else if (_sinceRelease < ReturnEnd && _g.Phase == PongPhase.Playing && !_g.Dragging)
            {
                float t = _sinceRelease;
                var launch = _seenFlight != null ? Vel(_seenFlight.Velocity0).normalized : (aim + Vector3.up).normalized;
                var follow = release + launch * .2f; var tray = BootmanStand + Reload; var hold = HoldPoint(0);
                if (t < FollowEnd) { _handPos = Vector3.Lerp(release, follow, 1 - Mathf.Pow(1 - Mathf.Clamp01(t / .16f), 2)); body = 1; }
                else if (t < PickUp) { float k = Mathf.SmoothStep(0, 1, (t - FollowEnd) / (PickUp - FollowEnd)); _handPos = Vector3.Lerp(follow, tray, k); body = 1 - k; }
                else _handPos = Vector3.Lerp(tray, hold, Mathf.SmoothStep(0, 1, (t - PickUp) / (ReturnEnd - PickUp)));
                inHand = t >= PickUp;       // the hand drops to his side and comes back up with the next ball
            }
            else
            {   // idle with the ball / aiming
                _sinceRelease = 99f;
                _handPos = HoldPoint(_wind);
                if (!Calm && !_g.Dragging) _handPos += Vector3.up * (Mathf.Sin(_clock * 2.2f) * .006f);
                inHand = true;
            }
            _handBall.gameObject.SetActive(inHand);
            _handBall.localPosition = _handPos;

            _bootman.PoseThrow(Mathf.Clamp01(_wind + (_g.State == PongState.Throwing ? .3f : 0)) * .25f, body * .5f);
            _bootman.transform.localRotation = Quaternion.Euler(0, 24 + (float)_g.Angle * .5f, 0);
            if (_armIk == null) return;
            // the wrist sits just behind and under the ball
            _armIk.Target = transform.TransformPoint(_handPos - aim * .06f + Vector3.down * .03f);
            _armIk.Weight = 1;
        }

        // ---------------------------------------------------------------- ball

        void UpdateBall(float dt)
        {
            var f = _g.Flight; bool show = false; Vector3 pos = _ball.localPosition;
            if (f != null && !f.Resolved) { pos = V.W(f.P); show = true; }
            else if (f != null && f.Hit) { pos = V.W(f.P); show = _room.Cups[f.Cup].activeSelf; }
            else if (_postActive && _g.State != PongState.Results && f != null)
            {   // a miss that is already decided keeps moving for a moment (presentation only)
                _postVel.y -= (float)_g.Tuning.Gravity * dt; _postPos += _postVel * dt;
                bool over = Mathf.Abs(_postPos.x) < V.FeltHalfWidth && _postPos.z > V.TableNear && _postPos.z < V.TableFar;
                float floor = (over && _postPos.y > V.TableTop - .05f ? V.TableTop : 0) + V.BallR;
                if (_postPos.y < floor) { _postPos.y = floor; _postVel.y = Mathf.Abs(_postVel.y) * .5f; _postVel.x *= .8f; _postVel.z *= .8f; }
                pos = _postPos; show = true;
            }
            _ball.gameObject.SetActive(show); _ball.localPosition = pos;

            // Subtle trail while the ball is in the air
            bool flying = f != null && !f.Resolved;
            if (flying)
            {
                var w = _ball.position;
                if (_trailN == 0 || (_trailPts[0] - w).sqrMagnitude > 4e-4f)
                {
                    for (int i = Mathf.Min(_trailN, TrailCount - 1); i > 0; i--) _trailPts[i] = _trailPts[i - 1];
                    _trailPts[0] = w; _trailN = Mathf.Min(_trailN + 1, TrailCount);
                }
            }
            else if (_trailN > 0) _trailN = Mathf.Max(0, _trailN - 1);
            _trail.enabled = _trailN > 1;
            if (_trail.enabled) { _trail.positionCount = _trailN; for (int i = 0; i < _trailN; i++) _trail.SetPosition(i, _trailPts[i]); }

            // Shadow under whichever ball is visible
            var seen = show ? pos : _handBall.localPosition; bool any = show || _handBall.gameObject.activeSelf;
            bool overFelt = Mathf.Abs(seen.x) < V.FeltHalfWidth && seen.z > V.TableNear && seen.z < V.TableFar;
            float ground = overFelt ? V.TableTop + .008f : .01f, h = Mathf.Max(0, seen.y - ground);
            _shadow.SetActive(any && !(f != null && f.Hit && f.Resolved));
            _shadow.transform.localPosition = new Vector3(seen.x, ground, seen.z);
            float sc = Mathf.Lerp(.12f, .24f, Mathf.Clamp01(h / 1.2f)); _shadow.transform.localScale = new Vector3(sc, sc, 1);
            BeerPongArt.SetTint(_shadow, new Color(0, .04f, .04f, Mathf.Lerp(.6f, .2f, Mathf.Clamp01(h / 1.2f))));
            _lastBallShown = seen; _hasLastBall = any;
        }

        // ---------------------------------------------------------------- aiming preview, distance, pull guide

        void UpdatePreview()
        {
            bool aiming = _g.State == PongState.Ready || _g.State == PongState.Aiming;   // hidden from the moment of release
            _preview = aiming ? _g.Preview() : _preview;
            var t = _g.Tuning;
            int shown = aiming ? Mathf.Clamp(Mathf.RoundToInt(DotCount * (float)t.PreviewFraction), 2, DotCount) : 0;
            if (aiming)
            {
                // The dots resample the predicted points (one every PreviewStride physics steps) evenly along the path.
                int n = _preview.Points.Count;
                for (int i = 0; i < DotCount; i++)
                {
                    float x = i / (float)(DotCount - 1) * (n - 1); int a = Mathf.Min((int)x, n - 2); if (a < 0) a = 0;
                    var p = n > 1 ? Vector3.Lerp(V.W(_preview.Points[a]), V.W(_preview.Points[a + 1]), x - a) : V.W(_preview.Points[0]);
                    _dots[i].localPosition = p;
                }
            }
            for (int i = 0; i < DotCount; i++) _dots[i].gameObject.SetActive(i > 0 && i < shown);

            bool marker = aiming && t.ShowLandingMarker;
            int target = aiming && t.HighlightTarget ? _preview.TargetCup : -1;
            float pulse = Calm ? 1 : 1 + Mathf.Sin(_clock * 7f) * .04f;
            _landRing.SetActive(marker);
            if (aiming)
            {
                var c = V.W(_preview.Contact);
                bool mouth = _preview.Surface == PongSurface.CupMouth || _preview.Surface == PongSurface.CupRim;
                var at = _preview.Surface == PongSurface.Table ? new Vector3(c.x, V.TableTop + .009f, c.z)
                    : mouth ? new Vector3(c.x, V.RimY + .012f, c.z) : c - Vector3.up * (V.BallR - .005f);
                _landRing.transform.localPosition = at;
                _landRing.transform.localScale = Vector3.one * (V.BallR * 3.2f) * (target >= 0 ? pulse : 1);
                BeerPongArt.SetTint(_landRing, target >= 0 ? Gold : Pale);
                _hud.SetDistanceChip(marker ? _cam.WorldToScreenPoint(transform.TransformPoint(at + Vector3.up * .12f)) : (Vector3?)null, PongGame.Feet(_preview.Distance));
            }
            else _hud.SetDistanceChip(null, "");
            _targetGlow.SetActive(target >= 0);
            if (target >= 0) _targetGlow.transform.localPosition = new Vector3((float)PongGame.Cups[target].X, V.TableTop + .009f, (float)PongGame.Cups[target].Y);

            // Pull-back guide with power ticks, drawn behind the release point opposite the aim
            bool guide = _g.Dragging;
            _guideTrack.SetActive(guide); _guideFill.SetActive(guide); foreach (var k in _ticks) k.SetActive(guide);
            if (!guide) return;
            float yaw = (float)_g.Angle, power = (float)_g.Power; var back = Quaternion.Euler(0, yaw, 0) * Vector3.back;
            var rot = Quaternion.Euler(0, yaw, 0) * Quaternion.Euler(90, 0, 0);
            var origin = new Vector3(0, V.TableTop + V.RailHeight + .02f, .1f);
            _guideTrack.transform.localPosition = origin + back * (GuideLength / 2); _guideTrack.transform.localRotation = rot;
            float fill = Mathf.Max(.02f, GuideLength * power);
            _guideFill.transform.localPosition = origin + back * (fill / 2) + Vector3.up * .002f; _guideFill.transform.localRotation = rot; _guideFill.transform.localScale = new Vector3(.12f, fill, 1);
            BeerPongArt.SetTint(_guideFill, _g.InDeadZone ? new Color(1f, .5f, .4f, .5f) : new Color(1f, .8f, .3f, .8f));
            for (int i = 0; i < TickCount; i++)
            {
                float frac = (i + 1) / (float)TickCount;
                _ticks[i].transform.localPosition = origin + back * (GuideLength * frac) + Vector3.up * .004f; _ticks[i].transform.localRotation = rot;
                BeerPongArt.SetTint(_ticks[i], power >= frac - 1e-4f ? Gold : new Color(1f, .95f, .78f, .45f));
            }
        }

        // ---------------------------------------------------------------- cups, celebration, crowd

        void UpdateCups()
        {
            for (int i = 0; i < _room.Cups.Length; i++)
            {
                var cup = _room.Cups[i];
                if (_g.CupsUp[i])
                {   // a knocked cup rocks and settles; it never moves from its spot
                    float w = _clock - _wobbleAt[i];
                    cup.transform.localRotation = !Calm && w < .7f ? Quaternion.AngleAxis(5f * Mathf.Exp(-w * 6) * Mathf.Cos(w * 28), _wobbleAxis[i]) : Quaternion.identity;
                    continue;
                }
                if (_clearedAt[i] < 0) { _clearedAt[i] = _clock; _cleared[i].SetActive(true); cup.transform.localRotation = Quaternion.identity; }
                // brief celebration, then the cleared cup is lifted away; the others stay where they are
                float k = Mathf.Clamp01((_clock - _clearedAt[i] - .45f) / .4f);
                if (k >= 1) { cup.SetActive(false); continue; }
                cup.transform.localScale = new Vector3(1 + k * .1f, 1 - k, 1 + k * .1f);
            }

            float s = _clock - _scoreAt; bool on = _scoreCup >= 0 && s < .8f;
            _scoreRing.SetActive(on);
            for (int i = 0; i < SparkCount; i++) _sparks[i].SetActive(on && !Calm);
            if (!on) return;
            var c = new Vector3((float)PongGame.Cups[_scoreCup].X, V.TableTop + .011f, (float)PongGame.Cups[_scoreCup].Y);
            float e = 1 - Mathf.Pow(1 - s / .8f, 2);
            _scoreRing.transform.localPosition = c;
            _scoreRing.transform.localScale = Vector3.one * (V.CupTopR * (Calm ? 3.4f : Mathf.Lerp(2.6f, 4.6f, e)));
            BeerPongArt.SetTint(_scoreRing, new Color(1f, .82f, .25f, 1 - e));
            if (Calm) return;
            for (int i = 0; i < SparkCount; i++)
            {
                float a = i / (float)SparkCount * Mathf.PI * 2 + _scoreCup;
                _sparks[i].transform.localPosition = new Vector3(c.x, V.RimY, c.z) + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * (V.CupTopR + .16f * e) + Vector3.up * (.22f * e - .25f * e * e);
                _sparks[i].transform.rotation = _cam.transform.rotation;
                _sparks[i].transform.localScale = Vector3.one * .05f * (1 - e);
            }
        }

        /// <summary>Background patrons give a short cheer bob when a cup goes down.</summary>
        void UpdateCrowd()
        {
            float t = _clock - _cheerAt; if (t > 1.3f && t < 1.5f) t = 1.3f;
            if (t > 1.5f) return;
            for (int i = 0; i < _room.Patrons.Count; i++)
            {
                float k = Calm ? 0 : Mathf.Clamp01(1 - t / 1.3f) * Mathf.Abs(Mathf.Sin(t * 9f + i * 1.3f)) * .05f;
                _room.Patrons[i].localPosition = _patronBase[i] + Vector3.up * k;
            }
        }
    }
}
