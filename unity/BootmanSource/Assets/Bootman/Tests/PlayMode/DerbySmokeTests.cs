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
    /// Plays the Home Run Derby in the real park: ready card → pitch on the shared clock → perfect Power homer that
    /// clears the fence → whiff → foul → ten outs → recorded once → replay → abandon mid-flight.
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

        [UnityTest]
        public IEnumerator DerbyPlaysHomersOutsRecordsOnceReplaysAndAbandons()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "derby-smoke-records");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            TimeScalePauseService.Instance.ResetAll(); Time.timeScale = 1;
            var host = new BeerPongLocalHost(null, false, tmp); DerbyDirector.SessionLongest = 0;
            var d = DerbyDirector.Open(null, new Vector3(-800, 0, 0), host, false, new Fixed());
            yield return Frames(3);
            try
            {
                Assert.AreEqual("baseball", d.Id);
                Assert.AreEqual(0f, Time.timeScale, "the derby holds the patrol paused through the host");
                Assert.IsTrue(d.Hud.OverlayVisible, "ready card");
                Assert.Greater(d.BatTip.x, d.BatKnob.x + .5f, "ready stance: bat held out across the view, as in the reference");
                Assert.That(d.BatLength, Is.InRange(.6f, DerbyDirector.MaxBatLength + .2f), "the bat is bat-sized whatever the rig's bone scale");
                Shot(d, "01-ready"); if (Live) yield return LiveShot("01-ready");

                d.TestStart();
                yield return Frames(3);
                var g = d.Game; var ui = d.GetComponentInChildren<UIDocument>().rootVisualElement;
                Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.IsFalse(d.Hud.OverlayVisible);
                Assert.AreEqual("0/10", ui.Q<Label>("derby-outs").text); Assert.AreEqual("0", ui.Q<Label>("derby-homers").text);
                StringAssert.Contains(g.Pitch.Kind, ui.Q<Label>("derby-pitch").text);

                // The pitch, the timing ring and the swing share one clock: at the plate time the ball is over the plate
                // and the contact ring is "ready".
                yield return WaitFor(() => g.PitchProgress > .5, 4, "pitch on its way");
                Assert.IsTrue(d.BallVisible); Assert.That(d.BallLocal.z, Is.InRange(1f, B.ReleaseZ));
                Shot(d, "02-pitch"); if (Live) yield return LiveShot("02-pitch");
                Shot(d, "02-pitch-portrait", 720, 1280);
                yield return WaitFor(() => g.Time >= g.PlateTime - .012, 4, "ball at the plate");
                Assert.Less(Mathf.Abs(d.BallLocal.z), 2.5f, "ball is at the plate when the clock says so");
                g.Time = g.PlateTime; // exact perfect timing for a deterministic distance
                Assert.IsTrue(d.ContactRingReady, "contact ring shows the home-run window");
                Assert.IsTrue(d.TestSwing()); Assert.IsFalse(d.TestSwing(), "no second swing while the ball is in flight");
                Assert.IsTrue(g.LastShot.HomeRun); Assert.AreEqual(480, g.LastShot.Distance); Assert.AreEqual(100, g.Score);
                yield return Frames(2);
                Assert.AreEqual("PERFECT!", d.Hud.BannerText); Assert.AreEqual("480 FT", d.BoardText);
                // at contact the bat is level over the plate, barrel on the ball's side of the hands
                DerbyDirector.SwingPose(1, out var grip, out var aim);
                var sweet = grip + aim * .62f;
                Assert.Less(Mathf.Abs(aim.y), .2f, "bat level at contact"); Assert.Less((sweet - B.ContactPoint).magnitude, .3f, "the barrel meets the ball at the contact point");
                { float until = Time.realtimeSinceStartup + .13f; while (Time.realtimeSinceStartup < until) yield return null; } // let the swing reach the ball
                Assert.Less((d.SweetSpot - d.transform.TransformPoint(B.ContactPoint)).magnitude, .35f, "the barrel is on the ball at contact");
                Shot(d, "03a-contact"); if (Live) yield return LiveShot("03a-contact");
                yield return WaitFor(() => g.Wait < g.ShotDuration * .5, 3, "mid flight");
                Assert.Greater(d.BallLocal.y, 15f, "a 480 ft homer is high in the air at mid flight");
                Assert.IsTrue(d.TrailVisible, "golden trail while the ball flies");
                Assert.Less((d.TrailStart - d.SweetSpot).magnitude, .02f, "the trail starts at the bat's sweet spot");
                Assert.Less((d.TrailEnd - d.transform.TransformPoint(d.BallLocal)).magnitude, 1.5f, "and ends at the ball");
                Assert.Less((d.SweetSpot - d.transform.TransformPoint(B.ContactPoint)).magnitude, .3f, "bat held at contact while the ball is in the air");
                Assert.AreEqual("HOME RUN!", d.Hud.BannerText, "celebration call once the ball is on its way out");
                Assert.AreEqual("480 FT", d.Hud.BannerDistance); Assert.AreEqual("NEW PERSONAL BEST!", d.Hud.BannerRibbon);
                yield return WaitFor(() => d.SparksVisible > 20, 2, "fireworks");
                Assert.IsTrue(d.FireworksActive);
                Shot(d, "03-homer-flight"); if (Live) yield return LiveShot("03-homer-flight");
                yield return WaitFor(() => g.Wait < .12, 3, "end of flight");
                Assert.Greater(d.BallLocal.magnitude, B.FenceFeet(0) * B.Ft, "the homer comes down beyond the fence");
                yield return WaitFor(() => g.Wait <= 0 && g.Attempts == 1 && g.Turn > 0 && g.CanSwing, 3, "next pitch");
                Assert.AreEqual("1", ui.Q<Label>("derby-homers").text); Assert.AreEqual("480 FT", ui.Q<Label>("derby-longest").text);
                Assert.AreEqual("100%", ui.Q<Label>("derby-power-pct").text);
                Assert.IsTrue(d.TestSetPower(.82f)); yield return Frames(2);
                Assert.AreEqual("82%", ui.Q<Label>("derby-power-pct").text); Assert.AreEqual(.82f, d.Hud.PowerShown, .001f);
                Assert.IsTrue(d.TestSetPower(1f));

                // Far too early: swing and a miss, one out, ball hidden (in the mitt).
                Assert.IsTrue(d.TestSwing());
                Assert.AreEqual(1, g.OutCount); Assert.AreEqual(0, g.LastShot.Distance); StringAssert.Contains("Too early", g.Message);
                yield return Frames(2);
                Assert.IsFalse(d.BallVisible);
                yield return WaitFor(() => g.CanSwing && g.Attempts == 2, 3, "pitch after the whiff");

                // Late contact: foul ball, lands outside the foul line.
                g.Time = g.PlateTime + .15; Assert.IsTrue(d.TestSwing());
                Assert.IsTrue(g.LastShot.Foul); Assert.AreEqual(2, g.OutCount);
                yield return WaitFor(() => g.Wait < .2, 3, "foul ball landing");
                Assert.Greater(Mathf.Abs(Mathf.Atan2(d.BallLocal.x, d.BallLocal.z)), B.FoulAngle, "foul ball is in foul territory");
                Shot(d, "04-foul"); if (Live) yield return LiveShot("04-foul");

                // Let the rest go by on the domain clock: ten outs ends the derby; recorded exactly once.
                for (int i = 0; i < 400 && g.Phase == DerbyPhase.Playing; i++) { g.Step(.25); if (i % 8 == 0) yield return null; }
                yield return Frames(4);
                Assert.AreEqual(DerbyPhase.Done, g.Phase); Assert.AreEqual(10, g.OutCount); Assert.AreEqual(DerbyFinish.Outs, g.FinishedBecause);
                Assert.IsTrue(d.Hud.OverlayVisible, "results card");
                Assert.AreEqual(MiniGameOutcome.Finished, d.LastResult.Outcome); Assert.AreEqual(100, d.LastResult.Score); Assert.IsTrue(d.LastResult.NewBest);
                Assert.AreEqual(DerbyGame.RulesId, d.LastResult.RulesId);
                yield return Frames(5);
                Assert.AreEqual(1, host.TimesPlayed("baseball")); Assert.AreEqual(100, host.BestScore("baseball"));
                Assert.AreEqual(0, host.TimesPlayed("pong"), "beer pong record untouched");
                Shot(d, "05-results"); if (Live) yield return LiveShot("05-results");

                // Replay keeps the best; leaving with a ball in the air abandons the round.
                d.TestReplay();
                yield return Frames(3);
                g = d.Game;
                Assert.AreEqual(DerbyPhase.Playing, g.Phase); Assert.AreEqual(0, g.Score); Assert.AreEqual(0, g.OutCount);
                Assert.AreEqual("CLEAR THE FENCE", d.BoardText);
                g.Time = g.PlateTime; Assert.IsTrue(d.TestSwing());
                yield return Frames(4);
                d.TestExit(); d.TestExit();
                Assert.AreEqual(1, host.Exits); Assert.AreEqual(MiniGameOutcome.Abandoned, host.LastExit.Outcome); Assert.AreEqual(0, host.LastExit.Score);
                Assert.AreEqual(1, host.TimesPlayed("baseball")); Assert.AreEqual(100, host.BestScore("baseball"));
                Assert.AreEqual(1f, Time.timeScale, "pause released on exit");
            }
            finally
            {
                if (d != null) Object.Destroy(d.gameObject);
                TimeScalePauseService.Instance.ResetAll();
            }
        }
    }
}
