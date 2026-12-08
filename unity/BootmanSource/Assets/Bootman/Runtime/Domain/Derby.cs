using System;
using System.Collections.Generic;

namespace Bootman.Domain
{
    public enum DerbyPhase { Ready, Playing, Done }
    public enum DerbyMode { Contact, Power }
    public enum DerbyTiming { Early, Late, Perfect }
    public enum DerbyFeedback { None, Hit, Miss }
    public enum DerbyFinish { None, Outs, Time }

    public sealed class DerbyModeInfo
    {
        public string Label; public double Window, HomeRunWindow, PerfectWindow; public int Distance;
    }

    public sealed class DerbyPitch
    {
        public string Kind; public int Mph; public double Duration, Break, Delay;
    }

    public sealed class DerbyShot
    {
        public int Distance, Fence = 375; public bool HomeRun, Foul; public double Spray; public DerbyTiming Timing;
    }

    /// <summary>
    /// Home Run Derby rules, ported verbatim from reference-web/dist/derby.js ("derby-v1"): a 90 second batting contest
    /// with ten outs. Every fair ball over the fence is one homer (100 points). The simulation is separate from
    /// rendering, so the pitch preview and the swing use the same pitch clock even on a slow frame. Contact has the
    /// wider home-run window; perfect Power travels farther. A ball launched before the buzzer completes its flight.
    /// </summary>
    public sealed class DerbyGame
    {
        public const string RulesId = "derby-v1";
        public const double Seconds = 90;
        public const int Outs = 10, PointsPerHomer = 100, MaxScore = 10000, DeckSize = 60;

        public static readonly DerbyModeInfo Contact = new DerbyModeInfo { Label = "Contact", Window = .285, HomeRunWindow = .105, PerfectWindow = .035, Distance = 420 };
        public static readonly DerbyModeInfo Power = new DerbyModeInfo { Label = "Power", Window = .19, HomeRunWindow = .075, PerfectWindow = .025, Distance = 480 };
        public static DerbyModeInfo Info(DerbyMode m) => m == DerbyMode.Contact ? Contact : Power;

        /// <summary>The swing for a power setting from 0 (CONTROL, exactly the Contact style) to 1 (MAX, exactly the
        /// Power style). In between, every timing window and the perfect distance blend linearly, so more power always
        /// means a tighter window and a longer ball. The two ends are the approved derby-v1 styles, unchanged.</summary>
        public static DerbyModeInfo Info(double power)
        {
            double p = double.IsNaN(power) ? 1 : Clamp(power, 0, 1);
            if (p <= 0) return Contact; if (p >= 1) return Power;
            return new DerbyModeInfo
            {
                Label = JsRound(p * 100) + "% power",
                Window = Contact.Window + (Power.Window - Contact.Window) * p,
                HomeRunWindow = Contact.HomeRunWindow + (Power.HomeRunWindow - Contact.HomeRunWindow) * p,
                PerfectWindow = Contact.PerfectWindow + (Power.PerfectWindow - Contact.PerfectWindow) * p,
                Distance = JsRound(Contact.Distance + (Power.Distance - Contact.Distance) * p),
            };
        }

        /// <summary>Exit velocity shown with a hit (presentation only): 480 ft reads as 104 mph.</summary>
        public static int ExitVelocityMph(int distanceFeet) => distanceFeet <= 0 ? 0 : JsRound(distanceFeet * 13.0 / 60.0);

        static readonly DerbyPitch[] Pitches =
        {
            new DerbyPitch { Kind = "Fastball", Mph = 94, Duration = 1.38, Break = 0 },
            new DerbyPitch { Kind = "Curveball", Mph = 78, Duration = 1.76, Break = 34 },
            new DerbyPitch { Kind = "Changeup", Mph = 72, Duration = 2.05, Break = -16 },
        };

        public DerbyPhase Phase = DerbyPhase.Ready;
        public double Time, Remaining = Seconds, Wait, Turn, ShotDuration;
        public int Score, Attempts, OutCount, Longest, TotalFeet, Streak, BestStreak;
        public string Message = "";
        public DerbyFeedback Feedback;
        public DerbyMode Mode = DerbyMode.Power;
        /// <summary>Power slider, 0 (control) to 1 (max). Mode is the nearer end.</summary>
        public double PowerLevel { get; private set; } = 1;
        public DerbyModeInfo Current => Info(PowerLevel);
        public readonly List<DerbyPitch> PitchDeck = new List<DerbyPitch>();
        public DerbyPitch Pitch;
        public DerbyShot LastShot;
        public DerbyFinish FinishedBecause;
        public bool Recorded;
        public int RenderKey;

        static double Clamp(double v, double min, double max) => Math.Min(max, Math.Max(min, v));
        /// <summary>JavaScript Math.round (halves round toward +infinity), not .NET's banker's rounding.</summary>
        static int JsRound(double v) => (int)Math.Floor(v + .5);
        static double SafeRandom(IRandom rng)
        {
            double v = rng != null ? rng.Next01() : .5;
            return double.IsNaN(v) || double.IsInfinity(v) ? .5 : Clamp(v, 0, .999999);
        }

        public DerbyGame(IRandom rng = null)
        {
            int start = (int)Math.Floor(SafeRandom(rng) * 3);
            for (int index = 0; index < DeckSize; index++)
            {
                // A shuffled cadence always includes all three pitches, even with a fixed RNG.
                var p = Pitches[(index + start) % 3]; double variation = SafeRandom(rng);
                PitchDeck.Add(new DerbyPitch { Kind = p.Kind, Break = p.Break, Mph = p.Mph + JsRound((variation - .5) * 6), Duration = p.Duration + (variation - .5) * .14, Delay = .62 + (index % 3) * .08 });
            }
            Pitch = PitchDeck[0];
        }

        public int HomeRuns => Score / PointsPerHomer;
        public bool CanSwing => Phase == DerbyPhase.Playing && Wait <= 0 && Remaining > 0;
        /// <summary>Game time at which the current pitch crosses the plate.</summary>
        public double PlateTime => Turn + Pitch.Delay + Pitch.Duration;
        /// <summary>0 at release, 1 at the plate, up to 1.3 past it. Drives the pitch animation and the timing preview.</summary>
        public double PitchProgress => Clamp((Time - Turn - Pitch.Delay) / Pitch.Duration, 0, 1.3);

        void NextPitch()
        {
            Pitch = PitchDeck[Attempts % PitchDeck.Count]; Turn = Time;
            Feedback = DerbyFeedback.None; Wait = 0; Message = $"{Pitch.Kind} · {Pitch.Mph} mph. Watch it reach the plate.";
            RenderKey++;
        }

        DerbyGame Finish(DerbyFinish reason) { Phase = DerbyPhase.Done; Wait = 0; FinishedBecause = reason; RenderKey++; return this; }

        void FinishSwing(DerbyShot shot, string message)
        {
            Attempts++;
            LastShot = shot;
            if (shot.HomeRun) { Score = Math.Min(MaxScore, Score + PointsPerHomer); Streak++; BestStreak = Math.Max(BestStreak, Streak); Longest = Math.Max(Longest, shot.Distance); TotalFeet += shot.Distance; }
            else { OutCount++; Streak = 0; }
            Message = message; Feedback = shot.HomeRun ? DerbyFeedback.Hit : DerbyFeedback.Miss;
            Wait = shot.Distance > 0 ? 1.8 : 1.05; ShotDuration = Wait; RenderKey++;
        }

        public bool Start()
        {
            if (Phase != DerbyPhase.Ready) return false;
            Phase = DerbyPhase.Playing; NextPitch(); return true;
        }

        public bool SetMode(DerbyMode mode)
        {
            if (Phase == DerbyPhase.Done || Mode == mode) return false;
            Mode = mode; PowerLevel = mode == DerbyMode.Power ? 1 : 0; RenderKey++; return true;
        }

        /// <summary>Sets the power slider (0..1). Allowed at any time before the derby ends, like SetMode.</summary>
        public bool SetPower(double power)
        {
            if (Phase == DerbyPhase.Done || double.IsNaN(power)) return false;
            double p = Clamp(power, 0, 1);
            if (p == PowerLevel) return false;
            PowerLevel = p; Mode = p >= .5 ? DerbyMode.Power : DerbyMode.Contact; RenderKey++; return true;
        }

        public bool Swing()
        {
            if (!CanSwing) return false;
            var mode = Current; double error = Time - PlateTime, gap = Math.Abs(error);
            if (gap > mode.Window)
            {
                FinishSwing(new DerbyShot { Timing = error < 0 ? DerbyTiming.Early : DerbyTiming.Late },
                    $"{(error < 0 ? "Too early" : "Too late")} · Swing and a miss. {OutCount + 1}/{Outs} outs.");
                return true;
            }
            double spray = Clamp(-error / mode.Window * 1.05, -1.05, 1.05);
            bool foul = Math.Abs(spray) > .79;
            int fence = JsRound(365 + 20 * (1 - Math.Abs(spray)));
            // Contact trades maximum distance for a wider useful timing window. The home-run window is explicit so a
            // forgiving "hit" window cannot hide a much narrower scoring window. Perfect contact earns each style's longest shot.
            int distance = gap <= mode.PerfectWindow ? mode.Distance
                : gap <= mode.HomeRunWindow ? JsRound(mode.Distance - (mode.Distance - fence - 1) * (gap - mode.PerfectWindow) / (mode.HomeRunWindow - mode.PerfectWindow))
                : JsRound((fence - 4) * (1 - .55 * (gap - mode.HomeRunWindow) / (mode.Window - mode.HomeRunWindow)));
            bool homeRun = !foul && distance >= fence;
            var timing = gap <= mode.PerfectWindow ? DerbyTiming.Perfect : error < 0 ? DerbyTiming.Early : DerbyTiming.Late;
            var shot = new DerbyShot { Distance = distance, Fence = fence, HomeRun = homeRun, Foul = foul, Spray = spray, Timing = timing };
            string message = homeRun ? $"HOME RUN! {distance} ft" + (Streak > 0 ? $" · {Streak + 1} in a row" : "")
                : foul ? $"{(error < 0 ? "Early" : "Late")} contact · Foul ball. {OutCount + 1}/{Outs} outs."
                : $"{distance} ft · Short of the {fence} ft fence. " + (timing == DerbyTiming.Perfect ? (PowerLevel > 0 && PowerLevel < 1 ? "Add power for more distance." : "Try Power for more distance.") : $"Swing {(error < 0 ? "a little later" : "a little earlier")}.");
            FinishSwing(shot, message); return true;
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
                    if (Remaining == 0) return Finish(DerbyFinish.Time);
                    NextPitch();
                }
                return this;
            }
            if (Remaining == 0) return Finish(DerbyFinish.Time);
            if (PitchProgress > 1.22)
                FinishSwing(new DerbyShot { Timing = DerbyTiming.Late }, $"Pitch missed · {OutCount + 1}/{Outs} outs. Swing as the ball reaches the plate.");
            return this;
        }

        public string Details => $"{HomeRuns} home runs · {OutCount}/{Outs} outs";
        /// <summary>Headline of the results card, as in derby-ui.js (longest, best streak and pitches are shown beside it).</summary>
        public string Result => FinishedBecause == DerbyFinish.Outs ? "Ten outs. Derby complete." : "Time’s up. Derby complete.";
        public string LongestText => Longest > 0 ? Longest + " ft" : "—";
    }
}
