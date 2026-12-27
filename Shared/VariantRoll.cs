namespace CookiesShared
{
    // Same inputs on every client. Avoid Unity's gameplay RNG and runtime-specific string hashes.
    internal static class VariantRoll
    {
        internal static int Pick(int seed, ulong objectId, string sound, uint occurrence, int totalWeight) =>
            Pick(seed, objectId, Hash(sound), occurrence, totalWeight);

        internal static ulong Hash(string sound)
        {
            unchecked
            {
                ulong key = 14695981039346656037UL;
                foreach (char c in sound)
                    key = (key ^ c) * 1099511628211UL;

                return key;
            }
        }

        internal static int Pick(int seed, ulong objectId, ulong key, uint occurrence, int totalWeight)
        {
            unchecked
            {
                ulong round = ((ulong)(uint)seed << 32) | occurrence;
                return (int)(Mix(Mix(key ^ objectId) ^ round) % (uint)totalWeight);
            }
        }

        internal static ulong StableId(int type) =>
            unchecked((uint)type * 0x9e3779b97f4a7c15UL);

        // Cap the host adjustment before the game's normal buying-rate calculation.
        internal static int SaleAmount(int value, int multiplier)
        {
            if (value <= 0 || multiplier <= 1) return value;
            return (int)System.Math.Min(int.MaxValue, (long)value * System.Math.Min(20, multiplier));
        }

        // SplitMix64 finalizer spreads consecutive object IDs and play counts across the distribution.
        private static ulong Mix(ulong x)
        {
            unchecked
            {
                x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
                x = (x ^ (x >> 27)) * 0x94d049bb133111ebUL;
                return x ^ (x >> 31);
            }
        }
    }
}
