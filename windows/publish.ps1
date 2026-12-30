param(
    [Parameter(Mandatory)][ValidateSet("Full","Lite")][string]$Edition,
    [switch]$Test
)
$ErrorActionPreference = "Stop"
$full = ($Edition -eq "Full").ToString().ToLowerInvariant()
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "build/windows/$Edition"
$version = ([xml](Get-Content -Raw "$PSScriptRoot/CodexProxyLauncher.csproj")).Project.PropertyGroup.Version -replace "\.0$", ""
$name = "Codex-Proxy-Launcher-$version-win-x64-$Edition.exe"
dotnet publish "$PSScriptRoot/CodexProxyLauncher.csproj" -c Release -r win-x64 --self-contained $full `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    "-p:EnableCompressionInSingleFile=$full" -p:DebugType=None -o "$out/publish"
if ($LASTEXITCODE -ne 0) { throw "Publish failed: $Edition" }
$exe = Join-Path $out $name
Copy-Item "$out/publish/CodexProxyLauncher.exe" $exe -Force
if ($Test) {
    if (!$IsWindows) { throw "Run the packaged tests on Windows with PowerShell 7." }
    if ($Edition -eq 'Lite' -and !(dotnet --list-runtimes | Select-String '^Microsoft.WindowsDesktop.App 10\.')) {
        throw 'Missing .NET 10 Desktop Runtime (x64)'
    }
    $env:TEST_EDITION = $Edition
    $process = Start-Process -FilePath $exe -WorkingDirectory $out -ArgumentList "--self-test" -Wait -PassThru
    if ($process.ExitCode -ne 0) {
        if (Test-Path "$out/self-test-error.txt") { Get-Content "$out/self-test-error.txt" }
        throw "Packaged tests failed: $Edition ($($process.ExitCode))"
    }
    Write-Host "$Edition passed. Size: $((Get-Item $exe).Length) bytes"
}
Get-FileHash $exe -Algorithm SHA256
