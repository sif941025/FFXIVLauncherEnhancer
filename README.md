# FFXIV Launcher Enhancer

XIVLauncher 的 Windows 伴隨式增強工具。Enhancer 不取代 XIVLauncher；遊戲更新、登入驗證與遊戲啟動仍由原版 XIVLauncher 負責。

## 目前進度

### v0.1.0 — 啟動器偵測與啟動
- 自動偵測目前正在執行的 `XIVLauncher.exe`。
- 掃描官方 Windows 安裝器常見的 `%LocalAppData%\\XIVLauncher`、`current` 與 `app-版本號` 目錄。
- 嘗試讀取 Windows「已安裝的應用程式」登錄資訊。
- 支援手動指定 `XIVLauncher.exe` 路徑。
- 可選擇在啟動 Enhancer 時，自動啟動尚未執行的 XIVLauncher。
- 設定只保存執行檔路徑與啟動偏好，不保存帳號密碼或 OTP Secret。

## 安裝方式

官方 XIVLauncher Windows 安裝方式是下載並執行 `XIVLauncher-win-Setup.exe`，不是 MSI。安裝後通常位於使用者的 Local AppData 目錄。Enhancer 會掃描多個可能位置，不會假設只有單一固定路徑。

官方下載與說明：
- https://goatcorp.github.io/
- https://goatcorp.github.io/faq/xl_troubleshooting

## 開發環境

- Windows 10/11 x64
- .NET 10 LTS SDK
- WPF

建置：

```powershell
dotnet publish .\src\FFXIVLauncherEnhancer\FFXIVLauncherEnhancer.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true
```

GitHub Actions 會在推送至 `main`、建立 Pull Request 或手動觸發時建置 Windows x64 發布檔。

## 開發方向

1. XIVLauncher 安裝偵測、啟動與伴隨執行。
2. 帳號資料模型與安全憑證保存。
3. 每個帳號獨立的 TOTP Secret、手動 Secret Key 輸入與 QR Code 匯入。
4. 研究可維護且不破壞 XIVLauncher 更新的登入整合方式。

> OTP Secret 與密碼不得以明文寫入 JSON、日誌或 Git 儲存庫。
