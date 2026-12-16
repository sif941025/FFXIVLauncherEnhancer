param(
    [Parameter(Mandatory = $true)]
    [string]$ApplicationPath
)

$targetPath = [System.IO.Path]::GetFullPath($ApplicationPath)
$runningPrograms = Get-CimInstance -ClassName Win32_Process -Filter "Name='FFXIVLauncherEnhancer.exe'" -ErrorAction SilentlyContinue

foreach ($entry in $runningPrograms) {
    if ([string]::IsNullOrWhiteSpace($entry.ExecutablePath)) {
        continue
    }

    try {
        $processPath = [System.IO.Path]::GetFullPath($entry.ExecutablePath)
    }
    catch {
        continue
    }

    if (-not [string]::Equals(
        $processPath,
        $targetPath,
        [System.StringComparison]::OrdinalIgnoreCase
    )) {
        continue
    }

    try {
        $process = Get-Process -Id $entry.ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $process) {
            continue
        }

        if ($process.MainWindowHandle -ne 0) {
            [void]$process.CloseMainWindow()
        }

        if (-not $process.WaitForExit(10000)) {
            $process.Kill()
            $process.WaitForExit()
        }
    }
    catch {
        # Keep uninstall moving if the process exited while it was being closed.
    }
}
