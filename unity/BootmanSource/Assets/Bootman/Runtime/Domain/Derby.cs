using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    public enum DerbyPhase { Ready, Playing, Done }
    public enum DerbyTiming { Early, Late, Perfect }
    public enum DerbyFeedback { None, Hit, Miss }
    public enum DerbyFinish { None, Outs, Time }
    /// <summary>What the pitcher is doing on the shared pitch clock.</summary>
    public enum DerbyPitchStage { Set, Windup, Flight, Resolved }

    /// <summary>
    /// Every tunable number of the Home Run Derby in one place. The defaults are the shipped game; tests and designers
    /// can pass their own copy to DerbyGame.
    /// </summary>
    public sealed class DerbyTuning
    {
        public double Seconds = 90; public int Outs = 10;
        /// <summary>The pitcher stands set before each windup. The POWER slider can be moved during this beat (and
        /// during the pause after the previous pitch); it locks when the windup starts.</summary>
        public double SetSeconds = .45;
        /// <summary>Swing timing window either side of the plate time, at 0% (control) and 100% (max) power. Outside it
        /// the swing misses.</summary>
        public double ControlWindow = .32, MaxWindow = .145;
        /// <summary>|timing error| inside this reads PERFECT.</summary>
        public double ControlPerfect = .04, MaxPerfect = .022;
        /// <summary>Exit velocity of a perfectly struck ball, mph.</summary>
        public double ControlExitMph = 106, MaxExitMph = 112;
        /// <summary>Share of that exit velocity left when contact quality is 0 (edge of the timing window).</summary>
        public double WeakContactShare = .6;
        /// <summary>Launch angle in degrees: ideal, plus this much at the late edge of the window (minus at the early
        /// edge), plus this much for a pitch at the top of the zone (minus at the bottom).</summary>
        public double IdealLaunch = 28, LaunchPerTiming = 6, LaunchPerHeight = 4;
        /// <summary>Air drag as one factor on the vacuum range.</summary>
        public double CarryFactor = .7;
        /// <summary>Contact quality lost at the edge of the strike zone, and per zone-radius beyond it (chasing a ball).</summary>
        public double ZoneEdgeLoss = .12, ChaseLoss = .9;
        /// <summary>Share of pitches thrown outside the zone, and how far strikes spread inside it (zone radii).</summary>
        public double BallShare = .25, StrikeSpread = .8;
        public double FenceLineFeet = 365, FenceCentreBonusFeet = 20, WallFeet = 10, ContactHeightFeet = 3;
        public double FoulSpray = .79, SprayPerWindow = 1.05, SprayPerLocation = .1;
        /// <summary>Pause after a pitch resolves: ball in the air, home run (celebration), swing and miss / called strike, ball taken.</summary>
        public double HitSeconds = 1.8, HomeRunSeconds = 2.7, MissSeconds = 1.05, TakeSeconds = .7;
        /// <summary>How far past the plate (in pitch progress) an unswung pitch is called.</summary>
        public double CalledAt = 1.22;

        public static double Lerp(double a, double b, double t) => a + (b - a) * t;
        public double Window(double power) => Lerp(ControlWindow, MaxWindow, power);
        public double PerfectWindow(double power) => Lerp(ControlPerfect, MaxPerfect, power);
        public double PeakExitMph(double power) => Lerp(ControlExitMph, MaxExitMph, power);
        public double FenceFeet(double spray) => FenceLineFeet + FenceCentreBonusFeet * (1 - Math.Min(1.05, Math.Abs(spray)));
    }

    public sealed class DerbyPitch
    {
        public string Kind; public int Mph; public double Duration, Break, Delay;
        /// <summary>Where the pitch crosses the plate, in strike-zone radii from the middle of the zone (X toward first
        /// base, Y up). Inside radius 1 is a strike.</summary>
        public double X, Y;
        public double Radius => Math.Sqrt(X * X + Y * Y);
        public bool IsStrike => Radius <= 1;
    }

    public sealed class DerbyShot
    {
        /// <summary>The batter did not swing.</summary>
        public bool Taken;
        /// <summary>The pitch was outside the zone (a taken ball is not an out).</summary>
        public bool Ball;
        /// <summary>Bat met ball.</summary>
        public bool Contact;
        public int Distance, Fence = 375, ExitVelocity; public bool HomeRun, Foul, Grounder; public double Spray, LaunchAngle, Quality, ApexFeet, CarryFeet; public DerbyTiming Timing;
        /// <summary>Signed timing error in seconds (negative = early).</summary>
        public double Error;
        /// <summary>Pitch progress at the moment of the swing (1 = over the plate): where along its path the ball was met.</summary>
        public double ContactProgress = 1;
        /// <summary>Fraction of the flight at which the ball passes the fence distance (home runs: when it leaves the park).</summary>
        public double FenceAt => CarryFeet > 0 ? Math.Min(1, Fence / CarryFeet) : 1;
        /// <summary>Height above the field in feet at a fraction of the flight (0 = contact, 1 = landing).</summary>
        public double HeightFeetAt(double u, double contactHeightFeet = 3) => contactHeightFeet * (1 - u) + 4 * ApexFeet * u * (1 - u);
    }

    /// <summary>
    /// Home Run Derby rules ("derby-v2", Chris's spec of 2026-12-08; replaces the web port "derby-v1").
    /// 90 seconds or ten outs. Fastballs, curveballs and changeups arrive on one pitch clock that the animation, the
    /// timing cue and the swing all read. Some pitches miss the zone: taking a ball costs nothing, a taken strike is an
    /// out. A swing is resolved from its timing, the power setting, where the pitch is and the contact quality those
    /// give: exit velocity, launch angle and direction, then a ballistic carry with drag. A fair ball still above the
    /// wall when it reaches the fence is a home run; a miss, a foul, a grounder or a ball that stays in the park is an
    /// out. Nothing is random at swing time. A pitch released before the clock hits zero is played out; no pitch starts
    /// after it. The simulation is engine-free and separate from rendering.
    /// </summary>
    public sealed class DerbyGame
    {
        public const string RulesId = "derby-v2";
        public const int PointsPerHomer = 100, MaxScore = 10000, DeckSize = 60;
        public const int Outs = 10;

        static readonly DerbyPitch[] Pitches =
        {
            new DerbyPitch { Kind = "Fastball", Mph = 94, Duration = 1.38, Break = 0 },
            new DerbyPitch { Kind = "Curveball", Mph = 78, Duration = 1.76, Break = 34 },
            new DerbyPitch { Kind = "Changeup", Mph = 72, Duration = 2.05, Break = -16 },
        };

        public readonly DerbyTuning Tuning;
        public DerbyPhase Phase = DerbyPhase.Ready;
        public double Time, Remaining, Wait, Turn, ShotDuration;
        public int Score, Attempts, OutCount, Longest, TotalFeet, Streak, BestStreak, Swings, BallsTaken;
        public string Message = "";
        public DerbyFeedback Feedback;
        public readonly List<DerbyPitch> PitchDeck = new List<DerbyPitch>();
        public DerbyPitch Pitch;
        public DerbyShot LastShot;
        public DerbyFinish FinishedBecause;
        public bool Recorded;
        public int RenderKey;
        /// <summary>Power slider, 0 (control) to 1 (max).</summary>
        public double PowerLevel { get; private set; } = .8;

        static double Clamp(double v, double min, double max) => Math.Min(max, Math.Max(min, v));
        static int Round(double v) => (int)Math.Floor(v + .5);
        static double Frac(double v) => v - Math.Floor(v);
        static double SafeRandom(IRandom rng)
        {
            double v = rng != null ? rng.Next01() : .5;
            return double.IsNaN(v) || double.IsInfinity(v) ? .5 : Clamp(v, 0, .999999);
        }

        public DerbyGame(IRandom rng = null, DerbyTuning tuning = null)
        {
            Tuning = tuning ?? new DerbyTuning(); Remaining = Tuning.Seconds;
            int start = (int)Math.Floor(SafeRandom(rng) * 3);
            for (int index = 0; index < DeckSize; index++)
            {
                // The cadence always includes all three pitches, and locations spread over the zone, even with a fixed RNG.
                var p = Pitches[(index + start) % 3]; double variation = SafeRandom(rng);
                double u1 = Frac(variation * .731 + index * .6180339887), u2 = Frac(variation * .419 + index * .3819660113), u3 = Frac(variation * .293 + index * .7548776662);
                bool ball = u3 < Tuning.BallShare;
                double radius = ball ? 1.2 + .35 * u1 : Tuning.StrikeSpread * Math.Sqrt(u1), angle = 2 * Math.PI * u2;
                PitchDeck.Add(new DerbyPitch
                {
                    Kind = p.Kind, Break = p.Break, Mph = p.Mph + Round((variation - .5) * 6), Duration = p.Duration + (variation - .5) * .14, Delay = .62 + (index % 3) * .08,
                    X = radius * Math.Cos(angle), Y = radius * Math.Sin(angle)
                });
            }
            Pitch = PitchDeck[0];
        }

        public int HomeRuns => Score / PointsPerHomer;
        bool Live => Phase == DerbyPhase.Playing && Wait <= 0;
        /// <summary>Game time at which the windup starts, the ball leaves the hand and the ball crosses the plate.</summary>
        public double WindupTime => Turn + Tuning.SetSeconds;
        public double ReleaseTime => WindupTime + Pitch.Delay;
        public double PlateTime => ReleaseTime + Pitch.Duration;
        /// <summary>0 at release, 1 at the plate, up to 1.3 past it. Drives the pitch animation and the timing cue.</summary>
        public double PitchProgress => Clamp((Time - ReleaseTime) / Pitch.Duration, 0, 1.3);
        /// <summary>0..1 through the windup.</summary>
        public double WindupProgress => Clamp((Time - WindupTime) / Pitch.Delay, 0, 1);
        public bool Released => Live && Time >= ReleaseTime;
        public DerbyPitchStage Stage => !Live ? DerbyPitchStage.Resolved : Time < WindupTime ? DerbyPitchStage.Set : Time < ReleaseTime ? DerbyPitchStage.Windup : DerbyPitchStage.Flight;
        /// <summary>One swing per pitch: a swing resolves the pitch, so nothing more is accepted until the next one is live.
        /// The pitch already on its way when the clock reaches zero can still be hit.</summary>
        public bool CanSwing => Live;
        /// <summary>The slider is free between pitches and while the pitcher is set; from the windup until the pitch
        /// resolves it is locked.</summary>
        public bool PowerLocked => Live && Time >= WindupTime;
        public double Window => Tuning.Window(PowerLevel);
        public double PerfectWindow => Tuning.PerfectWindow(PowerLevel);

        void NextPitch()
        {
            Pitch = PitchDeck[Attempts % PitchDeck.Count]; Turn = Time;
            Feedback = DerbyFeedback.None; Wait = 0; Message = $"{Pitch.Kind} · {Pitch.Mph} mph. Watch it reach the plate.";
            RenderKey++;
        }

        DerbyGame Finish(DerbyFinish reason) { Phase = DerbyPhase.Done; Wait = 0; FinishedBecause = reason; RenderKey++; return this; }

        /// <summary>Every pitch ends here exactly once: one home run, one out, or (a ball taken) neither.</summary>
        void Resolve(DerbyShot shot, string message, bool out_)
        {
            Attempts++;
            LastShot = shot;
            if (shot.HomeRun) { Score = Math.Min(MaxScore, Score + PointsPerHomer); Streak++; BestStreak = Math.Max(BestStreak, Streak); Longest = Math.Max(Longest, shot.Distance); TotalFeet += shot.Distance; }
            else if (out_) { OutCount++; Streak = 0; }
            Message = message; Feedback = shot.HomeRun ? DerbyFeedback.Hit : out_ ? DerbyFeedback.Miss : DerbyFeedback.None;
            Wait = shot.HomeRun ? Tuning.HomeRunSeconds : shot.Contact ? Tuning.HitSeconds : shot.Taken && shot.Ball ? Tuning.TakeSeconds : Tuning.MissSeconds;
            ShotDuration = Wait; RenderKey++;
        }

        public bool Start()
        {
            if (Phase != DerbyPhase.Ready) return false;
            Phase = DerbyPhase.Playing; NextPitch(); return true;
        }

        /// <summary>Sets the power slider (0..1). Refused while it is locked (windup to result) and after the derby ends.</summary>
        public bool SetPower(double power)
        {
            if (Phase == DerbyPhase.Done || PowerLocked || double.IsNaN(power)) return false;
            double p = Clamp(power, 0, 1);
            if (p == PowerLevel) return false;
            PowerLevel = p; RenderKey++; return true;
        }

        /// <summary>Works out a swing with this timing error at this pitch and power, without changing the game.
        /// Returns null for a swing outside the timing window (a miss).</summary>
        public static DerbyShot Evaluate(DerbyTuning t, DerbyPitch pitch, double power, double error)
        {
            double window = t.Window(power), gap = Math.Abs(error);
            if (gap > window) return null;
            double x = error / window, timingQuality = 1 - x * x, r = pitch.Radius;
            double locationQuality = r <= 1 ? 1 - t.ZoneEdgeLoss * r * r : Math.Max(0, 1 - t.ZoneEdgeLoss - t.ChaseLoss * (r - 1));
            double quality = timingQuality * locationQuality;
            double mph = t.PeakExitMph(power) * (t.WeakContactShare + (1 - t.WeakContactShare) * quality);
            double launch = t.IdealLaunch + t.LaunchPerTiming * x + t.LaunchPerHeight * pitch.Y;
            double spray = Clamp(-x * t.SprayPerWindow + pitch.X * t.SprayPerLocation, -1.2, 1.2);
            int fence = Round(t.FenceFeet(spray));
            bool grounder = launch <= 2, foul = Math.Abs(spray) > t.FoulSpray;
            double fps = mph * 5280.0 / 3600.0, rad = launch * Math.PI / 180;
            double carry = grounder ? mph * 1.1 : fps * fps * Math.Sin(2 * rad) / 32.174 * t.CarryFactor;
            var shot = new DerbyShot
            {
                Contact = true, Ball = !pitch.IsStrike, Error = error, Quality = quality, ExitVelocity = Round(mph), LaunchAngle = launch, Spray = spray, Fence = fence,
                Foul = foul, Grounder = grounder, CarryFeet = carry, Distance = Round(carry), ApexFeet = grounder ? 0 : carry * Math.Tan(rad) / 4,
                Timing = gap <= t.PerfectWindow(power) ? DerbyTiming.Perfect : error < 0 ? DerbyTiming.Early : DerbyTiming.Late
            };
            // A home run is a fair ball that is still above the wall when it reaches the fence: it never touched the ground.
            shot.HomeRun = !foul && !grounder && carry > fence && shot.HeightFeetAt(fence / carry, t.ContactHeightFeet) >= t.WallFeet;
            return shot;
        }

        public bool Swing()
        {
            if (!CanSwing) return false;
            Swings++;
            double error = Time - PlateTime; string when = error < 0 ? "Too early" : "Too late";
            var shot = Evaluate(Tuning, Pitch, PowerLevel, error);
            if (shot == null)
            {
                Resolve(new DerbyShot { Timing = error < 0 ? DerbyTiming.Early : DerbyTiming.Late, Error = error, Ball = !Pitch.IsStrike, ContactProgress = PitchProgress },
                    $"{when} · Swing and a miss. {OutCount + 1}/{Outs} outs.", true);
                return true;
            }
            shot.ContactProgress = PitchProgress;
            string side = error < 0 ? "Early" : "Late";
            string message = shot.HomeRun ? $"HOME RUN! {shot.Distance} ft" + (Streak > 0 ? $" · {Streak + 1} in a row" : "")
                : shot.Foul ? $"{side} contact · Foul ball. {OutCount + 1}/{Outs} outs."
                : shot.Grounder ? $"Ground ball · {OutCount + 1}/{Outs} outs. " + (shot.Ball ? "That pitch was out of the zone." : "Swing a touch later.")
                : $"{shot.Distance} ft · Stayed in the park ({shot.Fence} ft fence). " + (shot.Ball ? "Lay off pitches outside the ring." : shot.Timing == DerbyTiming.Perfect ? "Add power for more distance." : $"Swing {(error < 0 ? "a little later" : "a little earlier")}.");
            Resolve(shot, message, !shot.HomeRun); return true;
        }

        public DerbyGame Step(double dt)
        {
            if (Phase != DerbyPhase.Playing || double.IsNaN(dt) || double.IsInfinity(dt) || dt <= 0) return this;
            double seconds = Math.Min(dt, 1); Time += seconds; Remaining = Math.Max(0, Remaining - seconds);
            if (Wait > 0)
            {
                Wait = Math.Max(0, Wait - seconds);
                if (Wait == 0)
                {
                    if (OutCount >= Outs) return Finish(DerbyFinish.Outs);
                    if (Remaining == 0) return Finish(DerbyFinish.Time); // no new pitch after the buzzer
                    NextPitch();
                }
                return this;
            }
            // Time is up: a pitch still in the pitcher's hand is called off, one already released is played out.
            if (Remaining == 0 && Time < ReleaseTime) return Finish(DerbyFinish.Time);
            if (PitchProgress > Tuning.CalledAt)
            {
                if (Pitch.IsStrike) Resolve(new DerbyShot { Taken = true, Timing = DerbyTiming.Late }, $"Strike looking · {OutCount + 1}/{Outs} outs. That one was in the ring.", true);
                else { BallsTaken++; Resolve(new DerbyShot { Taken = true, Ball = true, Timing = DerbyTiming.Late }, "Ball. Good eye, no out.", false); }
            }
            return this;
        }

        public string Details => $"{HomeRuns} home run{(HomeRuns == 1 ? "" : "s")} · {OutCount}/{Outs} outs";
        public string Result => FinishedBecause == DerbyFinish.Outs ? "Ten outs. Derby complete." : "Time’s up. Derby complete.";
        public string LongestText => Longest > 0 ? Longest + " ft" : "—";
    }
}
