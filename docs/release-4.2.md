## 4.2 · 启动器内检查、安装与回滚

**首次升级需手动下载一次。** 旧版没有更新器。以后打开启动器时默认检查更新，点「立即更新」下载并重启启动器。可在设置中关闭启动检查，或使用「检查更新」。

| 平台 | 首次安装 | 后续升级 |
|---|---|---|
| macOS 14+ Apple Silicon | 下载 DMG，拖入应用程序 | 完整 ZIP |
| Windows x64 Full | 下载 Full.exe，内含运行库 | 优先增量，基准不匹配或补丁失败时改用完整 Full |
| Windows x64 Lite | 下载 Lite.exe，需 .NET 10 Desktop Runtime x64 | 完整 Lite |

启动器仅替换自身，不退出 Codex，不改写聊天数据或代理设置。安装目录需要可写。升级前验证签名清单与包摘要，新程序未能正常启动时尝试回滚。

更新用的 ZIP、delta.gz、update.json、update.sig 无需手动安装。首个补丁以 Windows 4.1.2 Full 为基准，仅用于验证和兼容实现，4.1.2 本身不会主动更新。SHA256SUMS.txt 可用于核对文件。清单签名独立于系统代码签名，Windows 应用未签名，Mac 应用临时签名、未经 Apple 公证。
