using System;
using Bootman.Contracts;
using Bootman.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Bootman.Game
{
    /// <summary>Hosts that keep the full beer pong record (cups, then fewer shots, then faster time). A host that only
    /// implements IMiniGameHost still works: the tavern then keeps this record in the same device file itself.</summary>
    public interface IPongRecordHost
    {
        PongRound PongBest { get; }
        int PongPlayed { get; }
        /// <summary>Records a finished round exactly once; true when it is the new personal best.</summary>
        bool RecordPong(PongGame game);
    }

    /// <summary>
    /// IMiniGameHost for running a mini game without the patrol (the standalone RedDoorBeerPong scene, tests, or the
    /// legacy onExit callback). Records live in the device's bootman-sidequests-v1 file, apart from the patrol save.
    /// </summary>
    public sealed class BeerPongLocalHost : IMiniGameHost, IPongRecordHost
    {
        readonly Action _onExit; readonly bool _standalone; readonly QuestRecordStore _store; QuestRecords _records;
        public int Exits { get; private set; }
        public MiniGameResult LastExit { get; private set; }

        public BeerPongLocalHost(Action onExit, bool standalone, string recordsDir = null)
        {
            _onExit = onExit; _standalone = standalone;
            _store = new QuestRecordStore(recordsDir); _records = _store.Load();
        }

        public IPauseService Pause => TimeScalePauseService.Instance;
        public int BestScore(string gameId) => _records.Get(gameId)?.Best ?? 0;
        public int TimesPlayed(string gameId) => _records.Get(gameId)?.Played ?? 0;

        public PongRound PongBest => _records.PongBest();
        public int PongPlayed => TimesPlayed("pong");
        public bool RecordPong(PongGame game)
        {
            if (!_records.Record(game)) return false;
            _store.Save(_records);
            return game.NewBest;
        }

        public bool Record(MiniGameResult result)
        {
            if (result == null || result.Outcome != MiniGameOutcome.Finished) return false;
            var info = SideQuests.Get(result.GameId); if (info == null) return false;
            if (_records.Get(result.GameId) == null) _records = QuestRecords.Restore(_records);
            var r = _records.Get(result.GameId);
            int score = Mathf.Clamp(result.Score, 0, info.Max);
            bool newBest = score > r.Best;
            r.Played++; r.Best = Mathf.Max(r.Best, score); r.Rules = info.Rules;
            _store.Save(_records);
            return newBest;
        }

        public void Exit(MiniGameResult result)
        {
            Exits++; LastExit = result;
            if (_onExit != null) { _onExit(); return; }
            if (_standalone && Application.CanStreamedLevelBeLoaded("FrontLot")) SceneManager.LoadScene("FrontLot");
        }
    }
}
