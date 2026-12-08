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
    /// Plays Red Door Beer Pong for real: ready card → start → physics preview → pointer pull (aim pad, second finger,
    /// cancel chip, dead zone) → throw with the hand/ball release check → sink a cup → miss → clear the table →
    /// record once (cups, shots, time) → replay → leave mid-flight (abandoned, nothing recorded, pause released).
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
            BeerPongDirector.TuningOverride = PongTuning.Standard();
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
                Assert.GreaterOrEqual(d.PatronCount, 5, "background patrons");
                Assert.IsTrue(d.HandBallVisible, "idle with the ball in his hand");
                Shot(d, "01-ready"); if (Live) yield return LiveShot("01-ready");

                d.TestStart();
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Playing, d.Game.Phase); Assert.AreEqual(PongState.Ready, d.Game.State);
                Assert.IsFalse(d.Hud.OverlayVisible);
                Assert.IsTrue(d.PreviewVisible, "golden dotted arc is shown while aiming");
                Assert.IsTrue(d.Hud.HintVisible, "PULL BACK • AIM • RELEASE before the first throw"); StringAssert.Contains("PULL BACK", d.Hud.HintText);
                var ui = d.GetComponentInChildren<UIDocument>().rootVisualElement;
                Assert.AreEqual("0/6", ui.Q<Label>("pong-cups").text);
                Assert.AreEqual("0/10", ui.Q<Label>("pong-shots").text);
                Assert.AreEqual("01:30", ui.Q<Label>("pong-time").text);

                // The arc is the physics prediction: it starts at the release point, ends on the first predicted
                // contact, rises well above the cups, and the distance labels read that contact in feet.
                Assert.IsTrue(d.TestAim(0, .6));
                yield return Frames(2);
                var pv = d.Preview; int last = d.PreviewDotCount - 1;
                Assert.Less((d.DotLocal(0) - d.ReleasePointLocal).magnitude, 1e-3f, "preview starts at the release point");
                Assert.Less((d.DotLocal(last) - V.W(pv.Contact)).magnitude, 1e-3f, "preview ends on the first predicted contact");
                float top = 0; for (int i = 0; i <= last; i++) top = Mathf.Max(top, d.DotLocal(i).y);
                Assert.Greater(top, V.RimY + .3f, "centre shot arc rises well above the cups");
                Assert.AreEqual(PongGame.Feet(pv.Distance), ui.Q<Label>("pong-distance").text, "distance in feet from the scene geometry");
                Assert.AreEqual("60%", ui.Q<Label>("pong-power-value").text);
                if (Live) Assert.AreEqual(PongGame.Feet(pv.Distance), d.Hud.DistanceChipText, "distance tag at the contact marker");

                // A pull let go inside the dead zone is cancelled and never costs a shot.
                d.TestDrag(new Vector2(0, 5), true);
                yield return null;
                Assert.AreEqual(0, d.Game.Attempts); Assert.IsNull(d.Game.Flight); Assert.AreEqual(PongState.Ready, d.Game.State);

                // Real pointer path (windowed runs have a laid-out panel): only the aim pad starts a pull, a second
                // finger is ignored, the cancel chip cancels.
                if (Live)
                {
                    yield return WaitFor(() => d.Hud.AimPadVisible, 2, "aim pad on the ball");
                    var pad = d.Hud.AimPadCentre;
                    Assert.IsFalse(d.Hud.TestPointerDown(1, pad + new Vector2(BeerPongHud.AimPadRadius + 40, 0)), "pressing away from the ball does not start a pull");
                    Assert.IsTrue(d.Hud.TestPointerDown(1, pad), "pressing the ball starts the pull");
                    Assert.IsFalse(d.Hud.TestPointerDown(2, pad), "a second finger is ignored");
                    d.Hud.TestPointerMove(1, pad + new Vector2(0, 120));
                    double power = d.Game.Power;
                    Assert.AreEqual((120 * BeerPongDirector.PullScale - PongGame.PullZero) / (PongGame.PullBack - PongGame.PullZero), power, 1e-6, "pull distance sets power");
                    d.Hud.TestPointerMove(2, pad + new Vector2(90, 10)); d.Hud.TestPointerUp(2);
                    Assert.AreEqual(power, d.Game.Power, 1e-9, "the other finger changes nothing"); Assert.IsTrue(d.Game.Dragging);
                    d.Hud.TestPointerMove(1, pad + new Vector2(40, 120));
                    Assert.Less(d.Game.Angle, 0, "pulling right swings the aim left");
                    yield return Frames(2);
                    Assert.IsTrue(d.Hud.CancelVisible, "cancel area is shown while pulling"); Assert.IsTrue(d.GuideVisible, "pull-back guide with power ticks");
                    yield return new WaitForSecondsRealtime(.5f);
                    Shot(d, "02b-pull"); yield return LiveShot("02b-pull");
                    d.Hud.TestPointerUp(1, onCancel: true);
                    Assert.AreEqual(0, d.Game.Attempts, "released on CANCEL: no shot"); Assert.AreEqual(.6, d.Game.Power, 1e-9, "aim restored");
                }

                // Wind-up: while the player pulls, the ball (and his hand with it) draws back toward him.
                yield return new WaitForSecondsRealtime(.6f);
                float restZ = d.HandBallLocal.z, restY = d.HandBallLocal.y;
                d.TestHoldDrag(new Vector2(20, 70));
                yield return WaitFor(() => d.HandBallLocal.z < restZ - .08f, 2, "ball drawn back during the pull");
                yield return new WaitForSecondsRealtime(.5f);   // let the wind-up finish before the picture
                Assert.Less(d.HandBallLocal.z, restZ - .18f, "full wind-up draws the ball well back");
                Assert.Greater(d.HandBallLocal.y, restY + .18f, "and up toward his shoulder");
                Assert.That(d.HandToBall, Is.InRange(0f, .16f), "hand stays on the ball through the wind-up");
                Assert.IsTrue(d.GuideVisible);
                Shot(d, "02a-windup"); if (Live) yield return LiveShot("02a-windup");
                d.TestCancelDrag();
                yield return null;
                Assert.AreEqual(0, d.Game.Attempts, "cancelled wind-up costs no shot"); Assert.IsFalse(d.GuideVisible);

                // Keyboard / controller use the same shot model
                d.TestNudge(.5f, .01f);
                Assert.AreEqual(.5, d.Game.Angle, 1e-6); Assert.AreEqual(.61, d.Game.Power, 1e-6);

                // Front cup: the cup lights up, then the throw: prepare, release from the hand, live ball on the same curve.
                Assert.IsTrue(d.TestAimCup(5));
                yield return new WaitForSecondsRealtime(.4f);
                Assert.IsTrue(d.LandingRingOnTarget, "the cup the path drops into is highlighted");
                Assert.That(d.HandToBall, Is.InRange(0f, .16f), "Bootman holds the ball");
                Shot(d, "02-aim"); if (Live) yield return LiveShot("02-aim");
                Shot(d, "02-aim-portrait", 720, 1280);
                Assert.IsTrue(d.TestThrow());
                Assert.IsFalse(d.TestThrow(), "no second throw once one is committed");
                Assert.AreEqual(PongState.Throwing, d.Game.State); Assert.IsNull(d.Game.Flight, "ball still in his hand during the wind-up");
                Assert.AreEqual(1, d.Game.Attempts);
                yield return null;
                Assert.IsFalse(d.PreviewVisible, "aiming preview is hidden after release");
                yield return WaitFor(() => d.Game.Flight != null, 2, "release event");
                var flight = d.Game.Flight;
                yield return null;
                Assert.IsTrue(d.LiveBallVisible); Assert.IsFalse(d.HandBallVisible, "exactly one ball: it left the hand");
                Assert.Less(d.ReleaseJump, (float)flight.Velocity0.Length * d.ReleaseFrameSeconds * 2f + .05f, "ball does not teleport at release");
                Assert.IsFalse(d.TestThrow(), "no extra ball while one is in play");
                yield return WaitFor(() => flight.Elapsed > .4, 3, "mid flight");
                yield return null;
                if (!flight.Resolved) Assert.Less((d.BallLocal - V.W(flight.P)).magnitude, .02f, "the drawn ball is the simulated ball");
                Assert.IsTrue(d.TrailVisible, "subtle trail in flight");
                Shot(d, "03-flight"); if (Live) yield return LiveShot("03-flight");
                yield return WaitFor(() => flight.Resolved, 4, "landing");
                yield return null;
                Assert.AreEqual(100, d.Game.Score);
                Assert.IsFalse(d.Game.CupsUp[5]);
                Assert.AreEqual(PongState.Celebration, d.Game.State);
                Assert.That(d.Hud.BannerText, Is.EqualTo("PERFECT ARC!").Or.EqualTo("GREAT SHOT!"));
                yield return new WaitForSecondsRealtime(.25f);   // the cup is on its way out, ring and sparkles still up
                Shot(d, "04-cup-down"); if (Live) yield return LiveShot("04-cup-down");
                yield return WaitFor(() => d.Game.State == PongState.Ready, 4, "shot settled");
                yield return WaitFor(() => !d.CupVisible(5), 3, "sunk cup removed from the table");
                for (int i = 0; i < 5; i++) Assert.IsTrue(d.CupVisible(i), "the other cups stay where they are");
                Assert.AreEqual("1/6", ui.Q<Label>("pong-cups").text);
                Assert.AreEqual("1/10", ui.Q<Label>("pong-shots").text);
                Assert.IsFalse(d.Hud.HintVisible, "instruction goes away after the first throw");
                yield return WaitFor(() => d.HandBallVisible, 3, "next ball in hand");

                // A short, wide miss: counted as a shot, no score, readable feedback.
                Assert.IsTrue(d.TestAim(15, .2)); Assert.IsTrue(d.TestThrow());
                yield return WaitFor(() => d.Game.Flight != null && d.Game.Flight.Resolved, 6, "miss resolved");
                yield return Frames(3);
                Assert.AreEqual(100, d.Game.Score); Assert.AreEqual(2, d.Game.Attempts);
                Assert.That(d.Game.LastOutcome, Is.EqualTo(PongOutcome.Short).Or.EqualTo(PongOutcome.WideRight).Or.EqualTo(PongOutcome.Long));
                Shot(d, "05-miss"); if (Live) yield return LiveShot("05-miss");
                yield return WaitFor(() => d.Game.State == PongState.Ready, 4, "miss settled");

                // Clear the rest of the rack: the round ends early and is recorded exactly once.
                for (int i = 0; i < 5; i++)
                {
                    Assert.IsTrue(d.TestAimCup(i)); Assert.IsTrue(d.TestThrow());
                    yield return WaitFor(() => !d.Game.Busy, 6, "cup " + i);
                    Assert.IsFalse(d.Game.CupsUp[i], "cup " + i + " cleared");
                }
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Done, d.Game.Phase);
                Assert.AreEqual(600, d.Game.Score); Assert.AreEqual(7, d.Game.Attempts);
                Assert.IsTrue(d.Hud.OverlayVisible, "results card");
                Assert.AreEqual(5, ui.Query<VisualElement>("pong-result-row").ToList().Count, "cups, shots, accuracy, completion time, personal best");
                Assert.AreEqual(MiniGameOutcome.Finished, d.LastResult.Outcome);
                Assert.AreEqual(600, d.LastResult.Score); Assert.IsTrue(d.LastResult.NewBest);
                Assert.AreEqual(PongGame.RulesId, d.LastResult.RulesId);
                yield return Frames(5);
                Assert.AreEqual(1, host.TimesPlayed("pong"), "recorded once, not every frame");
                Assert.AreEqual(600, host.BestScore("pong"));
                Assert.AreEqual(7, host.PongBest.Shots); Assert.AreEqual(d.Game.CompletionMs, host.PongBest.Ms); Assert.Greater(host.PongBest.Ms, 0);
                yield return WaitFor(() => !d.CupVisible(4), 3, "last cup cleared away");
                yield return Frames(5);
                Shot(d, "06-table-cleared"); if (Live) yield return LiveShot("06-table-cleared");

                // Replay: clean round state, personal best kept.
                d.TestReplay();
                yield return Frames(3);
                Assert.AreEqual(PongPhase.Playing, d.Game.Phase);
                Assert.AreEqual(0, d.Game.Attempts); Assert.AreEqual(0, d.Game.Score); Assert.AreEqual(90, d.Game.Remaining, .5);
                for (int i = 0; i < 6; i++) Assert.IsTrue(d.CupVisible(i), "rack reset on replay");
                Assert.IsFalse(d.LiveBallVisible, "no stray ball after replay"); Assert.IsTrue(d.HandBallVisible); Assert.IsFalse(d.TrailVisible);
                Assert.IsNull(d.Hud.BannerText, "no stale feedback after replay");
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
                BeerPongDirector.TuningOverride = null;
                if (d != null) Object.Destroy(d.gameObject);
                TimeScalePauseService.Instance.ResetAll();
            }
            yield return null;
            var reloaded = new QuestRecordStore(tmp).Load().Get("pong");
            Assert.AreEqual(600, reloaded.Best); Assert.AreEqual(7, reloaded.BestShots); Assert.AreEqual(1, reloaded.Played); Assert.AreEqual(PongGame.RulesId, reloaded.Rules);
        }

        [UnityTest]
        public IEnumerator TenShotsEndTheRoundAndTheBuzzerShotStillCounts()
        {
            var host = new BeerPongLocalHost(null, false, TempRecords("pong-smoke-records-2"));
            BeerPongDirector.TuningOverride = PongTuning.Standard();
            var d = BeerPongDirector.Open(null, new Vector3(800, 0, 0), host);
            yield return Frames(2);
            try
            {
                d.TestStart();
                // Nine deliberate misses, stepped through the domain clock so the test does not take 90 real seconds.
                for (int i = 0; i < 9; i++)
                {
                    Assert.IsTrue(d.TestAim(-20, 0)); Assert.IsTrue(d.TestThrow());
                    for (int n = 0; n < 400 && d.Game.Busy; n++) d.Game.Step(.02);
                    Assert.AreEqual(PongState.Ready, d.Game.State);
                    yield return null;
                }
                Assert.AreEqual(9, d.Game.Attempts); Assert.AreEqual(PongPhase.Playing, d.Game.Phase); Assert.AreEqual(0, d.Game.Score);
                // Run the clock down to the last instant, release, and let the buzzer go while the ball is in the air.
                while (d.Game.Remaining > .2) d.Game.Step(.05);
                Assert.IsTrue(d.TestAimCup(0)); Assert.IsTrue(d.TestThrow());
                yield return WaitFor(() => d.Game.Phase == PongPhase.Done, 6, "final shot to resolve after the buzzer");
                Assert.AreEqual(0, d.Game.Remaining, 1e-6);
                Assert.AreEqual(100, d.Game.Score, "the shot released before the buzzer still scores");
                Assert.AreEqual(10, d.Game.Attempts);
                yield return Frames(3);
                Assert.AreEqual(1, host.TimesPlayed("pong")); Assert.AreEqual(100, host.BestScore("pong")); Assert.AreEqual(10, host.PongBest.Shots);
                Assert.IsFalse(d.TestThrow(), "no eleventh shot");
                d.TestExit();
                Assert.AreEqual(MiniGameOutcome.Finished, host.LastExit.Outcome, "leaving from the results card returns the finished round");
                Assert.AreEqual(100, host.LastExit.Score);
            }
            finally
            {
                BeerPongDirector.TuningOverride = null;
                if (d != null) Object.Destroy(d.gameObject);
                TimeScalePauseService.Instance.ResetAll();
            }
        }
    }
}
