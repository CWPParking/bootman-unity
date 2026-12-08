// QA Play Mode test: Home Run Derby opened mid-job leaves the patrol unchanged. Not compiled by `dotnet test`:
// copy into unity/BootmanSource/Assets/Bootman/Tests/PlayMode/ and run in Unity.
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
    /// <summary>Home Run Derby opened mid-job freezes the patrol exactly, plays with real time, and returns to the
    /// same patrol. Uses WaitForSecondsRealtime because the patrol runs at Time.timeScale = 0 while the ballpark is open.</summary>
    public class QaDerbyPauseTests
    {
        static IEnumerator WaitReal(System.Func<bool> cond, float timeout)
        {
            float end = Time.realtimeSinceStartup + timeout;
            while (Time.realtimeSinceStartup < end && !cond()) yield return null;
            Assert.IsTrue(cond(), "timed out");
        }

        [UnityTest]
        public IEnumerator DerbyMidJobLeavesPatrolUnchangedAndResumesAfterExit()
        {
            var tmp = Path.Combine(Application.temporaryCachePath, "qa-derby-save");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            DerbyDirector.RecordsDirOverride = tmp;
            SceneManager.LoadScene("FrontLot");
            yield return null;
            var d = Object.FindAnyObjectByType<PatrolDirector>();
            d.TestUseStore(new LocalSaveStore(tmp));
            yield return new WaitForSecondsRealtime(1f);
            d.TestBegin(true);
            yield return null;

            var s = d.State;
            var id = s.JobsIn(FrontLot.AreaId).First(j => j.Status == JobStatus.Parked && PatrolEngine.Profile(j).Eligible).SlotId;
            d.TestInspect(id); d.TestInstall(id);
            // Open the tavern as soon as the boots are committed (the install animation may still be running; the
            // pause freezes it too). The first removal call waits only 12 s, shorter than the full animation.
            yield return WaitReal(() => s.Job(id).Status == JobStatus.Booted, 40);
            Assert.Greater(s.Job(id).Wait, 0f, "removal call still counting down when we leave for the ballpark");

            string before = JsonUtility.ToJson(s);
            var derby = d.TestOpenDerby();
            Assert.IsNotNull(derby, "ballpark opens from patrol");
            Assert.AreEqual(0f, Time.timeScale, "patrol frozen");

            derby.TestStart();
            for (int i = 0; i < 3; i++)
            {
                yield return new WaitForSecondsRealtime(2.2f);
                derby.TestSwing(); derby.TestSwing(); derby.TestSwing(); // repeated taps
            }
            yield return new WaitForSecondsRealtime(1f);
            Assert.AreEqual(before, JsonUtility.ToJson(s), "patrol state unchanged while at the ballpark");

            derby.TestReplay();
            yield return new WaitForSecondsRealtime(1.5f);
            derby.TestSwing();
            derby.TestExit();
            Assert.AreEqual(before, JsonUtility.ToJson(s), "nothing changed on the way out");
            yield return null; yield return null;
            Assert.IsNull(d.Derby, "ballpark closed");
            Assert.AreEqual(1f, Time.timeScale, "patrol running again");

            float wait = s.Job(id).Wait, remaining = s.Remaining;
            yield return new WaitForSeconds(2f);
            Assert.Less(s.Remaining, remaining, "shift clock resumes");
            Assert.Less(s.Job(id).Wait, wait, "removal call countdown resumes");
            LogAssert.NoUnexpectedReceived();
            DerbyDirector.RecordsDirOverride = null;
        }
    }
}
