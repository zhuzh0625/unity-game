using System;
using UnityEngine;

namespace Galleon
{
    internal static class NavalSettings
    {
        const string Effects = "EffectsPercent", Voices = "VoicesPercent", Friendly = "FriendlyFire";
        static string prefix = "Galleon.Settings.";
        internal static event Action VolumeChanged;

        internal static int EffectsPercent
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(prefix + Effects, 100), 0, 100);
            set => SetVolume(Effects, value);
        }

        internal static int VoicesPercent
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(prefix + Voices, 100), 0, 100);
            set => SetVolume(Voices, value);
        }

        internal static bool FriendlyFire
        {
            get => PlayerPrefs.GetInt(prefix + Friendly, 1) != 0;
            set => PlayerPrefs.SetInt(prefix + Friendly, value ? 1 : 0);
        }

        internal static bool IsProtected(bool? attackerPirate, NavalShip target) =>
            attackerPirate.HasValue && target && target.IsPirate == attackerPirate.Value && !FriendlyFire;

        static void SetVolume(string key, int value)
        {
            PlayerPrefs.SetInt(prefix + key, Mathf.Clamp(value, 0, 100));
            VolumeChanged?.Invoke();
        }

        // The acceptance player exercises the same PlayerPrefs backend in its own namespace.
        internal sealed class IsolatedPreferences : IDisposable
        {
            readonly string originalPrefix = prefix;

            internal IsolatedPreferences()
            {
                prefix = "Galleon.Test." + Guid.NewGuid().ToString("N") + ".";
                VolumeChanged?.Invoke();
            }

            public void Dispose()
            {
                PlayerPrefs.DeleteKey(prefix + Effects);
                PlayerPrefs.DeleteKey(prefix + Voices);
                PlayerPrefs.DeleteKey(prefix + Friendly);
                PlayerPrefs.Save();
                prefix = originalPrefix;
                VolumeChanged?.Invoke();
            }
        }
    }
}
