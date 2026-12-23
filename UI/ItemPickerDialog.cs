using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using KartRiderChallengerTool.Core;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 通用中文名称快速搜索选择弹窗（适用于车辆、角色、服装、喷漆、染色剂或赛道选择）。
    /// 支持输入中文关键字或 ID 实时筛选，双击或回车即可选中。
    /// </summary>
    public sealed class ItemPickerDialog : Form
    {
        public sealed class PickerOption
        {
            public string Key { get; set; }
            public int? IntId { get; set; }
            public string Name { get; set; }
            public string SubText { get; set; }
            public string DisplayLine => string.IsNullOrEmpty(SubText)
                ? string.Format("{0}  ({1})", Name, Key)
                : string.Format("{0}  [{1}]  ({2})", Name, SubText, Key);
            public override string ToString() => DisplayLine;
        }

        private readonly List<PickerOption> _allOptions;
        private TextBox _txtSearch;
        private ListBox _list;
        private Label _lblCount;

        public PickerOption SelectedOption { get; private set; }

        public ItemPickerDialog(string title, IEnumerable<PickerOption> options, string currentKey = null)
        {
            _allOptions = options.ToList();

            AutoScaleMode = AutoScaleMode.Font;
            Text = title;
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(460, 480);
            Size = new Size(520, 560);
            BackColor = Color.FromArgb(246, 248, 251);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(12, 10, 12, 10)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 0, 0, 6) };
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            searchRow.Controls.Add(new Label { Text = "搜索名称或 ID:", AutoSize = true, Margin = new Padding(0, 5, 8, 0) }, 0, 0);
            _txtSearch = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0) };
            _txtSearch.TextChanged += (s, e) => RefreshList(null);
            _txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Down && _list.Items.Count > 0)
                {
                    _list.Focus();
                    if (_list.SelectedIndex < 0) _list.SelectedIndex = 0;
                    e.Handled = true;
                }
            };
            searchRow.Controls.Add(_txtSearch, 1, 0);

            _lblCount = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 0, 0, 6) };

            _list = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = true,
                ItemHeight = 24,
                BorderStyle = BorderStyle.FixedSingle,
                Margin = new Padding(0, 0, 0, 10)
            };
            _list.DoubleClick += (s, e) => ConfirmSelection();

            var foot = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0)
            };
            var btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(14, 5, 14, 5), Margin = new Padding(0) };
            var btnOk = new Button
            {
                Text = "确定选择",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(14, 5, 14, 5),
                Margin = new Padding(0, 0, 8, 0),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnOk.FlatAppearance.BorderSize = 0;
            btnOk.Click += (s, e) => ConfirmSelection();
            foot.Controls.Add(btnCancel);
            foot.Controls.Add(btnOk);

            root.Controls.Add(searchRow, 0, 0);
            root.Controls.Add(_lblCount, 0, 1);
            root.Controls.Add(_list, 0, 2);
            root.Controls.Add(foot, 0, 3);

            Controls.Add(root);
            AcceptButton = btnOk;
            CancelButton = btnCancel;

            RefreshList(currentKey);
        }

        private void RefreshList(string selectKey)
        {
            string kw = (_txtSearch.Text ?? string.Empty).Trim();
            _list.BeginUpdate();
            _list.Items.Clear();

            int selectIdx = -1;
            foreach (var opt in _allOptions)
            {
                if (!string.IsNullOrEmpty(kw))
                {
                    bool hit =
                        (opt.Name != null && opt.Name.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (opt.Key != null && opt.Key.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (opt.SubText != null && opt.SubText.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }
                int idx = _list.Items.Add(opt);
                if (!string.IsNullOrEmpty(selectKey) && string.Equals(opt.Key, selectKey, StringComparison.OrdinalIgnoreCase))
                    selectIdx = idx;
            }

            if (selectIdx >= 0) _list.SelectedIndex = selectIdx;
            else if (_list.Items.Count > 0) _list.SelectedIndex = 0;

            _list.EndUpdate();
            _lblCount.Text = string.Format("共匹配 {0} / {1} 项（双击条目即可确认）", _list.Items.Count, _allOptions.Count);
        }

        private void ConfirmSelection()
        {
            if (_list.SelectedItem is PickerOption opt)
            {
                SelectedOption = opt;
                DialogResult = DialogResult.OK;
                Close();
            }
        }
    }
}
