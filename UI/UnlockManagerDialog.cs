using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 挑战者模式真闯关解锁进度管理窗口：
    /// 配合内置的 Launcher_V2 闯关进度插件（ChallengerProgressMod.dll），实现“通过上一关自动解锁下一关 + 持久化存档”，
    /// 支持随时切换解锁规则、重置第 1 关开荒、自由设定当前通关进度，或关闭插件恢复默认 40 关全开。
    /// </summary>
    public sealed class UnlockManagerDialog : Form
    {
        private readonly GameEnvironmentInfo _env;
        private readonly IList<StageConfig> _stages;
        private readonly Button[] _stageTiles = new Button[40];

        private ModStatusInfo _modStatus;
        private ChallengerProgressData _currentProgress;
        private readonly ToolTip _toolTip = new ToolTip();
        private Label _lblModBanner;
        private Button _btnToggleMod;
        private ComboBox _cboProfile;
        private RadioButton _radAnySub;
        private RadioButton _radAllThree;

        private TrackBar _slider;
        private NumericUpDown _numCleared;
        private Label _lblSummary;
        private Label _lblProgress;
        private Button _btnSave;
        private Button _btnClose;
        private bool _syncing;
        private bool _isBusy;

        public bool SavedChanges { get; private set; }

        public UnlockManagerDialog(GameEnvironmentInfo env, IList<StageConfig> stages)
        {
            _env = env;
            _stages = stages ?? new List<StageConfig>();

            AutoScaleMode = AutoScaleMode.Font;
            Text = "挑战者模式 闯关解锁进度管理";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(860, 640);
            BackColor = Color.FromArgb(246, 248, 251);

            InitializeUi();
            ReloadModAndProfile();
        }

        private void InitializeUi()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(16, 12, 16, 12),
                BackColor = Color.FromArgb(246, 248, 251)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 0: 闯关插件状态条
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 1: 存档角色 + 解锁规则
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 2: 4x10 进度网格
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 3: 滑块 + 快捷按钮
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 4: 说明
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // 5: 底部保存栏

            // 0. 顶部：Launcher_V2 真闯关插件状态条
            var modBorder = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(12, 8, 12, 8),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var modRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1 };
            modRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            modRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblModBanner = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold),
                AutoEllipsis = true
            };
            _btnToggleMod = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12, 4, 12, 4),
                Margin = new Padding(8, 0, 0, 0),
                FlatStyle = FlatStyle.Flat
            };
            _btnToggleMod.Click += OnToggleModClick;
            modRow.Controls.Add(_lblModBanner, 0, 0);
            modRow.Controls.Add(_btnToggleMod, 1, 0);
            modBorder.Controls.Add(modRow);

            // 1. 玩家存档 & 解锁规则行（使用 TableLayoutPanel 防止高 DPI 下右侧单选框换行被裁剪）
            var ruleBorder = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(12, 8, 12, 8),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var ruleGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 6,
                RowCount = 1,
                Margin = new Padding(0)
            };
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ruleGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            ruleGrid.Controls.Add(new Label { Text = "角色存档:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 6, 0) }, 0, 0);
            _cboProfile = new ComboBox { Width = 128, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left, Margin = new Padding(0, 1, 20, 0) };
            _cboProfile.SelectedIndexChanged += (s, e) => LoadSelectedProfileProgress();
            ruleGrid.Controls.Add(_cboProfile, 1, 0);

            ruleGrid.Controls.Add(new Label { Text = "解锁规则:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 0) }, 2, 0);
            _radAnySub = new RadioButton { Text = "通过任意 1 小关解锁（推荐）", AutoSize = true, Checked = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 16, 0) };
            _radAllThree = new RadioButton { Text = "全部 3 小关通关才解锁", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 0, 0) };
            ruleGrid.Controls.Add(_radAnySub, 3, 0);
            ruleGrid.Controls.Add(_radAllThree, 4, 0);
            ruleBorder.Controls.Add(ruleGrid);

            // 2. 4 x 10 进度网格（绿=已通关，蓝=当前正在挑战，灰=未解锁）
            var gridContainer = new Panel
            {
                Dock = DockStyle.Fill,
                MinimumSize = new Size(0, 224),
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(8),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var tileGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 10, RowCount = 4 };
            for (int c = 0; c < 10; c++) tileGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 10F));
            for (int r = 0; r < 4; r++) tileGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));

            for (int i = 0; i < 40; i++)
            {
                int stageNum = i + 1;
                var tile = new Button
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(3),
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                    Cursor = Cursors.Hand,
                    Tag = stageNum
                };
                tile.FlatAppearance.BorderSize = 1;
                // 点击第 N 关：设为「正在挑战第 N 关」（即前 N-1 关已通关）
                tile.Click += (s, e) => SetClearedCount((int)((Button)s).Tag - 1);
                _stageTiles[i] = tile;
                tileGrid.Controls.Add(tile, i % 10, i / 10);
            }
            gridContainer.Controls.Add(tileGrid);

            // 3. 滑块与快捷预设区
            var ctrlBorder = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 0, 8),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var ctrlPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                Padding = new Padding(12, 8, 12, 8),
                BackColor = Color.White
            };
            ctrlPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            ctrlPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ctrlPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var sliderRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 6)
            };
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            sliderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            sliderRow.Controls.Add(new Label { Text = "已通关数:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) }, 0, 0);
            _slider = new TrackBar
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                Height = 32,
                Minimum = 0,
                Maximum = 40,
                TickFrequency = 5,
                LargeChange = 5,
                Margin = new Padding(0, 0, 10, 0)
            };
            _slider.ValueChanged += (s, e) => { if (!_syncing) SetClearedCount(_slider.Value); };
            sliderRow.Controls.Add(_slider, 1, 0);

            _numCleared = new NumericUpDown { Width = 68, Minimum = 0, Maximum = 40, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 6, 0) };
            _numCleared.ValueChanged += (s, e) => { if (!_syncing) SetClearedCount((int)_numCleared.Value); };
            sliderRow.Controls.Add(_numCleared, 2, 0);
            sliderRow.Controls.Add(new Label { Text = "/ 40 关", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 4, 0) }, 3, 0);

            var btnRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            var presetFlow = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0)
            };
            presetFlow.Controls.Add(MakeAutoButton("第 1 关开荒", (s, e) => SetClearedCount(0)));
            presetFlow.Controls.Add(MakeAutoButton("跳到第 10 关", (s, e) => SetClearedCount(9)));
            presetFlow.Controls.Add(MakeAutoButton("跳到第 20 关", (s, e) => SetClearedCount(19)));
            presetFlow.Controls.Add(MakeAutoButton("全 40 关通关", (s, e) => SetClearedCount(40)));

            _lblSummary = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                AutoEllipsis = true,
                ForeColor = Color.FromArgb(24, 110, 210),
                Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
                Margin = new Padding(12, 0, 2, 0)
            };

            btnRow.Controls.Add(presetFlow, 0, 0);
            btnRow.Controls.Add(_lblSummary, 1, 0);

            ctrlPanel.Controls.Add(sliderRow, 0, 0);
            ctrlPanel.Controls.Add(btnRow, 0, 1);
            ctrlBorder.Controls.Add(ctrlPanel);

            // 4. 清晰图例与说明
            var noteBorder = new Panel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(10, 7, 10, 7),
                BackColor = Color.FromArgb(238, 245, 255),
                BorderStyle = BorderStyle.FixedSingle
            };
            var lblNote = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                MaximumSize = new Size(800, 0),
                ForeColor = Color.FromArgb(42, 68, 102),
                Text = "图例：绿色 = 已通关（显示实际 1~3★）  |  蓝色 = 当前挑战中（0星可打）  |  灰色 = 未解锁（需打通上一关自动解锁）\r\n" +
                       "• 启用真闯关插件后，游戏中打赢当前关卡会即时弹出结算、点亮对应星级并解锁下一关，自动保存到 Profile\\<角色名>\\ChallengerProgress.json。\r\n" +
                       "• 点击上方任意关卡格子可直接将进度设为从该关开始挑战；启用或关闭插件需重启 Launcher.exe 生效。"
            };
            noteBorder.Controls.Add(lblNote);

            // 5. 底部操作栏
            var footRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                Margin = new Padding(0)
            };
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblProgress = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.DimGray,
                Margin = new Padding(0, 9, 8, 0),
                Text = "进度存档即时写入 Profile 目录，无需重打包 LPK"
            };

            _btnSave = new Button
            {
                Text = "保存进度与规则",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(16, 6, 16, 6),
                Margin = new Padding(0, 0, 8, 0),
                BackColor = Color.FromArgb(30, 114, 224),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnSave.FlatAppearance.BorderSize = 0;
            _btnSave.Click += OnSaveClick;

            _btnClose = new Button
            {
                Text = "关闭",
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 6, 18, 6),
                Margin = new Padding(0)
            };

            footRow.Controls.Add(_lblProgress, 0, 0);
            footRow.Controls.Add(_btnSave, 1, 0);
            footRow.Controls.Add(_btnClose, 2, 0);

            root.Controls.Add(modBorder, 0, 0);
            root.Controls.Add(ruleBorder, 0, 1);
            root.Controls.Add(gridContainer, 0, 2);
            root.Controls.Add(ctrlBorder, 0, 3);
            root.Controls.Add(noteBorder, 0, 4);
            root.Controls.Add(footRow, 0, 5);

            Controls.Add(root);
            CancelButton = _btnClose;
        }

        private void ReloadModAndProfile()
        {
            if (_env == null) return;
            _modStatus = ProgressionManager.InspectStatus(_env.GameDir);

            if (_modStatus.IsFullyActive)
            {
                _lblModBanner.Text = "真闯关解锁插件：已启用 ✓（通过上一关自动解锁下一关，自动存档）";
                _lblModBanner.ForeColor = Color.FromArgb(20, 124, 62);
                _btnToggleMod.Text = "关闭闯关插件";
                _btnToggleMod.BackColor = Color.FromArgb(250, 240, 240);
                _btnToggleMod.ForeColor = Color.FromArgb(180, 46, 46);
                _btnToggleMod.FlatAppearance.BorderColor = Color.FromArgb(230, 165, 165);
            }
            else
            {
                _lblModBanner.Text = "真闯关解锁插件：未启用（当前为启动器默认全 40 关满星）";
                _lblModBanner.ForeColor = Color.FromArgb(180, 95, 0);
                _btnToggleMod.Text = "一键启用真闯关模式";
                _btnToggleMod.BackColor = Color.FromArgb(232, 246, 236);
                _btnToggleMod.ForeColor = Color.FromArgb(20, 124, 62);
                _btnToggleMod.FlatAppearance.BorderColor = Color.FromArgb(132, 206, 152);
            }

            string prev = _cboProfile.SelectedItem as string;
            _cboProfile.Items.Clear();
            foreach (string name in _modStatus.ProfileNames)
                _cboProfile.Items.Add(name);
            if (!string.IsNullOrEmpty(prev) && _cboProfile.Items.Contains(prev))
                _cboProfile.SelectedItem = prev;
            else if (_cboProfile.Items.Count > 0)
                _cboProfile.SelectedIndex = 0;

            LoadSelectedProfileProgress();
        }

        private void LoadSelectedProfileProgress()
        {
            if (_env == null) return;
            string player = _cboProfile.SelectedItem as string ?? "Default";
            _currentProgress = ProgressionManager.LoadProgress(_env.GameDir, player);
            _radAllThree.Checked = string.Equals(_currentProgress.UnlockRule, "AllThree", StringComparison.OrdinalIgnoreCase);
            _radAnySub.Checked = !_radAllThree.Checked;
            SetClearedCount(_currentProgress.ClearedStages);
        }

        private static int CountStars(int mask)
        {
            int m = mask & 0x07;
            if (m == 0) return 3; // 手动拉进度解锁无实战掩码时默认 3 星
            int c = 0;
            if ((m & 1) != 0) c++;
            if ((m & 2) != 0) c++;
            if ((m & 4) != 0) c++;
            return c;
        }

        private void SetClearedCount(int cleared)
        {
            cleared = Math.Max(0, Math.Min(40, cleared));
            _syncing = true;
            try
            {
                _slider.Value = cleared;
                _numCleared.Value = cleared;
            }
            finally { _syncing = false; }

            for (int i = 0; i < 40; i++)
            {
                int stageNum = i + 1;
                var tile = _stageTiles[i];
                int mask = (_currentProgress != null && _currentProgress.SubClearMasks != null && i < _currentProgress.SubClearMasks.Length)
                    ? (_currentProgress.SubClearMasks[i] & 0x07) : 0;

                if (stageNum <= cleared)
                {
                    int stars = CountStars(mask);
                    tile.Text = stageNum + " " + new string('★', stars);
                    tile.BackColor = Color.FromArgb(224, 246, 229);
                    tile.ForeColor = Color.FromArgb(20, 108, 52);
                    tile.FlatAppearance.BorderColor = Color.FromArgb(120, 198, 144);
                    _toolTip.SetToolTip(tile, string.Format("第 {0} 关：已通关（{1}★）\r\n点击可将进度设为从第 {0} 关重新挑战", stageNum, stars));
                }
                else if (stageNum == cleared + 1)
                {
                    tile.Text = "▶第" + stageNum + "关";
                    tile.BackColor = Color.FromArgb(226, 240, 255);
                    tile.ForeColor = Color.FromArgb(20, 94, 200);
                    tile.FlatAppearance.BorderColor = Color.FromArgb(90, 156, 236);
                    _toolTip.SetToolTip(tile, string.Format("第 {0} 关：当前正在挑战（0★ 可打）", stageNum));
                }
                else
                {
                    tile.Text = "锁 " + stageNum;
                    tile.BackColor = Color.FromArgb(238, 240, 244);
                    tile.ForeColor = Color.Gray;
                    tile.FlatAppearance.BorderColor = Color.FromArgb(208, 212, 220);
                    _toolTip.SetToolTip(tile, string.Format("第 {0} 关：未解锁\r\n点击可直接跳到从第 {0} 关开始挑战", stageNum));
                }
            }

            if (cleared == 0)
                _lblSummary.Text = "开荒状态：正在挑战第 1 关";
            else if (cleared >= 40)
                _lblSummary.Text = "全部 40 关已通关";
            else
                _lblSummary.Text = string.Format("已通 1~{0} 关，正挑战第 {1} 关", cleared, cleared + 1);
        }

        private async void OnToggleModClick(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            _isBusy = true;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (_modStatus.IsFullyActive)
                {
                    if (MessageBox.Show("确定关闭真闯关插件并恢复启动器默认状态（40 关全部满星开放）吗？",
                        "关闭闯关插件", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                        return;
                    ProgressionManager.UninstallMod(_env.GameDir);
                    SavedChanges = true;
                    ReloadModAndProfile();
                    _lblProgress.Text = "已关闭闯关插件（重启 Launcher.exe 后生效）";
                    MessageBox.Show("已关闭闯关插件，重启 Launcher.exe 后恢复默认全 40 关满星。",
                        "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    ProgressionManager.InstallAndEnableMod(_env.GameDir);
                    // 如果之前把 baseStep.xml 的 openStep 调小过，自动恢复为 40 让插件接管全部 40 关
                    if (_env.OpenStep < 40)
                    {
                        if (ChallengerEngine.IsKartRiderRunning())
                        {
                            MessageBox.Show("插件已部署，但检测到 KartRider.exe 正在运行，未能自动将客户端 openStep 恢复为 40。\r\n请关闭游戏后再点击一次「保存进度与规则」。",
                                "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        else
                        {
                            _lblProgress.Text = "正在恢复客户端 baseStep.xml 为 40 关上限...";
                            await Task.Run(() => ChallengerEngine.SaveOpenStep(_env, 40, null));
                        }
                    }
                    SavedChanges = true;
                    ReloadModAndProfile();
                    _lblProgress.Text = "已启用真闯关插件（重启 Launcher.exe 后生效）";
                    MessageBox.Show("已启用真闯关解锁模式！\r\n\r\n• 已安装 Mods\\ChallengerProgressMod.dll 并开启 Profile\\Settings.json 中的 EnableMod\r\n• 重启 Launcher.exe 进入游戏即可体验逐关通关解锁与自动存档！",
                        "启用成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("操作失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _isBusy = false;
                Cursor = Cursors.Default;
            }
        }

        private async void OnSaveClick(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            string player = _cboProfile.SelectedItem as string ?? "Default";
            int cleared = (int)_numCleared.Value;
            string rule = _radAllThree.Checked ? "AllThree" : "AnySub";

            _isBusy = true;
            _btnSave.Enabled = false;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (!_modStatus.IsFullyActive)
                {
                    ProgressionManager.InstallAndEnableMod(_env.GameDir);
                }
                if (_env.OpenStep < 40 && !ChallengerEngine.IsKartRiderRunning())
                {
                    await Task.Run(() => ChallengerEngine.SaveOpenStep(_env, 40, null));
                }

                var data = ProgressionManager.LoadProgress(_env.GameDir, player);
                data.ClearedStages = cleared;
                data.UnlockRule = rule;
                ProgressionManager.SaveProgress(_env.GameDir, player, data);

                SavedChanges = true;
                ReloadModAndProfile();

                string ruleDesc = rule == "AllThree" ? "全部 3 小关通关才解锁下一关" : "通过任意 1 小关即解锁下一关";
                string statusDesc = cleared == 0 ? "第 1 关 0 星开荒（2~40 关加锁）"
                    : (cleared >= 40 ? "全部 40 关已通关" : string.Format("1~{0} 关已通关，第 {1} 关正在挑战", cleared, cleared + 1));

                _lblProgress.Text = string.Format("已保存 [{0}]：{1}", player, statusDesc);
                MessageBox.Show(
                    string.Format("闯关进度已保存！\r\n\r\n• 角色存档：{0}\r\n• 当前进度：{1}\r\n• 解锁规则：{2}\r\n• 若此前尚未开启插件，重启 Launcher.exe 后生效；若已开启，重新进入挑战者模式即刻生效！",
                        player, statusDesc, ruleDesc),
                    "保存成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _isBusy = false;
                _btnSave.Enabled = true;
                Cursor = Cursors.Default;
            }
        }

        private static Button MakeAutoButton(string text, EventHandler onClick)
        {
            var btn = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 4, 10, 4),
                Margin = new Padding(0, 0, 8, 2)
            };
            btn.Click += onClick;
            return btn;
        }
    }
}
