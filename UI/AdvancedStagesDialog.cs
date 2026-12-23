using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 独立的高级管理入口：40 关完整参数一览表、三小关独立编辑、拖放批量导入、便携方案导入/导出与原版还原。
    /// </summary>
    public sealed class AdvancedStagesDialog : Form
    {
        private readonly GameEnvironmentInfo _env;
        private readonly TrackCatalog _catalog;
        private readonly ItemCatalog _itemCatalog;
        private readonly AppSettings _settings;
        private List<StageConfig> _stages;
        private Dictionary<int, List<int>> _dupByStage = new Dictionary<int, List<int>>();
        private bool _suppressCellEvents;
        private bool _isBusy;

        private CheckBox _chkShareSubStages;
        private CheckBox _chkAutoRiderName;
        private CheckBox _chkAutoAppearance;
        private DataGridView _grid;
        private ProgressBar _progressBar;
        private Label _lblStatus;
        private Button _btnRestoreAll;
        private Button _btnApply;
        private Button _btnClose;

        public bool DidWriteToDisk { get; private set; }
        public List<StageConfig> LatestStages => _stages;

        public AdvancedStagesDialog(
            GameEnvironmentInfo env,
            TrackCatalog catalog,
            ItemCatalog itemCatalog,
            List<StageConfig> stages,
            AppSettings settings,
            int initialStageIndex = 0)
        {
            _env = env;
            _catalog = catalog;
            _itemCatalog = itemCatalog;
            _stages = stages;
            _settings = settings;

            Text = "全部关卡详细编辑与高级管理（1~40 关）";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(1020, 620);
            Size = new Size(1140, 720);
            BackColor = Color.FromArgb(246, 248, 251);

            InitializeUi();
            RefreshGrid();
            if (initialStageIndex >= 0 && initialStageIndex < _grid.Rows.Count)
            {
                _grid.ClearSelection();
                _grid.Rows[initialStageIndex].Selected = true;
                _grid.CurrentCell = _grid.Rows[initialStageIndex].Cells[0];
            }
        }

        private void InitializeUi()
        {
            var toolPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(12, 8, 12, 8),
                BackColor = Color.FromArgb(240, 244, 249)
            };
            toolPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            toolPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var btnFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };
            Button mkBtn(string text, EventHandler h)
            {
                var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 0, 8, 4) };
                b.Click += h;
                return b;
            }
            btnFlow.Controls.Add(mkBtn("批量导入 KSV", OnBatchImportFiles));
            btnFlow.Controls.Add(mkBtn("导入文件夹", OnBatchImportFolder));
            btnFlow.Controls.Add(mkBtn("↑ 上移", (s, e) => MoveGridStage(-1)));
            btnFlow.Controls.Add(mkBtn("↓ 下移", (s, e) => MoveGridStage(1)));
            btnFlow.Controls.Add(mkBtn("对调两关", OnSwapTwoGridStages));
            btnFlow.Controls.Add(mkBtn("三小关编辑", (s, e) => { if (_grid.CurrentRow != null) OpenSubStageEditor(_grid.CurrentRow.Index); }));
            btnFlow.Controls.Add(mkBtn("选中关还原", OnRevertSelectedStages));
            btnFlow.Controls.Add(mkBtn("导入方案", OnImportPreset));
            btnFlow.Controls.Add(mkBtn("导出方案", OnExportPreset));

            var optFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            _chkShareSubStages = new CheckBox { Text = "同关三小关共用录像与赛道", AutoSize = true, Checked = _settings.ShareKsvAcrossSubStages, Margin = new Padding(0, 2, 14, 0) };
            _chkAutoRiderName = new CheckBox { Text = "导入时自动填入车手昵称", AutoSize = true, Checked = _settings.AutoFillRiderName, Margin = new Padding(0, 2, 14, 0) };
            _chkAutoAppearance = new CheckBox { Text = "导入时同步车辆/角色/服装/喷漆", AutoSize = true, Checked = _settings.AutoSyncAppearance, Margin = new Padding(0, 2, 14, 0) };
            var lblHint = new Label { Text = "提示：直接拖放 .ksv 到表格可批量填入；双击任意行可独立配置三小关", AutoSize = true, ForeColor = Color.SteelBlue, Margin = new Padding(0, 3, 0, 0) };
            optFlow.Controls.AddRange(new Control[] { _chkShareSubStages, _chkAutoRiderName, _chkAutoAppearance, lblHint });

            toolPanel.Controls.Add(btnFlow, 0, 0);
            toolPanel.Controls.Add(optFlow, 0, 1);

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

            var statusCol = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 0, 12, 0) };
            statusCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            _progressBar = new ProgressBar { Dock = DockStyle.Fill, Height = 14, Margin = new Padding(0, 4, 0, 4) };
            _lblStatus = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Color.DimGray, Text = "在此修改的参数与主页面实时共享，可直接打包或返回主页面统一打包。" };
            statusCol.Controls.Add(_progressBar, 0, 0);
            statusCol.Controls.Add(_lblStatus, 0, 1);

            var actFlow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            _btnRestoreAll = mkBtn("还原全部原版", OnRestoreAllOriginal);
            _btnRestoreAll.Padding = new Padding(12, 6, 12, 6);
            _btnRestoreAll.Enabled = _env != null && _env.HasChallengerBackup;

            _btnApply = mkBtn("应用并打包", OnApplyChanges);
            _btnApply.Padding = new Padding(14, 6, 14, 6);
            _btnApply.BackColor = Color.FromArgb(30, 114, 224);
            _btnApply.ForeColor = Color.White;
            _btnApply.FlatStyle = FlatStyle.Flat;
            _btnApply.FlatAppearance.BorderSize = 0;

            _btnClose = new Button { Text = "返回", DialogResult = DialogResult.OK, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 6, 14, 6), Margin = new Padding(0) };

            actFlow.Controls.AddRange(new Control[] { _btnRestoreAll, _btnApply, _btnClose });
            bottomPanel.Controls.Add(statusCol, 0, 0);
            bottomPanel.Controls.Add(actFlow, 1, 0);

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                GridColor = Color.FromArgb(228, 233, 240),
                AllowDrop = true,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ColumnHeadersHeight = 32,
                RowTemplate = { Height = 27 }
            };
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(236, 241, 248);
            _grid.ColumnHeadersDefaultCellStyle.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);

            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColStage", HeaderText = "关卡", ReadOnly = true, FillWeight = 55 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColStatus", HeaderText = "状态", ReadOnly = true, FillWeight = 78 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTrackId", HeaderText = "赛道 ID", ReadOnly = false, FillWeight = 115 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTrackName", HeaderText = "赛道中文名", ReadOnly = true, FillWeight = 145 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColLaps", HeaderText = "圈数", ReadOnly = false, FillWeight = 45 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColOpponent", HeaderText = "对手名称", ReadOnly = false, FillWeight = 105 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColTime", HeaderText = "影子成绩", ReadOnly = true, FillWeight = 78 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColKartId", HeaderText = "对手车辆", ReadOnly = true, FillWeight = 105 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColCharId", HeaderText = "对手角色", ReadOnly = true, FillWeight = 80 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColKsvFile", HeaderText = "待写入 KSV 录像", ReadOnly = true, FillWeight = 165 });

            _grid.CellEndEdit += Grid_CellEndEdit;
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) OpenSubStageEditor(e.RowIndex); };
            _grid.DragEnter += (s, e) => { if (!_isBusy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            _grid.DragDrop += Grid_DragDrop;

            Controls.Add(_grid);
            Controls.Add(toolPanel);
            Controls.Add(bottomPanel);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _settings.ShareKsvAcrossSubStages = _chkShareSubStages.Checked;
            _settings.AutoFillRiderName = _chkAutoRiderName.Checked;
            _settings.AutoSyncAppearance = _chkAutoAppearance.Checked;
            base.OnFormClosing(e);
        }

        private void RefreshGrid()
        {
            _suppressCellEvents = true;
            try
            {
                _dupByStage = new Dictionary<int, List<int>>();
                foreach (var g in ChallengerEngine.FindDuplicateTracks(_stages))
                    foreach (int sn in g.StageNumbers)
                        _dupByStage[sn] = g.StageNumbers;

                int first = _grid.FirstDisplayedScrollingRowIndex;
                int sel = _grid.CurrentRow != null ? _grid.CurrentRow.Index : -1;
                _grid.Rows.Clear();
                foreach (StageConfig st in _stages)
                {
                    int idx = _grid.Rows.Add();
                    PopulateRow(idx, st);
                }
                if (sel >= 0 && sel < _grid.Rows.Count)
                {
                    _grid.ClearSelection();
                    _grid.Rows[sel].Selected = true;
                    _grid.CurrentCell = _grid.Rows[sel].Cells[0];
                }
                if (first >= 0 && first < _grid.Rows.Count)
                    _grid.FirstDisplayedScrollingRowIndex = first;
            }
            finally { _suppressCellEvents = false; }
            _btnRestoreAll.Enabled = !_isBusy && _env != null && _env.HasChallengerBackup;
        }

        private void PopulateRow(int rowIdx, StageConfig st)
        {
            var row = _grid.Rows[rowIdx];
            SubStageConfig s1 = st.Sub1 ?? st.Sub2 ?? st.Sub3;
            bool locked = _env != null && st.StageNumber > _env.OpenStep;
            bool isDup = _dupByStage.TryGetValue(st.StageNumber, out var dupList);

            string statusText;
            Color rowBg = Color.White;
            if (s1.RevertToOriginal)
            {
                statusText = "待还原原版";
                rowBg = Color.FromArgb(255, 244, 229);
            }
            else if (isDup)
            {
                statusText = "重复(" + string.Join(",", dupList) + ")";
                rowBg = Color.FromArgb(255, 238, 238);
            }
            else if (st.HasPendingChanges)
            {
                statusText = "待应用 *";
                rowBg = Color.FromArgb(232, 245, 255);
            }
            else if (st.HasCustomInLpk)
            {
                statusText = locked ? "已自定义(锁)" : "已自定义";
                rowBg = Color.FromArgb(236, 250, 238);
            }
            else
            {
                statusText = locked ? "原版(已锁)" : "原版";
                if (locked) rowBg = Color.FromArgb(245, 246, 248);
            }

            string trackName = _catalog != null ? _catalog.GetDisplayName(s1.TrackId) : string.Empty;
            int timeMs = !string.IsNullOrEmpty(s1.PendingKsvPath) && s1.PendingKsvBestTimeMs > 0
                ? s1.PendingKsvBestTimeMs
                : s1.CurrentKsvBestTimeMs;
            string timeText = timeMs > 0 ? new KsvInfo { BestTimeMs = timeMs }.FormattedTime : "-";

            row.Cells["ColStage"].Value = string.Format("第 {0} 关", st.StageNumber);
            row.Cells["ColStatus"].Value = statusText;
            row.Cells["ColTrackId"].Value = s1.TrackId;
            row.Cells["ColTrackName"].Value = trackName;
            row.Cells["ColLaps"].Value = s1.Laps;
            row.Cells["ColOpponent"].Value = s1.CharacterName;
            row.Cells["ColTime"].Value = timeText;
            row.Cells["ColKartId"].Value = _itemCatalog != null ? _itemCatalog.GetKartNameOnly(s1.KartId) : s1.KartId.ToString();
            row.Cells["ColCharId"].Value = _itemCatalog != null ? _itemCatalog.GetCharacterNameOnly(s1.CharacterId) : s1.CharacterId.ToString();
            row.Cells["ColKsvFile"].Value = BuildKsvSummary(st);
            row.DefaultCellStyle.BackColor = rowBg;
        }

        private static string BuildKsvSummary(StageConfig st)
        {
            if (st.Sub1 != null && st.Sub1.RevertToOriginal) return "[恢复出厂原版]";
            string p1 = st.Sub1?.PendingKsvPath ?? string.Empty;
            string p2 = st.Sub2?.PendingKsvPath ?? string.Empty;
            string p3 = st.Sub3?.PendingKsvPath ?? string.Empty;
            if (string.IsNullOrEmpty(p1) && string.IsNullOrEmpty(p2) && string.IsNullOrEmpty(p3)) return "(沿用包内录像)";
            if (string.Equals(p1, p2, StringComparison.OrdinalIgnoreCase) && string.Equals(p1, p3, StringComparison.OrdinalIgnoreCase))
                return Path.GetFileName(p1) + " (3小关共用)";
            int cnt = (string.IsNullOrEmpty(p1) ? 0 : 1) + (string.IsNullOrEmpty(p2) ? 0 : 1) + (string.IsNullOrEmpty(p3) ? 0 : 1);
            string first = !string.IsNullOrEmpty(p1) ? Path.GetFileName(p1) : (!string.IsNullOrEmpty(p2) ? Path.GetFileName(p2) : Path.GetFileName(p3));
            return string.Format("{0} 等 ({1}/3 小关独立)", first, cnt);
        }

        private void Grid_CellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (_suppressCellEvents || e.RowIndex < 0 || e.RowIndex >= _stages.Count) return;
            StageConfig st = _stages[e.RowIndex];
            string col = _grid.Columns[e.ColumnIndex].Name;
            string rawVal = Convert.ToString(_grid.Rows[e.RowIndex].Cells[e.ColumnIndex].Value ?? string.Empty).Trim();
            SubStageConfig[] targets = _chkShareSubStages.Checked ? st.AllSubs : new[] { st.Sub1 };

            foreach (SubStageConfig sub in targets)
            {
                if (sub == null) continue;
                switch (col)
                {
                    case "ColTrackId":
                        if (!string.IsNullOrEmpty(rawVal)) { sub.TrackId = rawVal; sub.IsModified = true; sub.RevertToOriginal = false; }
                        break;
                    case "ColLaps":
                        if (int.TryParse(rawVal, out int laps) && laps >= 1 && laps <= 9) { sub.Laps = laps; sub.IsModified = true; sub.RevertToOriginal = false; }
                        break;
                    case "ColOpponent":
                        sub.CharacterName = rawVal; sub.IsModified = true; sub.RevertToOriginal = false;
                        break;
                    case "ColKartId":
                        if (int.TryParse(rawVal, out int kid) && kid >= 0) { sub.KartId = kid; sub.IsModified = true; sub.RevertToOriginal = false; }
                        break;
                    case "ColCharId":
                        if (int.TryParse(rawVal, out int cid) && cid >= 0) { sub.CharacterId = cid; sub.IsModified = true; sub.RevertToOriginal = false; }
                        break;
                }
            }
            _suppressCellEvents = true;
            try { PopulateRow(e.RowIndex, st); }
            finally { _suppressCellEvents = false; }
        }

        private void Grid_DragDrop(object sender, DragEventArgs e)
        {
            if (_isBusy || !(e.Data.GetData(DataFormats.FileDrop) is string[] dropped) || dropped.Length == 0) return;
            var ksvFiles = new List<string>();
            foreach (string path in dropped)
            {
                if (Directory.Exists(path)) ksvFiles.AddRange(Directory.GetFiles(path, "*.ksv", SearchOption.TopDirectoryOnly));
                else if (File.Exists(path) && path.EndsWith(".ksv", StringComparison.OrdinalIgnoreCase)) ksvFiles.Add(path);
            }
            if (ksvFiles.Count == 0) return;
            ksvFiles.Sort(StringComparer.OrdinalIgnoreCase);
            Point clientPt = _grid.PointToClient(new Point(e.X, e.Y));
            var hit = _grid.HitTest(clientPt.X, clientPt.Y);
            int startRow = hit.RowIndex >= 0 ? hit.RowIndex : (_grid.CurrentRow != null ? _grid.CurrentRow.Index : 0);
            AssignKsvFilesSequentially(ksvFiles, startRow);
        }

        private void OnBatchImportFiles(object sender, EventArgs e)
        {
            string initDir = !string.IsNullOrEmpty(_settings.LastKsvDir) && Directory.Exists(_settings.LastKsvDir)
                ? _settings.LastKsvDir : ChallengerEngine.GetDefaultKsvFolder();
            using (var ofd = new OpenFileDialog
            {
                Title = "选择一个或多个计时赛 KSV 录像",
                Filter = "跑跑卡丁车录像 (*.ksv)|*.ksv|所有文件 (*.*)|*.*",
                Multiselect = true,
                InitialDirectory = Directory.Exists(initDir) ? initDir : string.Empty
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK || ofd.FileNames.Length == 0) return;
                _settings.LastKsvDir = Path.GetDirectoryName(ofd.FileNames[0]);
                var list = new List<string>(ofd.FileNames);
                list.Sort(StringComparer.OrdinalIgnoreCase);
                AssignKsvFilesSequentially(list, _grid.CurrentRow != null ? _grid.CurrentRow.Index : 0);
            }
        }

        private void OnBatchImportFolder(object sender, EventArgs e)
        {
            string initDir = !string.IsNullOrEmpty(_settings.LastKsvDir) && Directory.Exists(_settings.LastKsvDir)
                ? _settings.LastKsvDir : ChallengerEngine.GetDefaultKsvFolder();
            using (var fbd = new FolderBrowserDialog
            {
                Description = "选择包含 .ksv 录像的文件夹",
                SelectedPath = Directory.Exists(initDir) ? initDir : string.Empty
            })
            {
                if (fbd.ShowDialog(this) != DialogResult.OK) return;
                _settings.LastKsvDir = fbd.SelectedPath;
                string[] files = Directory.GetFiles(fbd.SelectedPath, "*.ksv", SearchOption.TopDirectoryOnly);
                if (files.Length == 0) { MessageBox.Show("该文件夹内没有 .ksv 文件。", "提示"); return; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                AssignKsvFilesSequentially(files, _grid.CurrentRow != null ? _grid.CurrentRow.Index : 0);
            }
        }

        private void AssignKsvFilesSequentially(IList<string> ksvFiles, int startRowIndex)
        {
            int row = Math.Max(0, Math.Min(startRowIndex, _stages.Count - 1));
            int assigned = 0;
            foreach (string file in ksvFiles)
            {
                if (row >= _stages.Count) break;
                KsvInfo info = KsvInspector.InspectFile(file);
                if (!info.IsValid) continue;
                StageConfig st = _stages[row];
                SubStageConfig[] targets = _chkShareSubStages.Checked ? st.AllSubs : new[] { st.Sub1 };
                foreach (SubStageConfig sub in targets)
                {
                    if (sub == null) continue;
                    sub.PendingKsvPath = file;
                    sub.PendingKsvBestTimeMs = info.BestTimeMs;
                    sub.RevertToOriginal = false;
                    sub.IsModified = true;
                    if (!string.IsNullOrWhiteSpace(info.TrackId))
                    {
                        sub.TrackId = info.TrackId;
                        if (_catalog != null) sub.Laps = _catalog.GetSuggestedLaps(info.TrackId, sub.Laps);
                    }
                    if (_chkAutoRiderName.Checked && !string.IsNullOrWhiteSpace(info.RiderName)) sub.CharacterName = info.RiderName;
                    if (_chkAutoAppearance.Checked)
                    {
                        if (info.KartId.HasValue) sub.KartId = info.KartId.Value;
                        if (info.CharacterId.HasValue) sub.CharacterId = info.CharacterId.Value;
                        if (info.UniformId.HasValue) sub.UniformId = info.UniformId.Value;
                        if (info.ColorId.HasValue) sub.ColorId = info.ColorId.Value;
                        if (info.DyeId.HasValue) sub.DyeId = info.DyeId.Value;
                    }
                }
                assigned++;
                row++;
            }
            RefreshGrid();
            _lblStatus.Text = string.Format("已从第 {0} 关起批量载入 {1} 个 KSV 录像。", startRowIndex + 1, assigned);
        }

        private void MoveGridStage(int delta)
        {
            if (_isBusy || _grid.CurrentRow == null) return;
            int idx = _grid.CurrentRow.Index;
            int target = idx + delta;
            if (target < 0 || target >= _stages.Count) return;

            ChallengerEngine.SwapStages(_stages[idx], _stages[target]);
            RefreshGrid();
            _grid.ClearSelection();
            _grid.Rows[target].Selected = true;
            _grid.CurrentCell = _grid.Rows[target].Cells[0];
            _lblStatus.Text = string.Format("已调换第 {0} 关与第 {1} 关的顺序。", _stages[idx].StageNumber, _stages[target].StageNumber);
        }

        private void OnSwapTwoGridStages(object sender, EventArgs e)
        {
            if (_isBusy) return;
            if (_grid.SelectedRows.Count != 2)
            {
                MessageBox.Show("请按住 Ctrl 在表格中同时选中 2 个关卡，再点击「对调两关」。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            int i1 = _grid.SelectedRows[0].Index;
            int i2 = _grid.SelectedRows[1].Index;
            ChallengerEngine.SwapStages(_stages[i1], _stages[i2]);
            RefreshGrid();
            _lblStatus.Text = string.Format("已对调第 {0} 关与第 {1} 关的顺序。", _stages[i1].StageNumber, _stages[i2].StageNumber);
        }

        private void OpenSubStageEditor(int rowIndex)
        {
            if (rowIndex < 0 || rowIndex >= _stages.Count) return;
            string ksvDir = !string.IsNullOrEmpty(_settings.LastKsvDir) && Directory.Exists(_settings.LastKsvDir)
                ? _settings.LastKsvDir : ChallengerEngine.GetDefaultKsvFolder();
            using (var dlg = new SubStageEditDialog(_stages[rowIndex], _catalog, _itemCatalog, ksvDir))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _suppressCellEvents = true;
                    try { PopulateRow(rowIndex, _stages[rowIndex]); }
                    finally { _suppressCellEvents = false; }
                }
            }
        }

        private void OnRevertSelectedStages(object sender, EventArgs e)
        {
            if (_env == null || !_env.HasChallengerBackup) { MessageBox.Show("当前还没有原版备份。", "提示"); return; }
            int cnt = 0;
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                if (row.Index < 0 || row.Index >= _stages.Count) continue;
                foreach (SubStageConfig sub in _stages[row.Index].AllSubs)
                {
                    if (sub == null) continue;
                    sub.PendingKsvPath = string.Empty;
                    sub.PendingKsvBestTimeMs = 0;
                    sub.IsModified = false;
                    sub.RevertToOriginal = true;
                }
                cnt++;
            }
            RefreshGrid();
            _lblStatus.Text = string.Format("已标记 {0} 关待还原为原版。", cnt);
        }

        private void OnExportPreset(object sender, EventArgs e)
        {
            using (var sfd = new SaveFileDialog
            {
                Title = "导出挑战者方案压缩包",
                Filter = "挑战者方案包 (*.zip)|*.zip",
                FileName = "challenger_preset.zip"
            })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    int n = PresetStore.ExportPresetZip(sfd.FileName, _stages, false, _env, out int ksvCount);
                    long kb = Math.Max(1, new FileInfo(sfd.FileName).Length / 1024);
                    MessageBox.Show(
                        string.Format("方案压缩包导出成功！\r\n\r\n" +
                                      "• 包含关卡：{0} 关（内含去重 KSV 录像 {1} 份，体积约 {2} KB）\r\n" +
                                      "• 保存路径：{3}\r\n" +
                                      "• 分享给他人只需发送这 1 个 .zip 文件即可直接导入。",
                            n, ksvCount, kb, sfd.FileName),
                        "导出成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show("导出方案失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OnImportPreset(object sender, EventArgs e)
        {
            using (var ofd = new OpenFileDialog
            {
                Title = "导入挑战者方案压缩包",
                Filter = "挑战者方案包 (*.zip)|*.zip"
            })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    PresetDocument doc = PresetStore.ImportPresetZip(ofd.FileName);
                    var map = new Dictionary<int, StageConfig>();
                    foreach (var st in _stages) map[st.StageNumber] = st;
                    int cnt = 0;
                    int ksvLoaded = 0;
                    int ksvMissing = 0;
                    foreach (var pStage in doc.Stages)
                    {
                        if (!map.TryGetValue(pStage.StageNumber, out StageConfig st)) continue;
                        foreach (var pSub in pStage.SubStages)
                        {
                            SubStageConfig t = pSub.SubIndex == 1 ? st.Sub1 : (pSub.SubIndex == 2 ? st.Sub2 : st.Sub3);
                            if (t == null) continue;
                            t.TrackId = pSub.TrackId ?? t.TrackId;
                            t.Laps = pSub.Laps > 0 ? pSub.Laps : t.Laps;
                            t.CharacterName = pSub.CharacterName ?? t.CharacterName;
                            t.KartId = pSub.KartId;
                            t.CharacterId = pSub.CharacterId;
                            t.UniformId = pSub.UniformId;
                            t.ColorId = pSub.ColorId;
                            t.DyeId = pSub.DyeId;
                            t.Distance = pSub.Distance;
                            t.StartOffset = pSub.StartOffset;
                            t.RevertToOriginal = false;
                            t.IsModified = true;
                            if (!string.IsNullOrWhiteSpace(pSub.KsvPath))
                            {
                                if (File.Exists(pSub.KsvPath))
                                {
                                    var ki = KsvInspector.InspectFile(pSub.KsvPath);
                                    t.PendingKsvPath = pSub.KsvPath;
                                    t.PendingKsvBestTimeMs = ki.BestTimeMs;
                                    ksvLoaded++;
                                }
                                else
                                {
                                    ksvMissing++;
                                }
                            }
                        }
                        cnt++;
                    }
                    RefreshGrid();
                    string detail = string.Format("已成功导入 {0} 个关卡（载入 {1} 个小关录像）。", cnt, ksvLoaded);
                    if (ksvMissing > 0) detail += string.Format("\r\n注意：有 {0} 个小关未找到对应录像文件，仅导入了参数。", ksvMissing);
                    MessageBox.Show(detail + "\r\n\r\n请核对后点击「应用并打包」写入游戏。", "导入成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { MessageBox.Show("导入失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            }
        }

        private async void OnApplyChanges(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            int changed = 0;
            foreach (var st in _stages) if (st.HasPendingChanges) changed++;
            if (changed == 0) { MessageBox.Show("当前没有待应用的修改。", "提示"); return; }
            if (ChallengerEngine.IsKartRiderRunning()) { MessageBox.Show("请先关闭 KartRider.exe 再应用修改。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            SetBusy(true, 10, "正在无损重打包...");
            try
            {
                ApplyResult res = await Task.Run(() => ChallengerEngine.ApplyStageChanges(_env, _stages, (p, m) => SafeProgress(p, m)));
                _stages = await Task.Run(() => ChallengerEngine.LoadStages(_env, _catalog));
                DidWriteToDisk = true;
                RefreshGrid();
                _lblStatus.Text = "打包成功！digest.md5 已同步 (" + res.NewLpkMd5 + ")";
                MessageBox.Show(string.Format("打包成功！共更新 {0} 项文件，digest.md5 已同步。", res.ModifiedFiles), "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show("打包失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { SetBusy(false, 0, null); }
        }

        private async void OnRestoreAllOriginal(object sender, EventArgs e)
        {
            if (_env == null || _isBusy || !_env.HasChallengerBackup) return;
            if (MessageBox.Show("确定将全部 1~40 关恢复为出厂原版吗？", "确认还原", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            SetBusy(true, 30, "正在还原全部原版关卡...");
            try
            {
                string md5 = await Task.Run(() => ChallengerEngine.RestoreAllOriginalChallenger(_env));
                _stages = await Task.Run(() => ChallengerEngine.LoadStages(_env, _catalog));
                DidWriteToDisk = true;
                RefreshGrid();
                _lblStatus.Text = "已还原全部原版关卡 (" + md5 + ")";
                MessageBox.Show("全部 1~40 关已恢复原版！", "还原成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex) { MessageBox.Show("还原失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            finally { SetBusy(false, 0, null); }
        }

        private void SetBusy(bool busy, int pct, string msg)
        {
            _isBusy = busy;
            _progressBar.Value = Math.Max(0, Math.Min(100, pct));
            if (msg != null) _lblStatus.Text = msg;
            _btnApply.Enabled = !busy;
            _btnClose.Enabled = !busy;
            _btnRestoreAll.Enabled = !busy && _env != null && _env.HasChallengerBackup;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void SafeProgress(int pct, string msg)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                _progressBar.Value = Math.Max(0, Math.Min(100, pct));
                if (msg != null) _lblStatus.Text = msg;
            }));
        }
    }
}
