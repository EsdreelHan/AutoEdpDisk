<#
.SYNOPSIS
    安装 AutoEdpDisk 到开机自启动。
.DESCRIPTION
    将 AutoEdpDisk 添加到 Windows 开机自启动（当前用户）。
    复制脚本到用户目录并创建启动项。
#>

$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$installDir = "$env:USERPROFILE\AutoEdpDisk"
$psScript = "$srcDir\AutoEdpDisk.ps1"
$batScript = "$srcDir\AutoEdpDisk.cmd"

# 创建安装目录
if (-not (Test-Path $installDir)) {
    New-Item -ItemType Directory -Path $installDir -Force | Out-Null
}

# 复制脚本
Copy-Item -Path $psScript -Destination "$installDir\AutoEdpDisk.ps1" -Force
Copy-Item -Path $batScript -Destination "$installDir\AutoEdpDisk.cmd" -Force
Write-Host "脚本已复制到: $installDir"

# 创建启动快捷方式
$startupPath = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\AutoEdpDisk.lnk"
$wshell = New-Object -ComObject WScript.Shell
$shortcut = $wshell.CreateShortcut($startupPath)
$shortcut.TargetPath = "$installDir\AutoEdpDisk.cmd"
$shortcut.WorkingDirectory = $installDir
$shortcut.Description = "加密U盘自动登录工具 - 插入U盘后自动输入密码"
$shortcut.Save()

Write-Host "开机自启动已添加: $startupPath"
Write-Host ""
Write-Host "=== 安装完成 ==="
Write-Host "下次开机时将自动运行。"
Write-Host "也可手动运行: $installDir\AutoEdpDisk.cmd"
