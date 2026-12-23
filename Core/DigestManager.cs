using System;
using System.IO;
using System.Text;

namespace KartRiderChallengerTool.Core
{
    /// <summary>
    /// 安全管理 Data\digest.md5：仅更新改动过的 LPK 对应行，保留其余所有校验行与格式（ASCII + CRLF）。
    /// </summary>
    public static class DigestManager
    {
        public static void EnsureBackup(string gameDir)
        {
            string digestPath = Path.Combine(gameDir, "Data", "digest.md5");
            if (!File.Exists(digestPath)) return;

            string backupDir = Path.Combine(gameDir, "Backup");
            Directory.CreateDirectory(backupDir);
            string backupDigest = Path.Combine(backupDir, "digest.md5.orig");
            if (!File.Exists(backupDigest))
            {
                File.Copy(digestPath, backupDigest, false);
            }
        }

        /// <summary>
        /// 更新 digest.md5 中指定 LPK 文件名的 MD5 值；若找不到该行则抛出异常。
        /// </summary>
        public static string UpdateLpkMd5(string gameDir, string lpkFileName, string newMd5Hex)
        {
            string digestPath = Path.Combine(gameDir, "Data", "digest.md5");
            if (!File.Exists(digestPath))
                throw new FileNotFoundException("找不到客户端校验清单 Data\\digest.md5", digestPath);

            EnsureBackup(gameDir);

            string targetSuffix = "*" + lpkFileName;
            string[] lines = File.ReadAllLines(digestPath, Encoding.ASCII);
            bool found = false;
            string oldMd5 = string.Empty;

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                int starIdx = trimmed.IndexOf('*');
                if (starIdx > 0)
                {
                    string name = trimmed.Substring(starIdx + 1);
                    if (string.Equals(name, lpkFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        oldMd5 = trimmed.Substring(0, starIdx).Trim();
                        // 保持原有的文件名大小写
                        lines[i] = newMd5Hex.ToLowerInvariant() + " *" + name;
                        found = true;
                        break;
                    }
                }
            }

            if (!found)
                throw new InvalidOperationException("Data\\digest.md5 中未找到条目: " + targetSuffix);

            string tmpPath = digestPath + ".tmp";
            string content = string.Join("\r\n", lines) + "\r\n";
            File.WriteAllText(tmpPath, content, Encoding.ASCII);
            if (File.Exists(digestPath))
                File.Delete(digestPath);
            File.Move(tmpPath, digestPath);

            return oldMd5;
        }

        public static string GetRecordedMd5(string gameDir, string lpkFileName)
        {
            string digestPath = Path.Combine(gameDir, "Data", "digest.md5");
            if (!File.Exists(digestPath)) return string.Empty;
            foreach (string line in File.ReadAllLines(digestPath, Encoding.ASCII))
            {
                string trimmed = line.Trim();
                int starIdx = trimmed.IndexOf('*');
                if (starIdx > 0)
                {
                    string name = trimmed.Substring(starIdx + 1);
                    if (string.Equals(name, lpkFileName, StringComparison.OrdinalIgnoreCase))
                        return trimmed.Substring(0, starIdx).Trim().ToLowerInvariant();
                }
            }
            return string.Empty;
        }
    }
}
