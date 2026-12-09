using System.Linq;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.QaTests
{
    /// <summary>QA attacks on community donation requests.</summary>
    public class QaCommunityTests
    {
        sealed class Fixed : IRandom { public double V; public Fixed(double v) { V = v; } public double Next01() => V; }

        /// <summary>Schedules the request for the very next boot (roll 0), boots a car, and opens the asking stage.</summary>
        static GameState Asking()
        {
            var s = PatrolEngine.Fresh(); PatrolEngine.StartShift(s);
            PatrolEngine.Tick(s, .1f, new Fixed(0));
            Assert.AreEqual(1, s.Community.NextAt, "first request scheduled for the next boot");
            var id = s.Jobs.First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
            PatrolEngine.Inspect(s, id); Assert.IsTrue(PatrolEngine.Install(s, id));
            Assert.IsNotNull(Community.Current(s), "request queued");
            Assert.IsFalse(Community.ChooseDonation(s, true), "can't answer before the neighbour asks");
            Assert.IsFalse(Community.Update(s, "asking", 0), "pending must Begin first");
            Assert.IsNotNull(Community.Begin(s));
            Assert.IsFalse(Community.Update(s, "blessing", 0), "no blessing before an answer");
            Assert.IsFalse(Community.Update(s, "leave", 0), "nobody leaves before an answer");
            Assert.IsTrue(Community.Update(s, "asking", 1));
            Assert.IsFalse(Community.Update(s, "approach", 0), "backwards");
            Assert.IsNull(PatrolEngine.Validate(s));
            return s;
        }

        [Test]
        public void DonationCostsFourCreditsOnceAndAnswerIsFinal()
        {
            var s = Asking(); int c = s.Credits;
            Assert.IsTrue(Community.ChooseDonation(s, true, "donate-1"));
            Assert.IsFalse(Community.ChooseDonation(s, true, "donate-1"), "replayed id");
            Assert.IsFalse(Community.ChooseDonation(s, true, "donate-2"), "answering twice");
            Assert.IsFalse(Community.ChooseDonation(s, false), "changing the answer");
            Assert.AreEqual(c - 40, s.Credits); Assert.AreEqual(40, s.Community.Donated); Assert.AreEqual(1, s.Community.Helpers.Count);
            Assert.IsNull(PatrolEngine.Validate(s));
            Assert.IsFalse(Community.Finish(s), "still blessing");
            Assert.IsTrue(Community.Update(s, "leave", 0)); Assert.IsTrue(Community.Finish(s)); Assert.IsFalse(Community.Finish(s));
            Assert.IsNull(Community.Current(s));
            Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void SayingNoCostsNothing()
        {
            var s = Asking(); int c = s.Credits;
            Assert.IsTrue(Community.ChooseDonation(s, false));
            Assert.AreEqual(c, s.Credits); Assert.AreEqual(0, s.Community.Helpers.Count);
            Assert.IsTrue(Community.Finish(s)); Assert.IsNull(PatrolEngine.Validate(s));
        }

        [Test]
        public void CannotDonateWithTooFewCredits()
        {
            var s = Asking();
            // spend down legitimately: energy drinks are 15 each, two per day
            long t = 1_800_000_000_000;
            while (s.Credits >= 40) { var r = ShopRules.Purchase(s, "xs", t); if (!r.Ok) t += 24L * 3600 * 1000 + 1; }
            Assert.IsNull(PatrolEngine.Validate(s));
            int c = s.Credits;
            Assert.IsFalse(Community.ChooseDonation(s, true));
            Assert.AreEqual(c, s.Credits);
            Assert.IsTrue(Community.ChooseDonation(s, false), "saying no is always possible");
        }

        [Test]
        public void HandEditedCommunityCountsAreRejected()
        {
            var s = Asking(); Community.ChooseDonation(s, true);
            s.Community.Donated = 0; s.Credits += 40; Assert.IsNotNull(PatrolEngine.Validate(s), "refund by zeroing Donated");
            s.Community.Donated = 40; s.Credits -= 40;
            s.Community.Helpers.Clear(); Assert.IsNotNull(PatrolEngine.Validate(s), "helper removed");
            s.Community.Helpers.Add(new CommunityHelper { Id = 1 }); Assert.IsNull(PatrolEngine.Validate(s));
            s.Community.Helpers.Add(new CommunityHelper { Id = 1 }); s.Community.Donated += 40; s.Credits -= 40;
            Assert.IsNotNull(PatrolEngine.Validate(s), "duplicate helper");
            s.Community.Helpers.RemoveAt(1); s.Community.Donated -= 40; s.Credits += 40;
            s.Community.TotalBooted += 5; Assert.IsNotNull(PatrolEngine.Validate(s), "inflated boot tally");
            s.Community.TotalBooted -= 5;
            Community.Current(s).Choice = ""; Assert.IsNotNull(PatrolEngine.Validate(s), "blessing without an answer");
        }
    }
}
