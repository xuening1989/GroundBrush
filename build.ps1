#Requires -Version 7.3
[CmdletBinding()]
param([switch]$Test, [switch]$Package)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = $OutputEncoding = [Text.UTF8Encoding]::new($false)
$vs = Join-Path ([Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) 'Microsoft Visual Studio'
$csc = Join-Path $vs '2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) {
    $vswhere = Join-Path $vs 'Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $csc = & $vswhere -latest -products '*' -find 'MSBuild\Current\Bin\Roslyn\csc.exe' | Select-Object -First 1
    } else { $csc = $null }
}
if (-not $csc) { throw '请安装含 Roslyn C# 编译器的 Visual Studio Build Tools。' }
$flags = @('/nologo','/platform:x64','/optimize+','/codepage:65001','/deterministic+','/langversion:latest',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll')
$presets = @('pcd2pgm - 手持室内.yaml','pcd2pgm - 手持室外.yaml')
$resources = @('/resource:config\vehicle.yaml,Vehicle.yaml',"/resource:config\$($presets[0]),Indoor.yaml","/resource:config\$($presets[1]),Outdoor.yaml")
foreach ($name in @('viewer.html','style.css','gl.js','logic.js','actions.js')) {
    $resources += "/resource:src\viewer\$name,Viewer.$name"
}
$folders = @('map','roi','output','html','terrain')
$dir = $null
Push-Location -LiteralPath $PSScriptRoot
try {
    $bin = Join-Path $PSScriptRoot 'GroundBrush.exe'
    if ($Test) {
        # EXE 所在目录决定地图及 ROI 的写入位置，测试全程与用户数据隔离。
        $tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName.TrimEnd('\')
        $dir = [IO.Directory]::CreateTempSubdirectory('GroundBrush-tests-').FullName
        $bin = Join-Path $dir 'GroundBrush.exe'
    }
    & $csc @flags @resources /target:winexe "/out:$bin" /win32manifest:src\app.manifest src\*.cs
    if ($LASTEXITCODE) { throw 'GroundBrush 编译失败' }
    if ($Test) {
        $null = New-Item -ItemType Directory -Path (Join-Path $dir 'map')
        & $csc @flags /target:exe "/out:$dir\GroundBrush.Tests.exe" "/r:$bin" tests\*.cs
        if ($LASTEXITCODE) { throw '测试编译失败' }
        Set-Location -LiteralPath $dir
        & .\GroundBrush.Tests.exe
        if ($LASTEXITCODE) { throw '测试失败' }
        Set-Location -LiteralPath $PSScriptRoot
    }
    if ($Package) {
        # 只收录指定文件。绝不将已有的地图、点云、蒙版或导出页面打进安装包。
        $dest = Join-Path $PSScriptRoot 'dist'
        [void][IO.Directory]::CreateDirectory($dest)
        $path = Join-Path $dest 'GroundBrush-Windows-x64.zip'
        $temp = "$path.$([guid]::NewGuid().ToString('N')).tmp"
        try {
            $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
            try {
                $files = [ordered]@{'GroundBrush.exe'=$bin; 'README.md'='README.md'; 'README.zh_CN.md'='README.zh_CN.md'
                    'LICENSE'='LICENSE'; 'docs/preview.png'='docs/preview.png'}
                foreach ($preset in $presets) { $files["config/$preset"] = "config\$preset" }
                foreach ($key in $files.Keys) {
                    $item = Get-Item -LiteralPath $files[$key]
                    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$item.FullName,$key)
                }
                foreach ($name in $folders) { [void]$zip.CreateEntry("$name/") }
            } finally { $zip.Dispose() }
            [IO.File]::Move($temp,$path,$true)
            Write-Output "已打包 $path"
        } finally {
            if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
        }
    }
    if (-not $Test) {
        foreach ($name in $folders) { [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot $name)) }
        Write-Output "已生成 $bin"
    }
} finally {
    Pop-Location
    if ($dir) {
        $target = Get-Item -LiteralPath $dir -Force
        if ($target.FullName -ne $dir -or $target.Parent.FullName -ne $tempRoot -or
            $target.Name -notlike 'GroundBrush-tests-*' -or ($target.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "临时目录路径异常，未执行清理 $dir"
        }
        Remove-Item -LiteralPath $target.FullName -Recurse -Force
    }
}
