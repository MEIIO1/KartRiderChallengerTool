using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace KartRiderChallengerTool.Core
{
    public sealed class NamedItem
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public string DisplayText => Id == 0
            ? (string.IsNullOrEmpty(Name) ? "默认 / 无 (0)" : Name + " (0)")
            : string.Format("{0} ({1})", string.IsNullOrEmpty(Name) ? ("未知 #" + Id) : Name, Id);
        public override string ToString() => DisplayText;
    }

    /// <summary>
    /// 从游戏客户端自身的 Data\*.lpk 读取 zeta_/{region}/shop/data/item.kml，
    /// 提供全部官方车辆、角色、服装、车身喷漆、人物染色剂的中文名称映射。
    /// </summary>
    public sealed class ItemCatalog
    {
        // 官方 itemCatId 分类编号
        private const int CatCharacter = 1;
        private const int CatColorPaint = 2;
        private const int CatKart = 3;
        private const int CatUniform = 18;
        private const int CatDye = 70;

        public Dictionary<int, string> Karts { get; } = new Dictionary<int, string>();
        public Dictionary<int, string> Characters { get; } = new Dictionary<int, string>();
        public Dictionary<int, string> Uniforms { get; } = new Dictionary<int, string>();
        public Dictionary<int, string> Colors { get; } = new Dictionary<int, string>();
        public Dictionary<int, string> Dyes { get; } = new Dictionary<int, string>();

        public int TotalCount => Karts.Count + Characters.Count + Uniforms.Count + Colors.Count + Dyes.Count;

        public string GetKartDisplay(int id) => FormatItem(Karts, id, "默认车辆");
        public string GetCharacterDisplay(int id) => FormatItem(Characters, id, "默认角色");
        public string GetUniformDisplay(int id) => FormatItem(Uniforms, id, "默认 / 无服装");
        public string GetColorDisplay(int id) => FormatItem(Colors, id, "原厂颜色");
        public string GetDyeDisplay(int id) => FormatItem(Dyes, id, "默认 / 无染色");

        public string GetKartNameOnly(int id) => Karts.TryGetValue(id, out string n) ? n : (id == 0 ? "默认" : "#" + id);
        public string GetCharacterNameOnly(int id) => Characters.TryGetValue(id, out string n) ? n : (id == 0 ? "默认" : "#" + id);

        public List<NamedItem> GetSortedList(Dictionary<int, string> dict, string zeroLabel)
        {
            var list = new List<NamedItem>(dict.Count + 1);
            if (!string.IsNullOrEmpty(zeroLabel))
                list.Add(new NamedItem { Id = 0, Name = zeroLabel });
            foreach (var kv in dict.OrderBy(x => x.Key))
            {
                if (kv.Key == 0) continue;
                list.Add(new NamedItem { Id = kv.Key, Name = kv.Value });
            }
            return list;
        }

        private static string FormatItem(Dictionary<int, string> dict, int id, string zeroLabel)
        {
            if (id == 0) return zeroLabel + " (0)";
            if (dict.TryGetValue(id, out string name) && !string.IsNullOrWhiteSpace(name))
                return string.Format("{0} ({1})", name, id);
            return string.Format("未知 #{0}", id);
        }

        public static ItemCatalog LoadFromGameDir(string gameDir, string regionCode, Action<string> log = null)
        {
            var catalog = new ItemCatalog();
            string dataDir = Path.Combine(gameDir, "Data");
            if (!Directory.Exists(dataDir)) return catalog;

            string reg = string.IsNullOrWhiteSpace(regionCode) ? "cn" : regionCode.ToLowerInvariant();
            string suffixA = "zeta_/" + reg + "/shop/data/item.kml";
            string suffixB = "zeta/" + reg + "/shop/data/item.kml";

            string[] lpkFiles = Directory.GetFiles(dataDir, "*.lpk");
            Array.Sort(lpkFiles, StringComparer.OrdinalIgnoreCase);

            foreach (string lpkPath in lpkFiles)
            {
                string fileName = Path.GetFileName(lpkPath);
                try
                {
                    using (var fs = new FileStream(lpkPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        LpkIndex idx = LpkV4.Decode(fs, fileName);
                        LpkRecord hit = null;
                        for (int i = 0; i < idx.Records.Count; i++)
                        {
                            string p = idx.Records[i].Path;
                            if (p.EndsWith(suffixA, StringComparison.OrdinalIgnoreCase) ||
                                p.EndsWith(suffixB, StringComparison.OrdinalIgnoreCase))
                            {
                                hit = idx.Records[i];
                                break;
                            }
                        }

                        if (hit != null)
                        {
                            LpkV4.Parameters(idx.Mixing, out int[] digits, out byte[] nonce16);
                            byte[] raw = LpkV4.Extract(fs, hit, idx.DataBegin, digits, nonce16);
                            catalog.ParseItemKml(raw);
                            log?.Invoke(string.Format("已加载道具名称库: {0} -> 车辆 {1} / 角色 {2} / 服装 {3} / 喷漆 {4} / 染色 {5}",
                                fileName, catalog.Karts.Count, catalog.Characters.Count, catalog.Uniforms.Count, catalog.Colors.Count, catalog.Dyes.Count));
                        }
                    }
                }
                catch
                {
                    // 忽略非标准包
                }
            }

            return catalog;
        }

        private void ParseItemKml(byte[] rawBytes)
        {
            string xmlText = TrackCatalog.DecodeXmlBytes(rawBytes);
            using (var sr = new StringReader(xmlText))
            using (var xr = XmlReader.Create(sr, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true }))
            {
                while (xr.Read())
                {
                    if (xr.NodeType != XmlNodeType.Element || !string.Equals(xr.Name, "item", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string catStr = xr.GetAttribute("itemCatId");
                    string idStr = xr.GetAttribute("itemId");
                    string name = xr.GetAttribute("itemName");
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (!int.TryParse(catStr, out int catId) || !int.TryParse(idStr, out int itemId)) continue;

                    Dictionary<int, string> target = null;
                    switch (catId)
                    {
                        case CatCharacter: target = Characters; break;
                        case CatColorPaint: target = Colors; break;
                        case CatKart: target = Karts; break;
                        case CatUniform: target = Uniforms; break;
                        case CatDye: target = Dyes; break;
                    }
                    if (target != null && !target.ContainsKey(itemId))
                        target[itemId] = name.Trim();
                }
            }
        }
    }
}
