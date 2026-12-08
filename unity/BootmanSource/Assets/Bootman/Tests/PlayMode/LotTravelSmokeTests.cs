using System.Collections;
using System.IO;
using System.Linq;
using Bootman.Domain;
using Bootman.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Bootman.Tests
{
    /// <summary>
    /// Travel between lots in the real scene: unlock the Courtyard and Rear lots, drive there, boot a car in the Courtyard,
    /// visit the Rear lot and come back. Each lot's cars are drawn only while Bootman is there, and a booted car waits.
    /// The Courtyard, Rear and Market views are PLACEHOLDERS until the art thread registers approved layouts.
    /// </summary>
    public class LotTravelSmokeTests
    {
        static IEnumerator WaitFor(System.Func<bool> cond, float timeout)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (Time.realtimeSinceStartup < end && !cond()) yield return null;
            Assert.IsTrue(cond(), "timed out");
        }

        static int CarViews(PatrolDirector d) => d.GetComponentsInChildren<VehicleView>().Count(v => v.SlotId != "van");
        static int ParkedIn(GameState s, string area) => s.JobsIn(area).Count(j => j.Status != JobStatus.Vacant);

        [UnityTest]
        public IEnumerator TravelsToOtherLotsBootsACarThereAndComesBack()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "travel-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            d.TestUseStore(new LocalSaveStore(tmp));
            yield return new WaitForSeconds(1f);
            d.TestBegin(true);
            yield return null;
            var s = d.State;

            Assert.IsFalse(d.TestTravel("courtyard"), "courtyard is locked at the start");
            Assert.AreEqual(FrontLot.AreaId, s.Area);
            // Unlock courtyard and rear as if ten customers had paid (NextCustomer moves with Paid so the save stays valid).
            int add = Rules.CourtyardCollections - s.Paid; s.Paid += add; s.NextCustomer += add;
            s.Shop.Owned.Add("service"); s.Revision++;
            Assert.IsNull(PatrolEngine.Validate(s), "unlock shortcut keeps the save valid");
            yield return null;
            Assert.IsNotNull(d.Hud.Root.Q("open-travel"), "TRAVEL button exists");

            Assert.IsTrue(d.TestTravel("courtyard"), "drives to the courtyard");
            Assert.AreEqual("courtyard", s.Area); Assert.AreEqual("courtyard", d.ShownArea);
            yield return WaitFor(() => CarViews(d) == ParkedIn(s, "courtyard") && !d.Animating, 20f);
            yield return FrontLotSmokeTests.Shot("11-lot-courtyard");

            var job = s.JobsIn("courtyard").First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible);
            var id = job.SlotId;
            d.TestInspect(id); d.TestInstall(id);
            Assert.IsFalse(d.TestTravel("front"), "can't drive off mid-install");
            yield return WaitFor(() => s.Job(id).Status == JobStatus.Booted && !d.Busy, 60f);
            yield return FrontLotSmokeTests.Shot("12-courtyard-booted");

            Assert.IsTrue(d.TestTravel("service"), "drives to the rear lot");
            yield return WaitFor(() => CarViews(d) == ParkedIn(s, "service") && !d.Animating, 20f);
            Assert.AreEqual(LotGeometry.For("service").VanX, d.Van.transform.localPosition.x, .01f, "hatchback parked at the rear lot");
            yield return FrontLotSmokeTests.Shot("13-lot-rear");

            Assert.IsTrue(d.TestTravel("front"), "back to the front lot");
            yield return WaitFor(() => CarViews(d) == ParkedIn(s, FrontLot.AreaId) && !d.Animating, 20f);
            Assert.AreEqual(JobStatus.Booted, s.Job(id).Status, "the courtyard car stays booted while Bootman is away");
            Assert.IsNull(PatrolEngine.Validate(s), "state still valid after travelling");
            yield return FrontLotSmokeTests.Shot("14-back-front");
            LogAssert.NoUnexpectedReceived();
        }
    }
}
