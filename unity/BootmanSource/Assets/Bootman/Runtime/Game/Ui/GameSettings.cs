using System;

namespace Bootman.Game.Ui
{
    /// <summary>
    /// One place for the player's device settings. These are the same stored switches the mini games already read
    /// (Sfx.Muted, BeerPongSettings.Haptics, BeerPongSettings.ReducedMotion), so a change made on the settings screen
    /// applies to the patrol, Red Door Beer Pong and the Home Run Derby without any further wiring.
    /// </summary>
    public static class GameSettings
    {
        public static event Action Changed;

        public static bool Sound { get => !Sfx.Muted; set { if (Sound == value) return; Sfx.Muted = !value; Changed?.Invoke(); } }
        public static bool Haptics { get => BeerPongSettings.Haptics; set { if (Haptics == value) return; BeerPongSettings.Haptics = value; Changed?.Invoke(); } }
        public static bool ReducedMotion { get => BeerPongSettings.ReducedMotion; set { if (ReducedMotion == value) return; BeerPongSettings.ReducedMotion = value; Changed?.Invoke(); } }
    }
}
