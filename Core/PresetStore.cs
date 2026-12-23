using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Web.Script.Serialization;

namespace KartRiderChallengerTool.Core
{
    /// <summary>
    /// 便携配置（settings.json，保存在程序同目录，不写注册表/AppData）与方案导入导出。
    /// </summary>
    public static class PresetStore
    {
        private static string SettingsPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json");

        public static AppSettings LoadSettings()
        {
            try
            {
                if (!File.Exists(SettingsPath))
                    return new AppSettings();
                string json = File.ReadAllText(SettingsPath, Encoding.UTF8);
                var ser = new JavaScriptSerializer();
                return ser.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void SaveSettings(AppSettings settings)
        {
            try
            {
                // 若游戏目录与程序在同一盘符/父子目录，优先保存相对路径以增强便携性
                var toSave = new AppSettings
                {
                    LastGameDir = TryMakePortablePath(AppDomain.CurrentDomain.BaseDirectory, settings.LastGameDir),
                    LastKsvDir = settings.LastKsvDir ?? string.Empty,
                    ShareKsvAcrossSubStages = settings.ShareKsvAcrossSubStages,
                    AutoFillRiderName = settings.AutoFillRiderName,
                    AutoSyncAppearance = settings.AutoSyncAppearance,
                    DefaultOpponentPrefix = settings.DefaultOpponentPrefix ?? string.Empty
                };
                var ser = new JavaScriptSerializer();
                string json = PrettyJson(ser.Serialize(toSave));
                File.WriteAllText(SettingsPath, json, new UTF8Encoding(false));
            }
            catch
            {
                // 只读介质（如光盘/只读 U 盘）允许跳过保存配置
            }
        }

        /// <summary>
        /// 导出为单个便携 .zip 方案包（内部包含 preset.json + 去重后的 ksvs/*.ksv），
        /// 分享给他人只需传这 1 个压缩包文件即可直接导入。
        /// </summary>
        public static int ExportPresetZip(
            string zipPath,
            IList<StageConfig> stages,
            bool onlyChangedOrCustom,
            GameEnvironmentInfo env,
            out int exportedKsvFiles)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "KartRiderChallengerTool_Export_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string tmpZip = zipPath + ".tmp";
            try
            {
                string jsonPath = Path.Combine(tempDir, "preset.json");
                int exportedStages = ExportPresetToDir(jsonPath, stages, onlyChangedOrCustom, env, out exportedKsvFiles);

                if (File.Exists(tmpZip)) File.Delete(tmpZip);
                using (var archive = ZipFile.Open(tmpZip, ZipArchiveMode.Create, Encoding.UTF8))
                {
                    archive.CreateEntryFromFile(jsonPath, "preset.json", CompressionLevel.Optimal);
                    string ksvDir = Path.Combine(tempDir, "ksvs");
                    if (Directory.Exists(ksvDir))
                    {
                        foreach (string ksvFile in Directory.GetFiles(ksvDir, "*.ksv"))
                        {
                            archive.CreateEntryFromFile(ksvFile, "ksvs/" + Path.GetFileName(ksvFile), CompressionLevel.Fastest);
                        }
                    }
                }

                if (File.Exists(zipPath)) File.Delete(zipPath);
                File.Move(tmpZip, zipPath);
                return exportedStages;
            }
            finally
            {
                try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static int ExportPresetToDir(
            string jsonPath,
            IList<StageConfig> stages,
            bool onlyChangedOrCustom,
            GameEnvironmentInfo env,
            out int exportedKsvFiles)
        {
            exportedKsvFiles = 0;
            var doc = new PresetDocument
            {
                SchemaVersion = 1,
                Description = "跑跑卡丁车挑战者模式便携方案包",
                ExportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            string baseDir = Path.GetDirectoryName(Path.GetFullPath(jsonPath)) ?? string.Empty;
            string ksvBundleDir = Path.Combine(baseDir, "ksvs");
            Directory.CreateDirectory(ksvBundleDir);

            FileStream lpkStream = null;
            LpkIndex lpkIdx = null;
            int[] lpkDigits = null;
            byte[] lpkNonce = null;
            Dictionary<string, LpkRecord> lpkRecMap = null;

            try
            {
                if (env != null && !string.IsNullOrEmpty(env.GameDir) && !string.IsNullOrEmpty(env.ChallengerLpkName))
                {
                    string lpkPath = Path.Combine(env.GameDir, "Data", env.ChallengerLpkName);
                    if (File.Exists(lpkPath))
                    {
                        lpkStream = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                        lpkIdx = LpkV4.Decode(lpkStream, env.ChallengerLpkName);
                        LpkV4.Parameters(lpkIdx.Mixing, out lpkDigits, out lpkNonce);
                        lpkRecMap = new Dictionary<string, LpkRecord>(StringComparer.OrdinalIgnoreCase);
                        foreach (var r in lpkIdx.Records)
                            lpkRecMap[r.Path] = r;
                    }
                }

                var md5ToRelPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int exportedStages = 0;

                foreach (StageConfig st in stages)
                {
                    if (onlyChangedOrCustom && !st.HasPendingChanges && !st.HasCustomInLpk)
                        continue;

                    var item = new PresetStageItem { StageNumber = st.StageNumber };
                    foreach (SubStageConfig sub in st.AllSubs)
                    {
                        if (sub == null) continue;
                        string savedKsvPath = string.Empty;

                        if (!string.IsNullOrWhiteSpace(sub.PendingKsvPath) && File.Exists(sub.PendingKsvPath))
                        {
                            string md5 = LpkV4.ComputeFileMd5Hex(sub.PendingKsvPath);
                            if (!md5ToRelPath.TryGetValue(md5, out string existingRel))
                            {
                                string safeTrack = SanitizeFileToken(sub.TrackId);
                                string copyName = string.Format("stage{0:D2}_{1}.ksv", st.StageNumber,
                                    string.IsNullOrEmpty(safeTrack) ? Path.GetFileNameWithoutExtension(sub.PendingKsvPath) : safeTrack);
                                string dst = EnsureUniqueFilePath(ksvBundleDir, copyName);
                                File.Copy(sub.PendingKsvPath, dst, true);
                                existingRel = Path.Combine("ksvs", Path.GetFileName(dst));
                                md5ToRelPath[md5] = existingRel;
                                exportedKsvFiles++;
                            }
                            savedKsvPath = existingRel;
                        }
                        else if (lpkStream != null && lpkRecMap != null)
                        {
                            string recPath = !string.IsNullOrWhiteSpace(sub.SourceKsvRecordPath)
                                ? sub.SourceKsvRecordPath
                                : string.Format("zeta/{0}/challenger/base/{1}_{2}/challenger{1}_{2}.ksv",
                                    env.RegionCode, st.StageNumber, (int)sub.Kind);

                            if (lpkRecMap.TryGetValue(recPath, out LpkRecord rec))
                            {
                                string md5 = rec.Md5 ?? string.Empty;
                                if (string.IsNullOrEmpty(md5) || !md5ToRelPath.TryGetValue(md5, out string existingRel))
                                {
                                    byte[] ksvRaw = LpkV4.Extract(lpkStream, rec, lpkIdx.DataBegin, lpkDigits, lpkNonce);
                                    string safeTrack = SanitizeFileToken(sub.TrackId);
                                    string copyName = string.Format("stage{0:D2}_{1}.ksv", st.StageNumber,
                                        string.IsNullOrEmpty(safeTrack) ? ("sub" + (int)sub.Kind) : safeTrack);
                                    string dst = EnsureUniqueFilePath(ksvBundleDir, copyName);
                                    File.WriteAllBytes(dst, ksvRaw);
                                    existingRel = Path.Combine("ksvs", Path.GetFileName(dst));
                                    if (!string.IsNullOrEmpty(md5))
                                        md5ToRelPath[md5] = existingRel;
                                    exportedKsvFiles++;
                                }
                                savedKsvPath = existingRel;
                            }
                        }

                        item.SubStages.Add(new PresetSubStageItem
                        {
                            SubIndex = (int)sub.Kind,
                            TrackId = sub.TrackId,
                            Laps = sub.Laps,
                            CharacterName = sub.CharacterName,
                            KartId = sub.KartId,
                            CharacterId = sub.CharacterId,
                            UniformId = sub.UniformId,
                            ColorId = sub.ColorId,
                            DyeId = sub.DyeId,
                            Distance = sub.Distance,
                            StartOffset = sub.StartOffset,
                            KsvPath = savedKsvPath
                        });
                    }
                    doc.Stages.Add(item);
                    exportedStages++;
                }

                var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
                string json = PrettyJson(ser.Serialize(doc));
                File.WriteAllText(jsonPath, json, new UTF8Encoding(false));
                return exportedStages;
            }
            finally
            {
                lpkStream?.Dispose();
            }
        }

        /// <summary>
        /// 导入单个 .zip 便携方案包，自动解压到临时缓存目录并解析全部关卡与 KSV 路径。
        /// </summary>
        public static PresetDocument ImportPresetZip(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
                throw new FileNotFoundException("找不到方案压缩包。", zipPath);

            string cacheRoot = Path.Combine(Path.GetTempPath(), "KartRiderChallengerTool_Imports");
            Directory.CreateDirectory(cacheRoot);
            CleanupOldTempImports(cacheRoot);

            string extractDir = Path.Combine(cacheRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(extractDir);
            string fullExtractRoot = Path.GetFullPath(extractDir).TrimEnd('\\', '/') + "\\";

            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string rel = entry.FullName.Replace('/', '\\').TrimStart('\\');
                    string destPath = Path.GetFullPath(Path.Combine(extractDir, rel));
                    if (!destPath.StartsWith(fullExtractRoot, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("方案包内包含非法路径: " + entry.FullName);

                    string parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    entry.ExtractToFile(destPath, true);
                }
            }

            string jsonPath = Path.Combine(extractDir, "preset.json");
            if (!File.Exists(jsonPath))
            {
                string[] jsons = Directory.GetFiles(extractDir, "*.json", SearchOption.AllDirectories);
                if (jsons.Length == 0)
                    throw new InvalidDataException("压缩包中未找到方案配置文件 (preset.json)。");
                jsonPath = jsons[0];
            }

            string json = File.ReadAllText(jsonPath, Encoding.UTF8);
            var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            PresetDocument doc = ser.Deserialize<PresetDocument>(json);
            if (doc == null || doc.Stages == null)
                throw new InvalidDataException("无效的方案配置文件。");

            string baseDir = Path.GetDirectoryName(Path.GetFullPath(jsonPath)) ?? string.Empty;
            foreach (var st in doc.Stages)
            {
                if (st.SubStages == null) continue;
                foreach (var sub in st.SubStages)
                {
                    if (!string.IsNullOrWhiteSpace(sub.KsvPath) && !Path.IsPathRooted(sub.KsvPath))
                        sub.KsvPath = Path.GetFullPath(Path.Combine(baseDir, sub.KsvPath));
                }
            }
            return doc;
        }

        private static void CleanupOldTempImports(string cacheRoot)
        {
            try
            {
                DateTime cutoff = DateTime.Now.AddHours(-12);
                foreach (string dir in Directory.GetDirectories(cacheRoot))
                {
                    if (Directory.GetCreationTime(dir) < cutoff)
                    {
                        try { Directory.Delete(dir, true); } catch { }
                    }
                }
            }
            catch { }
        }

        private static string SanitizeFileToken(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (char c in text.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
            }
            return sb.ToString();
        }

        private static string EnsureUniqueFilePath(string dir, string preferredFileName)
        {
            string full = Path.Combine(dir, preferredFileName);
            if (!File.Exists(full)) return full;
            string stem = Path.GetFileNameWithoutExtension(preferredFileName);
            string ext = Path.GetExtension(preferredFileName);
            for (int n = 2; n < 999; n++)
            {
                string cand = Path.Combine(dir, string.Format("{0}_{1}{2}", stem, n, ext));
                if (!File.Exists(cand)) return cand;
            }
            return Path.Combine(dir, stem + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        private static string TryMakePortablePath(string baseDir, string targetPath)
        {
            if (string.IsNullOrWhiteSpace(targetPath)) return string.Empty;
            try
            {
                string fullBase = Path.GetFullPath(baseDir).TrimEnd('\\', '/') + "\\";
                string fullTarget = Path.GetFullPath(targetPath);
                if (!string.Equals(Path.GetPathRoot(fullBase), Path.GetPathRoot(fullTarget), StringComparison.OrdinalIgnoreCase))
                    return fullTarget;

                var baseUri = new Uri(fullBase);
                var targetUri = new Uri(fullTarget);
                string rel = Uri.UnescapeDataString(baseUri.MakeRelativeUri(targetUri).ToString()).Replace('/', '\\');
                // 仅当相对路径跳出不超过 2 层父目录时使用相对路径
                if (!rel.StartsWith(@"..\..\..\"))
                    return rel;
                return fullTarget;
            }
            catch
            {
                return targetPath;
            }
        }

        private static string PrettyJson(string raw)
        {
            var sb = new StringBuilder(raw.Length * 2);
            int indent = 0;
            bool inString = false;
            bool escape = false;
            foreach (char ch in raw)
            {
                if (escape)
                {
                    sb.Append(ch);
                    escape = false;
                    continue;
                }
                if (ch == '\\' && inString)
                {
                    sb.Append(ch);
                    escape = true;
                    continue;
                }
                if (ch == '"')
                {
                    inString = !inString;
                    sb.Append(ch);
                    continue;
                }
                if (inString)
                {
                    sb.Append(ch);
                    continue;
                }

                switch (ch)
                {
                    case '{':
                    case '[':
                        sb.Append(ch);
                        sb.AppendLine();
                        indent++;
                        sb.Append(new string(' ', indent * 2));
                        break;
                    case '}':
                    case ']':
                        sb.AppendLine();
                        indent = Math.Max(0, indent - 1);
                        sb.Append(new string(' ', indent * 2));
                        sb.Append(ch);
                        break;
                    case ',':
                        sb.Append(ch);
                        sb.AppendLine();
                        sb.Append(new string(' ', indent * 2));
                        break;
                    case ':':
                        sb.Append(": ");
                        break;
                    default:
                        if (!char.IsWhiteSpace(ch)) sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
