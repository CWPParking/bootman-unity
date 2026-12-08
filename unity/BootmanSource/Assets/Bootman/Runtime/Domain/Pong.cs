using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Point in beer-pong space (metres): X across the table (+ right), Y down the table away from the thrower,
    /// Z height above the playing surface.</summary>
    public struct PongVec
    {
        public double X, Y, Z;
        public PongVec(double x, double y, double z = 0) { X = x; Y = y; Z = z; }
        public static PongVec operator +(PongVec a, PongVec b) => new PongVec(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static PongVec operator -(PongVec a, PongVec b) => new PongVec(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static PongVec operator *(PongVec a, double k) => new PongVec(a.X * k, a.Y * k, a.Z * k);
        public static double Dot(PongVec a, PongVec b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public double Horizontal => Math.Sqrt(X * X + Y * Y);
    }

    /// <summary>
    /// Every tunable number of Red Door Beer Pong: table and cup geometry, launch model, bounce physics, timing and aim
    /// assistance. The table is game-scale (a pub table, not a folding table); cup and ball keep the proportions of a
    /// real party cup and ball, slightly favouring a small ball so it reads right in Bootman's hand (opening = 3 ball diameters). Nothing here is random.
    /// </summary>
    public sealed class PongTuning
    {
        public string Name = "Standard";
        // geometry
        public double TableHalfWidth = .98, TableNear = -.15, TableFar = 3.35, RailHeight = .06;
        public double CupTopRadius = .10, CupBottomRadius = .07, CupHeight = .26, BallRadius = .032;
        public double ReleaseHeight = .46;          // ball centre above the felt when it leaves the hand, at (0, 0)
        // launch: power sets how far down the table the open arc would cross the rim plane; loft is fixed
        public double MaxAngle = 22, MinRange = .8, RangeSpan = 2.05, LoftDegrees = 58;
        // physics
        public double Gravity = 9.81, FixedStep = 1.0 / 480;
        public double TableRestitution = .78, TableFriction = .10, RollFriction = 1.6, RestSpeed = .35;
        public double CupRestitution = .42, CupFriction = .12, RailRestitution = .5;
        public double ScoreDepth = .4;              // ball centre must sink this fraction of the cup height below the rim
        public double SettleAfterContact = 1.2, MaxFlightSeconds = 5;
        // round
        public int Shots = 10; public double Seconds = 90;
        public double ThrowSeconds = .24, CelebrationSeconds = 1.05, MissSeconds = .45;
        // feedback and assistance
        public double PerfectOffset = .03;          // clean entry this close to the cup centre = PERFECT ARC
        public double PreviewFraction = 1;          // share of the predicted path that is drawn
        public bool HighlightTarget = true, ShowLandingMarker = true;

        public static PongTuning Standard() => new PongTuning();
        /// <summary>Harder mode: same physics and cups, but the preview stops at 45% of the path and no cup is highlighted.</summary>
        public static PongTuning Pro() => new PongTuning { Name = "Pro", PreviewFraction = .45, HighlightTarget = false, ShowLandingMarker = false };

        public double CupRadiusAt(double z) => CupBottomRadius + (CupTopRadius - CupBottomRadius) * Math.Max(0, Math.Min(1, z / CupHeight));
        public bool OverTable(double x, double y) => Math.Abs(x) <= TableHalfWidth && y >= TableNear && y <= TableFar;
    }

    public enum PongSurface { None, Table, Rail, CupRim, CupOutside, CupInside, CupMouth }
    public enum PongEnd { None, Scored, OffTable, Rest, Timeout }

    public struct PongContact
    {
        public double Time, Speed; public PongSurface Surface; public int Cup; public PongVec Point;
    }

    /// <summary>One thrown ball: launch parameters, live state and everything it touched.</summary>
    public sealed class PongFlight
    {
        public double Angle, Power, Range;
        public PongVec Start, Velocity0;
        public PongVec P, V;
        public double Elapsed; public int Steps;
        public readonly List<PongContact> Contacts = new List<PongContact>();
        public bool Resolved; public PongEnd End; public int Cup = -1;
        public int InsideCup = -1; public double EntryOffset = -1; public bool CleanEntry;
        public bool Rolling;
        public bool Hit => End == PongEnd.Scored;
        public bool TouchedTable => Contacts.Any(c => c.Surface == PongSurface.Table);
        public bool TouchedCup => Contacts.Any(c => c.Surface == PongSurface.CupRim || c.Surface == PongSurface.CupOutside || c.Surface == PongSurface.CupInside);
        public bool TouchedRim => Contacts.Any(c => c.Surface == PongSurface.CupRim);
    }

    /// <summary>What the aiming preview shows: the real path up to the first predicted contact.</summary>
    public sealed class PongPreview
    {
        public readonly List<PongVec> Points = new List<PongVec>();
        public PongVec Contact; public PongSurface Surface; public int Cup = -1;
        public int TargetCup = -1;          // cup whose opening the path enters (centre inside the rim circle), else -1
        public double Distance;             // horizontal metres from the release point to the first contact
        public double Seconds;
    }

    /// <summary>
    /// Deterministic ball physics shared by the preview and the live ball: fixed-step gravity flight, bounces on the
    /// felt, the rails and the cups (solid truncated cones with a rim), and a scoring trigger deep inside each cup that
    /// only a ball that came down through the opening can reach.
    /// </summary>
    public static class PongPhysics
    {
        public const int PreviewStride = 10;    // one preview point every 10 fixed steps

        static double Clamp(double n, double min, double max) => Math.Max(min, Math.Min(max, n));

        public static PongFlight Launch(PongTuning t, double angleDeg, double power)
        {
            double angle = Clamp(double.IsNaN(angleDeg) ? 0 : angleDeg, -t.MaxAngle, t.MaxAngle) * Math.PI / 180;
            power = Clamp(double.IsNaN(power) ? 0 : power, 0, 1);
            double loft = Math.Tan(t.LoftDegrees * Math.PI / 180), drop = t.ReleaseHeight - t.CupHeight;
            double range = t.MinRange + power * t.RangeSpan;
            double horizontal = Math.Sqrt(t.Gravity * range * range / (2 * (drop + range * loft)));
            var f = new PongFlight
            {
                Angle = angle * 180 / Math.PI, Power = power, Range = range,
                Start = new PongVec(0, 0, t.ReleaseHeight),
                Velocity0 = new PongVec(Math.Sin(angle) * horizontal, Math.Cos(angle) * horizontal, horizontal * loft)
            };
            f.P = f.Start; f.V = f.Velocity0;
            return f;
        }

        /// <summary>Aim whose open arc crosses the rim plane at the given point (the centre of a cup's opening).</summary>
        public static (double angle, double power) AimFor(PongTuning t, PongVec target) =>
            (Math.Atan2(target.X, target.Y) * 180 / Math.PI, (Math.Sqrt(target.X * target.X + target.Y * target.Y) - t.MinRange) / t.RangeSpan);

        static void Touch(PongFlight f, PongSurface s, int cup, PongVec point, double speed)
        {
            if (speed < .05) return;
            f.Contacts.Add(new PongContact { Time = f.Elapsed, Surface = s, Cup = cup, Point = point, Speed = speed });
        }

        /// <summary>Advances the ball by one fixed step. Returns false once the flight is resolved.</summary>
        public static bool Step(PongTuning t, PongFlight f, PongVec[] cups, bool[] cupsUp)
        {
            if (f.Resolved) return false;
            double h = t.FixedStep, r = t.BallRadius, prevZ = f.P.Z;
            f.V.Z -= t.Gravity * h;
            f.P = f.P + f.V * h; f.Elapsed += h; f.Steps++;

            // Cups: the wall is the segment (bottomR, 0)-(topR, height) turned round the cup axis. The closest wall
            // point to the ball lies in the ball's own radial plane, so this is a circle against a segment in (rho, z).
            for (int i = 0; i < cups.Length; i++)
            {
                if (!cupsUp[i]) continue;
                double dx = f.P.X - cups[i].X, dy = f.P.Y - cups[i].Y, rho = Math.Sqrt(dx * dx + dy * dy);
                if (rho > t.CupTopRadius + r + .001 || f.P.Z > t.CupHeight + r + .001) { if (f.InsideCup == i) f.InsideCup = -1; continue; }

                if (prevZ > t.CupHeight && f.P.Z <= t.CupHeight && rho < t.CupTopRadius)
                {   // centre came down through the opening
                    f.InsideCup = i; f.EntryOffset = rho; f.CleanEntry = f.Contacts.Count == 0;
                }
                double ax = t.CupBottomRadius, bx = t.CupTopRadius, bz = t.CupHeight;
                double sx = bx - ax, sz = bz, k = Clamp(((rho - ax) * sx + f.P.Z * sz) / (sx * sx + sz * sz), 0, 1);
                double qx = ax + sx * k, qz = sz * k, nx = rho - qx, nz = f.P.Z - qz, dist = Math.Sqrt(nx * nx + nz * nz);
                if (dist < r && dist > 1e-9 && rho > 1e-9)
                {
                    nx /= dist; nz /= dist;
                    var n = new PongVec(dx / rho * nx, dy / rho * nx, nz);
                    f.P = f.P + n * (r - dist);
                    double vn = PongVec.Dot(f.V, n);
                    if (vn < 0)
                    {
                        var surface = k > .97 ? PongSurface.CupRim : nx < 0 ? PongSurface.CupInside : PongSurface.CupOutside;
                        Touch(f, surface, i, new PongVec(cups[i].X + dx / rho * qx, cups[i].Y + dy / rho * qx, qz), -vn);
                        var vt = f.V - n * vn;
                        f.V = vt * (1 - t.CupFriction) - n * (vn * t.CupRestitution);
                    }
                }
                if (f.InsideCup == i)
                {
                    if (f.P.Z > t.CupHeight + r) f.InsideCup = -1;      // popped back out
                    else if (f.P.Z <= t.CupHeight * (1 - t.ScoreDepth) && rho < t.CupRadiusAt(f.P.Z))
                    {
                        f.Resolved = true; f.End = PongEnd.Scored; f.Cup = i; return false;
                    }
                }
            }

            bool over = t.OverTable(f.P.X, f.P.Y);
            if (over)
            {
                // Rails keep a low ball on the table; a ball above them flies off.
                if (f.P.Z < t.RailHeight + r * .5)
                {
                    double lim = t.TableHalfWidth - r;
                    if (Math.Abs(f.P.X) > lim && f.P.X * f.V.X > 0) { Touch(f, PongSurface.Rail, -1, new PongVec(Math.Sign(f.P.X) * t.TableHalfWidth, f.P.Y, f.P.Z), Math.Abs(f.V.X)); f.P.X = Math.Sign(f.P.X) * lim; f.V.X *= -t.RailRestitution; }
                    if (f.P.Y > t.TableFar - r && f.V.Y > 0) { Touch(f, PongSurface.Rail, -1, new PongVec(f.P.X, t.TableFar, f.P.Z), f.V.Y); f.P.Y = t.TableFar - r; f.V.Y *= -t.RailRestitution; }
                    if (f.P.Y < t.TableNear + r && f.V.Y < 0) { Touch(f, PongSurface.Rail, -1, new PongVec(f.P.X, t.TableNear, f.P.Z), -f.V.Y); f.P.Y = t.TableNear + r; f.V.Y *= -t.RailRestitution; }
                }
                if (f.P.Z < r && f.V.Z <= 0)
                {
                    f.P.Z = r;
                    if (-f.V.Z > t.RestSpeed)
                    {
                        Touch(f, PongSurface.Table, -1, new PongVec(f.P.X, f.P.Y, 0), -f.V.Z);
                        f.V.Z = -f.V.Z * t.TableRestitution; f.V.X *= 1 - t.TableFriction; f.V.Y *= 1 - t.TableFriction; f.Rolling = false;
                    }
                    else
                    {
                        if (!f.Rolling && f.Contacts.Count == 0) Touch(f, PongSurface.Table, -1, new PongVec(f.P.X, f.P.Y, 0), Math.Max(.06, -f.V.Z));
                        f.V.Z = 0; f.Rolling = true;
                        double slow = Math.Max(0, 1 - t.RollFriction * h); f.V.X *= slow; f.V.Y *= slow;
                    }
                }
                else if (f.P.Z > r + 1e-6) f.Rolling = false;
            }
            else if (f.P.Z < 0) { f.Resolved = true; f.End = PongEnd.OffTable; return false; }

            if (f.Rolling && f.V.Horizontal < .12 && f.InsideCup < 0) { f.Resolved = true; f.End = PongEnd.Rest; return false; }
            if (f.Elapsed > t.MaxFlightSeconds || (f.Contacts.Count > 0 && f.Elapsed - f.Contacts[0].Time > t.SettleAfterContact))
            { f.Resolved = true; f.End = PongEnd.Timeout; return false; }
            return true;
        }

        /// <summary>Runs a flight to its end (tests, and the reference result the live ball must reproduce).</summary>
        public static PongFlight Simulate(PongTuning t, double angle, double power, PongVec[] cups, bool[] cupsUp)
        {
            var f = Launch(t, angle, power);
            while (Step(t, f, cups, cupsUp)) { }
            return f;
        }

        /// <summary>The same launch and the same steps as the real ball, stopped at the first contact: the felt, a
        /// rail, any part of a cup, or the mouth of a cup the ball drops into.</summary>
        public static PongPreview Predict(PongTuning t, double angle, double power, PongVec[] cups, bool[] cupsUp)
        {
            var f = Launch(t, angle, power); var p = new PongPreview();
            p.Points.Add(f.P);
            while (true)
            {
                bool alive = Step(t, f, cups, cupsUp);
                if (f.Contacts.Count > 0) { var c = f.Contacts[0]; p.Surface = c.Surface; p.Cup = c.Cup; p.Contact = f.P; break; }
                if (f.InsideCup >= 0) { p.Surface = PongSurface.CupMouth; p.Cup = f.InsideCup; p.Contact = f.P; break; }
                if (!alive) { p.Surface = PongSurface.None; p.Contact = f.P; break; }
                if (f.Steps % PreviewStride == 0) p.Points.Add(f.P);
            }
            p.Points.Add(p.Contact);
            p.Seconds = f.Elapsed;
            p.Distance = (p.Contact - f.Start).Horizontal;
            if (f.InsideCup >= 0) p.TargetCup = f.InsideCup;
            else if (p.Surface == PongSurface.CupRim)
            {   // a rim clip whose centre is still inside the rim circle plausibly drops in
                double dx = f.P.X - cups[p.Cup].X, dy = f.P.Y - cups[p.Cup].Y;
                if (Math.Sqrt(dx * dx + dy * dy) < t.CupTopRadius) p.TargetCup = p.Cup;
            }
            return p;
        }
    }

    public enum PongState { Intro, Ready, Aiming, Throwing, Resolving, Celebration, Results }
    public enum PongPhase { Ready, Playing, Done }
    public enum PongFeedback { None, Hit, Miss }
    public enum PongOutcome { None, PerfectArc, GreatShot, RimIn, BounceShot, RimOut, Short, Long, WideLeft, WideRight }

    /// <summary>A finished round, and the order records are ranked in: more cups, then fewer shots, then less time.</summary>
    public struct PongRound
    {
        public int Cups, Shots, Ms;
        public bool Cleared => Cups >= PongGame.CupCount;
        public double Accuracy => Shots > 0 ? (double)Cups / Shots : 0;
        public static bool Better(PongRound a, PongRound b)
        {
            if (a.Cups != b.Cups) return a.Cups > b.Cups;
            if (a.Shots != b.Shots) return b.Shots <= 0 || (a.Shots > 0 && a.Shots < b.Shots);
            return b.Ms <= 0 ? a.Ms > 0 : a.Ms > 0 && a.Ms < b.Ms;
        }
        public static string Clock(int ms) => (ms / 60000) + ":" + (ms / 1000 % 60).ToString("00") + "." + (ms / 100 % 10);
    }

    /// <summary>
    /// Red Door Beer Pong rules ("physics-v2"). Six cups in a tight triangle, ten shots, ninety seconds. State machine:
    /// Intro, Ready, Aiming (pull-back held), Throwing (arm comes forward; the ball leaves the hand when it ends),
    /// Resolving (ball in play under PongPhysics), Celebration (a cup went down), Results.
    /// A throw is counted once, when it is committed; a cup is cleared once, when the ball sinks into it. A throw
    /// committed before the buzzer is always played out.
    /// </summary>
    public sealed class PongGame
    {
        public const string RulesId = "physics-v2";
        public const int CupCount = 6, PointsPerCup = 100;
        /// <summary>Bounds a saved record must fit (shipped tuning): shots per round, the least time one cup can take
        /// (wind-up plus the shortest flight) and the buzzer plus one last flight.</summary>
        public const int MaxShots = 10, MinMsPerCup = 600, MaxRoundMs = 100000;
        public const double CupSpacing = .215, RackBack = 2.45;
        public const double PullSide = 75, PullForward = -25, PullBack = 85, PullDeadZone = 12, PullZero = 5, PullAnglePerUnit = .38;
        static readonly double Row = CupSpacing * Math.Sqrt(3) / 2;

        /// <summary>Back row (3), middle row (2), front cup: a touching triangle pointing at the thrower.</summary>
        public static readonly PongVec[] Cups =
        {
            new PongVec(-CupSpacing, RackBack), new PongVec(0, RackBack), new PongVec(CupSpacing, RackBack),
            new PongVec(-CupSpacing / 2, RackBack - Row), new PongVec(CupSpacing / 2, RackBack - Row), new PongVec(0, RackBack - 2 * Row)
        };

        public readonly PongTuning Tuning;
        public int Shots => Tuning.Shots;
        public double Seconds => Tuning.Seconds;

        public PongState State = PongState.Intro;
        public double Time, Remaining, Wait, ThrowT;
        public int Score, Attempts;
        public string Message = "";
        public PongFeedback Feedback; public PongOutcome LastOutcome;
        public readonly bool[] CupsUp = { true, true, true, true, true, true };
        public double Angle, Power = .55;
        public double PullX, PullY;
        bool _hasDragAim; double _dragAngle, _dragPower, _acc;
        public PongFlight Flight, LastShot;
        public bool Recorded, NewBest;
        public int ShotSerial;              // increments on every committed throw
        public int CompletionMs;            // clock when the sixth cup went down (0 until then)
        public int BouncesScored, CleanScored;

        public PongGame(PongTuning tuning = null) { Tuning = tuning ?? PongTuning.Standard(); Remaining = Tuning.Seconds; }

        public PongPhase Phase => State == PongState.Intro ? PongPhase.Ready : State == PongState.Results ? PongPhase.Done : PongPhase.Playing;
        public bool Dragging => State == PongState.Aiming;
        public int CupsLeft => CupsUp.Count(c => c);
        public int CupsCleared => Score / PointsPerCup;
        public bool CanAct => (State == PongState.Ready || State == PongState.Aiming) && Remaining > 0;
        /// <summary>A throw is committed and not finished: no aiming, no second ball.</summary>
        public bool Busy => State == PongState.Throwing || State == PongState.Resolving || State == PongState.Celebration;
        public bool BallInPlay => State == PongState.Resolving && Flight != null && !Flight.Resolved;
        /// <summary>0..1 through the forward throwing motion; the ball leaves the hand at 1.</summary>
        public double ThrowProgress => State == PongState.Throwing ? Math.Min(1, ThrowT / Tuning.ThrowSeconds) : Flight != null ? 1 : 0;
        public PongVec ReleasePoint => new PongVec(0, 0, Tuning.ReleaseHeight);
        public PongRound Round => new PongRound { Cups = CupsCleared, Shots = Attempts, Ms = CupsLeft == 0 ? CompletionMs : (int)Math.Round(Time * 1000) };

        static double Clamp(double n, double min, double max) => Math.Max(min, Math.Min(max, n));
        static bool Bad(double n) => double.IsNaN(n) || double.IsInfinity(n);

        public static string Feet(double metres) => (metres * 3.28084).ToString("0.0", CultureInfo.InvariantCulture) + " ft";
        public (double angle, double power) AimFor(int cup) => PongPhysics.AimFor(Tuning, Cups[cup]);

        /// <summary>Prediction for the current aim, from the same launch and steps the ball will use.</summary>
        public PongPreview Preview() => PongPhysics.Predict(Tuning, Angle, Power, Cups, CupsUp);

        // ---------------------------------------------------------------- input

        public bool Start()
        {
            if (State != PongState.Intro) return false;
            State = PongState.Ready; Message = "Pull the ball back, line up the arc, then release."; return true;
        }

        public bool Aim(double angle, double power)
        {
            if (!CanAct || Bad(angle) || Bad(power)) return false;
            Angle = Clamp(angle, -Tuning.MaxAngle, Tuning.MaxAngle); Power = Clamp(power, 0, 1); return true;
        }

        public bool DragStart()
        {
            if (State != PongState.Ready || Remaining <= 0) return false;
            _hasDragAim = true; _dragAngle = Angle; _dragPower = Power; State = PongState.Aiming; PullX = PullY = 0; return true;
        }

        /// <summary>Pull in pull units: x sideways (-75..75), y back toward the player (-25..85). Farther back is more
        /// power; pulling to one side sends the ball to the other, like a slingshot.</summary>
        public bool Drag(double x, double y)
        {
            if (State != PongState.Aiming || Bad(x) || Bad(y)) return false;
            PullX = Clamp(x, -PullSide, PullSide); PullY = Clamp(y, PullForward, PullBack);
            Angle = Clamp(-PullX * PullAnglePerUnit, -Tuning.MaxAngle, Tuning.MaxAngle); Power = Clamp((PullY - PullZero) / (PullBack - PullZero), 0, 1); return true;
        }

        /// <summary>True while the pull is inside the dead zone: releasing now cancels instead of throwing.</summary>
        public bool InDeadZone => State == PongState.Aiming && PullY < PullDeadZone;

        /// <summary>Cancelled pulls restore the previous aim and never consume a shot.</summary>
        public bool DragCancel()
        {
            if (State != PongState.Aiming) return false;
            if (_hasDragAim) { Angle = _dragAngle; Power = _dragPower; }
            State = PongState.Ready; PullX = PullY = 0; _hasDragAim = false; return true;
        }

        public bool DragRelease()
        {
            if (State != PongState.Aiming) return false;
            if (PullY < PullDeadZone || Remaining <= 0) { DragCancel(); return false; }
            return Throw();
        }

        /// <summary>Commits a throw with the current aim (pull release, button, key or controller).</summary>
        public bool Throw()
        {
            if (!CanAct) return false;
            PullX = PullY = 0; _hasDragAim = false;
            State = PongState.Throwing; ThrowT = 0; Attempts++; ShotSerial++; Flight = null;
            Message = "Ball in flight…"; Feedback = PongFeedback.None; LastOutcome = PongOutcome.None;
            return true;
        }
        public bool Toss() => Throw();

        // ---------------------------------------------------------------- clock and flight

        void Tick(double seconds) { Time += seconds; Remaining = Math.Max(0, Tuning.Seconds - Time); }

        public PongGame Step(double dt)
        {
            if (State == PongState.Intro || State == PongState.Results || Bad(dt) || dt <= 0) return this;
            double left = Math.Min(dt, 1);
            for (int guard = 0; left > 1e-12 && guard < 16 && State != PongState.Results; guard++)
            {
                switch (State)
                {
                    case PongState.Ready:
                    case PongState.Aiming:
                        Tick(left); left = 0;
                        if (Remaining <= 0) { if (State == PongState.Aiming) DragCancel(); Finish(); }
                        break;
                    case PongState.Throwing:
                    {
                        double use = Math.Min(left, Tuning.ThrowSeconds - ThrowT); ThrowT += use; Tick(use); left -= use;
                        if (ThrowT >= Tuning.ThrowSeconds - 1e-12)
                        {   // release event: the ball leaves the hand with the calculated velocity
                            Flight = PongPhysics.Launch(Tuning, Angle, Power); _acc = 0; State = PongState.Resolving;
                        }
                        break;
                    }
                    case PongState.Resolving:
                        if (!Flight.Resolved)
                        {
                            _acc += left; Tick(left); left = 0;
                            while (_acc >= Tuning.FixedStep && PongPhysics.Step(Tuning, Flight, Cups, CupsUp)) _acc -= Tuning.FixedStep;
                            if (Flight.Resolved) Resolve();
                        }
                        else
                        {
                            double use = Math.Min(left, Wait); Wait -= use; Tick(use); left -= use;
                            if (Wait <= 1e-12) Next();
                        }
                        break;
                    case PongState.Celebration:
                    {
                        double use = Math.Min(left, Wait); Wait -= use; Tick(use); left -= use;
                        if (Wait <= 1e-12) Next();
                        break;
                    }
                }
            }
            return this;
        }

        void Resolve()
        {
            var f = Flight;
            if (f.Hit)
            {
                CupsUp[f.Cup] = false; Score += PointsPerCup; Feedback = PongFeedback.Hit;
                if (CupsLeft == 0) CompletionMs = (int)Math.Round(Time * 1000);
                bool table = f.TouchedTable, cup = f.TouchedRim || f.Contacts.Any(c => c.Surface == PongSurface.CupOutside);
                LastOutcome = table ? PongOutcome.BounceShot : cup ? PongOutcome.RimIn
                    : f.CleanEntry && f.EntryOffset <= Tuning.PerfectOffset ? PongOutcome.PerfectArc : PongOutcome.GreatShot;
                if (table) BouncesScored++; else if (!cup) CleanScored++;
                Message = $"CUP DOWN! {CupsCleared} of {CupCount} cleared.";
                State = PongState.Celebration; Wait = Tuning.CelebrationSeconds;
            }
            else
            {
                Feedback = PongFeedback.Miss; LastOutcome = ClassifyMiss(f); Wait = Tuning.MissSeconds;
                switch (LastOutcome)
                {
                    case PongOutcome.RimOut: Message = "RIM OUT! A touch closer to the centre."; break;
                    case PongOutcome.WideLeft: Message = "WIDE LEFT · Adjust your aim."; break;
                    case PongOutcome.WideRight: Message = "WIDE RIGHT · Adjust your aim."; break;
                    case PongOutcome.Short: Message = "SHORT · Pull back farther for more power."; break;
                    default: Message = "LONG · Ease off the power."; break;
                }
            }
            LastShot = f;
        }

        PongOutcome ClassifyMiss(PongFlight f)
        {
            if (f.TouchedCup) return PongOutcome.RimOut;
            var at = f.Contacts.Count > 0 ? f.Contacts[0].Point : f.P;
            int nearest = -1; double best = double.PositiveInfinity;
            for (int i = 0; i < Cups.Length; i++)
            {
                if (!CupsUp[i]) continue;
                double d = Math.Sqrt((at.X - Cups[i].X) * (at.X - Cups[i].X) + (at.Y - Cups[i].Y) * (at.Y - Cups[i].Y));
                if (d < best) { best = d; nearest = i; }
            }
            if (nearest < 0) return PongOutcome.Long;
            double depth = at.Y - Cups[nearest].Y, lateral = at.X - Cups[nearest].X;
            if (Math.Abs(lateral) > Tuning.CupTopRadius + Tuning.BallRadius && Math.Abs(lateral) > Math.Abs(depth)) return lateral < 0 ? PongOutcome.WideLeft : PongOutcome.WideRight;
            return depth < 0 ? PongOutcome.Short : PongOutcome.Long;
        }

        void Next()
        {
            Wait = 0; Flight = null; Feedback = PongFeedback.None;
            if (Attempts >= Tuning.Shots || CupsLeft == 0 || Remaining <= 0) Finish(); else State = PongState.Ready;
        }

        void Finish() { State = PongState.Results; Flight = null; Wait = 0; PullX = PullY = 0; }

        public string Details => $"{Attempts} of {Shots} shots · {CupsLeft} cups left";
        public string Result => $"{Attempts} shots used." + (CupsLeft == 0 ? " The tavern has a new contender!" : "");
    }
}
