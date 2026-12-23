using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace KartRiderChallengerTool.Core
{
    public sealed class KsvInfo
    {
        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; }
        public string FilePath { get; set; }
        public int FileSize { get; set; }
        public string TrackId { get; set; }
        public string TrackSource { get; set; } // "KSV内部" or "文件名推断"
        public int BestTimeMs { get; set; }
        public string RiderName { get; set; }
        public string Title { get; set; }
        public int Speed { get; set; }
        public int? KartId { get; set; }
        public int? CharacterId { get; set; }
        public int? UniformId { get; set; }
        public int? ColorId { get; set; }
        public int? DyeId { get; set; }

        public string FormattedTime
        {
            get
            {
                if (BestTimeMs <= 0) return "-";
                int totalMs = BestTimeMs;
                int minutes = totalMs / 60000;
                int seconds = (totalMs % 60000) / 1000;
                int ms = totalMs % 1000;
                return string.Format("{0}:{1:D2}.{2:D3}", minutes, seconds, ms);
            }
        }
    }

    /// <summary>
    /// 解析跑跑卡丁车计时赛/挑战者 .ksv 录像文件头（KREncodedBlock + KRCrypto + Deflate）。
    /// </summary>
    public static class KsvInspector
    {
        private static readonly Regex FileNameTrackRegex =
            new Regex(@"^(?<track>.+?)_\d+(?:_\d+)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static KsvInfo InspectFile(string path)
        {
            var info = new KsvInfo { FilePath = path };
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    info.ErrorMessage = "文件不存在";
                    return info;
                }
                byte[] raw = File.ReadAllBytes(path);
                return InspectBytes(raw, path);
            }
            catch (Exception ex)
            {
                info.ErrorMessage = ex.Message;
                return info;
            }
        }

        public static KsvInfo InspectBytes(byte[] raw, string fileNameOrPath = null)
        {
            var info = new KsvInfo
            {
                FilePath = fileNameOrPath ?? string.Empty,
                FileSize = raw != null ? raw.Length : 0
            };

            if (raw == null || raw.Length < 16)
            {
                info.ErrorMessage = "文件过小，不是有效的 KSV 录像";
                return info;
            }

            try
            {
                int declaredLen = BitConverter.ToInt32(raw, 0);
                if (declaredLen != raw.Length - 4 && declaredLen != raw.Length)
                {
                    // 某些特殊包可能不含前 4 字节长度头，先检查偏移 4 或 0 是否是 0x53 ('S')
                    if (raw[4] != 83 && raw[0] != 83)
                    {
                        info.ErrorMessage = string.Format("KSV 文件头校验失败（长度={0}，声明={1}）", raw.Length, declaredLen);
                        return info;
                    }
                }

                byte[] decoded = DecodeKsvPayload(raw);
                info.IsValid = true;
                ParseDecodedHeader(decoded, info);
            }
            catch (Exception ex)
            {
                info.IsValid = false;
                info.ErrorMessage = "KSV 解码失败: " + ex.Message;
            }

            // 如果未能从内部解析出赛道 ID，则尝试从文件名推断（例如 abyss_R01_7.ksv -> abyss_R01）
            if (string.IsNullOrWhiteSpace(info.TrackId) && !string.IsNullOrWhiteSpace(fileNameOrPath))
            {
                string guessed = GuessTrackIdFromFileName(fileNameOrPath);
                if (!string.IsNullOrEmpty(guessed))
                {
                    info.TrackId = guessed;
                    info.TrackSource = "文件名推断";
                }
            }

            return info;
        }

        public static string GuessTrackIdFromFileName(string fileNameOrPath)
        {
            string stem = Path.GetFileNameWithoutExtension(fileNameOrPath);
            if (string.IsNullOrWhiteSpace(stem)) return string.Empty;
            var m = FileNameTrackRegex.Match(stem);
            if (m.Success)
                return m.Groups["track"].Value;
            return string.Empty;
        }

        private static byte[] DecodeKsvPayload(byte[] raw)
        {
            int off = (raw.Length > 5 && raw[4] == 83) ? 4 : 0;
            if (raw[off] != 83)
                throw new InvalidDataException("缺少 KREncodedBlock 标记 (0x53)");

            byte flag = raw[off + 1];
            off += 6; // magic(1) + flag(1) + adler32(4)

            uint key = 0;
            if ((flag & 2) != 0)
            {
                key = BitConverter.ToUInt32(raw, off);
                off += 4;
            }
            if ((flag & 1) != 0)
            {
                off += 4; // uncompressed length
            }
            if (off >= raw.Length)
                throw new InvalidDataException("KSV 数据截断");

            byte[] data = new byte[raw.Length - off];
            Buffer.BlockCopy(raw, off, data, 0, data.Length);

            if ((flag & 2) != 0)
                data = ApplyKartCrypto(data, key);

            if ((flag & 1) != 0)
            {
                if (data.Length < 6 || (data[0] & 0x0F) != 8)
                    throw new InvalidDataException("KSV 内部 zlib 头无效");
                int hdrLen = (data[1] & 0x20) != 0 ? 6 : 2;
                using (var ms = new MemoryStream(data, hdrLen, data.Length - hdrLen, false))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var outMs = new MemoryStream())
                {
                    ds.CopyTo(outMs);
                    data = outMs.ToArray();
                }
            }

            return data;
        }

        private static byte[] ApplyKartCrypto(byte[] input, uint key)
        {
            byte[] arr = new byte[input.Length];
            Buffer.BlockCopy(input, 0, arr, 0, input.Length);
            uint[] k = new uint[17];
            byte[] kb = new byte[68];
            k[0] = key ^ 2222193601u;
            for (int i = 1; i < 16; i++)
                k[i] = unchecked(k[i - 1] - 2072773695u);
            for (int i = 0; i <= 16; i++)
                Buffer.BlockCopy(BitConverter.GetBytes(k[i]), 0, kb, i * 4, 4);

            int pos = 0;
            for (; pos + 64 <= arr.Length; pos += 64)
            {
                for (int j = 0; j < 16; j++)
                {
                    uint v = k[j] ^ BitConverter.ToUInt32(arr, pos + 4 * j);
                    Buffer.BlockCopy(BitConverter.GetBytes(v), 0, arr, pos + 4 * j, 4);
                }
            }
            for (int m = pos; m < arr.Length; m++)
                arr[m] ^= kb[m - pos];
            return arr;
        }

        private static void ParseDecodedHeader(byte[] d, KsvInfo info)
        {
            try
            {
                using (var ms = new MemoryStream(d, false))
                using (var br = new BinaryReader(ms))
                {
                    uint hdrVer = br.ReadUInt32();
                    string title = ReadUtf16String(br);
                    info.Title = title;

                    // 12 字节时间/元数据头
                    br.ReadUInt32();
                    br.ReadUInt32();
                    br.ReadUInt32();

                    string accountOrId = ReadUtf16String(br);
                    string recorderNick = ReadUtf16String(br);

                    // 8 字节哈希 + 1 字节标志
                    br.ReadUInt32();
                    br.ReadUInt32();
                    br.ReadByte();

                    string extraTitle = ReadUtf16String(br);
                    string track = ReadUtf16String(br);

                    if (!string.IsNullOrWhiteSpace(track) && IsPlausibleTrackId(track))
                    {
                        info.TrackId = track.Trim();
                        info.TrackSource = "KSV内部";
                    }

                    int uA = br.ReadInt32();
                    int bestTime = br.ReadInt32();
                    if (bestTime > 5000 && bestTime < 3600000)
                        info.BestTimeMs = bestTime;

                    // uB(4) + uC(4) + uD(4) + uE(1) + speed(1)
                    br.ReadInt32();
                    br.ReadInt32();
                    br.ReadUInt32();
                    br.ReadByte();
                    byte speed = br.ReadByte();
                    info.Speed = speed;

                    // 新版 KSV（如 2026 国服 0x3F1C069D）在 speed 和 playerCount 之间多 1 字节
                    long posBeforePlayers = ms.Position;
                    int players = br.ReadInt32();
                    if (players <= 0 || players > 16)
                    {
                        ms.Position = posBeforePlayers + 1;
                        if (ms.Position + 4 <= ms.Length)
                            players = br.ReadInt32();
                    }

                    if (players >= 1 && players <= 16)
                    {
                        string p0Nick = ReadUtf16String(br);
                        if (!string.IsNullOrWhiteSpace(p0Nick))
                            info.RiderName = p0Nick.Trim();

                        // 车队名（可能为空）
                        string club = ReadUtf16String(br);

                        // 紧跟车队名后的装备 u16 槽位（实测对齐 RiderItem）：
                        // [0]=characterId, [1]=colorId(喷漆), [2]=dyeId(染色), [3]=kartId, ..., [12]=uniformId(服装)
                        if (ms.Position + 8 <= ms.Length)
                        {
                            ushort[] slots = new ushort[13];
                            int count = 0;
                            for (int s = 0; s < slots.Length && ms.Position + 2 <= ms.Length; s++)
                            {
                                slots[s] = br.ReadUInt16();
                                count++;
                            }
                            if (count >= 4)
                            {
                                if (slots[0] > 0 && slots[0] < 10000) info.CharacterId = slots[0];
                                if (slots[1] < 10000) info.ColorId = slots[1];
                                if (slots[2] < 10000) info.DyeId = slots[2];
                                if (slots[3] > 0 && slots[3] < 20000) info.KartId = slots[3];
                            }
                            if (count >= 13 && slots[12] < 10000)
                            {
                                info.UniformId = slots[12];
                            }
                        }
                    }

                    if (string.IsNullOrWhiteSpace(info.RiderName) && !string.IsNullOrWhiteSpace(recorderNick))
                        info.RiderName = recorderNick.Trim();
                }
            }
            catch
            {
                // 头字段在不同客户端小版本间可能有差异，不阻断 IsValid
            }
        }

        private static string ReadUtf16String(BinaryReader br)
        {
            if (br.BaseStream.Position + 4 > br.BaseStream.Length)
                throw new EndOfStreamException();
            int len = br.ReadInt32();
            if (len < 0 || len > 512)
                throw new InvalidDataException("invalid string len " + len);
            if (len == 0) return string.Empty;
            if (br.BaseStream.Position + len * 2 > br.BaseStream.Length)
                throw new EndOfStreamException();
            byte[] bytes = br.ReadBytes(len * 2);
            return Encoding.Unicode.GetString(bytes);
        }

        private static bool IsPlausibleTrackId(string s)
        {
            if (string.IsNullOrWhiteSpace(s) || s.Length > 64) return false;
            foreach (char c in s)
            {
                if (!(char.IsLetterOrDigit(c) || c == '_' || c == '-'))
                    return false;
            }
            return true;
        }
    }
}
