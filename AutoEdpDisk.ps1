<#
.SYNOPSIS
    自动检测加密U盘，自动启动 EdpEDisk.exe 并输入密码登录。
.DESCRIPTION
    实时监视 USB 插入事件，当检测到包含 EdpEDisk.exe 的盘符时自动启动，
    等待登录窗口弹出后自动输入密码并点击登录。
.NOTES
    密码可在脚本顶部的 $PASSWORD 变量中修改。
#>

# ====== 配置区（按需修改）======
$PASSWORD     = 'Sgcc1234{+}'         # 登录密码（{+} = +号）
$EXE_NAME     = 'EdpEDisk.exe'        # 主程序文件名
$WINDOW_TITLE = '国家电网移动存储介质管理系统-安全盘'   # 登录窗口标题
# ==============================

$LOG_FILE = "$env:TEMP\AutoEdpDisk.log"

function Write-Log {
    param([string]$Message)
    $time = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    "$time $Message" | Out-File -FilePath $LOG_FILE -Encoding UTF8 -Append
    Write-Host "$time $Message"
}

function Invoke-AutoLogin {
    param([string]$Title, [string]$Pwd)
    $wshell = New-Object -ComObject wscript.shell
    for ($i = 0; $i -lt 60; $i++) {
        if ($wshell.AppActivate($Title)) {
            Write-Log "登录窗口已激活"
            Start-Sleep -Milliseconds 800
            $wshell.SendKeys('{DELETE}')
            Start-Sleep -Milliseconds 200
            $wshell.SendKeys($Pwd)
            Write-Log "密码已发送"
            Start-Sleep -Milliseconds 800
            $wshell.SendKeys('{ENTER}')
            Write-Log "登录指令已发送"
            return $true
        }
        Start-Sleep -Milliseconds 500
    }
    Write-Log "未找到登录窗口：$Title"
    return $false
}

Write-Log '=== AutoEdpDisk 启动 ==='

# 记录已处理过的盘符，避免重复启动
$processed = @{}

Write-Log '开始监视USB插入...'
while ($true) {
    try {
        $drives = Get-WmiObject Win32_LogicalDisk -Filter "DriveType=2" -ErrorAction Stop
    } catch {
        Write-Log "获取驱动器列表失败: $_"
        Start-Sleep -Seconds 5
        continue
    }

    $currentDriveLetters = @{}

    foreach ($d in $drives) {
        $driveLetter = $d.DeviceID.TrimEnd('\')
        $currentDriveLetters[$driveLetter] = $true
        $exePath = $driveLetter + '\' + $EXE_NAME

        if ($processed.ContainsKey($driveLetter)) {
            # 已处理过，跳过
            continue
        }

        if (Test-Path $exePath) {
            Write-Log "发现加密U盘: $driveLetter"
            Write-Log "启动: $exePath"
            try {
                Start-Process -FilePath $exePath -ErrorAction Stop
                $processed[$driveLetter] = $true
                Start-Sleep -Seconds 3
                Invoke-AutoLogin -Title $WINDOW_TITLE -Pwd $PASSWORD
            } catch {
                Write-Log "启动失败: $_"
            }
        } else {
            # U盘存在但没有 EdpEDisk.exe，也标记以防反复扫描
            $processed[$driveLetter] = $true
        }
    }

    # 清理已拔出的U盘记录
    $toRemove = @()
    foreach ($key in $processed.Keys) {
        if (-not $currentDriveLetters.ContainsKey($key)) {
            $toRemove += $key
        }
    }
    foreach ($key in $toRemove) {
        $processed.Remove($key)
        Write-Log "U盘已拔出: $key"
    }

    Start-Sleep -Seconds 3
}
