using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace GoogleGPTGuard
{
    public class MainForm : Form
    {
        private readonly GuardConfig _config;
        private readonly bool _startMinimized;
        private bool _isBusy;
        private bool _realExit;
        private bool _suppressCheckEvents;

        private NotifyIcon _trayIcon;
        private System.Windows.Forms.Timer _watchTimer;
        private HashSet<string> _lastSeenAIApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private DateTime _lastAutoTriggerUtc = DateTime.MinValue;

        // Status cards
        private Label _lblIpVal;
        private Label _lblTunVal;
        private Label _lblRulesVal;
        private Label _lblModeVal;

        // Action buttons
        private List<Button> _actionButtons = new List<Button>();
        private Button _btnStartProxy;
        private Button _btnStopProxy;
        private Button _btnCampusMode;
        private Button _btnRestoreGuard;
        private Button _btnHealthCheck;
        private Button _btnRefreshRules;
        private Button _btnOpenDir;
        private Button _btnRemoveAll;

        // Options & Log
        private CheckBox _chkAutoAI;
        private CheckBox _chkAutoBoot;
        private ComboBox _cboClient;
        private ComboBox _cboCountry;
        private RichTextBox _logBox;

        private static readonly string[] CountryPresets = new[]
        {
            "TW - 台湾",
            "US - 美国",
            "JP - 日本",
            "SG - 新加坡",
            "GB - 英国",
            "DE - 德国",
            "KR - 韩国",
            "ANY - 任意海外(非CN)"
        };

        // Palette (Slate Dark)
        private static readonly Color BgWindow = Color.FromArgb(15, 23, 42);
        private static readonly Color BgCard = Color.FromArgb(30, 41, 59);
        private static readonly Color BgButton = Color.FromArgb(51, 65, 85);
        private static readonly Color BgPrimary = Color.FromArgb(37, 99, 235);
        private static readonly Color BgCampus = Color.FromArgb(180, 83, 9);
        private static readonly Color BgSuccess = Color.FromArgb(21, 128, 61);
        private static readonly Color BgDanger = Color.FromArgb(153, 27, 27);
        private static readonly Color BgLog = Color.FromArgb(9, 14, 26);
        private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
        private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
        private static readonly Color ColorPass = Color.FromArgb(74, 222, 128);
        private static readonly Color ColorWarn = Color.FromArgb(251, 191, 36);
        private static readonly Color ColorFail = Color.FromArgb(248, 113, 113);
        private static readonly Color ColorInfo = Color.FromArgb(125, 211, 252);

        public MainForm(bool startMinimized)
        {
            _startMinimized = startMinimized;
            _config = GuardCore.LoadConfig();

            InitializeUi();
            InitializeTray();
            InitializeWatcher();

            Shown += async (s, e) =>
            {
                if (_startMinimized)
                {
                    Hide();
                    _trayIcon.ShowBalloonTip(2500, "AI 出口守护台", "已在右下角托盘静默运行，随时守护海外出口。", ToolTipIcon.Info);
                }
                string clientLabel = GuardCore.GetClientDisplayName(_config.ProxyClientType);
                AppendLog("[INFO] 守护台已就绪 | 当前代理软件: " + clientLabel +
                    (string.IsNullOrWhiteSpace(_config.ProxyExePath) ? "（未指定路径，可点【自动探测】）" : (" | " + _config.ProxyExePath)));
                if (_config.AutoStartProxyOnAIApp)
                {
                    AppendLog("[INFO] 智能联动已开启：检测到 Antigravity / Claude / ChatGPT / Codex / Gemini / GoogleDriveFS 启动时将自动拉起代理");
                }
                await RunHealthCheckActionAsync(false);
            };
        }

        private void InitializeUi()
        {
            Text = "Google / GPT / Claude 出口守护台";
            Size = new Size(860, 680);
            MinimumSize = new Size(800, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = BgWindow;
            ForeColor = TextPrimary;
            Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16),
                ColumnCount = 1,
                RowCount = 5,
                BackColor = BgWindow
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));   // Header
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 78));   // Status cards
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 184));  // 8 Action buttons
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // Options strip (DPI-safe 2 rows)
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // Log area
            Controls.Add(root);

            // 1. Header
            Panel header = new Panel { Dock = DockStyle.Fill };
            Label lblTitle = new Label
            {
                Text = "🛡  Google / GPT / Claude 出口守护台",
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                ForeColor = TextPrimary,
                AutoSize = true,
                Location = new Point(2, 4)
            };
            Label lblSub = new Label
            {
                Text = "开源单文件版  |  Fail-Closed 防火墙 + 多代理自动探测",
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular),
                ForeColor = TextMuted,
                AutoSize = true,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(440, 11)
            };
            header.Resize += (s, e) => { lblSub.Left = Math.Max(360, header.Width - lblSub.Width - 4); };
            header.Controls.Add(lblTitle);
            header.Controls.Add(lblSub);
            root.Controls.Add(header, 0, 0);

            // 2. Status Cards
            TableLayoutPanel cards = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                Margin = new Padding(0, 2, 0, 10)
            };
            for (int i = 0; i < 4; i++) cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            _lblIpVal = CreateStatusCard(cards, 0, "当前出口 IP", "检测中...");
            _lblTunVal = CreateStatusCard(cards, 1, "TUN 网卡状态", "检测中...");
            _lblRulesVal = CreateStatusCard(cards, 2, "防火墙规则", "检测中...");
            _lblModeVal = CreateStatusCard(cards, 3, "当前运行模式", "检测中...");
            root.Controls.Add(cards, 0, 1);

            // 3. Action Buttons (4 x 2)
            TableLayoutPanel btnGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 4,
                Margin = new Padding(0, 0, 0, 8)
            };
            btnGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            btnGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            for (int r = 0; r < 4; r++) btnGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 25f));

            _btnStartProxy = CreateActionButton("▶  启动代理（自动防脱保）", BgPrimary);
            _btnStopProxy = CreateActionButton("■  优雅停止代理（防代理残留）", BgButton);
            _btnCampusMode = CreateActionButton("🎓  校园网认证模式（一键放行浏览器）", BgCampus);
            _btnRestoreGuard = CreateActionButton("🔒  恢复完整防护（重锁浏览器+DNS）", BgSuccess);
            _btnHealthCheck = CreateActionButton("🩺  一键红绿灯体检", BgButton);
            _btnRefreshRules = CreateActionButton("🔄  刷新防火墙规则（含 Claude）", BgButton);
            _btnOpenDir = CreateActionButton("📂  打开数据目录 / 查看备份", BgButton);
            _btnRemoveAll = CreateActionButton("⚠  彻底撤销整套防护", BgDanger);

            _btnStartProxy.Click += async (s, e) => await ExecuteBusyAsync("启动代理", async () =>
            {
                await GuardCore.StartProxyAsync(_config, AppendLog);
                await RunHealthCheckActionAsync(true);
            });
            _btnStopProxy.Click += async (s, e) => await ExecuteBusyAsync("优雅停止代理", async () =>
            {
                await GuardCore.StopProxyAsync(_config, AppendLog);
                UpdateQuickStatus(false, GuardCore.IsCampusModeFlagPresent());
            });
            _btnCampusMode.Click += async (s, e) => await ExecuteBusyAsync("进入校园网认证模式", async () =>
            {
                await GuardCore.EnterCampusModeAsync(_config, AppendLog);
                UpdateQuickStatus(false, true);
            });
            _btnRestoreGuard.Click += async (s, e) => await ExecuteBusyAsync("恢复完整防护", async () =>
            {
                await GuardCore.RestoreFromCampusAsync(AppendLog);
                await RunHealthCheckActionAsync(true);
            });
            _btnHealthCheck.Click += async (s, e) => await RunHealthCheckActionAsync(false);
            _btnRefreshRules.Click += async (s, e) => await ExecuteBusyAsync("刷新防火墙规则", async () =>
            {
                await GuardCore.RefreshFirewallAsync(AppendLog, false);
                await RunHealthCheckActionAsync(true);
            });
            _btnOpenDir.Click += (s, e) =>
            {
                try { Process.Start("explorer.exe", GuardCore.BaseDir); }
                catch (Exception ex) { AppendLog("[ERR] 打开目录失败: " + ex.Message); }
            };
            _btnRemoveAll.Click += async (s, e) =>
            {
                DialogResult dr = MessageBox.Show(
                    "确定要彻底删除 GoogleGPT-FailClosed 全部防火墙规则，并将物理网卡 DNS 恢复为原始值吗？\n\n撤销后断线保护将失效！",
                    "二次确认：彻底撤销防护",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (dr != DialogResult.Yes) return;
                await ExecuteBusyAsync("彻底撤销防护", async () =>
                {
                    await GuardCore.RemoveAllGuardAsync(AppendLog);
                    await RunHealthCheckActionAsync(true);
                });
            };

            btnGrid.Controls.Add(_btnStartProxy, 0, 0);
            btnGrid.Controls.Add(_btnStopProxy, 1, 0);
            btnGrid.Controls.Add(_btnCampusMode, 0, 1);
            btnGrid.Controls.Add(_btnRestoreGuard, 1, 1);
            btnGrid.Controls.Add(_btnHealthCheck, 0, 2);
            btnGrid.Controls.Add(_btnRefreshRules, 1, 2);
            btnGrid.Controls.Add(_btnOpenDir, 0, 3);
            btnGrid.Controls.Add(_btnRemoveAll, 1, 3);
            root.Controls.Add(btnGrid, 0, 2);

            // 4. Smart Guard Options Strip (DPI-safe TableLayoutPanel + FlowLayoutPanels)
            TableLayoutPanel optPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = BgCard,
                Margin = new Padding(0, 0, 0, 8),
                Padding = new Padding(10, 8, 10, 8)
            };
            optPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            optPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            FlowLayoutPanel row1 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0, 0, 0, 4)
            };
            FlowLayoutPanel row2 = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight,
                Margin = new Padding(0)
            };

            _suppressCheckEvents = true;
            _chkAutoAI = new CheckBox
            {
                Text = "检测到 AI 软件启动时自动开代理",
                Checked = _config.AutoStartProxyOnAIApp,
                AutoSize = true,
                ForeColor = TextPrimary,
                Margin = new Padding(2, 4, 24, 4)
            };
            _chkAutoBoot = new CheckBox
            {
                Text = "开机免 UAC 静默自启到托盘",
                Checked = _config.StartWithWindows,
                AutoSize = true,
                ForeColor = TextPrimary,
                Margin = new Padding(2, 4, 8, 4)
            };
            row1.Controls.Add(_chkAutoAI);
            row1.Controls.Add(_chkAutoBoot);

            Label lblClient = new Label
            {
                Text = "代理软件:",
                ForeColor = TextMuted,
                AutoSize = true,
                Margin = new Padding(2, 7, 4, 4)
            };
            _cboClient = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = BgWindow,
                ForeColor = TextPrimary,
                Width = 148,
                Margin = new Padding(0, 3, 6, 3)
            };
            foreach (string t in GuardCore.SupportedClientTypes)
            {
                _cboClient.Items.Add(GuardCore.GetClientDisplayName(t));
            }
            SelectClientInCombo(_config.ProxyClientType);

            Button btnDetect = CreateMiniButton("🔍 自动探测", 100);
            btnDetect.Click += (s, e) => RunAutoDetectClients();

            Button btnPickExe = CreateMiniButton("⚙ 选择程序", 100);
            btnPickExe.Click += (s, e) => PickProxyExecutable();

            Label lblCountry = new Label
            {
                Text = "预期出口:",
                ForeColor = TextMuted,
                AutoSize = true,
                Margin = new Padding(14, 7, 4, 4)
            };
            _cboCountry = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDown,
                FlatStyle = FlatStyle.Flat,
                BackColor = BgWindow,
                ForeColor = TextPrimary,
                Width = 152,
                Margin = new Padding(0, 3, 2, 3)
            };
            foreach (string item in CountryPresets) _cboCountry.Items.Add(item);
            SelectCountryInCombo(_config.ExpectedCountry);

            row2.Controls.Add(lblClient);
            row2.Controls.Add(_cboClient);
            row2.Controls.Add(btnDetect);
            row2.Controls.Add(btnPickExe);
            row2.Controls.Add(lblCountry);
            row2.Controls.Add(_cboCountry);

            _suppressCheckEvents = false;

            _chkAutoAI.CheckedChanged += (s, e) =>
            {
                if (_suppressCheckEvents) return;
                _config.AutoStartProxyOnAIApp = _chkAutoAI.Checked;
                GuardCore.SaveConfig(_config);
                AppendLog("[INFO] 已" + (_config.AutoStartProxyOnAIApp ? "开启" : "关闭") + " AI 软件启动自动开代理联动");
            };
            _chkAutoBoot.CheckedChanged += async (s, e) =>
            {
                if (_suppressCheckEvents) return;
                bool target = _chkAutoBoot.Checked;
                bool ok = await GuardCore.SetStartWithWindowsAsync(target, AppendLog);
                if (ok)
                {
                    _config.StartWithWindows = target;
                    GuardCore.SaveConfig(_config);
                }
                else
                {
                    _suppressCheckEvents = true;
                    _chkAutoBoot.Checked = !target;
                    _suppressCheckEvents = false;
                }
            };
            _cboClient.SelectedIndexChanged += (s, e) =>
            {
                if (_suppressCheckEvents) return;
                int idx = _cboClient.SelectedIndex;
                if (idx < 0 || idx >= GuardCore.SupportedClientTypes.Length) return;
                string selectedType = GuardCore.SupportedClientTypes[idx];
                _config.ProxyClientType = selectedType;

                List<ProxyClientInfo> detected = GuardCore.DetectInstalledProxyClients();
                ProxyClientInfo matched = null;
                foreach (ProxyClientInfo info in detected)
                {
                    if (info.ClientType == selectedType) { matched = info; break; }
                }
                if (matched != null)
                {
                    _config.ProxyExePath = matched.ExePath;
                    AppendLog("[PASS] 已切换代理软件为 [" + matched.DisplayName + "]，并自动定位: " + matched.ExePath);
                }
                else
                {
                    AppendLog("[INFO] 已切换代理软件为 [" + GuardCore.GetClientDisplayName(selectedType) + "]（如未自动找到，请点击【选择程序】手动指定）");
                }
                GuardCore.SaveConfig(_config);
            };
            _cboCountry.SelectedIndexChanged += (s, e) =>
            {
                if (_suppressCheckEvents) return;
                ApplySelectedCountry(_cboCountry.Text);
            };
            _cboCountry.Leave += (s, e) =>
            {
                if (_suppressCheckEvents) return;
                ApplySelectedCountry(_cboCountry.Text);
            };
            _cboCountry.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ApplySelectedCountry(_cboCountry.Text);
                }
            };

            optPanel.Controls.Add(row1, 0, 0);
            optPanel.Controls.Add(row2, 0, 1);
            root.Controls.Add(optPanel, 0, 3);

            // 5. Log Area
            Panel logWrap = new Panel { Dock = DockStyle.Fill };
            Panel logHeader = new Panel { Dock = DockStyle.Top, Height = 30 };
            Label lblLog = new Label
            {
                Text = "实时执行日志",
                ForeColor = TextMuted,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(0, 6)
            };
            Button btnCopy = new Button
            {
                Text = "复制日志",
                FlatStyle = FlatStyle.Flat,
                BackColor = BgCard,
                ForeColor = TextMuted,
                AutoSize = false,
                Size = new Size(78, 24),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(660, 2)
            };
            btnCopy.FlatAppearance.BorderSize = 0;
            btnCopy.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_logBox.Text))
                {
                    try { Clipboard.SetText(_logBox.Text); AppendLog("[INFO] 日志已复制到剪贴板"); } catch { }
                }
            };
            Button btnClear = new Button
            {
                Text = "清空",
                FlatStyle = FlatStyle.Flat,
                BackColor = BgCard,
                ForeColor = TextMuted,
                AutoSize = false,
                Size = new Size(58, 24),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(744, 2)
            };
            btnClear.FlatAppearance.BorderSize = 0;
            btnClear.Click += (s, e) => { _logBox.Clear(); };
            logHeader.Resize += (s, e) =>
            {
                btnClear.Left = logHeader.Width - btnClear.Width;
                btnCopy.Left = btnClear.Left - btnCopy.Width - 6;
            };
            logHeader.Controls.Add(lblLog);
            logHeader.Controls.Add(btnCopy);
            logHeader.Controls.Add(btnClear);

            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = BgLog,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9.1f, FontStyle.Regular),
                ScrollBars = RichTextBoxScrollBars.Vertical
            };
            logWrap.Controls.Add(_logBox);
            logWrap.Controls.Add(logHeader);
            root.Controls.Add(logWrap, 0, 4);

            // Close / Minimize to Tray
            FormClosing += (s, e) =>
            {
                if (!_realExit && e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                    _trayIcon.ShowBalloonTip(1800, "AI 出口守护台", "已缩进右下角托盘继续静默守护，右键图标可彻底退出。", ToolTipIcon.Info);
                }
            };
            Resize += (s, e) =>
            {
                if (WindowState == FormWindowState.Minimized) Hide();
            };
        }

        private Button CreateMiniButton(string text, int minWidth)
        {
            Button btn = new Button
            {
                Text = text,
                FlatStyle = FlatStyle.Flat,
                BackColor = BgButton,
                ForeColor = TextPrimary,
                AutoSize = true,
                MinimumSize = new Size(minWidth, 26),
                Padding = new Padding(6, 1, 6, 1),
                Margin = new Padding(0, 2, 6, 2),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void RunAutoDetectClients()
        {
            AppendLog("────────── 自动探测本机 VPN / 代理软件 ──────────");
            List<ProxyClientInfo> found = GuardCore.DetectInstalledProxyClients();
            if (found.Count == 0)
            {
                AppendLog("[WARN] 未在运行进程或常见安装目录中探测到代理软件，请点击【选择程序】手动指定 exe 路径");
                return;
            }
            for (int i = 0; i < found.Count; i++)
            {
                ProxyClientInfo info = found[i];
                AppendLog("[PASS] #" + (i + 1) + " [" + info.DisplayName + "] (" + info.Source + "): " + info.ExePath);
            }
            ProxyClientInfo chosen = found[0];
            _config.ProxyClientType = chosen.ClientType;
            _config.ProxyExePath = chosen.ExePath;
            GuardCore.SaveConfig(_config);
            _suppressCheckEvents = true;
            SelectClientInCombo(chosen.ClientType);
            _suppressCheckEvents = false;
            AppendLog("[INFO] 已自动选用: " + chosen.DisplayName + (found.Count > 1 ? "（如需改用其他项，可在下拉框切换或点【选择程序】）" : ""));
        }

        private void PickProxyExecutable()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择 VPN / 代理客户端主程序 (.exe)";
                ofd.Filter = "代理客户端 (*.exe)|*.exe";
                if (!string.IsNullOrWhiteSpace(_config.ProxyExePath) && File.Exists(_config.ProxyExePath))
                    ofd.InitialDirectory = Path.GetDirectoryName(_config.ProxyExePath);
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    string inferred = GuardCore.InferClientTypeFromPath(ofd.FileName);
                    _config.ProxyClientType = inferred;
                    _config.ProxyExePath = ofd.FileName;
                    GuardCore.SaveConfig(_config);
                    _suppressCheckEvents = true;
                    SelectClientInCombo(inferred);
                    _suppressCheckEvents = false;
                    AppendLog("[PASS] 已手动指定代理软件 [" + GuardCore.GetClientDisplayName(inferred) + "]: " + _config.ProxyExePath);
                }
            }
        }

        private void SelectClientInCombo(string clientType)
        {
            for (int i = 0; i < GuardCore.SupportedClientTypes.Length; i++)
            {
                if (string.Equals(GuardCore.SupportedClientTypes[i], clientType, StringComparison.OrdinalIgnoreCase))
                {
                    _cboClient.SelectedIndex = i;
                    return;
                }
            }
            _cboClient.SelectedIndex = 0;
        }

        private Label CreateStatusCard(TableLayoutPanel parent, int col, string title, string value)
        {
            Panel card = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = BgCard,
                Margin = new Padding(col == 0 ? 0 : 4, 0, col == 3 ? 0 : 4, 0),
                Padding = new Padding(10, 8, 10, 8)
            };
            Label lblTitle = new Label
            {
                Text = title,
                ForeColor = TextMuted,
                Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(10, 9)
            };
            Label lblVal = new Label
            {
                Text = value,
                ForeColor = TextPrimary,
                Font = new Font("Microsoft YaHei UI", 10.2f, FontStyle.Bold),
                AutoSize = false,
                Size = new Size(175, 28),
                Location = new Point(10, 31)
            };
            card.Resize += (s, e) => { lblVal.Width = Math.Max(100, card.Width - 20); };
            card.Controls.Add(lblTitle);
            card.Controls.Add(lblVal);
            parent.Controls.Add(card, col, 0);
            return lblVal;
        }

        private Button CreateActionButton(string text, Color bg)
        {
            Button btn = new Button
            {
                Text = text,
                Dock = DockStyle.Fill,
                FlatStyle = FlatStyle.Flat,
                BackColor = bg,
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                Margin = new Padding(4),
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleCenter
            };
            btn.FlatAppearance.BorderSize = 0;
            _actionButtons.Add(btn);
            return btn;
        }

        private void InitializeTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("打开守护台面板", null, (s, e) => ShowPanel());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("▶ 启动代理", null, async (s, e) => await ExecuteBusyAsync("启动代理", async () =>
            {
                await GuardCore.StartProxyAsync(_config, AppendLog);
                await RunHealthCheckActionAsync(true);
            }));
            menu.Items.Add("■ 优雅停止代理", null, async (s, e) => await ExecuteBusyAsync("优雅停止代理", async () =>
            {
                await GuardCore.StopProxyAsync(_config, AppendLog);
                UpdateQuickStatus(false, GuardCore.IsCampusModeFlagPresent());
            }));
            menu.Items.Add("🎓 校园网认证模式", null, async (s, e) => await ExecuteBusyAsync("进入校园网认证模式", async () =>
            {
                await GuardCore.EnterCampusModeAsync(_config, AppendLog);
                UpdateQuickStatus(false, true);
            }));
            menu.Items.Add("🔒 恢复完整防护", null, async (s, e) => await ExecuteBusyAsync("恢复完整防护", async () =>
            {
                await GuardCore.RestoreFromCampusAsync(AppendLog);
                await RunHealthCheckActionAsync(true);
            }));
            menu.Items.Add("🩺 一键红绿灯体检", null, async (s, e) => { ShowPanel(); await RunHealthCheckActionAsync(false); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("彻底退出守护台", null, (s, e) =>
            {
                _realExit = true;
                _watchTimer.Stop();
                _trayIcon.Visible = false;
                Application.Exit();
            });

            _trayIcon = new NotifyIcon
            {
                Text = "Google / GPT / Claude 出口守护台",
                ContextMenuStrip = menu,
                Visible = true
            };
            try { _trayIcon.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { _trayIcon.Icon = SystemIcons.Shield; }
            _trayIcon.DoubleClick += (s, e) => ShowPanel();
        }

        private void ShowPanel()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        private void InitializeWatcher()
        {
            foreach (string app in GuardCore.GetRunningWatchedAIApps())
            {
                _lastSeenAIApps.Add(app);
            }

            _watchTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            _watchTimer.Tick += async (s, e) =>
            {
                if (!_config.AutoStartProxyOnAIApp) return;
                if (_isBusy) return;

                List<string> currentApps = GuardCore.GetRunningWatchedAIApps();
                string newlyLaunched = null;
                foreach (string app in currentApps)
                {
                    if (!_lastSeenAIApps.Contains(app))
                    {
                        newlyLaunched = app;
                        break;
                    }
                }

                _lastSeenAIApps = new HashSet<string>(currentApps, StringComparer.OrdinalIgnoreCase);

                if (newlyLaunched == null) return;
                if (GuardCore.IsCampusModeFlagPresent())
                {
                    AppendLog("[INFO] 检测到 " + newlyLaunched + " 启动，但当前处于校园网认证模式，已跳过自动拉起代理");
                    return;
                }
                if (GuardCore.IsProxyRunning(_config) && GuardCore.IsProxyCoreRunning(_config)) return;
                if ((DateTime.UtcNow - _lastAutoTriggerUtc).TotalSeconds < 20) return;

                _lastAutoTriggerUtc = DateTime.UtcNow;
                string clientName = GuardCore.GetClientDisplayName(_config.ProxyClientType);
                AppendLog("[INFO] 检测到 AI 软件启动 [" + newlyLaunched + "]，自动拉起 " + clientName + "（防火墙全程锁死防抢跑）...");
                _trayIcon.ShowBalloonTip(2500, "自动守护触发", "检测到 " + newlyLaunched + " 启动，正在自动拉起 " + clientName + "...", ToolTipIcon.Info);

                await ExecuteBusyAsync("AI 联动自动启动代理", async () =>
                {
                    await GuardCore.StartProxyAsync(_config, AppendLog);
                    await RunHealthCheckActionAsync(true);
                });
            };
            _watchTimer.Start();
        }

        private void SetButtonsEnabled(bool enabled)
        {
            foreach (Button b in _actionButtons) b.Enabled = enabled;
        }

        private async Task ExecuteBusyAsync(string label, Func<Task> action)
        {
            if (_isBusy)
            {
                AppendLog("[WARN] 当前有任务正在执行，请稍候...");
                return;
            }
            _isBusy = true;
            SetButtonsEnabled(false);
            AppendLog("────────── " + label + " ──────────");
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                AppendLog("[FAIL] " + label + " 异常: " + ex.Message);
            }
            finally
            {
                SetButtonsEnabled(true);
                _isBusy = false;
            }
        }

        private async Task RunHealthCheckActionAsync(bool innerCall)
        {
            if (!innerCall)
            {
                if (_isBusy) return;
                _isBusy = true;
                SetButtonsEnabled(false);
                AppendLog("────────── 一键红绿灯体检 ──────────");
            }
            try
            {
                HealthStatus st = await GuardCore.RunHealthCheckAsync(_config, AppendLog);
                ApplyHealthStatus(st);
            }
            catch (Exception ex)
            {
                AppendLog("[FAIL] 体检异常: " + ex.Message);
            }
            finally
            {
                if (!innerCall)
                {
                    SetButtonsEnabled(true);
                    _isBusy = false;
                }
            }
        }

        private void SelectCountryInCombo(string code)
        {
            string norm = GuardCore.NormalizeCountryCode(code);
            foreach (string item in CountryPresets)
            {
                if (item.StartsWith(norm + " ", StringComparison.OrdinalIgnoreCase))
                {
                    _cboCountry.SelectedItem = item;
                    return;
                }
            }
            _cboCountry.Text = norm;
        }

        private void ApplySelectedCountry(string raw)
        {
            string next = GuardCore.NormalizeCountryCode(raw);
            if (string.Equals(_config.ExpectedCountry, next, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            _config.ExpectedCountry = next;
            GuardCore.SaveConfig(_config);
            _suppressCheckEvents = true;
            SelectCountryInCombo(next);
            _suppressCheckEvents = false;
            AppendLog("[INFO] 已将预期出口地区切换为: " + next + "（点击【一键红绿灯体检】立即按新地区校验）");
        }

        private void ApplyHealthStatus(HealthStatus st)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<HealthStatus>(ApplyHealthStatus), st);
                return;
            }

            string expected = GuardCore.NormalizeCountryCode(_config.ExpectedCountry);
            if (st.EgressMatched)
            {
                _lblIpVal.Text = st.EgressIp + " (" + st.EgressCountry + ")";
                _lblIpVal.ForeColor = ColorPass;
            }
            else if (st.EgressIp == "ERR" || st.EgressIp == "未知")
            {
                _lblIpVal.Text = "离线 / 未连接";
                _lblIpVal.ForeColor = ColorFail;
            }
            else
            {
                _lblIpVal.Text = st.EgressIp + " (" + st.EgressCountry + ")";
                _lblIpVal.ForeColor = ColorFail;
            }

            _lblTunVal.Text = st.TunUp ? ("Up (" + (string.IsNullOrEmpty(st.TunName) ? "TUN" : st.TunName) + ")") : "未上线";
            _lblTunVal.ForeColor = st.TunUp ? ColorPass : ColorFail;

            if (st.RuleCount == 0)
            {
                _lblRulesVal.Text = "0 条（未安装）";
                _lblRulesVal.ForeColor = ColorFail;
            }
            else if (st.MissingCount == 0)
            {
                _lblRulesVal.Text = st.RuleCount + " 条（0 漏网）";
                _lblRulesVal.ForeColor = ColorPass;
            }
            else
            {
                _lblRulesVal.Text = st.RuleCount + " 条（漏 " + st.MissingCount + "）";
                _lblRulesVal.ForeColor = st.CampusMode ? ColorWarn : ColorFail;
            }

            if (st.CampusMode)
            {
                _lblModeVal.Text = "校园网认证模式";
                _lblModeVal.ForeColor = ColorWarn;
            }
            else if (st.TunUp && st.EgressMatched && st.MissingCount == 0)
            {
                _lblModeVal.Text = "完整防护 (" + expected + ")";
                _lblModeVal.ForeColor = ColorPass;
            }
            else
            {
                _lblModeVal.Text = "待修复 / 异常";
                _lblModeVal.ForeColor = ColorWarn;
            }
        }

        private void UpdateQuickStatus(bool tunUp, bool campusMode)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<bool, bool>(UpdateQuickStatus), tunUp, campusMode);
                return;
            }
            _lblTunVal.Text = tunUp ? "Up（正常在线）" : "未上线";
            _lblTunVal.ForeColor = tunUp ? ColorPass : ColorFail;
            if (campusMode)
            {
                _lblModeVal.Text = "校园网认证模式";
                _lblModeVal.ForeColor = ColorWarn;
            }
            else if (!tunUp)
            {
                _lblIpVal.Text = "已停止代理";
                _lblIpVal.ForeColor = TextMuted;
            }
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(AppendLog), line);
                return;
            }

            Color color = TextPrimary;
            if (line.StartsWith("[PASS]")) color = ColorPass;
            else if (line.StartsWith("[WARN]")) color = ColorWarn;
            else if (line.StartsWith("[FAIL]") || line.StartsWith("[ERR]")) color = ColorFail;
            else if (line.StartsWith("[INFO]")) color = ColorInfo;
            else if (line.StartsWith("───")) color = TextMuted;

            string stamped = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + line + Environment.NewLine;
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = color;
            _logBox.AppendText(stamped);
            _logBox.SelectionColor = TextPrimary;
            _logBox.ScrollToCaret();
        }
    }

    static class Program
    {
        private static Mutex _singleMutex;

        [STAThread]
        static void Main(string[] args)
        {
            bool createdNew;
            _singleMutex = new Mutex(true, @"Global\GoogleGPTGuard_SingleInstance_Mutex", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("出口守护台已经在运行中，请查看右下角系统托盘图标！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool startMinimized = false;
            if (args != null)
            {
                foreach (string a in args)
                {
                    if (string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "/minimized", StringComparison.OrdinalIgnoreCase))
                    {
                        startMinimized = true;
                        break;
                    }
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(startMinimized));
            GC.KeepAlive(_singleMutex);
        }
    }
}
