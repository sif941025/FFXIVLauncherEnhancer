# UI Theme Guidelines

The FFXIV Launcher Enhancer UI uses a semantic design-token system. A theme defines colors by purpose; shared WPF styles consume those tokens; feature windows consume the shared styles.

## Source of truth

- `src/FFXIVLauncherEnhancer/Styles/Themes/Theme.Dark.xaml`
- `src/FFXIVLauncherEnhancer/Styles/Themes/Theme.Light.xaml`
- `src/FFXIVLauncherEnhancer/Styles/ThemeControlStyles.xaml`
- `src/FFXIVLauncherEnhancer/Styles/RefinedButtonStyles.xaml`
- `src/FFXIVLauncherEnhancer/Services/ThemeService.cs`

`App.xaml` loads the selected theme dictionary before the shared styles. `ThemeService.Apply` replaces the active theme dictionary, so `DynamicResource` references update in every open window.

## Semantic tokens

| Token family | Purpose | Examples |
|---|---|---|
| `Brush.Surface.*` | Window, panel, raised surface, input, hover, selection | `Brush.Surface.Window`, `Brush.Surface.Input` |
| `Brush.Border.*` | Subtle, default, strong and focus borders | `Brush.Border.Default`, `Brush.Border.Focus` |
| `Brush.Text.*` | Primary, secondary, muted, disabled and on-accent text | `Brush.Text.Primary`, `Brush.Text.OnAccent` |
| `Brush.Accent.*` | Primary action, hover, pressed, selected and focus | `Brush.Accent.Primary` |
| `Brush.Status.*` | Success, warning, danger and info foreground/surface/border | `Brush.Status.WarningSurface` |
| `Brush.Palette.*` | Stable custom shortcut swatches | `Brush.Palette.Blue`, `Brush.Palette.Teal` |
| `Brush.Button.Disabled.*` | Disabled button states | `Brush.Button.Disabled.Foreground` |
| `Color.*` | WPF properties that require a Color rather than a Brush | `Color.Accent.Glow` |

Prefer `DynamicResource` for all theme tokens. Do not use `StaticResource` for a color that must update when the theme changes.

## Shared component styles

Use the application styles instead of defining a new version of a standard control inside a feature window:

- Default `Button`: shared refined style.
- `Button.Primary`, `Button.Secondary`, `Button.Danger`: semantic button variants.
- `TextBox`, `PasswordBox`, `ComboBox` and `ComboBoxItem`: shared input styles, including popup and item states.
- `TabControl`, `TabItem`, `ListBox`, `ListView`, `DataGrid`, checkboxes, radio buttons and tooltips: shared styles.

A feature may define layout-specific styles, but it must use semantic tokens and must not reimplement a global control template unless a documented interaction requirement makes that necessary.

## Rules for new UI

1. Never hard-code HEX colors in feature XAML for backgrounds, foregrounds, borders, selection, focus or status.
2. Never reference legacy `ThemeBrush_HEX` resources. They exist only as a migration compatibility bridge in the theme dictionaries.
3. Use `Brush.Text.OnAccent` for text placed on a primary/hover accent surface; do not assume every theme uses white text on every selected surface.
4. Use a status token for semantic success/warning/danger/info. Do not color status text with an arbitrary palette swatch.
5. Keep theme-aware resources in `DynamicResource` so settings preview and theme switching update already-open windows.
6. New themes must define the full required Brush and Color token contract and be registered in `ThemeService.AvailableThemes`.
7. Add theme options through `ThemeService.AvailableThemes`; Settings receives the list from the service rather than keeping a second hard-coded list in XAML.
8. Run the session test project. Theme tests validate required keys, resource references, forbidden literal visual colors and WCAG text contrast pairs.

## Adding another theme

1. Copy an existing dictionary, e.g. `Theme.Dark.xaml`, to `Theme.<Name>.xaml`.
2. Keep every required semantic key and adjust only its value.
3. Add the name to `ThemeService.AvailableThemes`.
4. Check the new palette against the contrast pairs in `ThemeTokenValidationTests.cs`.
5. Verify all control states (normal, hover, pressed, selected, focused, disabled) using the Settings theme selector.
6. Add the theme to the registered-theme validation list in `ThemeTokenValidationTests.cs`.

## Migration compatibility

The current theme dictionaries retain `ThemeBrush_HEX`, `AccentForegroundBrush` and older disabled-button aliases temporarily so unconverted code does not fail at runtime. They are not a supported API for new code. Remove the aliases only after checking all XAML and C# resource lookups across the full repository.

## Validation

The CI test runner executes `ThemeTokenValidationTests.Run()`. It parses both theme dictionaries, checks all semantic references, rejects legacy HEX brush names and literal visual colors in feature XAML, and validates primary/secondary/on-accent/status text contrast at a minimum of 4.5:1. Disabled text is exempt from the normal-text threshold and should remain legible but visibly muted.
