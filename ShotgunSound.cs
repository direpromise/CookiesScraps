using System;
using System.IO;
using BepInEx.Logging;
using UnityEngine;

namespace CookiesScraps
{
    internal static class ShotgunSound
    {
        private static AudioClip effect;

        internal static void Load(ManualLogSource log)
        {
            if (effect) return;
            try
            {
                // The embedded file is a fixed 16-bit PCM WAV with a 44-byte header.
                // Decode it once, never during a shot or when joining a lobby.
                using (var stream = typeof(ShotgunSound).Assembly.GetManifestResourceStream("Pack-a-Punch-layer.wav"))
                {
                    if (stream == null) throw new InvalidDataException("Missing embedded effect.");
                    using (var reader = new BinaryReader(stream))
                    {
                        stream.Position = 20;
                        int format = reader.ReadUInt16();
                        int channels = reader.ReadUInt16();
                        int rate = reader.ReadInt32();
                        stream.Position = 34;
                        if (format != 1 || channels != 2 || rate != 48000 || reader.ReadUInt16() != 16 ||
                            reader.ReadUInt32() != 0x61746164) // data
                            throw new InvalidDataException("Unexpected Pack-a-Punch WAV format.");

                        int bytes = reader.ReadInt32();
                        if (bytes <= 0 || bytes % (channels * 2) != 0 || bytes != stream.Length - stream.Position)
                            throw new InvalidDataException("Incomplete Pack-a-Punch WAV.");
                        var samples = new float[bytes / 2];
                        for (int i = 0; i < samples.Length; ++i)
                            samples[i] = reader.ReadInt16() / 32768f;

                        effect = AudioClip.Create("CookiesScraps/GoldenShot", samples.Length / channels, channels, rate, false);
                        if (!effect || !effect.SetData(samples, 0))
                            throw new InvalidDataException("Could not load Pack-a-Punch audio.");
                    }
                }
            }
            catch (Exception ex)
            {
                Release();
                log.LogWarning("Using original shotgun audio. " + ex.Message);
            }
        }

        // The vanilla shot already runs once on each client, including the shooter.
        internal static void Play(AudioSource source)
        {
            if (!effect || !source || !source.isActiveAndEnabled) return;
            float volume = CookiesScrapsBase.ShotgunLayerVolume.Value;
            if (volume > 0f) source.PlayOneShot(effect, volume);
        }

        internal static void Release()
        {
            if (effect) UnityEngine.Object.Destroy(effect);
            effect = null;
        }
    }
}
