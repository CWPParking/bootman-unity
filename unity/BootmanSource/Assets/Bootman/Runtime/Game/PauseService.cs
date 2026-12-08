using System;
using System.Collections.Generic;
using Bootman.Contracts;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>IPauseService over Time.timeScale. Patrol code only uses scaled time, so timeScale 0 freezes the shift
    /// clock, removal calls, arrivals and install/removal animations. Mini games run on unscaled time.</summary>
    public sealed class TimeScalePauseService : IPauseService
    {
        public static readonly TimeScalePauseService Instance = new TimeScalePauseService();
        readonly HashSet<Token> _held = new HashSet<Token>();
        float _before = 1;
        public bool IsPaused => _held.Count > 0;
        public event Action<bool> PausedChanged;

        sealed class Token : IDisposable
        {
            readonly TimeScalePauseService _owner; public readonly string Reason;
            public Token(TimeScalePauseService o, string r) { _owner = o; Reason = r; }
            public void Dispose() => _owner.Release(this);
        }

        public IDisposable Pause(string reason)
        {
            var t = new Token(this, reason);
            if (_held.Count == 0) { _before = Time.timeScale > 0 ? Time.timeScale : 1; Time.timeScale = 0; _held.Add(t); PausedChanged?.Invoke(true); }
            else _held.Add(t);
            return t;
        }

        void Release(Token t)
        {
            if (!_held.Remove(t) || _held.Count > 0) return;
            Time.timeScale = _before; PausedChanged?.Invoke(false);
        }

        /// <summary>Clears every hold (scene teardown / tests).</summary>
        public void ResetAll() { if (_held.Count == 0) return; _held.Clear(); Time.timeScale = 1; PausedChanged?.Invoke(false); }
    }
}
