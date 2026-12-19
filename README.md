# FFXIV Launcher Enhancer

**SIF Shifts · FFXIV Windows companion for XIVLauncher**

FFXIV Launcher Enhancer makes multi-account XIVLauncher workflows easier to manage. It brings account selection, launch modes, optional OTP, separate Dalamud profiles, process safety, character-setting synchronization, TexTools/Penumbra mod tools, and customizable shortcuts into one Windows desktop application.

**Latest Stable: `v1.2.0`** · **Platform: Windows x64** · **Requires: XIVLauncher**

<p align="left">
  <a href="https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest"><img alt="Download Stable" src="https://img.shields.io/badge/Download-Stable%20v1.2.0-315e5a"></a>
  <a href="https://github.com/sif941025/FFXIVLauncherEnhancer/releases"><img alt="GitHub Releases" src="https://img.shields.io/badge/GitHub-Releases-24292f?logo=github"></a>
  <a href="https://sif941025.github.io/GuildhestLooper/launcher-enhancer/"><img alt="Product page" src="https://img.shields.io/badge/Product-Website-527f79"></a>
</p>

- **Installer:** [FFXIVLauncherEnhancer-Setup-win-x64.exe](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/download/v1.2.0/FFXIVLauncherEnhancer-Setup-win-x64.exe)
- **Portable:** [FFXIVLauncherEnhancer.exe](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/download/v1.2.0/FFXIVLauncherEnhancer.exe)
- **Product overview:** [SIF Shifts website](https://sif941025.github.io/GuildhestLooper/launcher-enhancer/)
- **Plugin collection:** [SIF Shifts FFXIV tools](https://sif941025.github.io/GuildhestLooper/)

> Enhancer is a companion for the original XIVLauncher. It does not replace XIVLauncher and does not read, copy, or store your XIVLauncher account passwords.

---

## Features

### 1. XIVLauncher account switching and launch control

- Reads the account list already saved by XIVLauncher.
- Select an account in Enhancer and start the game through the official XIVLauncher.
- Choose a launch mode for each session:
  - **Normal:** launch with the usual Dalamud setup.
  - **Disable Dalamud:** start without loading Dalamud.
  - **Disable All Plugins:** load the game without the installed Dalamud plugins.
- Re-sync the saved XIVLauncher account list from Settings.
- Detect an existing XIVLauncher installation automatically, browse to a custom executable path, or use the official installer flow if the launcher is missing.
- Optionally close only the XIVLauncher instance started by Enhancer after its associated game process exits.

XIVLauncher remains responsible for its own saved credentials and sign-in process. An account without a password saved in XIVLauncher still requires the player to enter that password manually.

### 2. Optional OTP / TOTP

- Keep a separate OTP secret for each saved XIVLauncher account.
- Generate the current six-digit TOTP code, show its countdown, and copy it with one click.
- Optionally enter the code automatically into the matching launcher's OTP prompt.
- Import supported authenticator migration QR images, including Google Authenticator migration exports.
- Manual OTP entry remains available; saving a secret is optional.

**Security:** OTP secrets are stored in the current Windows user's Credential Manager. They are not written to Enhancer's settings file or XIVLauncher's account data. XIVLauncher passwords are not accessed or stored by Enhancer.

### 3. Per-account Dalamud profiles

- Keep using the existing shared XIVLauncher/Dalamud environment, or assign a separate profile to an account.
- Create an empty profile or copy an existing shared/isolated profile.
- Profile copies can include installed plugins, development plugins, plugin settings, Dalamud configuration, UI state, and VFS data.
- Standard development-plugin paths and their matching configuration keys are rebased to the copied profile.
- Manage, rename, copy, and remove profiles from the profile manager.
- Profile changes take effect on the next game launch; they do not hot-swap the current FFXIV session.
- Profile copy/delete actions are guarded while an FFXIV game process is running.

Custom development-plugin paths outside the standard profile folder remain external references; review them before relying on strict isolation.

### 4. Game-session tracking and guarded process management

- Tracks FFXIV game processes started through each Enhancer launch session and associates them with the account and launch mode.
- Persists session records so they can be checked after restarting Enhancer.
- Before closing a tracked game process, verifies its PID, process start time, and full executable path.
- The guarded close action requires an intentional repeated launch-button action; it does not guess which unrelated game process belongs to an account.
- Can close the corresponding XIVLauncher window after the tracked game exits, when that option is enabled.

Force-closing a game can lose unsaved progress. Processes that Enhancer cannot positively identify are not targeted.

### 5. Character Sync (early access)

Character Sync is implemented and available to use, but remains an early-access feature and may still have rough edges. Keep backups of important character data before enabling automatic sync.

Character Sync uses one explicitly selected master character folder as the source and an explicit list of target `FFXIV_CHR...` folders.

- Select a master character and add only the target folders you want to synchronize.
- Opt individual targets into or out of automatic synchronization.
- Synchronize one target or all enabled targets manually.
- Optionally synchronize enabled targets before launching FFXIV through Enhancer.
- Create a complete target backup before changing it, verify the snapshot payload, and restore a target from its previous backup.
- If one target fails during a batch, other targets are still attempted and successes/failures are reported separately.

**Important:** Character Sync works on selected character folders, not on the XIVLauncher account-to-character association. It copies nested files, including local chat history. Review the target list carefully, and close/log out of the affected character when possible. Automatic pre-launch synchronization is off by default for new installations.

See [Character Sync documentation](docs/CHARACTER_SYNC.md) for its scope, backup behavior, and safety details.

### 6. TexTools Mod Manager — TTMP / TTMP2 / PMP and Penumbra

The Mod Manager uses the pinned TexTools `xivModdingFramework` readers and transaction APIs to handle supported mod packages.

- Import supported **TTMP**, **TTMP2**, **PMP**, and existing Penumbra mod folders.
- Inspect package information and choose supported package options before importing.
- TexTools single-select groups appear as radio choices; multi-select groups appear as checkboxes.
- Choose the destination:
  - **TexTools game files (DAT/INDEX):** writes through TexTools into the selected FFXIV installation. Close every FFXIV client before importing and restart the game afterwards.
  - **Penumbra Mod Directory:** creates a separate mod folder and leaves the game's DAT/INDEX files untouched. The resulting mod can be managed and enabled in Penumbra.
- Supported option groups and per-option resources are preserved when converting TTMP packages for Penumbra. Original PMP folders retain their native metadata and resource layout.
- A TTMP Combining group that the pinned TexTools framework cannot convert is rejected with an explanation rather than silently flattened into one fixed option.
- The Installed Mods list describes TexTools DAT/INDEX mods; Penumbra-folder imports are managed in Penumbra.

For DAT/INDEX operations, the game must be closed. Penumbra-folder imports do not write to DAT/INDEX and do not require closing the game.

### 7. TexTools Font Manager (advanced / early access)

The Font Manager is implemented and available to use, but remains an early-access feature. Back up your FFXIV installation and review the safety notes before using it.

- Import and retain TTMP2 font packages locally, verify their SHA-256, and inspect package resources and Wizard options before installation.
- Preview the selected font resources and validate package contents.
- Pass only `common/font/*.fdt` and `common/font/*.tex` resources to TexTools; non-font entries in mixed packages are excluded.
- Install, enable/disable, and uninstall Enhancer-managed font packages through TexTools' transaction APIs.
- Restore the font mods installed by Enhancer for the selected FFXIV installation without removing unrelated TexTools or Penumbra mods.
- Install the official Font Generator on demand to create replacement font packages.

The Font Manager targets the Windows FFXIV International client. Close every FFXIV game client before font installation, disabling, uninstallation or restoration operations. TexTools restores the resource offsets recorded in its mod list; this is not a byte-for-byte restoration of the entire DAT container. Read [SQPACK Font Manager notes](docs/SQPACK_FONT_MANAGER.md) before using it on a live installation.

### 8. Fake Launch diagnostics

- Offers the official Dalamud local Fake Launch test mode from Settings.
- Runs with local test arguments rather than XIVLauncher account credentials.
- It does not sign in to online services or create an authenticated game session.
- Provides a controlled way to check the local Dalamud/injector setup without using a normal account login.

Fake Launch is a development/test mode, not a way to play FFXIV offline.

### 9. Themes, language, and shortcuts

- Switch between the application-wide Dark and Light themes.
- Change the interface language: English, Japanese, German, French, or Traditional Chinese.
- Use built-in shortcuts or add custom website and local-program shortcuts.
- Edit shortcut labels, URLs/paths, colors, and whether a local program should start with the game.
- Keep commonly used FFXIV websites and tools one click away.

### 10. Stable and Beta channels

- Stable and Beta use separate install locations and application-data locations.
- Before installing Beta, Enhancer creates and verifies a backup of Stable settings, isolated Dalamud profiles, and game-session records.
- Return to Stable from the Beta Settings page using the verified pre-Beta backup.
- A missing or invalid backup blocks rollback rather than silently restoring incomplete data.

The backup does not contain or modify XIVLauncher passwords. Stable and Beta OTP secrets remain in their separate Windows Credential Manager namespaces.

---

## Install

### Install the desktop application

1. Download the [Stable v1.2.0 installer](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/download/v1.2.0/FFXIVLauncherEnhancer-Setup-win-x64.exe).
2. Run the installer on Windows x64.
3. Start Enhancer and allow it to detect XIVLauncher, or browse to the existing `XIVLauncher.exe`.
4. Add/select the accounts already saved in XIVLauncher.
5. Choose the launch mode and optional OTP/profile settings you want.

The Portable executable is also available on the [v1.2.0 Release page](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/tag/v1.2.0).

### Install or update Beta

Use **Settings → Updates & Beta** to enable the Beta channel. Enhancer backs up the Stable data before switching to the separate Beta installation. Beta is intended for testing newer builds; use Stable for the recommended release channel.

---

## Requirements and compatibility

- Windows 10/11 x64.
- Original XIVLauncher installed for account selection and normal game launch.
- FFXIV Windows International client for TexTools/SqPack font and mod-file workflows.
- Dalamud/BossMod/vnavmesh and other integrations are required only for their corresponding plugin/mod workflows.

The published desktop app is a self-contained Windows x64 application. It does not require a separate .NET runtime installation. Native Windows APIs and WPF are used; Linux and 32-bit Windows are not supported. Windows ARM64 has not been validated as a native target.

---

## Build from source

1. Clone the repository with its TexTools submodule:

   ```powershell
   git clone --recurse-submodules https://github.com/sif941025/FFXIVLauncherEnhancer.git
   cd FFXIVLauncherEnhancer
   ```

2. Apply the pinned TexTools single-file compatibility patch:

   ```powershell
   ./scripts/ApplyTexToolsSingleFileCompatibility.ps1
   ```

3. Build the solution with the .NET 10 SDK:

   ```powershell
   dotnet build FFXIVLauncherEnhancer.sln --configuration Release
   ```

See [AI_LOG.md](AI_LOG.md), [UI Theme Guidelines](docs/UI_THEME_GUIDELINES.md), and the feature documents under [docs](docs/).

---

## SIF Shifts plugin collection

- [Guildhest Looper](https://github.com/sif941025/GuildhestLooper) — stable Dalamud plugin for repeating the Under the Armor guildhest.
- [Poetics Factory](https://github.com/sif941025/PoeticsFactory) — public Beta plugin for The Porta Decumana Poetics farming, gear planning, and AutoDuty Leveling handoff.
- [SIF Shifts website](https://sif941025.github.io/GuildhestLooper/) — product overview, installation guide, and plugin details.

## License and acknowledgements

This distribution includes the TexTools `xivModdingFramework` Git submodule (GPL-3.0). The integrated distribution is therefore published under GPL-3.0. Clone with `--recurse-submodules` to obtain the corresponding source. See [LICENSE](LICENSE) and [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

XIVLauncher, Dalamud, TexTools, Penumbra, and FFXIV are separate projects. FFXIV Launcher Enhancer is an independent third-party companion and is not affiliated with or endorsed by Square Enix, XIVLauncher, or TexTools.

---

## 繁體中文

**FFXIV Launcher Enhancer** 是搭配原版 XIVLauncher 使用的 Windows 桌面輔助程式，將多帳號啟動、OTP、Dalamud 設定檔、遊戲程序管理、角色設定同步、TexTools／Penumbra 模組工具與自訂捷徑整合在一起。

**目前正式版：`v1.2.0`** · **支援平台：Windows x64** · **需要：原版 XIVLauncher**

- [下載正式版安裝程式](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/download/v1.2.0/FFXIVLauncherEnhancer-Setup-win-x64.exe)
- [下載免安裝 Portable](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/download/v1.2.0/FFXIVLauncherEnhancer.exe)
- [完整產品介紹網站](https://sif941025.github.io/GuildhestLooper/launcher-enhancer/)

### 主要功能

- **多帳號切換與啟動模式：** 讀取 XIVLauncher 已保存的帳號，可選擇一般啟動、停用 Dalamud、停用所有插件。帳號密碼仍由 XIVLauncher 管理，Enhancer 不會讀取或保存。
- **選用 OTP：** 每個帳號可獨立保存 OTP Secret、自動產生六位數 TOTP、倒數與一鍵複製；也能手動輸入。支援匯入相容的 Google Authenticator 遷移 QR 圖片。密鑰存放於 Windows Credential Manager。
- **獨立 Dalamud 設定檔：** 每個帳號可使用共用環境或獨立設定檔；可建立空白設定檔，或複製現有插件、設定、devPlugins 與 UI 狀態。
- **安全遊戲程序管理：** 依帳號追蹤由 Enhancer 啟動的 FFXIV 程序；關閉前會比對 PID、啟動時間及完整執行檔路徑，不會猜測或關閉其他帳號的程序。
- **Character Sync（早期版本，功能已可使用）：** 指定一個主角色資料夾與明確的同步目標，提供手動／啟動前同步、完整備份、驗證與還原。同步內容包含巢狀資料及本機聊天紀錄，使用前請仔細確認目標。
- **TexTools Mod Manager：** 支援讀取 TTMP、TTMP2、PMP 與 Penumbra 模組資料夾；可選擇 TexTools DAT/INDEX 或 Penumbra Mod Directory 作為匯入目標。支援的單選／多選群組及各選項資源會盡可能保留；目前無法轉換的 TTMP Combining 群組會明確拒絕，而不會偷偷壓平成固定版本。
- **TexTools Font Manager（進階／早期版本，功能已可使用）：** 檢查 TTMP2 字型套件、選擇 Wizard 選項，只將 `common/font/*.fdt` 與 `.tex` 字型資源交由 TexTools 安裝、停用、解除安裝及還原 Enhancer 管理的字型。這不是整個 DAT 的逐位元還原，使用前請閱讀字型管理說明。
- **Fake Launch 測試模式：** 使用 Dalamud 官方本機測試模式，不使用 XIVLauncher 帳密，也不會登入線上服務。
- **主題與捷徑：** 深色／淺色主題、多語系介面、自訂網站和本機程式捷徑及顏色。
- **Stable／Beta：** Beta 使用獨立安裝與資料目錄；切換前會備份並驗證 Stable 資料，並提供安全回退。

### 安裝

下載 Windows x64 安裝程式並執行。第一次啟動時讓 Enhancer 自動尋找 XIVLauncher，或手動指定 `XIVLauncher.exe`。之後選擇已儲存的帳號及啟動模式即可。

### 系統需求與注意事項

- Windows 10／11 x64。
- 一般帳號啟動功能需要原版 XIVLauncher。
- TexTools／Penumbra 的遊戲檔案功能主要針對 FFXIV Windows 國際服。
- 寫入 DAT／INDEX，或進行字型安裝、停用、解除安裝及還原前，必須完全關閉 FFXIV。
- Character Sync 與 Font Manager 已可實際使用，但仍屬早期版本，使用前請先閱讀各自的安全說明並備份重要資料。
- 不支援 32 位元 Windows 或 Linux；原生 Windows ARM64 尚未驗證。

Enhancer 不會保存 XIVLauncher 密碼。OTP Secret 存放於 Windows Credential Manager。請在使用角色同步前確認目標資料夾，因為其中可能包含本機聊天紀錄。
