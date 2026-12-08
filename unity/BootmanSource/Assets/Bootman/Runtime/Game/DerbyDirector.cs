using System;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using B = Bootman.Game.BallparkView;

namespace Bootman.Game
{
    /// <summary>
    /// Home Run Derby at Bootman Field. DerbyGame (domain, "derby-v1") owns every rule: the pitch clock, swing timing,
    /// distances, outs, streaks and the buzzer. This class presents it in 3D: the pitch, the timing rings at the plate
    /// and the swing all read the same pitch clock (DerbyGame.PitchProgress / PlateTime), and the batted ball flies the
    /// distance and direction the domain decided. Runs on unscaled time while the host keeps the patrol paused.
    /// </summary>
    public class DerbyDirector : MonoBehaviour, IMiniGame
    {
        public const string GameId = "baseball";
        const int TrailDots = 22;
        public static string RecordsDirOverride; // tests use a temp folder

        bool _standalone, _exited;
        IMiniGameHost _host; IDisposable _pauseToken; MiniGameResult _lastResult; IRandom _rng;
        DerbyGame _g; Camera _cam; B.Built _park; PersonView _batter, _pitcher; DerbyHud _hud;
        Transform _ball; GameObject _shadow, _bat; readonly Transform[] _trail = new Transform[TrailDots];
        UnityEngine.Rendering.AmbientMode _ambMode; Color _ambSky, _ambEq, _ambGround;
        int _seenAttempts; DerbyPhase _seenPhase; float _swingT = 99f, _clock, _follow, _lastAspect;
        Vector3 _camPos; Quaternion _camRot;

        // ---------------------------------------------------------------- automation hooks (Play Mode tests)
        public DerbyGame Game => _g;
        public DerbyHud Hud => _hud;
        public Camera Camera => _cam;
        public PersonView Batter => _batter;
        public MiniGameResult LastResult => _lastResult;
        public Vector3 BallLocal => _ball.localPosition;
        public bool BallVisible => _ball.gameObject.activeSelf;
        public string BoardText => _park.BoardShot.text;
        public float BatLength { get { var r = _bat.GetComponentsInChildren<Renderer>(); var b = r[0].bounds; foreach (var x in r) b.Encapsulate(x.bounds); return b.size.magnitude; } }
        public bool ContactRingReady => _g.Phase == DerbyPhase.Playing && _g.Wait <= 0 && Math.Abs(_g.Time - _g.PlateTime) <= DerbyGame.Info(_g.Mode).HomeRunWindow;
        public void TestStart() => StartRound();
        public bool TestSwing() => DoSwing();
        public void TestReplay() => Replay();
        public void TestExit() => DoExit();
        public void Refit() { PlaceCamera(); _lastAspect = _cam.aspect; }

        public string Id => GameId;

        public static DerbyDirector Open(Transform parent, Vector3 origin, IMiniGameHost host, bool standalone = false, IRandom rng = null)
        {
            var go = new GameObject("HomeRunDerby");
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = origin;
            var d = go.AddComponent<DerbyDirector>();
            d._standalone = standalone; d._rng = rng ?? new SystemRandom();
            d.Build();
            d.Begin(host);
            return d;
        }

        public void Begin(IMiniGameHost host)
        {
            if (_host != null) return;
            _host = host ?? new BeerPongLocalHost(null, _standalone, RecordsDirOverride);
            _pauseToken = _host.Pause?.Pause("mini-game:" + GameId);
            NewGame(); ShowReady();
            Refit();
        }

        void Build()
        {
            _ambMode = RenderSettings.ambientMode; _ambSky = RenderSettings.ambientSkyColor; _ambEq = RenderSettings.ambientEquatorColor; _ambGround = RenderSettings.ambientGroundColor;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.5f, .52f, .62f); RenderSettings.ambientEquatorColor = new Color(.5f, .42f, .36f); RenderSettings.ambientGroundColor = new Color(.2f, .24f, .2f);

            _park = B.Build(transform);
            var sun = Shapes.Node("EveningSun", transform, Vector3.zero, new Vector3(38, -48, 0)).AddComponent<Light>();
            sun.type = LightType.Directional; sun.color = new Color(1f, .86f, .7f); sun.intensity = 1.15f; sun.shadows = LightShadows.Soft; sun.shadowStrength = .65f;

            // Batter: the one rigged Bootman, in his uniform, beside the plate facing it. Pitcher: a townsperson on the mound.
            _batter = PersonView.Build(transform, PersonView.Look.Bootman);
            _batter.transform.localPosition = new Vector3(-.95f, 0, .05f);
            _pitcher = PersonView.Build(transform, PersonView.Look.Driver, Mats.Hex("#eff0dc"), Mats.Hex("#d9d9cf"));
            _pitcher.name = "Pitcher"; _pitcher.transform.localPosition = new Vector3(0, .23f, B.MoundZ); _pitcher.transform.localRotation = Quaternion.Euler(0, 180, 0);
            var wood = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#e8c58a"), new Vector2(1, 1), .5f);
            _bat = Shapes.Node("Bat", _batter.HandR, Vector3.zero);
            // The rig's hand bones carry the FBX import scale; cancel it so the bat is 0.9 m, not 90 m.
            var hs = _batter.HandR.lossyScale;
            _bat.transform.localScale = new Vector3(1 / Mathf.Max(1e-4f, Mathf.Abs(hs.x)), 1 / Mathf.Max(1e-4f, Mathf.Abs(hs.y)), 1 / Mathf.Max(1e-4f, Mathf.Abs(hs.z)));
            Shapes.Cyl("Barrel", _bat.transform, new Vector3(0, -.52f, 0), .07f, .62f, wood);
            Shapes.Cyl("Handle", _bat.transform, new Vector3(0, -.1f, 0), .04f, .3f, wood);

            _ball = Shapes.Ball("Baseball", transform, Vector3.zero, Vector3.one * .074f, Mats.Get("#fff9e7", .5f)).transform;
            _shadow = BeerPongArt.FlatDecal("BallShadow", transform, Vector3.zero, Vector2.one * .3f, BeerPongArt.SoftDisc, new Color(0, .05f, .08f, .55f), 1);
            var dotMat = Mats.Get(Mats.Hex("#ffdb6c"), .2f, false, true);
            for (int i = 0; i < TrailDots; i++) _trail[i] = Shapes.Ball("TrailDot", transform, Vector3.zero, Vector3.one * .3f, dotMat).transform;

            var camGo = new GameObject("DerbyCamera"); camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.nearClipPlane = .1f; _cam.farClipPlane = 1600; _cam.depth = 5;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(.3f, .3f, .42f);
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>();
            if (_standalone) camGo.tag = "MainCamera";

            _hud = DerbyHud.Create(transform);
            _hud.Swing += () => DoSwing();
            _hud.ModeChosen += m => { if (_g.SetMode(m)) Sfx.Play("click"); };
            _hud.ToggleMute += () => { Sfx.Muted = !Sfx.Muted; _hud.SetMute(Sfx.Muted); Sfx.Play("click"); };
            _hud.Exit += DoExit;
            _hud.SetMute(Sfx.Muted);
        }

        void OnDestroy()
        {
            _pauseToken?.Dispose(); _pauseToken = null;
            RenderSettings.ambientMode = _ambMode; RenderSettings.ambientSkyColor = _ambSky; RenderSettings.ambientEquatorColor = _ambEq; RenderSettings.ambientGroundColor = _ambGround;
        }

        // ---------------------------------------------------------------- camera

        /// <summary>Behind and above the plate looking out to centre field (the web game's view): batter on the left,
        /// pitcher in the middle, the whole fence and scoreboard above. Portrait uses a taller field of view.</summary>
        void PlaceCamera()
        {
            bool portrait = _cam.aspect < 1;
            _cam.fieldOfView = portrait ? 62 : 44;
            _camPos = portrait ? new Vector3(.35f, 3.4f, -7.4f) : new Vector3(.5f, 2.5f, -5.6f);
            _camRot = Quaternion.LookRotation(new Vector3(0, portrait ? 3.2f : 2.6f, 30) - _camPos);
            _cam.transform.localPosition = _camPos; _cam.transform.localRotation = _camRot;
        }

        // ---------------------------------------------------------------- flow

        void NewGame()
        {
            _g = new DerbyGame(_rng); _seenAttempts = 0; _seenPhase = _g.Phase; _swingT = 99f; _follow = 0;
            _park.BoardShot.text = "CLEAR THE FENCE";
        }

        void ShowReady()
        {
            var q = SideQuests.Get(GameId); int best = _host.BestScore(GameId), played = _host.TimesPlayed(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag, q.Rule + " Swing when the ball reaches home plate. Contact is easier to time; Power goes farther.",
                played > 0 ? $"Best: {best / DerbyGame.PointsPerHomer} home runs · Derbies played: {played}" : "First trip to the plate. Bootman Field is watching.",
                new SheetButton { Label = "PLAY BALL  ▶", Style = ButtonStyle.Gold, OnClick = StartRound },
                new SheetButton { Label = _standalone ? "EXIT" : "BACK TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        void StartRound()
        {
            if (_g.Phase == DerbyPhase.Done) NewGame();
            if (!_g.Start()) return;
            _hud.HideOverlay(); _hud.SetPlayVisible(true); _hud.FocusInput(); Sfx.Play("click");
        }

        void Replay() { NewGame(); StartRound(); }

        void ShowDone()
        {
            bool newBest = _lastResult != null && _lastResult.NewBest && _g.Score > 0;
            int best = Mathf.Max(_host.BestScore(GameId), _g.Score), played = _host.TimesPlayed(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard($"{_g.HomeRuns} HOME RUN{(_g.HomeRuns == 1 ? "" : "S")}", "HOME RUN DERBY · BOOTMAN FIELD",
                $"{_g.Result}  Longest HR: {_g.LongestText} · Best streak: {_g.BestStreak} · Pitches: {_g.Attempts}",
                (newBest ? "NEW BEST!  " : "") + $"Best: {best / DerbyGame.PointsPerHomer} home runs · Derbies played: {played}",
                new SheetButton { Label = "REPLAY", Style = ButtonStyle.Gold, OnClick = Replay },
                new SheetButton { Label = _standalone ? "EXIT" : "RETURN TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        MiniGameResult MakeResult(MiniGameOutcome outcome) => new MiniGameResult
        {
            GameId = GameId, Outcome = outcome, Score = _g.Score, MaxScore = DerbyGame.MaxScore, RulesId = DerbyGame.RulesId,
            Summary = outcome == MiniGameOutcome.Finished ? $"{_g.HomeRuns} home run{(_g.HomeRuns == 1 ? "" : "s")}" + (_g.Longest > 0 ? $", longest {_g.Longest} ft" : "") : "Left the derby mid-round"
        };

        void RecordRound()
        {
            if (_g.Recorded) return;
            _g.Recorded = true;
            var r = MakeResult(MiniGameOutcome.Finished); r.NewBest = _host.Record(r); _lastResult = r;
        }

        void DoExit()
        {
            // Leaving mid-derby (even with a ball in the air) abandons it; the host is told exactly once.
            if (_exited) return;
            _exited = true;
            var result = _g.Phase == DerbyPhase.Done && _lastResult != null ? _lastResult : MakeResult(MiniGameOutcome.Abandoned);
            if (result.Outcome == MiniGameOutcome.Abandoned) result.Score = 0;
            _pauseToken?.Dispose(); _pauseToken = null;
            _host.Exit(result);
        }

        bool DoSwing()
        {
            if (_g == null || !_g.Swing()) return false;
            _swingT = 0; return true;
        }

        void OnSwingResolved()
        {
            var s = _g.LastShot; if (s == null) return;
            bool swung = _swingT < .5f; // false when the pitch simply went by
            if (s.Distance > 0)
            {
                Sfx.Play("bat");
                _park.BoardShot.text = s.Distance + " FT";
                if (s.HomeRun) { Sfx.Play("cheer", .8f); _hud.ShowBanner("HOME RUN!", true, 1.6f, s.Distance + " ft" + (_g.Streak > 1 ? $"  ·  {_g.Streak} in a row" : "") + (s.Timing == DerbyTiming.Perfect ? "  ·  perfect timing" : "")); }
                else if (s.Foul) _hud.ShowBanner("FOUL BALL", false, 1.3f, s.Timing == DerbyTiming.Early ? "a little early" : "a little late");
                else _hud.ShowBanner("SHORT OF THE FENCE", false, 1.3f, $"{s.Distance} ft of {s.Fence} ft");
            }
            else
            {
                Sfx.Play(swung ? "throw" : "mitt");
                _hud.ShowBanner(swung ? (s.Timing == DerbyTiming.Early ? "TOO EARLY" : "TOO LATE") : "STRIKE", false, .9f, swung ? "swing and a miss" : "pitch went by");
            }
        }

        // ---------------------------------------------------------------- frame

        void Update()
        {
            if (_host == null || _exited) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f); _clock += dt; _swingT += dt;
            if (_cam.aspect != _lastAspect) Refit();
            _g.Step(dt);
            if (_g.Attempts != _seenAttempts) { _seenAttempts = _g.Attempts; OnSwingResolved(); }
            if (_g.Phase == DerbyPhase.Done) RecordRound();
            if (_seenPhase != _g.Phase)
            {
                if (_g.Phase == DerbyPhase.Done) { Sfx.Play(_g.HomeRuns > 0 ? "cheer" : "buzzer"); ShowDone(); }
                _seenPhase = _g.Phase;
            }
            UpdateBall(); UpdateRings(); UpdatePeople(dt); UpdateCamera(dt);
            _hud.SetStats(_g);
        }

        public bool Flying => _g.Wait > 0 && _g.LastShot != null && _g.LastShot.Distance > 0;
        float FlightT => Mathf.Clamp01(1 - (float)(_g.Wait / _g.ShotDuration));

        /// <summary>Where a batted ball is at t (0..1 of its flight): straight along the spray angle to the distance the
        /// domain gave it, on a sine arc. Home runs come down into the bleachers behind the wall.</summary>
        public static Vector3 FlightPoint(DerbyShot s, float t)
        {
            var ground = B.OnField((float)s.Spray, s.Distance * t);
            float apex = Mathf.Max(4f, s.Distance * B.Ft * .24f);
            ground.y = 1f * (1 - t) + Mathf.Sin(t * Mathf.PI) * apex + (s.HomeRun ? (B.WallHeight + 2.5f) * t : 0);
            return ground;
        }

        /// <summary>Where the pitch is at a pitch progress (0 = release, 1 = plate, beyond = past the batter).</summary>
        public static Vector3 PitchPoint(DerbyPitch p, float progress)
        {
            float c = Mathf.Clamp01(progress), bend = Mathf.Sin(Mathf.PI * c);
            return new Vector3(bend * (float)p.Break / 34f * .9f, Mathf.Lerp(1.85f, .95f, progress) + bend * .28f, B.ReleaseZ * (1 - progress));
        }

        void UpdateBall()
        {
            Vector3 pos; bool show = true; float size = .074f;
            if (Flying)
            {
                var s = _g.LastShot; float t = FlightT; pos = FlightPoint(s, t);
                size = .16f + pos.magnitude * .011f; // keep the ball readable all the way to the fence
                for (int i = 0; i < TrailDots; i++)
                {
                    float ti = (i + 1) / (float)(TrailDots + 1); bool on = ti < t;
                    _trail[i].gameObject.SetActive(on);
                    if (on) { var tp = FlightPoint(s, ti); _trail[i].localPosition = tp; _trail[i].localScale = Vector3.one * (.1f + tp.magnitude * .006f); }
                }
            }
            else
            {
                for (int i = 0; i < TrailDots; i++) _trail[i].gameObject.SetActive(false);
                if (_g.Phase == DerbyPhase.Playing && _g.Wait <= 0) { pos = PitchPoint(_g.Pitch, (float)Math.Min(1.18, _g.PitchProgress)); size = .1f; }
                else { pos = PitchPoint(_g.Pitch ?? _g.PitchDeck[0], 0); show = _g.Phase != DerbyPhase.Playing; } // swing and a miss: ball is in the mitt
            }
            _ball.gameObject.SetActive(show); _ball.localPosition = pos; _ball.localScale = Vector3.one * size;
            _shadow.SetActive(show); _shadow.transform.localPosition = new Vector3(pos.x, pos.z > B.MoundZ - 3 && pos.z < B.MoundZ + 3 ? .26f : .03f, pos.z);
            float sc = size * 2.4f + pos.y * .05f; _shadow.transform.localScale = new Vector3(sc, sc, 1);
        }

        /// <summary>Timing cue at the plate, as in the web game: the contact ring turns green and bold while a swing would
        /// be a home run. A second ring closes in on it as the pitch arrives (same pitch clock).</summary>
        void UpdateRings()
        {
            bool live = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0;
            _park.ContactRing.SetActive(_g.Phase == DerbyPhase.Playing);
            BeerPongArt.SetTint(_park.ContactRing, ContactRingReady ? new Color(.7f, 1f, .68f, 1f) : new Color(1f, .88f, .55f, .5f));
            _park.ContactRing.transform.localScale = Vector3.one * (ContactRingReady ? 1.7f : 1.5f);
            float p = (float)_g.PitchProgress;
            bool approach = live && p > 0 && p < 1;
            _park.ApproachRing.SetActive(approach);
            if (approach)
            {
                _park.ApproachRing.transform.localScale = Vector3.one * (1.5f + (1 - p) * 4.5f);
                BeerPongArt.SetTint(_park.ApproachRing, new Color(1, 1, 1, .15f + p * .55f));
            }
        }

        void UpdatePeople(float dt)
        {
            // Batter: stance facing the plate; the swing turns the whole body through the zone with the arms extended.
            float sw = _swingT < .13f ? _swingT / .13f : _swingT < .55f ? 1f : Mathf.Clamp01(1 - (_swingT - .55f) / .35f);
            float load = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0 ? Mathf.Clamp01((float)_g.PitchProgress * 1.4f) * (1 - sw) : 0;
            float yaw = 90 + 28 * load + Mathf.Lerp(0, -135, sw);
            _batter.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            if (_batter.UsesRiggedModel)
            {
                float ua = Mathf.Lerp(-52, -84, sw), fa = Mathf.Lerp(-105, -6, sw);
                _batter.Rig.ApplyFull(.07f + load * .03f, 6 + sw * 10, -10, 12, 8, 10, ua + 6, ua, 4, 4, fa + 10, fa, 0);
            }
            else _batter.Pose(0, 0, .35f + sw * .65f, 0, 0, dt);

            // Pitcher: wind up during the delay, release as the pitch leaves, recover.
            float pw = 0, pr = 0;
            if (_g.Phase == DerbyPhase.Playing && _g.Wait <= 0)
            {
                float since = (float)(_g.Time - _g.Turn), delay = (float)_g.Pitch.Delay;
                pw = Mathf.Clamp01(since / delay); pr = Mathf.Clamp01((since - delay + .08f) / .16f) * Mathf.Clamp01(1.4f - (since - delay));
                if (since > delay) pw = Mathf.Clamp01(1 - (since - delay) / .2f);
            }
            _pitcher.PoseThrow(pw, pr);
        }

        void UpdateCamera(float dt)
        {
            // Follow a batted ball: ease the view toward it, then settle back for the next pitch.
            _follow = Mathf.MoveTowards(_follow, Flying ? 1 : 0, dt / (Flying ? .35f : .5f));
            float k = Mathf.SmoothStep(0, 1, _follow) * .8f;
            var look = Quaternion.LookRotation(_ball.localPosition - _camPos);
            _cam.transform.localRotation = Quaternion.Slerp(_camRot, look, Flying ? k : k * .5f);
            _cam.transform.localPosition = _camPos;
        }
    }
}
