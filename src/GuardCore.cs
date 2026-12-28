using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace GoogleGPTGuard
{
    public class GuardConfig
    {
        public string V2rayNPath { get; set; }
        public bool AutoStartProxyOnAIApp { get; set; }
        public bool StartWithWindows { get; set; }
        public string ExpectedCountry { get; set; }

        public GuardConfig()
        {
            V2rayNPath = GuardCore.DetectDefaultV2rayNPath();
            AutoStartProxyOnAIApp = true;
            StartWithWindows = false;
            ExpectedCountry = "TW";
        }
    }

    public class HealthStatus
    {
        public string EgressIp { get; set; }
        public string EgressCountry { get; set; }
        public string EgressCity { get; set; }
        public bool EgressMatched { get; set; }
        public bool TunUp { get; set; }
        public bool ProxyRunning { get; set; }
        public int RuleCount { get; set; }
        public int MissingCount { get; set; }
        public bool CampusMode { get; set; }
        public int PassCount { get; set; }
        public int WarnCount { get; set; }
        public int FailCount { get; set; }
    }

    public static class GuardCore
    {
        public const string GuardGroup = "GoogleGPT-FailClosed";
        public const string ScheduledTaskName = "GoogleGPTGuard-AutoStart";

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
        }

        public static string ConfigPath { get { return Path.Combine(BaseDir, "guard-ui-config.json"); } }
        public static string StatePath { get { return Path.Combine(BaseDir, "guard-state.json"); } }
        public static string CampusFlagPath { get { return Path.Combine(BaseDir, "campus-mode.flag"); } }

        // Watched AI process names (without .exe) for auto-starting proxy
        public static readonly string[] WatchedAIProcessNames = new[]
        {
            "Antigravity",
            "Claude",
            "ChatGPT",
            "Codex",
            "Gemini",
            "GoogleDriveFS"
        };

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        public static string DetectDefaultV2rayNPath()
        {
            try
            {
                Process[] procs = Process.GetProcessesByName("v2rayN");
                if (procs.Length > 0)
                {
                    string runningPath = procs[0].MainModule.FileName;
                    if (!string.IsNullOrWhiteSpace(runningPath) && File.Exists(runningPath))
                        return runningPath;
                }
            }
            catch { }

            string[] candidates = new[]
            {
                Path.Combine(BaseDir, "v2rayN.exe"),
                Path.Combine(BaseDir, @"v2rayN\v2rayN.exe")
            };
            foreach (string c in candidates)
            {
                try
                {
                    if (File.Exists(c)) return c;
                }
                catch { }
            }
            return "";
        }

        public static GuardConfig LoadConfig()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    GuardConfig cfg = ser.Deserialize<GuardConfig>(json);
                    if (cfg != null)
                    {
                        if (string.IsNullOrWhiteSpace(cfg.V2rayNPath))
                            cfg.V2rayNPath = DetectDefaultV2rayNPath();
                        cfg.ExpectedCountry = NormalizeCountryCode(cfg.ExpectedCountry);
                        return cfg;
                    }
                }
            }
            catch { }
            return new GuardConfig();
        }

        public static string NormalizeCountryCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "TW";
            string s = raw.Trim().ToUpperInvariant();
            Match m = Regex.Match(s, @"^([A-Z]{2,3})\b");
            if (m.Success) return m.Groups[1].Value;
            return "TW";
        }

        public static void SaveConfig(GuardConfig cfg)
        {
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                File.WriteAllText(ConfigPath, ser.Serialize(cfg), Encoding.UTF8);
            }
            catch { }
        }

        public static bool IsCampusModeFlagPresent()
        {
            return File.Exists(CampusFlagPath);
        }

        public static bool IsV2rayNRunning()
        {
            return Process.GetProcessesByName("v2rayN").Length > 0;
        }

        public static bool IsSingBoxRunning()
        {
            return Process.GetProcessesByName("sing-box").Length > 0;
        }

        public static List<string> GetRunningWatchedAIApps()
        {
            List<string> found = new List<string>();
            foreach (string name in WatchedAIProcessNames)
            {
                try
                {
                    if (Process.GetProcessesByName(name).Length > 0)
                        found.Add(name);
                }
                catch { }
            }
            return found;
        }

        public static bool ClearSystemProxy(Action<string> log)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings", true))
                {
                    if (key == null) return false;
                    bool changed = false;
                    object enableObj = key.GetValue("ProxyEnable");
                    if (enableObj != null && Convert.ToInt32(enableObj) != 0)
                    {
                        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                        changed = true;
                    }
                    object pacObj = key.GetValue("AutoConfigURL");
                    if (pacObj != null && !string.IsNullOrWhiteSpace(pacObj.ToString()))
                    {
                        key.DeleteValue("AutoConfigURL", false);
                        changed = true;
                    }
                    if (changed)
                    {
                        InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                        InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
                        if (log != null) log("[INFO] 已清除 Windows 系统代理 / PAC 设置");
                    }
                    return changed;
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("[WARN] 清理系统代理失败: " + ex.Message);
                return false;
            }
        }

        public static Task<int> RunEmbeddedPowerShellAsync(string script, Action<string> log)
        {
            return Task.Run<int>(() =>
            {
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                using (Process p = new Process { StartInfo = psi })
                {
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data) && log != null) log(e.Data);
                    };
                    p.ErrorDataReceived += (s, e) =>
                    {
                        if (!string.IsNullOrEmpty(e.Data) && log != null) log("[ERR] " + e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    p.WaitForExit();
                    return p.ExitCode;
                }
            });
        }

        private static string GetCommonPsPrelude()
        {
            string baseDirEsc = BaseDir.Replace("'", "''");
            return @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$ErrorActionPreference = 'Continue'
$GuardGroup = 'GoogleGPT-FailClosed'
$BaseDir = '" + baseDirEsc + @"'
$StatePath = Join-Path $BaseDir 'guard-state.json'
$CampusFlagPath = Join-Path $BaseDir 'campus-mode.flag'
$PublicRemoteAddresses = @(
    '1.0.0.0-9.255.255.255',
    '11.0.0.0-100.63.255.255',
    '100.128.0.0-126.255.255.255',
    '128.0.0.0-169.253.255.255',
    '169.255.0.0-172.15.255.255',
    '172.32.0.0-192.167.255.255',
    '192.169.0.0-223.255.255.255',
    '2000::/3'
)

function Get-GuardTargetExes {
    $targets = @{}
    function Add-AllExe([string]$root) {
        if ([string]::IsNullOrWhiteSpace($root)) { return }
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { return }
        Get-ChildItem -LiteralPath $root -Filter '*.exe' -File -Recurse -ErrorAction SilentlyContinue | ForEach-Object {
            $targets[$_.FullName] = $true
        }
    }
    $pf = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFiles)
    $pf86 = [Environment]::GetFolderPath([Environment+SpecialFolder]::ProgramFilesX86)
    $local = $env:LOCALAPPDATA
    $appPaths = @(
        (Join-Path $pf 'Google\Chrome\Application'),
        (Join-Path $pf86 'Microsoft\Edge\Application'),
        (Join-Path $local 'Google\Chrome\Application'),
        (Join-Path $pf 'Google\Drive File Stream'),
        (Join-Path $local 'Google\Gemini'),
        (Join-Path $local 'Programs\antigravity'),
        (Join-Path $local 'Google\GoogleUpdater'),
        (Join-Path $pf86 'Google\GoogleUpdater'),
        (Join-Path $pf 'Google\GoogleUpdater'),
        (Join-Path $pf86 'Google\Update'),
        (Join-Path $pf 'Google\Update'),
        (Join-Path $local 'Programs\ChatGPT'),
        'C:\Program Files\ChatGPT',
        (Join-Path $local 'AnthropicClaude'),
        (Join-Path $local 'Programs\Claude'),
        (Join-Path $local 'Programs\claude-desktop')
    )
    foreach ($d in $appPaths) { Add-AllExe $d }
    $waRoots = @((Join-Path $pf 'WindowsApps'), 'D:\WindowsApps') | Select-Object -Unique
    foreach ($wa in $waRoots) {
        if (Test-Path -LiteralPath $wa) {
            Get-ChildItem -LiteralPath $wa -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -like 'OpenAI.Codex_*' } |
                ForEach-Object { Add-AllExe (Join-Path $_.FullName 'app') }
            Get-ChildItem -LiteralPath $wa -Directory -ErrorAction SilentlyContinue |
                Where-Object { $_.Name -like 'Claude_*' } |
                ForEach-Object { Add-AllExe $_.FullName }
        }
    }
    return @($targets.Keys | Sort-Object)
}

function Get-GuardTargetPackages {
    $pkgs = @()
    $seen = @{}
    $regPath = 'HKCU:\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Mappings'
    if (Test-Path -LiteralPath $regPath) {
        Get-ChildItem -LiteralPath $regPath -ErrorAction SilentlyContinue | ForEach-Object {
            $sid = $_.PSChildName
            $prop = Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue
            if ($prop -and ($prop.Moniker -like '*openai.codex*' -or $prop.DisplayName -like '*Codex*' -or $prop.Moniker -like 'claude_*' -or $prop.DisplayName -eq 'Claude')) {
                if (-not $seen.ContainsKey($sid)) {
                    $seen[$sid] = $true
                    $pkgs += [pscustomobject]@{ Sid = $sid; Moniker = [string]$prop.Moniker }
                }
            }
        }
    }
    return @($pkgs | Sort-Object Moniker)
}

function Set-GuardDnsBaseline {
    foreach ($a in @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Not Present' })) {
        try {
            Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses @('1.1.1.1','1.0.0.1','2606:4700:4700::1111','2606:4700:4700::1001') -ErrorAction Stop
            Write-Output ('[INFO] 物理网卡 DNS 已锁定 Cloudflare 双栈: ' + $a.Name)
        } catch {
            try {
                Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ServerAddresses @('1.1.1.1','1.0.0.1') -ErrorAction Stop
                Write-Output ('[INFO] 物理网卡 DNS 已锁定 Cloudflare IPv4: ' + $a.Name)
            } catch {
                Write-Output ('[WARN] 设置 DNS 失败 [' + $a.Name + ']: ' + $_.Exception.Message)
            }
        }
    }
}
";
        }

        public static Task<int> RefreshFirewallAsync(Action<string> log, bool syncOnly)
        {
            string body = GetCommonPsPrelude() + @"
$syncOnly = $" + (syncOnly ? "true" : "false") + @"
$expectedExes = @(Get-GuardTargetExes)
$expectedPkgs = @(Get-GuardTargetPackages)

if ($syncOnly) {
    $rules = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
    $ruleNameSet = New-Object 'System.Collections.Generic.HashSet[string]'
    foreach ($r in $rules) {
        if ($r.Enabled -eq 'True' -and $r.Action -eq 'Block' -and $r.Direction -eq 'Outbound') { [void]$ruleNameSet.Add([string]$r.Name) }
    }
    $coveredExes = @{}
    $coveredPkgs = @{}
    foreach ($f in @(Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue)) {
        if ($ruleNameSet.Contains([string]$f.InstanceID)) {
            if ($f.Program -and $f.Program -ne 'Any') { $coveredExes[$f.Program.ToLowerInvariant()] = $true }
            if ($f.Package -and $f.Package -ne 'Any') { $coveredPkgs[$f.Package.ToLowerInvariant()] = $true }
        }
    }
    $missingExes = @($expectedExes | Where-Object { -not $coveredExes.ContainsKey($_.ToLowerInvariant()) })
    $missingPkgs = @($expectedPkgs | Where-Object { -not $coveredPkgs.ContainsKey($_.Sid.ToLowerInvariant()) })
    if ($rules.Count -gt 0 -and $missingExes.Count -eq 0 -and $missingPkgs.Count -eq 0) {
        Write-Output ('[PASS] 防火墙规则已是最新（共 ' + $rules.Count + ' 条，0 漏网），无需重建')
        exit 0
    }
    Write-Output ('[INFO] 检测到软件升级/新增目标：缺 ' + $missingExes.Count + ' 个 exe、' + $missingPkgs.Count + ' 个 MSIX 包，正在自动补齐...')
}

if (-not (Test-Path -LiteralPath $StatePath)) {
    $saved = @()
    foreach ($a in @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Not Present' })) {
        $d4 = Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1
        $d6 = Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv6 -ErrorAction SilentlyContinue | Select-Object -First 1
        $saved += [pscustomobject]@{
            Name = $a.Name
            InterfaceIndex = $a.ifIndex
            Servers = if ($d4) { @($d4.ServerAddresses) } else { @() }
            ServersV6 = if ($d6) { @($d6.ServerAddresses) } else { @() }
        }
    }
    [pscustomobject]@{ CreatedAt = (Get-Date).ToString('o'); Adapters = $saved } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $StatePath -Encoding UTF8
    Write-Output '[INFO] 已备份原始物理网卡 DNS 到 guard-state.json'
}

$old = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
if ($old.Count -gt 0) {
    $old | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Write-Output ('[INFO] 已清理旧规则: ' + $old.Count + ' 条')
}

Set-GuardDnsBaseline

$n = 0; $ok = 0; $fail = 0
foreach ($p in $expectedExes) {
    $n++
    $exeName = [System.IO.Path]::GetFileName($p)
    $name = 'GoogleGPT-NoDirect-' + $exeName + '-' + $n
    try {
        New-NetFirewallRule -DisplayName $name -Group $GuardGroup -Direction Outbound -Action Block -Program $p -RemoteAddress $PublicRemoteAddresses -InterfaceType Wired,Wireless,RemoteAccess -Profile Any -Enabled True -Description 'Google/GPT/Claude fail-closed: block direct public egress (LAN allowed)' -ErrorAction Stop | Out-Null
        $ok++
    } catch { $fail++ }
}

$pkgOk = 0; $pkgFail = 0
foreach ($pk in $expectedPkgs) {
    $shortName = ($pk.Moniker -split '_')[0]
    $name = 'GoogleGPT-NoDirect-Pkg-' + $shortName
    try {
        New-NetFirewallRule -DisplayName $name -Group $GuardGroup -Direction Outbound -Action Block -Package $pk.Sid -RemoteAddress $PublicRemoteAddresses -InterfaceType Wired,Wireless,RemoteAccess -Profile Any -Enabled True -Description ('Google/GPT/Claude fail-closed MSIX: ' + $pk.Moniker) -ErrorAction Stop | Out-Null
        $pkgOk++
    } catch { $pkgFail++ }
}

Write-Output ('[PASS] 防火墙规则重建完成：' + $ok + ' 条 exe 规则 + ' + $pkgOk + ' 条 MSIX 包规则（含 Claude / Codex），失败 ' + ($fail + $pkgFail) + ' 条')
if (($fail + $pkgFail) -gt 0) { exit 1 } else { exit 0 }
";
            return RunEmbeddedPowerShellAsync(body, log);
        }

        public static Task<int> RestoreFromCampusAsync(Action<string> log)
        {
            string body = GetCommonPsPrelude() + @"
$rules = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
$disabled = @($rules | Where-Object { $_.Enabled -ne 'True' } | ForEach-Object { [string]$_.Name })
if ($disabled.Count -gt 0) {
    try {
        Enable-NetFirewallRule -Name $disabled -ErrorAction Stop
        Write-Output ('[PASS] 已批量重新启用 ' + $disabled.Count + ' 条浏览器防火墙规则')
    } catch {
        foreach ($rn in $disabled) { Enable-NetFirewallRule -Name $rn -ErrorAction SilentlyContinue }
        Write-Output ('[PASS] 已逐条恢复 ' + $disabled.Count + ' 条浏览器防火墙规则')
    }
} else {
    Write-Output '[INFO] 所有防火墙规则本就处于启用状态'
}
Set-GuardDnsBaseline
& ipconfig /flushdns | Out-Null
foreach ($f in @($CampusFlagPath, (Join-Path $BaseDir 'campus-mode-state.json'))) {
    if (Test-Path -LiteralPath $f) { Remove-Item -LiteralPath $f -Force -ErrorAction SilentlyContinue }
}
Write-Output '[PASS] 已退出校园网认证模式，完整防护已恢复'
";
            return RunEmbeddedPowerShellAsync(body, log);
        }

        public static Task<int> StopProxyAsync(Action<string> log)
        {
            return Task.Run<int>(() =>
            {
                if (log != null) log("[INFO] 正在优雅停止 v2rayN / xray / sing-box...");
                Process[] v2Procs = Process.GetProcessesByName("v2rayN");
                foreach (Process p in v2Procs)
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero) p.CloseMainWindow();
                    }
                    catch { }
                }

                if (v2Procs.Length > 0)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        System.Threading.Thread.Sleep(500);
                        if (Process.GetProcessesByName("v2rayN").Length == 0 &&
                            Process.GetProcessesByName("xray").Length == 0 &&
                            Process.GetProcessesByName("sing-box").Length == 0)
                        {
                            if (log != null) log("[PASS] v2rayN 已优雅退出");
                            break;
                        }
                    }
                }

                foreach (string name in new[] { "v2rayN", "xray", "sing-box" })
                {
                    foreach (Process p in Process.GetProcessesByName(name))
                    {
                        try
                        {
                            p.Kill();
                            p.WaitForExit(2000);
                            if (log != null) log("[INFO] 已强制清理残留进程: " + name + " (PID=" + p.Id + ")");
                        }
                        catch { }
                    }
                }

                ClearSystemProxy(log);
                if (log != null) log("[PASS] 代理已完全停止");
                return 0;
            });
        }

        public static async Task<int> StartProxyAsync(GuardConfig cfg, Action<string> log)
        {
            if (IsCampusModeFlagPresent())
            {
                if (log != null) log("[INFO] 检测到仍处于校园网认证模式，先自动恢复完整防护...");
                await RestoreFromCampusAsync(log);
            }
            else
            {
                string checkDisabled = GetCommonPsPrelude() + @"
$d = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue | Where-Object { $_.Enabled -ne 'True' })
if ($d.Count -gt 0) {
    Enable-NetFirewallRule -Name @($d | ForEach-Object { [string]$_.Name }) -ErrorAction SilentlyContinue
    Set-GuardDnsBaseline
    Write-Output ('[INFO] 已自动恢复 ' + $d.Count + ' 条被暂停的防火墙规则')
}
";
                await RunEmbeddedPowerShellAsync(checkDisabled, log);
            }

            await RefreshFirewallAsync(log, true);

            if (string.IsNullOrWhiteSpace(cfg.V2rayNPath) || !File.Exists(cfg.V2rayNPath))
            {
                string detected = DetectDefaultV2rayNPath();
                if (!string.IsNullOrWhiteSpace(detected) && File.Exists(detected))
                {
                    cfg.V2rayNPath = detected;
                    SaveConfig(cfg);
                    if (log != null) log("[INFO] 已自动探测到 v2rayN 路径: " + cfg.V2rayNPath);
                }
                else
                {
                    if (log != null) log("[FAIL] 找不到 v2rayN.exe，请先点击【⚙ 设置 v2rayN 路径】选择您的 v2rayN.exe");
                    return 1;
                }
            }

            if (!IsV2rayNRunning())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo
                    {
                        FileName = cfg.V2rayNPath,
                        WorkingDirectory = Path.GetDirectoryName(cfg.V2rayNPath),
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                    if (log != null) log("[INFO] 已启动 v2rayN，正在等待台湾 TUN 网卡上线...");
                }
                catch (Exception ex)
                {
                    if (log != null) log("[FAIL] 启动 v2rayN 失败: " + ex.Message);
                    return 1;
                }
            }
            else
            {
                if (log != null) log("[INFO] v2rayN 已在运行，检查 TUN 状态...");
            }

            string waitTunPs = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
for ($i = 0; $i -lt 30; $i++) {
    $if = Get-NetAdapter -Name 'singbox_tun' -ErrorAction SilentlyContinue
    if ($if -and $if.Status -eq 'Up') {
        Write-Output ('[PASS] singbox_tun 网卡已上线 (idx=' + $if.ifIndex + ')')
        exit 0
    }
    Start-Sleep -Milliseconds 800
}
Write-Output '[WARN] 等待超时：singbox_tun 未变为 Up（请确认 v2rayN 内已开启 TUN 开关）'
exit 1
";
            return await RunEmbeddedPowerShellAsync(waitTunPs, log);
        }

        public static async Task<int> EnterCampusModeAsync(Action<string> log)
        {
            if (log != null) log("[INFO] === 进入校园网认证模式 ===");
            await StopProxyAsync(log);

            string body = GetCommonPsPrelude() + @"
$allRules = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
$ruleNameSet = New-Object 'System.Collections.Generic.HashSet[string]'
foreach ($r in $allRules) { [void]$ruleNameSet.Add([string]$r.Name) }
$progByRule = @{}
foreach ($f in @(Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue)) {
    $id = [string]$f.InstanceID
    if ($ruleNameSet.Contains($id)) { $progByRule[$id] = [string]$f.Program }
}
$pattern = '\\Microsoft\\Edge\\Application\\|\\Google\\Chrome[^\\]*\\Application\\'
$toDisable = @($allRules | Where-Object {
    $_.Enabled -eq 'True' -and $progByRule[[string]$_.Name] -and ($progByRule[[string]$_.Name] -match $pattern)
} | ForEach-Object { [string]$_.Name })

if ($toDisable.Count -gt 0) {
    try {
        Disable-NetFirewallRule -Name $toDisable -ErrorAction Stop
        Write-Output ('[PASS] 已临时暂停 ' + $toDisable.Count + ' 条浏览器规则（其余 AI / 云盘 / Claude 规则保持锁死）')
    } catch {
        foreach ($rn in $toDisable) { Disable-NetFirewallRule -Name $rn -ErrorAction SilentlyContinue }
        Write-Output ('[PASS] 已逐条暂停 ' + $toDisable.Count + ' 条浏览器规则')
    }
} else {
    Write-Output '[INFO] 浏览器防火墙规则已处于暂停状态'
}

foreach ($a in @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Not Present' })) {
    try { Set-DnsClientServerAddress -InterfaceIndex $a.ifIndex -ResetServerAddresses -ErrorAction SilentlyContinue } catch {}
    try { & netsh interface ipv4 set dnsservers name=""$($a.Name)"" source=dhcp | Out-Null } catch {}
    try { & netsh interface ipv6 set dnsservers name=""$($a.Name)"" source=dhcp | Out-Null } catch {}
    Write-Output ('[INFO] 物理网卡 DNS 已切回 DHCP 自动获取: ' + $a.Name)
}
& ipconfig /flushdns | Out-Null
Set-Content -LiteralPath $CampusFlagPath -Value ('Started=' + (Get-Date -Format o)) -Encoding UTF8
Write-Output '[PASS] 校园网认证模式已就绪！正在打开认证触发页...'
";
            int code = await RunEmbeddedPowerShellAsync(body, log);

            try
            {
                Process.Start("explorer.exe", "http://www.msftconnecttest.com/connecttest.txt");
                if (log != null) log("[INFO] 已打开认证触发页，登录校园网后请点击【启动台湾代理】自动恢复防护！");
            }
            catch (Exception ex)
            {
                if (log != null) log("[WARN] 自动打开浏览器失败，请手动打开浏览器访问校园网认证页: " + ex.Message);
            }
            return code;
        }

        public static Task<int> RemoveAllGuardAsync(Action<string> log)
        {
            string body = GetCommonPsPrelude() + @"
$old = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
if ($old.Count -gt 0) {
    $old | Remove-NetFirewallRule -ErrorAction SilentlyContinue
    Write-Output ('[PASS] 已删除全部 ' + $old.Count + ' 条防火墙规则')
} else {
    Write-Output '[INFO] 当前没有防火墙规则需要删除'
}
if (Test-Path -LiteralPath $StatePath) {
    try {
        $state = Get-Content -LiteralPath $StatePath -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($a in @($state.Adapters)) {
            $s4 = @($a.Servers | Where-Object { $_ })
            if ($s4.Count -gt 0) {
                Set-DnsClientServerAddress -InterfaceIndex ([int]$a.InterfaceIndex) -ServerAddresses $s4 -ErrorAction SilentlyContinue
                Write-Output ('[PASS] 已恢复原 IPv4 DNS [' + $a.Name + ']: ' + ($s4 -join ','))
            } else {
                Set-DnsClientServerAddress -InterfaceIndex ([int]$a.InterfaceIndex) -ResetServerAddresses -ErrorAction SilentlyContinue
                Write-Output ('[PASS] 已重置 IPv4 DNS 为自动获取 [' + $a.Name + ']')
            }
            try { & netsh interface ipv6 set dnsservers name=""$($a.Name)"" source=dhcp | Out-Null } catch {}
        }
        Remove-Item -LiteralPath $StatePath -Force -ErrorAction SilentlyContinue
    } catch {
        Write-Output ('[WARN] 恢复原 DNS 失败: ' + $_.Exception.Message)
    }
}
if (Test-Path -LiteralPath $CampusFlagPath) { Remove-Item -LiteralPath $CampusFlagPath -Force -ErrorAction SilentlyContinue }
& ipconfig /flushdns | Out-Null
Write-Output '[PASS] 整套防火墙与 DNS 防护已彻底撤销'
";
            return RunEmbeddedPowerShellAsync(body, log);
        }

        public static async Task<HealthStatus> RunHealthCheckAsync(GuardConfig cfg, Action<string> log)
        {
            string expectedCountry = NormalizeCountryCode(cfg != null ? cfg.ExpectedCountry : "TW");
            HealthStatus st = new HealthStatus
            {
                EgressIp = "未知",
                EgressCountry = "--",
                EgressCity = "",
                EgressMatched = false
            };

            string body = GetCommonPsPrelude() + @"
$expected = '" + expectedCountry.Replace("'", "''") + @"'
$pass = 0; $warn = 0; $fail = 0
function P($m){ $script:pass++; Write-Output ('[PASS] ' + $m) }
function W($m){ $script:warn++; Write-Output ('[WARN] ' + $m) }
function F($m){ $script:fail++; Write-Output ('[FAIL] ' + $m) }

try {
    $r = Invoke-RestMethod -Uri 'https://ipinfo.io/json' -TimeoutSec 12
    Write-Output ('@@IP=' + $r.ip + '|COUNTRY=' + $r.country + '|CITY=' + $r.city)
    if ($expected -eq 'ANY') {
        if ($r.country -and ($r.country -ne 'CN')) {
            Write-Output '@@MATCH=1'
            P ('海外出口正常: ' + $r.ip + ' (' + $r.country + ' / ' + $r.city + ' / ' + $r.org + ')')
        } else {
            Write-Output '@@MATCH=0'
            F ('出口为中国大陆直连! 当前: ' + $r.ip + ' (' + $r.country + ' / ' + $r.city + ')')
        }
    } elseif ($r.country -eq $expected) {
        Write-Output '@@MATCH=1'
        P ('出口符合预期 (' + $expected + '): ' + $r.ip + ' (' + $r.city + ' / ' + $r.org + ')')
    } else {
        Write-Output '@@MATCH=0'
        F ('出口不是预期地区 (' + $expected + ')! 当前: ' + $r.ip + ' (' + $r.country + ' / ' + $r.city + ')')
    }
} catch {
    Write-Output '@@IP=ERR|COUNTRY=ERR|CITY='
    Write-Output '@@MATCH=0'
    F ('无法连接 ipinfo.io: ' + $_.Exception.Message)
}

$procs = @(Get-Process v2rayN,xray,sing-box -ErrorAction SilentlyContinue | Select-Object -ExpandProperty ProcessName -Unique)
if (($procs -contains 'v2rayN') -and ($procs -contains 'xray') -and ($procs -contains 'sing-box')) {
    Write-Output '@@PROXY=1'
    P ('代理进程齐全: ' + ($procs -join ', '))
} else {
    Write-Output '@@PROXY=0'
    F ('代理进程不全，当前: ' + $(if($procs.Count -gt 0){$procs -join ', '}else{'无'}))
}

$tun = Get-NetAdapter -Name 'singbox_tun' -ErrorAction SilentlyContinue
if ($tun -and $tun.Status -eq 'Up') {
    Write-Output '@@TUN=1'
    P ('TUN 网卡 singbox_tun 正常 (Up, idx=' + $tun.ifIndex + ')')
} else {
    Write-Output '@@TUN=0'
    F ('TUN 网卡 singbox_tun 未上线 (' + $(if($tun){$tun.Status}else{'缺失'}) + ')')
}

$rules = @(Get-NetFirewallRule -Group $GuardGroup -ErrorAction SilentlyContinue)
$disabledCount = @($rules | Where-Object { $_.Enabled -ne 'True' }).Count
$inCampus = (Test-Path -LiteralPath $CampusFlagPath) -or ($disabledCount -gt 0)
Write-Output ('@@CAMPUS=' + $(if($inCampus){'1'}else{'0'}))
if ($inCampus) {
    W ('当前处于校园网认证模式（' + $disabledCount + ' 条浏览器规则已暂停）')
}

$expectedExes = @(Get-GuardTargetExes)
$expectedPkgs = @(Get-GuardTargetPackages)
$ruleNameSet = New-Object 'System.Collections.Generic.HashSet[string]'
foreach ($r in $rules) {
    if ($r.Enabled -eq 'True' -and $r.Action -eq 'Block' -and $r.Direction -eq 'Outbound') { [void]$ruleNameSet.Add([string]$r.Name) }
}
$coveredExes = @{}; $coveredPkgs = @{}
foreach ($f in @(Get-NetFirewallApplicationFilter -ErrorAction SilentlyContinue)) {
    if ($ruleNameSet.Contains([string]$f.InstanceID)) {
        if ($f.Program -and $f.Program -ne 'Any') { $coveredExes[$f.Program.ToLowerInvariant()] = $true }
        if ($f.Package -and $f.Package -ne 'Any') { $coveredPkgs[$f.Package.ToLowerInvariant()] = $true }
    }
}
$missE = @($expectedExes | Where-Object { -not $coveredExes.ContainsKey($_.ToLowerInvariant()) })
$missP = @($expectedPkgs | Where-Object { -not $coveredPkgs.ContainsKey($_.Sid.ToLowerInvariant()) })
$missTotal = $missE.Count + $missP.Count
Write-Output ('@@RULES=' + $rules.Count + '|MISSING=' + $missTotal)

if ($rules.Count -eq 0) {
    F '未找到任何防火墙规则，请点击【刷新防火墙规则】'
} elseif ($missTotal -eq 0) {
    P ('防火墙规则完整：共 ' + $rules.Count + ' 条（覆盖 ' + $expectedExes.Count + ' 个 exe + ' + $expectedPkgs.Count + ' 个 MSIX 包，含 Claude/Codex，0 漏网）')
} else {
    if ($inCampus) {
        W ('校园网模式下有 ' + $missTotal + ' 个目标暂未拦截（退出校园网模式后自动恢复）')
    } else {
        F ('发现 ' + $missE.Count + ' 个漏网 exe、' + $missP.Count + ' 个漏网 MSIX 包！请点击【刷新防火墙规则】')
        foreach ($x in ($missE | Select-Object -First 5)) { Write-Output ('       漏网 exe: ' + $x) }
        foreach ($x in $missP) { Write-Output ('       漏网包: ' + $x.Moniker) }
    }
}

foreach ($a in @(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object { $_.Status -ne 'Not Present' })) {
    $d4 = Get-DnsClientServerAddress -InterfaceIndex $a.ifIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1
    $s4 = if ($d4) { @($d4.ServerAddresses) } else { @() }
    if (($s4 -contains '1.1.1.1') -and ($s4 -notmatch '^(223\.|119\.|114\.|180\.|218\.|192\.168\.|10\.)')) {
        P ('物理网卡 DNS [' + $a.Name + ']: ' + ($s4 -join ','))
    } else {
        W ('物理网卡 DNS [' + $a.Name + '] 非 Cloudflare: ' + $(if($s4.Count -gt 0){$s4 -join ','}else{'自动(DHCP)'}))
    }
}

$inet = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue
if ($inet -and $inet.ProxyEnable -eq 0) { P '系统代理已关闭（纯净 TUN 模式）' }
else { W ('系统代理处于开启状态: ' + $inet.ProxyServer) }

Write-Output ('@@SUMMARY=' + $pass + '|' + $warn + '|' + $fail)
Write-Output ('--- 体检汇总：PASS=' + $pass + '  WARN=' + $warn + '  FAIL=' + $fail + ' ---')
";
            await RunEmbeddedPowerShellAsync(body, line =>
            {
                if (line.StartsWith("@@"))
                {
                    if (line.StartsWith("@@IP="))
                    {
                        Match m = Regex.Match(line, @"@@IP=(.*?)\|COUNTRY=(.*?)\|CITY=(.*)");
                        if (m.Success)
                        {
                            st.EgressIp = m.Groups[1].Value;
                            st.EgressCountry = m.Groups[2].Value;
                            st.EgressCity = m.Groups[3].Value;
                        }
                    }
                    else if (line == "@@MATCH=1") st.EgressMatched = true;
                    else if (line == "@@MATCH=0") st.EgressMatched = false;
                    else if (line == "@@PROXY=1") st.ProxyRunning = true;
                    else if (line == "@@TUN=1") st.TunUp = true;
                    else if (line == "@@CAMPUS=1") st.CampusMode = true;
                    else if (line.StartsWith("@@RULES="))
                    {
                        Match m = Regex.Match(line, @"@@RULES=(\d+)\|MISSING=(\d+)");
                        if (m.Success)
                        {
                            st.RuleCount = int.Parse(m.Groups[1].Value);
                            st.MissingCount = int.Parse(m.Groups[2].Value);
                        }
                    }
                    else if (line.StartsWith("@@SUMMARY="))
                    {
                        Match m = Regex.Match(line, @"@@SUMMARY=(\d+)\|(\d+)\|(\d+)");
                        if (m.Success)
                        {
                            st.PassCount = int.Parse(m.Groups[1].Value);
                            st.WarnCount = int.Parse(m.Groups[2].Value);
                            st.FailCount = int.Parse(m.Groups[3].Value);
                        }
                    }
                    return;
                }
                if (log != null) log(line);
            });

            return st;
        }

        public static async Task<bool> SetStartWithWindowsAsync(bool enable, Action<string> log)
        {
            string exePath = Process.GetCurrentProcess().MainModule.FileName;
            string ps;
            if (enable)
            {
                string escExe = exePath.Replace("'", "''");
                ps = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$action = New-ScheduledTaskAction -Execute '" + escExe + @"' -Argument '--minimized'
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Seconds 0)
Register-ScheduledTask -TaskName '" + ScheduledTaskName + @"' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force | Out-Null
Write-Output '[PASS] 已开启开机免 UAC 静默自启到右下角托盘'
";
            }
            else
            {
                ps = @"
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Unregister-ScheduledTask -TaskName '" + ScheduledTaskName + @"' -Confirm:$false -ErrorAction SilentlyContinue
Write-Output '[INFO] 已关闭开机自启计划任务'
";
            }
            int code = await RunEmbeddedPowerShellAsync(ps, log);
            return code == 0;
        }
    }
}
