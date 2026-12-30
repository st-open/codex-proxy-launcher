## Windows 商店版兼容更新

- 修复直接运行 WindowsApps 内的 Codex.exe 导致的「拒绝访问」。通过 Windows 注册入口请求启动，不修改应用目录权限。
- 端口设置支持普通桌面版与 Microsoft Store 版。商店版经确认后向启动参数传入本机代理，并为 Codex 后台创建专用 .env。此文件在退出后保留，也影响同一 CODEX_HOME 的 CLI 和继承变量的子进程。不会修改 Windows 系统代理。
- 已有自定义 .env 时不覆盖。若要取消，请点击「移除商店代理」再完全重启 Codex。若系统启动接口报错，自动撤销本次配置变更。
- 自动测试覆盖真实 Windows Codex CLI 对模拟代理的 CONNECT 请求、模拟启动失败和恢复。尚未在登录的商店桌面端做端到端验证。请在 FlClash 连接面板核实流量。

**Full** 含运行库，**Lite** 需要 .NET 10 Desktop Runtime x64。两个 Windows 文件均未签名。Mac DMG 保持 4.1，未经 Apple 公证。可用 SHA256SUMS.txt 核对文件。
