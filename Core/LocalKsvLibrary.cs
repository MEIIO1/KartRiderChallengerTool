using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace KartRiderChallengerTool.Core
{
    public sealed class LocalKsvRecord
    {
        public string FilePath { get; set; }
        public string FileName { get; set; }
        public string FileMd5 { get; set; }
        public DateTime LastWriteTime { get; set; }
        public string TrackId { get; set; }
        public string TrackDisplayName { get; set; }
        public string ThemeKey { get; set; }
        public string ThemeName { get; set; }
        public int SuggestedLaps { get; set; }
        public int BestTimeMs { get; set; }
        public string FormattedTime { get; set; }
        public string RiderName { get; set; }
        public int Speed { get; set; }
        public string SpeedName { get; set; }
        public int? KartId { get; set; }
        public int? CharacterId { get; set; }
        public int? UniformId { get; set; }
        public int? ColorId { get; set; }
        public int? DyeId { get; set; }

        public string DisplayLabel
        {
            get
            {
                string name = !string.IsNullOrWhiteSpace(TrackDisplayName) ? TrackDisplayName : TrackId;
                return string.Format("{0}  [{1} · {2}]", name, FormattedTime, SpeedName);
            }
        }
    }

    /// <summary>
    /// 自动扫描本机计时赛 .ksv 录像库，按主题 -> 赛道组织（仅列出实际拥有计时录像的主题和赛道）。
    /// </summary>
    public sealed class LocalKsvLibrary
    {
        public string ScannedFolder { get; private set; } = string.Empty;
        public List<LocalKsvRecord> Records { get; } = new List<LocalKsvRecord>();
        public int InvalidFileCount { get; private set; }

        public int DistinctTrackCount =>
            Records.Select(r => r.TrackId).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        public int DistinctThemeCount =>
            Records.Select(r => r.ThemeKey).Distinct(StringComparer.OrdinalIgnoreCase).Count();

        public static LocalKsvLibrary ScanFolder(string folderPath, TrackCatalog catalog)
        {
            var lib = new LocalKsvLibrary { ScannedFolder = folderPath ?? string.Empty };
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                return lib;

            string[] files = Directory.GetFiles(folderPath, "*.ksv", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);

            foreach (string file in files)
            {
                KsvInfo info = KsvInspector.InspectFile(file);
                if (!info.IsValid || string.IsNullOrWhiteSpace(info.TrackId))
                {
                    lib.InvalidFileCount++;
                    continue;
                }

                string trackId = info.TrackId.Trim();
                string themeKey = TrackCatalog.ExtractThemeKey(trackId);
                string themeName = catalog != null ? catalog.GetThemeDisplayName(themeKey) : themeKey;
                string trackName = catalog != null ? catalog.GetDisplayName(trackId) : string.Empty;
                int laps = catalog != null ? catalog.GetSuggestedLaps(trackId, 2) : 2;

                lib.Records.Add(new LocalKsvRecord
                {
                    FilePath = file,
                    FileName = Path.GetFileName(file),
                    FileMd5 = LpkV4.ComputeFileMd5Hex(file),
                    LastWriteTime = File.GetLastWriteTime(file),
                    TrackId = trackId,
                    TrackDisplayName = string.IsNullOrWhiteSpace(trackName) ? trackId : trackName,
                    ThemeKey = themeKey,
                    ThemeName = themeName,
                    SuggestedLaps = laps,
                    BestTimeMs = info.BestTimeMs,
                    FormattedTime = info.FormattedTime,
                    RiderName = info.RiderName ?? string.Empty,
                    Speed = info.Speed,
                    SpeedName = TrackCatalog.GetSpeedDisplayName(info.Speed),
                    KartId = info.KartId,
                    CharacterId = info.CharacterId,
                    UniformId = info.UniformId,
                    ColorId = info.ColorId,
                    DyeId = info.DyeId
                });
            }

            lib.Records.Sort((a, b) =>
            {
                int c = string.Compare(a.ThemeName, b.ThemeName, StringComparison.CurrentCulture);
                if (c != 0) return c;
                c = string.Compare(a.TrackDisplayName, b.TrackDisplayName, StringComparison.CurrentCulture);
                if (c != 0) return c;
                return a.BestTimeMs.CompareTo(b.BestTimeMs);
            });

            return lib;
        }

        /// <summary>仅返回本机实际拥有计时记录的主题列表。</summary>
        public List<ThemeSummary> GetAvailableThemes()
        {
            return Records
                .GroupBy(r => r.ThemeKey, StringComparer.OrdinalIgnoreCase)
                .Select(g => new ThemeSummary
                {
                    ThemeKey = g.Key,
                    ThemeName = g.First().ThemeName,
                    Count = g.Count()
                })
                .OrderBy(t => t.ThemeName, StringComparer.CurrentCulture)
                .ToList();
        }

        /// <summary>返回指定主题下本机实际拥有的计时录像列表。</summary>
        public List<LocalKsvRecord> GetRecordsByTheme(string themeKey)
        {
            if (string.IsNullOrWhiteSpace(themeKey)) return new List<LocalKsvRecord>();
            return Records
                .Where(r => string.Equals(r.ThemeKey, themeKey, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public List<LocalKsvRecord> GetRecordsByTrackId(string trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId)) return new List<LocalKsvRecord>();
            return Records
                .Where(r => string.Equals(r.TrackId, trackId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }
}
