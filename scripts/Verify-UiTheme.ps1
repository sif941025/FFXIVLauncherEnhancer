$ErrorActionPreference = "Stop"

$appPath = "src/FFXIVLauncherEnhancer/App.xaml"
$stylesPath = "src/FFXIVLauncherEnhancer/Styles/ControlStyles.xaml"
$themePath = "src/FFXIVLauncherEnhancer/Services/ThemeService.cs"
$localizationPath = "src/FFXIVLauncherEnhancer/Services/LocalizationService.cs"

$app = Get-Content $appPath -Raw
$styles = Get-Content $stylesPath -Raw
$theme = Get-Content $themePath -Raw
$localization = Get-Content $localizationPath -Raw

foreach ($required in @("Styles/RefinedButtonStyles.xaml", "Styles/ControlStyles.xaml")) {
    if (-not $app.Contains($required)) {
        throw "Application resources do not merge the shared UI dictionary: $required"
    }
}

foreach ($required in @(
    "BaseWindowStyle",
    "BaseTextBlockStyle",
    "BaseTextBoxStyle",
    "BasePasswordBoxStyle",
    "BaseComboBoxStyle",
    "BaseComboBoxItemStyle",
    "BaseCheckBoxStyle",
    "BaseRadioButtonStyle",
    "BaseListBoxStyle",
    "BaseListBoxItemStyle",
    "BaseListViewStyle",
    "BaseDataGridStyle",
    "BaseDataGridRowStyle",
    "BaseDataGridCellStyle",
    "BaseDataGridColumnHeaderStyle",
    "BaseTabControlStyle",
    "BaseTabItemStyle",
    "BaseToolTipStyle"
)) {
    if (-not $styles.Contains(('x:Key="' + $required + '"'))) {
        throw "The shared UI theme is missing required style: $required"
    }
}

foreach ($required in @(
    '<Style TargetType="{x:Type TextBlock}" BasedOn="{StaticResource BaseTextBlockStyle}"/>',
    '<Style TargetType="{x:Type TextBox}" BasedOn="{StaticResource BaseTextBoxStyle}"/>',
    '<Style TargetType="{x:Type ComboBox}" BasedOn="{StaticResource BaseComboBoxStyle}"/>',
    '<Style TargetType="{x:Type DataGrid}" BasedOn="{StaticResource BaseDataGridStyle}"/>',
    '<Style TargetType="{x:Type ToolTip}" BasedOn="{StaticResource BaseToolTipStyle}"/>'
)) {
    if (-not $styles.Contains($required)) {
        throw "The application-wide implicit control style is missing: $required"
    }
}

$definedBrushes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
foreach ($match in [regex]::Matches($app, 'x:Key="ThemeBrush_([0-9A-Fa-f]+)"')) {
    [void]$definedBrushes.Add($match.Groups[1].Value)
}

$usedBrushes = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
Get-ChildItem "src/FFXIVLauncherEnhancer" -Recurse -Filter "*.xaml" | ForEach-Object {
    $xaml = Get-Content $_.FullName -Raw
    foreach ($match in [regex]::Matches($xaml, 'ThemeBrush_([0-9A-Fa-f]+)')) {
        [void]$usedBrushes.Add($match.Groups[1].Value)
    }
}

$missingBrushes = @($usedBrushes | Where-Object { -not $definedBrushes.Contains($_) })
if ($missingBrushes.Count -gt 0) {
    throw "Undefined theme brush resources: $($missingBrushes -join ', ')"
}

foreach ($hex in @("512D38", "A34B5C", "29334A")) {
    if (-not $theme.Contains(('["#' + $hex + '"]'))) {
        throw "The light palette does not define a mapping for #$hex."
    }
}

foreach ($required in @(
    "HeaderedContentControl.HeaderProperty",
    "ContentControl.ContentProperty",
    "FrameworkElement.ToolTipProperty",
    "DataGridColumnHeaders",
    "GridViewColumnHeaders"
)) {
    if (-not $localization.Contains($required)) {
        throw "UI localization is missing support for: $required"
    }
}

Write-Host "UI theme audit passed: $($definedBrushes.Count) theme brushes defined, $($usedBrushes.Count) used, no missing resources."
Write-Host "Shared WPF styles and header/tooltip localization checks passed."
