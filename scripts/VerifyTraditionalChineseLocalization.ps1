$ErrorActionPreference = "Stop"

$localizationPath = "src/FFXIVLauncherEnhancer/Services/LocalizationService.cs"
$localization = Get-Content $localizationPath -Raw -Encoding UTF8
$mapMatch = [regex]::Match(
    $localization,
    '(?ms)Dictionary<string,\s*string>\s+TraditionalChineseText\s*=\s*CreateMap\((.*?)^\s*\);'
)
if (-not $mapMatch.Success) {
    throw "Could not locate the TraditionalChineseText localization map."
}

$translations = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$tuplePattern = '\("((?:\\.|[^"\\])*)"\s*,\s*"((?:\\.|[^"\\])*)"\)'
foreach ($match in [regex]::Matches($mapMatch.Groups[1].Value, $tuplePattern)) {
    $jsonKey = '"' + $match.Groups[1].Value + '"'
    try {
        $key = ConvertFrom-Json -InputObject $jsonKey
    }
    catch {
        throw "Could not decode a Traditional Chinese localization key: $jsonKey"
    }

    if (-not $translations.Add([string]$key)) {
        throw "Duplicate Traditional Chinese localization key: $key"
    }
}

if ($translations.Count -lt 800) {
    throw "Traditional Chinese localization map unexpectedly contains only $($translations.Count) entries."
}

$xamlFiles = @(
    "src/FFXIVLauncherEnhancer/LauncherSettingsWindow.xaml",
    "src/FFXIVLauncherEnhancer/MainWindow.xaml",
    "src/FFXIVLauncherEnhancer/FontManagerWindow.xaml",
    "src/FFXIVLauncherEnhancer/ResourceManagerWindow.xaml",
    "src/FFXIVLauncherEnhancer/TexToolsModManagerWindow.xaml",
    "src/FFXIVLauncherEnhancer/DalamudProfileManagementWindow.xaml",
    "src/FFXIVLauncherEnhancer/AddOtpAccountDialog.xaml",
    "src/FFXIVLauncherEnhancer/SelectableErrorDialog.xaml",
    "src/FFXIVLauncherEnhancer/UpdateAvailableDialog.xaml",
    "src/FFXIVLauncherEnhancer/CharacterSyncWindow.xaml"
)

$languageNames = @("Deutsch", "Français", "English", "日本語", "繁體中文")
$missingXaml = [System.Collections.Generic.List[string]]::new()
$attributePattern = '(?:Text|Content|Header|Title|ToolTip|Watermark|Description)="([^"]+)"'

foreach ($file in $xamlFiles) {
    $xaml = Get-Content $file -Raw -Encoding UTF8
    foreach ($match in [regex]::Matches($xaml, $attributePattern)) {
        $value = [System.Net.WebUtility]::HtmlDecode($match.Groups[1].Value).Trim()
        if ([string]::IsNullOrWhiteSpace($value)) { continue }
        if ($value.StartsWith("{") -or $value.StartsWith("#") -or $value.StartsWith("http")) { continue }
        if ($value.StartsWith("otpauth-migration://")) { continue }
        if ($languageNames -contains $value) { continue }
        if ($value -notmatch '[A-Za-z]{2}') { continue }
        if (-not $translations.Contains($value)) {
            $missingXaml.Add("$file :: $value")
        }
    }
}

if ($missingXaml.Count -gt 0) {
    $details = $missingXaml -join [Environment]::NewLine
    throw "Visible XAML text is missing Traditional Chinese translations: $details"
}

$sourceFiles = @(
    "src/FFXIVLauncherEnhancer/LauncherSettingsWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/MainWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/FontManagerWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/ResourceManagerWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/TexToolsModManagerWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/DalamudProfileManagementWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/AddOtpAccountDialog.xaml.cs",
    "src/FFXIVLauncherEnhancer/CharacterSyncWindow.xaml.cs",
    "src/FFXIVLauncherEnhancer/Services/LauncherUiAutomationService.cs",
    "src/FFXIVLauncherEnhancer/Services/GameSessionTracker.cs",
    "src/FFXIVLauncherEnhancer/Services/DalamudInjectionService.cs",
    "src/FFXIVLauncherEnhancer/Services/TexToolsModImportService.cs"
)

$callPattern = '(?:LocalizationService\.(?:Translate|Format)|(?<![A-Za-z])(?:L|F))\s*\(\s*"((?:\\.|[^"\\])*)"'
$missingCode = [System.Collections.Generic.List[string]]::new()
foreach ($file in $sourceFiles) {
    $source = Get-Content $file -Raw -Encoding UTF8
    foreach ($match in [regex]::Matches($source, $callPattern)) {
        $jsonKey = '"' + $match.Groups[1].Value + '"'
        try {
            $key = ConvertFrom-Json -InputObject $jsonKey
        }
        catch {
            throw "Could not decode a localization call in ${file}: $jsonKey"
        }

        if (-not $translations.Contains([string]$key)) {
            $missingCode.Add("$file :: $key")
        }
    }
}

if ($missingCode.Count -gt 0) {
    $details = $missingCode -join [Environment]::NewLine
    throw "Code-behind localization calls are missing Traditional Chinese translations: $details"
}

# Regression guard for the original bug: the localization walker must traverse
# logical/items content (including unselected TabItems) and ListView GridView headers.
if (-not $localization.Contains("LogicalTreeHelper.GetChildren(element)") -or
    -not $localization.Contains("itemsControl.Items") -or
    -not $localization.Contains("GridViewColumn.HeaderProperty") -or
    -not $localization.Contains("DataGridColumn.HeaderProperty")) {
    throw "Localization traversal no longer covers lazy tab content and list/grid column headers."
}

$settingsCode = Get-Content "src/FFXIVLauncherEnhancer/LauncherSettingsWindow.xaml.cs" -Raw -Encoding UTF8
foreach ($required in @(
    "ThemeComboBox.SelectedValuePath = nameof(ThemeOption.Value);",
    "LocalizationService.Translate(value, SelectedLanguage)",
    "ThemeComboBox.SelectedValue = selectedTheme;"
)) {
    if (-not $settingsCode.Contains($required)) {
        throw "Theme selector localization regression: missing $required"
    }
}
if ($settingsCode.Contains("ThemeComboBox.DisplayMemberPath")) {
    throw "Theme selector must use its explicit item template instead of relying on DisplayMemberPath."
}
$settingsXaml = Get-Content "src/FFXIVLauncherEnhancer/LauncherSettingsWindow.xaml" -Raw -Encoding UTF8
foreach ($required in @(
    '<ComboBox.ItemTemplate>',
    '<TextBlock Text="{Binding DisplayName}"',
    'TextTrimming="CharacterEllipsis"'
)) {
    if (-not $settingsXaml.Contains($required)) {
        throw "Theme selector localization regression: explicit DisplayName item template is missing $required"
    }
}

Write-Host "Traditional Chinese localization checks passed: $($translations.Count) unique keys; $($xamlFiles.Count) XAML files; $($sourceFiles.Count) code files."
