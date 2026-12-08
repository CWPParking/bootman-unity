using System;
using System.Linq;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;
using V = Bootman.Game.RedDoorTavernView;

namespace Bootman.Game
{
    /// <summary>
    /// Red Door Beer Pong, the finished playable mini-game slice. PongGame (domain) owns every rule: aim, shots, clock,
    /// scoring and miss feedback. This class only presents it: the dotted estimator and the live ball both sample
    /// PongGame.Position, so the preview always ends where the ball lands. Runs on unscaled time so the patrol, paused
    /// with Time.timeScale = 0 while the player is in the tavern, resumes exactly as it was left.
    /// Implements IMiniGame: the host (the patrol, or BeerPongLocalHost in the standalone scene) supplies the pause
    /// token, the personal-best records and the exit; this class never touches the patrol save or wallet.
    /// </summary>
    public class BeerPongDirector : MonoBehaviour, IMiniGame
    {
        public const string GameId = "pong";
        const float PullScale = .9f;           // panel units -> web SVG pull units
        const int DotCount = 26;
        public static string RecordsDirOverride; // tests use a temp folder

        static readonly Vector3 BootmanStand = new Vector3(-.38f, 0, V.TableNear - .2f);
        BeerPongArmIK _armIk;
        bool _standalone, _exited;
        IMiniGameHost _host; IDisposable _pauseToken; MiniGameResult _lastResult;
        PongGame _g;
        Camera _cam; V.Built _room; PersonView _bootman; BeerPongHud _hud;
        Transform _ball; GameObject _shadow, _landRing, _targetGlow, _launchRing, _band; readonly GameObject[] _cleared = new GameObject[6];
        readonly Transform[] _dots = new Transform[DotCount];
        const float LandRingSize = .35f; // ring core sits at 0.78 of the half-size: about the cup rim (0.135 m)
        static readonly Color RingHit = new Color(1f, .82f, .25f, 1f), RingMiss = new Color(1f, .95f, .78f, .8f);
        UnityEngine.Rendering.AmbientMode _ambMode; Color _ambSky, _ambEq, _ambGround;
        int _seenSerial; bool _seenResolved; PongPhase _seenPhase;
        enum Post { None, Drop, Bounce }
        Post _post; float _postT; Vector3 _postPos, _postVel, _dropFrom, _dropTo;
        readonly float[] _clearedAt = Enumerable.Repeat(-1f, 6).ToArray();
        float _releaseT = 99f, _clock;

        // ---------------------------------------------------------------- automation hooks (Play Mode tests)
        public PongGame Game => _g;
        public BeerPongHud Hud => _hud;
        public Camera Camera => _cam;
        public PersonView Bootman => _bootman;
        public MiniGameResult LastResult => _lastResult;
        public bool Exited => _exited;
        /// <summary>Distance from Bootman's right wrist to the ball (he holds it while aiming). -1 without the rig.</summary>
        public float HandToBall => _armIk == null ? -1 : (_armIk.Hand.position - _ball.position).magnitude;
        public bool LandingRingOnTarget => _targetGlow.activeSelf;
        public void Refit() { FitCamera(); _lastAspect = _cam.aspect; }
        public Vector3 BallLocal => _ball.localPosition;
        public bool PreviewVisible => _dots[1].gameObject.activeSelf;
        public Vector3 DotLocal(int i) => _dots[i].localPosition;
        public bool CupVisible(int i) => _room.Cups[i].activeSelf;
        public void TestStart() => StartRound();
        public bool TestAimCup(int i) { var (a, p) = PongGame.AimFor(PongGame.Cups[i]); return _g.Aim(a, p); }
        public bool TestAim(double angle, double power) => _g.Aim(angle, power);
        public bool TestThrow() => DoThrow();
        public void TestDrag(Vector2 pull, bool release) { OnDragBegin(Vector2.zero); OnDragMove(pull / PullScale); OnDragEnd(!release); }
        public void TestExit() => DoExit();
        public void TestHoldDrag(Vector2 pull) { OnDragBegin(Vector2.zero); OnDragMove(pull / PullScale); }
        public void TestCancelDrag() => OnDragEnd(true);
        public void TestReplay() => Replay();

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
            // Warm overhead key with soft shadows (the room shell does not cast, so it reads as the pendant lamps)
            var key = Shapes.Node("KeyLight", transform, Vector3.zero, new Vector3(68, 18, 0)).AddComponent<Light>();
            key.type = LightType.Directional; key.color = new Color(1f, .92f, .82f); key.intensity = .7f; key.shadows = LightShadows.Soft; key.shadowStrength = .7f;

            _bootman = PersonView.Build(transform, PersonView.Look.Bootman);
            _bootman.transform.localPosition = BootmanStand;
            if (_bootman.UsesRiggedModel) _armIk = BeerPongArmIK.Attach(_bootman.Rig);

            var ballMat = Mats.Get("#f8f6ee", .75f);
            _ball = Shapes.Ball("PongBall", transform, Vector3.zero, Vector3.one * V.BallR * 2, ballMat).transform;
            _shadow = BeerPongArt.FlatDecal("BallShadow", transform, Vector3.zero, Vector2.one * .16f, BeerPongArt.SoftDisc, new Color(0, .04f, .04f, .6f), 1);
            _landRing = BeerPongArt.FlatDecal("LandingRing", transform, Vector3.zero, Vector2.one * LandRingSize, BeerPongArt.Ring, RingMiss, 3);
            _targetGlow = BeerPongArt.FlatDecal("TargetCupGlow", transform, Vector3.zero, Vector2.one * .44f, BeerPongArt.Ring, RingHit, 2);
            _launchRing = BeerPongArt.FlatDecal("LaunchRing", transform, new Vector3(0, V.TableTop + .008f, 0), Vector2.one * .3f, BeerPongArt.Ring, RingHit, 2);
            _band = BeerPongArt.FlatDecal("PullBand", transform, Vector3.zero, new Vector2(.2f, .5f), BeerPongArt.Band, new Color(1f, .8f, .3f, .85f), 2);
            for (int i = 0; i < 6; i++)
            {
                _cleared[i] = BeerPongArt.FlatDecal("ClearedCupMark", transform, new Vector3((float)PongGame.Cups[i].X, V.TableTop + .007f, (float)PongGame.Cups[i].Y), Vector2.one * .26f, BeerPongArt.DashRing, new Color(1f, .96f, .8f, .55f), 1);
                _cleared[i].SetActive(false);
            }
            var dotMat = Mats.Get(Mats.Hex("#ffe08a"), .2f, false, true);
            for (int i = 0; i < DotCount; i++) _dots[i] = Shapes.Ball("ArcDot", transform, Vector3.zero, Vector3.one * .026f, dotMat).transform;

            var camGo = new GameObject("PongCamera"); camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.fieldOfView = 50; _cam.nearClipPlane = .05f; _cam.farClipPlane = 40; _cam.depth = 5;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(.08f, .05f, .04f);
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>();
            if (_standalone) camGo.tag = "MainCamera";

            _hud = BeerPongHud.Create(transform);
            _hud.DragBegin += OnDragBegin; _hud.DragMove += OnDragMove; _hud.DragEnd += OnDragEnd;
            _hud.AngleChanged += v => _g.Aim(v, _g.Power); _hud.PowerChanged += p => _g.Aim(_g.Angle, p);
            _hud.Throw += () => DoThrow(); _hud.ToggleMute += () => { Sfx.Muted = !Sfx.Muted; _hud.SetMute(Sfx.Muted); Sfx.Play("click"); };
            _hud.Exit += DoExit; _hud.Key += OnKey;
            _hud.SetMute(Sfx.Muted);

        }

        void OnDestroy()
        {
            _pauseToken?.Dispose(); _pauseToken = null;
            RenderSettings.ambientMode = _ambMode; RenderSettings.ambientSkyColor = _ambSky; RenderSettings.ambientEquatorColor = _ambEq; RenderSettings.ambientGroundColor = _ambGround;
        }

        // ---------------------------------------------------------------- camera

        float _lastAspect;
        /// <summary>Behind and to the left of Bootman, looking down the table at a diagonal (as in the renderings),
        /// so even a centre shot shows a clearly curved arc. Pull back until Bootman, the cups, the far rail and the
        /// highest possible arc fit between the top plates and the bottom controls.</summary>
        void FitCamera()
        {
            // Landscape (the renderings): low and close at the thrower's end, right of centre, Bootman's shoulder and
            // throwing arm at the left of the frame, cups and the red door ahead. Portrait: higher and farther back so
            // the full width of the table still fits. In-between aspects blend the two.
            float k = Mathf.InverseLerp(.8f, 1.35f, _cam.aspect);
            var pos = Vector3.Lerp(new Vector3(.3f, 2.35f, -3.7f), new Vector3(.9f, 1.74f, -1.8f), k);
            var look = Vector3.Lerp(new Vector3(0, .95f, 1.7f), new Vector3(-.05f, 1.0f, 2.0f), k);
            _cam.fieldOfView = Mathf.Lerp(62, 48, k);
            _cam.transform.localPosition = pos; _cam.transform.localRotation = Quaternion.LookRotation(look - pos);
        }

        // ---------------------------------------------------------------- flow

        void NewGame()
        {
            _g = new PongGame(); _seenSerial = 0; _seenResolved = false; _seenPhase = _g.Phase; _post = Post.None; _releaseT = 99f;
            for (int i = 0; i < _room.Cups.Length; i++) { _cleared[i].SetActive(false); _room.Cups[i].SetActive(true); _room.Cups[i].transform.localScale = Vector3.one; _clearedAt[i] = -1; var p = PongGame.Cups[i]; _room.Cups[i].transform.localPosition = new Vector3((float)p.X, V.TableTop + .005f, (float)p.Y); }
        }

        void ShowReady()
        {
            var q = SideQuests.Get(GameId); int best = _host.BestScore(GameId), played = _host.TimesPlayed(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag, q.Rule + $" Six cups, ten shots, {q.Seconds} seconds.",
                played > 0 ? $"Best: {best / PongGame.PointsPerCup} of 6 cups · Rounds played: {played}" : "First visit. The regulars are watching.",
                new SheetButton { Label = "START  ▶", Style = ButtonStyle.Gold, OnClick = StartRound },
                new SheetButton { Label = _standalone ? "EXIT" : "BACK TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        void StartRound()
        {
            if (_g.Phase == PongPhase.Done) NewGame();
            if (!_g.Start()) return;
            _hud.HideOverlay(); _hud.SetPlayVisible(true); _hud.FocusInput(); Sfx.Play("click");
        }

        void Replay() { NewGame(); StartRound(); }

        void ShowDone()
        {
            bool cleared = _g.CupsLeft == 0, newBest = _lastResult != null && _lastResult.NewBest && _g.Score > 0;
            int best = Mathf.Max(_host.BestScore(GameId), _g.Score), played = _host.TimesPlayed(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard(cleared ? "TABLE CLEARED!" : "ROUND OVER", "RED DOOR BEER PONG",
                $"{_g.CupsCleared} of 6 cups cleared. {_g.Result}",
                (newBest ? "NEW BEST!  " : "") + $"Best: {best / PongGame.PointsPerCup} of 6 cups · Rounds played: {played}",
                new SheetButton { Label = "REPLAY", Style = ButtonStyle.Gold, OnClick = Replay },
                new SheetButton { Label = _standalone ? "EXIT" : "RETURN TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        MiniGameResult MakeResult(MiniGameOutcome outcome) => new MiniGameResult
        {
            GameId = GameId, Outcome = outcome, Score = _g.Score, MaxScore = PongGame.CupCount * PongGame.PointsPerCup, RulesId = PongGame.RulesId,
            Summary = outcome == MiniGameOutcome.Finished ? $"{_g.CupsCleared} of 6 cups cleared" : "Left the table mid-round"
        };

        /// <summary>A finished round is recorded once, when it ends (before the results card), so every replay counts.</summary>
        void RecordRound()
        {
            if (_g.Recorded) return;
            _g.Recorded = true;
            var r = MakeResult(MiniGameOutcome.Finished); r.NewBest = _host.Record(r); _lastResult = r;
        }

        void DoExit()
        {
            // Leaving mid-round (even with the ball in the air) abandons it: nothing is recorded, as in the web game.
            // The host is told exactly once; it destroys the tavern and resumes the patrol untouched.
            if (_exited) return;
            _exited = true; _hud.CancelDrag();
            var result = _g.Phase == PongPhase.Done && _lastResult != null ? _lastResult : MakeResult(MiniGameOutcome.Abandoned);
            if (result.Outcome == MiniGameOutcome.Abandoned) result.Score = 0;
            _pauseToken?.Dispose(); _pauseToken = null;
            _host.Exit(result);
        }

        // ---------------------------------------------------------------- input

        void OnDragBegin(Vector2 _) { _g.DragStart(); }
        void OnDragMove(Vector2 delta) { if (_g.Dragging) _g.Drag(delta.x * PullScale, delta.y * PullScale); }
        void OnDragEnd(bool cancel)
        {
            if (!_g.Dragging) return;
            if (cancel) { _g.DragCancel(); return; }
            if (_g.DragRelease()) Thrown();
        }

        bool DoThrow() { if (!_g.Toss()) return false; Thrown(); return true; }
        void Thrown() { Sfx.Play("throw"); _releaseT = 0; }

        void OnKey(KeyCode k)
        {
            switch (k)
            {
                case KeyCode.LeftArrow: case KeyCode.A: _g.Aim(_g.Angle - 1, _g.Power); break;
                case KeyCode.RightArrow: case KeyCode.D: _g.Aim(_g.Angle + 1, _g.Power); break;
                case KeyCode.UpArrow: case KeyCode.W: _g.Aim(_g.Angle, _g.Power + .02); break;
                case KeyCode.DownArrow: case KeyCode.S: _g.Aim(_g.Angle, _g.Power - .02); break;
                case KeyCode.Space: case KeyCode.Return: case KeyCode.KeypadEnter: if (_g.Phase == PongPhase.Playing) DoThrow(); break;
                case KeyCode.Escape: _hud.CancelDrag(); break;
            }
        }

        void OnApplicationFocus(bool focus) { if (!focus) _hud?.CancelDrag(); }
        void OnApplicationPause(bool paused) { if (paused) _hud?.CancelDrag(); }

        // ---------------------------------------------------------------- frame

        void Update()
        {
            if (_host == null || _exited) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f); _clock += dt;
            if (_cam.aspect != _lastAspect) { _lastAspect = _cam.aspect; FitCamera(); }
            _g.Step(dt);
            if (_g.Phase == PongPhase.Done) RecordRound();

            if (_g.Flight != null && _g.ShotSerial != _seenSerial) { _seenSerial = _g.ShotSerial; _seenResolved = false; _post = Post.None; }
            if (_g.Flight != null && _g.Flight.Resolved && !_seenResolved) { _seenResolved = true; StartPost(); }
            if (_g.Flight == null) _post = Post.None;
            if (_seenPhase != _g.Phase)
            {
                if (_g.Phase == PongPhase.Done) { Sfx.Play(_g.CupsLeft == 0 ? "cheer" : "buzzer"); ShowDone(); }
                _seenPhase = _g.Phase;
            }

            UpdateBall(dt); UpdatePreview(); UpdateCups(); UpdateBootman(dt);
            _hud.SetStats(_g.Remaining, _g.CupsCleared, _g.Attempts);
            _hud.SetAim(_g.Angle, _g.Power, PongGame.Feet(_g.Preview().Range), _g.CanAct, _g.Dragging, _g.Flight != null && _g.Wait > PongGame.SettleSeconds);
            _hud.SetMessage(_g.Message);
        }

        Vector3 Rest()
        {
            var p = V.W(new PongVec(0, 0, PongGame.Height));
            if (_g.Dragging) p += new Vector3((float)_g.PullX * .003f, -(float)_g.PullY * .0015f, -(float)_g.PullY * .004f);
            return p;
        }

        void StartPost()
        {
            var s = _g.LastShot; var land = V.W(s.Landing); _postT = 0;
            if (s.Hit)
            {
                var c = PongGame.Cups[s.Cup]; _post = Post.Drop; _dropFrom = land; _dropTo = new Vector3((float)c.X, V.TableTop + .03f + V.BallR, (float)c.Y);
                Sfx.Play("cup");
                _hud.ShowBanner(s.MissDistance < .035 ? "PERFECT ARC!" : "GREAT SHOT!", true, 1.3f, $"POWER  {Mathf.RoundToInt((float)s.Power * 100)}%");
                return;
            }
            _post = Post.Bounce; _postPos = land;
            float t = (float)s.Duration;
            var vEnd = new Vector3((float)s.Vx, (float)(s.Vz - PongGame.Gravity * t), (float)s.Vy);
            if (_g.LastMiss == PongMiss.Rim)
            {
                int nearest = Enumerable.Range(0, 6).OrderBy(i => (new Vector2((float)PongGame.Cups[i].X, (float)PongGame.Cups[i].Y) - new Vector2(land.x, land.z)).sqrMagnitude).First();
                var away = new Vector3(land.x - (float)PongGame.Cups[nearest].X, 0, land.z - (float)PongGame.Cups[nearest].Y).normalized;
                _postVel = away * 1.2f + Vector3.up * 1.5f; Sfx.Play("rim");
                _hud.ShowBanner("RIM OUT!", false, 1f);
            }
            else
            {
                _postVel = vEnd;
                _hud.ShowBanner(_g.LastMiss == PongMiss.WideLeft ? "WIDE LEFT" : _g.LastMiss == PongMiss.WideRight ? "WIDE RIGHT" : _g.LastMiss == PongMiss.Short ? "SHORT" : "LONG", false, 1f);
            }
        }

        void UpdateBall(float dt)
        {
            Vector3 pos; bool show = _g.Phase != PongPhase.Done || _g.Flight != null;
            if (_g.Flight != null && !_g.Flight.Resolved) pos = V.W(PongGame.Position(_g.Flight, _g.Flight.Elapsed));
            else if (_post == Post.Drop)
            {
                _postT += dt; float k = Mathf.Clamp01(_postT / .28f);
                pos = Vector3.Lerp(_dropFrom, _dropTo, k * k);
            }
            else if (_post == Post.Bounce) { _postT += dt; for (int i = 0; i < 4; i++) StepBounce(dt / 4); pos = _postPos; }
            else pos = Rest();
            _ball.gameObject.SetActive(show); _ball.localPosition = pos;
            bool overFelt = Mathf.Abs(pos.x) < V.FeltHalfWidth && pos.z > V.TableNear && pos.z < V.TableFar;
            float ground = overFelt ? V.TableTop + .008f : .01f, h = Mathf.Max(0, pos.y - ground);
            _shadow.SetActive(show && _post != Post.Drop);
            _shadow.transform.localPosition = new Vector3(pos.x, ground, pos.z);
            float sc = Mathf.Lerp(.17f, .3f, Mathf.Clamp01(h / 1.2f)); _shadow.transform.localScale = new Vector3(sc, sc, 1);
            BeerPongArt.SetTint(_shadow, new Color(0, .04f, .04f, Mathf.Lerp(.65f, .22f, Mathf.Clamp01(h / 1.2f))));
        }

        /// <summary>Presentation-only bounce of a ball that has already been scored as a miss by PongGame. Upright cups
        /// are solid (capped) here, so a ricochet can never look like it dropped into a cup that did not score.</summary>
        void StepBounce(float dt)
        {
            var before = _postPos;
            _postVel.y -= (float)PongGame.Gravity * dt; _postPos += _postVel * dt;
            for (int i = 0; i < PongGame.Cups.Length; i++)
            {
                if (!_g.CupsUp[i]) continue;
                var c = PongGame.Cups[i]; float dx = _postPos.x - (float)c.X, dz = _postPos.z - (float)c.Y, dist = Mathf.Sqrt(dx * dx + dz * dz);
                float top = V.RimY + V.BallR; if (_postPos.y >= top || _postPos.y < V.TableTop) continue;
                float r = Mathf.Lerp(V.CupBottomR, V.CupTopR, Mathf.Clamp01((_postPos.y - V.TableTop) / V.CupHeight)) + V.BallR;
                if (dist >= r) continue;
                var n = dist > 1e-4f ? new Vector3(dx / dist, 0, dz / dist) : new Vector3(0, 0, -1);
                if (before.y >= top - .01f && _postVel.y < 0)
                {   // came down onto the rim / mouth: pop up and away
                    _postPos.y = top; _postVel.y = -_postVel.y * .45f; _postVel += n * .9f;
                }
                else
                {   // side of the cup
                    _postPos.x = (float)c.X + n.x * r; _postPos.z = (float)c.Y + n.z * r;
                    float vn = Vector3.Dot(_postVel, n); if (vn < 0) _postVel -= n * vn * 1.5f;
                }
                if (_postVel.magnitude > .8f && _clock - _lastRimSfx > .12f) { _lastRimSfx = _clock; Sfx.Play("rim", .6f); }
            }
            bool wasOver = Mathf.Abs(before.x) < V.FeltHalfWidth && before.z > V.TableNear && before.z < V.TableFar;
            if (wasOver && _postPos.y < V.TableTop + V.RailHeight + V.BallR * .5f)
            {   // the raised rail keeps a low ball on the table
                float lim = V.FeltHalfWidth - V.BallR;
                if (Mathf.Abs(_postPos.x) > lim) { _postPos.x = Mathf.Sign(_postPos.x) * lim; _postVel.x *= -.5f; }
                if (_postPos.z > V.TableFar - V.BallR) { _postPos.z = V.TableFar - V.BallR; _postVel.z *= -.5f; }
                if (_postPos.z < V.TableNear + V.BallR) { _postPos.z = V.TableNear + V.BallR; _postVel.z *= -.5f; }
            }
            bool overTable = Mathf.Abs(_postPos.x) < V.FeltHalfWidth && _postPos.z > V.TableNear && _postPos.z < V.TableFar && _postPos.y > V.TableTop - .05f;
            float floor = (overTable ? V.TableTop : 0) + V.BallR;
            if (_postPos.y < floor && _postVel.y < 0)
            {
                _postPos.y = floor;
                if (-_postVel.y > .6f) Sfx.Play("table", Mathf.Clamp01(-_postVel.y / 4));
                _postVel.y = -_postVel.y * .55f; _postVel.x *= .8f; _postVel.z *= .8f;
            }
        }
        float _lastRimSfx;

        void UpdatePreview()
        {
            bool show = _g.Phase == PongPhase.Playing && !(_g.Flight?.Resolved ?? false);
            var s = _g.Preview();
            for (int i = 0; i < DotCount; i++)
            {
                _dots[i].gameObject.SetActive(show && i > 0);
                if (show) _dots[i].localPosition = V.W(PongGame.Position(s, s.Duration * i / (DotCount - 1)));
            }
            var land = V.W(s.Landing);
            int target = -1;
            for (int i = 0; i < PongGame.Cups.Length && target < 0; i++)
            {
                double gx = s.Landing.X - PongGame.Cups[i].X, gy = s.Landing.Y - PongGame.Cups[i].Y;
                if (_g.CupsUp[i] && Math.Sqrt(gx * gx + gy * gy) <= PongGame.HitRadius) target = i;
            }
            // Landing ring at the rim plane, where the estimator (and the ball) ends; gold when it sits in a cup's mouth,
            // with a glow ring on the felt round that cup, as in the renderings.
            float pulse = 1 + Mathf.Sin(_clock * 7f) * .04f;
            _landRing.SetActive(show); _landRing.transform.localPosition = land + Vector3.up * .006f;
            _landRing.transform.localScale = Vector3.one * LandRingSize * (target >= 0 ? pulse : 1);
            BeerPongArt.SetTint(_landRing, target >= 0 ? RingHit : RingMiss);
            _targetGlow.SetActive(show && target >= 0);
            if (target >= 0) _targetGlow.transform.localPosition = new Vector3((float)PongGame.Cups[target].X, V.TableTop + .009f, (float)PongGame.Cups[target].Y);
            // Launch ring under the resting ball and the pull-back band (longer pull = more power), opposite the aim
            bool aiming = _g.Phase == PongPhase.Playing && _g.Flight == null;
            _launchRing.SetActive(aiming); _band.SetActive(aiming && _g.Dragging);
            if (_g.Dragging)
            {
                float len = .2f + (float)_g.Power * .75f, yaw = (float)_g.Angle;
                var back = Quaternion.Euler(0, yaw, 0) * Vector3.back;
                _band.transform.localPosition = new Vector3(0, V.TableTop + .01f, 0) + back * (len / 2 + .08f);
                _band.transform.localRotation = Quaternion.Euler(0, yaw + 180, 0) * Quaternion.Euler(90, 0, 0);
                _band.transform.localScale = new Vector3(.2f, len, 1);
            }
            _hud.SetDistanceChip(show ? _cam.WorldToScreenPoint(transform.TransformPoint(land + Vector3.up * .2f)) : (Vector3?)null, PongGame.Feet(s.Range));
        }

        void UpdateCups()
        {
            for (int i = 0; i < _room.Cups.Length; i++)
            {
                var cup = _room.Cups[i];
                if (_g.CupsUp[i]) continue;
                if (_clearedAt[i] < 0) { _clearedAt[i] = _clock; _cleared[i].SetActive(true); }
                float k = Mathf.Clamp01((_clock - _clearedAt[i] - .3f) / .45f);
                if (k >= 1) { cup.SetActive(false); continue; }
                cup.transform.localScale = new Vector3(1 + k * .15f, 1 - k, 1 + k * .15f);
            }
        }

        /// <summary>Bootman stands at the left of the thrower's end, turned toward the rack, with the ball in his right
        /// hand: the hand holds the resting ball, draws back with it while the player pulls (the wind-up), flicks
        /// forward along the aim on release and follows through, then returns for the next ball. The arc therefore
        /// starts at his hand.</summary>
        void UpdateBootman(float dt)
        {
            _releaseT += dt;
            float windup = _g.Dragging ? .3f + .7f * (float)_g.Power : 0f;
            float release = _releaseT < .14f ? _releaseT / .14f : _releaseT < .6f ? 1f : Mathf.Clamp01(1 - (_releaseT - .6f) / .45f);
            _bootman.PoseThrow(windup * .25f, release * .5f);
            _bootman.transform.localRotation = Quaternion.Euler(0, 24 + (float)_g.Angle * .5f, 0);
            if (_armIk == null) return;
            var aim = Quaternion.Euler(0, (float)_g.Angle, 0) * Vector3.forward;
            var hold = Rest();
            var follow = V.W(new PongVec(0, 0, PongGame.Height)) + aim * .22f + Vector3.up * .12f;
            var ballAt = Vector3.Lerp(hold, follow, Mathf.SmoothStep(0, 1, release));
            // the wrist sits just behind and under the ball
            _armIk.Target = transform.TransformPoint(ballAt - aim * .07f + Vector3.down * .035f);
            _armIk.Weight = _g.Phase == PongPhase.Done ? 0 : 1;
        }
    }
}
