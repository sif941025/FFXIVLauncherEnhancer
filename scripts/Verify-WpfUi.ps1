$ErrorActionPreference = "Stop"

$appPath = "src/FFXIVLauncherEnhancer/App.xaml"
$stylesPath = "src/FFXIVLauncherEnhancer/Styles/ThemeControlStyles.xaml"
$themePath = "src/FFXIVLauncherEnhancer/Services/ThemeService.cs"
$localizationPath = "src/FFXIVLauncherEnhancer/Services/LocalizationService.cs"

$app = Get-Content $appPath -Raw
$styles = Get-Content $stylesPath -Raw
$theme = Get-Content $themePath -Raw
$localization = Get-Content $localizationPath -Raw

if (-not $app.Contains('Styles/ThemeControlStyles.xaml')) {
    throw "ThemeControlStyles.xaml must be merged into App.xaml."
}

foreach ($required in @(
    'TargetType="{x:Type TextBox}"',
    'TargetType="{x:Type PasswordBox}"',
    'TargetType="{x:Type ComboBox}"',
    'TargetType="{x:Type ComboBoxItem}"',
    'TargetType="{x:Type TabControl}"',
    'TargetType="{x:Type TabItem}"',
    'TargetType="{x:Type ListBox}"',
    'TargetType="{x:Type ListView}"',
    'TargetType="{x:Type GridViewColumnHeader}"',
    'TargetType="{x:Type DataGrid}"',
    'TargetType="{x:Type DataGridColumnHeader}"',
    'TargetType="{x:Type DataGridRow}"',
    'TargetType="{x:Type DataGridCell}"',
    'TargetType="{x:Type CheckBox}"',
    'TargetType="{x:Type RadioButton}"',
    'TargetType="{x:Type GroupBox}"',
    'TargetType="{x:Type Label}"',
    'TargetType="{x:Type ToolTip}"'
)) {
    if (-not $styles.Contains($required)) {
        throw "The shared WPF theme is missing a required control style: $required"
    }
}

if (-not $styles.Contains('TextElement.Foreground')) {
    throw "ToolTip content must explicitly inherit a theme-aware TextElement foreground."
}

$definedBrushes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($match in [regex]::Matches($app, 'x:Key="ThemeBrush_([A-Fa-f0-9]+)"')) {
    [void]$definedBrushes.Add($match.Groups[1].Value)
}

$usedBrushes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
Get-ChildItem "src/FFXIVLauncherEnhancer" -Recurse -Filter "*.xaml" | ForEach-Object {
    $xaml = Get-Content $_.FullName -Raw
    foreach ($match in [regex]::Matches($xaml, 'ThemeBrush_([A-Fa-f0-9]+)')) {
        [void]$usedBrushes.Add($match.Groups[1].Value)
    }
}

$missingBrushes = @($usedBrushes | Where-Object { -not $definedBrushes.Contains($_) })
if ($missingBrushes.Count -gt 0) {
    throw "XAML uses undefined ThemeBrush resources: $($missingBrushes -join ', ')"
}

foreach ($hex in @("29334A", "512D38", "A34B5C", "D1D5DB")) {
    if (-not $theme.Contains(('["#' + $hex + '"]'))) {
        throw "The Light palette is missing the color mapping for #$hex."
    }
}

foreach ($required in @(
    "HeaderedContentControl.HeaderProperty",
    "ContentControl.ContentProperty",
    "FrameworkElement.ToolTipProperty",
    "DataGridColumnHeaders",
    "GridViewColumnHeaders",
    "ApplyObjectText"
)) {
    if (-not $localization.Contains($required)) {
        throw "UI localization is missing support for: $required"
    }
}

foreach ($required in @(
    '("Choose one",',
    '("Choose any",',
    '("Installed Mods",',
    '("Import Mod",'
)) {
    if (-not $localization.Contains($required)) {
        throw "Required Mod Manager localization entry is missing: $required"
    }
}

Write-Host "WPF UI audit passed: $($definedBrushes.Count) ThemeBrush resources defined; $($usedBrushes.Count) used; no missing resources."
Write-Host "Shared control styles, Light palette, ToolTip foreground and UI localization checks passed."
