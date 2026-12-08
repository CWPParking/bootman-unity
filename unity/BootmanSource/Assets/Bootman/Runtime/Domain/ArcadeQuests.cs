using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    public enum ArcadePhase { Ready, Playing, Done }
    public enum ArcadeFeedback { None, Hit, Miss }

    /// <summary>
    /// The three short town games from reference-web/dist/sidequests.js, ported verbatim:
    /// "hide" (playground hide and seek: three kids in eight spots, 35 s), "fetch" (five timed throws for Buddy, 40 s)
    /// and "hotdog" (alternate Bite and Chew, three bites per hot dog, 25 s). 100 points per find / catch / hot dog.
    /// Like the other mini games they keep their own records and never change parking money or jobs.
    /// </summary>
    public sealed class ArcadeQuest
    {
        public const int Spots = 8, Kids = 3, FetchThrows = 5, BitesPerHotDog = 3;
        public const double FetchWindow = .19, MinBiteGap = .20, ResultWait = 1.05;

        public readonly string Id;
        public ArcadePhase Phase = ArcadePhase.Ready;
        public double Time, Remaining, Wait, Turn, LastBite = -1;
        public int Score, Attempts, Bites;
        public string Message = "";
        public ArcadeFeedback Feedback;
        public readonly List<int> Found = new List<int>(), Searched = new List<int>();
        public readonly int[] Hidden;
        /// <summary>Hot dog contest: true when the next input must be a bite, false when it must be a chew.</summary>
        public bool ExpectBite = true;
        public bool Recorded;

        ArcadeQuest(string id, IRandom rng)
        {
            Id = id; Remaining = SideQuests.Get(id).Seconds;
            var spots = Enumerable.Range(0, Spots).ToArray();
            for (int i = spots.Length - 1; i > 0; i--)
            {
                double r = rng != null ? rng.Next01() : .5; if (double.IsNaN(r)) r = 0;
                int j = Math.Min(i, (int)Math.Floor(Math.Max(0, r) * (i + 1)));
                (spots[i], spots[j]) = (spots[j], spots[i]);
            }
            Hidden = spots.Take(Kids).ToArray();
        }

        /// <summary>Creates "hide", "fetch" or "hotdog". Other ids (including pong and baseball, which have their own
        /// classes) return null.</summary>
        public static ArcadeQuest Create(string id, IRandom rng = null)
            => id == "hide" || id == "fetch" || id == "hotdog" ? new ArcadeQuest(id, rng) : null;

        /// <summary>Fetch: the moving marker, 0..1. A throw is caught while it is within FetchWindow of the middle.</summary>
        public double Meter => .5 + .5 * Math.Sin(Time * 2.7);
        public bool MeterInZone => Math.Abs(Meter - .5) <= FetchWindow;
        public bool CanAct => Phase == ArcadePhase.Playing && Wait <= 0 && Remaining > 0;
        public int Count => Score / 100;

        void Finish() { if (Phase == ArcadePhase.Playing) { Phase = ArcadePhase.Done; Remaining = Math.Max(0, Remaining); } }

        bool ReachedEnd => Id == "hide" ? Found.Count == Kids || Searched.Count == Spots : Id == "fetch" && Attempts >= FetchThrows;

        public ArcadeQuest Step(double dt)
        {
            if (Phase != ArcadePhase.Playing || double.IsNaN(dt) || double.IsInfinity(dt) || dt <= 0) return this;
            double seconds = Math.Min(dt, 1); Time += seconds; Remaining = Math.Max(0, Remaining - seconds);
            if (Remaining <= 0) { Finish(); return this; }
            if (Wait > 0)
            {
                Wait = Math.Max(0, Wait - seconds);
                if (Wait == 0)
                {
                    if (ReachedEnd) { Finish(); return this; }
                    Turn = Time; Feedback = ArcadeFeedback.None; Message = "";
                }
            }
            return this;
        }

        public bool Start()
        {
            if (Phase != ArcadePhase.Ready) return false;
            Phase = ArcadePhase.Playing; return true;
        }

        /// <summary>Hide and seek: check one of the eight spots. Each spot can be checked once.</summary>
        public bool Search(int spot)
        {
            if (Id != "hide" || !CanAct || spot < 0 || spot >= Spots || Searched.Contains(spot)) return false;
            Searched.Add(spot); bool found = Array.IndexOf(Hidden, spot) >= 0;
            if (found) { Found.Add(spot); Score += 100; }
            Message = found ? "Found you! Come join the search." : "Nobody here. Keep looking!";
            Feedback = found ? ArcadeFeedback.Hit : ArcadeFeedback.Miss;
            if (ReachedEnd) Finish();
            return true;
        }

        /// <summary>Fetch: throw now. Buddy catches it if the marker is in the green zone.</summary>
        public bool Throw()
        {
            if (Id != "fetch" || !CanAct) return false;
            bool hit = MeterInZone;
            if (hit) Score += 100;
            Message = hit ? "Buddy caught it! Who’s a good dog?" : "A little wide! Buddy brings it back anyway.";
            Attempts++; Wait = ResultWait; Feedback = hit ? ArcadeFeedback.Hit : ArcadeFeedback.Miss;
            return true;
        }

        public bool Bite() => Eat(true);
        public bool Chew() => Eat(false);

        bool Eat(bool bite)
        {
            if (Id != "hotdog" || !CanAct) return false;
            if (Time - LastBite < MinBiteGap) return false;
            if (bite != ExpectBite) { Message = (ExpectBite ? "Bite" : "Chew") + " next! Find your rhythm."; return false; }
            LastBite = Time; ExpectBite = !bite;
            if (!bite)
            {
                Bites++;
                if (Bites == BitesPerHotDog) { Bites = 0; Score += 100; Message = "Another one down! The crowd goes wild!"; Feedback = ArcadeFeedback.Hit; }
                else Message = "Nice rhythm! Keep it going.";
            }
            else Message = "Now chew!";
            return true;
        }
    }
}
