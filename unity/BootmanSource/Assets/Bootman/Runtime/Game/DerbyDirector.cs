using System;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using B = Bootman.Game.BallparkView;

namespace Bootman.Game
{
    /// <summary>
    /// Home Run Derby at Riverdale Field, seen through Bootman's eyes. DerbyGame (domain, "derby-v2") owns every rule
    /// and all the hitting physics: the pitch clock, pitch location, swing timing, the power slider and its lock,
    /// contact quality, exit velocity, launch angle, carry, fence clearance, outs and the buzzer. This class only shows
    /// it: the pitcher's set / windup / release / follow-through, the ball leaving his hand and crossing the plate where
    /// the domain says, Bootman's arms and bat, the ball's flight along the domain's parabola with a golden trail from
    /// the point of contact, and the home-run celebration. Everything reads the same pitch clock. Runs on unscaled time
    /// while the host keeps the patrol paused.
    /// </summary>
    public class DerbyDirector : MonoBehaviour, IMiniGame
    {
        public const string GameId = "baseball";
        public static string RecordsDirOverride; // tests use a temp folder
        /// <summary>Accessibility switches (no project-wide settings exist yet, so they live here): reduced motion drops
        /// the fireworks and the camera's glance after the ball; haptics buzz a phone on contact.</summary>
        public static bool ReducedMotion, Haptics = true;

        /// <summary>Radius of the strike zone ring at the plate, metres.</summary>
        public const float ZoneRadius = .23f;
        const float HitStop = .06f, LandHold = .12f, SwingToContact = .06f, FlightSeconds = 1.45f;

        bool _standalone, _exited;
        IMiniGameHost _host; IDisposable _pauseToken; MiniGameResult _lastResult; IRandom _rng;
        DerbyGame _g; Camera _cam; B.Built _park; DerbyPitcher _pitcher; DerbyHud _hud;
        DerbyRecordStore _store; DerbyBests _bests;
        Transform _ball; GameObject _shadow, _bat, _marker; Transform _sleeveL, _sleeveR, _foreL, _foreR, _handL, _handR, _watch, _watchFace;
        UnityEngine.Rendering.AmbientMode _ambMode; Color _ambSky, _ambEq, _ambGround;
        public const float FlightTilt = 24f; float _tilt;
        const int TrailPoints = 48; LineRenderer _trailLine; readonly Vector3[] _trailPts = new Vector3[TrailPoints];
        Vector3 _contact = B.ContactPoint, _releaseHand; bool _swingHit;
        const int Bursts = 7, SparksPerBurst = 22;
        readonly Transform[] _sparks = new Transform[Bursts * SparksPerBurst]; float _fireT = 99f; bool _celebrated; int _roundBestBefore;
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
        /// <summary>The barrel's sweet spot (world).</summary>
        public Vector3 SweetSpot => _bat.transform.TransformPoint(0, SweetAlong, 0);
        /// <summary>Where bat met ball on the last swing that made contact (world). The golden trail starts here and
        /// stays here while the bat follows through.</summary>
        public Vector3 ContactWorld => transform.TransformPoint(_contact);
        public bool TrailVisible => _trailLine.enabled;
        public Vector3 TrailStart => _trailLine.GetPosition(0);
        public Vector3 TrailEnd => _trailLine.GetPosition(_trailLine.positionCount - 1);
        public bool FireworksActive => _fireT < FireworksSeconds;
        public int SparksVisible { get { int n = 0; foreach (var t in _sparks) if (t.gameObject.activeSelf) n++; return n; } }
        public float BatLength { get { var r = _bat.GetComponentsInChildren<Renderer>(); var b = r[0].bounds; foreach (var x in r) b.Encapsulate(x.bounds); return b.size.magnitude; } }
        /// <summary>The ring is green exactly while a swing right now would be a home run (same Evaluate the swing uses).</summary>
        public bool ContactRingReady => _g.CanSwing && (DerbyGame.Evaluate(_g.Tuning, _g.Pitch, _g.PowerLevel, _g.Time - _g.PlateTime)?.HomeRun ?? false);
        public Transform Pitcher => _pitcher.Root;
        public float FireworksAge => _fireT;
        public DerbyBests Bests => _bests;
        public Vector3 PitcherHandWorld => _pitcher.Hand.position;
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
            _store = new DerbyRecordStore(RecordsDirOverride); _bests = _store.Load();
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

            // Pitcher on the mound, 60 ft 6 in from the plate.
            _pitcher = new DerbyPitcher(transform, new Vector3(0, .23f, B.MoundZ));
            BuildFirstPerson();

            _ball = Shapes.Ball("Baseball", transform, Vector3.zero, Vector3.one * .074f, Mats.Get("#fff9e7", .5f)).transform;
            _marker = BeerPongArt.Billboard("PitchMarker", transform, B.ContactPoint, Vector2.one * .11f, BeerPongArt.SoftDisc, new Color(1, 1, 1, 0), 8);
            _shadow = BeerPongArt.FlatDecal("BallShadow", transform, Vector3.zero, Vector2.one * .3f, BeerPongArt.SoftDisc, new Color(0, .05f, .08f, .55f), 1);
            // Golden trail: one glowing line from the point of contact to the ball, tapering and fading toward the bat.
            var lineGo = Shapes.Node("BallTrail", transform, Vector3.zero);
            _trailLine = lineGo.AddComponent<LineRenderer>();
            _trailLine.useWorldSpace = true; _trailLine.sharedMaterial = BeerPongArt.DecalMaterial(Texture2D.whiteTexture, Color.white);
            _trailLine.startColor = new Color(1f, .78f, .2f, .25f); _trailLine.endColor = new Color(1f, .93f, .6f, .95f);
            _trailLine.numCapVertices = 4; _trailLine.numCornerVertices = 0; _trailLine.alignment = LineAlignment.View;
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
            _hud.PowerChanged += p => { if (!_g.SetPower(p) && _g.PowerLocked) _hud.NudgeLock(); };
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
            // Swing: to the ball in 0.06 s (the ball waits on the bat for that hit-stop), through in the next 0.2 s, a held
            // finish, then back to ready.
            float phase = _swingT < SwingToContact ? _swingT / SwingToContact : _swingT < SwingToContact + .2f ? 1 + (_swingT - SwingToContact) / .2f : _swingT < .65f ? 2 : Mathf.Lerp(2, 0, Mathf.Clamp01((_swingT - .65f) / .3f));
            float load = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0 ? Mathf.Clamp01((float)_g.PitchProgress * 1.3f) : 0;
            SwingPose(phase, out var grip, out var aim);
            // On contact the barrel goes to where the ball really is (early: out in front; a high or inside pitch: up or in).
            if (_swingHit && _swingT < .65f) grip += Vector3.ClampMagnitude(_contact - B.ContactPoint, .5f) * Mathf.Clamp01(1 - Mathf.Abs(phase - 1));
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
            double keep = _g != null ? _g.PowerLevel : -1;
            _g = new DerbyGame(_rng); if (keep >= 0) _g.SetPower(keep);
            _fireT = 99f; _celebrated = true; _swingHit = false; _roundBestBefore = 0; _seenAttempts = 0; _seenPhase = _g.Phase; _swingT = 99f; _follow = 0;
            _park.BoardShot.Set("CLEAR THE FENCE");
        }

        static string Homers(int n) => n + " home run" + (n == 1 ? "" : "s");
        string BestLine => _bests.Derbies > 0 ? $"Personal best: {Homers(_bests.BestHomeRuns)}" + (_bests.LongestFeet > 0 ? $" · longest {_bests.LongestFeet} ft" : "") + $" · Derbies played: {_bests.Derbies}" : null;

        void ShowReady()
        {
            var q = SideQuests.Get(GameId);
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag,
                "90 seconds or ten outs. Swing as the ball reaches the ring at the plate. Pitches outside the ring are balls: let them go, they cost nothing. Set POWER before each pitch: toward CONTROL the timing is forgiving, toward MAX the ball goes farther but the timing is tight.",
                BestLine ?? "First trip to the plate. Riverdale Field is watching.",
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
            _hud.SetPlayVisible(false);
            _hud.ShowCard(Homers(_g.HomeRuns).ToUpperInvariant(), "HOME RUN DERBY · " + B.FieldName,
                $"{_g.Result}  Longest home run: {_g.LongestText} · Best streak: {_g.BestStreak} · Pitches: {_g.Attempts}",
                (newBest ? "NEW BEST!  " : "") + BestLine,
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
            var r = MakeResult(MiniGameOutcome.Finished); bool hostBest = _host.Record(r);
            // Personal bests (home runs and longest) are saved once, when a derby is completed.
            bool best = _g.HomeRuns > _bests.BestHomeRuns;
            _bests.BestHomeRuns = Mathf.Max(_bests.BestHomeRuns, _g.HomeRuns); _bests.LongestFeet = Mathf.Max(_bests.LongestFeet, _g.Longest); _bests.Derbies++;
            _store.Save(_bests);
            r.NewBest = hostBest || best; _lastResult = r;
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
            if (_g == null || !_g.Swing()) return false; // one swing per pitch: the domain refuses a second
            _swingT = 0; _hud.PulseSwing();
            var s = _g.LastShot; _swingHit = s.Contact;
            if (s.Contact)
            {
                // The ball is met where it actually is at this instant on its path (early: out in front, late: deep).
                _contact = PitchPoint(_g.Pitch, (float)s.ContactProgress);
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                if (Haptics) Handheld.Vibrate();
#endif
            }
            return true;
        }

        void OnPitchResolved()
        {
            var s = _g.LastShot; if (s == null) return;
            if (s.Contact)
            {
                Sfx.Play("bat");
                _park.BoardShot.Set(s.Distance + " FT");
                string call = s.Timing == DerbyTiming.Perfect ? "PERFECT!" : s.Timing == DerbyTiming.Early ? "EARLY" : "LATE";
                string ev = "EXIT VELOCITY " + s.ExitVelocity + " MPH  ·  " + Mathf.RoundToInt((float)s.LaunchAngle) + "°  ·  CONTACT " + Mathf.RoundToInt((float)s.Quality * 100) + "%";
                // The call at contact; a home run's celebration follows when the ball leaves the park (UpdateCelebration).
                if (s.HomeRun) { _celebrated = false; _hud.ShowBanner(call, true, .9f, ev); }
                else if (s.Foul) _hud.ShowBanner(call, s.Timing == DerbyTiming.Perfect, 1.3f, "FOUL BALL  ·  OUT");
                else if (s.Grounder) _hud.ShowBanner(call, s.Timing == DerbyTiming.Perfect, 1.3f, "GROUND BALL  ·  OUT");
                else _hud.ShowBanner(call, s.Timing == DerbyTiming.Perfect, 1.3f, $"{s.Distance} FT  ·  IN THE PARK  ·  OUT");
            }
            else if (s.Taken && s.Ball) { Sfx.Play("mitt"); _hud.ShowBanner("BALL", true, .7f, "GOOD EYE  ·  NO OUT"); }
            else if (s.Taken) { Sfx.Play("mitt"); _hud.ShowBanner("STRIKE", false, .9f, "CAUGHT LOOKING  ·  OUT"); }
            else { Sfx.Play("throw"); _hud.ShowBanner(s.Timing == DerbyTiming.Early ? "EARLY" : "LATE", false, .9f, "SWING AND A MISS  ·  OUT"); }
        }

        // ---------------------------------------------------------------- frame

        void Update()
        {
            if (_host == null || _exited) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f); _clock += dt; _swingT += dt;
            if (_cam.aspect != _lastAspect) Refit();
            _g.Step(dt);
            if (_g.Attempts != _seenAttempts) { _seenAttempts = _g.Attempts; OnPitchResolved(); }
            if (_g.Phase == DerbyPhase.Done) RecordRound();
            if (_seenPhase != _g.Phase)
            {
                if (_g.Phase == DerbyPhase.Done) { Sfx.Play(_g.HomeRuns > 0 ? "cheer" : "buzzer"); ShowDone(); }
                _seenPhase = _g.Phase;
            }
            UpdatePitcher(dt); UpdateBall(); UpdateRings(); UpdateFirstPerson(); UpdateCelebration(dt); UpdateCamera(dt);
            _hud.SetStats(_g);
        }

        const float FireworksSeconds = 1.8f;

        /// <summary>Home-run celebration, starting the moment the ball passes over the fence: the big HOME RUN! call with
        /// the real distance (and NEW PERSONAL BEST! only when it beats the saved longest home run), the crowd, the
        /// scoreboard flash and fireworks beyond the outfield. Brief, and gone when the next pitch is live.</summary>
        void UpdateCelebration(float dt)
        {
            var s = _g.LastShot;
            if (!_celebrated && s != null && s.HomeRun && (!Flying || FlightU >= s.FenceAt))
            {
                _celebrated = true; _fireT = 0;
                int record = Mathf.Max(_bests.LongestFeet, _roundBestBefore);
                bool best = _bests.LongestFeet > 0 && s.Distance > record; _roundBestBefore = Mathf.Max(_roundBestBefore, s.Distance);
                Sfx.Play("cheer", .9f);
                _hud.ShowBanner("HOME RUN!", true, 1.7f, (_g.Streak > 1 ? _g.Streak + " IN A ROW  ·  " : "") + s.ExitVelocity + " MPH  ·  " + Mathf.RoundToInt((float)s.LaunchAngle) + "°  ·  CONTACT " + Mathf.RoundToInt((float)s.Quality * 100) + "%", s.Distance + " FT", best ? "NEW PERSONAL BEST!" : null, true);
            }
            _fireT += dt;
            if (_g.Phase == DerbyPhase.Playing && _g.Wait <= 0 && _fireT < FireworksSeconds) _fireT = FireworksSeconds; // next pitch: clear the sky
            bool on = _fireT < FireworksSeconds;
            if (on && s != null && s.HomeRun) _park.BoardShot.Set((int)(_fireT / .3f) % 2 == 0 ? "HOME RUN!" : s.Distance + " FT");
            else if (!on && _fireT - dt < FireworksSeconds && s != null && s.HomeRun) _park.BoardShot.Set(s.Distance + " FT");
            bool sparks = on && !ReducedMotion; float fade = 1 - Mathf.Clamp01((_fireT - (FireworksSeconds - .35f)) / .35f);
            for (int i = 0; i < _sparks.Length; i++)
            {
                int burst = i / SparksPerBurst, k = i % SparksPerBurst;
                float t = (_fireT - burst * .13f) / .95f; bool show = sparks && t > 0 && t < 1;
                _sparks[i].gameObject.SetActive(show);
                if (!show) continue;
                // Bursts spread across the sky above and beyond the outfield wall; sparks fly out on a sphere and sag as they fade.
                float spray = (float)_g.LastShot.Spray * .6f - .36f + burst * .12f + (burst % 2) * .04f, height = 20 + (burst * 37 % 5) * 6;
                var centre = B.OnField(spray, B.FenceFeet(spray)) + B.Dir(spray) * 55 + Vector3.up * height;
                float a = k * 2.399963f, z = 1 - 2 * (k + .5f) / SparksPerBurst, r = Mathf.Sqrt(1 - z * z);
                var dir = new Vector3(Mathf.Cos(a) * r, z, Mathf.Sin(a) * r);
                float reach = (20 + (burst % 3) * 6f) * (1 - (1 - t) * (1 - t));
                _sparks[i].localPosition = centre + dir * reach + Vector3.down * (t * t * 5);
                _sparks[i].localScale = Vector3.one * Mathf.Lerp(2.8f, .5f, t * t) * fade;
            }
        }

        /// <summary>A batted ball is in the air (or bouncing).</summary>
        public bool Flying => _g.Wait > 0 && _g.LastShot != null && _g.LastShot.Contact;
        /// <summary>0..1 along the batted ball's path: a short hit-stop on the bat, the flight, then a beat on the ground.</summary>
        public float FlightU => Mathf.Clamp01((SinceContact - HitStop) / Mathf.Min(FlightSeconds, Mathf.Max(.1f, (float)_g.ShotDuration - HitStop - LandHold)));
        float SinceContact => (float)(_g.ShotDuration - _g.Wait);

        /// <summary>Where a batted ball is at u (0 = contact, 1 = landing): from the point of contact along the spray
        /// direction, on the parabola the domain worked out (carry and apex in real feet).</summary>
        public static Vector3 FlightPoint(DerbyShot s, float u, Vector3 contact)
        {
            var p = contact + B.Dir((float)s.Spray) * ((float)s.CarryFeet * B.Ft * u);
            p.y = s.Grounder ? Mathf.Lerp(contact.y, .05f, Mathf.Clamp01(u * 5)) + Mathf.Abs(Mathf.Sin(u * Mathf.PI * 4)) * .3f * (1 - u)
                             : (float)s.HeightFeetAt(u, contact.y / B.Ft) * B.Ft;
            return p;
        }

        static readonly Vector3 ReleasePoint = new Vector3(-.28f, 1.75f, B.ReleaseZ);

        /// <summary>Where the pitch is at a pitch progress (0 = release, 1 = crossing the plate, beyond = past the
        /// batter). It crosses at the pitch's own location: inside the ring for a strike, outside it for a ball.</summary>
        public static Vector3 PitchPoint(DerbyPitch p, float progress)
        {
            var cross = B.ContactPoint + new Vector3((float)p.X, (float)p.Y, 0) * ZoneRadius;
            float c = Mathf.Clamp01(progress), bend = Mathf.Sin(Mathf.PI * c);
            var at = Vector3.LerpUnclamped(ReleasePoint, cross, progress);
            return at + new Vector3(bend * (float)p.Break / 34f * .55f, bend * .3f, 0);
        }

        void UpdateBall()
        {
            Vector3 pos; bool show = true; float size = .074f;
            var stage = _g.Stage;
            if (Flying)
            {
                var s = _g.LastShot; pos = FlightPoint(s, FlightU, _contact);
                size = Mathf.Min(.5f, .075f + (pos - _camPos).magnitude * .0032f); // readable at the fence without ballooning
            }
            else if (_g.Phase == DerbyPhase.Playing && stage == DerbyPitchStage.Flight)
            {
                // Out of the pitcher's hand: the first tenth of the flight blends from his real hand position onto the path.
                float p = (float)_g.PitchProgress; pos = PitchPoint(_g.Pitch, p);
                if (p < .1f) pos = Vector3.Lerp(_releaseHand, pos, p / .1f);
                size = .085f;
            }
            else if (_g.Phase == DerbyPhase.Playing && (stage == DerbyPitchStage.Set || stage == DerbyPitchStage.Windup))
            {
                pos = transform.InverseTransformPoint(_pitcher.Hand.position); _releaseHand = pos;
            }
            else { pos = PitchPoint(_g.Pitch ?? _g.PitchDeck[0], 1.2f); show = false; } // in the catcher's mitt, or between rounds
            UpdateTrail();
            _ball.gameObject.SetActive(show); _ball.localPosition = pos; _ball.localScale = Vector3.one * size;
            _shadow.SetActive(show && pos.y > .08f); _shadow.transform.localPosition = new Vector3(pos.x, pos.z > B.MoundZ - 3 && pos.z < B.MoundZ + 3 ? .26f : .03f, pos.z);
            float sc = size * 2.4f + pos.y * .05f; _shadow.transform.localScale = new Vector3(sc, sc, 1);
        }

        /// <summary>The golden line starts at the fixed point of contact and follows the exact flight path to the ball.
        /// Its origin does not move with the bat's follow-through.</summary>
        void UpdateTrail()
        {
            bool on = Flying && FlightU > .002f; _trailLine.enabled = on;
            if (!on) return;
            var s = _g.LastShot; float u = FlightU;
            for (int i = 0; i < TrailPoints; i++) _trailPts[i] = transform.TransformPoint(FlightPoint(s, u * i / (TrailPoints - 1f), _contact));
            _trailLine.positionCount = TrailPoints; _trailLine.SetPositions(_trailPts);
            float far = (FlightPoint(s, u, _contact) - _contact).magnitude;
            float wide = .07f + far * .02f; // widens quickly, so the far part of the arc stays a solid band
            _trailLine.widthCurve = new AnimationCurve(new Keyframe(0, .035f), new Keyframe(.12f, .035f + wide * .55f), new Keyframe(1, wide));
            // once the ball is down the trail fades out, so it is gone before the next pitch
            float fade = u < 1 ? 1 : Mathf.Clamp01(1 - (SinceContact - HitStop - FlightSeconds - (s.HomeRun ? .45f : 0)) / .45f);
            _trailLine.startColor = new Color(1f, .7f, .08f, .85f * fade); _trailLine.endColor = new Color(1f, .8f, .15f, 1f * fade);
        }

        /// <summary>Timing cue at the plate, as in the web game: the contact ring turns green and bold while a swing would
        /// be a home run. A second ring closes in on it as the pitch arrives (same pitch clock).</summary>
        void UpdateRings()
        {
            bool live = _g.Phase == DerbyPhase.Playing && _g.Wait <= 0;
            _park.ContactRing.SetActive(_g.Phase == DerbyPhase.Playing);
            bool ready = ContactRingReady;
            BeerPongArt.SetTint(_park.ContactRing, ready ? new Color(.7f, 1f, .68f, 1f) : new Color(1f, .88f, .55f, .55f));
            _park.ContactRing.transform.localScale = Vector3.one * (ZoneRadius * 2 * (ready ? 1.12f : 1f));
            float p = (float)_g.PitchProgress;
            bool approach = live && _g.Released && p < 1;
            _park.ApproachRing.SetActive(approach);
            if (approach)
            {
                _park.ApproachRing.transform.localScale = Vector3.one * (ZoneRadius * 2 * (1 + (1 - p) * 2.6f));
                BeerPongArt.SetTint(_park.ApproachRing, new Color(1, 1, 1, .12f + p * .5f));
            }
            // From half way in, a faint dot shows where this pitch will cross: inside the ring is a strike.
            bool mark = approach && p > .45f; _marker.SetActive(mark);
            if (mark) { _marker.transform.localPosition = PitchPoint(_g.Pitch, 1) + Vector3.back * .01f; BeerPongArt.SetTint(_marker, new Color(1, 1, 1, Mathf.Clamp01((p - .45f) * 2.2f) * .9f)); }
        }

        /// <summary>Pitcher on the mound, driven by the pitch clock: set, windup, release, follow-through, reset. After
        /// contact he turns to watch the ball and stays there through the celebration.</summary>
        void UpdatePitcher(float dt)
        {
            const float Lead = .12f, Span = .3f; // the arm starts forward 0.12 s before the release and finishes 0.18 s after it
            var stage = _g.Phase == DerbyPhase.Playing ? _g.Stage : DerbyPitchStage.Resolved;
            float wind = stage == DerbyPitchStage.Windup ? Mathf.Max(.001f, (float)_g.WindupProgress) : 0, throwPhase = -1;
            if (stage == DerbyPitchStage.Windup || stage == DerbyPitchStage.Flight)
            {
                float t = ((float)(_g.Time - _g.ReleaseTime) + Lead) / Span;
                if (t >= 0) throwPhase = Mathf.Clamp01(t); // holds the follow-through until the pitch is resolved, then resets
            }
            bool watching = Flying; float yaw = 0;
            if (watching) { var to = _ball.localPosition - _pitcher.Root.localPosition; yaw = Mathf.Atan2(-to.x, -to.z) * Mathf.Rad2Deg; }
            _pitcher.Pose(wind, throwPhase, yaw, watching, dt);
            _pitcher.ShowBall(stage == DerbyPitchStage.Set || stage == DerbyPitchStage.Windup && !_g.Released);
        }

        void UpdateCamera(float dt)
        {
            // Follow a batted ball: ease the view toward it, then settle back for the next pitch.
            _follow = Mathf.MoveTowards(_follow, Flying ? 1 : 0, dt / (Flying ? .35f : .5f));
            float k = ReducedMotion ? 0 : Mathf.SmoothStep(0, 1, _follow) * .28f; // a glance after the ball; still first person, arms and bat in view
            var look = Quaternion.LookRotation(_ball.localPosition - _camPos);
            // tip the view up as well, so the whole arc from the bat to the ball stays in frame as one unbroken trail
            var rot = Quaternion.Slerp(_camRot, look, Flying ? k : k * .5f); float need = 0;
            if (Flying && !ReducedMotion)
            {
                var inv = Quaternion.Inverse(rot); float top = _cam.fieldOfView * .5f - 5, u = FlightU;
                for (int i = 1; i <= 16; i++)
                {
                    var v = inv * (FlightPoint(_g.LastShot, u * i / 16f, _contact) - _camPos);
                    if (v.z > .2f) need = Mathf.Max(need, Mathf.Atan2(v.y, v.z) * Mathf.Rad2Deg - top);
                }
            }
            _tilt = Mathf.Lerp(_tilt, Mathf.Clamp(need, 0, FlightTilt), 1 - Mathf.Exp(-dt * 8));
            _cam.transform.localRotation = rot * Quaternion.Euler(-_tilt, 0, 0);
            _cam.transform.localPosition = _camPos;
        }
    }
}
