using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 单关精细编辑对话框：分别配置 _1(对决)、_2(追击)、_3(逃脱) 的独立 KSV、赛道、圈数、距离、起步偏移，
    /// 车辆/角色/服装/车漆/染色剂全部直接显示官方中文名称并支持一键搜索切换。
    /// </summary>
    public sealed class SubStageEditDialog : Form
    {
        private readonly StageConfig _stage;
        private readonly TrackCatalog _trackCatalog;
        private readonly ItemCatalog _itemCatalog;
        private readonly string _defaultKsvDir;
        private readonly SubStageEditorTab[] _tabs = new SubStageEditorTab[3];

        public SubStageEditDialog(StageConfig stage, TrackCatalog trackCatalog, ItemCatalog itemCatalog, string defaultKsvDir)
        {
            _stage = stage;
            _trackCatalog = trackCatalog;
            _itemCatalog = itemCatalog;
            _defaultKsvDir = defaultKsvDir;

            AutoScaleMode = AutoScaleMode.Font;
            Text = string.Format("三小关编辑 - 第 {0} 关", stage.StageNumber);
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(740, 490);
            BackColor = Color.FromArgb(246, 248, 251);

            var tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(12, 6)
            };

            string[] titles = { "1. 对决模式 (Shadow)", "2. 追击模式 (Tracing)", "3. 逃脱模式 (Escape)" };
            SubStageConfig[] subs = { stage.Sub1, stage.Sub2, stage.Sub3 };

            for (int i = 0; i < 3; i++)
            {
                var tp = new TabPage(titles[i]) { Padding = new Padding(12), BackColor = Color.White };
                var editor = new SubStageEditorTab(this, subs[i], trackCatalog, itemCatalog, defaultKsvDir);
                _tabs[i] = editor;
                tp.Controls.Add(editor.Root);
                tabControl.TabPages.Add(tp);
            }

            var divider = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(216, 224, 234) };
            var foot = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.FromArgb(246, 248, 251),
                Padding = new Padding(12, 8, 12, 10)
            };
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var btnSyncFrom1 = new Button
            {
                Text = "将第 1 小关同步到全部三小关",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(12, 5, 12, 5),
                Anchor = AnchorStyles.Left
            };
            btnSyncFrom1.Click += (s, e) =>
            {
                for (int i = 1; i < 3; i++)
                    _tabs[i].CopyCoreFieldsFrom(_tabs[0]);
                MessageBox.Show("已将“对决模式”的录像、赛道、圈数、对手与外观参数同步至追击/逃脱模式（保留各自距离与起步偏移）。",
                    "同步完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            var rightBtns = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0) };
            var btnOk = new Button
            {
                Text = "确定保存",
                DialogResult = DialogResult.OK,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14, 5, 14, 5),
                Margin = new Padding(0, 0, 8, 0),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += (s, e) =>
            {
                for (int i = 0; i < 3; i++)
                    _tabs[i].ApplyToModel();
            };

            var btnCancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14, 5, 14, 5),
                Margin = new Padding(0)
            };
            rightBtns.Controls.AddRange(new Control[] { btnOk, btnCancel });

            foot.Controls.Add(btnSyncFrom1, 0, 0);
            foot.Controls.Add(rightBtns, 1, 0);

            AcceptButton = btnOk;
            CancelButton = btnCancel;

            Controls.Add(tabControl);
            Controls.Add(divider);
            Controls.Add(foot);
        }

        private sealed class SubStageEditorTab
        {
            private readonly Form _owner;
            private readonly SubStageConfig _model;
            private readonly TrackCatalog _trackCatalog;
            private readonly ItemCatalog _itemCatalog;
            private readonly string _defaultKsvDir;

            public TableLayoutPanel Root { get; }

            private readonly TextBox _txtKsv;
            private readonly Label _lblKsvInfo;

            private string _trackId;
            private readonly TextBox _txtTrackDisplay;
            private readonly NumericUpDown _numLaps;
            private readonly TextBox _txtName;

            private int _kartId;
            private int _charId;
            private int _uniformId;
            private int _colorId;
            private int _dyeId;

            private readonly TextBox _txtKart;
            private readonly TextBox _txtChar;
            private readonly TextBox _txtUniform;
            private readonly TextBox _txtColor;
            private readonly TextBox _txtDye;

            private readonly NumericUpDown _numDist;
            private readonly NumericUpDown _numOffset;
            private int _pendingTimeMs;

            public SubStageEditorTab(Form owner, SubStageConfig model, TrackCatalog trackCatalog, ItemCatalog itemCatalog, string defaultKsvDir)
            {
                _owner = owner;
                _model = model;
                _trackCatalog = trackCatalog;
                _itemCatalog = itemCatalog;
                _defaultKsvDir = defaultKsvDir;

                _pendingTimeMs = model.PendingKsvBestTimeMs;
                _trackId = model.TrackId ?? string.Empty;
                _kartId = model.KartId;
                _charId = model.CharacterId;
                _uniformId = model.UniformId;
                _colorId = model.ColorId;
                _dyeId = model.DyeId;

                Root = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 8,
                    BackColor = Color.White,
                    Padding = new Padding(4)
                };
                Root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                for (int r = 0; r < 8; r++) Root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

                // Row 0: KSV 文件选择
                var ksvRow = MakeRow(4, new[] { SizeType.Absolute, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize }, new[] { 92F, 100F, 0F, 0F });
                ksvRow.Controls.Add(MakeFieldLabel("KSV 录像:"), 0, 0);
                _txtKsv = new TextBox { Dock = DockStyle.Fill, Text = model.PendingKsvPath ?? string.Empty, Margin = new Padding(0, 3, 6, 0) };
                var btnPickKsv = MakeSmallBtn("选择 KSV", OnPickKsv);
                var btnClearKsv = MakeSmallBtn("清除", (s, e) => { _txtKsv.Text = string.Empty; _pendingTimeMs = 0; UpdateKsvHint(); });
                btnClearKsv.Margin = new Padding(0);
                ksvRow.Controls.Add(_txtKsv, 1, 0);
                ksvRow.Controls.Add(btnPickKsv, 2, 0);
                ksvRow.Controls.Add(btnClearKsv, 3, 0);

                // Row 1: KSV 摘要提示
                _lblKsvInfo = new Label { AutoSize = true, Margin = new Padding(92, 0, 0, 8), ForeColor = Color.DimGray };

                // Row 2: 赛道（中文名显示 + 搜索选择）
                var trackRow = MakeRow(3, new[] { SizeType.Absolute, SizeType.Percent, SizeType.AutoSize }, new[] { 92F, 100F, 0F });
                trackRow.Controls.Add(MakeFieldLabel("比赛赛道:"), 0, 0);
                _txtTrackDisplay = MakeReadOnlyDisplay();
                var btnPickTrack = MakeSmallBtn("更换赛道", OnPickTrack);
                btnPickTrack.Margin = new Padding(0);
                trackRow.Controls.Add(_txtTrackDisplay, 1, 0);
                trackRow.Controls.Add(btnPickTrack, 2, 0);

                // Row 3: 圈数 + 对手名称
                var basicRow = MakeRow(4, new[] { SizeType.Absolute, SizeType.Absolute, SizeType.Absolute, SizeType.Percent }, new[] { 92F, 110F, 88F, 100F });
                basicRow.Controls.Add(MakeFieldLabel("比赛圈数:"), 0, 0);
                _numLaps = MakeNum(1, 9, model.Laps, 76);
                basicRow.Controls.Add(_numLaps, 1, 0);
                basicRow.Controls.Add(MakeFieldLabel("对手名称:"), 2, 0);
                _txtName = new TextBox { Dock = DockStyle.Fill, Text = model.CharacterName ?? string.Empty, Margin = new Padding(0, 3, 0, 0) };
                basicRow.Controls.Add(_txtName, 3, 0);

                // Row 4: 车辆 + 角色（直观中文名 + 选择按钮）
                var rowKC = MakePairPickerRow("对手车辆:", out _txtKart, OnPickKart, "对手角色:", out _txtChar, OnPickChar);

                // Row 5: 服装 + 车身喷漆
                var rowUC = MakePairPickerRow("角色服装:", out _txtUniform, OnPickUniform, "车身喷漆:", out _txtColor, OnPickColor);

                // Row 6: 人物染色剂
                var dyeRow = MakeRow(4, new[] { SizeType.Absolute, SizeType.Percent, SizeType.AutoSize, SizeType.Percent }, new[] { 92F, 50F, 0F, 50F });
                dyeRow.Controls.Add(MakeFieldLabel("人物染色:"), 0, 0);
                _txtDye = MakeReadOnlyDisplay();
                var btnPickDye = MakeSmallBtn("选择", OnPickDye);
                dyeRow.Controls.Add(_txtDye, 1, 0);
                dyeRow.Controls.Add(btnPickDye, 2, 0);
                dyeRow.Controls.Add(new Label { Text = "（点击右侧「选择」可按中文名称搜索）", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(10, 6, 0, 0) }, 3, 0);

                // Row 7: 追击/逃脱距离 + 起步偏移
                bool hasOffset = model.Kind != SubStageKind.Shadow;
                var modeRow = MakeRow(5, new[] { SizeType.Absolute, SizeType.Absolute, SizeType.Absolute, SizeType.Absolute, SizeType.Percent }, new[] { 92F, 92F, 98F, 96F, 100F });
                modeRow.Margin = new Padding(0, 6, 0, 0);
                modeRow.Controls.Add(MakeFieldLabel("追击/逃脱距离:"), 0, 0);
                _numDist = MakeNum(0, 10000, model.Distance, 78);
                _numDist.Enabled = hasOffset;
                modeRow.Controls.Add(_numDist, 1, 0);
                modeRow.Controls.Add(MakeFieldLabel("起步偏移(ms):"), 2, 0);
                _numOffset = MakeNum(-60000, 60000, model.StartOffset, 84);
                _numOffset.Enabled = hasOffset;
                modeRow.Controls.Add(_numOffset, 3, 0);
                modeRow.Controls.Add(new Label
                {
                    AutoSize = true,
                    ForeColor = Color.Gray,
                    Margin = new Padding(6, 6, 0, 0),
                    Text = hasOffset ? "追击通常 +1300 / 逃脱 -1300" : "对决模式无需设置距离与偏移"
                }, 4, 0);

                Root.Controls.Add(ksvRow, 0, 0);
                Root.Controls.Add(_lblKsvInfo, 0, 1);
                Root.Controls.Add(trackRow, 0, 2);
                Root.Controls.Add(basicRow, 0, 3);
                Root.Controls.Add(rowKC, 0, 4);
                Root.Controls.Add(rowUC, 0, 5);
                Root.Controls.Add(dyeRow, 0, 6);
                Root.Controls.Add(modeRow, 0, 7);

                RefreshAllDisplays();
                UpdateKsvHint();
            }

            public void CopyCoreFieldsFrom(SubStageEditorTab other)
            {
                _txtKsv.Text = other._txtKsv.Text;
                _pendingTimeMs = other._pendingTimeMs;
                _trackId = other._trackId;
                _numLaps.Value = other._numLaps.Value;
                _txtName.Text = other._txtName.Text;
                _kartId = other._kartId;
                _charId = other._charId;
                _uniformId = other._uniformId;
                _colorId = other._colorId;
                _dyeId = other._dyeId;
                RefreshAllDisplays();
                UpdateKsvHint();
            }

            public void ApplyToModel()
            {
                bool changed =
                    _model.TrackId != _trackId ||
                    _model.Laps != (int)_numLaps.Value ||
                    _model.CharacterName != _txtName.Text.Trim() ||
                    _model.KartId != _kartId ||
                    _model.CharacterId != _charId ||
                    _model.UniformId != _uniformId ||
                    _model.ColorId != _colorId ||
                    _model.DyeId != _dyeId ||
                    _model.Distance != (int)_numDist.Value ||
                    _model.StartOffset != (int)_numOffset.Value ||
                    !string.Equals(_model.PendingKsvPath ?? string.Empty, _txtKsv.Text.Trim(), StringComparison.OrdinalIgnoreCase);

                _model.PendingKsvPath = _txtKsv.Text.Trim();
                _model.PendingKsvBestTimeMs = _pendingTimeMs;
                _model.TrackId = _trackId;
                _model.Laps = (int)_numLaps.Value;
                _model.CharacterName = _txtName.Text.Trim();
                _model.KartId = _kartId;
                _model.CharacterId = _charId;
                _model.UniformId = _uniformId;
                _model.ColorId = _colorId;
                _model.DyeId = _dyeId;
                _model.Distance = (int)_numDist.Value;
                _model.StartOffset = (int)_numOffset.Value;
                if (changed)
                {
                    _model.IsModified = true;
                    _model.RevertToOriginal = false;
                }
            }

            private void RefreshAllDisplays()
            {
                string tName = _trackCatalog != null ? _trackCatalog.GetDisplayName(_trackId) : string.Empty;
                _txtTrackDisplay.Text = string.IsNullOrEmpty(tName)
                    ? _trackId
                    : string.Format("{0}  ({1})", tName, _trackId);

                _txtKart.Text = _itemCatalog != null ? _itemCatalog.GetKartDisplay(_kartId) : ("#" + _kartId);
                _txtChar.Text = _itemCatalog != null ? _itemCatalog.GetCharacterDisplay(_charId) : ("#" + _charId);
                _txtUniform.Text = _itemCatalog != null ? _itemCatalog.GetUniformDisplay(_uniformId) : ("#" + _uniformId);
                _txtColor.Text = _itemCatalog != null ? _itemCatalog.GetColorDisplay(_colorId) : ("#" + _colorId);
                _txtDye.Text = _itemCatalog != null ? _itemCatalog.GetDyeDisplay(_dyeId) : ("#" + _dyeId);
            }

            private void OnPickKsv(object sender, EventArgs e)
            {
                using (var ofd = new OpenFileDialog
                {
                    Title = "选择计时赛 KSV 录像文件",
                    Filter = "跑跑卡丁车录像 (*.ksv)|*.ksv|所有文件 (*.*)|*.*",
                    InitialDirectory = Directory.Exists(_defaultKsvDir) ? _defaultKsvDir : string.Empty
                })
                {
                    if (ofd.ShowDialog(_owner) != DialogResult.OK) return;
                    KsvInfo info = KsvInspector.InspectFile(ofd.FileName);
                    if (!info.IsValid)
                    {
                        MessageBox.Show("无法识别该 KSV 文件：\r\n" + info.ErrorMessage, "KSV 校验失败",
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    _txtKsv.Text = ofd.FileName;
                    _pendingTimeMs = info.BestTimeMs;
                    if (!string.IsNullOrWhiteSpace(info.TrackId))
                    {
                        _trackId = info.TrackId;
                        if (_trackCatalog != null)
                            _numLaps.Value = Clamp(_trackCatalog.GetSuggestedLaps(info.TrackId, (int)_numLaps.Value), 1, 9);
                    }
                    if (!string.IsNullOrWhiteSpace(info.RiderName))
                        _txtName.Text = info.RiderName;
                    if (info.KartId.HasValue) _kartId = info.KartId.Value;
                    if (info.CharacterId.HasValue) _charId = info.CharacterId.Value;
                    if (info.UniformId.HasValue) _uniformId = info.UniformId.Value;
                    if (info.ColorId.HasValue) _colorId = info.ColorId.Value;
                    if (info.DyeId.HasValue) _dyeId = info.DyeId.Value;
                    RefreshAllDisplays();
                    UpdateKsvHint();
                }
            }

            private void OnPickTrack(object sender, EventArgs e)
            {
                if (_trackCatalog == null || _trackCatalog.Count == 0) return;
                var opts = _trackCatalog.AllTracks
                    .OrderBy(t => t.ThemeName, StringComparer.CurrentCulture)
                    .ThenBy(t => t.DisplayName ?? t.TrackId, StringComparer.CurrentCulture)
                    .Select(t => new ItemPickerDialog.PickerOption
                    {
                        Key = t.TrackId,
                        Name = string.IsNullOrWhiteSpace(t.DisplayName) ? t.TrackId : t.DisplayName,
                        SubText = t.ThemeName
                    });
                using (var dlg = new ItemPickerDialog("选择比赛赛道", opts, _trackId))
                {
                    if (dlg.ShowDialog(_owner) == DialogResult.OK && dlg.SelectedOption != null)
                    {
                        _trackId = dlg.SelectedOption.Key;
                        _numLaps.Value = Clamp(_trackCatalog.GetSuggestedLaps(_trackId, (int)_numLaps.Value), 1, 9);
                        RefreshAllDisplays();
                    }
                }
            }

            private void OnPickKart(object sender, EventArgs e) =>
                PickNamedItem("选择对手车辆", _itemCatalog?.Karts, "默认车辆", ref _kartId);

            private void OnPickChar(object sender, EventArgs e) =>
                PickNamedItem("选择对手角色", _itemCatalog?.Characters, "默认角色", ref _charId);

            private void OnPickUniform(object sender, EventArgs e) =>
                PickNamedItem("选择角色服装", _itemCatalog?.Uniforms, "默认 / 无服装", ref _uniformId);

            private void OnPickColor(object sender, EventArgs e) =>
                PickNamedItem("选择车身喷漆", _itemCatalog?.Colors, "原厂颜色", ref _colorId);

            private void OnPickDye(object sender, EventArgs e) =>
                PickNamedItem("选择人物染色剂", _itemCatalog?.Dyes, "默认 / 无染色", ref _dyeId);

            private void PickNamedItem(string title, Dictionary<int, string> dict, string zeroLabel, ref int targetId)
            {
                if (_itemCatalog == null || dict == null || dict.Count == 0)
                {
                    MessageBox.Show("当前未加载客户端道具名称表。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                var list = _itemCatalog.GetSortedList(dict, zeroLabel)
                    .Select(x => new ItemPickerDialog.PickerOption
                    {
                        Key = x.Id.ToString(),
                        IntId = x.Id,
                        Name = x.Name
                    });
                using (var dlg = new ItemPickerDialog(title, list, targetId.ToString()))
                {
                    if (dlg.ShowDialog(_owner) == DialogResult.OK && dlg.SelectedOption != null && dlg.SelectedOption.IntId.HasValue)
                    {
                        targetId = dlg.SelectedOption.IntId.Value;
                        RefreshAllDisplays();
                    }
                }
            }

            private void UpdateKsvHint()
            {
                if (!string.IsNullOrWhiteSpace(_txtKsv.Text))
                {
                    KsvInfo info = KsvInspector.InspectFile(_txtKsv.Text);
                    string tn = _trackCatalog != null && !string.IsNullOrEmpty(info.TrackId)
                        ? _trackCatalog.GetDisplayName(info.TrackId) : string.Empty;
                    _lblKsvInfo.Text = info.IsValid
                        ? string.Format("待替换录像：{0} | 成绩 {1} | 车手 {2}",
                            string.IsNullOrEmpty(tn) ? info.TrackId : tn, info.FormattedTime, info.RiderName)
                        : "警告：" + info.ErrorMessage;
                    _lblKsvInfo.ForeColor = info.IsValid ? Color.DarkGreen : Color.Firebrick;
                }
                else
                {
                    string t = _model.CurrentKsvBestTimeMs > 0
                        ? new KsvInfo { BestTimeMs = _model.CurrentKsvBestTimeMs }.FormattedTime : "-";
                    _lblKsvInfo.Text = string.Format("当前包内录像：成绩 {0} | 车手 {1}（留空则沿用包内录像）",
                        t, string.IsNullOrEmpty(_model.CurrentKsvRider) ? "-" : _model.CurrentKsvRider);
                    _lblKsvInfo.ForeColor = Color.DimGray;
                }
            }

            private TableLayoutPanel MakePairPickerRow(
                string label1, out TextBox box1, EventHandler pick1,
                string label2, out TextBox box2, EventHandler pick2)
            {
                var row = MakeRow(6,
                    new[] { SizeType.Absolute, SizeType.Percent, SizeType.AutoSize, SizeType.Absolute, SizeType.Percent, SizeType.AutoSize },
                    new[] { 92F, 50F, 0F, 88F, 50F, 0F });
                box1 = MakeReadOnlyDisplay();
                box2 = MakeReadOnlyDisplay();
                var b1 = MakeSmallBtn("选择", pick1);
                b1.Margin = new Padding(0, 1, 14, 0);
                var b2 = MakeSmallBtn("选择", pick2);
                b2.Margin = new Padding(0, 1, 0, 0);

                row.Controls.Add(MakeFieldLabel(label1), 0, 0);
                row.Controls.Add(box1, 1, 0);
                row.Controls.Add(b1, 2, 0);
                row.Controls.Add(MakeFieldLabel(label2), 3, 0);
                row.Controls.Add(box2, 4, 0);
                row.Controls.Add(b2, 5, 0);
                return row;
            }

            private static TableLayoutPanel MakeRow(int cols, SizeType[] types, float[] widths)
            {
                var t = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    ColumnCount = cols,
                    RowCount = 1,
                    Margin = new Padding(0, 0, 0, 8)
                };
                for (int i = 0; i < cols; i++) t.ColumnStyles.Add(new ColumnStyle(types[i], widths[i]));
                t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                return t;
            }

            private static Label MakeFieldLabel(string text)
            {
                return new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 4, 0) };
            }

            private static TextBox MakeReadOnlyDisplay()
            {
                return new TextBox
                {
                    Dock = DockStyle.Fill,
                    ReadOnly = true,
                    BackColor = Color.FromArgb(247, 250, 253),
                    Margin = new Padding(0, 3, 6, 0)
                };
            }

            private static Button MakeSmallBtn(string text, EventHandler onClick)
            {
                var b = new Button
                {
                    Text = text,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = new Padding(10, 3, 10, 3),
                    Margin = new Padding(0, 1, 6, 0)
                };
                b.Click += onClick;
                return b;
            }

            private static NumericUpDown MakeNum(int min, int max, int val, int width)
            {
                return new NumericUpDown
                {
                    Width = width,
                    Minimum = min,
                    Maximum = max,
                    Value = Clamp(val, min, max),
                    Margin = new Padding(0, 3, 6, 0)
                };
            }

            private static decimal Clamp(int v, int min, int max) => Math.Max(min, Math.Min(max, v));
        }
    }
}
