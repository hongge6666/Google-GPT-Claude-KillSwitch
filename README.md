# Google-GPT-Claude-KillSwitch

一个 **~117 KB 单文件、零第三方依赖** 的 Windows 原生系统托盘守护工具（`GoogleGPTGuard.exe`），支持 **v2rayN / Clash Verge / Mihomo Party / Clash Nyanpasu / FlClash / NekoBox / Hiddify / 自定义代理软件** 一键自动探测与切换，为 **Claude / ChatGPT / Codex / Gemini / Google Drive / Antigravity / Chrome / Edge** 提供系统防火墙级别的 **Fail-Closed（故障即断网）断线保护**、**防静默升级脱保**、**校园网一键认证防死锁** 与 **AI 软件启动自动联动**。

---

## 为什么做这个工具？

如果你平时在 Windows 上使用 **Claude、ChatGPT/Codex、Gemini、Google Drive** 等对出口 IP 极其敏感的服务，大概率踩过这三个坑：

1. **代理断开瞬间裸连国内 IP**：v2rayN 崩溃、重启或 TUN 掉线时，软件在几秒内就会悄悄回退国内直连，极易触发风控甚至封号。
2. **软件后台静默升级导致规则失效**：Windows 防火墙按完整路径死匹配，Chrome / Edge / Google Drive / Gemini / Codex 一旦自动更新换了版本号目录，旧规则就会悄悄脱保。
3. **校园网认证“死锁”**：开了物理网卡拦截防火墙后，连校园网时开 VPN 进不了认证页，关 VPN 浏览器又被防火墙挡住打不开。

这个小工具把上述全部痛点收拢进一个清爽的桌面控制面板，**打开只弹一次 UAC，之后所有操作一键完成**。

---

## 工作原理（双层安检门）

```text
Chrome / Edge / Google Drive / Gemini / Antigravity / ChatGPT / Codex / Claude
   │
   ├──► [走物理网卡 Wi-Fi / 网线 -> 公网] ──► ❌ Windows 防火墙直接拦截 (Fail-Closed)
   │                                          （局域网 192.168.x.x / 10.x.x.x 自动放行）
   │
   └──► [走 singbox_tun 或本机回环]        ──► ✅ 放行 -> 代理节点 -> 目标海外出口

打开 AI 软件时（已开启联动守护）：
  0.0s 双击打开 Claude / Antigravity 等
  0.1s 软件尝试直连 ──► 🛡️ 防火墙先死死按住（0 泄漏）
  0.5s 托盘守护检测到进程 ──► 自动静默拉起 v2rayN + TUN
  4.0s 代理上线 ──► 软件自动重连，全程只见过固定海外 IP
```

---

## 核心功能

| 功能 | 说明 |
| :--- | :--- |
| **多代理软件 & 自动探测** | 内置 `v2rayN`、`Clash Verge`、`Mihomo Party`、`Clash Nyanpasu`、`FlClash / CFW`、`NekoBox / Hiddify` 及 `自定义程序`；点 **「🔍 自动探测」** 一键扫描本机运行中或常见安装目录里的 VPN 客户端，自动识别进程与 TUN 网卡。 |
| **Fail-Closed 公网拦截** | 仅拦截 `Wired / Wireless / RemoteAccess` 物理接口的公网 IPv4 / IPv6 流量；自动放行回环、TUN 与局域网私网段（路由器后台不受影响）。 |
| **浏览器 WebRTC 防泄露** | 自动为 Chrome / Edge 写入官方策略 `WebRtcIPHandling = disable_non_proxied_udp`，阻止非代理 UDP 直连与真实/内网 IP 枚举（无痕模式同样生效），撤销防护时自动清理。 |
| **防静默升级脱保** | 每次启动代理前自动增量检测目标目录有没有新版本 exe；对商店版 **OpenAI.Codex / Runtime** 与 **Claude 桌面版**额外启用 MSIX **AppContainer 包级（`-Package`）拦截**，升级版本号也不脱保。 |
| **自由切换预期出口地区** | 界面下拉框内置 `TW / US / JP / SG / GB / DE / KR / ANY(任意海外非CN)`，也支持手动输入任意国家码，体检按你选的地区亮绿灯。 |
| **校园网一键认证模式** | 自动停代理 + 清系统代理/PAC + 仅临时放行 Chrome/Edge（其余 AI/云盘/Claude 规则保持锁死）+ DNS 切回 DHCP + 降权打开认证探测页。登完点“启动代理”自动恢复完整防护。 |
| **优雅停止防残留** | 先正常关闭 `v2rayN`（超时再兜底清理进程）并清除系统代理与 PAC，彻底避免 `127.0.0.1:10808` 残留导致普通软件断网。 |
| **红绿灯一键体检** | 一键检查预期出口、代理进程、TUN、漏网 exe / MSIX 包、物理网卡 DNS 与系统代理状态。 |
| **托盘静默守护 & AI 联动** | 关闭/最小化缩进右下角系统托盘。开启联动后，检测到 AI 软件启动自动拉起代理；支持一键开启/关闭 **免 UAC 开机自启到托盘**。 |
| **彻底撤销与回滚** | 首次应用自动备份原始物理网卡 DNS 到本地 `guard-state.json`，点击“彻底撤销整套防护”（带二次确认）即可完整还原。 |

---

## 快速开始

### 方式 A：直接下载使用（推荐新手）

1. 在本仓库根目录点击 [`GoogleGPTGuard.exe`](https://github.com/hongge6666/Google-GPT-Claude-KillSwitch/blob/main/GoogleGPTGuard.exe) 下载。
   - **SHA256 校验值**：`399592F128626997A6FCCC81B23ABC319AA5A2FCB89E7F5B837FCADD4CED0948`
2. 放到任意文件夹，双击运行（内嵌管理员清单，打开时点一次“是”）。
3. 程序会自动探测正在运行或常见目录里的代理软件（v2rayN / Clash Verge / Mihomo Party 等）；也可以手动点击 **「🔍 自动探测」** 或 **「⚙ 选择程序」** 切换。
4. 首次使用点击一次 **「🔄 刷新防火墙规则（含 Claude）」**，再点 **「🩺 一键红绿灯体检」** 即可。

### 方式 B：从纯源码自行编译（推荐注重安全的开发者）

无需安装 Visual Studio 或额外 SDK，使用 Windows 10/11 自带的 `.NET Framework 4.x` 编译器即可一行命令构建：

```powershell
git clone https://github.com/hongge6666/Google-GPT-Claude-KillSwitch.git
cd Google-GPT-Claude-KillSwitch
powershell -ExecutionPolicy Bypass -File .\src\build.ps1
```

编译产物位于根目录：`GoogleGPTGuard.exe`（约 100 KB）。

---

## 安全与隐私说明

- **100% 开源可审计**：所有逻辑均在 [`src/GuardCore.cs`](https://github.com/hongge6666/Google-GPT-Claude-KillSwitch/blob/main/src/GuardCore.cs) 与 [`src/MainForm.cs`](https://github.com/hongge6666/Google-GPT-Claude-KillSwitch/blob/main/src/MainForm.cs) 中，无任何混淆、无第三方 NuGet 依赖。
- **不收集任何用户数据**：仅在执行“红绿灯体检”时请求 `https://ipinfo.io/json` 查询当前出口地区，不上传任何本地配置或日志。
- **使用注意**：请勿同时运行多个 VPN / TUN 客户端（Windows 防火墙仅区分物理接口与 Tunnel，无法区分两个不同的 TUN）。

---

## 欢迎提 Issue / PR 交流

这是我用来解决日常 AI 工具防断线和校园网认证痛点的小工具，非常欢迎各位大佬试用并提意见！你可以通过 [Issues](https://github.com/hongge6666/Google-GPT-Claude-KillSwitch/issues) 反馈 Bug 或建议，比如：

- 适配 Clash Verge / Mihomo / sing-box GUI 等其他代理客户端
- 增加更多 AI 桌面端、CLI 工具或浏览器的纳管与联动
- 优化界面布局、多语言支持或规则管理体验

## 开源协议

本项目基于 [MIT License](https://github.com/hongge6666/Google-GPT-Claude-KillSwitch/blob/main/LICENSE) 开源。
