## Windows x64 两种打包方式，功能一致

- **Full.exe** 含 .NET 10 桌面运行时，单文件压缩。首次使用或不确定运行环境时选它。
- **Lite.exe** 体积更小，需要 [Microsoft .NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)。已安装该运行时的电脑选它。仅安装普通 .NET Runtime 或 ASP.NET Core Runtime 不够。

只需下载其中一个 EXE。两版共用本机设置。Windows 程序未进行 Authenticode 签名。自动测试使用模拟数据，未覆盖真实账号或 VPN。

## macOS 保持 4.1

DMG 沿用 v4.1 原文件。已安装该版本的用户无需更新。支持 Apple Silicon、macOS 14 及以上，无需另装 Swift 或 .NET 运行库。应用为临时签名，未经 Apple 公证。

可用 SHA256SUMS.txt 核对下载文件。
