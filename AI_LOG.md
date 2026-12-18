# AI Collaboration Log — FFXIV Launcher Enhancer

This file is the canonical handoff record for AI-assisted development. Update it when architecture, workflows, compatibility rules or current branch state materially changes. Do not treat chat history as the source of truth.

## Current working rules

- Latest published Beta baseline: `beta-1.1.0.765` (`bf592f7`). Active feature branch: `feat/character-sync-master-targets`, based on `beta`.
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


## Release authorization and candidate scope — 2026-12-19 (Asia/Taipei)

- The project owner explicitly authorized merging PR #64 into `beta` and publishing this candidate as a Beta prerelease. This approval is for this Beta publication only; it does not authorize a Stable release.
- PR #64 includes:
  - Native Windows screen clipping from the Print Screen key; do not reintroduce an in-app Snipping Tool launcher.
  - Full FFXIV character-folder snapshot and copy, including nested directories and chat-history files, with complete pre-sync target backup, content verification, rollback, and manual restore.
  - Mode-aware character-sync relaunch behavior and refreshed snapshot handling.
  - Semantic Dark / Light themes, shared semantic component styles, and the AI/theme handoff documentation.
- Character Sync preserves its folder validation, reparse-point rejection, complete target backup, snapshot hash checks, rollback, and Stable/Beta storage isolation. Full-folder sync includes local chat history; the UI/docs must keep that disclosure visible. The latest Beta warns rather than hard-blocking when an FFXIV client is running.
- Latest PR validation: GitHub Actions run #702 (`50366223003`) succeeded for commit `e23fd4da544090ec5475e7a57a017682d9e5c341`. Session tests, semantic theme validation, WCAG contrast checks, WPF build/publish, Beta publish output, installer builds, icon checks, and artifact uploads all passed.
- PR #64 was merged into `beta` as `0e1755b1`; PR #65 was merged as `0bba509b`. The push workflow created public prerelease `beta-1.1.0.706` with Setup and Portable Windows x64 assets. Stable remained untouched.
- Stable branch and Stable release must remain untouched.
- Manual verification is still required on a real Windows desktop for Print Screen behavior, character-folder copy/restore against real game data, and Light/Dark visual states including dropdowns, focus, disabled controls, and dialogs. CI success does not replace these checks.


## Character Sync usability and running-client follow-up — 2026-12-19 (merged PR #65; Beta 1.1.0.706)

- Based on screenshot feedback from the owner after Beta 1.1.0.706.
- Fix the Character Sync window's oversized first-open layout: initial dimensions are reduced and code-behind caps width/height to the current Windows work area while preserving the main content ScrollViewer.
- Fix ComboBox display rendering. The custom ComboBoxItem template must forward `Content`, `ContentTemplate`, `ContentTemplateSelector`, and `ContentStringFormat`; each character/account ComboBox uses an explicit `DisplayName` DataTemplate. Never allow private C# nested-type names to appear as selected values.
- Manual source snapshot, full-folder copy, and backup restore are no longer rejected by the service solely because an FFXIV process exists. The UI must display the localized risk confirmation and let the user cancel or proceed.
- The warning explains that an active game may still write in-memory character data back to disk; logging out to the title screen before copying is recommended, while closing the client remains safest.
- Automatic login sync uses the same confirmation. If the user declines, the automatic copy is skipped for that launch, but the XIVLauncher launch itself continues.
- Do not weaken existing safeguards: validate direct FFXIV_CHR child folders, reject reparse points, verify snapshot hashes, create a complete target backup before overwrite, rollback on copy failure, and keep Stable/Beta storage isolated.
- CI should validate the explicit ComboBox templates, responsive work-area sizing, warning path, and absence of service-level `EnsureGameClosed` guards.
- PR #65 was subsequently approved, merged into `beta` as `0bba509b`, and published in Beta 1.1.0.706. The currently active optional-identity fix is a separate task branch and has not been authorized for merge or Beta publication.
- Manual Windows validation remains required: first-open fit on 16:9 and shorter screens, visible folder IDs/account display names in all four ComboBoxes, snapshot/copy/restore while the client is open after logging out to the title screen, and warning cancellation/continue behavior for automatic login sync.


## Manual XIVLauncher account-to-character mapping — 2026-12-19

- Owner reported that automatic-sync linking refused to save because `XivLauncherAccount.CharacterName` and `CharacterWorld` were empty even after logging into the alt and manually identifying its `FFXIV_CHR...` folder.
- The app reads `ChosenCharacterName` and `ChosenCharacterWorld` from `%APPDATA%\\XIVLauncher\\accountsList.json`. These fields are optional in XIVLauncher's `XivAccount` model and may be empty. Do not tell users that simply logging in once guarantees these fields will be populated.
- New `CharacterSyncIdentityGuard` policy:
  - If both live account identity and saved mapping identity are present, compare name/world case-insensitively after trimming.
  - If both are present and differ, block automatic sync to prevent overwriting the wrong character.
  - If either side lacks a name or world, return `Unavailable`; do not treat missing metadata as a mismatch.
- Manual linking now allows an account to be bound to the user-selected target folder after an explicit confirmation warning. Save optional character name/world as empty strings if XIVLauncher provides none.
- Account mapping status explains that the selected folder is authoritative when identity is unavailable. Auto-login sync uses that target and reports that it could not independently verify the character identity.
- Important limitation: the mapping is per XIVLauncher account ID, not an in-game character selection. If one service account can select multiple in-game characters and the launcher does not expose the selected character, user must ensure the next login is the intended character for the chosen folder.
- Added `CharacterSyncIdentityGuardTests` for unavailable, matching, whitespace/case normalization, changed character, and changed world cases. CI validates the manual mapping confirmation and the mismatch-only blocking behavior.
- This fix is in `fix/manual-xivlauncher-character-mapping`; it has not yet been authorized for merge or Beta publication. Stable remains untouched.
- Manual Windows testing after Beta publication: select the known alt target folder, Link with missing launcher identity, confirm mapping saved; launch that account through Enhancer, verify the correct folder receives the source snapshot and status indicates identity was unavailable; verify that a known conflicting identity still blocks.


## Traditional Chinese localization completion — 2026-12-19 (PR #66 follow-up)

- Owner reported that Settings pages for Interface, Updates & Beta, and Shortcuts remained English when the app language was Traditional Chinese, along with dynamic English status and explanation text elsewhere.
- Root cause: localization traversal relied on the WPF visual tree. TabControl may lazily create the visual subtree for only the selected tab, so unselected settings pages were not visited during the initial localization pass.
- `LocalizationService.ApplyRecursive` now traverses ItemsControl items, ContentControl content, the logical tree, and the visual tree with a reference-identity visited set. Headered controls, Labels, DataGrid headers, and ListView/GridView column headers are localized as well.
- MainWindow's launcher discovery/install, Beta backup/install/rollback, login mode, session tracking, OTP, update checks, and live progress messages now use the selected language. LauncherUiAutomationService, GameSessionTracker, and DalamudInjectionService also localize their progress/result strings.
- TexTools Mod Manager now localizes GridView headers, category/state labels, package type labels, option prompts, progress messages, and error summaries.
- Traditional Chinese localization dictionary duplicate keys were removed. All code-behind calls to Translate/Format/L/F and all visible XAML labels in the localization audit had corresponding Traditional Chinese keys; the OTP migration URI placeholder is intentionally an untranslated technical example.
- Added `scripts/VerifyTraditionalChineseLocalization.ps1` and a Windows CI step to check duplicate keys, XAML visible labels, code-behind localization calls, and the logical/items/GridView traversal regression guard.
- The branch is `fix/manual-xivlauncher-character-mapping`, PR #66 targeting `beta`. It includes the optional XIVLauncher character identity/manual-folder mapping fix and the localization work. Stable must remain untouched.
- Owner explicitly requested that this work be merged to `beta` and published as a Beta build after the final Windows CI run passes. This is authorization for this Beta update only; do not publish a Stable release.
- Before merge/release: wait for the latest PR workflow to finish; verify the localization-completeness step, session tests, WPF build/publish, Beta installer, Portable artifact, and release assets all pass. If any failure occurs, fix it and rerun CI. Do not use an older successful run to justify merging a newer commit.
- Manual Windows validation remains recommended for all Settings tabs in Traditional Chinese, particularly Interface, Updates & Beta, and Shortcuts; also verify login/OTP progress and TexTools Mod Manager state labels.


- Follow-up inspection found ThemeComboBox used a plain string collection (Dark / Light), which is not traversed by the WPF localization walker. It now uses a ThemeOption display/value model: Chinese shows「深色／淺色」while retaining the canonical Dark / Light values for settings storage and theme switching. The CI localization guard asserts this binding remains localized.


## Master character and explicit sync-target redesign — 2026-12-19

- Owner explicitly authorized a complete Character Sync redesign and Beta publication after implementation and Windows CI. Stable must remain untouched.
- Replace per-XIVLauncher-account character mappings with a master-character source and an explicit target-folder list. Do not inspect or rely on `ChosenCharacterName` / `ChosenCharacterWorld` to decide which character folder receives data.
- New settings:
  - `CharacterSyncSourceFolderId`: the one master/source folder.
  - `CharacterSyncTargets`: explicitly added target folders; each has an independent `AutoSyncEnabled` toggle and `LastSyncedUtc`.
  - `CharacterSyncAutoSyncBeforeLaunch`: global launch-time sync switch; defaults off for new installations.
- `CharacterSyncSettingsMigration.MigrateLegacyAccountMappings` migrates previous account-bound targets into a de-duplicated target list. If an installation had legacy mappings and no new target list, it enables launch-time auto sync to preserve the previous opt-in intent. It clears legacy mappings after migration. If a target list was already configured, the existing global opt-out is preserved.
- `CharacterSyncBatchService` creates one fresh full-folder snapshot from the current master folder per batch, then applies it independently to each selected target. Existing `CharacterSyncService.ApplyFullFolderSnapshot` retains the per-target complete backup, payload hash verification, copy and rollback behavior. A failed target does not stop later targets from being attempted.
- UI redesign in Character Sync:
  - Explicit master selection; it is never silently defaulted to the first detected folder.
  - Add named target folders from detected `FFXIV_CHR` folders.
  - Per-target Auto Sync checkbox.
  - Global auto-sync-before-launch switch.
  - Manual sync for the selected target, or all enabled targets.
  - Restore the selected target's latest backup.
  - Full-folder transfer disclosure remains visible, including local chat-history copying.
- Launch behavior: when global auto sync is enabled, Enhancer creates a fresh snapshot from the master and syncs all enabled targets before opening XIVLauncher. This happens for launches through Enhancer only. Declining the running-client risk warning skips sync but does not block launch. If a batch has any target failure, the launch is cancelled after all targets have been attempted to avoid presenting partial sync as success.
- Existing folder safety remains mandatory: direct FFXIV_CHR children only, no reparse points, full target backup before apply, verified snapshot payload, per-target rollback, target-only files preserved.
- Added tests for multi-target copy, independent target backups, disabled target exclusion, fresh source snapshots, continued processing after a target failure, self-target rejection, and one-time legacy settings migration.
- Current branch: `feat/character-sync-master-targets`, targeting `beta`. Do not merge or publish until the latest Windows CI passes. User authorized Beta publication for this task only; do not publish Stable.
- Manual Windows validation after release: select the intended master explicitly; add two target folders with friendly names; turn one target off; verify manual single sync, enabled-target batch sync, restore, global off/on behavior, launch-time fresh snapshot, and failure handling. Verify that no XIVLauncher account name or character identity is used by Character Sync.
