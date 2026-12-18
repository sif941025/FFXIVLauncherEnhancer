# AI Collaboration Log — FFXIV Launcher Enhancer

This file is the canonical handoff record for AI-assisted development. Update it when architecture, workflows, compatibility rules or current branch state materially changes. Do not treat chat history as the source of truth.

## Current working rules

- Active development branch: `work/screenshot-hotkey`.
- Do not commit feature work directly to `main` or `beta` unless the project owner explicitly requests it.
- Do not publish a Beta/Stable release unless the project owner explicitly says to publish.
- Keep unrelated changes isolated and use small, descriptive commits.
- Before editing, fetch the current branch head and inspect the latest implementation; do not assume a prior chat summary is newer than Git.
- After editing, run the relevant session tests and inspect CI. Report unverified Windows/game behavior honestly.

## UI theme architecture

**Decision:** The UI uses a three-layer theme system.

1. Theme definitions: `Styles/Themes/Theme.Dark.xaml`, `Theme.Light.xaml`, and future theme dictionaries.
2. Semantic design tokens: `Brush.Surface.*`, `Brush.Border.*`, `Brush.Text.*`, `Brush.Accent.*`, `Brush.Status.*`, `Brush.Palette.*`, `Brush.Button.Disabled.*`, and `Color.*`.
3. Shared component styles: `Styles/ThemeControlStyles.xaml` and `Styles/RefinedButtonStyles.xaml`.

`App.xaml` loads the selected theme dictionary before the shared styles. `ThemeService.Apply` swaps the dictionary in `Application.Current.Resources.MergedDictionaries`. Colors must be referenced with `DynamicResource` so an in-place theme preview updates already-open windows.

New feature XAML must not use raw HEX colors or the compatibility keys named `ThemeBrush_HEX`. Standard controls should use the shared styles. Use `Button.Primary`, `Button.Secondary` or `Button.Danger` for explicit action roles.

## Compatibility and migration

The old HEX-named brush keys remain temporarily inside the theme dictionaries as a compatibility bridge. They are not a supported API for new code. Remove them only after checking all XAML and C# lookups across the full repository.

## Validation contract

- `ThemeTokenValidationTests.Run()` is part of the session test runner.
- Both theme dictionaries must provide all required semantic keys.
- All `Brush.*` and `Color.*` references in feature XAML must exist in every registered theme.
- Feature XAML must not contain legacy `ThemeBrush_` references or literal HEX values for visual properties.
- Primary, secondary, on-accent and status text contrast pairs must reach at least 4.5:1.
- Disabled text is exempt from the normal-text WCAG ratio and must remain visibly disabled but legible.

## Current task status — semantic theme rollout

- Added Dark and Light semantic theme resource dictionaries.
- Replaced the old runtime HEX-to-HEX LightPalette conversion with validated ResourceDictionary swapping.
- Added shared semantic Button variants and moved shared control styles to semantic tokens.
- Migrated application windows/dialogs to semantic token references.
- Settings theme choices are supplied by `ThemeService.AvailableThemes`.
- Added automated tests and CI checks for token completeness, XAML references, hard-coded visual colors and contrast.
- Added `docs/UI_THEME_GUIDELINES.md` as the contributor instructions for future AI and human developers.

## Important implementation notes for the next AI

- WPF theme colors must use `DynamicResource`, not `StaticResource`, when they must change after the window has been created.
- A ResourceDictionary swap changes only the active theme dictionary. Do not remove the shared component dictionaries from `App.xaml`.
- WPF properties expecting `Color` use `Color.*`; properties expecting a brush use `Brush.*`.
- When adding a theme, add its XAML dictionary and register it in `ThemeService.AvailableThemes`. Do not add a separate hard-coded ComboBox list.
- The legacy aliases in the theme dictionaries are intentionally temporary.
- No release should be created for this theme task without explicit owner approval.

## Open verification items

- Run Windows CI after committing this branch update.
- Inspect Dark and Light themes in the actual WPF application, especially ComboBox popup, TextBox selection/caret, disabled buttons, DataGrid, OTP status colors and modal dialogs.
- Verify live theme preview and cancellation restore the original theme.
- Confirm all color contrast tests pass in CI.

## CI verification note — 2026-12-18

- Draft PR #64 was opened against `beta` solely to run the Windows CI workflow; it is not merged and no release is published.
- First PR run `50364340140` failed in the session-test compile because the full-folder snapshot manifest expected `List<string>` while the enumerator exposed `IReadOnlyList<string>`. Fixed by materializing the directory list with `.ToList()` in both snapshot and backup manifests (commit `c9e7bd7`).
- Second PR run `50364728310` passed the session test suite, including ThemeTokenValidationTests (log reports `Theme token and contrast checks: 0 failure(s)`). It then failed WPF compilation with CS1525 at the final Traditional Chinese localization tuple: a trailing comma remained after the last argument to `CreateMap(...)`. Remove this final comma; ordinary entries between arguments still keep commas.
- Do not state the Windows publish/build passed until a subsequent PR run completes successfully.


## Final CI verification — 2026-12-18

- Draft PR #64 Windows workflow run `50365336808` completed successfully for commit `8f29e0e`.
- Session Tests, semantic theme-token completeness, XAML semantic-reference validation, forbidden hard-coded visual colors, and 13 WCAG contrast pairs passed. Log output reports `Theme token and contrast checks: 0 failure(s)`.
- Windows x64 app publish, Beta publish output, both installer builds, icon checks, and both Stable/Beta installer plus Portable artifact uploads succeeded.
- Both `Publish Beta prerelease` and `Publish Stable GitHub Release` were skipped because this is a pull-request validation run. No GitHub Release was created and the PR remains Draft.
- The remaining follow-up is visual testing on a real Windows desktop in both themes, particularly WPF popup/dropdown states, focus rings, disabled controls and custom color shortcuts.
