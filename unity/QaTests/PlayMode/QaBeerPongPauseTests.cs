// QA Play Mode test for flow B. Canonical copy lives in Assets/Bootman/Tests/PlayMode on main (b288202).
// QA Play Mode test for flow B. Not compiled by `dotnet test`: copy into
// unity/BootmanSource/Assets/Bootman/Tests/PlayMode/ on the beer pong branch and run in Unity.
using System.Collections;
using System.IO;
using System.Linq;
using Bootman.Domain;
using Bootman.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Bootman.Tests
{
    /// <summary>Red Door Beer Pong opened mid-job freezes the patrol exactly, plays with real time, and returns to the
    /// same patrol. Uses WaitForSecondsRealtime because the patrol runs at Time.timeScale = 0 while the tavern is open.</summary>
    public class QaBeerPongPauseTests
    {
        static IEnumerator WaitReal(System.Func<bool> cond, float timeout)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (Time.realtimeSinceStartup < end && !cond()) yield return null;
            Assert.IsTrue(cond(), "timed out");
        }

        [UnityTest]
        public IEnumerator BeerPongMidJobLeavesPatrolUnchangedAndResumesAfterExit()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "qa-pong-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            BeerPongDirector.RecordsDirOverride = tmp;
            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            d.TestUseStore(new LocalSaveStore(tmp));
            yield return new WaitForSecondsRealtime(1f);
            d.TestBegin(true);
            yield return null;

            var s = d.State;
            var id = s.Jobs.First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
            d.TestInspect(id); d.TestInstall(id);
            // Open the tavern as soon as the boots are committed (the install animation may still be running; the
            // pause freezes it too). The first removal call waits only 12 s, shorter than the full animation.
            yield return WaitReal(() => s.Job(id).Status == JobStatus.Booted, 40);
            Assert.Greater(s.Job(id).Wait, 0f, "removal call still counting down when we leave for the tavern");

            string before = JsonUtility.ToJson(s);
            var pong = d.TestOpenBeerPong();
            Assert.IsNotNull(pong, "Red Door opens from patrol");
            Assert.AreEqual(0f, Time.timeScale, "patrol frozen");

            pong.TestStart();
            Assert.IsTrue(pong.TestAimCup(5));
            Assert.IsTrue(pong.TestThrow());
            Assert.IsFalse(pong.TestThrow(), "no second throw while the ball is in flight");
            yield return WaitReal(() => !pong.CupVisible(5), 5);
            yield return new WaitForSecondsRealtime(3f);
            Assert.AreEqual(before, JsonUtility.ToJson(s), "patrol state (clock, call wait, boots, money) unchanged while in the tavern");

            // replay during a flight, then leave mid-round
            Assert.IsTrue(pong.TestAimCup(0)); Assert.IsTrue(pong.TestThrow());
            pong.TestReplay();
            Assert.IsTrue(pong.TestAimCup(1)); Assert.IsTrue(pong.TestThrow());
            pong.TestExit();
            yield return null; yield return null;
            Assert.IsNull(d.BeerPong, "tavern closed");
            Assert.AreEqual(1f, Time.timeScale, "patrol running again");
            Assert.AreEqual(before, JsonUtility.ToJson(s), "nothing changed on the way out");

            float wait = s.Job(id).Wait, remaining = s.Remaining;
            yield return new WaitForSeconds(2f);
            Assert.Less(s.Remaining, remaining, "shift clock resumes");
            Assert.Less(s.Job(id).Wait, wait, "removal call countdown resumes");
            LogAssert.NoUnexpectedReceived();
            BeerPongDirector.RecordsDirOverride = null;
        }
    }
}
