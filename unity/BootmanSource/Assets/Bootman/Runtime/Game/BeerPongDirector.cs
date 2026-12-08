using System;
using System.Linq;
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
    /// </summary>
    public class BeerPongDirector : MonoBehaviour
    {
        const float PullScale = .9f;           // panel units -> web SVG pull units
        const int DotCount = 26, RingDots = 20;
        public static string RecordsDirOverride; // tests use a temp folder

        Action _onExit; bool _standalone;
        PongGame _g; QuestRecords _records; QuestRecordStore _store; int _bestBefore;
        Camera _cam; V.Built _room; PersonView _bootman; BeerPongHud _hud;
        Transform _ball, _shadow; readonly Transform[] _dots = new Transform[DotCount]; readonly Transform[] _ring = new Transform[RingDots];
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
        public QuestRecords Records => _records;
        public Vector3 BallLocal => _ball.localPosition;
        public bool PreviewVisible => _dots[0].gameObject.activeSelf;
        public Vector3 DotLocal(int i) => _dots[i].localPosition;
        public bool CupVisible(int i) => _room.Cups[i].activeSelf;
        public void TestStart() => StartRound();
        public bool TestAimCup(int i) { var (a, p) = PongGame.AimFor(PongGame.Cups[i]); return _g.Aim(a, p); }
        public bool TestAim(double angle, double power) => _g.Aim(angle, power);
        public bool TestThrow() => DoThrow();
        public void TestDrag(Vector2 pull, bool release) { OnDragBegin(Vector2.zero); OnDragMove(pull / PullScale); OnDragEnd(!release); }
        public void TestExit() => DoExit();
        public void TestReplay() => Replay();

        public static BeerPongDirector Open(Transform parent, Vector3 origin, Action onExit, bool standalone = false)
        {
            var go = new GameObject("RedDoorBeerPong");
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.position = origin;
            var d = go.AddComponent<BeerPongDirector>();
            d._onExit = onExit; d._standalone = standalone;
            d.Build();
            return d;
        }

        void Build()
        {
            _ambMode = RenderSettings.ambientMode; _ambSky = RenderSettings.ambientSkyColor; _ambEq = RenderSettings.ambientEquatorColor; _ambGround = RenderSettings.ambientGroundColor;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(.42f, .3f, .24f); RenderSettings.ambientEquatorColor = new Color(.34f, .24f, .18f); RenderSettings.ambientGroundColor = new Color(.14f, .09f, .07f);

            _room = V.Build(transform);
            var key = Shapes.Node("KeyLight", transform, Vector3.zero, new Vector3(52, 24, 0)).AddComponent<Light>();
            key.type = LightType.Directional; key.color = new Color(1f, .84f, .66f); key.intensity = .5f; key.shadows = LightShadows.None;

            _bootman = PersonView.Build(transform, PersonView.Look.Bootman);
            _bootman.transform.localPosition = new Vector3(-.22f, 0, V.TableNear - .5f);

            var ballMat = Mats.Get("#f8f6ee", .75f);
            _ball = Shapes.Ball("PongBall", transform, Vector3.zero, Vector3.one * V.BallR * 2, ballMat).transform;
            _shadow = Shapes.Ball("BallShadow", transform, Vector3.zero, new Vector3(.09f, .002f, .09f), Mats.Get("#0a1414", .05f)).transform;
            var dotMat = Mats.Get(Mats.Hex("#ffe08a"), .2f, false, true);
            for (int i = 0; i < DotCount; i++) _dots[i] = Shapes.Ball("ArcDot", transform, Vector3.zero, Vector3.one * .026f, dotMat).transform;
            for (int i = 0; i < RingDots; i++) _ring[i] = Shapes.Ball("RingDot", transform, Vector3.zero, Vector3.one * .02f, dotMat).transform;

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

            _store = new QuestRecordStore(RecordsDirOverride);
            _records = _store.Load();
            NewGame(); ShowReady();
            FitCamera(); _lastAspect = _cam.aspect;
        }

        void OnDestroy()
        {
            RenderSettings.ambientMode = _ambMode; RenderSettings.ambientSkyColor = _ambSky; RenderSettings.ambientEquatorColor = _ambEq; RenderSettings.ambientGroundColor = _ambGround;
        }

        // ---------------------------------------------------------------- camera

        float _lastAspect;
        /// <summary>Behind and to the left of Bootman, looking down the table at a diagonal (as in the renderings),
        /// so even a centre shot shows a clearly curved arc. Pull back until Bootman, the cups, the far rail and the
        /// highest possible arc fit between the top plates and the bottom controls.</summary>
        void FitCamera()
        {
            var rot = Quaternion.Euler(24, 16, 0);
            var target = new Vector3(.05f, V.RimY - .05f, 1.3f);
            var hi = PongGame.MakeShot(0, 1); var apex = PongGame.Position(hi, hi.Vz / PongGame.Gravity);
            var pts = new[]
            {
                new Vector3(-.5f, 2.0f, V.TableNear - .5f), new Vector3(.1f, 1.95f, V.TableNear - .5f), new Vector3(-.3f, 1.1f, V.TableNear - .5f),
                new Vector3(-1.1f, V.TableTop, 3.5f), new Vector3(1.1f, V.TableTop, 3.5f), new Vector3(-.6f, V.RimY, 2.6f), new Vector3(.6f, V.RimY, 2.6f),
                V.W(apex)
            };
            float lo = .5f, hiD = 15f; bool portrait = _cam.aspect < 1;
            for (int i = 0; i < 30; i++)
            {
                float d = (lo + hiD) / 2;
                _cam.transform.localPosition = target - rot * Vector3.forward * d; _cam.transform.localRotation = rot;
                bool fits = pts.All(p => { var v = _cam.WorldToViewportPoint(transform.TransformPoint(p)); return v.z > 0 && v.x > .03f && v.x < .97f && v.y > (portrait ? .3f : .2f) && v.y < .88f; });
                if (fits) hiD = d; else lo = d;
            }
            _cam.transform.localPosition = target - rot * Vector3.forward * hiD; _cam.transform.localRotation = rot;
        }

        // ---------------------------------------------------------------- flow

        void NewGame()
        {
            _g = new PongGame(); _seenSerial = 0; _seenResolved = false; _seenPhase = _g.Phase; _post = Post.None; _releaseT = 99f;
            for (int i = 0; i < _room.Cups.Length; i++) { _room.Cups[i].SetActive(true); _room.Cups[i].transform.localScale = Vector3.one; _clearedAt[i] = -1; var p = PongGame.Cups[i]; _room.Cups[i].transform.localPosition = new Vector3((float)p.X, V.TableTop + .005f, (float)p.Y); }
            _bestBefore = _records.Get("pong")?.Best ?? 0;
        }

        void ShowReady()
        {
            var q = SideQuests.Get("pong"); var r = _records.Get("pong");
            _hud.SetPlayVisible(false);
            _hud.ShowCard(q.Title.ToUpperInvariant(), q.Place.ToUpperInvariant() + " · " + q.Tag, q.Rule + $" Six cups, ten shots, {q.Seconds} seconds.",
                r.Played > 0 ? $"Best: {r.Best / PongGame.PointsPerCup} of 6 cups · Rounds played: {r.Played}" : "First visit. The regulars are watching.",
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
            var r = _records.Get("pong"); bool cleared = _g.CupsLeft == 0, newBest = _g.Score > _bestBefore && _g.Score > 0;
            _hud.SetPlayVisible(false);
            _hud.ShowCard(cleared ? "TABLE CLEARED!" : "ROUND OVER", "RED DOOR BEER PONG",
                $"{_g.CupsCleared} of 6 cups cleared. {_g.Result}",
                (newBest ? "NEW BEST!  " : "") + $"Best: {r.Best / PongGame.PointsPerCup} of 6 cups · Rounds played: {r.Played}",
                new SheetButton { Label = "REPLAY", Style = ButtonStyle.Gold, OnClick = Replay },
                new SheetButton { Label = _standalone ? "EXIT" : "RETURN TO PATROL", Style = ButtonStyle.Secondary, OnClick = DoExit });
        }

        void DoExit()
        {
            // Leaving mid-round abandons it (nothing recorded), as in the web game. The patrol resumes untouched.
            _hud.CancelDrag();
            if (_onExit != null) { _onExit(); return; }
            if (_standalone && Application.CanStreamedLevelBeLoaded("FrontLot")) SceneManager.LoadScene("FrontLot");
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
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f); _clock += dt;
            if (_cam.aspect != _lastAspect) { _lastAspect = _cam.aspect; FitCamera(); }
            _g.Step(dt);
            if (_records.Record(_g)) _store.Save(_records);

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
            _hud.SetAim(_g.Angle, _g.Power, PongGame.Feet(_g.Preview().Range), _g.CanAct, _g.Dragging);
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
                _hud.ShowBanner(s.MissDistance < .035 ? "PERFECT ARC" : "GREAT SHOT!", true);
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
            else if (_post == Post.Bounce)
            {
                _postT += dt; _postVel.y -= 9.81f * dt; _postPos += _postVel * dt;
                bool overTable = Mathf.Abs(_postPos.x) < V.FeltHalfWidth && _postPos.z > V.TableNear && _postPos.z < V.TableFar && _postPos.y > V.TableTop - .05f;
                float floor = (overTable ? V.TableTop : 0) + V.BallR;
                if (_postPos.y < floor && _postVel.y < 0)
                {
                    _postPos.y = floor;
                    if (-_postVel.y > .6f) Sfx.Play("table", Mathf.Clamp01(-_postVel.y / 4));
                    _postVel.y = -_postVel.y * .45f; _postVel.x *= .7f; _postVel.z *= .7f;
                }
                pos = _postPos;
            }
            else pos = Rest();
            _ball.gameObject.SetActive(show); _ball.localPosition = pos;
            bool overFelt = Mathf.Abs(pos.x) < V.FeltHalfWidth && pos.z > V.TableNear && pos.z < V.TableFar;
            float ground = overFelt ? V.TableTop + .008f : .01f, h = Mathf.Max(0, pos.y - ground);
            _shadow.gameObject.SetActive(show && _post != Post.Drop);
            _shadow.localPosition = new Vector3(pos.x, ground, pos.z);
            float sc = Mathf.Lerp(.09f, .04f, Mathf.Clamp01(h / 1.2f)); _shadow.localScale = new Vector3(sc, .002f, sc);
        }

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
            for (int i = 0; i < RingDots; i++)
            {
                _ring[i].gameObject.SetActive(show);
                float a = i / (float)RingDots * Mathf.PI * 2; _ring[i].localPosition = land + new Vector3(Mathf.Cos(a) * .135f, .004f, Mathf.Sin(a) * .135f);
            }
            _hud.SetDistanceChip(show ? _cam.WorldToScreenPoint(transform.TransformPoint(land + Vector3.up * .2f)) : (Vector3?)null, PongGame.Feet(s.Range));
        }

        void UpdateCups()
        {
            for (int i = 0; i < _room.Cups.Length; i++)
            {
                var cup = _room.Cups[i];
                if (_g.CupsUp[i]) continue;
                if (_clearedAt[i] < 0) _clearedAt[i] = _clock;
                float k = Mathf.Clamp01((_clock - _clearedAt[i] - .3f) / .45f);
                if (k >= 1) { cup.SetActive(false); continue; }
                cup.transform.localScale = new Vector3(1 + k * .15f, 1 - k, 1 + k * .15f);
            }
        }

        void UpdateBootman(float dt)
        {
            _releaseT += dt;
            float windup = _g.Dragging ? .3f + .7f * (float)_g.Power : 0f;
            float release = _releaseT < .18f ? _releaseT / .18f : _releaseT < .7f ? 1f : Mathf.Clamp01(1 - (_releaseT - .7f) / .4f);
            _bootman.PoseThrow(windup, release);
            _bootman.transform.localRotation = Quaternion.Euler(0, (float)_g.Angle * .6f, 0);
        }
    }
}
