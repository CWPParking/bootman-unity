using System;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using B = Bootman.Game.BallparkView;

namespace Bootman.Game
{
    /// <summary>
    /// Home Run Derby at Riverdale Field, seen through Bootman's eyes. DerbyGame (domain, "derby-v1") owns every rule:
    /// the pitch clock, swing timing, the power slider, distances, outs, streaks and the buzzer. This class presents it
    /// in first person: Bootman's arms and bat in front of the camera, the pitch coming in, the timing rings at the
    /// contact point and the swing all read the same pitch clock (DerbyGame.PitchProgress / PlateTime), and the batted
    /// ball flies the distance and direction the domain decided. Runs on unscaled time while the host keeps the patrol
    /// paused.
    /// </summary>
    public class DerbyDirector : MonoBehaviour, IMiniGame
    {
        public const string GameId = "baseball";
        const int TrailDots = 22;
        public static string RecordsDirOverride; // tests use a temp folder

        bool _standalone, _exited;
        IMiniGameHost _host; IDisposable _pauseToken; MiniGameResult _lastResult; IRandom _rng;
        DerbyGame _g; Camera _cam; B.Built _park; PersonView _pitcher; DerbyHud _hud;
        Transform _ball; GameObject _shadow, _bat; Transform _sleeveL, _sleeveR, _foreL, _foreR, _handL, _handR, _watch, _watchFace; readonly Transform[] _trail = new Transform[TrailDots];
        UnityEngine.Rendering.AmbientMode _ambMode; Color _ambSky, _ambEq, _ambGround;
        const int TrailPoints = 40; LineRenderer _trailLine; readonly Vector3[] _trailPts = new Vector3[TrailPoints];
        bool _hitHold;
        const int Bursts = 6, SparksPerBurst = 22;
        readonly Transform[] _sparks = new Transform[Bursts * SparksPerBurst]; float _fireT = 99f; bool _celebrated;
        /// <summary>Longest homer of this play session (across replays): beating it earns the NEW PERSONAL BEST ribbon.</summary>
        public static int SessionLongest;
        int _seenAttempts; DerbyPhase _seenPhase; float _swingT = 99f, _clock, _follow, _lastAspect;
        Vector3 _camPos; Quaternion _camRot;

        // ---------------------------------------------------------------- automation hooks (Play Mode tests)
        public DerbyGame Game => _g;
        public DerbyHud Hud => _hud;
        public Camera Camera => _cam;
        public MiniGameResult LastResult => _lastResult;
        public Vector3 BallLocal => _ball.localPosition;
        public bool BallVisible => _ball.gameObject.activeSelf;
        public string BoardText => _park.BoardShot.Text;
        /// <summary>World positions of the bat's knob and barrel end (first-person rig).</summary>
        public Vector3 BatKnob => _bat.transform.position;
        public Vector3 BatTip => _bat.transform.TransformPoint(0, BatLen, 0);
        public const float MaxBatLength = BatLen * RigScale + .1f;
        public bool TestSetPower(float p) => _g.SetPower(p);
        /// <summary>Where the bat meets the ball on the barrel (world). The golden trail starts here.</summary>
        public Vector3 SweetSpot => _bat.transform.TransformPoint(0, SweetAlong, 0);
        public bool TrailVisible => _trailLine.enabled;
        public Vector3 TrailStart => _trailLine.GetPosition(0);
        public Vector3 TrailEnd => _trailLine.GetPosition(_trailLine.positionCount - 1);
        public bool FireworksActive => _fireT < FireworksSeconds;
        public int SparksVisible { get { int n = 0; foreach (var t in _sparks) if (t.gameObject.activeSelf) n++; return n; } }
        public float BatLength { get { var r = _bat.GetComponentsInChildren<Renderer>(); var b = r[0].bounds; foreach (var x in r) b.Encapsulate(x.bounds); return b.size.magnitude; } }
        public bool ContactRingReady => _g.Phase == DerbyPhase.Playing && _g.Wait <= 0 && Math.Abs(_g.Time - _g.PlateTime) <= _g.Current.HomeRunWindow;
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
            RenderSettings.ambientSkyColor = new Color(.66f, .6f, .72f); RenderSettings.ambientEquatorColor = new Color(.62f, .5f, .44f); RenderSettings.ambientGroundColor = new Color(.3f, .29f, .24f);

            _park = B.Build(transform);
            var sun = Shapes.Node("EveningSun", transform, Vector3.zero, new Vector3(24, 112, 0)).AddComponent<Light>();
            sun.type = LightType.Directional; sun.color = new Color(1f, .82f, .62f); sun.intensity = 1.2f; sun.shadows = LightShadows.Soft; sun.shadowStrength = .65f;

            // Pitcher: a townsperson in greys on the mound.
            _pitcher = PersonView.Build(transform, PersonView.Look.Driver, Mats.Hex("#d5d8dc"), Mats.Hex("#c9ccd0"));
            _pitcher.name = "Pitcher"; _pitcher.transform.localPosition = new Vector3(0, .23f, B.MoundZ); _pitcher.transform.localRotation = Quaternion.Euler(0, 180, 0);
            BuildFirstPerson();

            _ball = Shapes.Ball("Baseball", transform, Vector3.zero, Vector3.one * .074f, Mats.Get("#fff9e7", .5f)).transform;
            _shadow = BeerPongArt.FlatDecal("BallShadow", transform, Vector3.zero, Vector2.one * .3f, BeerPongArt.SoftDisc, new Color(0, .05f, .08f, .55f), 1);
            var dotMat = Mats.Get(Mats.Hex("#ffdb6c"), .2f, false, true);
            for (int i = 0; i < TrailDots; i++) _trail[i] = Shapes.Ball("TrailDot", transform, Vector3.zero, Vector3.one * .3f, dotMat).transform;

            // Golden trail: one glowing line from the bat's sweet spot to the ball, thin at the bat and wider at the ball.
            var lineGo = Shapes.Node("BallTrail", transform, Vector3.zero);
            _trailLine = lineGo.AddComponent<LineRenderer>();
            _trailLine.useWorldSpace = true; _trailLine.sharedMaterial = BeerPongArt.DecalMaterial(Texture2D.whiteTexture, Color.white);
            _trailLine.startColor = new Color(1f, .8f, .25f, .95f); _trailLine.endColor = new Color(1f, .93f, .6f, .95f);
            _trailLine.numCapVertices = 4; _trailLine.numCornerVertices = 2; _trailLine.alignment = LineAlignment.View;
            _trailLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; _trailLine.receiveShadows = false; _trailLine.enabled = false;

            var gold = Mats.Get(new Color(1f, .82f, .35f), .2f, false, true); var teal = Mats.Get(new Color(.45f, 1f, .85f), .2f, false, true); var white = Mats.Get(new Color(1f, .97f, .9f), .2f, false, true);
            for (int i = 0; i < _sparks.Length; i++)
            {
                int burst = i / SparksPerBurst;
                _sparks[i] = Shapes.Ball("Spark", transform, Vector3.zero, Vector3.one, i % 7 == 0 ? white : burst % 3 == 1 ? teal : gold).transform;
                BeerPongArt.NoShadows(_sparks[i].gameObject); _sparks[i].gameObject.SetActive(false);
            }

            var camGo = new GameObject("DerbyCamera"); camGo.transform.SetParent(transform, false);
            _cam = camGo.AddComponent<Camera>();
            _cam.nearClipPlane = .06f; _cam.farClipPlane = 2400; _cam.depth = 5;
            _cam.clearFlags = CameraClearFlags.SolidColor; _cam.backgroundColor = new Color(.62f, .56f, .72f);
            if (FindAnyObjectByType<AudioListener>() == null) camGo.AddComponent<AudioListener>();
            if (_standalone) camGo.tag = "MainCamera";

            _hud = DerbyHud.Create(transform);
            _hud.Swing += () => DoSwing();
            _hud.PowerChanged += p => _g.SetPower(p);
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

        /// <summary>Bootman's eye line from the left-hand batter's box side: pitcher and mound ahead, the plate low on
        /// the right, the whole outfield wall and scoreboard above. Portrait uses a taller field of view.</summary>
        void PlaceCamera()
        {
            bool portrait = _cam.aspect < 1;
            _cam.fieldOfView = portrait ? 72 : 46;
            _camPos = Eye;
            _camRot = Quaternion.LookRotation(new Vector3(.5f, portrait ? -1.4f : -2.0f, 18) - _camPos);
            _cam.transform.localPosition = _camPos; _cam.transform.localRotation = _camRot;
        }

        // ---------------------------------------------------------------- first-person arms and bat

        const float BatLen = .86f, SweetAlong = .62f;
        /// <summary>The arms and bat are drawn larger than life (scaled about the sweet spot, which stays on the ball's
        /// path) so they fill the view the way they do in the reference art.</summary>
        const float RigScale = 1.5f;
        readonly Transform[] _knuckles = new Transform[8];
        static readonly Vector3 Eye = new Vector3(-.74f, 1.5f, -2.2f);
        static readonly Vector3 ShoulderL = Eye + new Vector3(-.62f, -.36f, .2f), ShoulderR = Eye + new Vector3(.2f, -.74f, .1f);
        // Swing key frames: where the hands are and where the bat points (ready, contact over the plate, follow-through).
        static readonly Vector3 GripReady = new Vector3(-.66f, 1.02f, -.62f), GripContact = new Vector3(-.5f, 1.0f, -.2f), GripThrough = new Vector3(-1.02f, 1.28f, -.8f);
        static readonly Vector3 AimReady = new Vector3(.95f, .22f, -.25f), AimContact = new Vector3(1f, -.02f, .2f), AimThrough = new Vector3(-.72f, .42f, -.55f);

        void BuildFirstPerson()
        {
            var navy = Mats.Get("#16233f", .15f); var skin = Mats.Get("#d9a47c", .3f); var black = Mats.Get("#17181a", .5f);
            var wood = BeerPongArt.Textured(BeerPongArt.Wood, Mats.Hex("#d9a868"), new Vector2(1, 1), .45f);
            Transform Part(string n, Material m, PrimitiveType t = PrimitiveType.Cylinder) => Shapes.Prim(t, n, transform, Vector3.zero, Vector3.one, m).transform;
            _sleeveL = Part("SleeveL", navy); _sleeveR = Part("SleeveR", navy); _foreL = Part("ForearmL", skin); _foreR = Part("ForearmR", skin);
            _handL = Part("HandL", skin, PrimitiveType.Sphere); _handR = Part("HandR", skin, PrimitiveType.Sphere);
            for (int i = 0; i < _knuckles.Length; i++) _knuckles[i] = Part("Finger", skin, PrimitiveType.Sphere);
            _watch = Part("WatchBand", black); _watchFace = Part("WatchFace", Mats.Get("#2a2d31", .8f, true));
            _bat = Shapes.Node("Bat", transform, Vector3.zero);
            Shapes.Cyl("Knob", _bat.transform, new Vector3(0, .012f, 0), .058f, .024f, wood);
            Shapes.Cyl("Handle", _bat.transform, new Vector3(0, .2f, 0), .032f, .38f, wood);
            Shapes.Cyl("Taper", _bat.transform, new Vector3(0, .46f, 0), .046f, .16f, wood);
            Shapes.Cyl("Barrel", _bat.transform, new Vector3(0, .69f, 0), .066f, .32f, wood);
            Shapes.Ball("BarrelEnd", _bat.transform, new Vector3(0, .85f, 0), new Vector3(.066f, .03f, .066f), wood);
        }

        static void Segment(Transform t, Vector3 a, Vector3 b, float diameter)
        {
            var v = b - a; t.localPosition = (a + b) / 2; t.localRotation = Quaternion.FromToRotation(Vector3.up, v.normalized); t.localScale = new Vector3(diameter, v.magnitude / 2, diameter);
        }

        /// <summary>Hands and bat direction at a swing phase: 0 = ready, 1 = contact, 2 = follow-through.</summary>
        public static void SwingPose(float phase, out Vector3 grip, out Vector3 aim)
        {
            phase = Mathf.Clamp(phase, 0, 2);
            if (phase <= 1) { float k = phase * phase; grip = Vector3.Lerp(GripReady, GripContact, k); aim = Vector3.Slerp(AimReady.normalized, AimContact.normalized, k); }
            else { float k = Mathf.SmoothStep(0, 1, phase - 1); grip = Vector3.Lerp(GripContact, GripThrough, k); aim = Vector3.Slerp(AimContact.normalized, AimThrough.normalized, k); }
        }

        void UpdateFirstPerson()
        {
            // Swing: to contact in 0.11 s, through in the next 0.2 s, hold, then back to ready. Loading as the pitch comes in.
            float phase = _swingT < .11f ? _swingT / .11f : _swingT < .31f ? 1 + (_swingT - .11f) / .2f : _swingT < .7f ? 2 : Mathf.Lerp(2, 0, Mathf.Clamp01((_swingT - .7f) / .3f));
            // A batted ball: the bat stays level where it met the ball (the trail starts on its barrel) until the ball is down.
            if (Flying) { _hitHold = true; phase = Mathf.Clamp01(_swingT / .11f); }
            else if (_hitHold) { _hitHold = false; _swingT = 99f; phase = 0; }
            float load = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0 ? Mathf.Clamp01((float)_g.PitchProgress * 1.3f) : 0;
            SwingPose(phase, out var grip, out var aim);
            if (phase < .01f) { grip += new Vector3(-.05f, .03f, -.07f) * load + new Vector3(0, Mathf.Sin(_clock * 2.2f) * .008f, 0); aim = (aim + new Vector3(-.06f, 0, -.1f) * load).normalized; }
            const float K = RigScale;
            var knob = grip + aim * SweetAlong * (1 - K); // scale about the sweet spot
            _bat.transform.localPosition = knob; _bat.transform.localRotation = Quaternion.FromToRotation(Vector3.up, aim); _bat.transform.localScale = Vector3.one * K;
            Vector3 hl = knob + aim * .05f * K, hr = knob + aim * .145f * K;
            _handL.localPosition = hl; _handR.localPosition = hr; _handL.localScale = _handR.localScale = new Vector3(.115f, .095f, .12f) * K;
            _handL.localRotation = _handR.localRotation = _bat.transform.localRotation;
            // Fingers: four per fist, each a flattened band wrapped over the handle on the side the player sees
            var toEye = Eye - knob; toEye -= aim * Vector3.Dot(toEye, aim); toEye = toEye.normalized;
            var fingerRot = Quaternion.LookRotation(toEye, aim);
            for (int i = 0; i < 8; i++)
            {
                var c = i < 4 ? hl : hr; int f = i % 4;
                _knuckles[i].localPosition = c + aim * ((f - 1.5f) * .023f * K) + toEye * .034f * K;
                _knuckles[i].localRotation = fingerRot; _knuckles[i].localScale = new Vector3(.082f, .021f, .05f) * K;
            }
            Vector3 wl = hl + (ShoulderL - hl).normalized * .05f * K, wr = hr + (ShoulderR - hr).normalized * .05f * K;
            Segment(_sleeveL, ShoulderL, Vector3.Lerp(ShoulderL, wl, .52f), .17f * K); Segment(_foreL, Vector3.Lerp(ShoulderL, wl, .46f), wl, .095f * K);
            Segment(_sleeveR, ShoulderR, Vector3.Lerp(ShoulderR, wr, .6f), .17f * K); Segment(_foreR, Vector3.Lerp(ShoulderR, wr, .54f), wr, .095f * K);
            // Black watch on the left wrist
            var along = (wl - ShoulderL).normalized;
            Segment(_watch, wl - along * .1f * K, wl - along * .055f * K, .112f * K);
            var up = Vector3.Cross(along, Vector3.Cross(Vector3.up, along)).normalized;
            Segment(_watchFace, wl - along * .0775f * K + up * .05f * K, wl - along * .0775f * K + up * .066f * K, .062f * K);
        }

        // ---------------------------------------------------------------- flow

        void NewGame()
        {
            _g = new DerbyGame(_rng); _fireT = 99f; _celebrated = true; _seenAttempts = 0; _seenPhase = _g.Phase; _swingT = 99f; _follow = 0;
            _park.BoardShot.Set("CLEAR THE FENCE");
        }

        void ShowReady()
        {
            var q = SideQuests.Get(GameId); int best = _host.BestScore(GameId), played = _host.TimesPlayed(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag, q.Rule + " Swing when the ball reaches home plate. Slide POWER toward CONTROL for easier timing or toward MAX for longer hits.",
                played > 0 ? $"Best: {best / DerbyGame.PointsPerHomer} home runs · Derbies played: {played}" : "First trip to the plate. Riverdale Field is watching.",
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
            _hud.ShowCard($"{_g.HomeRuns} HOME RUN{(_g.HomeRuns == 1 ? "" : "S")}", "HOME RUN DERBY · " + B.FieldName,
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
                _park.BoardShot.Set(s.Distance + " FT");
                // The call at contact; the HOME RUN! celebration follows as the ball clears the wall (see UpdateCelebration).
                string ev = "EXIT VELOCITY " + DerbyGame.ExitVelocityMph(s.Distance) + " MPH";
                if (s.HomeRun) { _celebrated = false; _hud.ShowBanner(s.Timing == DerbyTiming.Perfect ? "PERFECT!" : "GOING, GOING...", true, 1f, ev); }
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
            UpdateBall(); UpdateRings(); UpdatePeople(dt); UpdateFirstPerson(); UpdateCelebration(dt); UpdateCamera(dt);
            _hud.SetStats(_g);
        }

        const float FireworksSeconds = 2.4f;

        /// <summary>Home-run celebration: once the ball is past the top of its arc the big HOME RUN! call goes up with
        /// the distance (and NEW PERSONAL BEST! when it beats the session's longest), the crowd roars, the scoreboard
        /// flashes and fireworks go off over the outfield.</summary>
        void UpdateCelebration(float dt)
        {
            var s = _g.LastShot;
            if (!_celebrated && s != null && s.HomeRun && (!Flying || FlightT >= .42f))
            {
                _celebrated = true; _fireT = 0;
                bool best = s.Distance > SessionLongest; if (best) SessionLongest = s.Distance;
                Sfx.Play("cheer", .9f);
                _hud.ShowBanner("HOME RUN!", true, 1.9f, _g.Streak > 1 ? _g.Streak + " IN A ROW" : null, s.Distance + " FT", best ? "NEW PERSONAL BEST!" : null, true);
            }
            _fireT += dt;
            bool on = _fireT < FireworksSeconds;
            if (on && s != null && s.HomeRun) _park.BoardShot.Set((int)(_fireT / .32f) % 2 == 0 ? "HOME RUN!" : s.Distance + " FT");
            else if (!on && _fireT - dt < FireworksSeconds && s != null && s.HomeRun) _park.BoardShot.Set(s.Distance + " FT");
            for (int i = 0; i < _sparks.Length; i++)
            {
                int burst = i / SparksPerBurst, k = i % SparksPerBurst;
                float t = (_fireT - burst * .22f) / 1.25f; bool show = on && t > 0 && t < 1;
                _sparks[i].gameObject.SetActive(show);
                if (!show) continue;
                // Bursts spread across the sky above the outfield wall; sparks fly out on a sphere and sag as they fade.
                float spray = -.62f + burst * .27f + (burst % 2) * .08f, height = 34 + (burst * 37 % 5) * 6;
                var centre = B.OnField(spray, B.FenceFeet(spray)) + B.Dir(spray) * 55 + Vector3.up * height;
                float a = k * 2.399963f, z = 1 - 2 * (k + .5f) / SparksPerBurst, r = Mathf.Sqrt(1 - z * z);
                var dir = new Vector3(Mathf.Cos(a) * r, z, Mathf.Sin(a) * r);
                float reach = (15 + (burst % 3) * 5f) * (1 - (1 - t) * (1 - t));
                _sparks[i].localPosition = centre + dir * reach + Vector3.down * (t * t * 5);
                _sparks[i].localScale = Vector3.one * Mathf.Lerp(2.3f, .4f, t * t);
            }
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
                    float ti = (i + 1) / (float)(TrailDots + 1); bool on = false && ti < t; // the golden line replaces the dots
                    _trail[i].gameObject.SetActive(on);
                    if (on) { var tp = FlightPoint(s, ti); _trail[i].localPosition = tp; _trail[i].localScale = Vector3.one * (.1f + tp.magnitude * .006f); }
                }
            }
            else
            {
                for (int i = 0; i < TrailDots; i++) _trail[i].gameObject.SetActive(false);
                if (_g.Phase == DerbyPhase.Playing && _g.Wait <= 0) { pos = PitchPoint(_g.Pitch, (float)Math.Min(1.18, _g.PitchProgress)); size = .11f; }
                else { pos = PitchPoint(_g.Pitch ?? _g.PitchDeck[0], 0); show = _g.Phase != DerbyPhase.Playing; } // swing and a miss: ball is in the mitt
            }
            UpdateTrail();
            _ball.gameObject.SetActive(show); _ball.localPosition = pos; _ball.localScale = Vector3.one * size;
            _shadow.SetActive(show); _shadow.transform.localPosition = new Vector3(pos.x, pos.z > B.MoundZ - 3 && pos.z < B.MoundZ + 3 ? .26f : .03f, pos.z);
            float sc = size * 2.4f + pos.y * .05f; _shadow.transform.localScale = new Vector3(sc, sc, 1);
        }

        /// <summary>The line runs from the sweet spot on the barrel along the exact flight path to the ball.</summary>
        void UpdateTrail()
        {
            bool on = Flying && FlightT > .01f; _trailLine.enabled = on;
            if (!on) return;
            var s = _g.LastShot; float t = FlightT; var start = transform.InverseTransformPoint(SweetSpot);
            for (int i = 0; i < TrailPoints; i++)
            {
                float u = i / (float)(TrailPoints - 1); var p = FlightPoint(s, t * u);
                // ease the first stretch from the barrel onto the flight path so the line leaves the bat cleanly
                _trailPts[i] = transform.TransformPoint(Vector3.Lerp(start, p, Mathf.Clamp01(t * u / .06f)));
            }
            _trailLine.positionCount = TrailPoints; _trailLine.SetPositions(_trailPts);
            float far = FlightPoint(s, t).magnitude;
            _trailLine.startWidth = .03f; _trailLine.endWidth = .04f + far * .0045f;
        }

        /// <summary>Timing cue at the plate, as in the web game: the contact ring turns green and bold while a swing would
        /// be a home run. A second ring closes in on it as the pitch arrives (same pitch clock).</summary>
        void UpdateRings()
        {
            bool live = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0;
            _park.ContactRing.SetActive(_g.Phase == DerbyPhase.Playing);
            BeerPongArt.SetTint(_park.ContactRing, ContactRingReady ? new Color(.7f, 1f, .68f, 1f) : new Color(1f, .88f, .55f, .5f));
            _park.ContactRing.transform.localScale = Vector3.one * (ContactRingReady ? .54f : .46f);
            float p = (float)_g.PitchProgress;
            bool approach = live && p > 0 && p < 1;
            _park.ApproachRing.SetActive(approach);
            if (approach)
            {
                _park.ApproachRing.transform.localScale = Vector3.one * (.46f + (1 - p) * 1.5f);
                BeerPongArt.SetTint(_park.ApproachRing, new Color(1, 1, 1, .15f + p * .55f));
            }
        }

        void UpdatePeople(float dt)
        {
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
            float k = Mathf.SmoothStep(0, 1, _follow) * .42f; // a glance up after the ball; the arms and bat stay in view
            var look = Quaternion.LookRotation(_ball.localPosition - _camPos);
            _cam.transform.localRotation = Quaternion.Slerp(_camRot, look, Flying ? k : k * .5f);
            _cam.transform.localPosition = _camPos;
        }
    }
}
