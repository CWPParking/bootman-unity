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
            new QuestInfo { Id = "pong", Title = "Red Door Beer Pong", Place = "Red Door Tavern", Tag = "LINE IT UP. LET IT FLY.", Rule = "Pull the ball back to aim. The dotted curve and landing marker estimate the shot. Release to throw and clear six cups. You can also adjust your aim with the controls and tap THROW.", Seconds = 90, Target = 400, Unit = "cups cleared", Max = 600, Rules = PongGame.RulesId },
            new QuestInfo { Id = "hotdog", Title = "BBQ hot dog showdown", Place = "Ballpark BBQ", Tag = "THE BUN ALSO RISES", Rule = "A cartoon eating contest! Alternate Bite and Chew. Three bites finish a hot dog. Can you beat the grill master’s five?", Seconds = 25, Target = 600, Unit = "hot dogs", Max = 2100 },
        };

        public static QuestInfo Get(string id) => All.FirstOrDefault(q => q.Id == id);
    }

    [Serializable]
    public class QuestRecord
    {
        public string Id; public int Best; public int Played; public string Rules;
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
                clean.Records.Add(new QuestRecord
                {
                    Id = q.Id,
                    Best = r != null && rulesOk && r.Best >= 0 && r.Best <= q.Max ? r.Best : 0,
                    Played = r != null && r.Played >= 0 ? r.Played : 0,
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

        /// <summary>Records a finished round exactly once. Returns true when something changed (caller saves).</summary>
        public bool Record(PongGame g)
        {
            if (g == null || g.Phase != PongPhase.Done || g.Recorded) return false;
            g.Recorded = true;
            if (Get("pong") == null) Records = Restore(this).Records;
            var r = Get("pong"); r.Played++; r.Best = Math.Max(r.Best, g.Score);
            return true;
        }
    }
}
