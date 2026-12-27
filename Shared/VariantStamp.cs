namespace CookiesShared
{
    // v1 cosmetic records, ordered by the game's ship inventory index.
    // The index distinguishes stacked duplicates. The other fields prevent a
    // stale record from following an unrelated item into the same slot.
    internal readonly struct VariantStamp
    {
        internal const int Width = 8;
        private readonly int index, type, value, x, y, z;

        internal VariantStamp(int index, int type, int value, int x, int y, int z)
        {
            this.index = index;
            this.type = type;
            this.value = value;
            this.x = x;
            this.y = y;
            this.z = z;
        }

        internal void Write(System.Collections.Generic.List<int> rows, ulong seed)
        {
            rows.Add(index);
            rows.Add(type);
            rows.Add(value);
            rows.Add(x);
            rows.Add(y);
            rows.Add(z);
            rows.Add(unchecked((int)seed));
            rows.Add(unchecked((int)(seed >> 32)));
        }

        internal bool TryRead(int[] rows, ref int cursor, out ulong seed)
        {
            seed = 0;
            if (rows == null || rows.Length % Width != 0 || (uint)cursor > (uint)rows.Length || cursor % Width != 0) return false;
            while (cursor < rows.Length && rows[cursor] < index)
                cursor += Width;
            if (cursor >= rows.Length || rows[cursor] != index) return false;

            int i = cursor;
            cursor += Width;
            if (rows[i + 1] != type || rows[i + 2] != value ||
                rows[i + 3] != x || rows[i + 4] != y || rows[i + 5] != z) return false;
            seed = unchecked((uint)rows[i + 6] | ((ulong)(uint)rows[i + 7] << 32));
            return true;
        }
    }
}
