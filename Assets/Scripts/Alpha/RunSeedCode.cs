using System;
using System.Security.Cryptography;

public static class RunSeedCode
{
    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    public const int Length = 6;
    public const uint Count = 2_176_782_336u;

    public static bool TryParse(string text, out int seed)
    {
        seed = default;
        if (text == null || text.Length != Length) return false;

        uint value = 0;
        foreach (char c in text)
        {
            int digit;
            if (c >= '0' && c <= '9') digit = c - '0';
            else if (c >= 'A' && c <= 'Z') digit = c - 'A' + 10;
            else if (c >= 'a' && c <= 'z') digit = c - 'a' + 10;
            else return false;
            value = value * (uint)Alphabet.Length + (uint)digit;
        }

        // ExpeditionSeed already folds all 32 bits of the signed seed into its layout streams.
        seed = unchecked((int)value);
        return true;
    }

    public static bool TryFormat(int seed, out string code)
    {
        code = null;
        uint value = unchecked((uint)seed);
        if (value >= Count) return false;

        var chars = new char[Length];
        for (int i = chars.Length - 1; i >= 0; i--)
        {
            chars[i] = Alphabet[(int)(value % (uint)Alphabet.Length)];
            value /= (uint)Alphabet.Length;
        }
        code = new string(chars);
        return true;
    }

    public static int Generate()
    {
        using var random = RandomNumberGenerator.Create();
        var bytes = new byte[sizeof(uint)];
        uint value;
        // Rejection sampling gives every code the same chance, including codes above int.MaxValue.
        do
        {
            random.GetBytes(bytes);
            value = BitConverter.ToUInt32(bytes, 0);
        } while (value >= Count);
        return unchecked((int)value);
    }
}
