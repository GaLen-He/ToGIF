param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$dotnet = Split-Path (Get-Command dotnet.exe).Source
$csc = Get-ChildItem "$dotnet\sdk\*\Roslyn\bincore\csc.dll" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (!$csc) { throw 'Please install a .NET SDK with Roslyn.' }
$refs = 'mscorlib','System','System.Core','System.Xaml','System.Xml','System.Drawing','System.Windows.Forms','WPF\WindowsBase','WPF\PresentationCore','WPF\PresentationFramework' | ForEach-Object { "/r:$framework\$_.dll" }
$opts = @('/nologo','/noconfig','/nostdlib','/langversion:latest','/platform:x64','/codepage:65001','/optimize+','/win32manifest:src/app.manifest') + $refs
if (!(Test-Path build)) { New-Item -ItemType Directory build | Out-Null }
if (Test-Path src/Main.xaml) { $opts += @('/resource:src/Main.xaml,Main.xaml','/win32icon:src/ToGIF.ico','/resource:src/ToGIF.ico,ToGIF.ico') }
if ($Test) {
    dotnet $csc.FullName @opts /target:exe /main:Tests /out:build/Tests.exe src/*.cs tests/Tests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    & .\build\Tests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
} else {
    dotnet $csc.FullName @opts /target:winexe /out:ToGIF.exe src/*.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Get-Item -LiteralPath .\ToGIF.exe | Select-Object Name,Length,LastWriteTime
}
