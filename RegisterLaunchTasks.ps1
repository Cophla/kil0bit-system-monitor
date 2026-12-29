param(
    [Parameter(Mandatory)]
    [string] $InstallDirectory,
    [string] $TaskName = 'Kil0bit System Monitor',
    [switch] $Disable
)

$ErrorActionPreference = 'Stop'
$taskNames = $TaskName, "$TaskName Startup"

function Remove-LaunchTasks {
    Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -In $taskNames |
        Unregister-ScheduledTask -Confirm:$false
}

if ($Disable) {
    Remove-LaunchTasks
    return
}

$executable = Join-Path $InstallDirectory 'Kil0bitSystemMonitor.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "The monitor executable is missing from $InstallDirectory."
}

$account = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
$action = New-ScheduledTaskAction -Execute $executable -WorkingDirectory $InstallDirectory

try {
    Register-ScheduledTask -TaskPath '\' -TaskName $TaskName -Action $action -Principal $principal -Settings $settings -Force | Out-Null
    $startupAction = New-ScheduledTaskAction -Execute $executable -WorkingDirectory $InstallDirectory -Argument '--startup'
    Register-ScheduledTask -TaskPath '\' -TaskName "$TaskName Startup" -Action $startupAction -Principal $principal -Settings $settings -Force | Out-Null
} catch {
    Remove-LaunchTasks
    throw
}
