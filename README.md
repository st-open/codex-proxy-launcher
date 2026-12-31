# Codex 代理启动器

在 macOS 和 Windows 上**给 Codex 指定代理**，按会话查看 WebSocket 请求、握手失败和 HTTP 回退记录。

## 为什么做这个启动器

我在 Mac 上用 OpenVPN 连内网服务器跑 SSH，用 FlClash 访问 Codex。只开 FlClash 时，Codex 通常能直接用 WebSocket。两个一起开时，我却经常要等到「正在重新连接 5/5」，看着请求超时、回退到 HTTP，才等到回复。

我想在连着内网的同时正常用 Codex，也想知道每次重连后到底用了什么协议。于是我做了这个启动器，让它在启动 ChatGPT 时单独传入本机代理地址，再把 Codex 日志里的连接和回退记录按会话显示出来。这样不用给其他程序设置全局代理环境变量。

### 我这边是怎么解决的

我的配置是让 OpenVPN 负责内网路由，FlClash 为 Codex 提供普通代理。

#### 网络分流示意图

```mermaid
flowchart LR
    SSH["终端 · SSH"] -->|内网路由| VPN["OpenVPN<br/>虚拟网卡 utun"]
    VPN -->|VPN 隧道| LAN["内网服务器"]
    CX["Codex"] -->|127.0.0.1:7890| FC["FlClash<br/>普通代理 · TUN 关闭"]
    FC -->|按规则转发| API["OpenAI 服务"]
    APP["Codex 代理启动器"] -.->|启动时传入代理变量| CX

    classDef vpn fill:#E6F7F2,stroke:#09816B,color:#074F43,stroke-width:2px
    classDef proxy fill:#EAF2FF,stroke:#3474CF,color:#133E79,stroke-width:2px
    classDef launcher fill:#F3EEFF,stroke:#8964CD,color:#4C308C
    class SSH,VPN,LAN vpn
    class CX,FC,API proxy
    class APP launcher
    linkStyle 0,1 stroke:#09816B,stroke-width:2px
    linkStyle 2,3 stroke:#3474CF,stroke-width:2px
    linkStyle 4 stroke:#8964CD,stroke-width:2px
```

实线表示这套配置下的预期流量路径。虚线表示启动器在启动时传入代理设置，启动器本身不转发网络流量。

#### 具体设置

1. **OpenVPN 走虚拟网卡。** 我保留了 VPN 下发的内网路由，SSH 访问内网服务器时，流量通过 OpenVPN 的虚拟网卡（`utun`）进入内网。
2. **FlClash 开普通代理，关闭 TUN。** 我保持系统代理开启，使用 FlClash 的本机混合端口 `127.0.0.1:7890`，没有再让 FlClash 通过虚拟网卡接管流量。
3. **给 Codex 指定代理。** 我完全退出 ChatGPT，在启动器里填入 FlClash 的混合端口，再点击「通过代理启动 Codex」。

**调整后，OpenVPN 和 FlClash 可以同时开着了。** 我能照常用 SSH 访问内网，Codex 也能直接连上 WebSocket，之前频繁等满五次重试再回退到 HTTP 的问题，在我的日常使用中解决了。

**具体原因还没查明。** 指定本机代理可能减少了对系统代理自动检测的依赖，关闭 TUN 也可能减少了路由和 DNS 变化带来的影响。我没有逐项做对照测试，无法确定哪项调整起了关键作用。即使在 VPN 断开后，我也见过 WebSocket 握手失败。这是我的使用经验，不能据此认定 VPN 是唯一原因，也不能保证同样的设置适合所有网络。

## 下载与安装

**Windows 两版功能相同，任选一个即可。** 不确定电脑有没有运行库时选 Full。首次升级到 4.2 需要手动安装一次。

| 平台 | 下载 | 运行环境 |
| --- | --- | --- |
| Windows x64 · Full | [4.2.1 压缩独立版](https://github.com/st-open/codex-proxy-launcher/releases/download/v4.2.1/Codex-Proxy-Launcher-4.2.1-win-x64-Full.exe) | 内置 .NET 10 桌面运行时，直接运行 |
| Windows x64 · Lite | [4.2.1 轻量版](https://github.com/st-open/codex-proxy-launcher/releases/download/v4.2.1/Codex-Proxy-Launcher-4.2.1-win-x64-Lite.exe) | 需要安装 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) |
| macOS 14+ · Apple Silicon | [4.2.1 DMG](https://github.com/st-open/codex-proxy-launcher/releases/download/v4.2.1/Codex-Proxy-Launcher-4.2.1-arm64.dmg) | 系统提供 Swift 运行库、SwiftUI 和 SQLite。无需另装 .NET、Swift 或 Xcode。打开 DMG，将应用拖入 Applications。 |

[发行说明与 SHA-256 校验文件](https://github.com/st-open/codex-proxy-launcher/releases/tag/v4.2.1) · [自动构建与测试](https://github.com/st-open/codex-proxy-launcher/actions/workflows/desktop.yml)

**如何判断能否使用 Lite？** 在 Windows PowerShell 中运行：

```powershell
& "$env:ProgramFiles\dotnet\dotnet.exe" --list-runtimes
```

如果能看到 `Microsoft.WindowsDesktop.App 10.0.x`，就可以选 Lite。命令不存在或只显示普通 .NET、ASP.NET Core 运行库时，请选 Full，或安装微软下载页的 **.NET Desktop Runtime 10 · Windows x64**。两版共用同一份设置，切换前请退出托盘中的启动器。

macOS 版需要已安装的 `/Applications/ChatGPT.app`。Mac 版移入「应用程序」后再运行，请勿从只读磁盘映像内执行应用更新。

Windows 程序未使用 Authenticode 签名，macOS 程序使用临时签名且未经公证。系统可能提示无法验证开发者。可核对校验文件或从源码自行构建。

### 4.2 起如何更新

首次安装请下载上表中的 DMG 或 EXE。旧版没有内置更新器。Windows 用户请退出系统托盘里的旧启动器，再从固定的可写目录运行新版。无需退出 Codex。

默认在启动时向 GitHub 查询最新稳定版，可在「设置」关闭，也可点面板顶部的「检查更新」。确认「立即更新」后才会下载安装包并重启启动器。本机代理端口可用时优先使用该端口，否则使用默认网络连接。检查请求不包含会话标题、日志或配置文件。

| 当前安装版本 | 更新时下载的内容 |
|---|---|
| macOS Apple Silicon | 完整应用 ZIP，由面板自动解包 |
| Windows Lite | 完整 Lite EXE，继续使用已安装的桌面运行库 |
| Windows Full | 优先下载匹配当前文件 SHA-256 的增量补丁。不匹配、缺少补丁、下载或还原失败时，自动下载完整 Full EXE |

更新器校验内置公钥对应的签名清单和安装包 SHA-256。增量还原的文件必须与目标完整包一致。校验失败时停止安装；替换前保留旧程序，新版未能正常启动时尝试恢复旧程序。请确保安装目录可写且有足够空间同时存放新旧版本。

更新只替换启动器，保留端口、查看时段、桌面程序路径、更新偏好和 Codex 用户目录。不会修改 `config.toml`、`.env`、会话或网络日志。日志仍由 Codex 自行清理。

Release 中的 `update.json`、`update.sig`、`.delta.gz` 和 Mac ZIP 供更新器使用，无需手动应用补丁。4.2 的 Full 补丁用于验证 4.1.2 到 4.2 的还原过程，4.1.2 用户仍须下载完整 EXE。

### Windows 首次使用

1. 先运行一次 Codex 桌面版并登录，产生本机日志。启动器不附带 Codex 客户端或代理服务。
2. 启动面板，打开「设置」测试本机代理端口。程序会查找常见安装目录和 `OpenAI.Codex` 商店包，也可以指定可信的桌面版 EXE。请勿选择同名命令行工具。
3. 要注入代理，请先完全退出桌面端，包括托盘里的后台实例，再从面板启动。普通版使用进程变量，商店版的独立代理设置见下方。端口可连接不代表代理已生效。
4. 关闭窗口后可从系统托盘恢复，右键托盘图标可退出。悬停查看最近协议状态。

Windows 默认读取 `%USERPROFILE%\.codex`，也支持 `CODEX_HOME`。WSL 内独立安装的 Codex 不会自动与 Windows 配置同步。

### Microsoft Store 版出现「拒绝访问」怎么办？

若提示路径为 `C:\Program Files\WindowsApps\OpenAI.Codex_…\app\Codex.exe`，请勿修改 WindowsApps 权限。4.1.2 使用 Windows 注册的应用入口启动商店版。

1. 先从开始菜单打开一次 Codex，完成登录并完全退出。运行 FlClash 的 HTTP 或混合代理，记下端口。
2. 在启动器「设置」中清空 EXE 路径，填写并测试端口，保存后点击「启动 Codex」。
3. 阅读商店代理提示并确认。启动器通过 Windows 激活接口传入 Electron 代理参数，同时在 Codex 用户目录创建 `.env`，供读取它的 Codex 后台使用。不会修改系统代理、全局环境变量、VPN 路由或 WindowsApps 权限。
4. 新建会话发一条消息，在 FlClash 的连接列表中核对目标与进程。面板里的 WS / HTTP 记录只能说明使用了哪种传输协议。

**作用范围和撤销**：商店代理会持久保留，共用该目录的 Codex CLI 和继承环境变量的子进程也可能使用代理。关闭本地代理前，点击「移除商店代理」，完全退出 Codex，再从开始菜单打开。已运行的进程不会自动更新。要换端口，保存后从面板再次启动并确认。

如已有自定义 `.env`，启动器不会改写它。若商店版激活接口直接报错，会撤销本次写入。客户端可能忽略启动参数或复用已有实例。Windows CI 在临时目录里用真实 Codex CLI 和不转发流量的本地代理验证 CONNECT 请求，并模拟启动失败及回滚。未在登录的商店桌面客户端验证完整链路。

## 界面预览

以下三张图由 SwiftUI 界面使用模拟数据生成，会话名、时间和协议事件均为示例。

![会话概览，按对话显示最近协议事件与本机代理端口](docs/images/overview.png)

### 排查一次 HTTP 回退

点击会话标题查看详情。按时间从下往上读，可以看到两次 WS 连接失败、回退至 HTTP、收到 HTTP 响应的全过程。

![模拟会话的 WebSocket 失败和 HTTP 回退时间线](docs/images/history.png)

### 设置本机代理

点击「修改端口」可测试端口、保存新值或恢复默认值。

<img src="docs/images/settings.png" alt="代理端口和本地数据设置" width="470">

## 从源码构建

### Windows · .NET 10 / WPF

安装 .NET 10 SDK 和 PowerShell 7，在仓库根目录执行。GitHub Actions 使用同一脚本，在独立 Windows 任务中分别打包并测试两个 EXE。Mac 上可省略 `-Test` 交叉编译。

```powershell
./windows/publish.ps1 -Edition Full -Test
./windows/publish.ps1 -Edition Lite -Test
```

退出码 0 表示自检通过。测试使用临时数据库与配置，检查代理环境继承、端口、会话标题、事件顺序、配置切换及窗口控件加载。真实登录、商店版启动和 VPN 网络仍需在目标机器上验证。

### macOS · SwiftUI

需要 macOS、Xcode Command Line Tools，以及安装在 `/Applications/ChatGPT.app` 的 ChatGPT 桌面应用。构建环境为 Apple Silicon、macOS 26、Swift 6.3，无第三方包依赖。

```sh
git clone https://github.com/st-open/codex-proxy-launcher.git
cd codex-proxy-launcher
./build.sh
open "build/Codex 代理启动器.app"
```

构建脚本会在本机编译并临时签名。打开后先显示面板，不会自动切换到 ChatGPT。如果想长期使用，可以把生成的应用移入「应用程序」。

## 使用指南

### 只想看连接记录？

保持 ChatGPT 运行，在「会话概览」中点击会话标题。可以搜索标题或 ID，查看最近 1、6、24 或 72 小时的事件。没有会话 ID 的握手记录会出现在「全部事件」里。关闭窗口后，在 Mac 点击菜单栏的 **CX**，在 Windows 点击托盘图标即可重新打开。

菜单栏显示最近 60 秒内具名会话的最新协议事件。看到 `CX ·` 表示这段时间内没有匹配的事件，不能据此判断连接已断开。看到 `CX ?` 表示日志读取失败。

### 想指定代理？

1. 启动 FlClash 或其他支持 HTTP 的本机代理。
2. 点击「修改端口」，填写 HTTP 或混合端口，默认是 `7890`。点击「测试端口」并保存。仅支持 SOCKS 的端口不适用。
3. 等任务结束后完全退出桌面端。Mac 使用 **⌘Q**，Windows 请检查系统托盘。只关闭窗口可能仍会看到「切换到 Codex」。
4. 在面板点击「启动 Codex」（Mac 为「通过代理启动 Codex」），发送一条消息，再查看该会话的新事件。

普通桌面版启动器将 `HTTP_PROXY`、`HTTPS_PROXY`、`ALL_PROXY` 设为 `http://127.0.0.1:<端口>`，并用 `NO_PROXY` 跳过本机回环地址。Mac 上同时传入小写形式，Windows 环境变量名不区分大小写。设置作用于新启动的 ChatGPT 进程及继承这些变量的子进程，可能影响 ChatGPT 的其他功能。各组件是否采用这些变量取决于客户端实现。

修改端口后，下次从面板启动时生效。普通版可完全退出再从原来的图标打开。商店版需先点击「移除商店代理」。

### WebSocket 经常重连，能直接使用 HTTP 吗？

4.1 默认保留 Codex 的自动选择。若经常等到第五次重试才回退，可以试用「强制 HTTP」。它让模型请求直接使用 HTTPS 流式传输，仍然可以逐步看到回复。多轮请求可能变慢，切换服务配置也可能影响历史会话的显示。它无法消除网络本身的超时。

1. 结束当前任务并完全退出桌面端。建议同时结束使用同一配置的 CLI 任务。
2. 在「模型传输」旁点击「强制 HTTP」，阅读提示并确认。重新启动后新建会话，检查实际协议事件。
3. 若要撤销，请再次退出 ChatGPT，点击「恢复自动」，然后重新启动。

**此开关会持久修改配置。** 启动器会在 `~/.codex/config.toml` 中选择 `launcher_http`，沿用 OpenAI 登录并设置 `supports_websockets = false`。它影响共用该文件的桌面端与 CLI，即使直接从原图标启动也会生效。普通代理端口设置仍只在启动时传入。

首次启用时，启动器会在同目录保留 `config.toml.before-launcher-http`。请像保护原配置一样保护这份备份。恢复自动时只移除启动器写入的配置，不会用旧备份覆盖后续编辑。若已有自定义服务选择或未能识别配置，请先检查文件，避免覆盖个人设置。

已在 CLI 上验证 HTTP 请求，桌面端实际效果需以本机日志为准。下方测试使用临时文件验证切换和恢复，不修改你的 Codex 配置。

```sh
"build/Codex 代理启动器.app/Contents/MacOS/CodexProxyMenu" --test-transport
```

## 怎样读懂面板

| 看到的状态 | 可以确认什么 |
| --- | --- |
| 端口可连接 | 本机端口接受 TCP 连接。还需另行确认代理出口可用。 |
| WS 请求 / WS 连接中 | 客户端尝试使用 WebSocket，尚不能据此判断握手成功。 |
| WS 握手成功 | 日志记录了当时的握手成功。已有连接可能被复用。 |
| WS 连接失败 | 当次连接失败，后续可能重试。 |
| 回退至 HTTP | Codex 明确记录了协议降级。 |
| HTTP 请求 / HTTP 响应 | 看到了 HTTP 请求或响应。单凭这一条无法确定切换原因。 |

例如，同一会话依次出现 **WS 连接失败 → 回退至 HTTP → HTTP 响应**，说明这次失败后客户端通过 HTTP 收到了响应。要确认流量是否经过某个代理节点，还需核对代理客户端的连接记录。

## 本地数据与隐私

| 来源 | 用途 |
| --- | --- |
| `~/.codex/logs_2.sqlite` | 只读查询协议事件、时间和会话 ID |
| `~/.codex/session_index.jsonl` | 将会话 ID 映射为标题 |
| `~/.codex/config.toml` | 读取传输模式，仅在确认切换时写入 |
| macOS 用户偏好设置 | 保存端口、查看时段及更新偏好 |
| Windows 商店版 `%USERPROFILE%\.codex\.env` | 确认后保存代理变量。设置了 CODEX_HOME 时使用对应目录。 |
| Windows `%LOCALAPPDATA%\CodexProxyLauncher\settings.json` | 保存端口、查看时段和自选桌面程序路径，同目录的 disable-update-check 记录是否关闭启动检查 |

面板每 3 秒刷新，内存中最多保留近 72 小时的 12,000 条协议事件。退出后缓存释放，下次启动从仍存在的日志重建。原始日志由 Codex 管理，实际可查时长可能更短。启动器不上传日志，不另存聊天内容。分享截图前请遮挡私人会话标题和 ID。

如果面板没有记录，请先查看「全部事件」并扩大时间范围。客户端升级可能改变数据库文件名、表结构或日志格式。以下自检需要本机已有 Codex 日志，输出事件数量、去重检查结果、匹配标题的事件数及最近事件类型。

```sh
"build/Codex 代理启动器.app/Contents/MacOS/CodexProxyMenu" --check
```

## 项目贡献

- [st-open](https://github.com/st-open) 提出使用场景，参与功能设计和实际网络环境测试，负责项目维护。
- [OpenAI Codex](https://openai.com/codex/) 作为 AI 编程助手，参与 SwiftUI 界面开发、代理启动与日志解析、测试、文档编写和发布打包。

## 许可证

[MIT](LICENSE)
