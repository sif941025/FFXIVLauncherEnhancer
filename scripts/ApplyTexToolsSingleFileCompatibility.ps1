$ErrorActionPreference = 'Stop'

$frameworkRoot = [System.IO.Path]::GetFullPath(
    (Join-Path $PSScriptRoot '..\external\xivModdingFramework\xivModdingFramework')
)

if (-not (Test-Path -LiteralPath $frameworkRoot -PathType Container)) {
    throw "The pinned TexTools framework source was not checked out: $frameworkRoot"
}

$legacyExpression = 'System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetEntryAssembly().Location)'
$replacementExpression = 'AppDomain.CurrentDomain.BaseDirectory'

$targets = @(
    @{ RelativePath = 'Cache/XivCache.cs'; ExpectedOccurrences = 3 },
    @{ RelativePath = 'Cache/ConsoleConfig.cs'; ExpectedOccurrences = 2 },
    @{ RelativePath = 'Models/FileTypes/Sklb.cs'; ExpectedOccurrences = 5 },
    @{ RelativePath = 'Models/FileTypes/PDB.cs'; ExpectedOccurrences = 2 },
    @{ RelativePath = 'Models/FileTypes/Mdl.cs'; ExpectedOccurrences = 4 },
    @{ RelativePath = 'Textures/FileTypes/DDS.cs'; ExpectedOccurrences = 1 }
)

$totalReplaced = 0

foreach ($target in $targets) {
    $filePath = Join-Path $frameworkRoot $target.RelativePath
    if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
        throw "Expected TexTools source file is missing: $filePath"
    }

    $source = [System.IO.File]::ReadAllText($filePath)
    $legacyCount = ([regex]::Matches(
        $source,
        [regex]::Escape($legacyExpression)
    )).Count

    if ($legacyCount -eq $target.ExpectedOccurrences) {
        $source = $source.Replace($legacyExpression, $replacementExpression)
        [System.IO.File]::WriteAllText(
            $filePath,
            $source,
            [System.Text.UTF8Encoding]::new($false)
        )
        $totalReplaced += $legacyCount
        Write-Host "Patched $($target.RelativePath): $legacyCount single-file path lookup(s)."
    }
    elseif ($legacyCount -eq 0 -and $source.Contains($replacementExpression)) {
        Write-Host "Already patched: $($target.RelativePath)."
    }
    else {
        throw "Unexpected TexTools source layout in $($target.RelativePath). Expected $($target.ExpectedOccurrences) legacy path lookup(s), found $legacyCount. Review the pinned framework before building."
    }
}

if ($totalReplaced -ne 17) {
    # Zero is valid when this script is run again in the same working tree.
    if ($totalReplaced -ne 0) {
        throw "TexTools single-file compatibility patch count mismatch. Expected 17 replacements, performed $totalReplaced."
    }
}

$remaining = @()
foreach ($target in $targets) {
    $filePath = Join-Path $frameworkRoot $target.RelativePath
    $source = [System.IO.File]::ReadAllText($filePath)
    if ($source.Contains($legacyExpression)) {
        $remaining += $target.RelativePath
    }
}

if ($remaining.Count -gt 0) {
    throw "Single-file-incompatible entry-assembly path lookups remain in: $($remaining -join ', ')"
}

Write-Host "TexTools single-file compatibility patch complete. AppDomain.CurrentDomain.BaseDirectory is used instead of Assembly.GetEntryAssembly().Location."
