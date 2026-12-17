# FFXIV Launcher Enhancer


> Test build refresh: Windows x64 installer and portable EXE are rebuilt from the current main branch for clean reinstall testing.

讓 XIVLauncher 的帳號切換、啟動模式、OTP 與遊戲程序管理更方便的 Windows 輔助工具。

Enhancer 與原版 XIVLauncher 搭配使用，不會取代它，也不會另存 XIVLauncher 的帳號密碼。

## 下載與安裝

[下載最新 Windows 安裝程式](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest)

下載 EXE 安裝程式並安裝。首次安裝後，後續版本可透過程式內的「檢查更新」取得。

## 帳號與登入

- 自動讀取 XIVLauncher 已保存的帳號清單。
- 帳號密碼仍由 XIVLauncher 管理；Enhancer 不讀取、不複製，也不保存密碼。
- 啟動時使用 `--account` 指定帳號，並使用 `--noautologin` 防止 XIVLauncher 在 Enhancer 選擇啟動模式前自行執行預設登入。
- 等待 XIVLauncher 原生更新檢查完成後，再操作登入視窗。
- 從 XIVLauncher 原生登入按鈕旁的下拉選單選擇啟動方式：
  - 一般模式（載入 Dalamud）
  - 啟動時停用 Dalamud
  - 啟動時停用所有外掛程式
- 已保存密碼的帳號由 XIVLauncher 自己預填；Enhancer 自動選擇模式並提交登入。
- 未保存密碼的帳號仍需使用者手動輸入密碼。

## OTP

- 每個 XIVLauncher 帳號可獨立保存 OTP Secret。
- OTP Secret 使用 Windows Credential Manager 保存，不會寫入 Enhancer 或 XIVLauncher 設定檔。
- 顯示即時六位數 TOTP、30 秒倒數及一鍵複製。
- 自動登入流程會定位本次啟動器的 OTP 對話框，填入該帳號驗證碼。

## 帳號與遊戲程序關聯

- 強制關閉前會同時核對 PID、程序啟動時間及完整執行檔路徑；不匹配時拒絕關閉。
- CI 會執行程序身份安全測試，涵蓋 PID 重用、錯誤執行檔、不同安裝路徑與啟動時間容差。

- Enhancer 會記錄由該次啟動的 XIVLauncher 程序樹建立的 FFXIV 遊戲 PID，並關聯帳號、啟動模式、執行檔路徑與啟動時間。
- 程序紀錄保存在目前 Windows 使用者的 LocalAppData，重開 Enhancer 後仍可核對。
- 選擇同一帳號再次啟動時，如果偵測到該帳號先前啟動的遊戲程序，必須在 8 秒內連續按兩次啟動按鈕，才會強制結束舊的 FFXIV 遊戲程序並以新模式重新啟動。
- 強制結束只針對 Enhancer 能確認的該帳號 FFXIV PID；不會關閉其他帳號。
- 遊戲結束時，預設會對該次啟動的 XIVLauncher 視窗送出正常關閉訊息，並監聽它稍後重新顯示的事件，避免舊啟動器在切換實例時再次彈出。只處理對應 PID、啟動時間與完整執行檔路徑的啟動器，不會關閉其他實例。
- 可在「設定」取消「遊戲結束後，自動關閉這次由 Enhancer 啟動的 XIVLauncher」。
- 強制結束遊戲可能造成未儲存的遊戲進度遺失。未由 Enhancer 追蹤的外部啟動程序不會被猜測或關閉。

## 設定

XIVLauncher.exe 的自動偵測、手動選擇與資料夾位置，以及遊戲結束後自動關閉該次啟動器的選項，已收納於主畫面的「設定」視窗，日常使用不會占用主畫面空間。

若啟動時找不到 XIVLauncher，Enhancer 會詢問是否從官方 `goatcorp/FFXIVQuickLauncher` GitHub Releases 安裝最新穩定版。下載前會顯示版本與檔案大小；安裝檔必須符合官方資產網址與 GitHub 公布的 SHA-256，驗證通過才會開啟官方安裝精靈。使用者取消或安裝失敗時，仍可手動指定執行檔。

啟動模式下拉選單使用完整的深色 ControlTemplate，收合時的選取文字與展開清單都固定使用高對比文字色，不依賴 Windows 的預設 ComboBox 樣式。

啟動模式下拉選單使用明確的深色項目模板，確保選取文字、下拉清單與滑過狀態都有足夠對比。

## 測試版通道與版本回退（v1.0.0）

- 在「設定 → 測試版通道」啟用測試版開關，可提前安裝最新 Beta。
- 安裝 Beta 前會建立並驗證 Stable 資料備份，內容包含 Enhancer 設定、隔離的 Dalamud Profiles 與遊戲程序紀錄。
- Stable / Beta 使用獨立安裝目錄與資料目錄，不會互相覆蓋。
- 在 Beta 版「設定 → 返回正式版」可用備份還原 Stable 資料並啟動正式版；毀損或缺少備份時會拒絕回退。
- 備份不包含也不修改 XIVLauncher 帳密；OTP Secret 仍留在 Windows Credential Manager 的各自通道命名空間。

## 系統需求

- Windows 10 / 11，64 位元。
- 已安裝原版 XIVLauncher。


## 主畫面快速捷徑與設定（v0.1.18）

- 啟動模式已移至「設定」，主畫面不再顯示此低頻率設定。
- 啟動模式下拉選單的整個欄位皆可點擊展開，不只右側箭頭。
- OTP 區塊預設隱藏，按「顯示 OTP」才展開驗證碼、密鑰欄位與操作按鈕；可再次收起。
- Enhancer 更新檢查已移至「設定」。
- 主畫面提供固定捷徑：Mog Station（莫古站）、水晶商城（EU/GBP Online Store）、開啟 XIVLauncher（不登入）。
- 自訂網站可在設定中新增、編輯名稱與網址、刪除；主畫面會依序顯示自訂按鈕及「＋」入口。只允許 HTTP/HTTPS 網址。


## Dalamud profile isolation (v0.1.19)

Each synced XIVLauncher account can use either the built-in shared Dalamud environment or a named isolated profile. The shared option continues to use the user's existing XIVLauncher plugin setup. Isolated profiles are stored separately under the Enhancer application data directory and can be created completely blank or copied from the shared environment / another profile.

A profile copy includes installed plugins, the standard `devPlugins` folder, `dalamudConfig.json`, plugin configurations, Dalamud UI state, and VFS data. When the source configuration contains standard dev-plugin paths, those paths and the matching per-DLL settings keys are rewritten to point to the copied profile's own `devPlugins` folder. This uses Dalamud's supported `DevPluginLoadLocations` and `DevPluginSettings` configuration fields; the official Injector does not provide a separate devPlugins command-line switch.

Custom dev-plugin paths outside the standard profile folder remain external references and are not silently copied. These should be reviewed in the source profile before relying on strict isolation. Copying and deleting profiles is blocked while an FFXIV game process is running; profile changes apply to the next launch and do not hot-swap the current game session.

## Standalone Font Manager (development preview; planned v1.2.0)

- The **Fonts** button opens a separate font manager. It does not use Dalamud or Penumbra.
- Enhancer can download the official standalone FFXIV-FontChanger generator and verifies the GitHub release's SHA-256 before extracting or opening it.
- Create a font pack with FontChanger, export it as `.ttmp2`, then import it into Enhancer. New font profiles are disabled by default.
- Profiles are stored under `%APPDATA%\\XivAlexander\\TexToolsMods`; Enhancer can list, enable, disable and remove only the profiles it created.
- **XivAlexander is required at runtime** to apply the in-game font overlay. Install it separately and enable `Modding → Enable`. Enhancer does not install/inject its DLL or enable automatic loading.
- Font packs are shared by game instances using the same XivAlexander data folder. Changes normally require restarting the game; no hot reload or game-process termination is performed.
- For Chinese glyph coverage in the International client, FontChanger documents the `ChnAXIS` preset. The selected Windows font must include the glyphs you need. `TCAXIS` is a separate Traditional Chinese preset for the Userjoy Games client.
- This is a development preview on a separate pull request, not part of Stable v1.1.0.

The session test suite covers profile copying, blank profile creation, installed and dev plugin isolation, configuration-path rebasing, account assignment, deletion fallback, and duplicate-name validation.
