using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace KartRiderChallengerTool.Core
{
    public sealed class ChallengerProgressData
    {
        public int ClearedStages { get; set; } = 0;
        public string UnlockRule { get; set; } = "AnySub"; // "AnySub" or "AllThree"
        public int[] SubClearMasks { get; set; } = new int[40];
    }

    public sealed class ModStatusInfo
    {
        public bool HasLauncher { get; set; }
        public bool ModDllInstalled { get; set; }
        public bool EnableModInSettings { get; set; }
        public bool IsFullyActive => ModDllInstalled && EnableModInSettings;
        public string ActivePlayerName { get; set; } = string.Empty;
        public List<string> ProfileNames { get; set; } = new List<string>();
    }

    /// <summary>
    /// 管理 Launcher_V2 挑战者真闯关插件（Mods\ChallengerProgressMod.dll）的部署、开关与玩家进度存档读写。
    /// </summary>
    public static class ProgressionManager
    {
        public const string ModFileName = "ChallengerProgressMod.dll";
        private const string EmbeddedResourceName = "KartRiderChallengerTool.ChallengerProgressMod.dll";

        public static ModStatusInfo InspectStatus(string gameDir)
        {
            var info = new ModStatusInfo();
            if (string.IsNullOrWhiteSpace(gameDir) || !Directory.Exists(gameDir))
                return info;

            info.HasLauncher = File.Exists(Path.Combine(gameDir, "Launcher.exe"));
            info.ModDllInstalled = File.Exists(Path.Combine(gameDir, "Mods", ModFileName));

            string settingsPath = Path.Combine(gameDir, "Profile", "Settings.json");
            if (File.Exists(settingsPath))
            {
                try
                {
                    string txt = File.ReadAllText(settingsPath, Encoding.UTF8);
                    info.EnableModInSettings = Regex.IsMatch(txt, @"""EnableMod""\s*:\s*true", RegexOptions.IgnoreCase);
                    var mName = Regex.Match(txt, @"""Name""\s*:\s*""([^""]+)""");
                    if (mName.Success) info.ActivePlayerName = mName.Groups[1].Value.Trim();
                }
                catch { }
            }

            string profileRoot = Path.Combine(gameDir, "Profile");
            var names = new List<string>();
            if (Directory.Exists(profileRoot))
            {
                foreach (string dir in Directory.GetDirectories(profileRoot))
                {
                    string n = Path.GetFileName(dir);
                    if (!string.IsNullOrWhiteSpace(n) && !names.Contains(n))
                        names.Add(n);
                }
            }
            if (!string.IsNullOrWhiteSpace(info.ActivePlayerName) && !names.Contains(info.ActivePlayerName))
                names.Insert(0, info.ActivePlayerName);
            else if (!string.IsNullOrWhiteSpace(info.ActivePlayerName))
            {
                names.Remove(info.ActivePlayerName);
                names.Insert(0, info.ActivePlayerName);
            }
            if (names.Count == 0) names.Add("Default");
            info.ProfileNames = names;

            return info;
        }

        public static bool HasEmbeddedModDll()
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName) != null;
        }

        /// <summary>
        /// 一键部署 Mods\ChallengerProgressMod.dll 并在 Profile\Settings.json 中启用 EnableMod。
        /// </summary>
        public static void InstallAndEnableMod(string gameDir)
        {
            byte[] dllBytes;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName))
            {
                if (s == null)
                    throw new InvalidOperationException("当前程序未内嵌 ChallengerProgressMod.dll 资源。");
                using (var ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    dllBytes = ms.ToArray();
                }
            }

            string modsDir = Path.Combine(gameDir, "Mods");
            Directory.CreateDirectory(modsDir);
            string dstDll = Path.Combine(modsDir, ModFileName);
            File.WriteAllBytes(dstDll, dllBytes);

            SetEnableModInSettings(gameDir, true);
        }

        /// <summary>
        /// 卸载 Mods\ChallengerProgressMod.dll（恢复启动器默认 40 关全通）。
        /// </summary>
        public static void UninstallMod(string gameDir)
        {
            string dstDll = Path.Combine(gameDir, "Mods", ModFileName);
            if (File.Exists(dstDll))
                File.Delete(dstDll);
        }

        private static void SetEnableModInSettings(string gameDir, bool enable)
        {
            string settingsPath = Path.Combine(gameDir, "Profile", "Settings.json");
            if (!File.Exists(settingsPath)) return;

            string txt = File.ReadAllText(settingsPath, Encoding.UTF8);
            string val = enable ? "true" : "false";
            string updated;
            if (Regex.IsMatch(txt, @"""EnableMod""\s*:\s*(true|false)", RegexOptions.IgnoreCase))
            {
                updated = Regex.Replace(txt, @"(""EnableMod""\s*:\s*)(true|false)", "${1}" + val, RegexOptions.IgnoreCase);
            }
            else
            {
                int lastBrace = txt.LastIndexOf('}');
                if (lastBrace > 0)
                    updated = txt.Substring(0, lastBrace).TrimEnd() + ",\r\n  \"EnableMod\": " + val + "\r\n}\r\n";
                else
                    updated = txt;
            }
            File.WriteAllText(settingsPath, updated, new UTF8Encoding(false));
        }

        public static string GetProgressFilePath(string gameDir, string playerName)
        {
            string safe = string.IsNullOrWhiteSpace(playerName) ? "Default" : playerName.Trim();
            foreach (char c in Path.GetInvalidFileNameChars()) safe = safe.Replace(c, '_');
            string dir = Path.Combine(gameDir, "Profile", safe);
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "ChallengerProgress.json");
        }

        public static ChallengerProgressData LoadProgress(string gameDir, string playerName)
        {
            string path = GetProgressFilePath(gameDir, playerName);
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var data = ser.Deserialize<ChallengerProgressData>(json);
                    if (data != null)
                    {
                        if (data.SubClearMasks == null || data.SubClearMasks.Length != 40)
                        {
                            var fixedArr = new int[40];
                            if (data.SubClearMasks != null)
                                Array.Copy(data.SubClearMasks, fixedArr, Math.Min(40, data.SubClearMasks.Length));
                            data.SubClearMasks = fixedArr;
                        }
                        data.ClearedStages = Math.Max(0, Math.Min(40, data.ClearedStages));
                        if (string.IsNullOrWhiteSpace(data.UnlockRule)) data.UnlockRule = "AnySub";
                        return data;
                    }
                }
            }
            catch { }

            return new ChallengerProgressData { ClearedStages = 0, UnlockRule = "AnySub", SubClearMasks = new int[40] };
        }

        public static void SaveProgress(string gameDir, string playerName, ChallengerProgressData data)
        {
            data.ClearedStages = Math.Max(0, Math.Min(40, data.ClearedStages));
            if (data.SubClearMasks == null || data.SubClearMasks.Length != 40)
                data.SubClearMasks = new int[40];

            // 同步各关小关掩码：保留已实战获得的星级，手动拉进度新增的通关默认 3 星(7)，未通关的清零
            for (int i = 0; i < 40; i++)
            {
                if (i < data.ClearedStages)
                {
                    if ((data.SubClearMasks[i] & 0x07) == 0)
                        data.SubClearMasks[i] = 7;
                }
                else if (i > data.ClearedStages || (i == data.ClearedStages && string.Equals(data.UnlockRule, "AnySub", StringComparison.OrdinalIgnoreCase)))
                {
                    data.SubClearMasks[i] = 0;
                }
            }

            string path = GetProgressFilePath(gameDir, playerName);
            var ser = new JavaScriptSerializer();
            string raw = ser.Serialize(data);
            File.WriteAllText(path, PrettyPrintSimpleJson(raw), new UTF8Encoding(false));
        }

        private static string PrettyPrintSimpleJson(string raw)
        {
            var sb = new StringBuilder(raw.Length * 2);
            int indent = 0;
            bool inStr = false;
            bool esc = false;
            foreach (char ch in raw)
            {
                if (esc) { sb.Append(ch); esc = false; continue; }
                if (ch == '\\' && inStr) { sb.Append(ch); esc = true; continue; }
                if (ch == '"') { inStr = !inStr; sb.Append(ch); continue; }
                if (inStr) { sb.Append(ch); continue; }
                if (ch == '{') { sb.Append("{\r\n"); indent++; sb.Append(new string(' ', indent * 2)); }
                else if (ch == '}') { sb.Append("\r\n"); indent = Math.Max(0, indent - 1); sb.Append(new string(' ', indent * 2)); sb.Append('}'); }
                else if (ch == ',') { sb.Append(",\r\n"); sb.Append(new string(' ', indent * 2)); }
                else if (ch == ':') { sb.Append(": "); }
                else if (!char.IsWhiteSpace(ch)) { sb.Append(ch); }
            }
            return sb.ToString();
        }
    }
}
