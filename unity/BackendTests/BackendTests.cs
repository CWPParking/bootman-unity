using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Bootman.Backend;
using Bootman.Contracts;
using Bootman.Domain;
using NUnit.Framework;

namespace Bootman.Tests
{
    sealed class HttpClientTransport : IHttpTransport
    {
        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        public async Task<HttpReply> Post(string url, string body, string contentType, IDictionary<string, string> headers)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(body, Encoding.UTF8, contentType) };
            if (headers != null) foreach (var h in headers) req.Headers.TryAddWithoutValidation(h.Key, h.Value);
            var res = await Client.SendAsync(req);
            return new HttpReply { Status = (int)res.StatusCode, Body = await res.Content.ReadAsStringAsync() };
        }
    }

    sealed class DownTransport : IHttpTransport
    {
        public int Calls;
        public Task<HttpReply> Post(string url, string body, string contentType, IDictionary<string, string> headers) { Calls++; throw new HttpRequestException("network down"); }
    }

    sealed class ScriptedTransport : IHttpTransport
    {
        public readonly Queue<HttpReply> Replies = new Queue<HttpReply>(); public readonly List<string> Urls = new List<string>(); public readonly List<string> Bodies = new List<string>();
        public Task<HttpReply> Post(string url, string body, string contentType, IDictionary<string, string> headers) { Urls.Add(url); Bodies.Add(body); return Task.FromResult(Replies.Dequeue()); }
    }

    public class BackendUnitTests
    {
        [Test]
        public void MiniJsonRoundTripsTheCallableEnvelope()
        {
            var s = MiniJson.Write(new Dictionary<string, object> { ["data"] = new Dictionary<string, object> { ["n"] = 3, ["s"] = "a\"b\n", ["ok"] = true, ["x"] = null, ["list"] = new List<object> { 1.5, "z" } } });
            var o = (Dictionary<string, object>)MiniJson.Read(s);
            var d = MiniJson.Obj(o, "data");
            Assert.AreEqual(3, MiniJson.L(d, "n")); Assert.AreEqual("a\"b\n", MiniJson.S(d, "s")); Assert.IsTrue(MiniJson.B(d, "ok"));
            Assert.IsNull(d["x"]); Assert.AreEqual(2, ((List<object>)d["list"]).Count);
            Assert.AreEqual("é", MiniJson.Read("\"\\u00e9\""));
            Assert.Throws<FormatException>(() => MiniJson.Read("{\"a\":1} x"));
        }

        [Test]
        public async Task UnreachableBackendReportsOfflineAndNeverThrows()
        {
            var down = new DownTransport();
            var b = new FirebaseRestBackend(BackendConfig.Emulator(), down);
            Assert.AreEqual(BackendStatus.Offline, (await b.SignInAnonymously()).Status);
            var save = await b.SaveGame(0, "op-1", "{}");
            Assert.AreEqual(BackendStatus.Offline, save.Status);
            Assert.IsFalse(b.SignedIn);
            var off = new OfflineBackend();
            Assert.IsFalse(off.Configured);
            Assert.AreEqual(BackendStatus.Offline, (await off.LoadGame()).Status);
        }

        [Test]
        public async Task CallableErrorsMapToRejectedAndConflictsAreReported()
        {
            var t = new ScriptedTransport();
            t.Replies.Enqueue(new HttpReply { Status = 200, Body = "{\"idToken\":\"tok\",\"refreshToken\":\"ref\",\"localId\":\"u1\",\"expiresIn\":\"3600\"}" });
            t.Replies.Enqueue(new HttpReply { Status = 400, Body = "{\"error\":{\"message\":\"Nickname is limited to 20 characters.\",\"status\":\"INVALID_ARGUMENT\"}}" });
            t.Replies.Enqueue(new HttpReply { Status = 200, Body = "{\"result\":{\"ok\":false,\"conflict\":true,\"serverRevision\":4}}" });
            var tokens = new MemoryTokenStore();
            var b = new FirebaseRestBackend(BackendConfig.Emulator(), t, tokens);
            Assert.IsTrue((await b.SignInAnonymously()).Ok); Assert.AreEqual("u1", b.PlayerId); Assert.AreEqual("ref", tokens.Load());
            var nick = await b.SetNickname(new string('x', 30));
            Assert.AreEqual(BackendStatus.Rejected, nick.Status); StringAssert.Contains("20 characters", nick.Message);
            var save = await b.SaveGame(1, "op-2", "{}");
            Assert.AreEqual(BackendStatus.Conflict, save.Status); Assert.AreEqual(4, save.Value.ServerRevision);
            StringAssert.Contains("\"baseRevision\":1", t.Bodies[2]); StringAssert.EndsWith("/saveGame", t.Urls[2]);
        }
    }

    [Category("Emulator")]
    public class BackendEmulatorTests
    {
        static bool Enabled => Environment.GetEnvironmentVariable("BOOTMAN_EMULATORS") == "1";
        static FirebaseRestBackend New(ITokenStore t = null) => new FirebaseRestBackend(BackendConfig.Emulator(), new HttpClientTransport(), t);

        [SetUp] public void Gate() { if (!Enabled) Assert.Ignore("Set BOOTMAN_EMULATORS=1 and run under firebase emulators:exec."); }

        [Test]
        public async Task SignInSaveLoadAndConflictAgainstRealFunctions()
        {
            var tokens = new MemoryTokenStore();
            var b = New(tokens);
            var who = await b.SignInAnonymously();
            Assert.IsTrue(who.Ok, who.Message); Assert.IsNotEmpty(b.PlayerId);

            var empty = await b.LoadGame(); Assert.IsTrue(empty.Ok, empty.Message); Assert.IsFalse(empty.Value.Exists);
            var state = PatrolEngine.Fresh(); state.Credits = 375;
            var payload = Newtonsoftless(state);
            var w1 = await b.SaveGame(0, "op-1", payload); Assert.IsTrue(w1.Ok, w1.Message); Assert.AreEqual(1, w1.Value.Revision);
            var again = await b.SaveGame(0, "op-1", payload); Assert.IsTrue(again.Ok); Assert.IsTrue(again.Value.Duplicate, "replayed operation is not a second write");
            var stale = await b.SaveGame(0, "op-2", payload); Assert.AreEqual(BackendStatus.Conflict, stale.Status); Assert.AreEqual(1, stale.Value.ServerRevision);
            var got = await b.LoadGame(); Assert.IsTrue(got.Value.Exists); Assert.AreEqual(1, got.Value.Revision); Assert.AreEqual(payload, got.Value.StatePayload);

            // Same player after a restart: the stored refresh token restores the identity.
            var b2 = New(tokens); Assert.IsTrue((await b2.SignInAnonymously()).Ok); Assert.AreEqual(b.PlayerId, b2.PlayerId);
            // A different install is a different player with its own private save.
            var other = New(); await other.SignInAnonymously(); Assert.AreNotEqual(b.PlayerId, other.PlayerId);
            Assert.IsFalse((await other.LoadGame()).Value.Exists);
        }

        [Test]
        public async Task WelcomeGrantsAreClaimedOnceAndLeaderboardIsOptIn()
        {
            var b = New(); await b.SignInAnonymously();
            Assert.AreEqual(BackendStatus.Rejected, (await b.WelcomeSpin(2)).Status, "spin 2 needs spin 1");
            var s1 = await b.WelcomeSpin(1); Assert.IsTrue(s1.Ok, s1.Message); Assert.IsTrue(s1.Value.HolidayCostume);
            var s2 = await b.WelcomeSpin(2); Assert.AreEqual(50000, s2.Value.FastPassCredits);
            Assert.IsTrue((await b.WelcomeSpin(2)).Value.Duplicate);
            var c1 = await b.ClaimGrant("fast-pass"); Assert.IsFalse(c1.Value.AlreadyApplied); Assert.AreEqual(50000, c1.Value.Credits);
            var c2 = await b.ClaimGrant("fast-pass"); Assert.IsTrue(c2.Value.AlreadyApplied, "credits are applied once");

            Assert.AreEqual("Anonymous Bootman", (await b.SetNickname("  ")).Value);
            Assert.AreEqual("Boot Boss", (await b.SetNickname("Boot Boss")).Value);
            Assert.IsTrue((await b.JoinLeaderboard()).Ok);
            var rep = await b.ReportCollections(1, "r-1"); Assert.AreEqual(1, rep.Value.Accepted);
            Assert.AreEqual(0, (await b.ReportCollections(1, "r-2", demo: true)).Value.Accepted, "demo progress is not ranked");
            var top = await b.TopLeaderboard(50);
            var me = top.Value.Single(e => e.You); Assert.AreEqual("Boot Boss", me.Name); Assert.AreEqual(1, me.Score);
            Assert.IsTrue((await b.LeaveLeaderboard()).Ok);
            Assert.IsFalse((await b.TopLeaderboard(50)).Value.Any(e => e.You), "leaving removes the public entry");
        }

        static string Newtonsoftless(GameState s) => MiniJson.Write(new Dictionary<string, object> { ["Credits"] = s.Credits, ["Revision"] = s.Revision });
    }
}
