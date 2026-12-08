using System;
using System.IO;
using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>The player's Home Run Derby personal bests on this device.</summary>
    [Serializable]
    public class DerbyBests
    {
        public string Rules = DerbyGame.RulesId; public int LongestFeet, BestHomeRuns, Derbies;
    }

    /// <summary>
    /// Saves DerbyBests beside the other mini-game records (same folder and JSON style as QuestRecordStore, its own
    /// file). The mini-game host contract only carries a score, so the longest home run lives here. Bests from other
    /// rules versions, or values that cannot be real, are dropped on load.
    /// </summary>
    public sealed class DerbyRecordStore
    {
        public const string Key = "bootman-derby-bests-v1";
        readonly string _dir;
        public DerbyRecordStore(string dir = null) { _dir = dir ?? Application.persistentDataPath; }
        string PathFor => Path.Combine(_dir, Key + ".json");

        public static DerbyBests Clean(DerbyBests raw)
        {
            var b = new DerbyBests();
            if (raw == null || raw.Rules != DerbyGame.RulesId) return b;
            b.LongestFeet = raw.LongestFeet >= 0 && raw.LongestFeet <= 700 ? raw.LongestFeet : 0;
            b.BestHomeRuns = raw.BestHomeRuns >= 0 && raw.BestHomeRuns <= DerbyGame.MaxScore / DerbyGame.PointsPerHomer ? raw.BestHomeRuns : 0;
            b.Derbies = Math.Max(0, raw.Derbies);
            return b;
        }

        public DerbyBests Load()
        {
            try { return Clean(File.Exists(PathFor) ? JsonUtility.FromJson<DerbyBests>(File.ReadAllText(PathFor)) : null); }
            catch (Exception) { return new DerbyBests(); }
        }

        public void Save(DerbyBests b)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                var tmp = PathFor + ".tmp"; File.WriteAllText(tmp, JsonUtility.ToJson(b));
                if (File.Exists(PathFor)) File.Delete(PathFor);
                File.Move(tmp, PathFor);
            }
            catch (Exception e) { Debug.LogWarning("Derby bests not saved: " + e.Message); }
        }
    }
}
