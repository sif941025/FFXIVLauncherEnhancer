using System.Windows;
using System.Windows.Controls;

namespace FFXIVLauncherEnhancer.Services;

public static class LocalizationService
{
    public const string English = "en-US";
    public const string TraditionalChinese = "zh-TW";

    private static readonly Dictionary<string, string> TraditionalChineseText = new(StringComparer.Ordinal)
    {
        ["Settings"] = "設定",
        ["XIVLauncher"] = "XIVLauncher",
        ["Executable Path"] = "執行檔路徑",
        ["Detect / Install"] = "自動偵測／安裝",
        ["Browse..."] = "瀏覽...",
        ["Open Folder"] = "開啟資料夾",
        ["Close the XIVLauncher instance started by Enhancer when the game exits"] = "遊戲結束時，關閉由 Enhancer 啟動的 XIVLauncher",
        ["Only the XIVLauncher instance linked to that game process is affected. FFXIV and launchers for other accounts are not affected."] = "只會關閉與該遊戲程序關聯的 XIVLauncher，不影響 FFXIV 或其他帳號的啟動器。",
        ["Updates"] = "更新",
        ["Check whether a new version of FFXIV Launcher Enhancer is available."] = "檢查 FFXIV Launcher Enhancer 是否有新版本。",
        ["Sync XIVLauncher Accounts Now"] = "立即同步 XIVLauncher 帳號",
        ["Accounts are synced automatically when Enhancer starts. Use this button to manually reload them when needed."] = "Enhancer 啟動時會自動同步帳號。需要時可使用此按鈕重新載入。",
        ["Check for updates and notify me when the app starts"] = "程式啟動時檢查更新並通知我",
        ["Check for Updates"] = "檢查更新",
        ["You can re-enable update notifications here after choosing Never Remind."] = "選擇「不再提醒」後，可在此重新啟用更新通知。",
        ["Beta Channel"] = "測試版通道",
        ["Enable the Beta channel (try features before their stable release)"] = "啟用測試版通道（提前體驗正式版發布前的功能）",
        ["Back Up Data & Install Latest Beta"] = "備份資料並安裝最新測試版",
        ["Return to Stable"] = "返回正式版",
        ["Restore Backup & Return to Stable"] = "還原備份並返回正式版",
        ["Shortcuts"] = "捷徑",
        ["Manage every shortcut in one place. Choose a recommended website or add your own custom link."] = "在同一處管理所有捷徑。選擇推薦網站或新增自訂連結。",
        ["Add Shortcut"] = "新增捷徑",
        ["Select a recommended website or create a custom shortcut."] = "選擇推薦網站，或建立自訂捷徑。",
        ["Custom Shortcut"] = "自訂捷徑",
        ["Mog Station"] = "莫古站",
        ["FFXIV Online Store"] = "水晶商城",
        ["The Lodestone (Official Database)"] = "The Lodestone（官方資料庫）",
        ["Universalis (Market Prices)"] = "Universalis（市場價格）",
        ["Garland Tools (Database)"] = "Garland Tools（資料庫）",
        ["Teamcraft (Crafting Tool)"] = "Teamcraft（製作工具）",
        ["Huiji Wiki (Chinese Database)"] = "灰機 Wiki（中文資料庫）",
        ["Huiji Wiki"] = "灰機 Wiki",
        ["FFLogs (Combat Log Analysis)"] = "FFLogs（戰鬥紀錄分析）",
        ["＋ Add Shortcut"] = "＋ 新增捷徑",
        ["Only http:// and https:// URLs are accepted. Changes are saved when you click Save Settings."] = "僅接受 http:// 與 https:// 網址。按下「儲存設定」後套用變更。",
        ["Cancel"] = "取消",
        ["Save Settings"] = "儲存設定",
        ["Built-in Shortcut Settings"] = "內建捷徑設定",
        ["Recommended"] = "推薦",
        ["Custom URL"] = "自訂網址",
        ["Disabled"] = "停用",
        ["Delete"] = "刪除",
        ["Settings saved."] = "設定已儲存。",
        ["FFXIV Launcher Enhancer"] = "FFXIV Launcher Enhancer",
        ["A companion utility for XIVLauncher"] = "XIVLauncher 的輔助工具",
        ["XIVLauncher Accounts"] = "XIVLauncher 帳號",
        ["Not synced yet"] = "尚未同步",
        ["Add an account in XIVLauncher first."] = "請先在 XIVLauncher 中新增帳號。",
        ["Account & OTP"] = "帳號與 OTP",
        ["Select an account on the left"] = "請從左側選擇帳號",
        ["No game process tracked for this account."] = "目前沒有追蹤此帳號的遊戲程序。",
        ["Dalamud Plugin Profile"] = "Dalamud 插件設定檔",
        ["Manage..."] = "管理...",
        ["Shared mode uses XIVLauncher's current plugins and settings."] = "共用模式會使用 XIVLauncher 目前的插件與設定。",
        ["Show OTP"] = "顯示 OTP",
        ["Hide OTP"] = "隱藏 OTP",
        ["One-Time Password"] = "一次性密碼",
        ["Copy Code"] = "複製驗證碼",
        ["＋ Add Account Info"] = "＋ 新增帳號資訊",
        ["Saved Account Info"] = "已儲存的帳號資訊",
        ["Delete Account Info (Ctrl + Shift)"] = "刪除帳號資訊（Ctrl + Shift）",
        ["Launch Game"] = "啟動遊戲",
        ["Open XIVLauncher (No Login)"] = "開啟 XIVLauncher（不登入）",
        ["Force Close & Relaunch（8 秒）"] = "強制關閉並重新啟動（8 秒）",
        ["Normal"] = "一般模式",
        ["Disable Dalamud"] = "停用 Dalamud",
        ["Disable All Plugins"] = "停用所有插件",
        ["Checking XIVLauncher..."] = "正在檢查 XIVLauncher...",
        ["Language"] = "語言",
        ["English"] = "English",
        ["Traditional Chinese"] = "繁體中文",
        ["Interface language. More languages may be added in future releases."] = "介面語言。未來版本將逐步加入更多語言。"
    };

    public static string Normalize(string? language) =>
        string.Equals(language, TraditionalChinese, StringComparison.OrdinalIgnoreCase)
            ? TraditionalChinese : English;

    public static void Apply(DependencyObject root, string? language)
    {
        if (Normalize(language) != TraditionalChinese)
            return;

        ApplyToElement(root);
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            Apply(root, language, i);
    }

    private static void Apply(DependencyObject root, string? language, int childIndex)
    {
        var child = System.Windows.Media.VisualTreeHelper.GetChild(root, childIndex);
        ApplyToElement(child);
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(child);
        for (var i = 0; i < count; i++)
            Apply(child, language, i);
    }

    private static void ApplyToElement(DependencyObject element)
    {
        if (element is Window window)
            window.Title = Translate(window.Title);
        if (element is TextBlock textBlock)
            textBlock.Text = Translate(textBlock.Text);
        if (element is Button button && button.Content is string buttonText)
            button.Content = Translate(buttonText);
        if (element is CheckBox checkBox && checkBox.Content is string checkText)
            checkBox.Content = Translate(checkText);
        if (element is ComboBoxItem comboItem && comboItem.Content is string comboText)
            comboItem.Content = Translate(comboText);
    }

    public static string Translate(string value) =>
        TraditionalChineseText.TryGetValue(value, out var translated) ? translated : value;
}
