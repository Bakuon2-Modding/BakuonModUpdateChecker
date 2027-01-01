# BakuonModUpdateChecker の配布ファイルを作る (GitHub には何も送らない)。
#   .\release\make_release.ps1
# release\out\v版番号 に BakuonModUpdateChecker.zip ができる。
# GitHub で同じ名前のタグのリリースを作り、この zip を添付する。
# 版番号は Plugin\Core.cs の VERSION。配布のたびに上げること (上げないと更新が届かない)。
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$m = [regex]::Match([IO.File]::ReadAllText("$root\Plugin\Core.cs"), 'VERSION = "(\d+\.\d+\.\d+)"')
if (-not $m.Success) { throw 'Core.cs から版番号を読めません' }
$version = $m.Groups[1].Value
$out = "$PSScriptRoot\out\v$version"
$build = "$PSScriptRoot\out\build"
New-Item -ItemType Directory -Force $out | Out-Null

foreach ($p in 'Loader\BakuonModUpdateChecker.Loader', 'Plugin\BakuonModUpdateChecker') {
    # デバッグ情報は付けない (PC のフォルダ名が DLL に入るため)
    dotnet build "$root\$p.csproj" -t:Rebuild -p:DebugType=none -o "$build\$(Split-Path $p)" -v:q -nologo
    if ($LASTEXITCODE -ne 0) { throw "ビルドに失敗しました: $p" }
}
$files = @{
    'BepInEx/patchers/BakuonModUpdateChecker.Loader.dll' = "$build\Loader\BakuonModUpdateChecker.Loader.dll"
    'BepInEx/plugins/BakuonModUpdateChecker.dll'         = "$build\Plugin\BakuonModUpdateChecker.dll"
}
Add-Type -AssemblyName System.IO.Compression
$zipPath = "$out\BakuonModUpdateChecker.zip"
$fs = [IO.File]::Create($zipPath)
try {
    $zip = New-Object IO.Compression.ZipArchive $fs, ([IO.Compression.ZipArchiveMode]::Create)
    foreach ($name in $files.Keys) {
        $bytes = [IO.File]::ReadAllBytes($files[$name])
        $latin = [Text.Encoding]::GetEncoding(28591)
        foreach ($enc in [Text.Encoding]::UTF8, [Text.Encoding]::Unicode) {
            foreach ($word in $root, $env:USERPROFILE) {
                if ($latin.GetString($bytes).IndexOf($latin.GetString($enc.GetBytes($word)), [StringComparison]::OrdinalIgnoreCase) -ge 0) { throw "$name に PC のフォルダ名が入っています" }
            }
        }
        $s = $zip.CreateEntry($name).Open()
        $s.Write($bytes, 0, $bytes.Length)
        $s.Dispose()
    }
    $zip.Dispose()
} finally { $fs.Dispose() }
"できました: $zipPath"
"リリースのタグ: v$version"
