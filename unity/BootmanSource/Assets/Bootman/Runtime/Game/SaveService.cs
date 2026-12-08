using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Device-only local save. Each write goes to a temp file, is checksummed and then replaces the primary copy;
    /// the previous good copy is kept as a recovery file. Malformed, tampered or schema-mismatched data is rejected by
    /// PatrolEngine.Validate and never half-loaded. (Firebase cloud saves plug in behind ISaveStore later.)
    /// </summary>
    public interface ISaveStore { bool TryLoad(out GameState state, out string note); void Save(GameState state); void Delete(); bool Exists { get; } }

    [Serializable] class Envelope { public int schema; public string checksum; public string payload; }

    public sealed class LocalSaveStore : ISaveStore
    {
        readonly string _dir;
        public LocalSaveStore(string dir = null) { _dir = dir ?? Application.persistentDataPath; }
        string Primary => Path.Combine(_dir, "bootman-save.json");
        string Backup => Path.Combine(_dir, "bootman-save.bak.json");
        public bool Exists => File.Exists(Primary) || File.Exists(Backup);

        static string Hash(string s) { using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(s))); }

        public void Save(GameState state)
        {
            var payload = JsonUtility.ToJson(state);
            var env = JsonUtility.ToJson(new Envelope { schema = Rules.SaveSchema, checksum = Hash(payload), payload = payload });
            Directory.CreateDirectory(_dir);
            var tmp = Primary + ".tmp";
            File.WriteAllText(tmp, env);
            if (File.Exists(Primary)) File.Copy(Primary, Backup, true);
            if (File.Exists(Primary)) File.Delete(Primary);
            File.Move(tmp, Primary);
        }

        bool TryRead(string path, out GameState state, out string why)
        {
            state = null; why = null;
            try
            {
                if (!File.Exists(path)) { why = "missing"; return false; }
                var env = JsonUtility.FromJson<Envelope>(File.ReadAllText(path));
                if (env == null || env.payload == null) { why = "unreadable"; return false; }
                if (env.schema != Rules.SaveSchema) { why = "schema " + env.schema; return false; }
                if (Hash(env.payload) != env.checksum) { why = "checksum"; return false; }
                state = JsonUtility.FromJson<GameState>(env.payload);
                why = PatrolEngine.Validate(state);
                return why == null;
            }
            catch (Exception e) { why = e.GetType().Name; return false; }
        }

        public bool TryLoad(out GameState state, out string note)
        {
            if (TryRead(Primary, out state, out var why)) { note = null; return true; }
            if (TryRead(Backup, out state, out var why2)) { note = $"Main save was damaged ({why}); restored the previous copy."; return true; }
            note = File.Exists(Primary) || File.Exists(Backup) ? $"Saved game could not be loaded safely ({why}/{why2}). Starting fresh." : null;
            state = null; return false;
        }

        public void Delete() { if (File.Exists(Primary)) File.Delete(Primary); if (File.Exists(Backup)) File.Delete(Backup); }
    }

    /// <summary>Mini-game records (best score / rounds played), stored apart from the patrol save like the web game's
    /// bootman-sidequests-v1 key. Loaded values pass through QuestRecords.Restore, so tampered bests reset to 0.</summary>
    public sealed class QuestRecordStore
    {
        readonly string _dir;
        public QuestRecordStore(string dir = null) { _dir = dir ?? Application.persistentDataPath; }
        string PathFor => Path.Combine(_dir, SideQuests.RecordKey + ".json");

        public QuestRecords Load()
        {
            try { return QuestRecords.Restore(File.Exists(PathFor) ? JsonUtility.FromJson<QuestRecords>(File.ReadAllText(PathFor)) : null); }
            catch (Exception) { return QuestRecords.Restore(null); }
        }

        public void Save(QuestRecords r)
        {
            Directory.CreateDirectory(_dir);
            var tmp = PathFor + ".tmp"; File.WriteAllText(tmp, JsonUtility.ToJson(r));
            if (File.Exists(PathFor)) File.Delete(PathFor);
            File.Move(tmp, PathFor);
        }
    }
}
