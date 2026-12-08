using System;
using System.Globalization;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Point in beer-pong space (metres): X across the table (+ right), Y down the table away from the thrower,
    /// Z height above the cup-rim plane. The ball leaves from (0, 0, Height).</summary>
    public struct PongVec
    {
        public double X, Y, Z;
        public PongVec(double x, double y, double z = 0) { X = x; Y = y; Z = z; }
    }

    public sealed class PongShot
    {
        public double Range, Power, Angle, Duration, Vx, Vy, Vz;
        public PongVec Landing;
        public double Elapsed; public bool Resolved, Hit; public int Cup = -1; public double MissDistance;
        public PongShot Clone() => (PongShot)MemberwiseClone();
    }

    public enum PongPhase { Ready, Playing, Done }
    public enum PongFeedback { None, Hit, Miss }
    public enum PongMiss { None, Rim, WideLeft, WideRight, Short, Long }

    /// <summary>
    /// Red Door Beer Pong rules, ported verbatim from reference-web/dist/pong.js ("trajectory-v1"). The preview curve and
    /// the live ball use the same projectile (PongGame.Position), so the estimator always ends where the ball lands.
    /// Six cups, ten shots, 90 seconds; each cup scores once; a shot released before the buzzer is still resolved.
    /// </summary>
    public sealed class PongGame
    {
        public const string RulesId = "trajectory-v1";
        public const int Shots = 10, CupCount = 6, PointsPerCup = 100;
        public const double Seconds = 90, Gravity = 9.81, Height = .18, HitRadius = .12, RimRadius = .175, SettleSeconds = .65;
        public const double MaxAngle = 22, MinRange = .8, RangeSpan = 2.05;
        public static readonly double Loft = Math.Tan(58 * Math.PI / 180);

        public static readonly PongVec[] Cups =
        {
            new PongVec(-.42, 2.45), new PongVec(0, 2.45), new PongVec(.42, 2.45),
            new PongVec(-.21, 2.10), new PongVec(.21, 2.10), new PongVec(0, 1.75)
        };

        public PongPhase Phase = PongPhase.Ready;
        public double Time, Remaining = Seconds, Wait;
        public int Score, Attempts;
        public string Message = "";
        public PongFeedback Feedback;
        public PongMiss LastMiss;
        public readonly bool[] CupsUp = { true, true, true, true, true, true };
        public double Angle, Power = .55;
        public bool Dragging; public double PullX, PullY;
        bool _hasDragAim; double _dragAngle, _dragPower;
        public PongShot Flight, LastShot;
        public bool Recorded;
        public int ShotSerial;   // increments on every throw (presentation keys)

        public int CupsLeft => CupsUp.Count(c => c);
        public int CupsCleared => Score / PointsPerCup;
        public bool CanAct => Phase == PongPhase.Playing && Wait <= 0 && Remaining > 0;

        static double Clamp(double n, double min, double max) => Math.Max(min, Math.Min(max, n));

        public static PongShot MakeShot(double angleDeg, double power)
        {
            double angle = Clamp(double.IsNaN(angleDeg) ? 0 : angleDeg, -MaxAngle, MaxAngle) * Math.PI / 180;
            power = Clamp(double.IsNaN(power) ? 0 : power, 0, 1);
            double range = MinRange + power * RangeSpan;
            double horizontal = Math.Sqrt(Gravity * range * range / (2 * (Height + range * Loft)));
            double duration = range / horizontal;
            return new PongShot
            {
                Range = range, Power = power, Angle = angle * 180 / Math.PI, Duration = duration,
                Vx = Math.Sin(angle) * horizontal, Vy = Math.Cos(angle) * horizontal, Vz = horizontal * Loft,
                Landing = new PongVec(Math.Sin(angle) * range, Math.Cos(angle) * range, 0)
            };
        }

        public PongShot Preview() => Flight ?? MakeShot(Angle, Power);

        public static PongVec Position(PongShot s, double seconds)
        {
            double t = Clamp(double.IsNaN(seconds) ? 0 : seconds, 0, s.Duration);
            return new PongVec(s.Vx * t, s.Vy * t, Math.Max(0, Height + s.Vz * t - Gravity * t * t / 2));
        }

        /// <summary>Aim that lands exactly on cup i (used by tests and the keyboard "snap" helper).</summary>
        public static (double angle, double power) AimFor(PongVec target) =>
            (Math.Atan2(target.X, target.Y) * 180 / Math.PI, (Math.Sqrt(target.X * target.X + target.Y * target.Y) - MinRange) / RangeSpan);

        public static string Feet(double metres) => (metres * 3.28084).ToString("0.0", CultureInfo.InvariantCulture) + " ft";

        void Resolve()
        {
            var shot = Flight; var landing = shot.Landing;
            int nearest = -1; double distance = double.PositiveInfinity;
            for (int i = 0; i < Cups.Length; i++)
            {
                if (!CupsUp[i]) continue;
                double gap = Math.Sqrt((landing.X - Cups[i].X) * (landing.X - Cups[i].X) + (landing.Y - Cups[i].Y) * (landing.Y - Cups[i].Y));
                if (gap < distance) { nearest = i; distance = gap; }
            }
            bool hit = nearest >= 0 && distance <= HitRadius, rim = !hit && distance <= RimRadius;
            if (hit)
            {
                CupsUp[nearest] = false; Score += PointsPerCup; Feedback = PongFeedback.Hit; LastMiss = PongMiss.None;
                Message = $"CUP DOWN! {Score / PointsPerCup} of 6 cleared.";
            }
            else
            {
                Feedback = PongFeedback.Miss;
                double depth = nearest >= 0 ? landing.Y - Cups[nearest].Y : 0, lateral = nearest >= 0 ? landing.X - Cups[nearest].X : 0;
                if (rim) { LastMiss = PongMiss.Rim; Message = "RIM OUT! A little closer to the center."; }
                else if (Math.Abs(lateral) > .15 && Math.Abs(lateral) > Math.Abs(depth))
                { LastMiss = lateral < 0 ? PongMiss.WideLeft : PongMiss.WideRight; Message = (lateral < 0 ? "WIDE LEFT" : "WIDE RIGHT") + " · Adjust your angle."; }
                else if (depth < 0) { LastMiss = PongMiss.Short; Message = "SHORT · Pull back farther for more distance."; }
                else { LastMiss = PongMiss.Long; Message = "LONG · Ease off the power."; }
            }
            shot.Resolved = true; shot.Hit = hit; shot.Cup = hit ? nearest : -1;
            LastShot = shot.Clone(); LastShot.MissDistance = distance;
        }

        public PongGame Step(double dt)
        {
            if (Phase != PongPhase.Playing || double.IsNaN(dt) || double.IsInfinity(dt) || dt <= 0) return this;
            double seconds = Math.Min(dt, 1); Time += seconds; Remaining = Math.Max(0, Remaining - seconds);
            if (Flight != null)
            {
                Flight.Elapsed = Math.Min(Flight.Duration, Flight.Elapsed + seconds);
                Wait = Math.Max(0, Wait - seconds);
                if (!Flight.Resolved && Flight.Elapsed >= Flight.Duration - 1e-9) Resolve();
                if (Wait <= 1e-9)
                {
                    Wait = 0; Flight = null; Feedback = PongFeedback.None;
                    if (Attempts >= Shots || CupsLeft == 0 || Remaining <= 0) { Phase = PongPhase.Done; Dragging = false; }
                }
            }
            else if (Remaining <= 0) { Phase = PongPhase.Done; Dragging = false; }
            return this;
        }

        public bool Start()
        {
            if (Phase != PongPhase.Ready) return false;
            Phase = PongPhase.Playing; Message = "Drag the ball back, line up the arc, then release."; return true;
        }

        public bool Aim(double angle, double power)
        {
            if (!CanAct || double.IsNaN(angle) || double.IsNaN(power) || double.IsInfinity(angle) || double.IsInfinity(power)) return false;
            Angle = Clamp(angle, -MaxAngle, MaxAngle); Power = Clamp(power, 0, 1); return true;
        }

        public bool DragStart()
        {
            if (!CanAct || Dragging) return false;
            _hasDragAim = true; _dragAngle = Angle; _dragPower = Power; Dragging = true; PullX = PullY = 0; return true;
        }

        /// <summary>Pull in the web game's SVG units: x sideways (-75..75), y back toward the player (-25..85).</summary>
        public bool Drag(double x, double y)
        {
            if (!CanAct || !Dragging || double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x) || double.IsInfinity(y)) return false;
            PullX = Clamp(x, -75, 75); PullY = Clamp(y, -25, 85);
            Angle = Clamp(-PullX * .38, -MaxAngle, MaxAngle); Power = Clamp((PullY - 5) / 75, 0, 1); return true;
        }

        /// <summary>Cancelled drags restore the previous aim and never consume a shot.</summary>
        public bool DragCancel()
        {
            if (!Dragging) return false;
            if (_hasDragAim) { Angle = _dragAngle; Power = _dragPower; }
            Dragging = false; PullX = PullY = 0; _hasDragAim = false; return true;
        }

        public bool DragRelease()
        {
            if (!CanAct || !Dragging) return false;
            if (PullY < 12) { DragCancel(); return false; }
            Dragging = false; PullX = PullY = 0; _hasDragAim = false;
            return Toss();
        }

        public bool Toss()
        {
            if (!CanAct) return false;
            var shot = MakeShot(Angle, Power); Dragging = false; PullX = PullY = 0; _hasDragAim = false;
            Flight = shot; Attempts++; ShotSerial++; Wait = shot.Duration + SettleSeconds; Message = "Ball in flight…"; Feedback = PongFeedback.None;
            return true;
        }

        public string Details => $"{Attempts} of {Shots} shots · {CupsLeft} cups left";
        public string Result => $"{Attempts} shots used." + (Score == CupCount * PointsPerCup ? " The tavern has a new contender!" : "");
    }
}
