using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class AmdDat26112
{
    private const int Header = 12;
    private const string Release = "26.20.29.02-261116a-206168C-AMD-Software-Adrenalin-Edition";

    internal static byte[] Build(byte[] original, int device, int revision)
    {
        var rows = Decode(original);
        rows.Add((device << 8) | revision);
        rows.Add((0x15C8 << 8) | 0xC9);
        byte[] result = new byte[Header + 3 * rows.Count];
        Buffer.BlockCopy(BitConverter.GetBytes(rows.Count), 0, result, 0, 4);
        int offset = Header;
        foreach (int row in rows)
        {
            ushort encoded = checked((ushort)((row >> 8) + offset));
            Buffer.BlockCopy(BitConverter.GetBytes(encoded), 0, result, offset, 2);
            result[offset + 2] = (byte)(row & 255);
            offset += 3;
        }
        ulong hash = PayloadHash(result);
        for (int i = 0; i < 8; i++) result[4 + i] = (byte)(hash >> (56 - i * 8));
        if (!Decode(result).SetEquals(rows))
            throw new InvalidDataException("FINESSE_DAT_ROUNDTRIP_MISMATCH");
        return result;
    }

    private static SortedSet<int> Decode(byte[] bytes)
    {
        if (bytes.Length < Header || !BitConverter.IsLittleEndian)
            throw new InvalidDataException("FINESSE_DAT_HEADER_INVALID");
        int count = BitConverter.ToInt32(bytes, 0);
        if (count < 1 || count > 4000 || bytes.Length != Header + count * 3)
            throw new InvalidDataException("FINESSE_DAT_LENGTH_MISMATCH");
        ulong originalHash = 0;
        for (int i = 4; i < Header; i++) originalHash = (originalHash << 8) | bytes[i];
        if (PayloadHash(bytes) != originalHash) throw new InvalidDataException("FINESSE_DAT_CHECKSUM_MISMATCH");
        var rows = new SortedSet<int>();
        int previous = -1;
        for (int offset = Header; offset < bytes.Length; offset += 3)
        {
            int device = BitConverter.ToUInt16(bytes, offset) - offset;
            int row = (device << 8) | bytes[offset + 2];
            if (device < 0 || row <= previous) throw new InvalidDataException("FINESSE_DAT_RECORD_INVALID");
            rows.Add(row);
            previous = row;
        }
        return rows;
    }

    private static ulong PayloadHash(byte[] bytes)
    {
        byte[] marker = Encoding.ASCII.GetBytes(Release);
        byte[] input = new byte[bytes.Length - Header + marker.Length];
        Buffer.BlockCopy(bytes, Header, input, 0, bytes.Length - Header);
        Buffer.BlockCopy(marker, 0, input, bytes.Length - Header, marker.Length);
        return MetroHash64(input);
    }

    private static ulong RotateRight(ulong value, int bits)
    {
        return (value >> bits) | (value << (64 - bits));
    }

    private const ulong K0 = 0xD6D018F5ul;
    private const ulong K1 = 0xA2AA033Bul;
    private const ulong K2 = 0x62992FC1ul;
    private const ulong K3 = 0x30BC5B29ul;

    /// <summary>MetroHash64 variant used by the frozen 26.9.2 builder.</summary>
    private static ulong MetroHash64(byte[] data)
    {
        unchecked
        {
            int offset = 0;
            int length = data.Length;
            ulong hash = K2 * K0;

            if (length >= 32)
            {
                ulong v0 = hash, v1 = hash, v2 = hash, v3 = hash;
                int end = length - 32;
                while (offset <= end)
                {
                    v0 += BitConverter.ToUInt64(data, offset) * K0;
                    offset += 8;
                    v0 = RotateRight(v0, 29) + v2;

                    v1 += BitConverter.ToUInt64(data, offset) * K1;
                    offset += 8;
                    v1 = RotateRight(v1, 29) + v3;

                    v2 += BitConverter.ToUInt64(data, offset) * K2;
                    offset += 8;
                    v2 = RotateRight(v2, 29) + v0;

                    v3 += BitConverter.ToUInt64(data, offset) * K3;
                    offset += 8;
                    v3 = RotateRight(v3, 29) + v1;
                }
                v2 ^= RotateRight(((v0 + v3) * K0) + v1, 37) * K1;
                v3 ^= RotateRight(((v1 + v2) * K1) + v0, 37) * K0;
                v0 ^= RotateRight(((v0 + v2) * K0) + v3, 37) * K1;
                v1 ^= RotateRight(((v1 + v3) * K1) + v2, 37) * K0;
                hash += v0 ^ v1;
            }

            int remaining = length - offset;
            if (remaining >= 16)
            {
                ulong v0 = hash + BitConverter.ToUInt64(data, offset) * K2;
                offset += 8;
                v0 = RotateRight(v0, 29) * K3;

                ulong v1 = hash + BitConverter.ToUInt64(data, offset) * K2;
                offset += 8;
                v1 = RotateRight(v1, 29) * K3;

                v0 ^= RotateRight(v0 * K0, 21) + v1;
                v1 ^= RotateRight(v1 * K3, 21) + v0;
                hash += v1;
                remaining = length - offset;
            }
            if (remaining >= 8)
            {
                hash += BitConverter.ToUInt64(data, offset) * K3;
                offset += 8;
                hash ^= RotateRight(hash, 55) * K1;
                remaining = length - offset;
            }
            if (remaining >= 4)
            {
                hash += BitConverter.ToUInt32(data, offset) * K3;
                offset += 4;
                hash ^= RotateRight(hash, 26) * K1;
                remaining = length - offset;
            }
            if (remaining >= 2)
            {
                hash += BitConverter.ToUInt16(data, offset) * K3;
                offset += 2;
                hash ^= RotateRight(hash, 48) * K1;
                remaining = length - offset;
            }
            if (remaining >= 1)
            {
                hash += (ulong)data[offset] * K3;
                hash ^= RotateRight(hash, 37) * K1;
            }
            hash ^= RotateRight(hash, 28);
            hash *= K0;
            hash ^= RotateRight(hash, 29);
            return hash;
        }
    }
}
