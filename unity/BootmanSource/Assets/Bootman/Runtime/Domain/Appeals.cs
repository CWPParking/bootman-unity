using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    public enum AppealStage { None = 0, Question = 1, Options = 2, Decided = 3 }
    public enum Relief { None = 0, Full = 1, Discount = 2, Free = 3 }

    /// <summary>A customer's story on one removal call. Present=false means no story (kept non-null for JsonUtility).</summary>
    [Serializable]
    public class CustomerAppeal { public bool Present; public string Id = ""; public int Serial; public AppealStage Stage; public Relief Decision; }

    [Serializable]
    public class MercyState
    {
        public int Discounted, Free;
        public List<string> Bag = new List<string>(); public string LastId = ""; public List<string> Recent = new List<string>();
    }

    public sealed class AppealLine { public readonly string Speaker, Text; public AppealLine(string speaker, string text) { Speaker = speaker; Text = text; } }

    public sealed class AppealStory
    {
        public readonly string Id; public readonly bool Heartfelt; public readonly AppealLine[] Lines; public readonly string[] Violations;
        public AppealStory(string id, bool heartfelt, string[] violations, params AppealLine[] lines) { Id = id; Heartfelt = heartfelt; Violations = violations; Lines = lines; }
        public bool Matches(string caseId) => Violations == null || Array.IndexOf(Violations, caseId) >= 0;
        public string Eyebrow => Heartfelt ? "A moment to listen" : "A very creative explanation";
    }

    /// <summary>
    /// Customer appeals, ported from reference-web/dist/appeals.js and the appeal functions in engine.js (release 83).
    /// One removal call in four comes with a story. Bootman may keep the 7.5 fee, charge 3, or remove both boots for
    /// free. Either way one atomic collection returns both boots. Heartfelt stories appear from Level 3 with Alex hired.
    /// Story text is verbatim from the web game.
    /// </summary>
    public static class Appeals
    {
        public const double Chance = .25;
        public const int DiscountFee = 30;
        const int Memory = 8;

        static AppealLine C(string t) => new AppealLine("Customer", t);
        static AppealLine B(string t) => new AppealLine("Bootman", t);
        static AppealStory Funny(string id, string line, string reply, params string[] violations) => new AppealStory(id, false, violations.Length == 0 ? null : violations, C(line), B(reply));
        static AppealStory Heart(string id, string line) => new AppealStory(id, true, null, C(line));

        public static readonly AppealStory[] Stories =
        {
            Funny("goldfish-birthday", "But today is my pet goldfish’s birthday!", "Please tell your goldfish I said happy birthday."),
            Funny("horoscope", "But my horoscope said today was going to be a great day for me!", "It didn’t say anything about your parking."),
            new AppealStory("octuplets", false, null, C("Dude, I just found out my girlfriend is preggo, and she’s having octuplets."), B("Wow, how many kids is that?"), C("Brah, that’s 8 kids… all at once. I just turned 19. I’m not even old enough to drink yet. Can you cut me a break?")),
            Funny("becoming", "I parked across two spaces because I’m saving room for the person I’m becoming.", "Hopefully that person can park.", "double"),
            Funny("dumpster-fire", "I thought the fire lane was for people whose lives are currently a dumpster fire.", "That would explain why it’s always full.", "fire"),
            Funny("reserved-person", "The sign said RESERVED. I’m a very quiet, reserved person. I thought it was a personality requirement.", "Unfortunately, this space requires a permit.", "reservedMissing"),
            Funny("cat-permission", "That cat looked directly at me and blinked twice. Where I’m from, that’s legally binding permission.", "That cat also tried to murder me behind a hatchback."),
            Funny("mercury", "I couldn’t pay for parking because my phone was at one percent. I needed that last percent to check whether Mercury was in retrograde.", "Your parking payment definitely was.", "unpaid"),
            Funny("glasses", "I left my glasses at home. I thought the wheelchair symbol was a little person sitting down to enjoy a sandwich.", "Please let someone else drive you home.", "accessMissing", "accessExpired"),
            Heart("job-interview", "I was interviewing for a job in that store. My daughter and I have been sleeping in this car, but she thinks we’re on a camping trip. If they hire me, maybe I can finally tell her we’re going home."),
            Heart("familiar-memory", "My wife doesn’t recognize me most days anymore. But she still remembers this café and the booth where I proposed. Today she reached across the table and called me by my name. I forgot everything outside that booth."),
            Heart("older-brother", "I’m nineteen. Since our mom died, I’ve been raising my little brother. I came to ask the manager for extra shifts because he needs school shoes. He’s waiting in the car. Please let me explain this to him without making him feel like it’s his fault."),
            Heart("starting-again", "Today was my first day back at work after getting sober. The manager trusted me with a key. It’s a little thing, but nobody’s trusted me with anything in a long time. I’m trying to become someone my family can count on again."),
            Heart("birthday-tradition", "My husband brought me here for breakfast every birthday for forty-three years. This is my first one without him. I ordered his coffee out of habit. When the waitress asked if someone was joining me, I couldn’t answer."),
        };

        public static AppealStory Get(string id) { foreach (var a in Stories) if (a.Id == id) return a; return null; }
        public static bool HeartfeltUnlocked(GameState s) => s.Level >= 3 && s.Rookie.Hired;
        public static bool Pending(Customer c) => c != null && c.Present && c.Appeal.Present && c.Appeal.Stage != AppealStage.Decided;
        public static int DiscountTotal(MercyState m) => m.Discounted * (Rules.Payment - DiscountFee);

        public static int Fee(CustomerAppeal a) => a != null && a.Present && a.Stage == AppealStage.Decided ? (a.Decision == Relief.Free ? 0 : a.Decision == Relief.Discount ? DiscountFee : Rules.Payment) : Rules.Payment;

        static int Roll(IRandom rng, int n) => n <= 0 ? 0 : Math.Min(n - 1, (int)Math.Floor(Math.Max(0, Math.Min(.999999999, rng.Next01())) * n));

        /// <summary>Shuffle-bag draw that avoids the last eight stories and any story another waiting customer is telling.</summary>
        static string Draw(MercyState m, IRandom rng, List<string> allowed, List<string> blocked)
        {
            if (!m.Bag.Any(allowed.Contains))
            {
                var next = allowed.Where(id => !m.Bag.Contains(id)).ToList();
                for (int i = next.Count - 1; i > 0; i--) { int o = Roll(rng, i + 1); var t = next[i]; next[i] = next[o]; next[o] = t; }
                m.Bag.AddRange(next);
            }
            var candidates = m.Bag.Where(allowed.Contains).ToList();
            string id = candidates.FirstOrDefault(x => !m.Recent.Contains(x) && !blocked.Contains(x))
                ?? candidates.Where(x => !blocked.Contains(x)).OrderBy(x => m.Recent.IndexOf(x)).FirstOrDefault() ?? candidates.FirstOrDefault();
            if (id == null) return null;
            m.Bag.Remove(id); m.LastId = id; m.Recent.Remove(id); m.Recent.Add(id);
            if (m.Recent.Count > Memory) m.Recent.RemoveRange(0, m.Recent.Count - Memory);
            return id;
        }

        static bool RivalTarget(GameState s, string id) => s.RivalQueue.Any(e => e.TargetSlot == id);

        /// <summary>
        /// Rolls once per customer, when Bootman goes to collect: 25% of ready customers tell a story. Returns true when
        /// the roll happened (state changed); check Pending(customer) afterwards to see whether a story must be answered.
        /// </summary>
        public static bool Prepare(GameState s, string id, IRandom rng)
        {
            var job = s.Job(id);
            if (!s.Started || job == null || id == Secret.LimoId || Lots.AreaOf(id) != s.Area || job.Worker == Alex.Id || job.Status != JobStatus.Booted || job.Wait > 0) return false;
            var c = job.Customer;
            if (!c.Present || c.CrashCase || c.NeedsGreeting || RivalTarget(s, id) || c.AppealChecked) return false;
            c.AppealChecked = true; string story = null;
            if (rng.Next01() < Chance)
            {
                bool heart = HeartfeltUnlocked(s);
                var allowed = Stories.Where(a => (!a.Heartfelt || heart) && a.Matches(job.Vehicle.CaseId)).Select(a => a.Id).ToList();
                var held = s.Jobs.Where(j => j != job && j.Status == JobStatus.Booted && j.Customer.Present && j.Customer.Appeal.Present).Select(j => j.Customer.Appeal.Id).ToList();
                story = Draw(s.Mercy, rng, allowed, held);
            }
            c.Appeal = story != null ? new CustomerAppeal { Present = true, Id = story, Serial = job.Vehicle.Serial, Stage = AppealStage.Question } : new CustomerAppeal();
            s.Revision++;
            return true;
        }

        static CustomerAppeal Actionable(GameState s, string id)
        {
            var job = s.Job(id);
            if (job == null || job.Status != JobStatus.Booted || job.Wait > 0 || job.Worker == Alex.Id || !job.Customer.Present) return null;
            var c = job.Customer;
            return !c.CrashCase && !c.NeedsGreeting && !RivalTarget(s, id) && c.Appeal.Present && c.Appeal.Serial == job.Vehicle.Serial ? c.Appeal : null;
        }

        /// <summary>"Give this driver a break?" Yes opens the two relief options; No keeps the normal 7.5 fee (also allowed
        /// from the options step, as "charge the normal fee").</summary>
        public static bool Answer(GameState s, string id, bool yes)
        {
            var a = Actionable(s, id);
            if (a == null || a.Stage != AppealStage.Question && a.Stage != AppealStage.Options) return false;
            a.Stage = yes ? AppealStage.Options : AppealStage.Decided; a.Decision = yes ? Relief.None : Relief.Full; s.Revision++;
            return true;
        }

        public static bool ChooseRelief(GameState s, string id, Relief choice)
        {
            var a = Actionable(s, id);
            if (a == null || a.Stage != AppealStage.Options || choice != Relief.Discount && choice != Relief.Free) return false;
            a.Stage = AppealStage.Decided; a.Decision = choice; s.Revision++;
            return true;
        }

        internal static string Validate(GameState s)
        {
            var m = s.Mercy;
            if (m == null || m.Bag == null || m.Recent == null || m.Discounted < 0 || m.Free < 0) return "mercy";
            // Every free removal used up a customer number without adding a paid collection.
            if (m.Discounted > s.Paid - s.RepairsPaid - s.Rookie.PaidCollections || m.Free + s.Rookie.FreeRemovals > s.NextCustomer - 1 - s.Paid) return "mercy counters";
            if (m.Bag.Count > Stories.Length || m.Bag.Distinct().Count() != m.Bag.Count || m.Bag.Any(id => Get(id) == null)) return "mercy bag";
            if (m.Recent.Count > Memory || m.Recent.Distinct().Count() != m.Recent.Count || m.Recent.Any(id => Get(id) == null)) return "mercy recent";
            if (!string.IsNullOrEmpty(m.LastId) && (Get(m.LastId) == null || m.Bag.Contains(m.LastId))) return "mercy last";
            foreach (var j in s.Jobs)
            {
                var c = j.Customer; if (c == null || !c.Present) continue;
                var a = c.Appeal; if (a == null) return "appeal";
                if (!a.Present) continue;
                if (!c.AppealChecked || j.Worker == Alex.Id || c.CrashCase || Get(a.Id) == null || a.Serial != j.Vehicle.Serial || a.Stage == AppealStage.None) return "appeal";
                if (a.Stage == AppealStage.Decided ? a.Decision == Relief.None : a.Decision != Relief.None) return "appeal decision";
            }
            return null;
        }
    }
}
