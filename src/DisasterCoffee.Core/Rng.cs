using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace DisasterCoffee.Core;

/// <summary>xoshiro256**. 런타임 버전과 무관하게 같은 시드면 같은 수열을 보장한다.</summary>
public sealed class Rng
{
    ulong a, b, c, d;

    /// <summary>용도(label)별로 독립된 난수 스트림을 만든다. 재난/동점/부활/AI가 서로 영향을 주지 않는다.</summary>
    public Rng(byte[] seed, string label)
    {
        var h = HMACSHA256.HashData(seed, Encoding.UTF8.GetBytes(label));
        a = BinaryPrimitives.ReadUInt64LittleEndian(h);
        b = BinaryPrimitives.ReadUInt64LittleEndian(h.AsSpan(8));
        c = BinaryPrimitives.ReadUInt64LittleEndian(h.AsSpan(16));
        d = BinaryPrimitives.ReadUInt64LittleEndian(h.AsSpan(24));
    }

    public ulong NextUInt64()
    {
        var r = BitOperations.RotateLeft(b * 5, 7) * 9;
        var t = b << 17;
        c ^= a; d ^= b; b ^= c; a ^= d; c ^= t;
        d = BitOperations.RotateLeft(d, 45);
        return r;
    }

    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));
    public double Range(double min, double max) => min + (max - min) * NextDouble();

    /// <summary>[0, n) 균등 정수. 거부 표본 추출로 나머지 편향을 없앤다.</summary>
    public int Next(int n)
    {
        var limit = ulong.MaxValue - ulong.MaxValue % (ulong)n;
        ulong v;
        do v = NextUInt64(); while (v >= limit);
        return (int)(v % (ulong)n);
    }

    public void Shuffle<T>(IList<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
