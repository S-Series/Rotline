using System;

// Persist the algorithm, version and IDs together when recording a map seed.
public static class ExpeditionSeed
{
    public const int CurrentLayoutVersion = 1;

    public static ulong Derive(int seed, int version, string domain, string scopeId, string memberId)
    {
        ulong hash = 14695981039346656037UL;
        Add(ref hash, unchecked((uint)seed));
        Add(ref hash, unchecked((uint)version));
        Add(ref hash, domain);
        Add(ref hash, scopeId);
        Add(ref hash, memberId);
        return new ExpeditionRandom(hash).NextUInt64();
    }

    internal static bool IsStableId(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        foreach (char c in value)
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-' && c != '_') return false;
        return true;
    }

    private static void Add(ref ulong hash, uint value)
    {
        for (int offset = 0; offset < 32; offset += 8) AddByte(ref hash, (byte)((value >> offset) & 255));
    }

    private static void Add(ref ulong hash, string value)
    {
        if (value == null) throw new ArgumentNullException(nameof(value));
        Add(ref hash, (uint)value.Length);
        foreach (char c in value)
        {
            AddByte(ref hash, (byte)(c & 255));
            AddByte(ref hash, (byte)(c >> 8));
        }
    }

    private static void AddByte(ref ulong hash, byte value) => hash = unchecked((hash ^ value) * 1099511628211UL);
}

public struct ExpeditionRandom
{
    private ulong state;
    public ExpeditionRandom(ulong seed) => state = seed;

    public ulong NextUInt64()
    {
        unchecked
        {
            state += 0x9e3779b97f4a7c15UL;
            ulong value = state;
            value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
            value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
            return value ^ (value >> 31);
        }
    }

    public int NextIndex(int count)
    {
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        ulong bound = (ulong)count;
        ulong threshold = unchecked(0UL - bound) % bound;
        ulong value;
        do { value = NextUInt64(); } while (value < threshold);
        return (int)(value % bound);
    }
}
