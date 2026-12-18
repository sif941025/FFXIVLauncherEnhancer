param(
    [Parameter(Mandatory = $true)]
    [string]$ApplicationPath
)

$ErrorActionPreference = 'Stop'

try {
    $targetPath = [System.IO.Path]::GetFullPath($ApplicationPath)
    $runningPrograms = @(Get-CimInstance -ClassName Win32_Process -Filter "Name='FFXIVLauncherEnhancer.exe'" -ErrorAction Stop)

    foreach ($entry in $runningPrograms) {
        if ([string]::IsNullOrWhiteSpace($entry.ExecutablePath)) {
            # Never guess based on process name alone: Stable and Beta share an
            # executable name but must not close each other.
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

        $process = Get-Process -Id $entry.ProcessId -ErrorAction SilentlyContinue
        if ($null -eq $process) {
            continue
        }

        try {
            if ($process.MainWindowHandle -ne 0) {
                [void]$process.CloseMainWindow()
            }

            if (-not $process.WaitForExit(8000)) {
                try {
                    $process.Kill()
                }
                catch [System.ComponentModel.Win32Exception] {
                    if ($_.Exception.NativeErrorCode -eq 5) {
                        # The running app is elevated while Setup is not. Inno
                        # will relaunch this helper with the UAC 'runas' verb.
                        exit 10
                    }
                    throw
                }

                if (-not $process.WaitForExit(10000)) {
                    throw "The Beta application process $($entry.ProcessId) could not be stopped."
                }
            }
        }
        finally {
            $process.Dispose()
        }
    }

    # Verify the exact Beta executable is no longer running before Setup tries
    # to replace it. Do not affect a Stable copy in another directory.
    $remaining = @(
        Get-CimInstance -ClassName Win32_Process -Filter "Name='FFXIVLauncherEnhancer.exe'" -ErrorAction Stop |
        Where-Object {
            -not [string]::IsNullOrWhiteSpace($_.ExecutablePath) -and
            [string]::Equals(
                [System.IO.Path]::GetFullPath($_.ExecutablePath),
                $targetPath,
                [System.StringComparison]::OrdinalIgnoreCase
            )
        }
    )

    if ($remaining.Count -gt 0) {
        exit 10
    }

    exit 0
}
catch {
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 20
}
