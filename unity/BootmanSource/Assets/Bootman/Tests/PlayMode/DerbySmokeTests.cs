using System.Collections;
using System.IO;
using Bootman.Contracts;
using Bootman.Domain;
using Bootman.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using B = Bootman.Game.BallparkView;

namespace Bootman.Tests
{
    /// <summary>
    /// Plays the Home Run Derby in the real park: ready card → pitcher sets, winds up and releases from his hand →
    /// power locks → perfect max-power homer with the trail from the contact point and the celebration → whiff → foul →
    /// ten outs → recorded once with the longest home run saved → replay → abandon mid-flight.
    /// Real-time waits only (the host keeps Time.timeScale at 0). Screenshots: TestResults/Screenshots/derby-*.png.
    /// </summary>
    public class DerbySmokeTests
    {
        sealed class Fixed : IRandom { public double Next01() => .5; }
        static string ShotDir => Path.Combine(Directory.GetCurrentDirectory(), "TestResults", "Screenshots");
        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        static IEnumerator WaitFor(System.Func<bool> cond, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end) yield return null;
            Assert.IsTrue(cond(), "timed out waiting for " + what);
        }

        /// <summary>In an interactive (windowed) editor run, capture the whole screen with the HUD, as FrontLotSmokeTests
        /// does. Batch mode never reaches end-of-frame, so Shot() renders the game's camera to a texture there instead.</summary>
        static bool Live => !Application.isBatchMode;
        static IEnumerator LiveShot(string name)
        {
            Directory.CreateDirectory(ShotDir);
            yield return new WaitForEndOfFrame();
            var full = ScreenCapture.CaptureScreenshotAsTexture();
            if (full != null) { File.WriteAllBytes(Path.Combine(ShotDir, "derby-" + name + ".png"), full.EncodeToPNG()); Object.Destroy(full); }
        }

        static void Shot(DerbyDirector d, string name, int w = 1280, int h = 720)
        {
            if (Live) return;
            Directory.CreateDirectory(ShotDir);
            var cam = d.Camera; var rt = new RenderTexture(w, h, 24); var prevActive = RenderTexture.active;
            var rot = cam.transform.localRotation;
            cam.targetTexture = rt; cam.ResetAspect(); d.Refit(); cam.transform.localRotation = rot; cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = prevActive; cam.targetTexture = null; cam.ResetAspect(); d.Refit();
            File.WriteAllBytes(Path.Combine(ShotDir, "derby-" + name + ".png"), tex.EncodeToPNG());
            Object.Destroy(tex); rt.Release(); Object.Destroy(rt);
        }

        static void Groove(DerbyDirector d) { foreach (var p in d.Game.PitchDeck) { p.X = 0; p.Y = 0; } }

        [UnityTest]
        public IEnumerator DerbyPlaysHomersOutsRecordsOnceReplaysAndAbandons()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "derby-smoke-records");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            TimeScalePauseService.Instance.ResetAll(); Time.timeScale = 1;
            var host = new BeerPongLocalHost(null, false, tmp); DerbyDirector.RecordsDirOverride = tmp;
            var d = DerbyDirector.Open(null, new Vector3(-800, 0, 0), host, false, new Fixed());
            yield return Frames(3);
            try
            {
                Assert.AreEqual("baseball", d.Id);
                Assert.AreEqual(0f, Time.timeScale, "the derby holds the patrol paused through the host");
                Assert.IsTrue(d.Hud.OverlayVisible, "ready card");
                Assert.Greater(d.BatTip.x, d.BatKnob.x + .5f, "ready stance: bat held out across the view, as in the reference");
                Assert.That(d.BatLength, Is.InRange(.6f, DerbyDirector.MaxBatLength + .2f), "the bat is bat-sized");
                Assert.AreEqual(0, d.Bests.Derbies, "no saved record yet");
                Shot(d, "01-ready"); if (Live) yield return LiveShot("01-ready");

                Groove(d); // every pitch down the middle: timing and power decide the result
                d.TestStart();
                yield return Frames(3);
                var g = d.Game; var ui = d.GetComponentInChildren<UIDocument>().rootVisualElement;
                Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.IsFalse(d.Hud.OverlayVisible);
                Assert.AreEqual("0/10", ui.Q<Label>("derby-outs").text); Assert.AreEqual("0", ui.Q<Label>("derby-homers").text);
                StringAssert.Contains(g.Pitch.Kind, ui.Q<Label>("derby-pitch").text);

                // Power is free while the pitcher is set, and locks at the windup.
                Assert.AreEqual(DerbyPitchStage.Set, g.Stage); Assert.IsTrue(d.TestSetPower(1f));
                yield return Frames(2);
                Assert.AreEqual("100%", ui.Q<Label>("derby-power-pct").text);
                yield return WaitFor(() => g.Stage == DerbyPitchStage.Windup && g.WindupProgress > .78, 3, "top of the windup");
                Assert.IsTrue(g.PowerLocked); Assert.IsFalse(d.TestSetPower(.2f)); Assert.AreEqual(1, g.PowerLevel);
                yield return Frames(2);
                Assert.IsTrue(d.Hud.PowerLockedShown, "the slider shows it is locked");
                // The ball is in the pitcher's throwing hand until he lets go.
                Assert.IsTrue(d.BallVisible);
                Assert.Less((d.transform.TransformPoint(d.BallLocal) - d.PitcherHandWorld).magnitude, .08f, "ball in the pitcher's hand during the windup");
                Assert.That(d.BallLocal.z, Is.InRange(B.MoundZ - 2.5f, B.MoundZ + 2.5f), "the pitcher is on the mound, 60 ft 6 in away");
                Assert.Greater(d.PitcherHandWorld.y - d.Pitcher.position.y, .2f);
                Shot(d, "01a-windup"); if (Live) yield return LiveShot("01a-windup");

                // The pitch, the timing ring and the swing share one clock.
                yield return WaitFor(() => g.PitchProgress > .5, 4, "pitch on its way");
                Assert.IsTrue(d.BallVisible); Assert.That(d.BallLocal.z, Is.InRange(1f, B.ReleaseZ));
                Shot(d, "02-pitch"); if (Live) yield return LiveShot("02-pitch");
                Shot(d, "02-pitch-portrait", 720, 1280);
                yield return WaitFor(() => g.Time >= g.PlateTime - .012, 4, "ball at the plate");
                Assert.Less(Mathf.Abs(d.BallLocal.z), 2.5f, "ball is at the plate when the clock says so");
                g.Time = g.PlateTime; // exact perfect timing for a deterministic distance
                Assert.IsTrue(d.ContactRingReady, "the ring is green while a swing would be a home run");
                Assert.IsTrue(d.TestSwing()); Assert.IsFalse(d.TestSwing(), "one swing per pitch");
                var s = g.LastShot;
                Assert.IsTrue(s.HomeRun); Assert.AreEqual(487, s.Distance); Assert.AreEqual(112, s.ExitVelocity); Assert.AreEqual(100, g.Score);
                Assert.Less((d.ContactWorld - d.transform.TransformPoint(B.ContactPoint)).magnitude, .02f, "met over the plate, in the ring");
                yield return Frames(2);
                Assert.AreEqual("PERFECT!", d.Hud.BannerText); Assert.AreEqual("487 FT", d.BoardText);
                { float until = Time.realtimeSinceStartup + .07f; while (Time.realtimeSinceStartup < until) yield return null; } // the swing reaches the ball
                Shot(d, "03a-contact"); if (Live) yield return LiveShot("03a-contact");
                yield return WaitFor(() => d.FlightU > .25f, 3, "ball in the air");
                Assert.IsTrue(d.TrailVisible, "golden trail while the ball flies");
                Assert.Less((d.TrailStart - d.ContactWorld).magnitude, .02f, "the trail starts at the point of contact");
                Assert.Less((d.TrailEnd - d.transform.TransformPoint(d.BallLocal)).magnitude, .05f, "and ends at the ball");
                yield return WaitFor(() => d.FlightU > .45f, 3, "top of the arc");
                Assert.Greater(d.BallLocal.y, 15f, "a 487 ft homer is high in the air at mid flight");
                Assert.Greater((d.SweetSpot - d.ContactWorld).magnitude, .3f, "the bat has followed through; the trail's start did not go with it");
                Assert.Less((d.TrailStart - d.ContactWorld).magnitude, .02f);
                Assert.AreNotEqual("HOME RUN!", d.Hud.BannerText, "no celebration before the ball is over the fence");
                yield return WaitFor(() => d.Hud.BannerText == "HOME RUN!", 3, "celebration as the ball clears the fence");
                Assert.GreaterOrEqual(d.FlightU, (float)s.FenceAt - .001f);
                Assert.AreEqual("487 FT", d.Hud.BannerDistance); Assert.IsNull(d.Hud.BannerRibbon, "no saved record yet, so no personal-best ribbon");
                yield return WaitFor(() => d.SparksVisible > 20, 2, "fireworks");
                yield return WaitFor(() => d.FireworksAge > .7f, 2, "fireworks opened out");
                Assert.IsTrue(d.FireworksActive); Assert.IsTrue(d.Pitcher.gameObject.activeInHierarchy, "the pitcher stays on the mound through the celebration");
                Shot(d, "03-homer-flight"); if (Live) yield return LiveShot("03-homer-flight");
                yield return WaitFor(() => d.FlightU >= 1f, 3, "end of flight");
                Assert.Greater(d.BallLocal.magnitude, B.FenceFeet(0) * B.Ft, "the homer comes down beyond the fence");
                yield return WaitFor(() => g.Wait <= 0 && g.Attempts == 1 && g.CanSwing, 3, "next pitch");
                yield return Frames(2);
                Assert.AreEqual(0, d.SparksVisible, "the sky is clear when the next pitch is live");
                Assert.AreEqual("1", ui.Q<Label>("derby-homers").text); Assert.AreEqual("487 FT", ui.Q<Label>("derby-longest").text);
                Assert.IsTrue(d.TestSetPower(.82f)); yield return Frames(2);
                Assert.AreEqual("82%", ui.Q<Label>("derby-power-pct").text); Assert.AreEqual(.82f, d.Hud.PowerShown, .001f);
                Assert.IsTrue(d.TestSetPower(1f));

                // Far too early: swing and a miss, one out, ball hidden (in the mitt).
                Assert.IsTrue(d.TestSwing());
                Assert.AreEqual(1, g.OutCount); Assert.IsFalse(g.LastShot.Contact); StringAssert.Contains("Too early", g.Message);
                yield return Frames(2);
                Assert.IsFalse(d.BallVisible); Assert.IsFalse(d.TrailVisible);
                yield return WaitFor(() => g.CanSwing && g.Attempts == 2, 3, "pitch after the whiff");

                // Late contact: foul ball, lands outside the foul line.
                g.Time = g.PlateTime + .13; Assert.IsTrue(d.TestSwing());
                Assert.IsTrue(g.LastShot.Foul); Assert.AreEqual(2, g.OutCount);
                yield return WaitFor(() => g.Wait < .2, 3, "foul ball landing");
                Assert.Greater(Mathf.Abs(Mathf.Atan2(d.BallLocal.x, d.BallLocal.z)), B.FoulAngle, "foul ball is in foul territory");
                Shot(d, "04-foul"); if (Live) yield return LiveShot("04-foul");

                // Let the rest go by on the domain clock: ten outs ends the derby; recorded exactly once.
                for (int i = 0; i < 600 && g.Phase == DerbyPhase.Playing; i++) { g.Step(.25); if (i % 8 == 0) yield return null; }
                yield return Frames(4);
                Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(10, g.OutCount); Assert.AreEqual(DerbyFinish.Outs, g.FinishedBecause);
                Assert.IsTrue(d.Hud.OverlayVisible, "results card"); Assert.IsNull(d.Hud.BannerText, "no stale call behind the card");
                Assert.AreEqual(MiniGameOutcome.Finished, d.LastResult.Outcome); Assert.AreEqual(100, d.LastResult.Score); Assert.IsTrue(d.LastResult.NewBest);
                Assert.AreEqual(DerbyGame.RulesId, d.LastResult.RulesId);
                yield return Frames(5);
                Assert.AreEqual(1, host.TimesPlayed("baseball")); Assert.AreEqual(100, host.BestScore("baseball"));
                Assert.AreEqual(0, host.TimesPlayed("pong"), "beer pong record untouched");
                var saved = new DerbyRecordStore(tmp).Load();
                Assert.AreEqual(487, saved.LongestFeet); Assert.AreEqual(1, saved.BestHomeRuns); Assert.AreEqual(1, saved.Derbies);
                Shot(d, "05-results"); if (Live) yield return LiveShot("05-results");

                // Replay keeps the bests and the power setting; leaving with a ball in the air abandons the round.
                d.TestReplay();
                yield return Frames(3);
                g = d.Game; Groove(d);
                Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.AreEqual(0, g.Score); Assert.AreEqual(0, g.OutCount); Assert.AreEqual(1, g.PowerLevel);
                Assert.AreEqual("CLEAR THE FENCE", d.BoardText); Assert.AreEqual(0, d.SparksVisible);
                g.Time = g.PlateTime; Assert.IsTrue(d.TestSwing());
                yield return WaitFor(() => d.Hud.BannerText == "HOME RUN!", 3, "second derby homer");
                Assert.IsNull(d.Hud.BannerRibbon, "487 ft only ties the saved record: no ribbon");
                d.TestExit(); d.TestExit();
                Assert.AreEqual(1, host.Exits); Assert.AreEqual(MiniGameOutcome.Abandoned, host.LastExit.Outcome); Assert.AreEqual(0, host.LastExit.Score);
                Assert.AreEqual(1, host.TimesPlayed("baseball")); Assert.AreEqual(100, host.BestScore("baseball"));
                Assert.AreEqual(1, new DerbyRecordStore(tmp).Load().Derbies, "an abandoned derby saves nothing");
                Assert.AreEqual(1f, Time.timeScale, "pause released on exit");
            }
            finally
            {
                if (d != null) Object.Destroy(d.gameObject);
                DerbyDirector.RecordsDirOverride = null;
                TimeScalePauseService.Instance.ResetAll();
            }
        }
    }
}
