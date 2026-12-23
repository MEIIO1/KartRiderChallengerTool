using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 极简清爽主页面：
    /// 启动自动识别游戏与本机计时录像 -> ① 选关卡 -> ② 选主题 -> ③ 选本机已有计时赛道 -> 一键打包。
    /// 高级详细编辑、地图与 KSV 对照表、关卡解锁进度管理均为独立清晰入口。
    /// </summary>
    public sealed class MainForm : Form
    {
        private AppSettings _settings;
        private GameEnvironmentInfo _env;
        private TrackCatalog _catalog;
        private ItemCatalog _itemCatalog;
        private LocalKsvLibrary _ksvLib;
        private List<StageConfig> _stages = new List<StageConfig>();
        private string _ksvScanFolder = string.Empty;
        private bool _isBusy;
        private readonly ToolTip _tip = new ToolTip();

        // 已选赛道自动标记索引（实时反映待应用与已打包自定义状态）
        private Dictionary<string, List<int>> _usedByPath = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<int>> _usedByMd5 = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, List<int>> _usedByTrack = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, int> _themeUsedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private List<ChallengerEngine.DuplicateTrackGroup> _duplicateGroups = new List<ChallengerEngine.DuplicateTrackGroup>();
        private Dictionary<int, List<int>> _duplicateByStage = new Dictionary<int, List<int>>();

        // 顶部精简状态区
        private Label _lblGameDir;
        private Button _btnBrowseGame;
        private Button _btnMenuEntry;
        private Label _lblKsvSummary;
        private Button _btnRescanKsv;
        private Button _btnChangeKsvDir;
        private Button _btnOpenKsvDir;

        // 三栏核心区
        private Panel _dupBanner;
        private Label _lblDupBanner;
        private ListBox _lstStages;
        private Label _lblStageDetail;
        private Button _btnMoveUp;
        private Button _btnMoveDown;
        private Button _btnSwapStage;
        private Button _btnStageSubEdit;
        private Button _btnUndoStage;

        private ListBox _lstThemes;
        private Label _lblThemeEmptyHint;

        private ListBox _lstTracks;
        private Label _lblKsvDetail;
        private Button _btnAssignToStage;

        // 底部独立入口 & 打包区
        private Button _btnOpenAdvanced;
        private Button _btnOpenTrackRef;
        private Button _btnOpenUnlock;
        private Button _btnOpenHelp;
        private ProgressBar _progressBar;
        private Label _lblStatus;
        private Button _btnApply;

        public MainForm()
        {
            _settings = PresetStore.LoadSettings();
            InitializeUi();
            Shown += MainForm_Shown;
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.Font;
            Text = "跑跑卡丁车 挑战者模式自定义助手 (通用便携版 v2.0)";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(1060, 660);
            Size = new Size(1160, 730);
            BackColor = Color.FromArgb(245, 247, 251);

            // ================= 1. 顶部精简信息栏（自适应防截断）=================
            var topPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8),
                AllowDrop = true
            };
            topPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            topPanel.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            topPanel.DragDrop += (s, e) =>
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && Directory.Exists(files[0]))
                    _ = LoadGameAndScanAsync(files[0]);
            };

            // 第 1 行：游戏目录 + 右侧自适应按钮
            var row1 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 4) };
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row1.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblGameDir = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(40, 52, 70),
                Text = "游戏目录：正在自动检测...",
                AutoEllipsis = true
            };

            var row1Btns = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(8, 0, 0, 0) };
            _btnBrowseGame = MakeAutoBtn("切换目录", OnBrowseGameDir);
            _tip.SetToolTip(_btnBrowseGame, "切换跑跑卡丁车单机客户端根目录");
            _btnMenuEntry = MakeAutoBtn("解锁入口", OnToggleMenuEntry);
            _tip.SetToolTip(_btnMenuEntry, "一键解锁或还原单人游戏菜单中的挑战者模式入口");
            _btnMenuEntry.Enabled = false;
            _btnMenuEntry.Margin = new Padding(0);
            row1Btns.Controls.AddRange(new Control[] { _btnBrowseGame, _btnMenuEntry });
            row1.Controls.Add(_lblGameDir, 0, 0);
            row1.Controls.Add(row1Btns, 1, 0);

            // 第 2 行：本机计时录像 + 右侧自适应按钮
            var row2 = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row2.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblKsvSummary = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(30, 108, 62),
                Text = "本机计时录像：等待扫描...",
                AutoEllipsis = true
            };

            var row2Btns = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(8, 0, 0, 0) };
            _btnRescanKsv = MakeAutoBtn("重新检测", OnRescanKsv);
            _tip.SetToolTip(_btnRescanKsv, "重新扫描本机计时赛 .ksv 录像文件");
            _btnRescanKsv.BackColor = Color.FromArgb(234, 245, 255);
            _btnRescanKsv.FlatStyle = FlatStyle.Flat;
            _btnRescanKsv.FlatAppearance.BorderColor = Color.FromArgb(140, 188, 238);
            _btnChangeKsvDir = MakeAutoBtn("换录像夹", OnChangeKsvFolder);
            _tip.SetToolTip(_btnChangeKsvDir, "更换读取 .ksv 计时录像的文件夹");
            _btnOpenKsvDir = MakeAutoBtn("打开录像夹", OnOpenKsvFolder);
            _tip.SetToolTip(_btnOpenKsvDir, "在文件资源管理器中打开本机计时录像目录");
            _btnOpenKsvDir.Margin = new Padding(0);
            row2Btns.Controls.AddRange(new Control[] { _btnRescanKsv, _btnChangeKsvDir, _btnOpenKsvDir });
            row2.Controls.Add(_lblKsvSummary, 0, 0);
            row2.Controls.Add(row2Btns, 1, 0);

            topPanel.Controls.Add(row1, 0, 0);
            topPanel.Controls.Add(row2, 0, 1);

            var topDivider = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.FromArgb(216, 224, 234) };

            // ================= 2. 底部独立功能入口 + 主打包栏（紧凑无多余留白）=================
            var bottomDivider = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(216, 224, 234) };

            var bottomPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = Color.White,
                Padding = new Padding(12, 8, 12, 8)
            };
            bottomPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            bottomPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var bottomBtnRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 0, 0, 6)
            };
            bottomBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bottomBtnRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bottomBtnRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var leftTools = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0)
            };
            _btnOpenAdvanced = MakeAutoBtn("详细编辑", OnOpenAdvancedDialog, 14, 5);
            _tip.SetToolTip(_btnOpenAdvanced, "打开全部 40 关详细表格、拖放批量导入、便携方案分享与一键还原原版");
            _btnOpenTrackRef = MakeAutoBtn("地图对照表", OnOpenTrackRefDialog, 14, 5);
            _tip.SetToolTip(_btnOpenTrackRef, "查询全部官方地图中文名与计时 KSV 文件名对照表（支持搜索与导出 CSV）");
            _btnOpenUnlock = MakeAutoBtn("解锁进度", OnOpenUnlockDialog, 14, 5);
            _tip.SetToolTip(_btnOpenUnlock, "管理挑战者模式开放关卡范围（1~40 关）");
            _btnOpenHelp = MakeAutoBtn("使用说明", OnOpenHelpDialog, 14, 5);
            _tip.SetToolTip(_btnOpenHelp, "查看工具快速上手指南、速度后缀参考与备份安全说明");
            leftTools.Controls.AddRange(new Control[] { _btnOpenAdvanced, _btnOpenTrackRef, _btnOpenUnlock, _btnOpenHelp });

            _btnApply = new Button
            {
                Text = "应用并打包",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 6, 18, 6),
                Margin = new Padding(8, 0, 0, 0),
                Anchor = AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnApply.FlatAppearance.BorderSize = 0;
            _btnApply.Click += OnApplyChanges;

            bottomBtnRow.Controls.Add(leftTools, 0, 0);
            bottomBtnRow.Controls.Add(_btnApply, 1, 0);

            _progressBar = new ProgressBar
            {
                Dock = DockStyle.Fill,
                Height = 12,
                Margin = new Padding(0, 0, 0, 4)
            };

            var statusRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0)
            };
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _lblStatus = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ForeColor = Color.DimGray,
                Text = "就绪",
                Margin = new Padding(0)
            };

            var lnkGithub = new LinkLabel
            {
                Text = "追踪更新：GitHub 开源仓库",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                ForeColor = Color.DimGray,
                LinkColor = Color.FromArgb(26, 115, 232),
                ActiveLinkColor = Color.FromArgb(14, 78, 168),
                Margin = new Padding(12, 0, 0, 0)
            };
            lnkGithub.LinkArea = new LinkArea("追踪更新：".Length, "GitHub 开源仓库".Length);
            _tip.SetToolTip(lnkGithub, HelpDialog.RepoUrl);
            lnkGithub.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(HelpDialog.RepoUrl) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("无法打开浏览器：" + ex.Message, "提示"); }
            };

            statusRow.Controls.Add(_lblStatus, 0, 0);
            statusRow.Controls.Add(lnkGithub, 1, 0);

            bottomPanel.Controls.Add(bottomBtnRow, 0, 0);
            bottomPanel.Controls.Add(_progressBar, 0, 1);
            bottomPanel.Controls.Add(statusRow, 0, 2);

            // ================= 3. 中央极简三步卡片布局 =================
            var mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                Padding = new Padding(12, 10, 12, 10),
                BackColor = Color.FromArgb(245, 247, 251)
            };
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36F));
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40F));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // --- 卡片 1：选择关卡 ---
            var card1 = CreateCard("① 选择挑战者关卡（支持多选）", "点击选关；绿色已自定义、蓝色待应用、红色重复选图");

            // 重复选图自动提醒条（无重复时自动隐藏）
            _dupBanner = new Panel
            {
                Dock = DockStyle.Top,
                Height = 34,
                BackColor = Color.FromArgb(255, 240, 240),
                Padding = new Padding(8, 3, 8, 3),
                Visible = false
            };
            var dupRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1
            };
            dupRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dupRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _lblDupBanner = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(196, 38, 38),
                Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                AutoEllipsis = true
            };
            var btnShowDups = MakeAutoBtn("查看定位", OnShowDuplicateDialog, 8, 2);
            btnShowDups.BackColor = Color.White;
            btnShowDups.ForeColor = Color.FromArgb(196, 38, 38);
            btnShowDups.FlatStyle = FlatStyle.Flat;
            btnShowDups.FlatAppearance.BorderColor = Color.FromArgb(232, 148, 148);
            btnShowDups.Margin = new Padding(4, 0, 0, 0);
            dupRow.Controls.Add(_lblDupBanner, 0, 0);
            dupRow.Controls.Add(btnShowDups, 1, 0);
            _dupBanner.Controls.Add(dupRow);
            _dupBanner.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(242, 194, 194) });

            _lstStages = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 28,
                SelectionMode = SelectionMode.MultiExtended,
                IntegralHeight = true
            };
            _lstStages.DrawItem += LstStages_DrawItem;
            _lstStages.SelectedIndexChanged += (s, e) => UpdateStageDetailCard();
            _lstStages.DoubleClick += (s, e) => OnEditSelectedStageDetail();

            var stageDivider = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(200, 212, 228) };

            var stageFoot = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(10, 8, 10, 8),
                BackColor = Color.FromArgb(236, 242, 250)
            };
            stageFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stageFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stageFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stageFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stageFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblStageCap = new Label
            {
                Text = "当前选中关卡信息",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(46, 78, 122),
                Margin = new Padding(0, 0, 0, 4)
            };

            _lblStageDetail = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
                ForeColor = Color.FromArgb(42, 54, 72),
                Text = "请在上方选择关卡"
            };

            var orderBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0, 0, 0, 6)
            };
            _btnMoveUp = MakeAutoBtn("↑ 上移", (s, e) => MoveSelectedStage(-1), 10, 3);
            _tip.SetToolTip(_btnMoveUp, "将当前关卡与上一关调换顺序");
            _btnMoveDown = MakeAutoBtn("↓ 下移", (s, e) => MoveSelectedStage(1), 10, 3);
            _tip.SetToolTip(_btnMoveDown, "将当前关卡与下一关调换顺序");
            _btnSwapStage = MakeAutoBtn("对调关卡", OnSwapStagesClick, 10, 3);
            _tip.SetToolTip(_btnSwapStage, "按住 Ctrl 选中 2 个关卡可直接对调；单选时弹窗指定目标关号");
            orderBtns.Controls.AddRange(new Control[] { _btnMoveUp, _btnMoveDown, _btnSwapStage });

            var stageFootBtns = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                Margin = new Padding(0)
            };
            _btnStageSubEdit = MakeAutoBtn("三小关编辑", (s, e) => OnEditSelectedStageDetail(), 12, 3);
            _tip.SetToolTip(_btnStageSubEdit, "分别编辑本关的 对决 / 追击 / 逃脱 三小关录像、车体、对手名与偏移参数");
            _btnUndoStage = MakeAutoBtn("撤销待改", OnUndoSelectedStage, 12, 3);
            _tip.SetToolTip(_btnUndoStage, "撤销选中关卡尚未打包的修改");
            stageFootBtns.Controls.AddRange(new Control[] { _btnStageSubEdit, _btnUndoStage });

            stageFoot.Controls.Add(lblStageCap, 0, 0);
            stageFoot.Controls.Add(_lblStageDetail, 0, 1);
            stageFoot.Controls.Add(orderBtns, 0, 2);
            stageFoot.Controls.Add(stageFootBtns, 0, 3);

            card1.Body.Controls.Add(_lstStages);
            card1.Body.Controls.Add(_dupBanner);
            card1.Body.Controls.Add(stageDivider);
            card1.Body.Controls.Add(stageFoot);

            // --- 卡片 2：选择主题（仅已有计时记录的主题）---
            var card2 = CreateCard("② 选择赛道主题", "仅列出本机已有计时录像的主题");
            _lstThemes = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 32,
                IntegralHeight = true
            };
            _lstThemes.DrawItem += LstThemes_DrawItem;
            _lstThemes.SelectedIndexChanged += (s, e) => PopulateTracksForSelectedTheme();

            _lblThemeEmptyHint = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.Gray,
                Padding = new Padding(12),
                Visible = false,
                Text = "当前录像目录未检测到任何计时 .ksv 文件。\r\n\r\n请先在游戏中完成一局个人计时赛，\r\n然后点击顶部「重新检测」按钮。"
            };
            card2.Body.Controls.Add(_lstThemes);
            card2.Body.Controls.Add(_lblThemeEmptyHint);

            // --- 卡片 3：选择本机计时赛道（以赛道中文名呈现）---
            var card3 = CreateCard("③ 选择该主题下已录制的赛道", "已选过的赛道会自动标出对应关号，方便核对");
            _lstTracks = new ListBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 32,
                IntegralHeight = true
            };
            _lstTracks.DrawItem += LstTracks_DrawItem;
            _lstTracks.SelectedIndexChanged += (s, e) => UpdateKsvDetailCard();
            _lstTracks.DoubleClick += (s, e) => OnAssignSelectedTrackToStages();

            var ksvDivider = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(200, 212, 228) };

            var ksvFoot = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(10, 8, 10, 8),
                BackColor = Color.FromArgb(234, 245, 238)
            };
            ksvFoot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            ksvFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ksvFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ksvFoot.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblKsvCap = new Label
            {
                Text = "已选计时录像详情",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(24, 114, 62),
                Margin = new Padding(0, 0, 0, 4)
            };

            _lblKsvDetail = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 8),
                ForeColor = Color.FromArgb(40, 56, 48),
                Text = "请先在中间点击主题，再在此处选择赛道计时影子"
            };
            _btnAssignToStage = new Button
            {
                Text = "设为所选关卡对手",
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 7, 10, 7),
                Margin = new Padding(0),
                Font = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Bold),
                BackColor = Color.FromArgb(24, 148, 86),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnAssignToStage.FlatAppearance.BorderSize = 0;
            _btnAssignToStage.Click += (s, e) => OnAssignSelectedTrackToStages();
            ksvFoot.Controls.Add(lblKsvCap, 0, 0);
            ksvFoot.Controls.Add(_lblKsvDetail, 0, 1);
            ksvFoot.Controls.Add(_btnAssignToStage, 0, 2);

            card3.Body.Controls.Add(_lstTracks);
            card3.Body.Controls.Add(ksvDivider);
            card3.Body.Controls.Add(ksvFoot);

            mainLayout.Controls.Add(card1.Container, 0, 0);
            mainLayout.Controls.Add(card2.Container, 1, 0);
            mainLayout.Controls.Add(card3.Container, 2, 0);

            Controls.Add(mainLayout);
            Controls.Add(topDivider);
            Controls.Add(topPanel);
            Controls.Add(bottomDivider);
            Controls.Add(bottomPanel);

            UpdateButtonsState();
        }

        private sealed class CardControls
        {
            public Panel Container;
            public Panel Body;
        }

        private static Button MakeAutoBtn(string text, EventHandler onClick, int padX = 10, int padY = 4)
        {
            var btn = new Button
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(padX, padY, padX, padY),
                Margin = new Padding(0, 0, 6, 0)
            };
            btn.Click += onClick;
            return btn;
        }

        private static CardControls CreateCard(string title, string subtitle)
        {
            var container = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(6, 0, 6, 0),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };

            var header = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.FromArgb(238, 243, 250),
                Padding = new Padding(10, 6, 10, 6)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var lblT = new Label
            {
                Text = title,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 2),
                Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold),
                ForeColor = Color.FromArgb(28, 46, 74)
            };
            var lblS = new Label
            {
                Text = subtitle,
                AutoSize = true,
                Margin = new Padding(0),
                Font = new Font("Microsoft YaHei UI", 8.2F),
                ForeColor = Color.FromArgb(95, 110, 130)
            };
            header.Controls.Add(lblT, 0, 0);
            header.Controls.Add(lblS, 0, 1);

            var hdrDiv = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Color.FromArgb(212, 222, 236) };
            var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
            container.Controls.Add(body);
            container.Controls.Add(hdrDiv);
            container.Controls.Add(header);

            return new CardControls { Container = container, Body = body };
        }

        private async void MainForm_Shown(object sender, EventArgs e)
        {
            _ksvScanFolder = !string.IsNullOrWhiteSpace(_settings.LastKsvDir) && Directory.Exists(_settings.LastKsvDir)
                ? _settings.LastKsvDir
                : ChallengerEngine.GetDefaultKsvFolder();

            string autoDir = ChallengerEngine.AutoDetectGameDir(_settings.LastGameDir);
            if (!string.IsNullOrEmpty(autoDir))
            {
                await LoadGameAndScanAsync(autoDir);
            }
            else
            {
                _lblGameDir.Text = "游戏目录：未自动检测到（请点击右侧「切换游戏目录」或拖入游戏文件夹）";
                await RescanLocalKsvAsync();
                SetStatus("请先选择跑跑卡丁车 64 位单机客户端目录。");
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_env != null) _settings.LastGameDir = _env.GameDir;
            _settings.LastKsvDir = _ksvScanFolder;
            PresetStore.SaveSettings(_settings);
            base.OnFormClosing(e);
        }

        private async Task LoadGameAndScanAsync(string gameDir)
        {
            if (_isBusy) return;
            SetBusy(true, 10, "正在识别游戏客户端与赛道词典...");
            try
            {
                GameEnvironmentInfo env = null;
                TrackCatalog catalog = null;
                ItemCatalog itemCatalog = null;
                List<StageConfig> stages = null;
                LocalKsvLibrary ksvLib = null;

                await Task.Run(() =>
                {
                    env = ChallengerEngine.ProbeGame(gameDir, msg => SafeStatus(msg));
                    SafeProgress(30, "正在加载全部官方赛道名称与圈数...");
                    catalog = TrackCatalog.LoadFromGameDir(gameDir, env.RegionCode, msg => SafeStatus(msg));
                    SafeProgress(52, "正在加载车辆、角色与喷漆中文名称库...");
                    itemCatalog = ItemCatalog.LoadFromGameDir(gameDir, env.RegionCode, msg => SafeStatus(msg));
                    SafeProgress(74, "正在读取 1~40 关挑战者配置...");
                    stages = ChallengerEngine.LoadStages(env, catalog);
                    SafeProgress(90, "正在自动扫描本机计时赛 .ksv 录像...");
                    ksvLib = LocalKsvLibrary.ScanFolder(_ksvScanFolder, catalog);
                });

                _env = env;
                _catalog = catalog;
                _itemCatalog = itemCatalog;
                _stages = stages;
                _ksvLib = ksvLib;
                _settings.LastGameDir = gameDir;
                PresetStore.SaveSettings(_settings);

                RefreshTopBanner();
                RefreshStageList(keepSelection: false);
                RefreshKsvPanels();

                SetStatus(string.Format("就绪：已加载 {0} 个关卡、{1} 条官方赛道，本机检测到 {2} 份计时录像。",
                    _stages.Count, _catalog.Count, _ksvLib.Records.Count));
            }
            catch (Exception ex)
            {
                _env = null;
                _stages.Clear();
                RefreshTopBanner();
                RefreshStageList(false);
                SetStatus("加载失败: " + ex.Message);
                MessageBox.Show("加载游戏目录失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false, 0, null);
            }
        }

        private async Task RescanLocalKsvAsync()
        {
            if (_isBusy) return;
            SetBusy(true, 30, "正在重新检测本机计时赛 .ksv 录像...");
            try
            {
                LocalKsvLibrary lib = await Task.Run(() => LocalKsvLibrary.ScanFolder(_ksvScanFolder, _catalog));
                _ksvLib = lib;
                RefreshKsvPanels();
                SetStatus(string.Format("重新检测完成：共找到 {0} 份有效计时录像（{1} 个主题 / {2} 张赛道）。",
                    lib.Records.Count, lib.DistinctThemeCount, lib.DistinctTrackCount));
            }
            finally
            {
                SetBusy(false, 0, null);
            }
        }

        private void RefreshTopBanner()
        {
            if (_env == null)
            {
                _lblGameDir.Text = "游戏目录：未加载";
                _btnMenuEntry.Enabled = false;
                _btnMenuEntry.Text = "解锁入口";
                _btnOpenUnlock.Text = "解锁进度";
                return;
            }

            _lblGameDir.Text = string.Format("游戏目录：{0}   [{1}]",
                _env.GameDir, _env.RegionCode.ToUpperInvariant());
            var modSt = ProgressionManager.InspectStatus(_env.GameDir);
            if (modSt.IsFullyActive)
            {
                var pData = ProgressionManager.LoadProgress(_env.GameDir, modSt.ActivePlayerName);
                _btnOpenUnlock.Text = string.Format("闯关进度 ({0}/40)", pData.ClearedStages);
            }
            else
            {
                _btnOpenUnlock.Text = "闯关进度";
            }

            if (_env.MenuStatus == MenuEntryStatus.Unlocked)
            {
                _btnMenuEntry.Text = "入口已解锁 ✓";
                _btnMenuEntry.BackColor = Color.FromArgb(232, 248, 236);
                _btnMenuEntry.ForeColor = Color.FromArgb(20, 118, 60);
                _btnMenuEntry.FlatStyle = FlatStyle.Flat;
                _btnMenuEntry.FlatAppearance.BorderColor = Color.FromArgb(146, 210, 164);
                _btnMenuEntry.Enabled = _env.HasMenuBackup;
            }
            else if (_env.MenuStatus == MenuEntryStatus.Locked)
            {
                _btnMenuEntry.Text = "解锁挑战者入口";
                _btnMenuEntry.BackColor = Color.FromArgb(255, 242, 222);
                _btnMenuEntry.ForeColor = Color.FromArgb(180, 90, 0);
                _btnMenuEntry.FlatStyle = FlatStyle.Flat;
                _btnMenuEntry.FlatAppearance.BorderColor = Color.FromArgb(238, 178, 96);
                _btnMenuEntry.Enabled = true;
            }
            else
            {
                _btnMenuEntry.Text = "无菜单补丁";
                _btnMenuEntry.Enabled = false;
            }
        }

        private void RefreshStageList(bool keepSelection)
        {
            var prevSelected = new HashSet<int>();
            if (keepSelection)
            {
                foreach (int idx in _lstStages.SelectedIndices) prevSelected.Add(idx);
            }
            int topIdx = _lstStages.TopIndex;

            _lstStages.BeginUpdate();
            _lstStages.Items.Clear();
            foreach (var st in _stages)
                _lstStages.Items.Add(st);

            if (prevSelected.Count > 0)
            {
                foreach (int idx in prevSelected)
                {
                    if (idx >= 0 && idx < _lstStages.Items.Count)
                        _lstStages.SetSelected(idx, true);
                }
            }
            else if (_lstStages.Items.Count > 0)
            {
                _lstStages.SetSelected(0, true);
            }

            if (topIdx >= 0 && topIdx < _lstStages.Items.Count)
                _lstStages.TopIndex = topIdx;
            _lstStages.EndUpdate();

            RebuildUsageIndex();
            _lstThemes?.Invalidate();
            _lstTracks?.Invalidate();
            UpdateStageDetailCard();
            UpdateKsvDetailCard();
            UpdateButtonsState();
        }

        private void RebuildUsageIndex()
        {
            var byPath = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
            var byMd5 = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
            var byTrack = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);

            void add(Dictionary<string, SortedSet<int>> map, string key, int stageNum)
            {
                if (string.IsNullOrWhiteSpace(key)) return;
                if (!map.TryGetValue(key, out SortedSet<int> set))
                {
                    set = new SortedSet<int>();
                    map[key] = set;
                }
                set.Add(stageNum);
            }

            foreach (var st in _stages)
            {
                bool isCustomizedOrPending = st.HasCustomInLpk || st.HasPendingChanges;
                foreach (var sub in st.AllSubs)
                {
                    if (sub == null || sub.RevertToOriginal) continue;
                    if (!string.IsNullOrWhiteSpace(sub.PendingKsvPath))
                    {
                        add(byPath, sub.PendingKsvPath, st.StageNumber);
                        add(byTrack, sub.TrackId, st.StageNumber);
                    }
                    else if (isCustomizedOrPending)
                    {
                        if (!string.IsNullOrWhiteSpace(sub.CurrentKsvMd5))
                            add(byMd5, sub.CurrentKsvMd5, st.StageNumber);
                        add(byTrack, sub.TrackId, st.StageNumber);
                    }
                }
            }

            _usedByPath = byPath.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
            _usedByMd5 = byMd5.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);
            _usedByTrack = byTrack.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.OrdinalIgnoreCase);

            var themeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (_ksvLib != null)
            {
                foreach (var rec in _ksvLib.Records)
                {
                    if (GetExactUsedStages(rec).Count > 0)
                    {
                        themeCounts.TryGetValue(rec.ThemeKey, out int c);
                        themeCounts[rec.ThemeKey] = c + 1;
                    }
                }
            }
            _themeUsedCounts = themeCounts;

            // 检测当前 1~40 关中的重复选图
            _duplicateGroups = ChallengerEngine.FindDuplicateTracks(_stages);
            var dupMap = new Dictionary<int, List<int>>();
            int dupStageTotal = 0;
            foreach (var g in _duplicateGroups)
            {
                dupStageTotal += g.StageNumbers.Count;
                foreach (int sn in g.StageNumbers)
                    dupMap[sn] = g.StageNumbers;
            }
            _duplicateByStage = dupMap;

            if (_dupBanner != null)
            {
                if (_duplicateGroups.Count > 0)
                {
                    _lblDupBanner.Text = string.Format("⚠ 检测到 {0} 组重复赛道（涉及 {1} 关）", _duplicateGroups.Count, dupStageTotal);
                    _dupBanner.Visible = true;
                }
                else
                {
                    _dupBanner.Visible = false;
                }
            }
        }

        private List<int> GetExactUsedStages(LocalKsvRecord rec)
        {
            if (rec == null) return new List<int>();
            var set = new SortedSet<int>();
            if (!string.IsNullOrEmpty(rec.FilePath) && _usedByPath.TryGetValue(rec.FilePath, out var pList))
                foreach (int s in pList) set.Add(s);
            if (!string.IsNullOrEmpty(rec.FileMd5) && _usedByMd5.TryGetValue(rec.FileMd5, out var mList))
                foreach (int s in mList) set.Add(s);
            return set.ToList();
        }

        private List<int> GetSameTrackUsedStages(LocalKsvRecord rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TrackId)) return new List<int>();
            return _usedByTrack.TryGetValue(rec.TrackId, out var list) ? list : new List<int>();
        }

        private static string FormatStageList(List<int> stages)
        {
            if (stages == null || stages.Count == 0) return string.Empty;
            if (stages.Count <= 3) return "第" + string.Join(",", stages) + "关";
            return string.Format("第{0},{1}关等{2}关", stages[0], stages[1], stages.Count);
        }

        private void RefreshKsvPanels()
        {
            if (_ksvLib == null)
            {
                _lblKsvSummary.Text = "本机计时录像：未扫描";
                return;
            }

            _lblKsvSummary.Text = string.Format("本机计时录像：检测到 {0} 份有效录像（{1} 个主题 / {2} 张赛道）  目录：{3}",
                _ksvLib.Records.Count, _ksvLib.DistinctThemeCount, _ksvLib.DistinctTrackCount, _ksvScanFolder);
            _lblKsvSummary.ForeColor = _ksvLib.Records.Count > 0 ? Color.FromArgb(22, 118, 62) : Color.FromArgb(180, 95, 0);

            string prevThemeKey = (_lstThemes.SelectedItem as ThemeSummary)?.ThemeKey;

            _lstThemes.BeginUpdate();
            _lstThemes.Items.Clear();
            var themes = _ksvLib.GetAvailableThemes();
            foreach (var t in themes)
                _lstThemes.Items.Add(t);
            _lstThemes.EndUpdate();

            bool hasAny = themes.Count > 0;
            _lstThemes.Visible = hasAny;
            _lblThemeEmptyHint.Visible = !hasAny;

            if (hasAny)
            {
                int restoreIdx = 0;
                if (!string.IsNullOrEmpty(prevThemeKey))
                {
                    for (int i = 0; i < themes.Count; i++)
                    {
                        if (string.Equals(themes[i].ThemeKey, prevThemeKey, StringComparison.OrdinalIgnoreCase))
                        {
                            restoreIdx = i;
                            break;
                        }
                    }
                }
                _lstThemes.SelectedIndex = restoreIdx;
            }
            else
            {
                _lstTracks.Items.Clear();
                UpdateKsvDetailCard();
            }
            RebuildUsageIndex();
            _lstThemes.Invalidate();
            _lstTracks.Invalidate();
            UpdateButtonsState();
        }

        private void PopulateTracksForSelectedTheme()
        {
            _lstTracks.BeginUpdate();
            _lstTracks.Items.Clear();
            if (_ksvLib != null && _lstThemes.SelectedItem is ThemeSummary theme)
            {
                var recs = _ksvLib.GetRecordsByTheme(theme.ThemeKey);
                foreach (var r in recs)
                    _lstTracks.Items.Add(r);
            }
            if (_lstTracks.Items.Count > 0)
                _lstTracks.SelectedIndex = 0;
            _lstTracks.EndUpdate();
            UpdateKsvDetailCard();
        }

        private void UpdateStageDetailCard()
        {
            if (_lstStages.SelectedIndices.Count == 0 || _stages.Count == 0)
            {
                _lblStageDetail.Text = "请在上方选择关卡";
                return;
            }

            if (_lstStages.SelectedIndices.Count > 1)
            {
                string extra = _lstStages.SelectedIndices.Count == 2 ? "；点下方「对调关卡」可直接互换这两关" : "";
                _lblStageDetail.Text = string.Format("已多选 {0} 个关卡{1}", _lstStages.SelectedIndices.Count, extra);
            }
            else if (_lstStages.SelectedItem is StageConfig st)
            {
                SubStageConfig s1 = st.Sub1 ?? st.Sub2 ?? st.Sub3;
                string trackName = _catalog != null ? _catalog.GetDisplayName(s1.TrackId) : string.Empty;
                if (string.IsNullOrEmpty(trackName)) trackName = s1.TrackId;
                int tms = !string.IsNullOrEmpty(s1.PendingKsvPath) && s1.PendingKsvBestTimeMs > 0
                    ? s1.PendingKsvBestTimeMs : s1.CurrentKsvBestTimeMs;
                string timeStr = tms > 0 ? new KsvInfo { BestTimeMs = tms }.FormattedTime : "-";
                string dupWarn = _duplicateByStage.TryGetValue(st.StageNumber, out var dupList)
                    ? string.Format("  ⚠ 与 {0} 重复", FormatStageList(dupList.Where(n => n != st.StageNumber).ToList()))
                    : string.Empty;
                _lblStageDetail.Text = string.Format("第 {0} 关：{1}（{2}圈）{3}\r\n对手：{4}   |   影子成绩：{5}",
                    st.StageNumber, trackName, s1.Laps, dupWarn, s1.CharacterName, timeStr);
            }
            UpdateButtonsState();
        }

        private void UpdateKsvDetailCard()
        {
            if (!(_lstTracks.SelectedItem is LocalKsvRecord rec))
            {
                _lblKsvDetail.Text = "请先在中间点击主题，再在此处选择已有计时录像的赛道";
                UpdateButtonsState();
                return;
            }

            string kartName = rec.KartId.HasValue
                ? (_itemCatalog != null ? _itemCatalog.GetKartNameOnly(rec.KartId.Value) : ("#" + rec.KartId.Value))
                : "-";
            string charName = rec.CharacterId.HasValue
                ? (_itemCatalog != null ? _itemCatalog.GetCharacterNameOnly(rec.CharacterId.Value) : ("#" + rec.CharacterId.Value))
                : "-";

            var exactUsed = GetExactUsedStages(rec);
            var sameTrackUsed = GetSameTrackUsedStages(rec);
            string usedNote;
            if (exactUsed.Count > 0)
                usedNote = "已选用：" + FormatStageList(exactUsed);
            else if (sameTrackUsed.Count > 0)
                usedNote = "同赛道已用于：" + FormatStageList(sameTrackUsed);
            else
                usedNote = "尚未选用";

            _lblKsvDetail.Text = string.Format(
                "赛道：{0}（官方 {1} 圈 · {2}）\r\n" +
                "成绩：{3}  |  车手：{4}  |  {5} / {6}\r\n" +
                "状态：{7}  |  文件：{8}",
                rec.TrackDisplayName, rec.SuggestedLaps, rec.SpeedName,
                rec.FormattedTime, string.IsNullOrEmpty(rec.RiderName) ? "-" : rec.RiderName,
                kartName, charName, usedNote, rec.FileName);
            UpdateButtonsState();
        }

        private void OnAssignSelectedTrackToStages()
        {
            if (_isBusy || _lstStages.SelectedIndices.Count == 0) return;
            if (!(_lstTracks.SelectedItem is LocalKsvRecord rec)) return;

            var indices = new List<int>();
            foreach (int idx in _lstStages.SelectedIndices) indices.Add(idx);

            foreach (int idx in indices)
            {
                StageConfig st = _stages[idx];
                SubStageConfig[] targets = _settings.ShareKsvAcrossSubStages ? st.AllSubs : new[] { st.Sub1 };
                foreach (SubStageConfig sub in targets)
                {
                    if (sub == null) continue;
                    sub.PendingKsvPath = rec.FilePath;
                    sub.PendingKsvBestTimeMs = rec.BestTimeMs;
                    sub.TrackId = rec.TrackId;
                    sub.Laps = rec.SuggestedLaps;
                    if (_settings.AutoFillRiderName && !string.IsNullOrWhiteSpace(rec.RiderName))
                        sub.CharacterName = rec.RiderName;
                    if (_settings.AutoSyncAppearance)
                    {
                        if (rec.KartId.HasValue) sub.KartId = rec.KartId.Value;
                        if (rec.CharacterId.HasValue) sub.CharacterId = rec.CharacterId.Value;
                        if (rec.UniformId.HasValue) sub.UniformId = rec.UniformId.Value;
                        if (rec.ColorId.HasValue) sub.ColorId = rec.ColorId.Value;
                        if (rec.DyeId.HasValue) sub.DyeId = rec.DyeId.Value;
                    }
                    sub.RevertToOriginal = false;
                    sub.IsModified = true;
                }
            }

            // 单选时贴心自动选中下一关，方便连续配对第 1 关 -> 第 2 关 -> 第 3 关
            int nextIndex = (indices.Count == 1 && indices[0] + 1 < _stages.Count) ? indices[0] + 1 : -1;
            RefreshStageList(keepSelection: nextIndex < 0);
            if (nextIndex >= 0)
            {
                _lstStages.ClearSelected();
                _lstStages.SetSelected(nextIndex, true);
            }

            var dupNow = _duplicateGroups.FirstOrDefault(g => string.Equals(g.TrackId, rec.TrackId, StringComparison.OrdinalIgnoreCase));
            if (dupNow != null)
            {
                SetStatus(string.Format("⚠ 注意：「{0}」当前同时出现在 {1}（已标红提醒）！点击右下角「应用并打包」生效。",
                    rec.TrackDisplayName, FormatStageList(dupNow.StageNumbers)));
            }
            else
            {
                SetStatus(string.Format("已将「{0} ({1})」设入待替换清单，点击右下角「应用并打包」生效。",
                    rec.TrackDisplayName, rec.FormattedTime));
            }
        }

        private void MoveSelectedStage(int delta)
        {
            if (_isBusy || _lstStages.SelectedIndices.Count != 1) return;
            int idx = _lstStages.SelectedIndices[0];
            int targetIdx = idx + delta;
            if (targetIdx < 0 || targetIdx >= _stages.Count) return;

            ChallengerEngine.SwapStages(_stages[idx], _stages[targetIdx]);
            RefreshStageList(keepSelection: false);
            _lstStages.ClearSelected();
            _lstStages.SetSelected(targetIdx, true);
            SetStatus(string.Format("已将第 {0} 关与第 {1} 关调换顺序（点击「应用并打包」生效）。",
                _stages[idx].StageNumber, _stages[targetIdx].StageNumber));
        }

        private void OnSwapStagesClick(object sender, EventArgs e)
        {
            if (_isBusy || _stages.Count < 2) return;

            if (_lstStages.SelectedIndices.Count == 2)
            {
                int i1 = _lstStages.SelectedIndices[0];
                int i2 = _lstStages.SelectedIndices[1];
                ChallengerEngine.SwapStages(_stages[i1], _stages[i2]);
                RefreshStageList(keepSelection: true);
                SetStatus(string.Format("已将第 {0} 关与第 {1} 关互换位置（点击「应用并打包」生效）。",
                    _stages[i1].StageNumber, _stages[i2].StageNumber));
                return;
            }

            if (_lstStages.SelectedIndices.Count != 1)
            {
                MessageBox.Show("请先选择 1 个关卡（弹窗指定目标关号），或按住 Ctrl 选择 2 个关卡直接对调。",
                    "对调关卡", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int srcIdx = _lstStages.SelectedIndices[0];
            int targetStageNum = PromptSwapTargetStage(_stages[srcIdx].StageNumber);
            if (targetStageNum <= 0) return;

            int dstIdx = _stages.FindIndex(s => s.StageNumber == targetStageNum);
            if (dstIdx < 0 || dstIdx == srcIdx) return;

            ChallengerEngine.SwapStages(_stages[srcIdx], _stages[dstIdx]);
            RefreshStageList(keepSelection: false);
            _lstStages.ClearSelected();
            _lstStages.SetSelected(dstIdx, true);
            SetStatus(string.Format("已将第 {0} 关与第 {1} 关对调顺序（点击「应用并打包」生效）。",
                _stages[srcIdx].StageNumber, _stages[dstIdx].StageNumber));
        }

        private int PromptSwapTargetStage(int currentStageNum)
        {
            using (var dlg = new Form
            {
                AutoScaleMode = AutoScaleMode.Font,
                Text = "对调关卡顺序",
                Font = new Font("Microsoft YaHei UI", 9F),
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ClientSize = new Size(360, 165)
            })
            {
                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(14, 12, 14, 12) };
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
                row.Controls.Add(new Label { Text = string.Format("将第 {0} 关与第", currentStageNum), AutoSize = true, Margin = new Padding(0, 5, 6, 0) });
                var num = new NumericUpDown
                {
                    Width = 66,
                    Minimum = 1,
                    Maximum = _stages.Count,
                    Value = currentStageNum < _stages.Count ? currentStageNum + 1 : 1,
                    Margin = new Padding(0, 2, 6, 0)
                };
                row.Controls.Add(num);
                row.Controls.Add(new Label { Text = "关对调", AutoSize = true, Margin = new Padding(0, 5, 0, 0) });

                var lblPreview = new Label { AutoSize = true, ForeColor = Color.SteelBlue, Margin = new Padding(0, 0, 0, 12) };
                void updatePreview()
                {
                    var st = _stages.FirstOrDefault(x => x.StageNumber == (int)num.Value);
                    if (st != null)
                    {
                        var s1 = st.Sub1 ?? st.Sub2 ?? st.Sub3;
                        string tn = _catalog != null ? _catalog.GetDisplayName(s1.TrackId) : string.Empty;
                        lblPreview.Text = string.Format("目标关当前赛道：{0}（{1}）",
                            string.IsNullOrEmpty(tn) ? s1.TrackId : tn, s1.CharacterName);
                    }
                }
                num.ValueChanged += (s, e) => updatePreview();
                updatePreview();

                var foot = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0) };
                var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 4, 12, 4) };
                var btnOk = new Button
                {
                    Text = "确认对调",
                    DialogResult = DialogResult.OK,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = new Padding(12, 4, 12, 4),
                    Margin = new Padding(0, 0, 8, 0),
                    BackColor = Color.FromArgb(26, 115, 232),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat
                };
                btnOk.FlatAppearance.BorderSize = 0;
                foot.Controls.Add(btnCancel);
                foot.Controls.Add(btnOk);

                root.Controls.Add(row, 0, 0);
                root.Controls.Add(lblPreview, 0, 1);
                root.Controls.Add(foot, 0, 2);
                dlg.Controls.Add(root);
                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;

                return dlg.ShowDialog(this) == DialogResult.OK ? (int)num.Value : -1;
            }
        }

        private void OnShowDuplicateDialog(object sender, EventArgs e)
        {
            if (_duplicateGroups.Count == 0)
            {
                MessageBox.Show("当前 1~40 关没有重复赛道！", "重复选图检查", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new Form
            {
                AutoScaleMode = AutoScaleMode.Font,
                Text = "重复选图清单（双击直接定位到该关）",
                Font = new Font("Microsoft YaHei UI", 9F),
                StartPosition = FormStartPosition.CenterParent,
                MinimumSize = new Size(460, 340),
                Size = new Size(500, 400)
            })
            {
                var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(12, 10, 12, 10) };
                root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
                root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                var lblInfo = new Label
                {
                    AutoSize = true,
                    ForeColor = Color.FromArgb(180, 40, 40),
                    Margin = new Padding(0, 0, 0, 8),
                    Text = string.Format("共发现 {0} 组同一张赛道出现在多个关卡，双击任意一项即可跳转并替换：", _duplicateGroups.Count)
                };

                var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = true, ItemHeight = 26, Margin = new Padding(0, 0, 0, 10) };
                var stageTargets = new List<int>();
                foreach (var g in _duplicateGroups)
                {
                    string tn = _catalog != null ? _catalog.GetDisplayName(g.TrackId) : string.Empty;
                    if (string.IsNullOrEmpty(tn)) tn = g.TrackId;
                    foreach (int sn in g.StageNumbers)
                    {
                        var st = _stages.FirstOrDefault(x => x.StageNumber == sn);
                        string opp = st != null && st.Sub1 != null ? st.Sub1.CharacterName : string.Empty;
                        list.Items.Add(string.Format("第 {0:D2} 关 · {1}（对手：{2}）  ← 共 {3} 关重复",
                            sn, tn, opp, g.StageNumbers.Count));
                        stageTargets.Add(sn);
                    }
                }
                if (list.Items.Count > 0) list.SelectedIndex = 0;

                void jumpSelected()
                {
                    if (list.SelectedIndex < 0 || list.SelectedIndex >= stageTargets.Count) return;
                    int targetNum = stageTargets[list.SelectedIndex];
                    int idx = _stages.FindIndex(x => x.StageNumber == targetNum);
                    if (idx >= 0)
                    {
                        _lstStages.ClearSelected();
                        _lstStages.SetSelected(idx, true);
                        _lstStages.TopIndex = Math.Max(0, idx - 3);
                    }
                    dlg.Close();
                }
                list.DoubleClick += (s2, e2) => jumpSelected();

                var foot = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.RightToLeft, Margin = new Padding(0) };
                var btnClose = new Button { Text = "关闭", DialogResult = DialogResult.Cancel, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12, 4, 12, 4) };
                var btnJump = new Button
                {
                    Text = "定位到选中关卡",
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = new Padding(12, 4, 12, 4),
                    Margin = new Padding(0, 0, 8, 0),
                    BackColor = Color.FromArgb(26, 115, 232),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.Flat
                };
                btnJump.FlatAppearance.BorderSize = 0;
                btnJump.Click += (s2, e2) => jumpSelected();
                foot.Controls.Add(btnClose);
                foot.Controls.Add(btnJump);

                root.Controls.Add(lblInfo, 0, 0);
                root.Controls.Add(list, 0, 1);
                root.Controls.Add(foot, 0, 2);
                dlg.Controls.Add(root);
                dlg.AcceptButton = btnJump;
                dlg.CancelButton = btnClose;
                dlg.ShowDialog(this);
            }
        }

        private void OnUndoSelectedStage(object sender, EventArgs e)
        {
            if (_env == null || _isBusy || _lstStages.SelectedIndices.Count == 0) return;
            // 仅撤销尚未打包的待应用改动（重新从当前包里恢复该关视图）
            var fresh = ChallengerEngine.LoadStages(_env, _catalog);
            var map = new Dictionary<int, StageConfig>();
            foreach (var f in fresh) map[f.StageNumber] = f;

            foreach (int idx in _lstStages.SelectedIndices)
            {
                int num = _stages[idx].StageNumber;
                if (map.TryGetValue(num, out StageConfig origCurrent))
                    _stages[idx] = origCurrent;
            }
            RefreshStageList(keepSelection: true);
            SetStatus("已撤销选中关卡尚未打包的改动。");
        }

        private void OnEditSelectedStageDetail()
        {
            if (_env == null || _isBusy || !(_lstStages.SelectedItem is StageConfig st)) return;
            using (var dlg = new SubStageEditDialog(st, _catalog, _itemCatalog, _ksvScanFolder))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                    RefreshStageList(keepSelection: true);
            }
        }

        private void OnOpenAdvancedDialog(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            int selIdx = _lstStages.SelectedIndex >= 0 ? _lstStages.SelectedIndex : 0;
            using (var dlg = new AdvancedStagesDialog(_env, _catalog, _itemCatalog, _stages, _settings, selIdx))
            {
                dlg.ShowDialog(this);
                _stages = dlg.LatestStages;
                RefreshTopBanner();
                RefreshStageList(keepSelection: true);
            }
        }

        private void OnOpenTrackRefDialog(object sender, EventArgs e)
        {
            if (_catalog == null || _catalog.Count == 0)
            {
                MessageBox.Show("请先选择有效的游戏目录，程序将自动载入客户端内全部官方赛道对照表。", "提示",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dlg = new TrackReferenceDialog(_catalog, _ksvLib))
            {
                dlg.ShowDialog(this);
            }
        }

        private void OnOpenUnlockDialog(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            using (var dlg = new UnlockManagerDialog(_env, _stages))
            {
                dlg.ShowDialog(this);
                if (dlg.SavedChanges)
                {
                    RefreshTopBanner();
                    RefreshStageList(keepSelection: true);
                }
            }
        }

        private void OnOpenHelpDialog(object sender, EventArgs e)
        {
            using (var dlg = new HelpDialog())
            {
                dlg.ShowDialog(this);
            }
        }

        private void OnBrowseGameDir(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog
            {
                Description = "选择跑跑卡丁车（64位 LPK 单机版）游戏根目录",
                SelectedPath = _env != null && Directory.Exists(_env.GameDir) ? _env.GameDir : string.Empty
            })
            {
                if (fbd.ShowDialog(this) == DialogResult.OK)
                    _ = LoadGameAndScanAsync(fbd.SelectedPath);
            }
        }

        private void OnRescanKsv(object sender, EventArgs e)
        {
            _ = RescanLocalKsvAsync();
        }

        private void OnChangeKsvFolder(object sender, EventArgs e)
        {
            using (var fbd = new FolderBrowserDialog
            {
                Description = "选择存放计时赛 .ksv 录像的文件夹（默认：我的文档\\跑跑卡丁车\\玩家资料）",
                SelectedPath = Directory.Exists(_ksvScanFolder) ? _ksvScanFolder : string.Empty
            })
            {
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    _ksvScanFolder = fbd.SelectedPath;
                    _settings.LastKsvDir = _ksvScanFolder;
                    PresetStore.SaveSettings(_settings);
                    _ = RescanLocalKsvAsync();
                }
            }
        }

        private void OnOpenKsvFolder(object sender, EventArgs e)
        {
            if (Directory.Exists(_ksvScanFolder))
                Process.Start("explorer.exe", _ksvScanFolder);
            else
                MessageBox.Show("录像文件夹不存在：\r\n" + _ksvScanFolder, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private async void OnApplyChanges(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            int pendingCount = _stages.Count(s => s.HasPendingChanges);
            if (pendingCount == 0)
            {
                MessageBox.Show("当前还没有待应用的修改。\r\n\r\n请先在上方依次：① 选关卡 → ② 选主题 → ③ 选赛道，然后点击「设为左侧所选关卡的对手影子」。",
                    "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (ChallengerEngine.IsKartRiderRunning())
            {
                MessageBox.Show("检测到游戏正在运行（KartRider.exe），请先关闭游戏再应用修改！",
                    "请先关闭游戏", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string dupAlert = string.Empty;
            if (_duplicateGroups.Count > 0)
            {
                var lines = _duplicateGroups.Take(5).Select(g =>
                {
                    string tn = _catalog != null ? _catalog.GetDisplayName(g.TrackId) : string.Empty;
                    return string.Format("  • {0}：{1}", string.IsNullOrEmpty(tn) ? g.TrackId : tn, FormatStageList(g.StageNumbers));
                });
                dupAlert = string.Format("\r\n\r\n⚠ 提醒：当前存在 {0} 组重复赛道：\r\n{1}{2}",
                    _duplicateGroups.Count,
                    string.Join("\r\n", lines),
                    _duplicateGroups.Count > 5 ? "\r\n  • ..." : "");
            }

            if (MessageBox.Show(
                string.Format("确定将 {0} 个关卡的修改写入游戏并更新校验清单吗？\r\n（首次修改会自动备份原版文件，未改关卡原样无损保留）{1}", pendingCount, dupAlert),
                "确认打包", MessageBoxButtons.YesNo,
                _duplicateGroups.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SetBusy(true, 10, "正在无损重打包并更新 digest.md5 ...");
            try
            {
                ApplyResult res = await Task.Run(() =>
                    ChallengerEngine.ApplyStageChanges(_env, _stages, (p, m) => SafeProgress(p, m)));

                _stages = await Task.Run(() => ChallengerEngine.LoadStages(_env, _catalog));
                RefreshTopBanner();
                RefreshStageList(keepSelection: true);

                SetStatus("应用成功！digest.md5 已自动同步 (" + res.NewLpkMd5 + ")");
                MessageBox.Show(
                    string.Format("打包成功！\r\n\r\n• 更新文件：{0} 项（复用原包 {1}/{2} 项）\r\n• Data\\digest.md5 已同步，现在即可启动游戏体验！",
                        res.ModifiedFiles, res.ReusedRecords, res.TotalRecords),
                    "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                SetStatus("打包失败: " + ex.Message);
                MessageBox.Show("应用修改失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false, 0, null);
            }
        }

        private async void OnToggleMenuEntry(object sender, EventArgs e)
        {
            if (_env == null || _isBusy) return;
            if (_env.MenuStatus == MenuEntryStatus.Locked)
            {
                if (MessageBox.Show("将为当前客户端一键解锁单人游戏中的【挑战者模式】入口按钮，是否继续？",
                    "一键解锁挑战者入口", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                SetBusy(true, 15, "正在解锁挑战者模式菜单入口...");
                try
                {
                    await Task.Run(() => ChallengerEngine.UnlockChallengerMenuEntry(_env, (p, m) => SafeProgress(p, m)));
                    RefreshTopBanner();
                    SetStatus("挑战者模式菜单入口解锁成功！");
                    MessageBox.Show("解锁成功！重启游戏即可在“单人游戏”看到挑战者模式按钮。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { MessageBox.Show("解锁失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally { SetBusy(false, 0, null); }
            }
            else if (_env.MenuStatus == MenuEntryStatus.Unlocked && _env.HasMenuBackup)
            {
                if (MessageBox.Show("当前挑战者入口已解锁。\r\n是否要还原为原版菜单（隐藏挑战者、恢复训练中心）？",
                    "还原原版菜单", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

                SetBusy(true, 40, "正在还原原版菜单...");
                try
                {
                    await Task.Run(() => ChallengerEngine.RestoreOriginalMenuEntry(_env));
                    RefreshTopBanner();
                    SetStatus("主菜单已还原为原版。");
                }
                catch (Exception ex) { MessageBox.Show("还原失败：\r\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                finally { SetBusy(false, 0, null); }
            }
        }

        // ================= 自绘列表：清爽直观、色块区分状态 =================

        private void LstStages_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _lstStages.Items.Count) return;
            var st = (StageConfig)_lstStages.Items[e.Index];
            SubStageConfig s1 = st.Sub1 ?? st.Sub2 ?? st.Sub3;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool locked = _env != null && st.StageNumber > _env.OpenStep;
            bool isDup = _duplicateByStage.TryGetValue(st.StageNumber, out var dupList);

            Color bg = selected ? Color.FromArgb(26, 115, 232) : Color.White;
            if (!selected)
            {
                if (isDup) bg = Color.FromArgb(255, 238, 238);
                else if (st.HasPendingChanges) bg = Color.FromArgb(232, 245, 255);
                else if (st.HasCustomInLpk) bg = Color.FromArgb(236, 250, 238);
                else if (locked) bg = Color.FromArgb(246, 247, 249);
            }

            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);

            string trackName = _catalog != null ? _catalog.GetDisplayName(s1.TrackId) : string.Empty;
            if (string.IsNullOrEmpty(trackName)) trackName = s1.TrackId;

            string tag;
            if (isDup)
                tag = "[重复:" + string.Join(",", dupList.Take(3)) + "]";
            else if (st.HasPendingChanges)
                tag = "[待应用]";
            else if (st.HasCustomInLpk)
                tag = "[已自定义]";
            else if (locked)
                tag = "[已锁]";
            else
                tag = string.Empty;

            string leftText = string.Format("第 {0:D2} 关 · {1}", st.StageNumber, trackName);
            Color fg = selected ? Color.White : (locked ? Color.Gray : Color.FromArgb(35, 48, 66));
            Color tagColor = selected ? (isDup ? Color.FromArgb(255, 224, 224) : Color.FromArgb(220, 238, 255))
                : (isDup ? Color.FromArgb(204, 38, 38)
                : (st.HasPendingChanges ? Color.FromArgb(20, 100, 210)
                : (st.HasCustomInLpk ? Color.FromArgb(22, 130, 68) : Color.Gray)));

            var textRect = new Rectangle(e.Bounds.Left + 8, e.Bounds.Top, e.Bounds.Width - 88, e.Bounds.Height);
            var tagRect = new Rectangle(e.Bounds.Right - 82, e.Bounds.Top, 76, e.Bounds.Height);

            TextRenderer.DrawText(e.Graphics, leftText, Font, textRect, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(tag))
                TextRenderer.DrawText(e.Graphics, tag, Font, tagRect, tagColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private void LstThemes_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _lstThemes.Items.Count) return;
            var t = (ThemeSummary)_lstThemes.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            _themeUsedCounts.TryGetValue(t.ThemeKey, out int usedCnt);

            Color bg = selected
                ? Color.FromArgb(26, 115, 232)
                : (usedCnt > 0 ? Color.FromArgb(238, 250, 242) : (e.Index % 2 == 0 ? Color.White : Color.FromArgb(249, 251, 253)));
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);

            Color fg = selected ? Color.White : Color.FromArgb(35, 48, 66);
            Color cntFg = selected
                ? Color.FromArgb(220, 238, 255)
                : (usedCnt > 0 ? Color.FromArgb(22, 130, 68) : Color.FromArgb(90, 110, 135));

            string rightText = usedCnt > 0
                ? string.Format("已选{0}/{1}", usedCnt, t.Count)
                : (t.Count + " 份");

            var rLeft = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top, e.Bounds.Width - 78, e.Bounds.Height);
            var rRight = new Rectangle(e.Bounds.Right - 72, e.Bounds.Top, 64, e.Bounds.Height);

            TextRenderer.DrawText(e.Graphics, t.ThemeName, Font, rLeft, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, rightText, Font, rRight, cntFg, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private void LstTracks_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _lstTracks.Items.Count) return;
            var rec = (LocalKsvRecord)_lstTracks.Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;

            var exactUsed = GetExactUsedStages(rec);
            var sameTrackUsed = exactUsed.Count == 0 ? GetSameTrackUsedStages(rec) : null;
            bool isExactUsed = exactUsed.Count > 0;
            bool isSameTrack = !isExactUsed && sameTrackUsed != null && sameTrackUsed.Count > 0;

            Color bg;
            if (selected)
                bg = Color.FromArgb(24, 148, 86);
            else if (isExactUsed)
                bg = Color.FromArgb(255, 248, 232); // 柔和暖黄底：一眼看出已选过
            else if (isSameTrack)
                bg = Color.FromArgb(242, 247, 255); // 柔和浅蓝底：同赛道已有其他录像入选
            else
                bg = e.Index % 2 == 0 ? Color.White : Color.FromArgb(249, 251, 253);

            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);

            Color fg = selected ? Color.White : Color.FromArgb(35, 48, 66);
            Color timeFg = selected ? Color.FromArgb(222, 252, 234) : Color.FromArgb(46, 98, 168);

            string leftLabel = rec.TrackDisplayName;
            string badge = string.Empty;
            Color badgeColor = Color.Empty;
            if (isExactUsed)
            {
                badge = "✓ " + FormatStageList(exactUsed);
                badgeColor = selected ? Color.FromArgb(255, 246, 196) : Color.FromArgb(196, 102, 0);
            }
            else if (isSameTrack)
            {
                badge = "同图 " + FormatStageList(sameTrackUsed);
                badgeColor = selected ? Color.FromArgb(215, 242, 255) : Color.FromArgb(56, 114, 192);
            }

            int rightTimeW = 104;
            int badgeW = string.IsNullOrEmpty(badge) ? 0 : 88;
            var rLeft = new Rectangle(e.Bounds.Left + 10, e.Bounds.Top, e.Bounds.Width - rightTimeW - badgeW - 16, e.Bounds.Height);
            var rBadge = new Rectangle(e.Bounds.Right - rightTimeW - badgeW - 6, e.Bounds.Top, badgeW, e.Bounds.Height);
            var rRight = new Rectangle(e.Bounds.Right - rightTimeW - 6, e.Bounds.Top, rightTimeW, e.Bounds.Height);

            TextRenderer.DrawText(e.Graphics, leftLabel, Font, rLeft, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (!string.IsNullOrEmpty(badge))
                TextRenderer.DrawText(e.Graphics, badge, Font, rBadge, badgeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, rec.FormattedTime + " · " + rec.SpeedName, Font, rRight, timeFg, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        private void SetBusy(bool busy, int pct, string status)
        {
            _isBusy = busy;
            _progressBar.Value = Math.Max(0, Math.Min(100, pct));
            if (status != null) _lblStatus.Text = status;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            UpdateButtonsState();
        }

        private void UpdateButtonsState()
        {
            bool hasGame = _env != null && _stages.Count > 0;
            bool canAct = hasGame && !_isBusy;
            int pendingCount = _stages.Count(s => s.HasPendingChanges);

            _btnBrowseGame.Enabled = !_isBusy;
            _btnRescanKsv.Enabled = !_isBusy;
            _btnChangeKsvDir.Enabled = !_isBusy;
            _btnOpenAdvanced.Enabled = canAct;
            _btnOpenTrackRef.Enabled = !_isBusy && _catalog != null && _catalog.Count > 0;
            _btnOpenUnlock.Enabled = canAct;
            int selIdx = _lstStages.SelectedIndices.Count == 1 ? _lstStages.SelectedIndices[0] : -1;
            _btnMoveUp.Enabled = canAct && selIdx > 0;
            _btnMoveDown.Enabled = canAct && selIdx >= 0 && selIdx < _stages.Count - 1;
            _btnSwapStage.Enabled = canAct && (_lstStages.SelectedIndices.Count == 1 || _lstStages.SelectedIndices.Count == 2);
            _btnStageSubEdit.Enabled = canAct && _lstStages.SelectedIndices.Count == 1;
            _btnUndoStage.Enabled = canAct && _lstStages.SelectedIndices.Count > 0;
            _btnAssignToStage.Enabled = canAct && _lstStages.SelectedIndices.Count > 0 && _lstTracks.SelectedItem is LocalKsvRecord;

            _btnApply.Enabled = canAct;
            _btnApply.Text = pendingCount > 0
                ? string.Format("应用并打包 ({0}关)", pendingCount)
                : "应用并打包";

            if (_isBusy) _btnMenuEntry.Enabled = false;
        }

        private void SetStatus(string msg) => _lblStatus.Text = msg;

        private void SafeStatus(string msg)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() => _lblStatus.Text = msg));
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
