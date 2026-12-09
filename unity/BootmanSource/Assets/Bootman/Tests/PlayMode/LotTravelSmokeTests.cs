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

        static void SendPointer<T>(VisualElement target, EventType type, Vector2 panelPos) where T : PointerEventBase<T>, new()
        {
            var ev = new Event { type = type, mousePosition = panelPos, button = 0, clickCount = 1 };
            using (var e = PointerEventBase<T>.GetPooled(ev)) target.SendEvent(e);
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
            Assert.Greater(ShopRules.ApplyFastPass(s, "travel-test"), 0, "fast-pass grant unlocks every lot");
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

        [UnityTest]
        public IEnumerator AlexPatrolsTheCourtyardOnHisOwnWhileBootmanWorksTheFrontLot()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "alex-solo-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            d.TestUseStore(new LocalSaveStore(tmp));
            yield return new WaitForSeconds(1f);
            d.TestBegin(true);
            yield return null;
            var s = d.State;
            Assert.Greater(ShopRules.ApplyFastPass(s, "alex-test"), 0, "fast pass: every lot open and Alex free to hire");
            Assert.IsTrue(d.State.Rookie.Hired, "the fast pass hires Alex");
            Assert.IsTrue(d.Commands.AlexAssign("courtyard").Ok, "send Alex to the courtyard");
            Assert.AreEqual(FrontLot.AreaId, s.Area, "Bootman stays on the front lot");

            Time.timeScale = 10f; // Alex runs on scaled patrol time
            try
            {
                float end = Time.realtimeSinceStartup + 60f;
                while (Time.realtimeSinceStartup < end && !s.JobsIn("courtyard").Any(j => j.Status == JobStatus.Booted && j.AlexBoots))
                {
                    if (s.Rookie.ExplanationPending) d.Commands.AlexHearExplanation();
                    yield return null;
                }
            }
            finally { Time.timeScale = 1f; }
            Assert.IsTrue(s.JobsIn("courtyard").Any(j => j.Status == JobStatus.Booted && j.AlexBoots), "Alex booted a courtyard car on his own");
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready, "Bootman's own boots stay in his trunk");
            Assert.IsNull(PatrolEngine.Validate(s));

            d.Menus.Open(Bootman.Game.Ui.MenuScreen.Alex);
            yield return new WaitForSecondsRealtime(.35f);
            yield return FrontLotSmokeTests.Shot("15-alex-solo-menu");
            d.Menus.Close();
            Assert.IsTrue(d.TestTravel("courtyard"), "Bootman can drive over to see");
            yield return WaitFor(() => !d.Animating, 20f);
            var alexCar = s.JobsIn("courtyard").First(j => j.Status == JobStatus.Booted && j.AlexBoots).SlotId;
            d.TestFrameCar(alexCar);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return FrontLotSmokeTests.Shot("16-alex-booted-courtyard");
            d.TestFrameCar(null);
            LogAssert.NoUnexpectedReceived();
        }

        /// <summary>Boots five front-lot cars in the rules (driver flow settled at once), then checks the found ticket in
        /// the scene: shown only on its own lot, picked up by a tap, and the wallet stays on the ledger.</summary>
        [UnityTest]
        public IEnumerator FoundTicketLiesOnItsLotAndPicksUp()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "ticket-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            d.TestUseStore(new LocalSaveStore(tmp));
            yield return new WaitForSeconds(1f);
            d.TestBegin(true);
            yield return null;
            var s = d.State;
            Assert.Greater(ShopRules.ApplyFastPass(s, "ticket-test"), 0);
            Assert.IsTrue(d.TestTravel("courtyard"));
            yield return WaitFor(() => !d.Animating, 20f);

            d.enabled = false; // settle five front-lot boots in the rules while the scene shows the courtyard
            var r = new SystemRandom(7);
            s.Area = FrontLot.AreaId;
            for (int n = 1; n <= 5; n++)
            {
                var j = s.JobsIn().FirstOrDefault(x => x.Status == JobStatus.Parked && PatrolEngine.Profile(x).Eligible);
                if (j == null) { j = s.JobsIn().First(x => x.Status == JobStatus.Vacant && !(s.Arrival.Active && s.Arrival.SlotId == x.SlotId)); j.Status = JobStatus.Parked; j.Vehicle.CaseId = "unpaid"; j.Inspected = false; }
                PatrolEngine.Inspect(s, j.SlotId); Assert.IsTrue(PatrolEngine.Install(s, j.SlotId), "boot " + n);
                foreach (var b in s.JobsIn().Where(x => x.Status == JobStatus.Booted && !x.AlexBoots).ToList())
                {
                    for (int k = 0; k < 40 && b.Wait > 0; k++) { if (s.Remaining <= 30) s.Remaining = Rules.ShiftSeconds; PatrolEngine.Tick(s, 1, r); }
                    var c = b.Customer; if (c.NeedsGreeting) PatrolEngine.Greet(s, b.SlotId);
                    if (c.CrashCase) { PatrolEngine.RecordCrash(s, b.SlotId); PatrolEngine.AcknowledgeCrash(s, b.SlotId); }
                    Appeals.Prepare(s, b.SlotId, r); if (Appeals.Pending(b.Customer)) Appeals.Answer(s, b.SlotId, false);
                    PatrolEngine.Collect(s, b.SlotId, r);
                }
            }
            s.Area = "courtyard";
            Assert.IsNull(PatrolEngine.Validate(s), "five boots keep the save valid");
            Assert.AreEqual(1, s.TicketDrops.Ground.Count, "a ticket fell at the 5th booted car");
            d.enabled = true;
            yield return null; yield return null;
            Assert.AreEqual(0, d.TestTicketMarkers, "the front-lot ticket isn't drawn in the courtyard");

            Assert.IsTrue(d.TestTravel(FrontLot.AreaId), "back to the front lot");
            yield return WaitFor(() => !d.Animating, 20f);
            yield return null;
            Assert.AreEqual(1, d.TestTicketMarkers, "the ticket lies on the front lot");
            yield return FrontLotSmokeTests.Shot("17-ticket-overview");
            d.TestFrameCar(s.TicketDrops.Ground[0].SlotId);
            yield return new WaitForSecondsRealtime(1.2f);
            yield return FrontLotSmokeTests.Shot("18-ticket-close");
            d.TestFrameCar(null);

            Assert.IsTrue(d.TestPickUpTicket(), "pick it up");
            yield return null;
            Assert.AreEqual(0, d.TestTicketMarkers, "marker gone once picked up");
            Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits, "wallet on the ledger after the prize");
            Assert.IsNull(PatrolEngine.Validate(s));
            yield return new WaitForSecondsRealtime(1.5f); // let the camera settle back from the close-up
            yield return FrontLotSmokeTests.Shot("19-ticket-picked");

            // The pickup opens the scratch card; drag across the foil in zigzag rows until the rules reveal it.
            Assert.IsTrue(d.Menus.IsOpen, "picking up opens the scratch card");
            var foil = d.Hud.Root.Q("scratch-foil");
            Assert.IsNotNull(foil, "scratch foil on screen");
            Assert.IsTrue(s.Scratch.Active.Present && !s.Scratch.Active.Revealed, "an unrevealed ticket waits");
            var box = foil.worldBound;
            Assert.Greater(box.width, 50f, "foil laid out");
            Assert.Greater(box.height, 60f, "foil has real height (landscape layout must not squash it)");
            SendPointer<PointerDownEvent>(foil, EventType.MouseDown, new Vector2(box.xMin + 2, box.yMin + 2));
            for (int row = 0; row < 8 && !s.Scratch.Active.Revealed; row++)
            {
                float y = box.yMin + box.height * (row + .5f) / 8f;
                for (int k = 0; k <= 10; k++)
                {
                    float x = (row % 2 == 0) ? Mathf.Lerp(box.xMin, box.xMax, k / 10f) : Mathf.Lerp(box.xMax, box.xMin, k / 10f);
                    SendPointer<PointerMoveEvent>(foil, EventType.MouseDrag, new Vector2(x, y));
                    if (row == 0 && k == 4) { yield return null; yield return FrontLotSmokeTests.Shot("20-scratch-half"); }
                }
            }
            SendPointer<PointerUpEvent>(foil, EventType.MouseUp, new Vector2(box.xMax - 2, box.yMax - 2));
            yield return null;
            Assert.IsTrue(s.Scratch.Active.Revealed, "dragging over the foil reveals the ticket");
            Assert.AreEqual(PatrolEngine.ExpectedCredits(s), s.Credits, "wallet on the ledger after the reveal");
            Assert.IsNull(PatrolEngine.Validate(s));
            yield return new WaitForSecondsRealtime(.5f);
            yield return FrontLotSmokeTests.Shot("21-scratch-revealed");
            d.Menus.Close();

            // Wardrobe: a Santa hat shows on the Shop's Uniform section (screenshot only; Bootman keeps his navy uniform on the lot).
            Holiday.Award(s, "hat");
            d.Menus.Open(Bootman.Game.Ui.MenuScreen.Shop);
            yield return new WaitForSecondsRealtime(.35f);
            var santa = d.Hud.Root.Query<Label>().Where(l => l.text == "Santa Patrol costume").First();
            Assert.IsNotNull(santa, "Santa Patrol costume card in the shop");
            var scroll = d.Hud.Root.Q<ScrollView>("menu-scroll");
            Assert.IsNotNull(scroll, "shop scrolls");
            VisualElement card = santa; while (card.parent != null && card.parent != scroll.contentContainer) card = card.parent;
            yield return null; // let the scroll content lay out
            // The card is taller than a landscape viewport: one shot with its top at the top, one with its bottom in view
            scroll.scrollOffset = new Vector2(0, Mathf.Max(0, card.layout.y - 24f));
            yield return new WaitForSecondsRealtime(.35f);
            yield return FrontLotSmokeTests.Shot("22-wardrobe-santa");
            scroll.scrollOffset = new Vector2(0, Mathf.Max(0, card.layout.yMax - scroll.contentViewport.layout.height + 40f));
            yield return new WaitForSecondsRealtime(.35f);
            yield return FrontLotSmokeTests.Shot("22b-wardrobe-santa-bottom");
            d.Menus.Close();
            LogAssert.NoUnexpectedReceived();
        }
    }
}
