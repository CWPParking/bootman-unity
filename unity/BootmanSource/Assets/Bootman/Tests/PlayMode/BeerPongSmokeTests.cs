using System.Collections;
using System.IO;
using Bootman.Contracts;
using Bootman.Domain;
using Bootman.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using V = Bootman.Game.RedDoorTavernView;

namespace Bootman.Tests
{
    /// <summary>
    /// Plays Red Door Beer Pong for real: ready card → start → curved estimator → cancelled drag → sink a cup → miss →
    /// clear the table → record once → replay → leave mid-flight (abandoned, nothing recorded, pause released).
    /// The tavern runs on unscaled time while the host holds the patrol paused (Time.timeScale = 0), so this test only
    /// waits in real time. Screenshots (3D view; landscape and portrait) go to TestResults/Screenshots/beerpong-*.png.
    /// </summary>
    public class BeerPongSmokeTests
    {
        static string ShotDir => Path.Combine(Directory.GetCurrentDirectory(), "TestResults", "Screenshots");

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for " + what);
        }

        /// <summary>Renders the tavern camera straight into a texture (works in batch mode, where end-of-frame never comes).</summary>
        /// <summary>In an interactive (windowed) editor run, capture the whole screen with the HUD, as FrontLotSmokeTests
        /// does. Batch mode never reaches end-of-frame, so Shot() renders the game's camera to a texture there instead.</summary>
        static bool Live => !Application.isBatchMode;
        static IEnumerator LiveShot(string name)
        {
            Directory.CreateDirectory(ShotDir);
            yield return new WaitForEndOfFrame();
            var full = ScreenCapture.CaptureScreenshotAsTexture();
            if (full != null) { File.WriteAllBytes(Path.Combine(ShotDir, "beerpong-" + name + ".png"), full.EncodeToPNG()); Object.Destroy(full); }
        }

        static void Shot(BeerPongDirector d, string name, int w = 1280, int h = 720)
        {
            if (Live) return;
            Directory.CreateDirectory(ShotDir);
            var cam = d.Camera; var rt = new RenderTexture(w, h, 24); var prevActive = RenderTexture.active;
            cam.targetTexture = rt; cam.ResetAspect(); d.Refit(); cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prevActive; cam.targetTexture = null; cam.ResetAspect(); d.Refit();
            File.WriteAllBytes(Path.Combine(ShotDir, "beerpong-" + name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
        }

        static string TempRecords(string name)
        {
            var tmp = Path.Combine(Application.temporaryCachePath, name);
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            return tmp;
        }

        [UnityTest]
        public IEnumerator FullRoundSinksCupsRecordsOnceReplaysAndAbandonsCleanly()
        {
            var tmp = TempRecords("pong-smoke-records");
            var host = new BeerPongLocalHost(null, false, tmp);
            TimeScalePauseService.Instance.ResetAll(); Time.timeScale = 1;
            var d = BeerPongDirector.Open(null, new Vector3(800, 0, 0), host);
            yield return Frames(3);
            try
            {
                Assert.AreEqual("pong", d.Id);
                Assert.AreEqual(0f, Time.timeScale, "the mini game holds the patrol paused through the host");
                Assert.AreEqual(PongPhase.Ready, d.Game.Phase);
                Assert.IsTrue(d.Hud.OverlayVisible, "ready card with the rules before play");
                Assert.IsTrue(d.Bootman.UsesRiggedModel, "the same rigged Bootman is used in the tavern");
                Assert.AreEqual(2, d.Bootman.Rig.CountHumanoidArms());
                Assert.IsNotNull(Resources.Load<Texture2D>(V.FeltLogoPath), "felt logo art is in Resources");
                for (int i = 0; i < 6; i++) Assert.IsTrue(d.CupVisible(i), "six cups racked");
                Shot(d, "01-ready"); if (Live) yield return LiveShot("01-ready");

                d.TestStart();
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Playing, d.Game.Phase);
                Assert.IsFalse(d.Hud.OverlayVisible);
                Assert.IsTrue(d.PreviewVisible, "dotted estimator is shown while aiming");
                var ui = d.GetComponentInChildren<UIDocument>().rootVisualElement;
                Assert.AreEqual("0/6", ui.Q<Label>("pong-cups").text);
                Assert.AreEqual("0/10", ui.Q<Label>("pong-shots").text);
                Assert.AreEqual("01:30", ui.Q<Label>("pong-time").text);

                // A dead-centre shot still shows a clearly curved arc, and the last dot is the domain's landing point.
                Assert.IsTrue(d.TestAim(0, .6));
                yield return Frames(2);
                var s = d.Game.Preview();
                Assert.Greater(d.DotLocal(13).y, V.RimY + .3f, "centre shot arc rises well above the cups");
                Assert.Less((d.DotLocal(25) - V.W(s.Landing)).magnitude, 1e-3f, "estimator ends on the landing point");
                Assert.AreEqual(PongGame.Feet(s.Range), ui.Q<Label>("pong-distance").text, "distance in feet");

                // A drag that is let go before a real pull is cancelled and never costs a shot.
                d.TestDrag(new Vector2(0, 5), true);
                yield return null;
                Assert.AreEqual(0, d.Game.Attempts);
                Assert.IsNull(d.Game.Flight);
                // Wind-up: while the player pulls, the ball (and his hand with it) draws back toward him.
                float restZ = d.BallLocal.z;
                d.TestHoldDrag(new Vector2(20, 70));
                yield return Frames(3);
                Assert.Less(d.BallLocal.z, restZ - .15f, "ball is drawn back during the pull");
                Assert.That(d.HandToBall, Is.InRange(0f, .16f), "hand stays on the ball through the wind-up");
                Shot(d, "02a-windup"); if (Live) yield return LiveShot("02a-windup");
                d.TestCancelDrag();
                yield return null;
                Assert.AreEqual(0, d.Game.Attempts, "cancelled wind-up costs no shot");

                // Front cup: the landing ring turns "on target", then the live ball follows the same curve.
                Assert.IsTrue(d.TestAimCup(5));
                yield return Frames(2);
                Assert.IsTrue(d.LandingRingOnTarget, "landing ring highlights the cup it will drop into");
                Assert.That(d.HandToBall, Is.InRange(0f, .16f), "Bootman holds the ball: the arc starts at his hand");
                Shot(d, "02-aim"); if (Live) yield return LiveShot("02-aim");
                Shot(d, "02-aim-portrait", 720, 1280);
                Assert.IsTrue(d.TestThrow());
                Assert.IsFalse(d.TestThrow(), "no second throw while the ball is in the air");
                var flight = d.Game.Flight;
                yield return WaitFor(() => flight.Elapsed > flight.Duration * .45, 3, "mid flight");
                var mid = V.W(PongGame.Position(flight, flight.Elapsed));
                Assert.Less((d.BallLocal - mid).magnitude, .05f, "the ball is on the previewed trajectory");
                Shot(d, "03-flight"); if (Live) yield return LiveShot("03-flight");
                yield return WaitFor(() => flight.Resolved, 3, "landing");
                yield return null;
                Assert.AreEqual(100, d.Game.Score);
                Assert.IsFalse(d.Game.CupsUp[5]);
                Assert.That(d.Hud.BannerText, Is.EqualTo("PERFECT ARC!").Or.EqualTo("GREAT SHOT!"));
                Shot(d, "04-cup-down"); if (Live) yield return LiveShot("04-cup-down");
                yield return WaitFor(() => d.Game.Flight == null, 3, "shot settled");
                yield return WaitFor(() => !d.CupVisible(5), 3, "sunk cup removed from the table");
                Assert.AreEqual("1/6", ui.Q<Label>("pong-cups").text);
                Assert.AreEqual("1/10", ui.Q<Label>("pong-shots").text);

                // A short, wide miss: counted as a shot, no score, readable feedback.
                Assert.IsTrue(d.TestAim(15, .2)); Assert.IsTrue(d.TestThrow());
                flight = d.Game.Flight;
                yield return WaitFor(() => flight.Resolved, 3, "miss landing");
                yield return Frames(8);
                Assert.AreEqual(100, d.Game.Score); Assert.AreEqual(2, d.Game.Attempts);
                Assert.AreNotEqual(PongMiss.None, d.Game.LastMiss);
                Shot(d, "05-miss"); if (Live) yield return LiveShot("05-miss");
                yield return WaitFor(() => d.Game.Flight == null, 3, "miss settled");

                // Clear the rest of the rack: the round ends early and is recorded exactly once.
                for (int i = 0; i < 5; i++)
                {
                    Assert.IsTrue(d.TestAimCup(i)); Assert.IsTrue(d.TestThrow());
                    yield return WaitFor(() => d.Game.Flight == null, 4, "cup " + i);
                }
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Done, d.Game.Phase);
                Assert.AreEqual(600, d.Game.Score); Assert.AreEqual(7, d.Game.Attempts);
                Assert.IsTrue(d.Hud.OverlayVisible, "results card");
                Assert.AreEqual(MiniGameOutcome.Finished, d.LastResult.Outcome);
                Assert.AreEqual(600, d.LastResult.Score); Assert.IsTrue(d.LastResult.NewBest);
                Assert.AreEqual(PongGame.RulesId, d.LastResult.RulesId);
                yield return Frames(5);
                Assert.AreEqual(1, host.TimesPlayed("pong"), "recorded once, not every frame");
                Assert.AreEqual(600, host.BestScore("pong"));
                yield return WaitFor(() => !d.CupVisible(4), 3, "last cup cleared away");
                yield return Frames(5);
                Shot(d, "06-table-cleared"); if (Live) yield return LiveShot("06-table-cleared");

                // Replay: clean round state, personal best kept.
                d.TestReplay();
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Playing, d.Game.Phase);
                Assert.AreEqual(0, d.Game.Attempts); Assert.AreEqual(0, d.Game.Score);
                for (int i = 0; i < 6; i++) Assert.IsTrue(d.CupVisible(i), "rack reset on replay");
                Assert.AreEqual(600, host.BestScore("pong"));

                // Leave with the ball in the air: abandoned, nothing recorded, host told once, pause released.
                Assert.IsTrue(d.TestAimCup(1)); Assert.IsTrue(d.TestThrow());
                yield return Frames(4);
                d.TestExit(); d.TestExit();
                Assert.AreEqual(1, host.Exits, "host.Exit is called exactly once");
                Assert.AreEqual(MiniGameOutcome.Abandoned, host.LastExit.Outcome);
                Assert.AreEqual(0, host.LastExit.Score);
                Assert.AreEqual(1, host.TimesPlayed("pong"), "abandoned round is not recorded");
                Assert.AreEqual(1f, Time.timeScale, "pause token released on exit");
            }
            finally
            {
                if (d != null) Object.Destroy(d.gameObject);
                TimeScalePauseService.Instance.ResetAll();
            }
            yield return null;
            var reloaded = new QuestRecordStore(tmp).Load().Get("pong");
            Assert.AreEqual(600, reloaded.Best); Assert.AreEqual(1, reloaded.Played); Assert.AreEqual(PongGame.RulesId, reloaded.Rules);
        }

        [UnityTest]
        public IEnumerator TenShotsEndTheRoundAndTheBuzzerShotStillCounts()
        {
            var host = new BeerPongLocalHost(null, false, TempRecords("pong-smoke-records-2"));
            var d = BeerPongDirector.Open(null, new Vector3(800, 0, 0), host);
            yield return Frames(2);
            try
            {
                d.TestStart();
                // Nine deliberate misses, stepped through the domain clock so the test does not take 90 real seconds.
                for (int i = 0; i < 9; i++)
                {
                    Assert.IsTrue(d.TestAim(-20, 0)); Assert.IsTrue(d.TestThrow());
                    for (int n = 0; n < 60 && d.Game.Flight != null; n++) d.Game.Step(.05);
                    yield return null;
                }
                Assert.AreEqual(9, d.Game.Attempts); Assert.AreEqual(PongPhase.Playing, d.Game.Phase);
                // Run the clock down to the last instant, release, and let the buzzer go while the ball is in the air.
                while (d.Game.Remaining > .2) d.Game.Step(.1);
                Assert.IsTrue(d.TestAimCup(0)); Assert.IsTrue(d.TestThrow());
                yield return WaitFor(() => d.Game.Phase == PongPhase.Done, 5, "final shot to resolve after the buzzer");
                Assert.AreEqual(0, d.Game.Remaining, 1e-6);
                Assert.AreEqual(100, d.Game.Score, "the shot released before the buzzer still scores");
                Assert.AreEqual(10, d.Game.Attempts);
                yield return Frames(3);
                Assert.AreEqual(1, host.TimesPlayed("pong")); Assert.AreEqual(100, host.BestScore("pong"));
                Assert.IsFalse(d.TestThrow(), "no eleventh shot");
                d.TestExit();
                Assert.AreEqual(MiniGameOutcome.Finished, host.LastExit.Outcome, "leaving from the results card returns the finished round");
                Assert.AreEqual(100, host.LastExit.Score);
            }
            finally
            {
                if (d != null) Object.Destroy(d.gameObject);
                TimeScalePauseService.Instance.ResetAll();
            }
        }
    }
}
