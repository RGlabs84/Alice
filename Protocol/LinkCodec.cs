#nullable enable
using System;
using System.Text;

// ============================================================================================================
// THE ALICE <-> WONDERLAND WIRE CONTRACT - canonical copy lives in ALICE/Protocol/.
//
// Alice (the optional client mod) and Wonderland (the dedicated-server mod) both compile these files, so the
// two halves of the link cannot drift apart: Wonderland.csproj links ..\ALICE\Protocol\*.cs in, Alice.csproj
// owns them. Nothing in this folder may reference a game, Unity or BepInEx type - that is what lets
// tests/LinkTests exercise every message on a plain .NET runtime with no game installed. The game-facing
// edges (ZPackage, ZRoutedRpc, ZDOID) live in each mod, which converts at the boundary.
//
// Keep it .NET Framework 4.7.2 clean (the game's runtime): no Span, no Math.Clamp, no BitConverter.*Bits.
//
// GROUND RULE (the owner, 2026-10-10): Wonderland must behave exactly as it does today WITH OR WITHOUT Alice.
// Alice only complements the server. So nothing in this contract may make the server depend on Alice being
// there:
//   - no Alice, no Hello, or a failed handshake  => today's behaviour, unchanged, nothing logged as an error;
//   - every Alice-only piece of state is ADDITIVE and defaults to today's behaviour (a station nobody has
//     switched is StationFlags.All: fed fuel and ore, exactly as now);
//   - a server with the Alice section switched off never advertises, so a client stays vanilla.
// Alice lets a player SEE or SWITCH what the server already does; it never changes what a vanilla client gets.
// ============================================================================================================
namespace AliceLink
{
    /// <summary>
    /// The only exception the readers throw. Everything that arrives over the wire is hostile input: a
    /// truncated, oversized or garbled message must end in this and nothing else, so one catch at the
    /// dispatcher is enough to keep a bad packet from ever reaching game code.
    /// </summary>
    public sealed class LinkFormatException : Exception
    {
        public LinkFormatException(string message) : base(message) { }
    }

    /// <summary>Hard ceilings the readers enforce, so a forged count or length can never allocate unboundedly.</summary>
    public static class LinkLimits
    {
        /// <summary>Longest string, in UTF-8 bytes.</summary>
        public const int MaxString = 512;

        /// <summary>Largest whole message. Far above anything legitimate (a station list is ~10 KB).</summary>
        public const int MaxPacket = 64 * 1024;

        /// <summary>Most elements in any list a message carries.</summary>
        public const int MaxList = 512;

        /// <summary>Largest single entry in a ParamBag.</summary>
        public const int MaxParamBlob = 32 * 1024;
    }

    /// <summary>A ZDOID without the game types: the session that minted it and its id within that session.</summary>
    public readonly struct ZdoRef : IEquatable<ZdoRef>
    {
        public readonly long User;
        public readonly uint Id;

        public ZdoRef(long user, uint id)
        {
            User = user;
            Id = id;
        }

        public bool IsNone => User == 0L && Id == 0u;

        public bool Equals(ZdoRef other) => User == other.User && Id == other.Id;

        public override bool Equals(object? obj) => obj is ZdoRef other && Equals(other);

        public override int GetHashCode() => unchecked((int)(User ^ (User >> 32)) * 397 ^ (int)Id);

        public override string ToString() => User + ":" + Id;

        public static bool operator ==(ZdoRef a, ZdoRef b) => a.Equals(b);

        public static bool operator !=(ZdoRef a, ZdoRef b) => !a.Equals(b);
    }

    /// <summary>Little-endian writer. Writer-side mistakes (a string that is too long) are bugs and throw ArgumentException.</summary>
    public sealed class LinkWriter
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, false);

        private byte[] _buf;
        private int _len;

        public LinkWriter(int capacity = 128)
        {
            _buf = new byte[Math.Max(16, capacity)];
        }

        public int Length => _len;

        public byte[] ToArray()
        {
            byte[] result = new byte[_len];
            Buffer.BlockCopy(_buf, 0, result, 0, _len);
            return result;
        }

        private void Ensure(int extra)
        {
            if (_len + extra <= _buf.Length)
            {
                return;
            }
            int size = _buf.Length * 2;
            while (size < _len + extra)
            {
                size *= 2;
            }
            Array.Resize(ref _buf, size);
        }

        public LinkWriter U8(byte v)
        {
            Ensure(1);
            _buf[_len++] = v;
            return this;
        }

        public LinkWriter Bool(bool v) => U8(v ? (byte)1 : (byte)0);

        public LinkWriter U16(ushort v)
        {
            Ensure(2);
            _buf[_len++] = (byte)v;
            _buf[_len++] = (byte)(v >> 8);
            return this;
        }

        public LinkWriter U32(uint v)
        {
            Ensure(4);
            _buf[_len++] = (byte)v;
            _buf[_len++] = (byte)(v >> 8);
            _buf[_len++] = (byte)(v >> 16);
            _buf[_len++] = (byte)(v >> 24);
            return this;
        }

        public LinkWriter I32(int v) => U32(unchecked((uint)v));

        public LinkWriter I64(long v)
        {
            Ensure(8);
            ulong u = unchecked((ulong)v);
            for (int i = 0; i < 8; i++)
            {
                _buf[_len++] = (byte)(u >> (8 * i));
            }
            return this;
        }

        public LinkWriter F32(float v)
        {
            byte[] b = BitConverter.GetBytes(v);
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(b);
            }
            Ensure(4);
            Buffer.BlockCopy(b, 0, _buf, _len, 4);
            _len += 4;
            return this;
        }

        public LinkWriter Str(string? s, int maxBytes = LinkLimits.MaxString)
        {
            byte[] b = Utf8.GetBytes(s ?? "");
            if (b.Length > maxBytes || b.Length > ushort.MaxValue)
            {
                throw new ArgumentException("string of " + b.Length + " bytes exceeds the limit of " + maxBytes);
            }
            U16((ushort)b.Length);
            Ensure(b.Length);
            Buffer.BlockCopy(b, 0, _buf, _len, b.Length);
            _len += b.Length;
            return this;
        }

        /// <summary>A length-prefixed (u32) byte blob.</summary>
        public LinkWriter Bytes(byte[] b)
        {
            U32((uint)b.Length);
            Ensure(b.Length);
            Buffer.BlockCopy(b, 0, _buf, _len, b.Length);
            _len += b.Length;
            return this;
        }

        /// <summary>Raw bytes with no length prefix - for appending an already-framed body.</summary>
        public LinkWriter Raw(byte[] b)
        {
            Ensure(b.Length);
            Buffer.BlockCopy(b, 0, _buf, _len, b.Length);
            _len += b.Length;
            return this;
        }

        public LinkWriter Ref(ZdoRef r) => I64(r.User).U32(r.Id);

        public LinkWriter Vec3(float x, float y, float z) => F32(x).F32(y).F32(z);

        /// <summary>A list count, checked against the same ceiling the reader enforces.</summary>
        public LinkWriter Count(int n)
        {
            if (n < 0 || n > LinkLimits.MaxList)
            {
                throw new ArgumentException("list of " + n + " elements exceeds the limit of " + LinkLimits.MaxList);
            }
            return U16((ushort)n);
        }
    }

    /// <summary>Little-endian, bounds-checked reader over a byte array. Every failure is a LinkFormatException.</summary>
    public sealed class LinkReader
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly byte[] _b;
        private readonly int _end;
        private int _p;

        public LinkReader(byte[] data) : this(data, 0, data == null ? 0 : data.Length)
        {
        }

        public LinkReader(byte[] data, int offset, int length)
        {
            if (data == null || offset < 0 || length < 0 || offset + length > data.Length)
            {
                throw new LinkFormatException("bad buffer");
            }
            if (length > LinkLimits.MaxPacket)
            {
                throw new LinkFormatException("message of " + length + " bytes exceeds the limit of " + LinkLimits.MaxPacket);
            }
            _b = data;
            _p = offset;
            _end = offset + length;
        }

        public int Remaining => _end - _p;

        private void Need(int n)
        {
            if (n < 0 || n > _end - _p)
            {
                throw new LinkFormatException("truncated message (need " + n + ", have " + (_end - _p) + ")");
            }
        }

        public byte U8()
        {
            Need(1);
            return _b[_p++];
        }

        public bool Bool() => U8() != 0;

        public ushort U16()
        {
            Need(2);
            ushort v = (ushort)(_b[_p] | (_b[_p + 1] << 8));
            _p += 2;
            return v;
        }

        public uint U32()
        {
            Need(4);
            uint v = (uint)(_b[_p] | (_b[_p + 1] << 8) | (_b[_p + 2] << 16) | (_b[_p + 3] << 24));
            _p += 4;
            return v;
        }

        public int I32() => unchecked((int)U32());

        public long I64()
        {
            Need(8);
            ulong v = 0;
            for (int i = 0; i < 8; i++)
            {
                v |= (ulong)_b[_p + i] << (8 * i);
            }
            _p += 8;
            return unchecked((long)v);
        }

        public float F32()
        {
            Need(4);
            byte[] tmp = new byte[4];
            Buffer.BlockCopy(_b, _p, tmp, 0, 4);
            _p += 4;
            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(tmp);
            }
            return BitConverter.ToSingle(tmp, 0);
        }

        public string Str(int maxBytes = LinkLimits.MaxString)
        {
            int n = U16();
            if (n > maxBytes)
            {
                throw new LinkFormatException("string of " + n + " bytes exceeds the limit of " + maxBytes);
            }
            Need(n);
            try
            {
                string s = StrictUtf8.GetString(_b, _p, n);
                _p += n;
                return s;
            }
            catch (ArgumentException)
            {
                throw new LinkFormatException("string is not valid UTF-8");
            }
        }

        public byte[] Bytes(int maxLen)
        {
            uint n = U32();
            if (n > (uint)maxLen)
            {
                throw new LinkFormatException("blob of " + n + " bytes exceeds the limit of " + maxLen);
            }
            Need((int)n);
            byte[] r = new byte[n];
            Buffer.BlockCopy(_b, _p, r, 0, (int)n);
            _p += (int)n;
            return r;
        }

        public ZdoRef Ref()
        {
            long user = I64();
            uint id = U32();
            return new ZdoRef(user, id);
        }

        public void Vec3(out float x, out float y, out float z)
        {
            x = F32();
            y = F32();
            z = F32();
        }

        /// <summary>A list count, capped. Callers still read that many elements, each bounds-checked.</summary>
        public int Count(int max = LinkLimits.MaxList)
        {
            int n = U16();
            if (n > max)
            {
                throw new LinkFormatException("list of " + n + " elements exceeds the limit of " + max);
            }
            return n;
        }

        /// <summary>Everything not yet read, for passing an opaque body on to an op handler.</summary>
        public byte[] Rest()
        {
            byte[] r = new byte[_end - _p];
            Buffer.BlockCopy(_b, _p, r, 0, r.Length);
            _p = _end;
            return r;
        }
    }
}
