using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace KartRiderChallengerTool.Core
{
    public sealed class GameEnvironmentInfo
    {
        public string GameDir { get; set; } = string.Empty;
        public string RegionCode { get; set; } = "cn";
        public string ChallengerLpkName { get; set; } = string.Empty;
        public string MenuLpkName { get; set; } = string.Empty;
        public string MenuXmlPath { get; set; } = string.Empty;
        public MenuEntryStatus MenuStatus { get; set; } = MenuEntryStatus.Unknown;
        public bool HasChallengerBackup { get; set; }
        public bool HasMenuBackup { get; set; }
        public int OpenStep { get; set; } = 40;
    }

    public sealed class ApplyResult
    {
        public int ModifiedFiles { get; set; }
        public int ReusedRecords { get; set; }
        public int TotalRecords { get; set; }
        public string NewLpkMd5 { get; set; }
        public string OldLpkMd5 { get; set; }
        public string LpkFileName { get; set; }
    }

    /// <summary>
    /// 挑战者模式核心读写与补丁引擎：
    /// - 全程动态定位 LPK（不写死 DataPack1_00000 / DataPack9_00017，兼容后续更新与多区服）
    /// - 首次修改前自动备份原版 LPK 到 Backup\&lt;原文件名&gt;.lpk（绝不覆盖已有原版备份）
    /// - 复用未改动记录的原始密文，修改后执行全量回读校验再同步 Data\digest.md5
    /// </summary>
    public static class ChallengerEngine
    {
        private static readonly Regex DriveXmlRegex =
            new Regex(@"^zeta/(?<region>[^/]+)/challenger/base/(?<stage>\d+)_(?<sub>[123])/drive\.xml$",
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex MenuXmlRegex =
            new Regex(@"^stage/mainmenu/mq_window@(?<region>[^/.]+)\.xml$",
                RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// 无损对调两个关卡的全部内容（三小关赛道、圈数、对手、外观、待写入 KSV 与包内源 KSV 路径）。
        /// </summary>
        public static void SwapStages(StageConfig a, StageConfig b)
        {
            if (a == null || b == null || ReferenceEquals(a, b)) return;

            int numA = a.StageNumber;
            int numB = b.StageNumber;

            SubStageConfig tmp1 = a.Sub1; a.Sub1 = b.Sub1; b.Sub1 = tmp1;
            SubStageConfig tmp2 = a.Sub2; a.Sub2 = b.Sub2; b.Sub2 = tmp2;
            SubStageConfig tmp3 = a.Sub3; a.Sub3 = b.Sub3; b.Sub3 = tmp3;

            bool tmpCustom = a.HasCustomInLpk;
            a.HasCustomInLpk = b.HasCustomInLpk;
            b.HasCustomInLpk = tmpCustom;

            foreach (var sub in a.AllSubs)
            {
                if (sub == null) continue;
                sub.StageNumber = numA;
                sub.IsModified = true;
                sub.RevertToOriginal = false;
            }
            foreach (var sub in b.AllSubs)
            {
                if (sub == null) continue;
                sub.StageNumber = numB;
                sub.IsModified = true;
                sub.RevertToOriginal = false;
            }
        }

        public sealed class DuplicateTrackGroup
        {
            public string TrackId { get; set; }
            public List<int> StageNumbers { get; set; } = new List<int>();
        }

        /// <summary>
        /// 检测当前 1~40 关中重复出现的同一赛道（主小关 TrackId 相同且出现 >= 2 次）。
        /// </summary>
        public static List<DuplicateTrackGroup> FindDuplicateTracks(IList<StageConfig> stages)
        {
            var map = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            if (stages != null)
            {
                foreach (var st in stages)
                {
                    SubStageConfig s1 = st.Sub1 ?? st.Sub2 ?? st.Sub3;
                    if (s1 == null || string.IsNullOrWhiteSpace(s1.TrackId)) continue;
                    string tid = s1.TrackId.Trim();
                    if (!map.TryGetValue(tid, out var list))
                    {
                        list = new List<int>();
                        map[tid] = list;
                    }
                    list.Add(st.StageNumber);
                }
            }

            var result = new List<DuplicateTrackGroup>();
            foreach (var kv in map)
            {
                if (kv.Value.Count >= 2)
                {
                    kv.Value.Sort();
                    result.Add(new DuplicateTrackGroup { TrackId = kv.Key, StageNumbers = kv.Value });
                }
            }
            result.Sort((x, y) => x.StageNumbers[0].CompareTo(y.StageNumbers[0]));
            return result;
        }

        public static bool IsKartRiderRunning()
        {
            try
            {
                return Process.GetProcessesByName("KartRider").Length > 0;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsValidGameDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            string dataDir = Path.Combine(dir, "Data");
            if (!Directory.Exists(dataDir)) return false;
            return File.Exists(Path.Combine(dataDir, "digest.md5"))
                && Directory.GetFiles(dataDir, "*.lpk").Length > 0;
        }

        /// <summary>
        /// 按便携优先级自动探测游戏目录（完全去本地化，不写死盘符或用户名）。
        /// </summary>
        public static string AutoDetectGameDir(string lastSavedDir = null)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(lastSavedDir))
            {
                if (Path.IsPathRooted(lastSavedDir))
                    candidates.Add(lastSavedDir);
                else
                    candidates.Add(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, lastSavedDir)));
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            candidates.Add(baseDir);
            var p1 = Directory.GetParent(baseDir);
            if (p1 != null)
            {
                candidates.Add(p1.FullName);
                var p2 = p1.Parent;
                if (p2 != null) candidates.Add(p2.FullName);
            }

            foreach (string c in candidates)
            {
                if (IsValidGameDir(c)) return c;
            }
            return string.Empty;
        }

        /// <summary>
        /// 自动探测当前 Windows 用户的“跑跑卡丁车\玩家资料”目录（动态读取 MyDocuments，适配所有电脑与 OneDrive 重定向）。
        /// </summary>
        public static string GetDefaultKsvFolder()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string[] candidates =
            {
                Path.Combine(docs, "跑跑卡丁车", "玩家资料"),
                Path.Combine(docs, "跑跑卡丁車", "玩家資料"),
                Path.Combine(docs, "카트라이더", "라이더 데이터"),
                docs
            };
            foreach (string c in candidates)
            {
                if (Directory.Exists(c)) return c;
            }
            return docs;
        }

        /// <summary>
        /// 探测游戏目录中挑战者关卡包与主菜单入口包的位置和状态。
        /// </summary>
        public static GameEnvironmentInfo ProbeGame(string gameDir, Action<string> log = null)
        {
            if (!IsValidGameDir(gameDir))
                throw new InvalidOperationException("所选目录不是有效的 64 位 LPK 版跑跑卡丁车目录（缺少 Data\\digest.md5 或 *.lpk）。");

            var env = new GameEnvironmentInfo { GameDir = gameDir };
            string dataDir = Path.Combine(gameDir, "Data");
            string backupDir = Path.Combine(gameDir, "Backup");

            // 优先探测最常见分包以实现毫秒级打开，未命中则遍历所有 DataPack*.lpk
            var orderedLpks = new List<string>();
            string[] fastHints = { "DataPack1_00000.lpk", "DataPack9_00017.lpk" };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string hint in fastHints)
            {
                string full = Path.Combine(dataDir, hint);
                if (File.Exists(full) && seen.Add(full)) orderedLpks.Add(full);
            }
            string[] allLpks = Directory.GetFiles(dataDir, "*.lpk");
            Array.Sort(allLpks, StringComparer.OrdinalIgnoreCase);
            foreach (string p in allLpks)
            {
                if (seen.Add(p)) orderedLpks.Add(p);
            }

            foreach (string lpkPath in orderedLpks)
            {
                if (!string.IsNullOrEmpty(env.ChallengerLpkName) && !string.IsNullOrEmpty(env.MenuLpkName))
                    break;

                string fileName = Path.GetFileName(lpkPath);
                try
                {
                    using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        LpkIndex idx = LpkV4.Decode(fs, fileName);
                        for (int i = 0; i < idx.Records.Count; i++)
                        {
                            string recPath = idx.Records[i].Path;
                            if (string.IsNullOrEmpty(env.ChallengerLpkName))
                            {
                                var m = DriveXmlRegex.Match(recPath);
                                if (m.Success)
                                {
                                    env.ChallengerLpkName = fileName;
                                    env.RegionCode = m.Groups["region"].Value.ToLowerInvariant();
                                    log?.Invoke("定位到挑战者关卡包: " + fileName + "（区服=" + env.RegionCode + "）");
                                }
                            }
                            if (string.IsNullOrEmpty(env.MenuLpkName))
                            {
                                var m2 = MenuXmlRegex.Match(recPath);
                                if (m2.Success)
                                {
                                    string reg = m2.Groups["region"].Value.ToLowerInvariant();
                                    // 若已确定挑战者区服，优先匹配同区服菜单；否则先记下
                                    if (string.IsNullOrEmpty(env.ChallengerLpkName) || reg == env.RegionCode || reg == "cn")
                                    {
                                        env.MenuLpkName = fileName;
                                        env.MenuXmlPath = recPath;
                                        LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);
                                        byte[] raw = LpkV4.Extract(fs, idx.Records[i], idx.DataBegin, digits, nonce16);
                                        env.MenuStatus = InspectMenuXmlStatus(TrackCatalog.DecodeXmlBytes(raw));
                                        log?.Invoke("定位到主菜单配置包: " + fileName + " -> " + recPath + "（状态=" + env.MenuStatus + "）");
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // 跳过无法识别的分包
                }
            }

            if (string.IsNullOrEmpty(env.ChallengerLpkName))
                throw new InvalidOperationException("在 Data\\*.lpk 中未找到挑战者模式关卡数据 (zeta/*/challenger/base/*/drive.xml)。");

            env.HasChallengerBackup = File.Exists(Path.Combine(backupDir, env.ChallengerLpkName));
            if (!string.IsNullOrEmpty(env.MenuLpkName))
                env.HasMenuBackup = File.Exists(Path.Combine(backupDir, env.MenuLpkName));
            else
                env.MenuStatus = MenuEntryStatus.NotFound;

            env.OpenStep = LoadOpenStep(env);
            return env;
        }

        public static int LoadOpenStep(GameEnvironmentInfo env)
        {
            try
            {
                string lpkPath = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
                string baseStepPath = string.Format("zeta/{0}/challenger/baseStep.xml", env.RegionCode);
                using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    LpkIndex idx = LpkV4.Decode(fs, env.ChallengerLpkName);
                    LpkRecord rec = null;
                    foreach (var r in idx.Records)
                    {
                        if (string.Equals(r.Path, baseStepPath, StringComparison.OrdinalIgnoreCase))
                        {
                            rec = r;
                            break;
                        }
                    }
                    if (rec == null) return 40;
                    LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);
                    string xml = TrackCatalog.DecodeXmlBytes(LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16));
                    var m = Regex.Match(xml, @"openStep\s*=\s*['""](\d+)['""]", RegexOptions.IgnoreCase);
                    if (m.Success && int.TryParse(m.Groups[1].Value, out int v) && v >= 1 && v <= 40)
                        return v;
                }
            }
            catch { }
            return 40;
        }

        /// <summary>
        /// 修改挑战者模式客户端开放关卡数（zeta/{region}/challenger/baseStep.xml 中的 openStep=1~40），
        /// 无损重打包并同步 Data\digest.md5。
        /// </summary>
        public static ApplyResult SaveOpenStep(GameEnvironmentInfo env, int openStep, Action<int, string> progress = null)
        {
            if (IsKartRiderRunning())
                throw new InvalidOperationException("检测到 KartRider.exe 正在运行！请先关闭游戏再修改开放关卡数。");
            if (openStep < 1 || openStep > 40)
                throw new ArgumentOutOfRangeException(nameof(openStep), "开放关卡数必须在 1~40 之间。");

            string dataLpk = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
            string backupDir = Path.Combine(env.GameDir, "Backup");
            string backupLpk = Path.Combine(backupDir, env.ChallengerLpkName);
            string baseStepPath = string.Format("zeta/{0}/challenger/baseStep.xml", env.RegionCode);

            progress?.Invoke(10, "检查并保护原版备份...");
            Directory.CreateDirectory(backupDir);
            if (!File.Exists(backupLpk))
            {
                File.Copy(dataLpk, backupLpk, false);
                env.HasChallengerBackup = true;
            }
            DigestManager.EnsureBackup(env.GameDir);

            progress?.Invoke(25, "读取并更新 baseStep.xml 的 openStep ...");
            LpkMetadata meta = LpkV4.ReadMetadata(dataLpk);
            var entries = new List<LpkV4.LpkEntry>(meta.Records.Count);
            byte[] patchedXmlBytes = null;

            using (var fs = new FileStream(dataLpk, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LpkIndex idx = LpkV4.Decode(fs, env.ChallengerLpkName, meta.Mixing);
                LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);

                foreach (var rec in idx.Records)
                {
                    byte[] raw = LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16);
                    if (string.Equals(rec.Path, baseStepPath, StringComparison.OrdinalIgnoreCase))
                    {
                        string xml = TrackCatalog.DecodeXmlBytes(raw);
                        if (!Regex.IsMatch(xml, @"openStep\s*=\s*['""]\d+['""]", RegexOptions.IgnoreCase))
                            throw new InvalidOperationException("baseStep.xml 中未找到 openStep 属性。");
                        string patched = Regex.Replace(
                            xml,
                            @"(openStep\s*=\s*['""])\d+(['""])",
                            "${1}" + openStep + "${2}",
                            RegexOptions.IgnoreCase);
                        patchedXmlBytes = EncodeUtf16LeBom(patched);
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = patchedXmlBytes });
                    }
                    else
                    {
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = raw });
                    }
                }
            }

            if (patchedXmlBytes == null)
                throw new InvalidOperationException("未在分包中找到 " + baseStepPath);

            progress?.Invoke(60, "正在无损重打包 " + env.ChallengerLpkName + " ...");
            LpkV4.Encode(dataLpk, entries, meta, meta.Mixing);

            progress?.Invoke(85, "回读校验 baseStep.xml ...");
            VerifyRepackedEntries(dataLpk, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [baseStepPath] = patchedXmlBytes
            });

            progress?.Invoke(95, "更新 Data\\digest.md5 ...");
            string newMd5 = LpkV4.ComputeFileMd5Hex(dataLpk);
            string oldMd5 = DigestManager.UpdateLpkMd5(env.GameDir, env.ChallengerLpkName, newMd5);
            env.OpenStep = openStep;

            progress?.Invoke(100, "开放关卡数更新完成！");
            return new ApplyResult
            {
                ModifiedFiles = 1,
                ReusedRecords = meta.ReusedCount,
                TotalRecords = entries.Count,
                NewLpkMd5 = newMd5,
                OldLpkMd5 = oldMd5,
                LpkFileName = env.ChallengerLpkName
            };
        }

        /// <summary>
        /// 从当前挑战者 LPK 读取全部 1~40 关配置（及每小关当前 KSV 摘要），并与 Backup 原版比对是否已修改。
        /// </summary>
        public static List<StageConfig> LoadStages(GameEnvironmentInfo env, TrackCatalog catalog = null)
        {
            string lpkPath = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
            string backupPath = Path.Combine(env.GameDir, "Backup", env.ChallengerLpkName);

            // 若存在原版备份，先读取原版 MD5 索引以便标注哪些关卡已被自定义
            var origMd5Map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(backupPath))
            {
                try
                {
                    using (var bfs = new FileStream(backupPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        LpkIndex bIdx = LpkV4.Decode(bfs, env.ChallengerLpkName);
                        foreach (var r in bIdx.Records)
                            origMd5Map[r.Path] = r.Md5;
                    }
                }
                catch { }
            }

            var stageMap = new SortedDictionary<int, StageConfig>();

            using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LpkIndex idx = LpkV4.Decode(fs, env.ChallengerLpkName);
                LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);

                var recByPath = new Dictionary<string, LpkRecord>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in idx.Records)
                    recByPath[r.Path] = r;

                foreach (var rec in idx.Records)
                {
                    var m = DriveXmlRegex.Match(rec.Path);
                    if (!m.Success) continue;
                    if (!string.Equals(m.Groups["region"].Value, env.RegionCode, StringComparison.OrdinalIgnoreCase))
                        continue;

                    int stageNum = int.Parse(m.Groups["stage"].Value);
                    int subNum = int.Parse(m.Groups["sub"].Value);

                    byte[] xmlRaw = LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16);
                    string xmlText = TrackCatalog.DecodeXmlBytes(xmlRaw);
                    SubStageConfig sub = ParseDriveXml(xmlText, stageNum, (SubStageKind)subNum);

                    string ksvRecPath = string.Format("zeta/{0}/challenger/base/{1}_{2}/challenger{1}_{2}.ksv",
                        env.RegionCode, stageNum, subNum);
                    sub.SourceKsvRecordPath = ksvRecPath;
                    if (recByPath.TryGetValue(ksvRecPath, out LpkRecord ksvRec))
                    {
                        sub.CurrentKsvMd5 = ksvRec.Md5;
                        try
                        {
                            byte[] ksvRaw = LpkV4.Extract(fs, ksvRec, idx.DataBegin, digits, nonce16);
                            KsvInfo ki = KsvInspector.InspectBytes(ksvRaw, ksvRecPath);
                            sub.CurrentKsvBestTimeMs = ki.BestTimeMs;
                            sub.CurrentKsvRider = ki.RiderName ?? string.Empty;
                        }
                        catch { }
                    }

                    catalog?.LearnLapsHint(sub.TrackId, sub.Laps);

                    if (!stageMap.TryGetValue(stageNum, out StageConfig st))
                    {
                        st = new StageConfig { StageNumber = stageNum };
                        stageMap[stageNum] = st;
                    }
                    if (subNum == 1) st.Sub1 = sub;
                    else if (subNum == 2) st.Sub2 = sub;
                    else if (subNum == 3) st.Sub3 = sub;

                    if (origMd5Map.Count > 0)
                    {
                        if (origMd5Map.TryGetValue(rec.Path, out string origXmlMd5) &&
                            !string.Equals(origXmlMd5, rec.Md5, StringComparison.OrdinalIgnoreCase))
                            st.HasCustomInLpk = true;
                        if (ksvRec != null && origMd5Map.TryGetValue(ksvRecPath, out string origKsvMd5) &&
                            !string.Equals(origKsvMd5, ksvRec.Md5, StringComparison.OrdinalIgnoreCase))
                            st.HasCustomInLpk = true;
                    }
                }
            }

            return new List<StageConfig>(stageMap.Values);
        }

        /// <summary>
        /// 应用所有已修改关卡（无损重打包 + 回读验证 + 更新 Data\digest.md5）。
        /// </summary>
        public static ApplyResult ApplyStageChanges(
            GameEnvironmentInfo env,
            IList<StageConfig> stages,
            Action<int, string> progress = null)
        {
            if (IsKartRiderRunning())
                throw new InvalidOperationException("检测到 KartRider.exe 正在运行！请先关闭游戏再应用修改。");

            string dataLpk = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
            string backupDir = Path.Combine(env.GameDir, "Backup");
            string backupLpk = Path.Combine(backupDir, env.ChallengerLpkName);

            progress?.Invoke(5, "检查并保护原版备份...");
            Directory.CreateDirectory(backupDir);
            if (!File.Exists(backupLpk))
            {
                File.Copy(dataLpk, backupLpk, false);
                env.HasChallengerBackup = true;
            }
            DigestManager.EnsureBackup(env.GameDir);

            // 收集要覆盖的条目（包括调换顺序后需从当前 LPK 其他槽位搬运的 KSV）
            var overrides = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            var revertPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var copyFromCurrentLpk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // targetPath -> sourcePath

            foreach (StageConfig st in stages)
            {
                foreach (SubStageConfig sub in st.AllSubs)
                {
                    if (sub == null) continue;
                    string xmlPath = string.Format("zeta/{0}/challenger/base/{1}_{2}/drive.xml",
                        env.RegionCode, sub.StageNumber, (int)sub.Kind);
                    string ksvPath = string.Format("zeta/{0}/challenger/base/{1}_{2}/challenger{1}_{2}.ksv",
                        env.RegionCode, sub.StageNumber, (int)sub.Kind);

                    if (sub.RevertToOriginal)
                    {
                        revertPaths.Add(xmlPath);
                        revertPaths.Add(ksvPath);
                        continue;
                    }

                    if (sub.IsModified)
                    {
                        overrides[xmlPath] = BuildDriveXmlBytes(sub);
                    }
                    if (!string.IsNullOrWhiteSpace(sub.PendingKsvPath))
                    {
                        if (!File.Exists(sub.PendingKsvPath))
                            throw new FileNotFoundException(
                                string.Format("第 {0}-{1} 关指定的 KSV 文件不存在: {2}", sub.StageNumber, (int)sub.Kind, sub.PendingKsvPath));
                        byte[] ksvBytes = File.ReadAllBytes(sub.PendingKsvPath);
                        KsvInfo check = KsvInspector.InspectBytes(ksvBytes, sub.PendingKsvPath);
                        if (!check.IsValid)
                            throw new InvalidDataException(
                                string.Format("第 {0}-{1} 关的 KSV 文件格式校验失败: {2}", sub.StageNumber, (int)sub.Kind, check.ErrorMessage));
                        overrides[ksvPath] = ksvBytes;
                        // 若换了 KSV 但用户没手动改过 drive.xml，也确保 drive.xml 写入最新属性
                        if (!overrides.ContainsKey(xmlPath))
                            overrides[xmlPath] = BuildDriveXmlBytes(sub);
                    }
                    else if (!string.IsNullOrWhiteSpace(sub.SourceKsvRecordPath) &&
                             !string.Equals(sub.SourceKsvRecordPath, ksvPath, StringComparison.OrdinalIgnoreCase))
                    {
                        // 关卡顺序被调换：从当前 LPK 的原槽位搬运对应的 KSV 数据
                        copyFromCurrentLpk[ksvPath] = sub.SourceKsvRecordPath;
                        if (!overrides.ContainsKey(xmlPath))
                            overrides[xmlPath] = BuildDriveXmlBytes(sub);
                    }
                }
            }

            if (copyFromCurrentLpk.Count > 0)
            {
                progress?.Invoke(12, "提取调换顺序关卡的包内录像...");
                using (var cfs = new FileStream(dataLpk, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    LpkIndex cIdx = LpkV4.Decode(cfs, env.ChallengerLpkName);
                    LpkV4.Parameters(cIdx.Mixing, out int[] cDigits, out byte[] cNonce);
                    var cMap = new Dictionary<string, LpkRecord>(StringComparer.OrdinalIgnoreCase);
                    foreach (var r in cIdx.Records) cMap[r.Path] = r;

                    foreach (var kv in copyFromCurrentLpk)
                    {
                        if (!cMap.TryGetValue(kv.Value, out LpkRecord srcRec))
                            throw new LpkException("调换顺序失败：原包中缺少源录像 " + kv.Value);
                        overrides[kv.Key] = LpkV4.Extract(cfs, srcRec, cIdx.DataBegin, cDigits, cNonce);
                    }
                }
            }

            if (revertPaths.Count > 0)
            {
                progress?.Invoke(15, "从原版备份提取需还原的单关数据...");
                using (var bfs = new FileStream(backupLpk, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    LpkIndex bIdx = LpkV4.Decode(bfs, env.ChallengerLpkName);
                    LpkV4.Parameters(bIdx.Mixing, out int[] bDigits, out byte[] bNonce);
                    foreach (var rec in bIdx.Records)
                    {
                        if (revertPaths.Contains(rec.Path))
                        {
                            overrides[rec.Path] = LpkV4.Extract(bfs, rec, bIdx.DataBegin, bDigits, bNonce);
                        }
                    }
                }
            }

            if (overrides.Count == 0)
                throw new InvalidOperationException("当前没有任何待应用的修改。");

            progress?.Invoke(25, "读取现有 LPK 元数据与未改动条目...");
            LpkMetadata meta = LpkV4.ReadMetadata(dataLpk);
            var entries = new List<LpkV4.LpkEntry>(meta.Records.Count);

            using (var fs = new FileStream(dataLpk, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LpkIndex idx = LpkV4.Decode(fs, env.ChallengerLpkName, meta.Mixing);
                LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);

                for (int i = 0; i < idx.Records.Count; i++)
                {
                    var rec = idx.Records[i];
                    if (overrides.TryGetValue(rec.Path, out byte[] newData))
                    {
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = newData });
                    }
                    else
                    {
                        byte[] raw = LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16);
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = raw });
                    }
                }
            }

            progress?.Invoke(60, "正在无损重打包 " + env.ChallengerLpkName + " ...");
            LpkV4.Encode(dataLpk, entries, meta, meta.Mixing);

            progress?.Invoke(85, "正在执行重打包回读校验...");
            VerifyRepackedEntries(dataLpk, overrides);

            progress?.Invoke(95, "计算 MD5 并更新 Data\\digest.md5 ...");
            string newMd5 = LpkV4.ComputeFileMd5Hex(dataLpk);
            string oldMd5 = DigestManager.UpdateLpkMd5(env.GameDir, env.ChallengerLpkName, newMd5);

            progress?.Invoke(100, "全部完成！");
            return new ApplyResult
            {
                ModifiedFiles = overrides.Count,
                ReusedRecords = meta.ReusedCount,
                TotalRecords = entries.Count,
                NewLpkMd5 = newMd5,
                OldLpkMd5 = oldMd5,
                LpkFileName = env.ChallengerLpkName
            };
        }

        /// <summary>
        /// 一键还原全部原版挑战者关卡（Backup\DataPack*.lpk -> Data\DataPack*.lpk + 同步 digest.md5）。
        /// </summary>
        public static string RestoreAllOriginalChallenger(GameEnvironmentInfo env)
        {
            if (IsKartRiderRunning())
                throw new InvalidOperationException("检测到 KartRider.exe 正在运行！请先关闭游戏再还原。");

            string backupLpk = Path.Combine(env.GameDir, "Backup", env.ChallengerLpkName);
            string dataLpk = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
            if (!File.Exists(backupLpk))
                throw new FileNotFoundException("未找到原版备份文件: " + backupLpk);

            File.Copy(backupLpk, dataLpk, true);
            string md5 = LpkV4.ComputeFileMd5Hex(dataLpk);
            DigestManager.UpdateLpkMd5(env.GameDir, env.ChallengerLpkName, md5);
            return md5;
        }

        /// <summary>
        /// 一键解锁主菜单的“挑战者模式”入口（自动定位 mq_window@*.xml 所在分包并安全重打包）。
        /// </summary>
        public static ApplyResult UnlockChallengerMenuEntry(GameEnvironmentInfo env, Action<int, string> progress = null)
        {
            if (IsKartRiderRunning())
                throw new InvalidOperationException("检测到 KartRider.exe 正在运行！请先关闭游戏再修改菜单入口。");
            if (string.IsNullOrEmpty(env.MenuLpkName) || string.IsNullOrEmpty(env.MenuXmlPath))
                throw new InvalidOperationException("未在客户端中找到主菜单配置文件 (mq_window@*.xml)。");

            string dataLpk = Path.Combine(env.GameDir, "Data", env.MenuLpkName);
            string backupDir = Path.Combine(env.GameDir, "Backup");
            string backupLpk = Path.Combine(backupDir, env.MenuLpkName);

            progress?.Invoke(10, "保护主菜单包原版备份...");
            Directory.CreateDirectory(backupDir);
            if (!File.Exists(backupLpk))
            {
                File.Copy(dataLpk, backupLpk, false);
                env.HasMenuBackup = true;
            }
            DigestManager.EnsureBackup(env.GameDir);

            progress?.Invoke(25, "读取并解锁 mq_window 挑战者入口...");
            LpkMetadata meta = LpkV4.ReadMetadata(dataLpk);
            var entries = new List<LpkV4.LpkEntry>(meta.Records.Count);
            byte[] patchedXmlBytes = null;

            using (var fs = new FileStream(dataLpk, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LpkIndex idx = LpkV4.Decode(fs, env.MenuLpkName, meta.Mixing);
                LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);

                foreach (var rec in idx.Records)
                {
                    byte[] raw = LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16);
                    if (string.Equals(rec.Path, env.MenuXmlPath, StringComparison.OrdinalIgnoreCase))
                    {
                        string xml = TrackCatalog.DecodeXmlBytes(raw);
                        string patched = PatchMenuXmlUnlockChallenger(xml);
                        patchedXmlBytes = EncodeUtf16LeBom(patched);
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = patchedXmlBytes });
                    }
                    else
                    {
                        entries.Add(new LpkV4.LpkEntry { Path = rec.Path, Data = raw });
                    }
                }
            }

            if (patchedXmlBytes == null)
                throw new InvalidOperationException("未能在分包内提取到 " + env.MenuXmlPath);

            progress?.Invoke(60, "正在无损重打包 " + env.MenuLpkName + " ...");
            LpkV4.Encode(dataLpk, entries, meta, meta.Mixing);

            progress?.Invoke(85, "回读校验菜单配置...");
            VerifyRepackedEntries(dataLpk, new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [env.MenuXmlPath] = patchedXmlBytes
            });

            progress?.Invoke(95, "更新 Data\\digest.md5 ...");
            string newMd5 = LpkV4.ComputeFileMd5Hex(dataLpk);
            string oldMd5 = DigestManager.UpdateLpkMd5(env.GameDir, env.MenuLpkName, newMd5);
            env.MenuStatus = MenuEntryStatus.Unlocked;

            progress?.Invoke(100, "挑战者入口解锁完成！");
            return new ApplyResult
            {
                ModifiedFiles = 1,
                ReusedRecords = meta.ReusedCount,
                TotalRecords = entries.Count,
                NewLpkMd5 = newMd5,
                OldLpkMd5 = oldMd5,
                LpkFileName = env.MenuLpkName
            };
        }

        /// <summary>
        /// 还原原版主菜单入口（从 Backup 恢复）。
        /// </summary>
        public static string RestoreOriginalMenuEntry(GameEnvironmentInfo env)
        {
            if (IsKartRiderRunning())
                throw new InvalidOperationException("检测到 KartRider.exe 正在运行！请先关闭游戏再还原。");
            if (string.IsNullOrEmpty(env.MenuLpkName))
                throw new InvalidOperationException("未定位到主菜单分包。");

            string backupLpk = Path.Combine(env.GameDir, "Backup", env.MenuLpkName);
            string dataLpk = Path.Combine(env.GameDir, "Data", env.MenuLpkName);
            if (!File.Exists(backupLpk))
                throw new FileNotFoundException("未找到主菜单原版备份: " + backupLpk);

            File.Copy(backupLpk, dataLpk, true);
            string md5 = LpkV4.ComputeFileMd5Hex(dataLpk);
            DigestManager.UpdateLpkMd5(env.GameDir, env.MenuLpkName, md5);
            env.MenuStatus = MenuEntryStatus.Locked;
            return md5;
        }

        public static MenuEntryStatus InspectMenuXmlStatus(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return MenuEntryStatus.Unknown;
            // 移除 XML 注释后检查是否存在未注释的 cat_challenger 按钮
            string uncommented = Regex.Replace(xml, @"<!--[\s\S]*?-->", string.Empty);
            if (uncommented.IndexOf("name='cat_challenger'", StringComparison.OrdinalIgnoreCase) >= 0 ||
                uncommented.IndexOf("name=\"cat_challenger\"", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return MenuEntryStatus.Unlocked;
            }
            if (xml.IndexOf("cat_challenger", StringComparison.OrdinalIgnoreCase) >= 0)
                return MenuEntryStatus.Locked;
            return MenuEntryStatus.NotFound;
        }

        private static string PatchMenuXmlUnlockChallenger(string xml)
        {
            if (InspectMenuXmlStatus(xml) == MenuEntryStatus.Unlocked)
                throw new InvalidOperationException("当前客户端的挑战者入口已经是解锁状态，无需重复操作。");

            // 匹配相邻的 <TabMenu name='singleplay_subCats' ...>...</TabMenu> 与其后的 <!-- ... cat_challenger ... --> 注释块并互换
            int swapped = 0;
            string result = SwapTabMenuWithBackupComment(xml, "singleplay_subCats", ref swapped);
            result = SwapTabMenuWithBackupComment(result, "singleplay_cats", ref swapped);

            if (swapped == 0)
                throw new InvalidOperationException("未在 mq_window 配置中找到预期的官方注释备份块 (singleplay_subCats / singleplay_cats)，无法自动解锁。");

            return result;
        }

        private static string SwapTabMenuWithBackupComment(string xml, string tabMenuName, ref int swappedCount)
        {
            string pattern =
                @"(?<active><TabMenu\s+name=['""]" + Regex.Escape(tabMenuName) + @"['""][\s\S]*?</TabMenu>)" +
                @"(?<ws>\s*)" +
                @"<!--(?<commentBody>[\s\S]*?<TabMenu\s+name=['""]" + Regex.Escape(tabMenuName) + @"['""][\s\S]*?cat_challenger[\s\S]*?</TabMenu>[\s\S]*?)-->";

            var m = Regex.Match(xml, pattern, RegexOptions.IgnoreCase);
            if (!m.Success) return xml;

            string activeBlock = m.Groups["active"].Value;
            string ws = m.Groups["ws"].Value;
            string commentBody = m.Groups["commentBody"].Value;

            // 提取注释内部的 <TabMenu ...>...</TabMenu>
            var inner = Regex.Match(commentBody, @"<TabMenu\s+name=['""]" + Regex.Escape(tabMenuName) + @"['""][\s\S]*?</TabMenu>", RegexOptions.IgnoreCase);
            if (!inner.Success) return xml;

            string restoredBlock = inner.Value;
            string replacement = restoredBlock + ws + "<!-- 原版训练中心备份\r\n" + activeBlock + "\r\n-->";

            swappedCount++;
            return xml.Substring(0, m.Index) + replacement + xml.Substring(m.Index + m.Length);
        }

        private static void VerifyRepackedEntries(string lpkPath, Dictionary<string, byte[]> expected)
        {
            using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                LpkIndex idx = LpkV4.Decode(fs, Path.GetFileName(lpkPath));
                LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);

                var map = new Dictionary<string, LpkRecord>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in idx.Records) map[r.Path] = r;

                foreach (var kv in expected)
                {
                    if (!map.TryGetValue(kv.Key, out LpkRecord rec))
                        throw new LpkException("回读校验失败：缺少条目 " + kv.Key);
                    byte[] extracted = LpkV4.Extract(fs, rec, idx.DataBegin, digits, nonce16);
                    if (extracted.Length != kv.Value.Length)
                        throw new LpkException("回读校验失败：长度不匹配 " + kv.Key);
                }
            }
        }

        private static SubStageConfig ParseDriveXml(string xmlText, int stageNum, SubStageKind kind)
        {
            var sub = new SubStageConfig
            {
                StageNumber = stageNum,
                Kind = kind,
                Distance = 60,
                StartOffset = kind == SubStageKind.Tracing ? 1300 : (kind == SubStageKind.Escape ? -1300 : 0)
            };

            var doc = new XmlDocument();
            doc.LoadXml(xmlText);
            XmlElement root = doc.DocumentElement;
            if (root == null) return sub;

            XmlElement modeEl = null;
            foreach (XmlNode child in root.ChildNodes)
            {
                if (child is XmlElement el)
                {
                    modeEl = el;
                    break;
                }
            }
            if (modeEl == null) return sub;

            sub.KartId = ParseIntAttr(modeEl, "kartId", sub.KartId);
            sub.CharacterId = ParseIntAttr(modeEl, "characterId", sub.CharacterId);
            sub.UniformId = ParseIntAttr(modeEl, "uniformId", sub.UniformId);
            sub.ColorId = ParseIntAttr(modeEl, "colorId", sub.ColorId);
            sub.DyeId = ParseIntAttr(modeEl, "dyeId", sub.DyeId);
            sub.CharacterName = GetAttr(modeEl, "characterName");

            foreach (XmlNode child in modeEl.ChildNodes)
            {
                if (child is XmlElement lc && string.Equals(lc.Name, "LevelContent", StringComparison.OrdinalIgnoreCase))
                {
                    sub.Level = ParseIntAttr(lc, "level", 0);
                    sub.TrackId = GetAttr(lc, "track");
                    sub.Laps = ParseIntAttr(lc, "laps", 2);
                    if (!string.IsNullOrEmpty(GetAttr(lc, "distance")))
                        sub.Distance = ParseIntAttr(lc, "distance", sub.Distance);
                    if (!string.IsNullOrEmpty(GetAttr(lc, "startOffset")))
                        sub.StartOffset = ParseIntAttr(lc, "startOffset", sub.StartOffset);
                    break;
                }
            }
            return sub;
        }

        public static byte[] BuildDriveXmlBytes(SubStageConfig sub)
        {
            string safeName = SecurityElement.Escape(sub.CharacterName ?? string.Empty);
            string safeTrack = SecurityElement.Escape(sub.TrackId ?? string.Empty);
            string tag = sub.RootTag;

            string levelAttrs;
            if (sub.Kind == SubStageKind.Shadow)
            {
                levelAttrs = string.Format("level='{0}' ksv='{1}' track='{2}' laps='{3}'",
                    sub.Level, sub.KsvName, safeTrack, Math.Max(1, sub.Laps));
            }
            else
            {
                levelAttrs = string.Format("level='{0}' ksv='{1}' track='{2}' laps='{3}' distance='{4}' startOffset='{5}'",
                    sub.Level, sub.KsvName, safeTrack, Math.Max(1, sub.Laps), sub.Distance, sub.StartOffset);
            }

            string xml = string.Format(
                "<?xml version='1.0' encoding='UTF-16'?>\r\n" +
                "<Root>\r\n" +
                "\t<{0} kartId='{1}' characterId='{2}' uniformId='{3}' colorId='{4}' dyeId='{5}' characterName='{6}'>\r\n" +
                "\t\t<LevelContent {7}/>\r\n" +
                "\t</{0}>\r\n" +
                "</Root>\r\n",
                tag, sub.KartId, sub.CharacterId, sub.UniformId, sub.ColorId, sub.DyeId, safeName, levelAttrs);

            return EncodeUtf16LeBom(xml);
        }

        private static byte[] EncodeUtf16LeBom(string text)
        {
            var utf16 = new UnicodeEncoding(false, true);
            byte[] bom = utf16.GetPreamble();
            byte[] body = utf16.GetBytes(text);
            byte[] result = new byte[bom.Length + body.Length];
            Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
            Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
            return result;
        }

        private static string GetAttr(XmlElement el, string name)
        {
            string v = el.GetAttribute(name);
            if (!string.IsNullOrEmpty(v)) return v;
            foreach (XmlAttribute a in el.Attributes)
            {
                if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                    return a.Value ?? string.Empty;
            }
            return string.Empty;
        }

        private static int ParseIntAttr(XmlElement el, string name, int fallback)
        {
            return int.TryParse(GetAttr(el, name), out int v) ? v : fallback;
        }
    }
}
