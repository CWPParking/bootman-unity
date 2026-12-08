using Bootman.Domain;
using UnityEngine;

namespace Bootman.Game
{
    /// <summary>
    /// Player settings the tavern respects, kept on the device with the sound switch (Sfx.Muted): haptics, reduced
    /// motion and the difficulty mode. Reduced motion follows the browser/OS preference where Unity exposes none by
    /// staying off until the player turns it on from the ready card.
    /// </summary>
    public static class BeerPongSettings
    {
        const string HapticsKey = "bootman.haptics", MotionKey = "bootman.reduceMotion", ProKey = "bootman.pong.pro";

        public static bool Haptics
        {
            get => PlayerPrefs.GetInt(HapticsKey, 1) == 1;
            set { PlayerPrefs.SetInt(HapticsKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static bool ReducedMotion
        {
            get => PlayerPrefs.GetInt(MotionKey, 0) == 1;
            set { PlayerPrefs.SetInt(MotionKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static bool ProMode
        {
            get => PlayerPrefs.GetInt(ProKey, 0) == 1;
            set { PlayerPrefs.SetInt(ProKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static PongTuning Tuning() => ProMode ? PongTuning.Pro() : PongTuning.Standard();

        /// <summary>Number of buzzes requested this session (tests); the device only vibrates on phones and tablets.</summary>
        public static int Buzzes { get; private set; }

        public static void Buzz()
        {
            if (!Haptics) return;
            Buzzes++;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            Handheld.Vibrate();
#endif
        }
    }
}
