# FFXIV Launcher Enhancer

讓 XIVLauncher 的帳號切換與 OTP 登入流程更方便的 Windows 輔助工具。

Enhancer 與原版 XIVLauncher 搭配使用，不會取代它，也不會另外保存 XIVLauncher 的帳號密碼。

## 下載與安裝

[下載最新 Windows 安裝程式](https://github.com/sif941025/FFXIVLauncherEnhancer/releases/latest)

下載後執行 EXE 安裝程式。預設安裝到目前 Windows 使用者的資料夾，不需要系統管理員權限。

安裝後可由程式內的「檢查更新」取得後續版本。

## 帳號登入

- 自動讀取 XIVLauncher 已保存的帳號清單。
- 選擇帳號後，透過 XIVLauncher 原生 `--account` 啟動指定帳號。
- 有保存密碼時，透過原生 `--autologin` 啟動自動登入。
- Enhancer 會先等待 XIVLauncher 的原生更新檢查視窗（XIVLauncher Update）完成，再等待真正的登入視窗及帳密控制項出現，才自動提交登入。
- 如果帳號未保存密碼，會開啟指定帳號供使用者手動輸入密碼；Enhancer 不會保存或讀取密碼。
- OTP 視窗也會以該次啟動器的程序識別碼定位，將對應帳號的 TOTP 填入正確視窗，避免多開時送錯帳號。

## OTP

- 每個 XIVLauncher 帳號可獨立保存 OTP Secret。
- OTP Secret 使用 Windows Credential Manager 保存，不會寫入 Enhancer 設定檔。
- 顯示即時六位數 TOTP、30 秒倒數及一鍵複製。
- 已設定 OTP 的帳號快速登入時，Enhancer 會在該次啟動器的 OTP 對話框自動填入驗證碼。
- 若無法辨識登入或 OTP 控制項，會停止自動操作並顯示原因，不會改為操作其他啟動器視窗。

## 啟動模式

目前提供一般模式。乾淨模式（不載入 Dalamud）仍在開發中。

## 系統需求

- Windows 10 / 11，64 位元。
- 已安裝原版 XIVLauncher。
