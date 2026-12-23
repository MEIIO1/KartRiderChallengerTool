using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 全部地图中文名与计时赛 KSV 文件名对照表（实时关联本机已有录像状态，支持主题筛选、搜索、复制与导出 CSV）。
    /// </summary>
    public sealed class TrackReferenceDialog : Form
    {
        private readonly TrackCatalog _catalog;
        private readonly LocalKsvLibrary _ksvLib;

        private ComboBox _cboTheme;
        private TextBox _txtSearch;
        private CheckBox _chkOnlyOwned;
        private Label _lblCount;
        private DataGridView _grid;

        public TrackReferenceDialog(TrackCatalog catalog, LocalKsvLibrary ksvLib)
        {
            _catalog = catalog ?? new TrackCatalog();
            _ksvLib = ksvLib;

            Text = "跑跑卡丁车 地图名称与计时 KSV 文件名对照表";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(900, 560);
            Size = new Size(1020, 650);
            BackColor = Color.FromArgb(246, 248, 251);

            InitializeUi();
            PopulateThemes();
            ApplyFilter();
        }

        private void InitializeUi()
        {
            // 顶部说明 + 筛选栏（自适应防截断）
            var topPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8)
            };
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblLegend = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
                ForeColor = Color.FromArgb(46, 92, 150),
                Text = "计时 KSV 命名规律：<赛道ID>_<速度代码>.ksv   |   常用速度代码：_7=标准速度   _6=真无限   _3=慢速S0   _0=普通S1   _1=快速S2   _2=高速S3   |   反向图带 _rvs"
            };

            var filterRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 6) };
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var filterFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            var lblTheme = new Label { Text = "主题:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
            _cboTheme = new ComboBox { Width = 175, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 12, 0) };
            _cboTheme.SelectedIndexChanged += (s, e) => ApplyFilter();

            var lblSearch = new Label { Text = "搜索:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) };
            _txtSearch = new TextBox { Width = 220, Margin = new Padding(0, 2, 12, 0) };
            _txtSearch.TextChanged += (s, e) => ApplyFilter();

            _chkOnlyOwned = new CheckBox { Text = "仅显示本机已有计时录像的赛道", AutoSize = true, Margin = new Padding(0, 5, 0, 0) };
            _chkOnlyOwned.CheckedChanged += (s, e) => ApplyFilter();

            filterFlow.Controls.AddRange(new Control[] { lblTheme, _cboTheme, lblSearch, _txtSearch, _chkOnlyOwned });

            var btnExport = new Button
            {
                Text = "导出 CSV",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12, 4, 12, 4),
                Margin = new Padding(8, 0, 0, 0)
            };
            btnExport.Click += OnExportCsv;

            filterRow.Controls.Add(filterFlow, 0, 0);
            filterRow.Controls.Add(btnExport, 1, 0);

            _lblCount = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(0)
            };

            topPanel.Controls.Add(lblLegend, 0, 0);
            topPanel.Controls.Add(filterRow, 0, 1);
            topPanel.Controls.Add(_lblCount, 0, 2);

            // 底部快捷按钮（自适应防截断）
            var bottomPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8)
            };
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var leftBtns = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Left, Margin = new Padding(0) };
            var btnCopyId = new Button { Text = "复制赛道 ID", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 5, 12, 5), Margin = new Padding(0, 0, 8, 0) };
            btnCopyId.Click += (s, e) => CopyCell("ColTrackId", "赛道 ID");

            var btnCopyKsv = new Button { Text = "复制 KSV 名", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 5, 12, 5), Margin = new Padding(0, 0, 8, 0) };
            btnCopyKsv.Click += (s, e) => CopyCell("ColKsvName", "标准 KSV 文件名");
            leftBtns.Controls.AddRange(new Control[] { btnCopyId, btnCopyKsv });

            var btnClose = new Button
            {
                Text = "关闭",
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 5, 18, 5),
                Margin = new Padding(0)
            };

            bottomPanel.Controls.Add(leftBtns, 0, 0);
            bottomPanel.Controls.Add(btnClose, 1, 0);

            // 主表格
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                ReadOnly = true,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                GridColor = Color.FromArgb(228, 233, 240),
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeight = 32,
                RowTemplate = { Height = 26 }
            };
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(236, 241, 248);
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTheme", HeaderText = "所属主题", FillWeight = 85 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTrackName", HeaderText = "地图中文名", FillWeight = 165 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTrackId", HeaderText = "赛道 ID", FillWeight = 115 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColKsvName", HeaderText = "标准计时 KSV 名", FillWeight = 135 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColLaps", HeaderText = "官方圈数", FillWeight = 58 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColLocalStatus", HeaderText = "本机已有计时录像", FillWeight = 185 });

            Controls.Add(_grid);
            Controls.Add(topPanel);
            Controls.Add(bottomPanel);
            CancelButton = btnClose;
        }

        private void PopulateThemes()
        {
            _cboTheme.Items.Clear();
            _cboTheme.Items.Add(new ThemeSummary { ThemeKey = "__ALL__", ThemeName = "全部主题", Count = _catalog.Count });
            foreach (var t in _catalog.GetAllThemes())
                _cboTheme.Items.Add(t);
            _cboTheme.SelectedIndex = 0;
        }

        private void ApplyFilter()
        {
            var selectedTheme = _cboTheme.SelectedItem as ThemeSummary;
            string themeKey = selectedTheme != null ? selectedTheme.ThemeKey : "__ALL__";
            string kw = (_txtSearch.Text ?? string.Empty).Trim();
            bool onlyOwned = _chkOnlyOwned.Checked;

            var items = _catalog.AllTracks
                .Where(t => !string.IsNullOrWhiteSpace(t.TrackId))
                .OrderBy(t => t.ThemeName, StringComparer.CurrentCulture)
                .ThenBy(t => t.DisplayName ?? t.TrackId, StringComparer.CurrentCulture);

            _grid.SuspendLayout();
            _grid.Rows.Clear();

            int shown = 0;
            int ownedShown = 0;
            foreach (var t in items)
            {
                if (themeKey != "__ALL__" && !string.Equals(t.ThemeKey, themeKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                var localRecs = _ksvLib != null ? _ksvLib.GetRecordsByTrackId(t.TrackId) : new List<LocalKsvRecord>();
                bool hasLocal = localRecs.Count > 0;
                if (onlyOwned && !hasLocal) continue;

                string displayName = string.IsNullOrWhiteSpace(t.DisplayName) ? "(未命名/隐藏图)" : t.DisplayName;
                string ksvStd = t.StandardKsvFileName;

                if (!string.IsNullOrEmpty(kw))
                {
                    bool hit =
                        (t.ThemeName != null && t.ThemeName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        displayName.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        t.TrackId.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        ksvStd.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit) continue;
                }

                string localDesc = hasLocal
                    ? string.Join("；", localRecs.Select(r => string.Format("{0} ({1}·{2})", r.FileName, r.FormattedTime, r.SpeedName)))
                    : "无";

                int rowIdx = _grid.Rows.Add(
                    t.ThemeName,
                    displayName,
                    t.TrackId,
                    ksvStd,
                    t.DefaultLaps.HasValue ? t.DefaultLaps.Value.ToString() : "-",
                    localDesc);

                if (hasLocal)
                {
                    _grid.Rows[rowIdx].DefaultCellStyle.BackColor = Color.FromArgb(236, 250, 238);
                    ownedShown++;
                }
                shown++;
            }

            _grid.ResumeLayout();
            _lblCount.Text = string.Format("当前显示 {0} 条赛道（其中本机已有计时录像 {1} 条）  |  数据来源：当前游戏客户端官方赛道库", shown, ownedShown);
        }

        private void CopyCell(string colName, string label)
        {
            if (_grid.CurrentRow == null) return;
            string val = Convert.ToString(_grid.CurrentRow.Cells[colName].Value ?? string.Empty);
            if (!string.IsNullOrEmpty(val))
            {
                Clipboard.SetText(val);
                MessageBox.Show("已复制 " + label + "：" + val, "已复制", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnExportCsv(object sender, EventArgs e)
        {
            using (var sfd = new SaveFileDialog
            {
                Title = "导出地图名称与 KSV 文件名对照表",
                Filter = "CSV 表格文件 (*.csv)|*.csv",
                FileName = "跑跑卡丁车_地图与KSV对照表.csv"
            })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine("所属主题,地图中文名,赛道ID,标准计时KSV文件名,官方圈数,本机已有计时录像");
                    foreach (DataGridViewRow row in _grid.Rows)
                    {
                        string[] cols =
                        {
                            CsvEscape(Convert.ToString(row.Cells["ColTheme"].Value)),
                            CsvEscape(Convert.ToString(row.Cells["ColTrackName"].Value)),
                            CsvEscape(Convert.ToString(row.Cells["ColTrackId"].Value)),
                            CsvEscape(Convert.ToString(row.Cells["ColKsvName"].Value)),
                            CsvEscape(Convert.ToString(row.Cells["ColLaps"].Value)),
                            CsvEscape(Convert.ToString(row.Cells["ColLocalStatus"].Value))
                        };
                        sb.AppendLine(string.Join(",", cols));
                    }
                    // UTF-8 with BOM，Excel 双击打开不乱码
                    File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                    MessageBox.Show("对照表已成功导出至：\r\n" + sfd.FileName, "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string CsvEscape(string s)
        {
            s = s ?? string.Empty;
            if (s.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }
    }
}
