using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace KartRiderChallengerTool.Core
{
    public class LpkException : Exception
    {
        public LpkException(string message) : base(message) { }
    }

    public class LpkRecord
    {
        public string Path;
        public uint Flags;
        public uint Blocks;
        public uint Dsize;
        public uint Csize;
        public string Md5;
        public byte[] Md5Raw;
        public uint TagLow;
        public uint TagHigh;
        public uint Csum;
        public uint Extra;
        public uint Sections;
    }

    public sealed class LpkMetadata
    {
        public uint HeaderChecksum;
        public int RawLength;
        public long DataBegin;
        public string SourcePath;
        public string Mixing = LpkV4.DEFAULT_MIXING;
        public byte[] Head = Array.Empty<byte>();
        public byte[] Mark = Array.Empty<byte>();
        public byte[] Mid = Array.Empty<byte>();
        public byte[] FileTail = Array.Empty<byte>();
        public List<LpkRecord> Records = new List<LpkRecord>();
        public int ReusedCount;
    }

    public class LpkIndex
    {
        public string FileName;
        public int FileCount;
        public uint HeaderChecksum;
        public long DataBegin;
        public string Mixing = LpkV4.DEFAULT_MIXING;
        public List<LpkRecord> Records = new List<LpkRecord>();
    }

    /// <summary>
    /// KartRider P3563 LPK v4 解码 / 提取 / 无损重打包引擎（纯 .NET Framework 4.8，零外部依赖）。
    /// </summary>
    public static class LpkV4
    {
        public const string DEFAULT_MIXING = "NhucnUGGZIHvxdga";

        private static readonly byte[] MASK =
        {
            0x7b, 0x2f, 0x35, 0x48, 0x43, 0x95, 0x02, 0xb9,
            0xae, 0x91, 0xa6, 0xe1, 0xd8, 0xd6, 0x24, 0xb4,
            0x33, 0x10, 0x1d, 0x3d, 0xc1, 0xbb, 0xc6, 0xf4,
            0xa5, 0xfe, 0xb3, 0x69, 0x6b, 0x56, 0xe4, 0x75
        };

        private sealed class ChaCha20
        {
            private const int ROUNDS = 10;
            private readonly uint[] _state = new uint[16];
            private readonly uint[] _working = new uint[16];
            private readonly byte[] _stream = new byte[64];
            private ulong _counter;

            public ChaCha20(byte[] key, ulong counter, byte[] nonce8)
            {
                _state[0] = 0x61707865u;
                _state[1] = 0x3320646eu;
                _state[2] = 0x79622d32u;
                _state[3] = 0x6b206574u;
                for (int i = 0; i < 8; i++)
                    _state[4 + i] = BitConverter.ToUInt32(key, i * 4);
                _counter = counter;
                _state[14] = BitConverter.ToUInt32(nonce8, 0);
                _state[15] = BitConverter.ToUInt32(nonce8, 4);
            }

            public void SetCounter(ulong counter) => _counter = counter;

            public void Process(byte[] input, int inOff, int len, byte[] output, int outOff)
            {
                byte[] ks = _stream;
                int pos = 0;
                while (pos < len)
                {
                    _state[12] = (uint)(_counter & 0xFFFFFFFFu);
                    _state[13] = (uint)(_counter >> 32);
                    Array.Copy(_state, _working, 16);
                    for (int r = 0; r < ROUNDS; r++)
                    {
                        QuarterRound(0, 4, 8, 12);
                        QuarterRound(1, 5, 9, 13);
                        QuarterRound(2, 6, 10, 14);
                        QuarterRound(3, 7, 11, 15);
                        QuarterRound(0, 5, 10, 15);
                        QuarterRound(1, 6, 11, 12);
                        QuarterRound(2, 7, 8, 13);
                        QuarterRound(3, 4, 9, 14);
                    }
                    for (int i = 0; i < 16; i++)
                    {
                        uint val = _working[i] + _state[i];
                        ks[i * 4] = (byte)val;
                        ks[i * 4 + 1] = (byte)(val >> 8);
                        ks[i * 4 + 2] = (byte)(val >> 16);
                        ks[i * 4 + 3] = (byte)(val >> 24);
                    }
                    int n = Math.Min(64, len - pos);
                    for (int i = 0; i < n; i++)
                        output[outOff + pos + i] = (byte)(input[inOff + pos + i] ^ ks[i]);
                    pos += 64;
                    _counter++;
                }
            }

            private void QuarterRound(int a, int b, int c, int d)
            {
                uint[] x = _working;
                x[a] += x[b]; x[d] ^= x[a]; x[d] = Rotl(x[d], 16);
                x[c] += x[d]; x[b] ^= x[c]; x[b] = Rotl(x[b], 12);
                x[a] += x[b]; x[d] ^= x[a]; x[d] = Rotl(x[d], 8);
                x[c] += x[d]; x[b] ^= x[c]; x[b] = Rotl(x[b], 7);
            }

            private static uint Rotl(uint v, int n) => (v << n) | (v >> (32 - n));
        }

        private sealed class NativeReadStream
        {
            private const int WindowSize = 1 << 18;
            private readonly Stream _stream;
            private readonly ChaCha20 _chacha;
            private readonly byte[] _scratch4 = new byte[4];
            private long _rawPosition;
            private long _position;
            private ulong _counter;

            private byte[] _window = Array.Empty<byte>();
            private long _windowStart;
            private int _windowLength;
            private int _blockStart;
            private int _blockEnd;
            private byte[] _stringBuffer = new byte[512];

            public NativeReadStream(Stream stream, byte[] key, long start)
            {
                _stream = stream;
                _rawPosition = start;
                _chacha = new ChaCha20(key, 0, new byte[8]);
            }

            public long RawPosition => _rawPosition;

            public byte[] Read(int size)
            {
                if (!(0 < size && size <= (1 << 20)))
                    throw new LpkException("bad read size: " + size);
                byte[] output = new byte[size];
                ReadInto(output, 0, size);
                return output;
            }

            public void ReadInto(byte[] dst, int offset, int size)
            {
                if (!(0 < size && size <= (1 << 20)))
                    throw new LpkException("bad read size: " + size);
                int requested = size;
                while (size > 0)
                {
                    if (_blockStart >= _blockEnd)
                        LoadBlock(size);
                    int take = Math.Min(size, _blockEnd - _blockStart);
                    Buffer.BlockCopy(_window, _blockStart, dst, offset, take);
                    _blockStart += take;
                    offset += take;
                    size -= take;
                }
                _position += requested;
                if (_blockStart >= _blockEnd)
                    _counter = 0;
            }

            public string ReadUnicodeString(int charCount)
            {
                if (charCount <= 0) return string.Empty;
                int byteCount = charCount * 2;
                if (_stringBuffer.Length < byteCount) _stringBuffer = new byte[byteCount];
                ReadInto(_stringBuffer, 0, byteCount);
                return Encoding.Unicode.GetString(_stringBuffer, 0, byteCount);
            }

            public uint U32()
            {
                ReadInto(_scratch4, 0, 4);
                return BitConverter.ToUInt32(_scratch4, 0);
            }

            private void LoadBlock(int minSize)
            {
                int length = ((minSize + 63) / 64) * 64;
                if (_windowLength < length
                    || _rawPosition < _windowStart
                    || _rawPosition + length > _windowStart + _windowLength)
                    FillWindow(length);

                int offset = (int)(_rawPosition - _windowStart);
                _chacha.SetCounter(_counter);
                _chacha.Process(_window, offset, length, _window, offset);
                _blockStart = offset;
                _blockEnd = offset + length;
                _counter += (ulong)(length / 64);
                _rawPosition += length;
            }

            private void FillWindow(int minLength)
            {
                long available = _stream.Length - _rawPosition;
                if (available < minLength)
                    throw new LpkException("unexpected EOF");
                int want = (int)Math.Min(Math.Max(minLength, WindowSize), available);
                if (_window.Length < want)
                    _window = new byte[want];
                _stream.Seek(_rawPosition, SeekOrigin.Begin);
                ReadExact(_stream, _window, want);
                _windowStart = _rawPosition;
                _windowLength = want;
            }
        }

        public static LpkIndex Decode(Stream stream, string fileName, string mixing = null)
        {
            long fileLength = stream.Length;
            string name = fileName.ToLowerInvariant();
            int nameSum = 0;
            foreach (char c in name)
                nameSum += (int)c;
            int h = nameSum % 312 + 30;

            if (h + 5 > fileLength)
                throw new LpkException("empty file");

            stream.Seek(0, SeekOrigin.Begin);
            byte[] head = new byte[h];
            ReadExact(stream, head, head.Length);
            byte[] b5 = new byte[5];
            ReadExact(stream, b5, b5.Length);

            sbyte firstByteSigned = (sbyte)head[0];
            if (((b5[0] ^ (byte)(firstByteSigned >> 1)) & 0xFF) != 4)
                throw new LpkException("Invalid LPK data (header tag mismatch)");

            uint rawLength = BitConverter.ToUInt32(b5, 1) ^ (uint)(firstByteSigned >> 1);
            if (!(rawLength > 0 && rawLength <= 1024))
                throw new LpkException("Invalid LPK data (rawLength=" + rawLength + ")");

            int headerEnd = h + 5 + 2 * (int)rawLength;
            byte[] mid = new byte[2 * (int)rawLength];
            ReadExact(stream, mid, mid.Length);

            if (string.IsNullOrEmpty(mixing))
                mixing = DeriveMixing(head, b5, mid);

            string text = name + mixing;

            byte[] headerKey = new byte[32];
            for (int i = 0; i < 32; i++)
                headerKey[i] = (byte)(((text[i % text.Length] + i) & 0xFF) ^ MASK[i]);

            var header = new NativeReadStream(stream, headerKey, headerEnd);
            uint checksum = header.U32();
            uint count = header.U32();
            if (!(count > 0 && count < 100000))
                throw new LpkException("Invalid LPK data (count=" + count + ")");

            int start = headerEnd + 8 + ((nameSum * 3) % 212) + 64;

            byte[] key = new byte[32];
            for (int i = 0; i < 32; i++)
            {
                int idx = text.Length - 1 - (i % text.Length);
                key[i] = (byte)((((int)text[idx] * (2 + i % 3)) + i) & 0xFF ^ MASK[i]);
            }

            var table = new NativeReadStream(stream, key, start);
            var records = new List<LpkRecord>((int)count);
            for (int n = 0; n < count; n++)
            {
                uint plen = table.U32();
                if (!(plen > 0 && plen <= 4096))
                    throw new LpkException("Invalid LPK data (plen=" + plen + ")");
                string path = table.ReadUnicodeString((int)plen);

                uint csum = table.U32();
                uint flags = table.U32();
                uint blocks = table.U32();
                uint dsize = table.U32();
                uint csize = table.U32();
                uint extra = table.U32();
                uint sections = table.U32();

                if (!(flags == 6 || flags == 7))
                    throw new LpkException("Unsupported flags: " + flags);
                if (sections != 0)
                    throw new LpkException("Unsupported sections: " + sections);

                byte[] digest = table.Read(16);
                uint tagLow = table.U32();
                uint tagHigh = table.U32();

                int sumDigest = 0;
                foreach (byte b in digest)
                    sumDigest += b;
                uint expectedCsum = (flags + blocks + dsize + csize + (uint)sumDigest) & 0xFFFFFFFFu;
                if (csum != expectedCsum)
                    throw new LpkException("Checksum mismatch for " + path);

                records.Add(new LpkRecord
                {
                    Path = path,
                    Flags = flags,
                    Blocks = blocks,
                    Dsize = dsize,
                    Csize = csize,
                    Md5 = ToHex(digest),
                    Md5Raw = digest,
                    TagLow = tagLow,
                    TagHigh = tagHigh,
                    Csum = csum,
                    Extra = extra,
                    Sections = sections
                });
            }

            long dataBegin = ((table.RawPosition + 1023) / 1024) * 1024;
            foreach (var r in records)
            {
                if (dataBegin + (long)r.Blocks * 1024 + r.Csize > fileLength)
                    throw new LpkException("Invalid LPK data (data overflow) for " + r.Path);
            }

            return new LpkIndex
            {
                FileName = name,
                FileCount = (int)count,
                HeaderChecksum = checksum,
                DataBegin = dataBegin,
                Mixing = mixing,
                Records = records
            };
        }

        public static byte[] Extract(Stream stream, LpkRecord record, long dataBegin, int[] digits, byte[] nonce16)
        {
            if (!(record.Flags == 6 || record.Flags == 7))
                throw new LpkException("Invalid LPK data (flags)");
            if (record.Dsize > int.MaxValue)
                throw new LpkException("declared size too large for " + record.Path);

            long start = dataBegin + (long)record.Blocks * 1024;
            if (start + record.Csize > stream.Length)
                throw new LpkException("Invalid LPK data (data overflow) for " + record.Path);

            stream.Seek(start, SeekOrigin.Begin);
            byte[] stored = new byte[record.Csize];
            ReadExact(stream, stored, (int)record.Csize);

            int length = Math.Min(1024, stored.Length);
            ulong counter = BitConverter.ToUInt64(nonce16, 0);
            byte[] nonce64 = new byte[8];
            Array.Copy(nonce16, 8, nonce64, 0, 8);

            byte[] key = ComputeExtractKey(record, digits);
            new ChaCha20(key, counter, nonce64).Process(stored, 0, length, stored, 0);

            byte[] output;
            if ((record.Flags & 1) != 0)
            {
                output = ZlibInflate(stored, (int)record.Dsize);
            }
            else
            {
                int expected = (record.Dsize <= 1024)
                    ? ((int)record.Dsize + 63) / 64 * 64
                    : (int)record.Dsize;
                if (stored.Length != expected)
                    throw new LpkException("unexpected uncompressed storage length for " + record.Path);
                if (stored.Length == record.Dsize)
                {
                    output = stored;
                }
                else
                {
                    output = new byte[record.Dsize];
                    Array.Copy(stored, 0, output, 0, (int)record.Dsize);
                }
            }

            if (output.Length != record.Dsize)
                throw new LpkException("decoded size mismatch for " + record.Path);
            CheckMd5(output, record);
            return output;
        }

        private static byte[] ComputeExtractKey(LpkRecord record, int[] digits)
        {
            byte[] md5 = record.Md5Raw ?? FromHex(record.Md5);
            byte[] pathUtf16 = Encoding.Unicode.GetBytes(record.Path);
            ushort[] units = new ushort[pathUtf16.Length / 2];
            Buffer.BlockCopy(pathUtf16, 0, units, 0, pathUtf16.Length);

            byte[] key = new byte[32];
            for (int i = 0; i < 32; i++)
            {
                int idx = (digits[(i + 2) % digits.Length] + i) & 15;
                int value = ((digits[(i + 1) % digits.Length] + i) % 5) + md5[idx] + (digits[i % digits.Length] & 1);
                int ki = (((value & 0xFF) * (units[i % units.Length] & 0xFF)) + i) & 0xFF;
                key[i] = (byte)(ki ^ MASK[i]);
            }
            return key;
        }

        public static void Parameters(string mixing, out int[] digits, out byte[] nonce16)
        {
            uint value = 2166136261u;
            foreach (char c in mixing)
                value = (value ^ (uint)c) * 16777619u & 0xFFFFFFFFu;

            byte[] source = new byte[12];
            WriteLE(source, 0, value);
            WriteLE(source, 4, value >> 1);
            WriteLE(source, 8, (value >> 1) ^ 108u);

            byte[] mask = new byte[12];
            for (int i = 0; i < 12; i++)
            {
                int m = ((17 * i) ^ (8 * i)) + ((i >> 2) ^ (90 + 43 * i)) - (i % 11);
                mask[i] = (byte)(m & 0xFF);
            }

            byte[] nonce12 = new byte[12];
            for (int i = 0; i < 12; i++)
                nonce12[i] = (byte)(source[i] ^ mask[i]);

            string s = value.ToString();
            digits = new int[s.Length];
            for (int i = 0; i < s.Length; i++)
                digits[i] = s[i] - '0';

            nonce16 = new byte[16];
            Array.Copy(nonce12, 8, nonce16, 0, 4);
            Array.Copy(nonce12, 0, nonce16, 8, 8);
        }

        public sealed class LpkEntry
        {
            public string Path;
            public byte[] Data;
            public string SourcePath;

            internal byte[] Load()
            {
                if (Data != null) return Data;
                if (!string.IsNullOrEmpty(SourcePath)) return File.ReadAllBytes(SourcePath);
                return Array.Empty<byte>();
            }
        }

        private const byte HEAD_TAG_BYTE = 0xA7;
        private const byte HEAD_MARK_BYTE = 0xD7;
        private const int HEAD_RAW_LENGTH = 16;
        private const uint HEAD_LENGTH_MASK = 0xFFFFFFD3u;
        private const int ZLIB_MIN_SAVING_PERCENT = 10;

        private static bool ZlibWorthIt(int dsize, int csize)
        {
            return (long)csize * 100 <= (long)dsize * (100 - ZLIB_MIN_SAVING_PERCENT);
        }

        public static void Encode(string outputPath, IList<LpkEntry> entries, LpkMetadata metadata = null, string mixing = null)
        {
            if (entries == null)
                throw new ArgumentNullException(nameof(entries));

            string fileName = Path.GetFileName(outputPath);
            if (string.IsNullOrEmpty(fileName))
                throw new LpkException("输出路径无效: " + outputPath);

            string name = fileName.ToLowerInvariant();
            int nameSum = 0;
            foreach (char c in name)
                nameSum += c;

            if (string.IsNullOrEmpty(mixing))
                mixing = metadata != null && !string.IsNullOrEmpty(metadata.Mixing)
                    ? metadata.Mixing
                    : DEFAULT_MIXING;

            string text = name + mixing;
            Parameters(mixing, out int[] digits, out byte[] nonce16);

            var metaRecords = new Dictionary<string, LpkRecord>(StringComparer.Ordinal);
            if (metadata != null)
            {
                metadata.ReusedCount = 0;
                foreach (LpkRecord record in metadata.Records)
                    metaRecords[record.Path] = record;
                if (metaRecords.Count > 0)
                    entries = ReorderByMetadata(entries, metadata);
            }

            long tableLength = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                LpkEntry entry = entries[i];
                if (entry == null || string.IsNullOrEmpty(entry.Path))
                    throw new LpkException("记录路径不能为空");
                int plen = Encoding.Unicode.GetByteCount(entry.Path) / 2;
                if (plen <= 0 || plen > 4096)
                    throw new LpkException("记录路径长度非法: " + entry.Path);
                tableLength += 4 + (long)plen * 2 + 4 * 7 + 16 + 8;
            }

            int h = nameSum % 312 + 30;
            int rawLength = metadata != null && metadata.RawLength > 0 ? metadata.RawLength : HEAD_RAW_LENGTH;
            int headerEnd = h + 5 + 2 * rawLength;
            long tableStart = headerEnd + 8 + ((nameSum * 3) % 212) + 64;
            long tablePaddedEnd = tableStart + ((tableLength + 63) / 64) * 64;
            long dataBegin = ((tablePaddedEnd + 1023) / 1024) * 1024;

            var records = new List<LpkRecord>(entries.Count);
            var csumList = new List<uint>(entries.Count);
            var tagList = new List<byte[]>(entries.Count);
            var junk = new FillRandom(nameSum);
            long blocks = 0;
            long dataEnd = dataBegin;

            FileStream template = null;
            if (metadata != null && !string.IsNullOrEmpty(metadata.SourcePath) && File.Exists(metadata.SourcePath))
                template = new FileStream(metadata.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);

            string tempPath = outputPath + ".tmp";
            bool committed = false;
            try
            {
                using (var md5 = MD5.Create())
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    byte[] head = BuildRegion(metadata != null ? metadata.Head : null, h, junk, HEAD_TAG_BYTE);
                    fs.Write(head, 0, head.Length);

                    byte[] mark = new byte[5];
                    if (metadata != null && metadata.Mark.Length == 5)
                        mark = (byte[])metadata.Mark.Clone();
                    else
                    {
                        mark[0] = HEAD_MARK_BYTE;
                        WriteLE(mark, 1, (uint)rawLength ^ HEAD_LENGTH_MASK);
                    }
                    fs.Write(mark, 0, mark.Length);

                    byte[] mid = (metadata != null && metadata.Mid.Length == 2 * rawLength)
                        ? (byte[])metadata.Mid.Clone()
                        : BuildMid(head, rawLength, mixing);
                    fs.Write(mid, 0, mid.Length);

                    long headerStart = fs.Position;
                    long gapLength = tableStart - headerStart;
                    if (template != null && headerStart + gapLength <= template.Length)
                    {
                        byte[] gap = ReadBytes(template, headerStart, (int)gapLength);
                        fs.Write(gap, 0, gap.Length);
                    }
                    else
                    {
                        WriteJunk(fs, gapLength, junk);
                    }

                    if (template != null && template.Length > tablePaddedEnd)
                    {
                        long remain = template.Length - tablePaddedEnd;
                        byte[] buffer = new byte[1 << 20];
                        template.Seek(tablePaddedEnd, SeekOrigin.Begin);
                        fs.Seek(tablePaddedEnd, SeekOrigin.Begin);
                        while (remain > 0)
                        {
                            int want = (int)Math.Min(buffer.Length, remain);
                            int got = template.Read(buffer, 0, want);
                            if (got <= 0) break;
                            fs.Write(buffer, 0, got);
                            remain -= got;
                        }
                    }

                    for (int i = 0; i < entries.Count; i++)
                    {
                        byte[] data = entries[i].Load();
                        metaRecords.TryGetValue(entries[i].Path, out LpkRecord source);
                        byte[] hashBytes = md5.ComputeHash(data);
                        string md5Hex = ToHex(hashBytes);

                        uint flags;
                        byte[] reused = null;
                        byte[] stored = null;

                        if (template != null && source != null && source.Dsize == data.Length
                            && string.Equals(source.Md5, md5Hex, StringComparison.Ordinal))
                        {
                            flags = source.Flags;
                            reused = ReadBytes(template, metadata.DataBegin + (long)source.Blocks * 1024, (int)source.Csize);
                            metadata.ReusedCount++;
                        }
                        else
                        {
                            byte[] compressed = ZlibDeflate(data);
                            if (ZlibWorthIt(data.Length, compressed.Length))
                            {
                                flags = 7;
                                stored = compressed.Length <= 1024 ? PadTo64(compressed) : compressed;
                            }
                            else
                            {
                                flags = 6;
                                stored = data.Length <= 1024 ? PadTo64(data) : data;
                            }
                        }

                        var record = new LpkRecord
                        {
                            Path = entries[i].Path,
                            Flags = flags,
                            Blocks = (uint)blocks,
                            Dsize = (uint)data.Length,
                            Csize = (uint)(reused != null ? reused.Length : stored.Length),
                            Md5 = md5Hex,
                            Md5Raw = hashBytes
                        };

                        uint sumDigest = 0;
                        foreach (byte b in hashBytes)
                            sumDigest += b;
                        uint csum = (record.Flags + record.Blocks + record.Dsize + record.Csize + sumDigest) & 0xFFFFFFFFu;

                        fs.Seek(dataBegin + (long)record.Blocks * 1024, SeekOrigin.Begin);
                        byte[] encrypted = reused ?? EncryptStored(record, stored, digits, nonce16);
                        fs.Write(encrypted, 0, encrypted.Length);

                        record.TagLow = Adler0(data);
                        record.TagHigh = reused != null ? source.TagHigh : Adler0(encrypted);
                        tagList.Add(CombineTag(record.TagLow, record.TagHigh));

                        records.Add(record);
                        csumList.Add(csum);

                        dataEnd = dataBegin + (long)record.Blocks * 1024 + record.Csize;
                        blocks = (blocks * 1024 + record.Csize + 1023) / 1024;
                    }

                    byte[] headerKey = new byte[32];
                    for (int i = 0; i < 32; i++)
                        headerKey[i] = (byte)(((text[i % text.Length] + i) & 0xFF) ^ MASK[i]);

                    byte[] headerPlain = new byte[64];
                    if (template != null)
                    {
                        byte[] templateCipher = ReadBytes(template, headerStart, 64);
                        new ChaCha20(headerKey, 0, new byte[8]).Process(templateCipher, 0, 64, headerPlain, 0);
                    }

                    uint headerChecksum = ComputeHeaderChecksum(mark, mid, records.Count);
                    WriteLE(headerPlain, 0, headerChecksum);
                    WriteLE(headerPlain, 4, (uint)records.Count);

                    byte[] headerCipher = new byte[64];
                    new ChaCha20(headerKey, 0, new byte[8]).Process(headerPlain, 0, 64, headerCipher, 0);
                    fs.Seek(headerStart, SeekOrigin.Begin);
                    fs.Write(headerCipher, 0, headerCipher.Length);

                    byte[] tableKey = new byte[32];
                    for (int i = 0; i < 32; i++)
                    {
                        int idx = text.Length - 1 - (i % text.Length);
                        tableKey[i] = (byte)((((int)text[idx] * (2 + i % 3)) + i) & 0xFF ^ MASK[i]);
                    }

                    var tablePlain = new List<byte>((int)tableLength + 64);
                    var readSizes = new List<int>(records.Count * 12);
                    for (int i = 0; i < records.Count; i++)
                    {
                        LpkRecord record = records[i];
                        byte[] digest = record.Md5Raw ?? FromHex(record.Md5);
                        byte[] pathBytes = Encoding.Unicode.GetBytes(record.Path);

                        AppendU32(tablePlain, (uint)(pathBytes.Length / 2));
                        readSizes.Add(4);
                        tablePlain.AddRange(pathBytes);
                        readSizes.Add(pathBytes.Length);

                        AppendU32(tablePlain, csumList[i]); readSizes.Add(4);
                        AppendU32(tablePlain, record.Flags); readSizes.Add(4);
                        AppendU32(tablePlain, record.Blocks); readSizes.Add(4);
                        AppendU32(tablePlain, record.Dsize); readSizes.Add(4);
                        AppendU32(tablePlain, record.Csize); readSizes.Add(4);
                        AppendU32(tablePlain, 0u); readSizes.Add(4);
                        AppendU32(tablePlain, 0u); readSizes.Add(4);

                        tablePlain.AddRange(digest); readSizes.Add(16);
                        tablePlain.AddRange(tagList[i]); readSizes.Add(4); readSizes.Add(4);
                    }

                    int tablePadCount = 0;
                    while (tablePlain.Count % 64 != 0)
                    {
                        tablePlain.Add(junk.NextByte());
                        tablePadCount++;
                    }

                    byte[] tableCipher = EncryptReadPattern(tablePlain.ToArray(), tableKey, readSizes);
                    fs.Seek(tableStart, SeekOrigin.Begin);
                    fs.Write(tableCipher, 0, tableCipher.Length);

                    if (template != null && tablePadCount > 0)
                    {
                        long tableEnd = tableStart + tableCipher.Length;
                        long copyFrom = tableEnd - tablePadCount;
                        if (copyFrom >= 0 && tableEnd <= template.Length)
                        {
                            byte[] padCipher = ReadBytes(template, copyFrom, tablePadCount);
                            fs.Seek(copyFrom, SeekOrigin.Begin);
                            fs.Write(padCipher, 0, padCipher.Length);
                        }
                    }

                    long fileLength = dataBegin + ((dataEnd - dataBegin + 1023) / 1024) * 1024;
                    if (fileLength > dataEnd)
                    {
                        byte[] tail = new byte[fileLength - dataEnd];
                        if (metadata != null && metadata.FileTail.Length == tail.Length)
                        {
                            Array.Copy(metadata.FileTail, tail, tail.Length);
                        }
                        else
                        {
                            for (int i = 0; i < tail.Length; i++)
                                tail[i] = head[i % head.Length];
                        }
                        fs.Seek(dataEnd, SeekOrigin.Begin);
                        fs.Write(tail, 0, tail.Length);
                    }
                    fs.SetLength(fileLength);
                }

                template?.Dispose();
                template = null;
                if (File.Exists(outputPath))
                    File.Delete(outputPath);
                File.Move(tempPath, outputPath);
                committed = true;
            }
            finally
            {
                template?.Dispose();
                if (!committed)
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                }
            }
        }

        private static byte[] ReadBytes(Stream stream, long offset, int length)
        {
            byte[] buffer = new byte[length];
            stream.Seek(offset, SeekOrigin.Begin);
            ReadExact(stream, buffer, length);
            return buffer;
        }

        private static void ReadHeaderRegions(FileStream fs, int h, out byte[] head, out byte[] mark, out byte[] mid)
        {
            fs.Seek(0, SeekOrigin.Begin);
            head = new byte[h];
            ReadExact(fs, head, head.Length);
            mark = new byte[5];
            ReadExact(fs, mark, mark.Length);
            uint rawLength = BitConverter.ToUInt32(mark, 1) ^ (uint)((sbyte)head[0] >> 1);
            if (rawLength == 0 || rawLength > 1024)
                throw new LpkException("Invalid LPK data (rawLength=" + rawLength + ")");
            mid = new byte[2 * (int)rawLength];
            ReadExact(fs, mid, mid.Length);
        }

        public static LpkMetadata ReadMetadata(string lpkPath, string mixing = null)
        {
            string fileName = Path.GetFileName(lpkPath);
            if (string.IsNullOrEmpty(fileName))
                throw new LpkException("LPK 路径无效: " + lpkPath);

            string name = fileName.ToLowerInvariant();
            int nameSum = 0;
            foreach (char c in name)
                nameSum += c;
            int h = nameSum % 312 + 30;

            using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ReadHeaderRegions(fs, h, out byte[] head, out byte[] mark, out byte[] mid);
                int rawLength = mid.Length / 2;
                if (string.IsNullOrEmpty(mixing))
                    mixing = DeriveMixing(head, mark, mid);

                fs.Seek(0, SeekOrigin.Begin);
                LpkIndex index = Decode(fs, fileName, mixing);

                long dataEnd = index.DataBegin;
                foreach (LpkRecord record in index.Records)
                    dataEnd = Math.Max(dataEnd, index.DataBegin + (long)record.Blocks * 1024 + record.Csize);
                byte[] fileTail = Array.Empty<byte>();
                long fileLength = fs.Length;
                if (fileLength > dataEnd && fileLength - dataEnd < 1024 * 1024)
                    fileTail = ReadBytes(fs, dataEnd, (int)(fileLength - dataEnd));

                return new LpkMetadata
                {
                    HeaderChecksum = index.HeaderChecksum,
                    RawLength = rawLength,
                    DataBegin = index.DataBegin,
                    SourcePath = lpkPath,
                    Mixing = mixing,
                    Head = head,
                    Mark = mark,
                    Mid = mid,
                    FileTail = fileTail,
                    Records = index.Records
                };
            }
        }

        private static List<LpkEntry> ReorderByMetadata(IList<LpkEntry> entries, LpkMetadata metadata)
        {
            var byPath = new Dictionary<string, LpkEntry>(StringComparer.Ordinal);
            foreach (LpkEntry entry in entries)
                if (entry != null && !string.IsNullOrEmpty(entry.Path))
                    byPath[entry.Path] = entry;

            var ordered = new List<LpkEntry>(entries.Count);
            foreach (LpkRecord record in metadata.Records)
            {
                if (byPath.TryGetValue(record.Path, out LpkEntry entry))
                {
                    ordered.Add(entry);
                    byPath.Remove(record.Path);
                }
            }
            foreach (LpkEntry entry in entries)
            {
                if (entry != null && byPath.ContainsKey(entry.Path ?? string.Empty))
                {
                    ordered.Add(entry);
                    byPath.Remove(entry.Path);
                }
            }
            return ordered;
        }

        private static string DeriveMixing(byte[] head, byte[] mark, byte[] mid)
        {
            uint rawLength = BitConverter.ToUInt32(mark, 1) ^ (uint)((sbyte)head[0] >> 1);
            int units = (int)rawLength;
            var sb = new StringBuilder(units);
            for (int i = 0; i < units; i++)
            {
                int pad = (sbyte)head[i % head.Length] >> 1;
                ushort u = BitConverter.ToUInt16(mid, i * 2);
                sb.Append((char)((u ^ pad ^ 0x4B) & 0xFFFF));
            }
            return sb.ToString();
        }

        private static byte[] BuildMid(byte[] head, int rawLength, string mixing)
        {
            byte[] mu = Encoding.Unicode.GetBytes(mixing);
            int units = Math.Max(1, mu.Length / 2);
            byte[] mid = new byte[2 * rawLength];
            for (int i = 0; i < rawLength; i++)
            {
                int pad = (sbyte)head[i % head.Length] >> 1;
                ushort m = BitConverter.ToUInt16(mu, (i % units) * 2);
                ushort v = (ushort)((m ^ pad ^ 0x4B) & 0xFFFF);
                mid[i * 2] = (byte)v;
                mid[i * 2 + 1] = (byte)(v >> 8);
            }
            return mid;
        }

        private static byte[] BuildRegion(byte[] source, int length, FillRandom junk, byte? firstByte)
        {
            byte[] region;
            if (source != null && source.Length == length)
                region = (byte[])source.Clone();
            else
            {
                region = new byte[length];
                for (int i = 0; i < region.Length; i++)
                    region[i] = junk.NextByte();
                if (firstByte.HasValue)
                    region[0] = firstByte.Value;
            }
            return region;
        }

        private static byte[] CombineTag(uint low, uint high)
        {
            byte[] tag = new byte[8];
            Buffer.BlockCopy(BitConverter.GetBytes(low), 0, tag, 0, 4);
            Buffer.BlockCopy(BitConverter.GetBytes(high), 0, tag, 4, 4);
            return tag;
        }

        private struct BlockSpan
        {
            public int Offset;
            public int Length;
            public ulong Counter;
        }

        private static byte[] EncryptReadPattern(byte[] plain, byte[] key, List<int> readSizes)
        {
            var blocks = new List<BlockSpan>();
            int consumed = 0;
            int blockRemain = 0;
            ulong counter = 0;
            foreach (int size in readSizes)
            {
                int remaining = size;
                while (remaining > 0)
                {
                    if (blockRemain == 0)
                    {
                        int length = ((remaining + 63) / 64) * 64;
                        blocks.Add(new BlockSpan { Offset = consumed, Length = length, Counter = counter });
                        counter += (ulong)(length / 64);
                        blockRemain = length;
                    }
                    int take = Math.Min(remaining, blockRemain);
                    blockRemain -= take;
                    consumed += take;
                    remaining -= take;
                    if (blockRemain == 0 && remaining == 0)
                        counter = 0;
                }
            }

            int total = 0;
            foreach (var block in blocks)
                total = Math.Max(total, block.Offset + block.Length);
            if (plain.Length < total)
                Array.Resize(ref plain, total);

            byte[] cipher = new byte[total];
            int i = 0;
            while (i < blocks.Count)
            {
                int j = i;
                while (j + 1 < blocks.Count
                       && blocks[j + 1].Offset == blocks[j].Offset + blocks[j].Length
                       && blocks[j + 1].Counter == blocks[j].Counter + (ulong)(blocks[j].Length / 64))
                    j++;
                int runOffset = blocks[i].Offset;
                int runLength = blocks[j].Offset + blocks[j].Length - runOffset;
                new ChaCha20(key, blocks[i].Counter, new byte[8]).Process(plain, runOffset, runLength, cipher, runOffset);
                i = j + 1;
            }
            return cipher;
        }

        private static byte[] EncryptStored(LpkRecord record, byte[] stored, int[] digits, byte[] nonce16)
        {
            byte[] outp = (byte[])stored.Clone();
            int length = Math.Min(1024, stored.Length);
            if (length <= 0) return outp;

            byte[] key = ComputeExtractKey(record, digits);
            ulong counter = BitConverter.ToUInt64(nonce16, 0);
            byte[] nonce8 = new byte[8];
            Array.Copy(nonce16, 8, nonce8, 0, 8);
            new ChaCha20(key, counter, nonce8).Process(stored, 0, length, outp, 0);
            return outp;
        }

        /// <summary>RFC-1950 zlib 压缩（2 字节头 + raw deflate + 4 字节大端标准 Adler-32）。</summary>
        private static byte[] ZlibDeflate(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78);
                ms.WriteByte(0xDA);
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, true))
                {
                    ds.Write(data, 0, data.Length);
                }
                uint adler = Adler1(data);
                ms.WriteByte((byte)(adler >> 24));
                ms.WriteByte((byte)(adler >> 16));
                ms.WriteByte((byte)(adler >> 8));
                ms.WriteByte((byte)adler);
                return ms.ToArray();
            }
        }

        /// <summary>RFC-1950 zlib 解压（兼容 LPK <=1024 字节时的 64 字节尾部补零）。</summary>
        private static byte[] ZlibInflate(byte[] data, int expectedSize)
        {
            if (data.Length < 6)
                throw new LpkException("zlib stream too short");
            byte cmf = data[0];
            byte flg = data[1];
            if ((cmf & 0x0F) != 8 || ((cmf * 256 + flg) % 31) != 0)
                throw new LpkException("invalid zlib header");
            int hdrLen = (flg & 0x20) != 0 ? 6 : 2;
            if (data.Length <= hdrLen)
                throw new LpkException("truncated zlib stream");

            using (var ms = new MemoryStream(data, hdrLen, data.Length - hdrLen, false))
            using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
            using (var outMs = new MemoryStream(expectedSize > 0 ? expectedSize : 1024))
            {
                ds.CopyTo(outMs);
                return outMs.ToArray();
            }
        }

        private static uint Adler1(byte[] data)
        {
            uint a = 1, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static uint Adler0(byte[] data)
        {
            uint a = 0, b = 0;
            for (int i = 0; i < data.Length; i++)
            {
                a = (a + data[i]) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }

        private static byte[] PadTo64(byte[] data)
        {
            int size = ((data.Length + 63) / 64) * 64;
            if (size == data.Length) return data;
            byte[] padded = new byte[size];
            Array.Copy(data, padded, data.Length);
            return padded;
        }

        private static void AppendU32(List<byte> buffer, uint value)
        {
            buffer.Add((byte)value);
            buffer.Add((byte)(value >> 8));
            buffer.Add((byte)(value >> 16));
            buffer.Add((byte)(value >> 24));
        }

        private static void WriteJunk(Stream stream, long count, FillRandom random)
        {
            byte[] buffer = new byte[4096];
            while (count > 0)
            {
                int size = (int)Math.Min(buffer.Length, count);
                for (int i = 0; i < size; i++)
                    buffer[i] = random.NextByte();
                stream.Write(buffer, 0, size);
                count -= size;
            }
        }

        private sealed class FillRandom
        {
            private uint _state;
            public FillRandom(int seed)
            {
                _state = (uint)seed * 2654435761u ^ 0x2545F491u;
                if (_state == 0) _state = 1;
            }
            public byte NextByte()
            {
                _state ^= _state << 13;
                _state ^= _state >> 17;
                _state ^= _state << 5;
                return (byte)(_state >> 16);
            }
        }

        private static void WriteLE(byte[] buf, int offset, uint v)
        {
            buf[offset] = (byte)v;
            buf[offset + 1] = (byte)(v >> 8);
            buf[offset + 2] = (byte)(v >> 16);
            buf[offset + 3] = (byte)(v >> 24);
        }

        private static uint ComputeHeaderChecksum(byte[] mark, byte[] mid, int count)
        {
            uint markWord = (uint)(mark[1] | (mark[2] << 8) | (mark[3] << 16) | (mark[4] << 24));
            uint sumUnits = 0;
            for (int i = 0; i + 1 < mid.Length; i += 2)
                sumUnits += (uint)(mid[i] | (mid[i + 1] << 8));
            return unchecked(mark[0] + markWord + (uint)count + 4u + sumUnits);
        }

        private static void ReadExact(Stream stream, byte[] buf, int count)
        {
            int off = 0;
            while (off < count)
            {
                int r = stream.Read(buf, off, count - off);
                if (r == 0) throw new LpkException("unexpected EOF");
                off += r;
            }
        }

        private static void CheckMd5(byte[] data, LpkRecord record)
        {
            byte[] actual;
            using (var md5 = MD5.Create())
                actual = md5.ComputeHash(data);

            byte[] expected = record.Md5Raw ?? FromHex(record.Md5);
            if (actual.Length != expected.Length)
                throw new LpkException("MD5 mismatch for " + record.Path);
            for (int i = 0; i < actual.Length; i++)
            {
                if (actual[i] != expected[i])
                    throw new LpkException("MD5 mismatch for " + record.Path);
            }
        }

        public static string ComputeFileMd5Hex(string filePath)
        {
            using (var md5 = MD5.Create())
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 18))
            {
                return ToHex(md5.ComputeHash(fs));
            }
        }

        public static string ToHex(byte[] data)
        {
            char[] chars = new char[data.Length * 2];
            const string hex = "0123456789abcdef";
            for (int i = 0; i < data.Length; i++)
            {
                chars[i * 2] = hex[data[i] >> 4];
                chars[i * 2 + 1] = hex[data[i] & 0x0F];
            }
            return new string(chars);
        }

        private static byte[] FromHex(string hex)
        {
            byte[] outp = new byte[hex.Length / 2];
            for (int i = 0; i < outp.Length; i++)
                outp[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            return outp;
        }
    }
}
