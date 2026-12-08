using System;
using System.Collections.Generic;
using System.Linq;

namespace Bootman.Domain
{
    /// <summary>Town mini games from reference-web/dist/sidequests.js. Optional arcade games keep their own records;
    /// they never change parking money or jobs.</summary>
    public sealed class QuestInfo
    {
        public string Id, Title, Place, Tag, Rule, Unit, Rules; public int Seconds, Target, Max;
    }

    public static class SideQuests
    {
        public const string RecordKey = "bootman-sidequests-v1";

        public static readonly QuestInfo[] All =
        {
            new QuestInfo { Id = "hide", Title = "Playground hide & seek", Place = "Playground", Tag = "READY OR NOT!", Rule = "Three kids are hiding. Search the playground spots before time runs out. Each spot can be checked once.", Seconds = 35, Target = 300, Unit = "kids found", Max = 300 },
            new QuestInfo { Id = "fetch", Title = "Fetch with Buddy", Place = "Dog park", Tag = "GOOD DOG. GREAT THROW.", Rule = "Throw when the moving marker is in the green zone. Buddy has five chances to catch your ball.", Seconds = 40, Target = 300, Unit = "catches", Max = 500 },
            new QuestInfo { Id = "baseball", Title = "Home Run Derby", Place = "Baseball park", Tag = "CLEAR THE FENCE", Rule = "90 seconds. Ten outs. Read each pitch, set your power, and send it over the fence. Let the balls go by. Chase your longest homer and build a streak.", Seconds = 90, Target = 500, Unit = "home runs", Max = 10000, Rules = DerbyGame.RulesId },
            new QuestInfo { Id = "pong", Title = "Red Door Beer Pong", Place = "Red Door Tavern", Tag = "LINE IT UP. LET IT FLY.", Rule = "Pull the ball back for power and to the side to aim. The golden arc shows the real flight up to its first contact. Release to throw. Sink the ball through a cup's opening to clear it; bounce shots count.", Seconds = 90, Target = 400, Unit = "cups cleared", Max = 600, Rules = PongGame.RulesId },
            new QuestInfo { Id = "hotdog", Title = "BBQ hot dog showdown", Place = "Ballpark BBQ", Tag = "THE BUN ALSO RISES", Rule = "A cartoon eating contest! Alternate Bite and Chew. Three bites finish a hot dog. Can you beat the grill master’s five?", Seconds = 25, Target = 600, Unit = "hot dogs", Max = 2100 },
        };

        public static QuestInfo Get(string id) => All.FirstOrDefault(q => q.Id == id);
    }

    [Serializable]
    public class QuestRecord
    {
        public string Id; public int Best; public int Played; public string Rules;
        public int BestShots, BestMs;   // beer pong tie-breaks: shots used and clock (ms) of the best round; 0 = unknown
    }

    /// <summary>Per-game best score and play count. Restore() mirrors restoreQuestRecords: out-of-range or
    /// wrong-rules bests reset to 0, unknown games are dropped, missing games are added.</summary>
    [Serializable]
    public class QuestRecords
    {
        public int Schema = 1;
        public List<QuestRecord> Records = new List<QuestRecord>();

        public QuestRecord Get(string id) => Records.FirstOrDefault(r => r.Id == id);

        public static QuestRecords Restore(QuestRecords raw)
        {
            var clean = new QuestRecords();
            foreach (var q in SideQuests.All)
            {
                var r = raw?.Records?.FirstOrDefault(x => x != null && x.Id == q.Id);
                bool rulesOk = q.Rules == null || r?.Rules == q.Rules;
                bool bestOk = r != null && rulesOk && r.Best >= 0 && r.Best <= q.Max;
                // Beer pong tie-breaks must describe a round that could have been played: at least one shot per cup, no
                // more than ten shots, and a clock between the quickest possible round and the buzzer plus one flight.
                // Anything else (a hand-edited save) drops the whole best rather than leaving an unbeatable record.
                bool tieOk = bestOk && r.Best > 0 && r.BestShots > 0 && r.BestMs > 0;
                if (q.Id == "pong" && bestOk && r.Best > 0)
                {
                    int cups = r.Best / PongGame.PointsPerCup;
                    tieOk = r.Best % PongGame.PointsPerCup == 0 && r.BestShots >= cups && r.BestShots <= PongGame.MaxShots
                        && r.BestMs >= cups * PongGame.MinMsPerCup && r.BestMs <= PongGame.MaxRoundMs;
                    if (!tieOk) bestOk = false;
                }
                clean.Records.Add(new QuestRecord
                {
                    Id = q.Id,
                    Best = bestOk ? r.Best : 0,
                    Played = r != null && r.Played >= 0 ? r.Played : 0,
                    BestShots = bestOk && tieOk ? r.BestShots : 0,
                    BestMs = bestOk && tieOk ? r.BestMs : 0,
                    Rules = q.Rules
                });
            }
            return clean;
        }

        /// <summary>Records a finished hide and seek, fetch or hot dog round exactly once.</summary>
        public bool Record(ArcadeQuest g)
        {
            if (g == null || g.Phase != ArcadePhase.Done || g.Recorded) return false;
            g.Recorded = true;
            if (Get(g.Id) == null) Records = Restore(this).Records;
            var r = Get(g.Id); r.Played++; r.Best = Math.Max(r.Best, Math.Min(g.Score, SideQuests.Get(g.Id).Max));
            return true;
        }

        /// <summary>Records a finished Home Run Derby exactly once (score = 100 per homer, capped at the game's max).</summary>
        public bool Record(DerbyGame g)
        {
            if (g == null || g.Phase != DerbyPhase.Done || g.Recorded) return false;
            g.Recorded = true;
            if (Get("baseball") == null) Records = Restore(this).Records;
            var r = Get("baseball"); r.Played++; r.Best = Math.Max(r.Best, Math.Min(g.Score, SideQuests.Get("baseball").Max));
            return true;
        }

        /// <summary>The stored best beer pong round (cups, shots, ms). Cups 0 when none.</summary>
        public PongRound PongBest()
        {
            var r = Get("pong");
            return r == null ? default : new PongRound { Cups = r.Best / PongGame.PointsPerCup, Shots = r.BestShots, Ms = r.BestMs };
        }

        /// <summary>Records a finished round exactly once. The best round is ranked by cups cleared, then fewer shots,
        /// then less time. Returns true when something changed (caller saves).</summary>
        public bool Record(PongGame g)
        {
            if (g == null || g.Phase != PongPhase.Done || g.Recorded) return false;
            g.Recorded = true;
            if (Get("pong") == null) Records = Restore(this).Records;
            var r = Get("pong"); r.Played++; r.Rules = PongGame.RulesId;
            var round = g.Round;
            g.NewBest = round.Cups > 0 && PongRound.Better(round, PongBest());
            if (g.NewBest) { r.Best = g.Score; r.BestShots = round.Shots; r.BestMs = round.Ms; }
            return true;
        }
    }
}
