# FFXIV Launcher Enhancer

讓 XIVLauncher 的帳號切換與 OTP 登入流程更方便的 Windows 輔助工具。

Enhancer 與原版 XIVLauncher 搭配使用，不會取代它，也不會另外保存 XIVLauncher 的帳號密碼。

## 下載與安裝

[下載最新 Windows 安裝程式](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest)

下載後執行 EXE 安裝程式。預設安裝到目前 Windows 使用者的資料夾，不需要系統管理員權限。

安裝後可由程式內的「檢查更新」取得後續版本。

## 帳號登入

- 使用標準 Windows 程序參數傳遞，避免帳號識別碼與登入旗標的引號解析錯誤。

- 自動讀取 XIVLauncher 已保存的帳號清單。
- 選擇帳號後，使用 XIVLauncher 原生 `--account` 參數開啟指定帳號的新啟動器視窗。
- 已保存密碼的帳號會加上 `--autologin`，由 XIVLauncher 原生流程自動登入；未保存密碼的帳號會加上 `--noautologin`，避免誤用其他帳號的自動登入設定。
- 可在已有 XIVLauncher 執行時再次開啟其他帳號，不再要求先關閉現有視窗。
- 多開時會避免將 OTP 傳送到錯誤的啟動器；多個程序同時執行時請手動輸入 OTP。
- 若 XIVLauncher 已保存該帳號密碼，使用原生 `--autologin` 參數啟動自動登入。
- 若帳號未保存密碼，可開啟指定帳號後在 XIVLauncher 手動輸入。
- Enhancer 不會讀取、複製或另存 XIVLauncher 的密碼。

使用「使用選定帳號登入」前，請先正常關閉已開啟的 XIVLauncher，確保帳號選擇參數能套用到新程序。

## OTP

- 每個 XIVLauncher 帳號可獨立保存 OTP Secret。
- OTP Secret 使用 Windows Credential Manager 保存，不會寫入 Enhancer 設定檔。
- 顯示即時 TOTP 驗證碼與倒數。
- 以醒目的六位數面板顯示即時 OTP，支援一鍵複製及 30 秒倒數。
- 多開時保留每個帳號獨立 OTP；不會將驗證碼錯送至其他啟動器視窗。

首次使用自動 OTP 前，請在 XIVLauncher：

1. 開啟「設定」。
2. 在「遊戲」頁籤勾選 **Enable XL Authenticator app/OTP macro support**。
3. 儲存設定並關閉 XIVLauncher。
4. 回到 Enhancer，選擇已啟用 OTP 且已保存密碼的帳號登入。

若 UID Cache 已讓 XIVLauncher 略過 OTP 輸入步驟，Enhancer 不會強制插入驗證碼。

## 系統需求

- Windows 10 / 11，64 位元。
- 已安裝原版 XIVLauncher。
