using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using KartRider;
using KartRider.IO.Packet;
using KartRider_PacketName;

namespace ChallengerProgressMod
{
    public sealed class ProgressData
    {
        /// <summary>
        /// 已完全通关的关数（0~40）：
        /// 0 = 第 1 关 0 星可打，第 2~40 关加锁；
        /// N = 第 1~N 关已通关（3 星），第 N+1 关 0 星可打，第 N+2~40 关加锁；
        /// 40 = 全部 40 关已通关。
        /// </summary>
        public int ClearedStages { get; set; } = 0;

        /// <summary>
        /// 解锁下一关规则：
        /// "AnySub" = 通过该关任意 1 小关即算通关并解锁下一关；
        /// "AllThree" = 通过该关全部 3 小关（对决/追击/逃脱）才解锁下一关。
        /// </summary>
        public string UnlockRule { get; set; } = "AnySub";

        /// <summary>
        /// 每关已通过的小关位掩码（索引 0~39 对应第 1~40 关：bit0=对决, bit1=追击, bit2=逃脱）。
        /// </summary>
        public int[] SubClearMasks { get; set; } = new int[40];
    }

    /// <summary>
    /// Launcher_V2 挑战者模式真闯关进度 Mod：
    /// 拦截 PqChallengerInfoPacket / PqStartChallenger / PqCompleteChallenger，
    /// 实现“从第 1 关开荒 → 通过上一关自动解锁下一关 → 持久化保存进度”。
    /// </summary>
    public sealed class ChallengerProgressPlugin : IMod, IPacketHandler
    {
        private const int MaxStages = 40;
        private readonly object _fileLock = new object();

        public string Name => "ChallengerProgressMod";
        public string Version => "1.2.2";
        public string Description => "挑战者模式逐关解锁与进度持久化插件（配合 KartRiderChallengerTool）";
        public int Priority => 100;

        public HashSet<PacketName> TargetPackets { get; } = new HashSet<PacketName>
        {
            PacketName.PqChallengerInfoPacket,
            PacketName.PqStartChallenger,
            PacketName.PqCompleteChallenger
        };

        public void OnInitialize()
        {
            WriteLog("Mod v1.2.2 initialized. BaseDir=" + AppDomain.CurrentDomain.BaseDirectory);
        }

        public void OnUninitialize()
        {
            WriteLog("Mod uninitialized.");
        }

        public bool HandlePacket(PacketContext context)
        {
            if (context?.ClientInfo is not SessionGroup session || session.Client == null)
                return false;

            string nick = string.IsNullOrWhiteSpace(session.Client.Nickname) ? "Default" : session.Client.Nickname.Trim();

            try
            {
                switch (context.PacketName)
                {
                    case PacketName.PqChallengerInfoPacket:
                        HandleChallengerInfo(session, nick);
                        return true;

                    case PacketName.PqStartChallenger:
                        HandleStartChallenger(session, nick, context);
                        return true;

                    case PacketName.PqCompleteChallenger:
                        HandleCompleteChallenger(session, nick, context);
                        return true;
                }
            }
            catch (Exception ex)
            {
                WriteLog($"ERROR in {context.PacketName} ({nick}): {ex}");
            }

            return false;
        }

        private void HandleChallengerInfo(SessionGroup session, string nick)
        {
            ProgressData prog = LoadProgress(nick);
            WriteLog($"[Info] nick={nick} cleared={prog.ClearedStages} rule={prog.UnlockRule}");

            using (var outPacket = new OutPacket("PrChallengerInfoPacket"))
            {
                WriteClearedArray(outPacket, prog);
                outPacket.WriteInt(0);
                outPacket.WriteByte(1);
                session.Client.Send(outPacket);
            }
        }

        private void HandleStartChallenger(SessionGroup session, string nick, PacketContext context)
        {
            InPacket p = context.Packet;
            short stageId = p.Available >= 2 ? p.ReadShort() : (short)0;
            short stageContext = p.Available >= 2 ? p.ReadShort() : (short)0;
            int subIndex = p.Available >= 4 ? p.ReadInt() : 0;
            short kart = p.Available >= 2 ? p.ReadShort() : (short)0;

            WriteLog($"[Start] nick={nick} stageId={stageId} ctx={stageContext} subIndex={subIndex} kart={kart}");

            using (var outPacket = new OutPacket("PrStartChallenger"))
            {
                outPacket.WriteShort(stageId);
                outPacket.WriteShort(stageContext);
                outPacket.WriteInt(subIndex);
                outPacket.WriteByte(0);
                outPacket.WriteByte(1);
                session.Client.Send(outPacket);
            }
        }

        private void HandleCompleteChallenger(SessionGroup session, string nick, PacketContext context)
        {
            // 已从 2026 国服客户端 PqCompleteChallenger::Serialize (0x0221D2A0) 校准的精确协议结构：
            // [0..1] short stageId (1..40) | [2..3] short stageContext (0) | [4] byte stageType (0=普通,1=活动)
            // [5..8] int subIndex (0=对决,1=追击,2=逃脱) | [9] byte modeType (1=Shadow对决,2=Tracing追击,3=Escape逃脱)
            // 注：客户端仅在挑战者胜利通关时发送 PqCompleteChallenger（失败/中退不发送此包）
            InPacket p = context.Packet;
            short stageId = p.Available >= 2 ? p.ReadShort() : (short)0;
            short stageContext = p.Available >= 2 ? p.ReadShort() : (short)0;
            byte stageType = p.Available >= 1 ? p.ReadByte() : (byte)0;
            int subIndex = p.Available >= 4 ? p.ReadInt() : 0;
            byte modeType = p.Available >= 1 ? p.ReadByte() : (byte)0;

            WriteLog($"[Complete] nick={nick} stageId={stageId} ctx={stageContext} stageType={stageType} subIndex={subIndex} modeType={modeType}");

            ProgressData prog = LoadProgress(nick);

            if (stageType == 0 && stageId >= 1 && stageId <= MaxStages && subIndex >= 0 && subIndex <= 2)
            {
                int idx = stageId - 1;
                int bit = 1 << subIndex; // bit0=对决(1), bit1=追击(2), bit2=逃脱(4)
                prog.SubClearMasks[idx] = (prog.SubClearMasks[idx] | bit) & 0x07;

                bool stageCompleted = string.Equals(prog.UnlockRule, "AllThree", StringComparison.OrdinalIgnoreCase)
                    ? (prog.SubClearMasks[idx] == 0x07)
                    : (prog.SubClearMasks[idx] != 0);

                if (stageCompleted && stageId > prog.ClearedStages)
                {
                    prog.ClearedStages = stageId;
                }

                SaveProgress(nick, prog);
                WriteLog($"[Saved] nick={nick} stage={stageId} sub={subIndex} mask={prog.SubClearMasks[idx]} cleared={prog.ClearedStages}");
            }

            using (var outPacket = new OutPacket("PrCompleteChallenger"))
            {
                // 已从 2026 国服客户端 PrCompleteChallenger 协议反汇编校准的精确结构：
                // +0x18: short stageId | +0x1A: short stageContext | +0x1C: byte stageType
                // +0x20: int subIndex  | +0x24: int rewardRP       | +0x28: int rewardLucci
                // +0x30: CAtlStringW clearedStages (int len + len * UTF-16 char '0'..'7')
                // +0x38: int eventMask | +0x40: vector<short>      | +0x58: vector<int>
                // +0x70: int unknown   | +0x74: byte status (必须为 7 或 8，否则客户端跳过结算与刷新直接退回选关页！)
                outPacket.WriteShort(stageId);
                outPacket.WriteShort(stageContext);
                outPacket.WriteByte(stageType);
                outPacket.WriteInt(subIndex);
                outPacket.WriteInt(0);
                outPacket.WriteInt(0);
                WriteClearedArray(outPacket, prog);
                outPacket.WriteInt(0);
                outPacket.WriteInt(0);
                outPacket.WriteInt(0);
                outPacket.WriteInt(0);
                outPacket.WriteByte(7);
                session.Client.Send(outPacket);
            }
        }

        private static void WriteClearedArray(OutPacket outPacket, ProgressData prog)
        {
            int cleared = Math.Max(0, Math.Min(MaxStages, prog.ClearedStages));
            outPacket.WriteInt(cleared);
            for (int i = 0; i < cleared; i++)
            {
                int mask = (prog.SubClearMasks != null && i < prog.SubClearMasks.Length)
                    ? (prog.SubClearMasks[i] & 0x07)
                    : 0;
                // 客户端将每个 short 视为 UTF-16 字符 '0'(48) + 3位小关位掩码(bit0=对决,bit1=追击,bit2=逃脱)
                // 通 1 小关显示 1 星，通 2 小关显示 2 星，全通显示 3 星('7'=55)；手动调进度无掩码时默认 3 星
                short ch = (short)(mask > 0 ? ('0' + mask) : '7');
                outPacket.WriteShort(ch);
            }
        }

        private string GetProgressPath(string nick)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string safeNick = SanitizeDirName(nick);
            string nickDir = Path.Combine(baseDir, "Profile", safeNick);
            if (!Directory.Exists(nickDir))
                Directory.CreateDirectory(nickDir);
            return Path.Combine(nickDir, "ChallengerProgress.json");
        }

        private ProgressData LoadProgress(string nick)
        {
            lock (_fileLock)
            {
                string path = GetProgressPath(nick);
                try
                {
                    if (File.Exists(path))
                    {
                        var data = JsonSerializer.Deserialize<ProgressData>(File.ReadAllText(path, Encoding.UTF8));
                        if (data != null)
                        {
                            if (data.SubClearMasks == null || data.SubClearMasks.Length != MaxStages)
                            {
                                var fixedArr = new int[MaxStages];
                                if (data.SubClearMasks != null)
                                    Array.Copy(data.SubClearMasks, fixedArr, Math.Min(MaxStages, data.SubClearMasks.Length));
                                data.SubClearMasks = fixedArr;
                            }
                            data.ClearedStages = Math.Max(0, Math.Min(MaxStages, data.ClearedStages));
                            if (string.IsNullOrWhiteSpace(data.UnlockRule)) data.UnlockRule = "AnySub";
                            return data;
                        }
                    }
                }
                catch (Exception ex)
                {
                    WriteLog("LoadProgress error: " + ex.Message);
                }

                var fresh = new ProgressData { ClearedStages = 0, UnlockRule = "AnySub", SubClearMasks = new int[MaxStages] };
                SaveProgress(nick, fresh);
                return fresh;
            }
        }

        private void SaveProgress(string nick, ProgressData data)
        {
            lock (_fileLock)
            {
                try
                {
                    string path = GetProgressPath(nick);
                    string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
                    File.WriteAllText(path, json, new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    WriteLog("SaveProgress error: " + ex.Message);
                }
            }
        }

        private static string SanitizeDirName(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "Default";
            foreach (char c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '_');
            return s;
        }

        private void WriteLog(string line)
        {
            try
            {
                string logDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "challenger_progress.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {line}\r\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
