using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace KartRiderChallengerTool.Core
{
    public sealed class TrackMeta
    {
        public string TrackId { get; set; }
        public string DisplayName { get; set; }
        public string ThemeKey { get; set; }
        public string ThemeName { get; set; }
        public int? DefaultLaps { get; set; }
        public bool IsReverse => !string.IsNullOrEmpty(TrackId) && TrackId.EndsWith("_rvs", StringComparison.OrdinalIgnoreCase);
        public string StandardKsvFileName => string.IsNullOrEmpty(TrackId) ? string.Empty : TrackId + "_7.ksv";
    }

    public sealed class ThemeSummary
    {
        public string ThemeKey { get; set; }
        public string ThemeName { get; set; }
        public int Count { get; set; }
        public override string ToString() => string.Format("{0} ({1})", ThemeName, Count);
    }

    /// <summary>
    /// 从游戏客户端自身的 Data\*.lpk 读取 trackLocale@{region}.xml 与 track@zz.xml，
    /// 提供全部官方地图中文名、主题归类、官方圈数以及计时 KSV 文件名对照能力。
    /// </summary>
    public sealed class TrackCatalog
    {
        private readonly Dictionary<string, TrackMeta> _tracks =
            new Dictionary<string, TrackMeta>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, string> _dynamicThemeNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 跑跑卡丁车国服官方主题前缀 -> 中文主题名（未知新主题会自动从赛道名前缀动态推断）
        private static readonly Dictionary<string, string> KnownThemeNames =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["village"] = "城镇",
                ["forest"] = "森林",
                ["desert"] = "沙漠",
                ["ice"] = "冰河",
                ["tomb"] = "墓地",
                ["mine"] = "矿山",
                ["northeu"] = "太空",
                ["factory"] = "工厂",
                ["pirate"] = "海盗",
                ["fairy"] = "童话世界",
                ["moonhill"] = "月光之城",
                ["gold"] = "黄金文明",
                ["china"] = "龙行华夏",
                ["castle"] = "大城堡",
                ["wkc"] = "WKC",
                ["brodi"] = "未来工厂",
                ["beach"] = "滨海大道",
                ["nemo"] = "像素世界",
                ["jurassic"] = "侏罗纪",
                ["world"] = "环游世界",
                ["sword"] = "刀剑",
                ["god"] = "神之国度",
                ["abyss"] = "深渊之都",
                ["camelot"] = "亚瑟传说",
                ["olympos"] = "奥林匹斯",
                ["korea"] = "韩国主题",
                ["maple"] = "冒险岛",
                ["mabi"] = "洛奇",
                ["panda"] = "熊猫",
                ["fengshen"] = "封神传说",
                ["mechanic"] = "机械",
                ["nymph"] = "精灵",
                ["steam"] = "1920",
                ["park"] = "跑跑游乐场",
                ["transformer"] = "变形金刚",
                ["xyy"] = "喜羊羊"
            };

        public int Count => _tracks.Count;

        public static string GetSpeedDisplayName(int speed)
        {
            switch (speed)
            {
                case 7: return "标准";
                case 6: return "真无限";
                case 3: return "慢速 S0";
                case 0: return "普通 S1";
                case 1: return "快速 S2";
                case 2: return "高速 S3";
                case 4: return "无限加速";
                case 5: return "特殊速度";
                default: return "速度" + speed;
            }
        }

        public static string ExtractThemeKey(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return "other";
            int idx = trackId.IndexOf('_');
            string prefix = idx > 0 ? trackId.Substring(0, idx) : trackId;
            return prefix.Trim().ToLowerInvariant();
        }

        public string GetThemeDisplayName(string themeKey)
        {
            if (string.IsNullOrWhiteSpace(themeKey)) return "其他主题";
            string key = themeKey.Trim().ToLowerInvariant();
            if (KnownThemeNames.TryGetValue(key, out string known)) return known;
            if (_dynamicThemeNames.TryGetValue(key, out string dyn) && !string.IsNullOrWhiteSpace(dyn)) return dyn;
            return key;
        }

        public TrackMeta GetTrack(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return null;
            _tracks.TryGetValue(trackId.Trim(), out TrackMeta meta);
            return meta;
        }

        public string GetDisplayName(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return string.Empty;
            if (_tracks.TryGetValue(trackId.Trim(), out TrackMeta meta) && !string.IsNullOrWhiteSpace(meta.DisplayName))
                return meta.DisplayName;
            return string.Empty;
        }

        public int GetSuggestedLaps(string trackId, int fallback = 2)
        {
            if (!string.IsNullOrWhiteSpace(trackId) && _tracks.TryGetValue(trackId.Trim(), out TrackMeta meta) && meta.DefaultLaps.HasValue && meta.DefaultLaps.Value > 0)
                return meta.DefaultLaps.Value;

            if (!string.IsNullOrEmpty(trackId))
            {
                string upper = trackId.ToUpperInvariant();
                if (upper.Contains("_I")) return 3;
                if (upper.Contains("_C")) return 1;
            }
            return fallback;
        }

        public void LearnLapsHint(string trackId, int laps)
        {
            if (string.IsNullOrWhiteSpace(trackId) || laps <= 0) return;
            string key = trackId.Trim();
            if (!_tracks.TryGetValue(key, out TrackMeta meta))
            {
                string tk = ExtractThemeKey(key);
                meta = new TrackMeta { TrackId = key, ThemeKey = tk, ThemeName = GetThemeDisplayName(tk) };
                _tracks[key] = meta;
            }
            if (!meta.DefaultLaps.HasValue)
                meta.DefaultLaps = laps;
        }

        public IEnumerable<TrackMeta> AllTracks => _tracks.Values;

        public List<ThemeSummary> GetAllThemes()
        {
            return _tracks.Values
                .GroupBy(t => t.ThemeKey ?? "other", StringComparer.OrdinalIgnoreCase)
                .Select(g => new ThemeSummary
                {
                    ThemeKey = g.Key,
                    ThemeName = GetThemeDisplayName(g.Key),
                    Count = g.Count()
                })
                .OrderBy(t => t.ThemeName, StringComparer.CurrentCulture)
                .ToList();
        }

        public static TrackCatalog LoadFromGameDir(string gameDir, string regionCode, Action<string> log = null)
        {
            var catalog = new TrackCatalog();
            string dataDir = Path.Combine(gameDir, "Data");
            if (!Directory.Exists(dataDir)) return catalog;

            string localeTarget = "tracklocale@" + (string.IsNullOrWhiteSpace(regionCode) ? "cn" : regionCode.ToLowerInvariant()) + ".xml";
            bool foundLocale = false;
            bool foundTrackZz = false;

            string[] lpkFiles = Directory.GetFiles(dataDir, "*.lpk");
            Array.Sort(lpkFiles, StringComparer.OrdinalIgnoreCase);

            foreach (string lpkPath in lpkFiles)
            {
                if (foundLocale && foundTrackZz) break;
                string fileName = Path.GetFileName(lpkPath);
                try
                {
                    using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        LpkIndex idx = LpkV4.Decode(fs, fileName);
                        LpkRecord localeRec = null;
                        LpkRecord zzRec = null;

                        for (int i = 0; i < idx.Records.Count; i++)
                        {
                            string p = idx.Records[i].Path;
                            if (p.IndexOf("/common/", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            if (!foundLocale && p.EndsWith(localeTarget, StringComparison.OrdinalIgnoreCase))
                                localeRec = idx.Records[i];
                            else if (!foundTrackZz && p.EndsWith("track@zz.xml", StringComparison.OrdinalIgnoreCase))
                                zzRec = idx.Records[i];
                        }

                        if (localeRec != null || zzRec != null)
                        {
                            LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);
                            if (localeRec != null)
                            {
                                byte[] raw = LpkV4.Extract(fs, localeRec, idx.DataBegin, digits, nonce16);
                                catalog.ParseTrackXml(raw, true);
                                foundLocale = true;
                                log?.Invoke("已加载赛道名称库: " + fileName + " -> " + localeRec.Path);
                            }
                            if (zzRec != null)
                            {
                                byte[] raw = LpkV4.Extract(fs, zzRec, idx.DataBegin, digits, nonce16);
                                catalog.ParseTrackXml(raw, false);
                                foundTrackZz = true;
                                log?.Invoke("已加载赛道定义表: " + fileName + " -> " + zzRec.Path);
                            }
                        }
                    }
                }
                catch
                {
                }
            }

            // 补全所有条目的 ThemeName
            foreach (var meta in catalog._tracks.Values)
            {
                meta.ThemeKey = ExtractThemeKey(meta.TrackId);
                meta.ThemeName = catalog.GetThemeDisplayName(meta.ThemeKey);
            }

            return catalog;
        }

        private void ParseTrackXml(byte[] rawBytes, bool isLocale)
        {
            string xmlText = DecodeXmlBytes(rawBytes);
            var doc = new XmlDocument();
            doc.LoadXml(xmlText);

            var baseNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (!(node is XmlElement el)) continue;
                string tag = el.Name;
                if (string.Equals(tag, "track", StringComparison.OrdinalIgnoreCase))
                {
                    string id = GetAttr(el, "id");
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    string name = GetAttr(el, "name");
                    int? laps = TryParseInt(GetAttr(el, "maxLap")) ?? TryParseInt(GetAttr(el, "laps")) ?? TryParseInt(GetAttr(el, "lap"));

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        baseNames[id] = name;
                        LearnDynamicThemeName(id, name);
                    }

                    Upsert(id, isLocale ? name : null, laps);
                }
            }

            foreach (XmlNode node in doc.GetElementsByTagName("*"))
            {
                if (!(node is XmlElement el)) continue;
                string tag = el.Name;
                if (string.Equals(tag, "track_rvs", StringComparison.OrdinalIgnoreCase))
                {
                    string refId = GetAttr(el, "refId");
                    if (string.IsNullOrWhiteSpace(refId)) continue;
                    string variantId = refId + "_rvs";
                    string name = baseNames.TryGetValue(refId, out string bn) ? "[反]" + bn : GetAttr(el, "name");
                    int? laps = TryParseInt(GetAttr(el, "maxLap")) ?? TryParseInt(GetAttr(el, "laps"));
                    if (!laps.HasValue && _tracks.TryGetValue(refId, out TrackMeta bm)) laps = bm.DefaultLaps;
                    Upsert(variantId, isLocale ? name : null, laps);
                }
                else if (string.Equals(tag, "track_crz", StringComparison.OrdinalIgnoreCase))
                {
                    string refId = GetAttr(el, "refId");
                    if (string.IsNullOrWhiteSpace(refId)) continue;
                    string variantId = refId + "_crz";
                    string name = GetAttr(el, "name");
                    if (string.IsNullOrWhiteSpace(name) && baseNames.TryGetValue(refId, out string bn))
                        name = bn;
                    int? laps = TryParseInt(GetAttr(el, "maxLap")) ?? TryParseInt(GetAttr(el, "laps"));
                    if (!laps.HasValue && _tracks.TryGetValue(refId, out TrackMeta bm)) laps = bm.DefaultLaps;
                    Upsert(variantId, isLocale ? name : null, laps);
                }
            }
        }

        private void LearnDynamicThemeName(string trackId, string displayName)
        {
            string tk = ExtractThemeKey(trackId);
            if (KnownThemeNames.ContainsKey(tk) || _dynamicThemeNames.ContainsKey(tk)) return;
            if (string.IsNullOrWhiteSpace(displayName)) return;
            string cleaned = displayName.Trim();
            if (cleaned.StartsWith("[")) return;
            int spaceIdx = cleaned.IndexOf(' ');
            if (spaceIdx > 0 && spaceIdx <= 12)
            {
                _dynamicThemeNames[tk] = cleaned.Substring(0, spaceIdx).Trim();
            }
        }

        private void Upsert(string id, string name, int? laps)
        {
            if (!_tracks.TryGetValue(id, out TrackMeta meta))
            {
                string tk = ExtractThemeKey(id);
                meta = new TrackMeta { TrackId = id, ThemeKey = tk, ThemeName = GetThemeDisplayName(tk) };
                _tracks[id] = meta;
            }
            if (!string.IsNullOrWhiteSpace(name))
                meta.DisplayName = name;
            if (laps.HasValue && laps.Value > 0)
                meta.DefaultLaps = laps.Value;
        }

        private static string GetAttr(XmlElement el, string name)
        {
            string v = el.GetAttribute(name);
            if (!string.IsNullOrEmpty(v)) return v.Trim();
            foreach (XmlAttribute attr in el.Attributes)
            {
                if (string.Equals(attr.Name, name, StringComparison.OrdinalIgnoreCase))
                    return (attr.Value ?? string.Empty).Trim();
            }
            return string.Empty;
        }

        private static int? TryParseInt(string s)
        {
            if (int.TryParse(s, out int v) && v > 0) return v;
            return null;
        }

        public static string DecodeXmlBytes(byte[] bytes)
        {
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
