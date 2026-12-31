## Windows 商店版识别修复

- 修复 OpenAI.Codex 在开始菜单显示为 ChatGPT 时提示“未找到 Codex 桌面端”的问题。优先通过注册的 App 入口启动，跳过共用可执行文件的 Skydive。
- 保留旧版 Codex 入口支持。商店版请将自定义程序路径留空，无需修改 WindowsApps 权限。
- 4.1.2 用户请手动下载 Full（含运行库）或 Lite（需要 .NET 10 Desktop Runtime x64）。4.2 用户可使用内置更新。macOS 功能不变。
