using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace KartRiderChallengerTool.UI
{
    /// <summary>
    /// 内置使用说明窗口（不依赖外部文档，单文件拷贝到任意电脑均可直接查看）。
    /// </summary>
    public sealed class HelpDialog : Form
    {
        public const string RepoUrl = "https://github.com/MEIIO1/KartRiderChallengerTool";

        public HelpDialog()
        {
            AutoScaleMode = AutoScaleMode.Font;
            Text = "使用说明 - 跑跑卡丁车挑战者模式自定义助手";
            Font = new Font("Microsoft YaHei UI", 9F);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(640, 480);
            Size = new Size(720, 560);
            BackColor = Color.FromArgb(245, 247, 251);

            var rtb = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5F),
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.Vertical
            };

            var contentWrap = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 12, 14, 10),
                BackColor = Color.White
            };
            contentWrap.Controls.Add(rtb);

            AppendHeading(rtb, "一、快速上手（3 步把自己的计时影子写入挑战者模式）");
            AppendBody(rtb,
                "1. 启动工具后会自动识别游戏目录，并扫描当前电脑「我的文档\\跑跑卡丁车\\玩家资料」里的计时赛 .ksv 录像。\r\n" +
                "2. 在主页面依次操作：\r\n" +
                "   • ① 左侧列表：点击要替换的挑战者关卡（支持按 Ctrl / Shift 多选）。\r\n" +
                "   • ② 中间列表：点击赛道主题（仅显示本机已有计时录像的主题）。\r\n" +
                "   • ③ 右侧列表：点击该主题下的赛道中文名，再点下方绿色按钮「设为所选关卡对手」。\r\n" +
                "   （单选时会自动跳到下一关，方便连续配置多关；对手名称默认自动填入录像里的车手昵称。）\r\n" +
                "3. 确认已关闭游戏（KartRider.exe），点击右下角蓝色按钮「应用并打包」，几秒完成后即可进游戏体验！\r\n");

            AppendHeading(rtb, "二、新电脑首次配置与录像刷新");
            AppendBody(rtb,
                "• 解锁挑战者入口：在新的 2026 国服单机客户端中，若顶部显示「解锁挑战者入口」，点击即可自动解锁单人游戏菜单中的挑战者模式按钮。\r\n" +
                "• 重新检测录像：在游戏里跑完新的计时赛并保存影子后，点顶部「重新检测」即可立即刷出新录像。\r\n" +
                "• 更换目录：支持点击「切换目录 / 换录像夹」自由指定位置，或直接把游戏文件夹拖进顶部栏。\r\n");

            AppendHeading(rtb, "三、独立功能入口说明");
            AppendBody(rtb,
                "• 三小关编辑（主页面第 1 栏下方 / 双击关卡）：可分别给同一关的「对决 _1 / 追击 _2 / 逃脱 _3」设置不同录像、对手名、车体/角色 ID、追击距离与起步偏移。\r\n" +
                "• 详细编辑：打开全部 40 关完整参数表，支持直接拖放 .ksv 文件批量填入、是否同步车手昵称/外观开关、单关还原、一键还原全部原版，以及导出/导入单个 .zip 便携方案包（内含配置与去重 KSV 录像，分享他人 1 个文件即可导入）。\r\n" +
                "• 地图对照表：内置当前客户端全部官方赛道中文名、主题、赛道 ID、计时 KSV 标准文件名与官方圈数查询，支持关键字搜索、仅看本机已有录像、一键复制与导出 CSV。\r\n" +
                "  （KSV 命名后缀：_7=标准速度、_6=真无限、_3=慢速S0、_0=普通S1、_1=快速S2、_2=高速S3，反向图带 _rvs。）\r\n" +
                "• 解锁进度：可视化管理挑战者开放关卡范围（1~40 关），可一键「同步已改关卡」锁起未改动的后续关卡。\r\n");

            AppendHeading(rtb, "四、安全备份与注意事项");
            AppendBody(rtb,
                "• 首次修改前会自动把原版分包备份至游戏目录的 Backup\\ 文件夹（且永不覆盖已有原版备份），随时可在「详细编辑」中一键还原出厂原版。\r\n" +
                "• 打包采用无损密文复用 + 回读 MD5 校验，并自动同步 Data\\digest.md5，不会出现 Mount Fail 报错。\r\n" +
                "• 应用修改或保存解锁设置前，请务必先完全关闭游戏客户端。\r\n" +
                "• 本工具零依赖、不写注册表，可随时将单个 .exe 复制到其他 Windows 10/11 电脑直接使用。\r\n");

            rtb.SelectionStart = 0;
            rtb.SelectionLength = 0;

            var divider = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.FromArgb(216, 224, 234) };

            var foot = new TableLayoutPanel
            {
                Dock = DockStyle.Bottom,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.FromArgb(245, 247, 251),
                Padding = new Padding(12, 8, 12, 8)
            };
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            foot.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var lnkRepo = new LinkLabel
            {
                Text = "GitHub 开源仓库：" + RepoUrl,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                LinkColor = Color.FromArgb(26, 115, 232),
                ActiveLinkColor = Color.FromArgb(14, 78, 168),
                Margin = new Padding(0, 6, 10, 0)
            };
            lnkRepo.LinkArea = new LinkArea("GitHub 开源仓库：".Length, RepoUrl.Length);
            lnkRepo.LinkClicked += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(RepoUrl) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("无法打开浏览器：" + ex.Message, "提示"); }
            };

            string readmePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "README.md");
            var btnOpenReadme = new Button
            {
                Text = "打开 README.md",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(10, 5, 10, 5),
                Margin = new Padding(0, 0, 8, 0),
                Anchor = AnchorStyles.Right,
                Visible = File.Exists(readmePath)
            };
            btnOpenReadme.Click += (s, e) =>
            {
                try { Process.Start(new ProcessStartInfo(readmePath) { UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("无法打开 README.md：" + ex.Message, "提示"); }
            };

            var btnClose = new Button
            {
                Text = "我知道了",
                DialogResult = DialogResult.OK,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 5, 18, 5),
                BackColor = Color.FromArgb(26, 115, 232),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.Right
            };
            btnClose.FlatAppearance.BorderSize = 0;

            foot.Controls.Add(lnkRepo, 0, 0);
            foot.Controls.Add(btnOpenReadme, 1, 0);
            foot.Controls.Add(btnClose, 2, 0);

            Controls.Add(contentWrap);
            Controls.Add(divider);
            Controls.Add(foot);

            AcceptButton = btnClose;
            CancelButton = btnClose;
        }

        private static void AppendHeading(RichTextBox rtb, string title)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionFont = new Font("Microsoft YaHei UI", 10.2F, FontStyle.Bold);
            rtb.SelectionColor = Color.FromArgb(26, 86, 168);
            rtb.AppendText(title + "\r\n");
        }

        private static void AppendBody(RichTextBox rtb, string text)
        {
            rtb.SelectionStart = rtb.TextLength;
            rtb.SelectionFont = new Font("Microsoft YaHei UI", 9.2F, FontStyle.Regular);
            rtb.SelectionColor = Color.FromArgb(46, 56, 72);
            rtb.AppendText(text + "\r\n");
        }
    }
}
