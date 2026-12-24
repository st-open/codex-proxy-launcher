# Codex 代理启动器

给 macOS 上的 ChatGPT 桌面应用指定本机代理，按会话查看 Codex 的 WebSocket 请求、握手失败和 HTTP 回退记录。

如果你用 VPN 连内网、用 FlClash 访问公网，遇到 Codex 反复显示「正在重新连接 5/5」，可以用这个面板做两件事：

- **给新进程指定代理**，保留现有的系统代理、VPN 路由和浏览器设置。
- **查看一次重连的过程**，按会话名称找到对应请求，判断日志里是否出现了明确的 HTTP 回退。

这是独立的社区工具。它不提供代理节点，也不能保证 WebSocket 一定连通。

## 下载与安装

**[下载 v4.0 DMG · Apple Silicon](https://github.com/st-open/codex-proxy-launcher/releases/download/v4.0/Codex-Proxy-Launcher-4.0-arm64.dmg)**　·　[发行说明与 SHA-256 校验文件](https://github.com/st-open/codex-proxy-launcher/releases/tag/v4.0)

适用于 Apple Silicon Mac，最低部署目标为 macOS 14，在 macOS 26 上验证。打开磁盘映像，将「Codex 代理启动器」拖入 Applications。依赖安装在 `/Applications/ChatGPT.app` 的客户端。

此版本为本机临时签名，未经 Apple 公证。macOS 可能阻止首次打开。也可以按下方说明从源码构建。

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

需要 macOS、Xcode Command Line Tools，以及安装在 `/Applications/ChatGPT.app` 的 ChatGPT 桌面应用。构建环境为 Apple Silicon、macOS 26、Swift 6.3，无第三方包依赖。

```sh
git clone https://github.com/st-open/codex-proxy-launcher.git
cd codex-proxy-launcher
./build.sh
open "build/Codex 代理启动器.app"
```

构建脚本会在本机编译并临时签名。打开后先显示面板，不会自动切换到 ChatGPT。如果想长期使用，可以把生成的应用移入「应用程序」。

### 只想看连接记录？

保持 ChatGPT 运行，在「会话概览」中点击会话标题。可以搜索标题或 ID，查看最近 1、6、24 或 72 小时的事件。没有会话 ID 的握手记录会出现在「全部事件」里。关闭窗口后，点击菜单栏的 **CX** 可重新打开。

### 想指定代理？

1. 启动 FlClash 或其他支持 HTTP 的本机代理。
2. 点击「修改端口」，填写 HTTP 或混合端口，默认是 `7890`。点击「测试端口」并保存。仅支持 SOCKS 的端口不适用。
3. 等当前任务结束，在 ChatGPT 中按 **⌘Q** 完全退出。只关闭窗口可能仍会看到「切换到 Codex」。
4. 在面板点击「通过代理启动 Codex」，发送一条消息，再查看该会话的新事件。

启动器将 `HTTP_PROXY`、`HTTPS_PROXY`、`ALL_PROXY` 设为 `http://127.0.0.1:<端口>`，并用 `NO_PROXY` 跳过本机回环地址。同时传入小写形式。设置作用于新启动的 ChatGPT 进程及继承这些变量的子进程，可能影响 ChatGPT 的其他功能。各组件是否采用这些变量取决于客户端实现。

修改端口后，下次从面板启动时生效。要恢复普通启动，完全退出 ChatGPT，再从原来的应用图标打开即可。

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
| macOS 用户偏好设置 | 保存端口及查看时段 |

面板每 3 秒刷新，内存中最多保留近 72 小时的 12,000 条协议事件。退出后缓存释放，下次启动从仍存在的日志重建。原始日志由 Codex 管理，实际可查时长可能更短。启动器不上传日志，不另存聊天内容。分享截图前请遮挡私人会话标题和 ID。

如果面板没有记录，请先查看「全部事件」并扩大时间范围。客户端升级可能改变数据库文件名、表结构或日志格式。以下自检需要本机已有 Codex 日志，输出事件数量、去重检查结果、匹配标题的事件数及最近事件类型。

```sh
"build/Codex 代理启动器.app/Contents/MacOS/CodexProxyMenu" --check
```

## 许可证

[MIT](LICENSE)
