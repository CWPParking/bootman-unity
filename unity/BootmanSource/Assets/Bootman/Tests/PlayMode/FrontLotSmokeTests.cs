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
    /// Plays one complete front-lot job in the real scene: landing → inspect → install two driver-side boots →
    /// removal call → collect 7.5 → both boots back in the trunk. Saves screenshots to TestResults/Screenshots.
    /// Uses a temporary save folder so the player's own save is untouched.
    /// </summary>
    public class FrontLotSmokeTests
    {
        static string ShotDir => Path.Combine(Directory.GetCurrentDirectory(), "TestResults", "Screenshots");

        // Batch mode never reaches end-of-frame, so render the camera into a texture instead (3D view only; the
        // UI Toolkit overlay is not in this capture). In an interactive editor run, capture the full screen with UI.
        internal static IEnumerator Shot(string name, Camera camera = null)
        {
            Directory.CreateDirectory(ShotDir);
            var path = Path.Combine(ShotDir, name + ".png");
            if (!Application.isBatchMode)
            {
                yield return new WaitForEndOfFrame();
                var full = ScreenCapture.CaptureScreenshotAsTexture();
                if (full != null) { File.WriteAllBytes(path, full.EncodeToPNG()); Object.Destroy(full); }
                yield break;
            }
            yield return null;
            var cam = camera != null ? camera : Camera.main; if (cam == null) yield break;
            const int w = 720, h = 1280;
            var rt = new RenderTexture(w, h, 24); var prevTarget = cam.targetTexture; var prevActive = RenderTexture.active;
            cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            cam.targetTexture = prevTarget; RenderTexture.active = prevActive;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
        }

        static IEnumerator WaitFor(System.Func<bool> cond, float timeout)
        {
            for (float t = 0; t < timeout && !cond(); t += Time.deltaTime) yield return null;
            Assert.IsTrue(cond(), "timed out");
        }

        [UnityTest]
        public IEnumerator FullJobPlaysThroughWithTwoDriverSideBootsAndOnePayment()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "smoke-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            var store = new LocalSaveStore(tmp);

            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            Assert.IsNotNull(d, "FrontLot scene contains the PatrolDirector");
            d.TestUseStore(store);
            yield return new WaitForSeconds(1f);
            Assert.IsTrue(d.OnLanding, "landing screen appears before gameplay");
            var bootman = d.GetComponentsInChildren<PersonView>().First(p => p.name == "Bootman");
            Assert.IsTrue(bootman.UsesRiggedModel, "Chris's rigged Bootman model is used (not the placeholder)");
            Assert.IsTrue(bootman.Rig.Animator.isHuman, "imported as a Humanoid avatar");
            Assert.AreEqual(2, bootman.Rig.CountHumanoidArms());
            Assert.AreEqual(1.85f, bootman.Rig.Height, .12f, "model height about 1.85 m");
            Debug.Log($"[Bootman] Rigged model height {bootman.Rig.Height:0.000} m");
            var ui = d.GetComponentInChildren<UIDocument>().rootVisualElement;
            Assert.IsNotNull(ui.Q<Image>("landing-bootman"), "landing shows the Bootman cutout art");
            foreach (var art in new[] { "Art/bootman-cutout", "Art/clamp-closeup", "Art/sedan-two-clamps" })
                Assert.IsNotNull(Resources.Load<Texture2D>(art), art + " is in Resources");
            yield return Shot("01-landing");

            d.TestBegin(true);
            yield return new WaitForSeconds(1f);
            yield return Shot("02-front-lot");
            var s = d.State;
            Assert.AreEqual(300, s.Credits);

            var legal = s.JobsIn(FrontLot.AreaId).First(j => j.Status == JobStatus.Parked && !PatrolEngine.Profile(j).Eligible).SlotId;
            d.TestInspect(legal);
            yield return null;
            d.TestInstall(legal);
            Assert.AreEqual(JobStatus.Parked, s.Job(legal).Status, "legal car cannot be booted");

            var id = s.JobsIn(FrontLot.AreaId).First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible && !FrontLot.Get(j.SlotId).InFireLane).SlotId;
            Assert.IsTrue(d.TestPaint(id, VehicleLooks.Black), "booted car is painted clean black (Chris's black-car reference)");
            yield return null;
            d.TestInspect(id);
            yield return new WaitForSeconds(.5f);
            yield return Shot("03-inspection");
            d.TestInstall(id);
            Assert.AreEqual(JobStatus.Booted, s.Job(id).Status);
            Assert.AreEqual(6, PatrolEngine.Stats(s).Ready);
            yield return new WaitForSeconds(5f);
            yield return Shot("04-installing");
            yield return WaitFor(() => !d.Busy, 40f);
            Assert.AreEqual(2, d.VisibleClampsOn(id), "exactly two clamps on the car");
            yield return Shot("05-booted");

            yield return WaitFor(() => s.Job(id).Wait <= 0 && s.Job(id).Customer.Present, 20f);
            if (s.Job(id).Customer.NeedsGreeting) d.TestGreet(id);
            yield return new WaitForSeconds(4f);
            yield return Shot("06-driver-ready");
            d.TestCollect(id);
            Assert.AreEqual(375, s.Credits, "one 7.5 payment");
            d.TestCollect(id);
            Assert.AreEqual(375, s.Credits, "no second payment");
            yield return new WaitForSeconds(3f);
            yield return Shot("07-removing");
            yield return WaitFor(() => !d.Busy, 40f);
            Assert.AreEqual(8, PatrolEngine.Stats(s).Ready);
            yield return Shot("08-done");

            Assert.IsTrue(store.TryLoad(out var reloaded, out _), "save reloads");
            Assert.AreEqual(375, reloaded.Credits);
            Assert.AreEqual(1, reloaded.Paid);
            Assert.AreEqual(1, d.GetComponentsInChildren<PersonView>().Count(p => p.name == "Bootman"), "one Bootman");

            // Menu screens (shop, gear, Alex, phone, today, settings): each opens over the patrol, blocks it, and closes.
            var menus = d.Menus;
            Assert.IsNotNull(menus, "menus wired into the patrol HUD");
            Assert.IsNotNull(menus.Toolbar.Q("menu-shop"), "toolbar has a SHOP button");
            foreach (Bootman.Game.Ui.MenuScreen screen in System.Enum.GetValues(typeof(Bootman.Game.Ui.MenuScreen)))
            {
                menus.Open(screen);
                Assert.IsTrue(menus.IsOpen, screen + " opens");
                yield return new WaitForSecondsRealtime(.35f); // the "scroll for more" chip updates in Tick at 4 Hz
                yield return Shot("09-menu-" + screen.ToString().ToLowerInvariant());
                menus.Close();
                Assert.IsFalse(menus.IsOpen, screen + " closes");
            }
            foreach (var colour in new[] { "forest", "burgundy", "navy" })
            {
                d.TestUniform(colour);
                yield return null;
                yield return Shot("10-uniform-" + colour);
            }
            // Santa Patrol costume worn on the lot (Chris, 2026-12-09); "none" puts the navy uniform back
            Holiday.Award(s, Holiday.Full);
            Assert.IsTrue(d.Commands.HolidayWear(Holiday.Full), "wear the complete costume");
            yield return null; yield return null;
            yield return Shot("10-uniform-santa");
            Assert.IsTrue(d.Commands.HolidayWear(Holiday.None), "back to the work uniform");
            yield return null; yield return null;
            yield return Shot("10-uniform-navy-after-santa");
            Assert.IsNull(PatrolEngine.Validate(s), "costume keeps the save valid");
            var before = s.Credits;
            yield return null;
            Assert.AreEqual(before, s.Credits, "opening menus changes nothing by itself");
        }
    }
}
