param(
    [Parameter(Mandatory)]
    [string] $InstallDirectory,
    [string] $TaskName = 'Kil0bit System Monitor'
)

$ErrorActionPreference = 'Stop'
$executable = Join-Path $InstallDirectory 'Kil0bitSystemMonitor.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw "The monitor executable is missing from $InstallDirectory."
}

$account = [Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero)
$action = New-ScheduledTaskAction -Execute $executable -WorkingDirectory $InstallDirectory

Register-ScheduledTask -TaskName $TaskName -Action $action -Principal $principal -Settings $settings -Force | Out-Null
try {
    $startupAction = New-ScheduledTaskAction -Execute $executable -WorkingDirectory $InstallDirectory -Argument '--startup'
    Register-ScheduledTask -TaskName "$TaskName Startup" -Action $startupAction -Principal $principal -Settings $settings -Force | Out-Null
} catch {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false -ErrorAction SilentlyContinue
    throw
}
