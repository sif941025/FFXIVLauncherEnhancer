using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace FFXIVLauncherEnhancer.Services;

public static class LocalizationService
{
    public const string English = "en-US";
    public const string Japanese = "ja-JP";
    public const string German = "de-DE";
    public const string French = "fr-FR";
    public const string TraditionalChinese = "zh-TW";

    public static string CurrentLanguage { get; set; } = English;

    private sealed class TextValueState(string source)
    {
        public string Source { get; set; } = source;
        public string LastApplied { get; set; } = source;
    }

    private static readonly ConditionalWeakTable<DependencyObject, Dictionary<DependencyProperty, TextValueState>> TextValues = new();

    private static readonly Dictionary<string, string> JapaneseText = CreateMap(
        ("Settings", "設定"),
        ("XIVLauncher", "XIVLauncher"),
        ("Executable Path", "実行ファイルのパス"),
        ("Detect / Install", "自動検出 / インストール"),
        ("Browse...", "参照..."),
        ("Open Folder", "フォルダーを開く"),
        ("Close the XIVLauncher instance started by Enhancer when the game exits", "ゲーム終了時にEnhancerが起動したXIVLauncherを終了する"),
        ("Only the XIVLauncher instance linked to that game process is affected. FFXIV and launchers for other accounts are not affected.", "対象となるのは、そのゲームプロセスに関連付けられたXIVLauncherのみです。ほかのアカウントのFFXIVやランチャーには影響しません。"),
        ("Updates", "更新"),
        ("Check whether a new version of FFXIV Launcher Enhancer is available.", "FFXIV Launcher Enhancerの新しいバージョンを確認します。"),
        ("Sync XIVLauncher Accounts Now", "XIVLauncherのアカウントを今すぐ同期"),
        ("Accounts are synced automatically when Enhancer starts. Use this button to manually reload them when needed.", "Enhancerの起動時にアカウントは自動で同期されます。必要なときはこのボタンで再読み込みできます。"),
        ("Check for updates and notify me when the app starts", "アプリの起動時に更新を確認して通知する"),
        ("Check for Updates", "更新を確認"),
        ("You can re-enable update notifications here after choosing Never Remind.", "「今後通知しない」を選んだ後も、ここから更新通知を再び有効にできます。"),
        ("Beta Channel", "ベータ版チャンネル"),
        ("Enable the Beta channel (try features before their stable release)", "ベータ版チャンネルを有効にする（正式リリース前の機能を試す）"),
        ("Back Up Data & Install Latest Beta", "データをバックアップして最新ベータ版をインストール"),
        ("Return to Stable", "正式版に戻る"),
        ("Restore Backup & Return to Stable", "バックアップを復元して正式版に戻る"),
        ("Before installing Beta, Enhancer backs up its settings, isolated plugin profiles, and game session records. Beta is installed in a separate folder and will not overwrite Stable.", "ベータ版をインストールする前に、Enhancerは設定、分離されたプラグインプロファイル、ゲームセッション記録をバックアップします。ベータ版は別のフォルダーにインストールされ、正式版を上書きしません。"),
        ("No valid Stable backup was found.", "有効な正式版バックアップが見つかりません。"),
        ("This restores the Stable settings and plugin profiles backed up before switching to Beta, then launches Stable. Beta data remains in its separate folder and is not merged into Stable.", "ベータ版へ切り替える前に保存した正式版の設定とプラグインプロファイルを復元して、正式版を起動します。ベータ版のデータは別フォルダーに残り、正式版には統合されません。"),
        ("Shortcuts", "ショートカット"),
        ("Manage every shortcut in one place. Choose a recommended website or add your own custom link.", "すべてのショートカットを一か所で管理できます。おすすめのウェブサイトを選ぶか、カスタムリンクを追加してください。"),
        ("Button Label", "ボタンの表示名"),
        ("Add Shortcut", "ショートカットを追加"),
        ("Select a recommended website or create a custom shortcut.", "おすすめのウェブサイトを選ぶか、カスタムショートカットを作成してください。"),
        ("Custom Shortcut", "カスタムショートカット"),
        ("Custom", "カスタム"),
        ("Mog Station", "モグステーション"),
        ("FFXIV Online Store", "FFXIVオンラインストア"),
        ("The Lodestone (Official Database)", "The Lodestone（公式データベース）"),
        ("Universalis (Market Prices)", "Universalis（マーケット価格）"),
        ("Garland Tools (Database)", "Garland Tools（データベース）"),
        ("Teamcraft (Crafting Tool)", "Teamcraft（クラフティングツール）"),
        ("Huiji Wiki (Chinese Database)", "Huiji Wiki（中国語データベース）"),
        ("Huiji Wiki", "Huiji Wiki"),
        ("FFLogs (Combat Log Analysis)", "FFLogs（戦闘ログ解析）"),
        ("＋ Add Shortcut", "＋ ショートカットを追加"),
        ("Shortcut Display Name", "ショートカットの表示名"),
        ("Custom Shortcut URL (https://...)", "カスタムショートカットURL（https://...）"),
        ("Only http:// and https:// URLs are accepted. Changes are saved when you click Save Settings.", "http://とhttps://のURLのみ使用できます。「設定を保存」を押すと変更が保存されます。"),
        ("Cancel", "キャンセル"),
        ("Save Settings", "設定を保存"),
        ("Built-in Shortcut Settings", "組み込みショートカットの設定"),
        ("Recommended", "おすすめ"),
        ("Custom URL", "カスタムURL"),
        ("Disabled", "無効"),
        ("Delete", "削除"),
        ("Settings saved.", "設定を保存しました。"),
        ("FFXIV Launcher Enhancer", "FFXIV Launcher Enhancer"),
        ("FFXIV Launcher Enhancer Settings", "FFXIV Launcher Enhancerの設定"),
        ("A companion utility for XIVLauncher", "XIVLauncher用のコンパニオンツール"),
        ("XIVLauncher Accounts", "XIVLauncherアカウント"),
        ("Not synced yet", "まだ同期されていません"),
        ("Add an account in XIVLauncher first.", "先にXIVLauncherでアカウントを追加してください。"),
        ("Account & OTP", "アカウントとOTP"),
        ("Select an account on the left", "左側からアカウントを選択してください"),
        ("No game process tracked for this account.", "このアカウントで追跡中のゲームプロセスはありません。"),
        ("Dalamud Plugin Profile", "Dalamudプラグインプロファイル"),
        ("Manage...", "管理..."),
        ("Shared mode uses XIVLauncher's current plugins and settings.", "共有モードでは現在のXIVLauncherのプラグインと設定を使用します。"),
        ("Show OTP", "OTPを表示"),
        ("Hide OTP", "OTPを隠す"),
        ("One-Time Password", "ワンタイムパスワード"),
        ("Copy Code", "コードをコピー"),
        ("Generated from the saved secret, or enter manually at login", "保存されたシークレットから生成されます。ログイン時に手動で入力することもできます。"),
        ("＋ Add Account Info", "＋ アカウント情報を追加"),
        ("Saved Account Info", "保存済みアカウント情報"),
        ("Delete Account Info (Ctrl + Shift)", "アカウント情報を削除（Ctrl + Shift）"),
        ("Launch Game", "ゲームを起動"),
        ("Select the launch mode for this session", "このセッションの起動モードを選択"),
        ("Open XIVLauncher (No Login)", "XIVLauncherを開く（ログインしない）"),
        ("Force Close & Relaunch（8 秒）", "強制終了して再起動（8秒）"),
        ("Normal", "通常"),
        ("Disable Dalamud", "Dalamudを無効化"),
        ("Disable All Plugins", "すべてのプラグインを無効化"),
        ("Checking XIVLauncher...", "XIVLauncherを確認中..."),
        ("Language", "言語"),
        ("Choose the display language for FFXIV Launcher Enhancer.", "FFXIV Launcher Enhancerの表示言語を選択してください。"),
        ("English", "English"),
        ("Traditional Chinese", "繁體中文"),
        ("Update Beta", "ベータ版を更新"),
        ("Add or update the OTP secret for the selected XIVLauncher account. The secret is securely stored in Windows Credential Manager and does not modify XIVLauncher's login data.", "選択したXIVLauncherアカウントのOTPシークレットを追加または更新します。シークレットはWindows資格情報マネージャーに安全に保存され、XIVLauncherのログイン情報は変更されません。"),
        ("To delete this account's OTP secret, hold Ctrl + Shift while clicking the button below.", "このアカウントのOTPシークレットを削除するには、Ctrl + Shiftを押しながら下のボタンをクリックしてください。"),
        ("Add Account Info", "アカウント情報を追加"),
        ("ACCOUNT SETUP", "アカウント設定"),
        ("Link an OTP secret to the currently selected XIVLauncher account.", "現在選択されているXIVLauncherアカウントにOTPシークレットを登録します。"),
        ("OTP Secret Key (Base32)", "OTPシークレットキー（Base32）"),
        ("The secret is stored securely in Windows Credential Manager and scoped to this XIVLauncher account ID. It is not written to regular settings or used to modify your XIVLauncher password.", "シークレットはWindows資格情報マネージャーに安全に保存され、このXIVLauncherアカウントIDに紐付けられます。通常の設定ファイルには保存されず、XIVLauncherのパスワードも変更しません。"),
        ("This account already has an OTP secret. Saving a new one will replace it.", "このアカウントにはすでにOTPシークレットがあります。新しいシークレットを保存すると置き換えられます。"),
        ("Save Account Info", "アカウント情報を保存"),
        ("Dalamud Plugin Profile Management", "Dalamudプラグインプロファイル管理"),
        ("Create isolated plugin environments for different accounts. Shared mode uses XIVLauncher's current Dalamud data.", "アカウントごとに分離されたプラグイン環境を作成します。共有モードでは現在のXIVLauncherのDalamudデータを使用します。"),
        ("Existing Profiles", "既存のプロファイル"),
        ("+ New Profile", "+ 新しいプロファイル"),
        ("Select a profile or create a new one.", "プロファイルを選択するか、新しく作成してください。"),
        ("Profile Details", "プロファイルの詳細"),
        ("Profile Name", "プロファイル名"),
        ("Description", "説明"),
        ("This profile stores installed plugins, dev plugins, dalamudConfig.json, pluginConfigs, UI positions, and VFS data separately.", "このプロファイルは、インストール済みプラグイン、開発用プラグイン、dalamudConfig.json、pluginConfigs、UI位置、VFSデータを個別に保存します。"),
        ("Note: When cloning a profile, the standard devPlugins directory is copied and redirected to the new profile. External directories referenced by Dalamud remain unchanged.", "注意：プロファイルを複製すると、標準のdevPluginsフォルダーがコピーされ、新しいプロファイルを参照するように変更されます。Dalamudが参照する外部フォルダーは変更されません。"),
        ("Save Name / Description", "名前 / 説明を保存"),
        ("Delete Profile", "プロファイルを削除"),
        ("Create Dalamud Profile", "Dalamudプロファイルを作成"),
        ("Description (Optional)", "説明（任意）"),
        ("Creation Method", "作成方法"),
        ("Choose Empty to create a clean Dalamud environment with no installed plugins or settings. Choose another source to copy its plugins and settings.", "「空」を選ぶと、プラグインや設定のない新しいDalamud環境が作成されます。別のソースを選ぶと、そのプラグインと設定がコピーされます。"),
        ("Close all FFXIV game processes before cloning a profile to avoid copying plugin data while it is being written.", "プラグインデータの書き込み中にコピーしないよう、プロファイルを複製する前にFFXIVのゲームプロセスをすべて終了してください。"),
        ("Create Profile", "プロファイルを作成"),
        ("Back", "戻る"),
        ("Done", "完了"),
        ("Error Details", "エラーの詳細"),
        ("ERROR DETAILS", "エラーの詳細"),
        ("Select the error text below, or press Ctrl+A to select all and Ctrl+C to copy.", "下のエラーテキストを選択するか、Ctrl+Aですべて選択してCtrl+Cでコピーしてください。"),
        ("Copy Error Details", "エラーの詳細をコピー"),
        ("Close", "閉じる"),
        ("FFXIV Launcher Enhancer Updates", "FFXIV Launcher Enhancerの更新"),
        ("UPDATE AVAILABLE", "更新があります"),
        ("A New Enhancer Version Is Available", "新しいEnhancerバージョンがあります"),
        ("What's New", "更新内容"),
        ("Update now or skip this version. If you choose Never Remind, you can still check manually under Settings → Updates.", "今すぐ更新するか、このバージョンをスキップできます。「今後通知しない」を選んでも、設定 → 更新から手動で確認できます。"),
        ("Never Remind", "今後通知しない"),
        ("Skip This Version", "このバージョンをスキップ"),
        ("Update Now", "今すぐ更新"),
        ("General", "一般"),
        ("Interface", "インターフェース"),
        ("Theme", "テーマ"),
        ("Choose between dark and light.", "ダークまたはライトのテーマを選択します。"),
        ("Dark", "ダーク"),
        ("Light", "ライト"),
        ("Updates & Beta", "更新とベータ"),
        ("Hold Ctrl + Shift to unlock shortcut deletion.", "Ctrl + Shiftを押すとショートカットの削除が有効になります。"),
        ("Shortcut Color", "ショートカットの色"),
        ("Local Program", "ローカルプログラム"),
        ("Browse Program...", "プログラムを参照..."),
        ("Start with game", "ゲームと一緒に起動"),
        ("Enter a valid hex color, such as #7256D8.", "#7256D8のような有効な16進数カラーコードを入力してください。"),
        ("Invalid Shortcut Color", "ショートカットの色が無効です"),
        ("Web shortcuts use http:// or https://. Local programs can be opened here or started with the game.", "ウェブショートカットには http:// または https:// を使用してください。ローカルプログラムはここから開くか、ゲームと一緒に起動できます。"),
        ("Press the launch button again to close this account's existing game processes.", "このアカウントの既存ゲームプロセスを終了するには、起動ボタンをもう一度押してください。"),
        ("Choose an existing local program and enter a shortcut name.", "既存のローカルプログラムを選び、ショートカット名を入力してください。"),
        ("Unable to Add Shortcut", "ショートカットを追加できません"),
        ("This local program has already been added.", "このローカルプログラムはすでに追加されています。"),
        ("Enter a shortcut name.", "ショートカット名を入力してください。"),
        ("Enter a valid http:// or https:// URL.", "有効な http:// または https:// のURLを入力してください。"),
        ("Invalid Website Shortcut", "ウェブショートカットが無効です"),
        ("Select an existing local program path.", "既存のローカルプログラムを選択してください。"),
        ("Invalid Local Program", "ローカルプログラムが無効です"),
        ("A shortcut name must be 1–36 characters.", "ショートカット名は1～36文字で入力してください。"),
        ("Invalid Shortcut", "ショートカットが無効です"),
        ("＋ Add XIVLauncher Account", "＋ XIVLauncher アカウントを追加"),
        ("Hold Ctrl + Shift to arm deletion.", "Ctrl + Shiftを押して削除を有効にします。"),
        ("Opening XIVLauncher. Sign in there and save the new account; Enhancer will detect it automatically.", "XIVLauncherを開いています。そこでサインインして新しいアカウントを保存すると、Enhancerが自動検出します。"),
        ("No new account was detected. Complete the sign-in and save the account in XIVLauncher, then try syncing again.", "新しいアカウントが検出されませんでした。XIVLauncherでサインインを完了してアカウントを保存し、もう一度同期してください。"),
        ("No New Account Detected", "新しいアカウントが見つかりません"),
        ("Unable to Add XIVLauncher Account", "XIVLauncherアカウントを追加できません"),
        ("This local program could not be found. Check its path in Settings.", "ローカルプログラムが見つかりません。設定でパスを確認してください。"),
        ("Unable to open program", "プログラムを開けません"),
        ("This shortcut has an invalid URL. Check the URL in Settings.", "このショートカットのURLが無効です。設定でURLを確認してください。"),
        ("Unable to open website", "ウェブサイトを開けません"),
        ("To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.", "誤削除を防ぐため、Ctrl + Shiftを押しながら削除をクリックしてください。"),
        ("Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.", "削除をキャンセルしました。削除が実行されるまでCtrl + Shiftを押し続けてください。"),
        ("Confirm OTP Secret Deletion", "OTPシークレットの削除を確認"),
        ("Continue?", "続行しますか？"),
        ("Enhancer did not detect a new account within five minutes. Your existing accounts were not modified.\n\nFinish signing in and save the account in XIVLauncher, then try syncing again.", "5分以内に新しいアカウントを検出できませんでした。既存のアカウントは変更されていません。\n\nXIVLauncherでサインインを完了してアカウントを保存し、もう一度同期してください。")
,
        ("Yes", "はい"),
        ("No", "いいえ"),
        ("Enabled", "有効"),
        ("No account selected.", "アカウントが選択されていません。"),
        ("Account: {0}\nXIVLauncher password saved: {1}\nXIVLauncher OTP: {2}\nSteam service account: {3}", "アカウント：{0}\nXIVLauncherのパスワード保存：{1}\nXIVLauncher OTP：{2}\nSteamサービスアカウント：{3}"),
        ("OTP secret configured", "OTPシークレット設定済み"),
        ("OTP enabled (manual entry available)", "OTP有効（手動入力可）"),
        ("OTP is not enabled in XIVLauncher", "XIVLauncherでOTPは有効になっていません"),
        ("No game process is running", "ゲームプロセスは実行されていません"),
        ("Logging in; waiting for the game process...", "ログイン中：ゲームプロセスを待機しています..."),
        ("Waiting for this account's FFXIV game process to start...", "このアカウントのFFXIVゲームプロセスの起動を待っています..."),
        ("No game process tracked by Enhancer.", "Enhancerはゲームプロセスを追跡していません。"),
        ("FFXIV Running · {0}", "FFXIV実行中 · {0}"),
        ("PID {0}", "PID {0}"),
        ("FFXIV Running · PID {0} · {1} · {2}", "FFXIV実行中 · PID {0} · {1} · {2}"),
        ("Synced {0} account(s)", "{0}件のアカウントを同期しました"),
        ("Synced {0} account(s). Account passwords remain managed by XIVLauncher.", "{0}件のアカウントを同期しました。パスワードは引き続きXIVLauncherが管理します。"),
        ("Secret not saved; enter the code manually during login", "シークレット未保存：ログイン時にコードを手動入力してください"),
        ("OTP is not configured", "OTPが設定されていません"),
        ("{0} seconds until refresh", "更新まであと{0}秒"),
        ("Select an account first, then choose the Dalamud plugin profile for that account.", "まずアカウントを選択し、そのアカウントのDalamudプラグインプロファイルを選択してください。"),
        ("Shared settings: use XIVLauncher's current plugins, settings, and shared folders.", "共有設定：XIVLauncherの現在のプラグイン、設定、共有フォルダーを使用します。"),
        ("This profile could not be found. Reverted to shared settings.", "このプロファイルが見つかりません。共有設定に戻しました。"),
        ("Isolated environment: {0}. During login, XIVLauncher will be instructed not to load shared Dalamud. Enhancer will then load this profile into the account's game process. Installed plugins, standard devPlugins, plugin settings, UI, and VFS will all use this isolated data.", "分離環境：{0}。ログイン時にXIVLauncherへ共有Dalamudを読み込まないよう指示し、Enhancerがこのプロファイルをアカウントのゲームプロセスに読み込みます。インストール済みプラグイン、標準devPlugins、プラグイン設定、UI、VFSはすべてこの分離データを使用します。"),
        ("Sync XIVLauncher Accounts", "XIVLauncherアカウントを同期"),
        ("Local program path", "ローカルプログラムのパス")
,
        ("Account {0} was added to XIVLauncher and synced with Enhancer.", "アカウント {0} をXIVLauncherに追加し、Enhancerと同期しました。")
,
        ("FFLogs", "FFLogs（戦闘ログ解析）"),
        ("https://... or local program path", "https://... またはローカルプログラムのパス"),
        ("Shortcut URL or local program path", "ショートカットURLまたはローカルプログラムのパス")
,
        ("Checking for the latest Beta...", "最新のベータ版を確認しています..."),
        ("Beta is up to date ({0}).", "ベータ版は最新です（{0}）。"),
        ("Current Beta {0} is up to date.", "現在のベータ版 {0} は最新です。"),
        ("Beta update failed: {0}", "ベータ版の更新に失敗しました：{0}"),
        ("Beta update failed. Your current version has not been changed.\n\n{0}", "ベータ版の更新に失敗しました。現在のバージョンは変更されていません。\n\n{0}"),
        ("Beta Update", "ベータ版の更新"),
        ("Beta Update Failed", "ベータ版の更新に失敗")
,
        ("XIVLauncher was closed before a new account was added. The Add Account button is ready again.", "新しいアカウントが追加される前にXIVLauncherが終了しました。アカウント追加ボタンを再び使用できます。")
,
        ("Open the official XIVLauncher without auto-login to manage its settings and accounts.", "XIVLauncherの設定やアカウントを管理するため、自動ログインせずに公式XIVLauncherを開きます。"),
        ("Opened XIVLauncher without logging in.", "XIVLauncherをログインせずに開きました。"),
        ("Unable to open XIVLauncher", "XIVLauncherを開けません"),
        ("Unable to open XIVLauncher: {0}", "XIVLauncherを開けません：{0}")
,
        ("Google Authenticator Import", "Google Authenticatorからインポート"),
        ("Import an exported Google Authenticator QR code or paste its migration link. Images and secrets are processed locally.", "エクスポートしたGoogle AuthenticatorのQRコードを読み込むか、移行リンクを貼り付けてください。画像と秘密鍵はこのPC内で処理されます。"),
        ("Migration Link", "移行リンク"),
        ("Paste from Clipboard", "クリップボードから貼り付け"),
        ("Parse Link", "リンクを解析"),
        ("Import QR Image(s)", "QR画像をインポート"),
        ("Imported Entries", "インポートした項目"),
        ("Select a compatible entry to load its key into the Base32 field below.", "対応する項目を選択すると、下のBase32欄に鍵が入力されます。"),
        ("All QR decoding is performed locally. No QR images or OTP secrets are uploaded.", "QRコードの解析はすべてこのPC内で行われます。画像やOTP秘密鍵がアップロードされることはありません。"),
        ("Only the selected entry will be linked to the current XIVLauncher account. Other entries are not changed. You can also enter a Base32 key manually.", "選択した項目だけが現在のXIVLauncherアカウントに関連付けられます。他の項目は変更されません。Base32鍵を手動入力することもできます。"),
        ("Ready to import", "インポート可能"),
        ("Not compatible: {0}", "互換性がありません：{0}"),
        ("Unnamed OTP entry", "名前のないOTP項目"),
        ("Algorithm: {0} · {1} digits · {2} ({3}s)", "アルゴリズム：{0} · {1}桁 · {2}（{3}秒）"),
        ("Found {0} OTP entries. {1} are compatible with Enhancer.", "{0}件のOTP項目が見つかりました。{1}件がEnhancerに対応しています。"),
        ("No compatible entries were found. Enhancer currently supports TOTP, SHA-1, 6 digits and a 30-second period.", "対応する項目がありません。Enhancerは現在、TOTP、SHA-1、6桁、30秒間隔に対応しています。"),
        ("The clipboard does not contain an otpauth-migration link.", "クリップボードにotpauth-migrationリンクがありません。"),
        ("No Google Authenticator migration QR code was found in the selected image.", "選択した画像にGoogle Authenticatorの移行QRコードが見つかりません。"),
        ("The QR image is too large to process safely.", "QR画像が大きすぎるため安全に処理できません。"),
        ("This QR export is incomplete. Found {0} of {1} QR codes.", "QRエクスポートが不完全です。{1}個中{0}個のQRコードが見つかりました。"),
        ("QR images from different multi-part exports cannot be combined. Import one export at a time.", "異なる複数パートのエクスポートQR画像は結合できません。一度に1つのエクスポートをインポートしてください。"),
        ("A QR batch segment was selected more than once. Remove duplicate images.", "QRバッチの一部が重複して選択されています。重複画像を削除してください。"),
        ("This entry uses HOTP. Enhancer currently supports time-based TOTP only.", "この項目はHOTPです。Enhancerは現在、時間ベースのTOTPのみをサポートしています。"),
        ("This entry uses {0}. Enhancer currently supports SHA-1 only.", "この項目は{0}を使用しています。Enhancerは現在SHA-1のみをサポートしています。"),
        ("This entry uses {0}-digit codes. Enhancer currently supports 6-digit codes only.", "この項目は{0}桁のコードを使用しています。Enhancerは現在6桁のみをサポートしています。"),
        ("This entry uses a {0}-second period. Enhancer currently supports 30-second codes only.", "この項目は{0}秒間隔です。Enhancerは現在30秒間隔のみをサポートしています。"),
        ("The OTP secret is shorter or longer than the key size supported by Enhancer.", "OTP秘密鍵の長さがEnhancerの対応範囲外です。"),
        ("Reading QR images locally...", "QR画像をこのPC内で解析しています..."),
        ("Unable to import QR data: {0}", "QRデータをインポートできません：{0}"),
        ("Too many QR images were selected. Select one Google Authenticator export at a time.", "QR画像が多すぎます。一度に1つのGoogle Authenticatorエクスポートを選択してください。"),
        ("Paste QR Image (Ctrl+V)", "QR画像を貼り付け（Ctrl+V）"),
        ("Tip: Copy a QR image and press Ctrl+V anywhere in this window.", "QR画像をコピーして、このウィンドウ内のどこかでCtrl+Vを押してください。"),
        ("No QR image is available in the clipboard. Copy a QR Code image first.", "クリップボードにQR画像がありません。先にQRコード画像をコピーしてください。"),
        ("Unable to paste QR image: {0}", "QR画像を貼り付けられません：{0}")
    );

    private static readonly Dictionary<string, string> GermanText = CreateMap(
        ("Settings", "Einstellungen"),
        ("XIVLauncher", "XIVLauncher"),
        ("Executable Path", "Programmpfad"),
        ("Detect / Install", "Erkennen / Installieren"),
        ("Browse...", "Durchsuchen..."),
        ("Open Folder", "Ordner öffnen"),
        ("Close the XIVLauncher instance started by Enhancer when the game exits", "Die von Enhancer gestartete XIVLauncher-Instanz schließen, wenn das Spiel beendet wird"),
        ("Only the XIVLauncher instance linked to that game process is affected. FFXIV and launchers for other accounts are not affected.", "Nur die mit diesem Spielprozess verknüpfte XIVLauncher-Instanz ist betroffen. FFXIV und Launcher anderer Konten bleiben unberührt."),
        ("Updates", "Updates"),
        ("Check whether a new version of FFXIV Launcher Enhancer is available.", "Prüfen, ob eine neue Version von FFXIV Launcher Enhancer verfügbar ist."),
        ("Sync XIVLauncher Accounts Now", "XIVLauncher-Konten jetzt synchronisieren"),
        ("Accounts are synced automatically when Enhancer starts. Use this button to manually reload them when needed.", "Konten werden beim Start von Enhancer automatisch synchronisiert. Mit dieser Schaltfläche kannst du sie bei Bedarf neu laden."),
        ("Check for updates and notify me when the app starts", "Beim Start der App nach Updates suchen und mich benachrichtigen"),
        ("Check for Updates", "Nach Updates suchen"),
        ("You can re-enable update notifications here after choosing Never Remind.", "Nachdem du „Nie erinnern“ gewählt hast, kannst du Updatebenachrichtigungen hier wieder aktivieren."),
        ("Beta Channel", "Beta-Kanal"),
        ("Enable the Beta channel (try features before their stable release)", "Beta-Kanal aktivieren (Funktionen vor der stabilen Veröffentlichung testen)"),
        ("Back Up Data & Install Latest Beta", "Daten sichern und neueste Beta installieren"),
        ("Return to Stable", "Zur stabilen Version zurückkehren"),
        ("Restore Backup & Return to Stable", "Sicherung wiederherstellen und zur stabilen Version zurückkehren"),
        ("Before installing Beta, Enhancer backs up its settings, isolated plugin profiles, and game session records. Beta is installed in a separate folder and will not overwrite Stable.", "Vor der Beta-Installation sichert Enhancer die Einstellungen, getrennten Pluginprofile und Spielsitzungsdaten. Die Beta wird in einem eigenen Ordner installiert und überschreibt die stabile Version nicht."),
        ("No valid Stable backup was found.", "Es wurde keine gültige Sicherung der stabilen Version gefunden."),
        ("This restores the Stable settings and plugin profiles backed up before switching to Beta, then launches Stable. Beta data remains in its separate folder and is not merged into Stable.", "Die vor dem Wechsel zur Beta gesicherten Einstellungen und Pluginprofile der stabilen Version werden wiederhergestellt und anschließend gestartet. Beta-Daten bleiben im separaten Ordner und werden nicht übernommen."),
        ("Shortcuts", "Verknüpfungen"),
        ("Manage every shortcut in one place. Choose a recommended website or add your own custom link.", "Verwalte alle Verknüpfungen an einem Ort. Wähle eine empfohlene Website oder füge einen eigenen Link hinzu."),
        ("Button Label", "Schaltflächenname"),
        ("Add Shortcut", "Verknüpfung hinzufügen"),
        ("Select a recommended website or create a custom shortcut.", "Wähle eine empfohlene Website oder erstelle eine eigene Verknüpfung."),
        ("Custom Shortcut", "Eigene Verknüpfung"),
        ("Custom", "Benutzerdefiniert"),
        ("Mog Station", "Mog Station"),
        ("FFXIV Online Store", "FFXIV Online Store"),
        ("The Lodestone (Official Database)", "The Lodestone (offizielle Datenbank)"),
        ("Universalis (Market Prices)", "Universalis (Marktpreise)"),
        ("Garland Tools (Database)", "Garland Tools (Datenbank)"),
        ("Teamcraft (Crafting Tool)", "Teamcraft (Handwerkstool)"),
        ("Huiji Wiki (Chinese Database)", "Huiji Wiki (chinesische Datenbank)"),
        ("Huiji Wiki", "Huiji Wiki"),
        ("FFLogs (Combat Log Analysis)", "FFLogs (Kampflog-Analyse)"),
        ("＋ Add Shortcut", "＋ Verknüpfung hinzufügen"),
        ("Shortcut Display Name", "Anzeigename der Verknüpfung"),
        ("Custom Shortcut URL (https://...)", "URL der eigenen Verknüpfung (https://...)"),
        ("Only http:// and https:// URLs are accepted. Changes are saved when you click Save Settings.", "Es sind nur http://- und https://-Adressen zulässig. Änderungen werden mit „Einstellungen speichern“ übernommen."),
        ("Cancel", "Abbrechen"),
        ("Save Settings", "Einstellungen speichern"),
        ("Built-in Shortcut Settings", "Einstellungen der integrierten Verknüpfungen"),
        ("Recommended", "Empfohlen"),
        ("Custom URL", "Eigene URL"),
        ("Disabled", "Deaktiviert"),
        ("Delete", "Löschen"),
        ("Settings saved.", "Einstellungen gespeichert."),
        ("FFXIV Launcher Enhancer", "FFXIV Launcher Enhancer"),
        ("FFXIV Launcher Enhancer Settings", "Einstellungen für FFXIV Launcher Enhancer"),
        ("A companion utility for XIVLauncher", "Ein Zusatzprogramm für XIVLauncher"),
        ("XIVLauncher Accounts", "XIVLauncher-Konten"),
        ("Not synced yet", "Noch nicht synchronisiert"),
        ("Add an account in XIVLauncher first.", "Füge zuerst ein Konto in XIVLauncher hinzu."),
        ("Account & OTP", "Konto & OTP"),
        ("Select an account on the left", "Wähle links ein Konto aus"),
        ("No game process tracked for this account.", "Für dieses Konto wird kein Spielprozess erfasst."),
        ("Dalamud Plugin Profile", "Dalamud-Pluginprofil"),
        ("Manage...", "Verwalten..."),
        ("Shared mode uses XIVLauncher's current plugins and settings.", "Im gemeinsamen Modus werden die aktuellen Plugins und Einstellungen von XIVLauncher verwendet."),
        ("Show OTP", "OTP anzeigen"),
        ("Hide OTP", "OTP ausblenden"),
        ("One-Time Password", "Einmalpasswort"),
        ("Copy Code", "Code kopieren"),
        ("Generated from the saved secret, or enter manually at login", "Wird aus dem gespeicherten Secret erzeugt oder kann bei der Anmeldung manuell eingegeben werden."),
        ("＋ Add Account Info", "＋ Kontoinformation hinzufügen"),
        ("Saved Account Info", "Gespeicherte Kontoinformationen"),
        ("Delete Account Info (Ctrl + Shift)", "Kontoinformation löschen (Strg + Umschalt)"),
        ("Launch Game", "Spiel starten"),
        ("Select the launch mode for this session", "Startmodus für diese Sitzung auswählen"),
        ("Open XIVLauncher (No Login)", "XIVLauncher öffnen (ohne Anmeldung)"),
        ("Force Close & Relaunch（8 秒）", "Beenden erzwingen und neu starten (8 Sek.)"),
        ("Normal", "Normal"),
        ("Disable Dalamud", "Dalamud deaktivieren"),
        ("Disable All Plugins", "Alle Plugins deaktivieren"),
        ("Checking XIVLauncher...", "XIVLauncher wird geprüft..."),
        ("Language", "Sprache"),
        ("Choose the display language for FFXIV Launcher Enhancer.", "Wähle die Anzeigesprache für FFXIV Launcher Enhancer."),
        ("English", "English"),
        ("Traditional Chinese", "Traditionelles Chinesisch"),
        ("Update Beta", "Beta aktualisieren"),
        ("Add or update the OTP secret for the selected XIVLauncher account. The secret is securely stored in Windows Credential Manager and does not modify XIVLauncher's login data.", "Füge das OTP-Geheimnis für das ausgewählte XIVLauncher-Konto hinzu oder aktualisiere es. Es wird sicher im Windows-Anmeldeinformationsspeicher abgelegt und ändert keine XIVLauncher-Anmeldedaten."),
        ("To delete this account's OTP secret, hold Ctrl + Shift while clicking the button below.", "Halte beim Klicken auf die Schaltfläche unten Strg + Umschalt gedrückt, um das OTP-Geheimnis dieses Kontos zu löschen."),
        ("Add Account Info", "Kontoinformation hinzufügen"),
        ("ACCOUNT SETUP", "KONTOEINRICHTUNG"),
        ("Link an OTP secret to the currently selected XIVLauncher account.", "Verknüpfe ein OTP-Geheimnis mit dem ausgewählten XIVLauncher-Konto."),
        ("OTP Secret Key (Base32)", "OTP-Geheimschlüssel (Base32)"),
        ("The secret is stored securely in Windows Credential Manager and scoped to this XIVLauncher account ID. It is not written to regular settings or used to modify your XIVLauncher password.", "Das Geheimnis wird sicher im Windows-Anmeldeinformationsspeicher für diese XIVLauncher-Konto-ID abgelegt. Es wird weder in normalen Einstellungen gespeichert noch zum Ändern deines XIVLauncher-Passworts verwendet."),
        ("This account already has an OTP secret. Saving a new one will replace it.", "Für dieses Konto ist bereits ein OTP-Geheimnis gespeichert. Ein neues ersetzt das vorhandene."),
        ("Save Account Info", "Kontoinformation speichern"),
        ("Dalamud Plugin Profile Management", "Dalamud-Pluginprofilverwaltung"),
        ("Create isolated plugin environments for different accounts. Shared mode uses XIVLauncher's current Dalamud data.", "Erstelle getrennte Pluginumgebungen für verschiedene Konten. Im gemeinsamen Modus werden die aktuellen Dalamud-Daten von XIVLauncher verwendet."),
        ("Existing Profiles", "Vorhandene Profile"),
        ("+ New Profile", "+ Neues Profil"),
        ("Select a profile or create a new one.", "Wähle ein Profil aus oder erstelle ein neues."),
        ("Profile Details", "Profildetails"),
        ("Profile Name", "Profilname"),
        ("Description", "Beschreibung"),
        ("This profile stores installed plugins, dev plugins, dalamudConfig.json, pluginConfigs, UI positions, and VFS data separately.", "Dieses Profil speichert installierte Plugins, Entwicklungsplugins, dalamudConfig.json, pluginConfigs, UI-Positionen und VFS-Daten getrennt."),
        ("Note: When cloning a profile, the standard devPlugins directory is copied and redirected to the new profile. External directories referenced by Dalamud remain unchanged.", "Hinweis: Beim Klonen wird der standardmäßige devPlugins-Ordner kopiert und auf das neue Profil umgestellt. Externe, von Dalamud verwendete Ordner bleiben unverändert."),
        ("Save Name / Description", "Name / Beschreibung speichern"),
        ("Delete Profile", "Profil löschen"),
        ("Create Dalamud Profile", "Dalamud-Profil erstellen"),
        ("Description (Optional)", "Beschreibung (optional)"),
        ("Creation Method", "Erstellungsmethode"),
        ("Choose Empty to create a clean Dalamud environment with no installed plugins or settings. Choose another source to copy its plugins and settings.", "Wähle „Leer“, um eine saubere Dalamud-Umgebung ohne installierte Plugins oder Einstellungen zu erstellen. Wähle eine andere Quelle, um deren Plugins und Einstellungen zu kopieren."),
        ("Close all FFXIV game processes before cloning a profile to avoid copying plugin data while it is being written.", "Schließe vor dem Klonen eines Profils alle FFXIV-Spielprozesse, damit keine gerade geschriebenen Plugindaten kopiert werden."),
        ("Create Profile", "Profil erstellen"),
        ("Back", "Zurück"),
        ("Done", "Fertig"),
        ("Error Details", "Fehlerdetails"),
        ("ERROR DETAILS", "FEHLERDETAILS"),
        ("Select the error text below, or press Ctrl+A to select all and Ctrl+C to copy.", "Wähle den Fehlertext aus oder drücke Strg+A zum Auswählen und Strg+C zum Kopieren."),
        ("Copy Error Details", "Fehlerdetails kopieren"),
        ("Close", "Schließen"),
        ("FFXIV Launcher Enhancer Updates", "Updates für FFXIV Launcher Enhancer"),
        ("UPDATE AVAILABLE", "UPDATE VERFÜGBAR"),
        ("A New Enhancer Version Is Available", "Eine neue Enhancer-Version ist verfügbar"),
        ("What's New", "Neuerungen"),
        ("Update now or skip this version. If you choose Never Remind, you can still check manually under Settings → Updates.", "Aktualisiere jetzt oder überspringe diese Version. Mit „Nie erinnern“ kannst du weiterhin unter Einstellungen → Updates manuell suchen."),
        ("Never Remind", "Nie erinnern"),
        ("Skip This Version", "Diese Version überspringen"),
        ("Update Now", "Jetzt aktualisieren"),
        ("General", "Allgemein"),
        ("Interface", "Oberfläche"),
        ("Theme", "Thema"),
        ("Choose between dark and light.", "Wähle zwischen dunklem und hellem Design."),
        ("Dark", "Dunkel"),
        ("Light", "Hell"),
        ("Updates & Beta", "Updates und Beta"),
        ("Hold Ctrl + Shift to unlock shortcut deletion.", "Halte Ctrl + Umschalt gedrückt, um Verknüpfungen löschen zu können."),
        ("Shortcut Color", "Farbe der Verknüpfung"),
        ("Local Program", "Lokales Programm"),
        ("Browse Program...", "Programm auswählen..."),
        ("Start with game", "Mit dem Spiel starten"),
        ("Enter a valid hex color, such as #7256D8.", "Gib einen gültigen Hex-Farbcode ein, zum Beispiel #7256D8."),
        ("Invalid Shortcut Color", "Ungültige Verknüpfungsfarbe"),
        ("Web shortcuts use http:// or https://. Local programs can be opened here or started with the game.", "Web-Verknüpfungen müssen http:// oder https:// verwenden. Lokale Programme können hier geöffnet oder mit dem Spiel gestartet werden."),
        ("Press the launch button again to close this account's existing game processes.", "Drücke die Startschaltfläche erneut, um die laufenden Spielprozesse dieses Kontos zu beenden."),
        ("Choose an existing local program and enter a shortcut name.", "Wähle ein vorhandenes lokales Programm aus und gib einen Namen für die Verknüpfung ein."),
        ("Unable to Add Shortcut", "Verknüpfung kann nicht hinzugefügt werden"),
        ("This local program has already been added.", "Dieses lokale Programm wurde bereits hinzugefügt."),
        ("Enter a shortcut name.", "Gib einen Namen für die Verknüpfung ein."),
        ("Enter a valid http:// or https:// URL.", "Gib eine gültige http://- oder https://-URL ein."),
        ("Invalid Website Shortcut", "Ungültige Web-Verknüpfung"),
        ("Select an existing local program path.", "Wähle einen vorhandenen Pfad zu einem lokalen Programm aus."),
        ("Invalid Local Program", "Ungültiges lokales Programm"),
        ("A shortcut name must be 1–36 characters.", "Der Name der Verknüpfung muss 1 bis 36 Zeichen lang sein."),
        ("Invalid Shortcut", "Ungültige Verknüpfung"),
        ("＋ Add XIVLauncher Account", "＋ XIVLauncher-Konto hinzufügen"),
        ("Hold Ctrl + Shift to arm deletion.", "Zum Aktivieren des Löschens Ctrl + Shift gedrückt halten."),
        ("Opening XIVLauncher. Sign in there and save the new account; Enhancer will detect it automatically.", "XIVLauncher wird geöffnet. Melde dich dort an und speichere das neue Konto. Enhancer erkennt es automatisch."),
        ("No new account was detected. Complete the sign-in and save the account in XIVLauncher, then try syncing again.", "Es wurde kein neues Konto erkannt. Schließe die Anmeldung in XIVLauncher ab, speichere das Konto und versuche erneut zu synchronisieren."),
        ("No New Account Detected", "Kein neues Konto erkannt"),
        ("Unable to Add XIVLauncher Account", "XIVLauncher-Konto kann nicht hinzugefügt werden"),
        ("This local program could not be found. Check its path in Settings.", "Dieses lokale Programm wurde nicht gefunden. Überprüfe den Pfad in den Einstellungen."),
        ("Unable to open program", "Programm kann nicht geöffnet werden"),
        ("This shortcut has an invalid URL. Check the URL in Settings.", "Diese Verknüpfung hat eine ungültige URL. Überprüfe die URL in den Einstellungen."),
        ("Unable to open website", "Website kann nicht geöffnet werden"),
        ("To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.", "Halte beim Klicken auf Löschen Ctrl + Shift gedrückt, um versehentliches Löschen zu verhindern."),
        ("Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.", "Löschen abgebrochen. Halte Ctrl + Shift gedrückt, bis der Löschvorgang ausgeführt wird."),
        ("Confirm OTP Secret Deletion", "Löschen des OTP-Schlüssels bestätigen"),
        ("Continue?", "Fortfahren?"),
        ("Enhancer did not detect a new account within five minutes. Your existing accounts were not modified.\n\nFinish signing in and save the account in XIVLauncher, then try syncing again.", "Enhancer hat innerhalb von fünf Minuten kein neues Konto erkannt. Deine vorhandenen Konten wurden nicht geändert.\n\nSchließe die Anmeldung in XIVLauncher ab, speichere das Konto und versuche erneut zu synchronisieren.")
,
        ("Yes", "Ja"),
        ("No", "Nein"),
        ("Enabled", "Aktiviert"),
        ("No account selected.", "Kein Konto ausgewählt."),
        ("Account: {0}\nXIVLauncher password saved: {1}\nXIVLauncher OTP: {2}\nSteam service account: {3}", "Konto: {0}\nXIVLauncher-Passwort gespeichert: {1}\nXIVLauncher-OTP: {2}\nSteam-Servicekonto: {3}"),
        ("OTP secret configured", "OTP-Schlüssel eingerichtet"),
        ("OTP enabled (manual entry available)", "OTP aktiviert (manuelle Eingabe möglich)"),
        ("OTP is not enabled in XIVLauncher", "OTP ist in XIVLauncher nicht aktiviert"),
        ("No game process is running", "Kein Spielprozess läuft"),
        ("Logging in; waiting for the game process...", "Anmeldung läuft; warte auf den Spielprozess..."),
        ("Waiting for this account's FFXIV game process to start...", "Warte darauf, dass der FFXIV-Spielprozess dieses Kontos startet..."),
        ("No game process tracked by Enhancer.", "Enhancer verfolgt derzeit keinen Spielprozess."),
        ("FFXIV Running · {0}", "FFXIV läuft · {0}"),
        ("PID {0}", "PID {0}"),
        ("FFXIV Running · PID {0} · {1} · {2}", "FFXIV läuft · PID {0} · {1} · {2}"),
        ("Synced {0} account(s)", "{0} Konto/Konten synchronisiert"),
        ("Synced {0} account(s). Account passwords remain managed by XIVLauncher.", "{0} Konto/Konten synchronisiert. Passwörter werden weiterhin von XIVLauncher verwaltet."),
        ("Secret not saved; enter the code manually during login", "Schlüssel nicht gespeichert; gib den Code bei der Anmeldung manuell ein"),
        ("OTP is not configured", "OTP ist nicht eingerichtet"),
        ("{0} seconds until refresh", "Aktualisierung in {0} Sekunden"),
        ("Select an account first, then choose the Dalamud plugin profile for that account.", "Wähle zuerst ein Konto und anschließend das Dalamud-Pluginprofil für dieses Konto aus."),
        ("Shared settings: use XIVLauncher's current plugins, settings, and shared folders.", "Gemeinsame Einstellungen: Aktuelle Plugins, Einstellungen und gemeinsame Ordner von XIVLauncher verwenden."),
        ("This profile could not be found. Reverted to shared settings.", "Dieses Profil wurde nicht gefunden. Zu den gemeinsamen Einstellungen zurückgekehrt."),
        ("Isolated environment: {0}. During login, XIVLauncher will be instructed not to load shared Dalamud. Enhancer will then load this profile into the account's game process. Installed plugins, standard devPlugins, plugin settings, UI, and VFS will all use this isolated data.", "Isolierte Umgebung: {0}. Bei der Anmeldung wird XIVLauncher angewiesen, das gemeinsame Dalamud nicht zu laden. Enhancer lädt dieses Profil anschließend in den Spielprozess des Kontos. Installierte Plugins, standardmäßige devPlugins, Plugin-Einstellungen, UI und VFS verwenden diese isolierten Daten."),
        ("Sync XIVLauncher Accounts", "XIVLauncher-Konten synchronisieren"),
        ("Local program path", "Pfad zum lokalen Programm")
,
        ("Account {0} was added to XIVLauncher and synced with Enhancer.", "Konto {0} wurde zu XIVLauncher hinzugefügt und mit Enhancer synchronisiert.")
,
        ("FFLogs", "FFLogs (Kampflog-Analyse)"),
        ("https://... or local program path", "https://... oder Pfad zum lokalen Programm"),
        ("Shortcut URL or local program path", "Shortcut-URL oder Pfad zum lokalen Programm")
,
        ("Checking for the latest Beta...", "Suche nach der neuesten Beta-Version..."),
        ("Beta is up to date ({0}).", "Die Beta-Version ist aktuell ({0})."),
        ("Current Beta {0} is up to date.", "Die aktuelle Beta-Version {0} ist auf dem neuesten Stand."),
        ("Beta update failed: {0}", "Beta-Update fehlgeschlagen: {0}"),
        ("Beta update failed. Your current version has not been changed.\n\n{0}", "Das Beta-Update ist fehlgeschlagen. Deine aktuelle Version wurde nicht geändert.\n\n{0}"),
        ("Beta Update", "Beta-Update"),
        ("Beta Update Failed", "Beta-Update fehlgeschlagen")
,
        ("XIVLauncher was closed before a new account was added. The Add Account button is ready again.", "XIVLauncher wurde geschlossen, bevor ein neues Konto hinzugefügt wurde. Die Schaltfläche zum Hinzufügen ist wieder verfügbar.")
,
        ("Open the official XIVLauncher without auto-login to manage its settings and accounts.", "Öffnet den offiziellen XIVLauncher ohne automatische Anmeldung, um Einstellungen und Konten zu verwalten."),
        ("Opened XIVLauncher without logging in.", "XIVLauncher wurde ohne Anmeldung geöffnet."),
        ("Unable to open XIVLauncher", "XIVLauncher konnte nicht geöffnet werden"),
        ("Unable to open XIVLauncher: {0}", "XIVLauncher konnte nicht geöffnet werden: {0}")
,
        ("Google Authenticator Import", "Google-Authenticator-Import"),
        ("Import an exported Google Authenticator QR code or paste its migration link. Images and secrets are processed locally.", "Importiere einen exportierten Google-Authenticator-QR-Code oder füge den Migrationslink ein. Bilder und Geheimnisse werden lokal verarbeitet."),
        ("Migration Link", "Migrationslink"),
        ("Paste from Clipboard", "Aus Zwischenablage einfügen"),
        ("Parse Link", "Link analysieren"),
        ("Import QR Image(s)", "QR-Bild(er) importieren"),
        ("Imported Entries", "Importierte Einträge"),
        ("Select a compatible entry to load its key into the Base32 field below.", "Wähle einen kompatiblen Eintrag aus, um seinen Schlüssel in das Base32-Feld unten zu laden."),
        ("All QR decoding is performed locally. No QR images or OTP secrets are uploaded.", "Die QR-Decodierung erfolgt vollständig lokal. QR-Bilder oder OTP-Geheimnisse werden nicht hochgeladen."),
        ("Only the selected entry will be linked to the current XIVLauncher account. Other entries are not changed. You can also enter a Base32 key manually.", "Nur der ausgewählte Eintrag wird mit dem aktuellen XIVLauncher-Konto verknüpft. Andere Einträge bleiben unverändert. Du kannst auch einen Base32-Schlüssel manuell eingeben."),
        ("Ready to import", "Bereit zum Import"),
        ("Not compatible: {0}", "Nicht kompatibel: {0}"),
        ("Unnamed OTP entry", "Unbenannter OTP-Eintrag"),
        ("Algorithm: {0} · {1} digits · {2} ({3}s)", "Algorithmus: {0} · {1} Stellen · {2} ({3}s)"),
        ("Found {0} OTP entries. {1} are compatible with Enhancer.", "{0} OTP-Einträge gefunden. {1} sind mit Enhancer kompatibel."),
        ("No compatible entries were found. Enhancer currently supports TOTP, SHA-1, 6 digits and a 30-second period.", "Keine kompatiblen Einträge gefunden. Enhancer unterstützt derzeit TOTP, SHA-1, 6 Stellen und ein 30-Sekunden-Intervall."),
        ("The clipboard does not contain an otpauth-migration link.", "Die Zwischenablage enthält keinen otpauth-migration-Link."),
        ("No Google Authenticator migration QR code was found in the selected image.", "Im ausgewählten Bild wurde kein Google-Authenticator-Migrations-QR-Code gefunden."),
        ("The QR image is too large to process safely.", "Das QR-Bild ist zu groß für eine sichere Verarbeitung."),
        ("This QR export is incomplete. Found {0} of {1} QR codes.", "Dieser QR-Export ist unvollständig. {0} von {1} QR-Codes gefunden."),
        ("QR images from different multi-part exports cannot be combined. Import one export at a time.", "QR-Bilder aus verschiedenen mehrteiligen Exporten können nicht kombiniert werden. Importiere jeweils nur einen Export."),
        ("A QR batch segment was selected more than once. Remove duplicate images.", "Ein QR-Batch-Teil wurde mehrfach ausgewählt. Entferne doppelte Bilder."),
        ("This entry uses HOTP. Enhancer currently supports time-based TOTP only.", "Dieser Eintrag verwendet HOTP. Enhancer unterstützt derzeit nur zeitbasiertes TOTP."),
        ("This entry uses {0}. Enhancer currently supports SHA-1 only.", "Dieser Eintrag verwendet {0}. Enhancer unterstützt derzeit nur SHA-1."),
        ("This entry uses {0}-digit codes. Enhancer currently supports 6-digit codes only.", "Dieser Eintrag verwendet {0}-stellige Codes. Enhancer unterstützt derzeit nur 6-stellige Codes."),
        ("This entry uses a {0}-second period. Enhancer currently supports 30-second codes only.", "Dieser Eintrag verwendet ein {0}-Sekunden-Intervall. Enhancer unterstützt derzeit nur 30 Sekunden."),
        ("The OTP secret is shorter or longer than the key size supported by Enhancer.", "Das OTP-Geheimnis ist kürzer oder länger als die von Enhancer unterstützte Schlüssellänge."),
        ("Reading QR images locally...", "QR-Bilder werden lokal gelesen..."),
        ("Unable to import QR data: {0}", "QR-Daten konnten nicht importiert werden: {0}"),
        ("Too many QR images were selected. Select one Google Authenticator export at a time.", "Zu viele QR-Bilder ausgewählt. Wähle jeweils nur einen Google-Authenticator-Export aus."),
        ("Paste QR Image (Ctrl+V)", "QR-Bild einfügen (Strg+V)"),
        ("Tip: Copy a QR image and press Ctrl+V anywhere in this window.", "Tipp: Kopiere ein QR-Bild und drücke Strg+V an einer beliebigen Stelle in diesem Fenster."),
        ("No QR image is available in the clipboard. Copy a QR Code image first.", "Kein QR-Bild in der Zwischenablage. Kopiere zuerst ein QR-Code-Bild."),
        ("Unable to paste QR image: {0}", "QR-Bild konnte nicht eingefügt werden: {0}")
    );

    private static readonly Dictionary<string, string> FrenchText = CreateMap(
        ("Settings", "Paramètres"),
        ("XIVLauncher", "XIVLauncher"),
        ("Executable Path", "Chemin de l’exécutable"),
        ("Detect / Install", "Détecter / Installer"),
        ("Browse...", "Parcourir..."),
        ("Open Folder", "Ouvrir le dossier"),
        ("Close the XIVLauncher instance started by Enhancer when the game exits", "Fermer l’instance de XIVLauncher lancée par Enhancer à la fermeture du jeu"),
        ("Only the XIVLauncher instance linked to that game process is affected. FFXIV and launchers for other accounts are not affected.", "Seule l’instance de XIVLauncher liée à ce processus de jeu est concernée. FFXIV et les lanceurs des autres comptes ne sont pas affectés."),
        ("Updates", "Mises à jour"),
        ("Check whether a new version of FFXIV Launcher Enhancer is available.", "Vérifier si une nouvelle version de FFXIV Launcher Enhancer est disponible."),
        ("Sync XIVLauncher Accounts Now", "Synchroniser les comptes XIVLauncher"),
        ("Accounts are synced automatically when Enhancer starts. Use this button to manually reload them when needed.", "Les comptes sont synchronisés au démarrage d’Enhancer. Utilisez ce bouton pour les recharger si nécessaire."),
        ("Check for updates and notify me when the app starts", "Rechercher des mises à jour au démarrage et m’en avertir"),
        ("Check for Updates", "Rechercher des mises à jour"),
        ("You can re-enable update notifications here after choosing Never Remind.", "Vous pouvez réactiver les notifications ici après avoir choisi « Ne plus rappeler »."),
        ("Beta Channel", "Canal bêta"),
        ("Enable the Beta channel (try features before their stable release)", "Activer le canal bêta (essayer les fonctionnalités avant leur sortie stable)"),
        ("Back Up Data & Install Latest Beta", "Sauvegarder les données et installer la dernière bêta"),
        ("Return to Stable", "Revenir à la version stable"),
        ("Restore Backup & Return to Stable", "Restaurer la sauvegarde et revenir à la version stable"),
        ("Before installing Beta, Enhancer backs up its settings, isolated plugin profiles, and game session records. Beta is installed in a separate folder and will not overwrite Stable.", "Avant d’installer la bêta, Enhancer sauvegarde ses paramètres, ses profils de plugins isolés et ses sessions de jeu. La bêta est installée dans un dossier distinct et ne remplace pas la version stable."),
        ("No valid Stable backup was found.", "Aucune sauvegarde valide de la version stable n’a été trouvée."),
        ("This restores the Stable settings and plugin profiles backed up before switching to Beta, then launches Stable. Beta data remains in its separate folder and is not merged into Stable.", "Cette opération restaure les paramètres et profils de plugins sauvegardés avant le passage en bêta, puis lance la version stable. Les données bêta restent dans leur dossier séparé."),
        ("Shortcuts", "Raccourcis"),
        ("Manage every shortcut in one place. Choose a recommended website or add your own custom link.", "Gérez tous vos raccourcis au même endroit. Choisissez un site recommandé ou ajoutez votre propre lien."),
        ("Button Label", "Libellé du bouton"),
        ("Add Shortcut", "Ajouter un raccourci"),
        ("Select a recommended website or create a custom shortcut.", "Choisissez un site recommandé ou créez un raccourci personnalisé."),
        ("Custom Shortcut", "Raccourci personnalisé"),
        ("Custom", "Personnalisé"),
        ("Mog Station", "Mog Station"),
        ("FFXIV Online Store", "Boutique en ligne FFXIV"),
        ("The Lodestone (Official Database)", "The Lodestone (base de données officielle)"),
        ("Universalis (Market Prices)", "Universalis (prix du marché)"),
        ("Garland Tools (Database)", "Garland Tools (base de données)"),
        ("Teamcraft (Crafting Tool)", "Teamcraft (outil d’artisanat)"),
        ("Huiji Wiki (Chinese Database)", "Huiji Wiki (base de données chinoise)"),
        ("Huiji Wiki", "Huiji Wiki"),
        ("FFLogs (Combat Log Analysis)", "FFLogs (analyse des journaux de combat)"),
        ("＋ Add Shortcut", "＋ Ajouter un raccourci"),
        ("Shortcut Display Name", "Nom affiché du raccourci"),
        ("Custom Shortcut URL (https://...)", "URL du raccourci personnalisé (https://...)"),
        ("Only http:// and https:// URLs are accepted. Changes are saved when you click Save Settings.", "Seules les URL http:// et https:// sont acceptées. Cliquez sur « Enregistrer les paramètres » pour appliquer les changements."),
        ("Cancel", "Annuler"),
        ("Save Settings", "Enregistrer les paramètres"),
        ("Built-in Shortcut Settings", "Paramètres des raccourcis intégrés"),
        ("Recommended", "Recommandé"),
        ("Custom URL", "URL personnalisée"),
        ("Disabled", "Désactivé"),
        ("Delete", "Supprimer"),
        ("Settings saved.", "Paramètres enregistrés."),
        ("FFXIV Launcher Enhancer", "FFXIV Launcher Enhancer"),
        ("FFXIV Launcher Enhancer Settings", "Paramètres de FFXIV Launcher Enhancer"),
        ("A companion utility for XIVLauncher", "Un utilitaire compagnon pour XIVLauncher"),
        ("XIVLauncher Accounts", "Comptes XIVLauncher"),
        ("Not synced yet", "Pas encore synchronisé"),
        ("Add an account in XIVLauncher first.", "Ajoutez d’abord un compte dans XIVLauncher."),
        ("Account & OTP", "Compte et OTP"),
        ("Select an account on the left", "Sélectionnez un compte à gauche"),
        ("No game process tracked for this account.", "Aucun processus de jeu n’est suivi pour ce compte."),
        ("Dalamud Plugin Profile", "Profil de plugins Dalamud"),
        ("Manage...", "Gérer..."),
        ("Shared mode uses XIVLauncher's current plugins and settings.", "Le mode partagé utilise les plugins et paramètres actuels de XIVLauncher."),
        ("Show OTP", "Afficher l’OTP"),
        ("Hide OTP", "Masquer l’OTP"),
        ("One-Time Password", "Mot de passe à usage unique"),
        ("Copy Code", "Copier le code"),
        ("Generated from the saved secret, or enter manually at login", "Généré à partir du secret enregistré, ou saisissez-le manuellement lors de la connexion."),
        ("＋ Add Account Info", "＋ Ajouter les informations du compte"),
        ("Saved Account Info", "Informations de compte enregistrées"),
        ("Delete Account Info (Ctrl + Shift)", "Supprimer les informations du compte (Ctrl + Maj)"),
        ("Launch Game", "Lancer le jeu"),
        ("Select the launch mode for this session", "Sélectionnez le mode de lancement pour cette session"),
        ("Open XIVLauncher (No Login)", "Ouvrir XIVLauncher (sans connexion)"),
        ("Force Close & Relaunch（8 秒）", "Forcer la fermeture et relancer (8 s)"),
        ("Normal", "Normal"),
        ("Disable Dalamud", "Désactiver Dalamud"),
        ("Disable All Plugins", "Désactiver tous les plugins"),
        ("Checking XIVLauncher...", "Vérification de XIVLauncher..."),
        ("Language", "Langue"),
        ("Choose the display language for FFXIV Launcher Enhancer.", "Choisissez la langue d’affichage de FFXIV Launcher Enhancer."),
        ("English", "English"),
        ("Traditional Chinese", "Chinois traditionnel"),
        ("Update Beta", "Mettre à jour la bêta"),
        ("Add or update the OTP secret for the selected XIVLauncher account. The secret is securely stored in Windows Credential Manager and does not modify XIVLauncher's login data.", "Ajoutez ou mettez à jour le secret OTP du compte XIVLauncher sélectionné. Il est conservé dans le Gestionnaire d’identifiants Windows et ne modifie pas les informations de connexion."),
        ("To delete this account's OTP secret, hold Ctrl + Shift while clicking the button below.", "Pour supprimer le secret OTP de ce compte, maintenez Ctrl + Maj en cliquant sur le bouton ci-dessous."),
        ("Add Account Info", "Ajouter les informations du compte"),
        ("ACCOUNT SETUP", "CONFIGURATION DU COMPTE"),
        ("Link an OTP secret to the currently selected XIVLauncher account.", "Associez un secret OTP au compte XIVLauncher sélectionné."),
        ("OTP Secret Key (Base32)", "Clé secrète OTP (Base32)"),
        ("The secret is stored securely in Windows Credential Manager and scoped to this XIVLauncher account ID. It is not written to regular settings or used to modify your XIVLauncher password.", "Le secret est conservé en sécurité dans le Gestionnaire d’identifiants Windows et associé à l’identifiant de ce compte XIVLauncher. Il n’est pas écrit dans les paramètres ordinaires et ne modifie pas votre mot de passe."),
        ("This account already has an OTP secret. Saving a new one will replace it.", "Ce compte possède déjà un secret OTP. L’enregistrement d’un nouveau secret le remplacera."),
        ("Save Account Info", "Enregistrer les informations du compte"),
        ("Dalamud Plugin Profile Management", "Gestion des profils de plugins Dalamud"),
        ("Create isolated plugin environments for different accounts. Shared mode uses XIVLauncher's current Dalamud data.", "Créez des environnements de plugins isolés pour chaque compte. Le mode partagé utilise les données Dalamud actuelles de XIVLauncher."),
        ("Existing Profiles", "Profils existants"),
        ("+ New Profile", "+ Nouveau profil"),
        ("Select a profile or create a new one.", "Sélectionnez un profil ou créez-en un."),
        ("Profile Details", "Détails du profil"),
        ("Profile Name", "Nom du profil"),
        ("Description", "Description"),
        ("This profile stores installed plugins, dev plugins, dalamudConfig.json, pluginConfigs, UI positions, and VFS data separately.", "Ce profil conserve séparément les plugins installés, les plugins de développement, dalamudConfig.json, pluginConfigs, les positions de l’interface et les données VFS."),
        ("Note: When cloning a profile, the standard devPlugins directory is copied and redirected to the new profile. External directories referenced by Dalamud remain unchanged.", "Remarque : lors du clonage, le dossier devPlugins standard est copié et redirigé vers le nouveau profil. Les dossiers externes référencés par Dalamud restent inchangés."),
        ("Save Name / Description", "Enregistrer le nom / la description"),
        ("Delete Profile", "Supprimer le profil"),
        ("Create Dalamud Profile", "Créer un profil Dalamud"),
        ("Description (Optional)", "Description (facultatif)"),
        ("Creation Method", "Méthode de création"),
        ("Choose Empty to create a clean Dalamud environment with no installed plugins or settings. Choose another source to copy its plugins and settings.", "Choisissez « Vide » pour créer un environnement Dalamud sans plugins ni paramètres. Choisissez une autre source pour copier ses plugins et ses paramètres."),
        ("Close all FFXIV game processes before cloning a profile to avoid copying plugin data while it is being written.", "Fermez tous les processus de jeu FFXIV avant de cloner un profil afin de ne pas copier des données de plugins en cours d’écriture."),
        ("Create Profile", "Créer le profil"),
        ("Back", "Retour"),
        ("Done", "Terminé"),
        ("Error Details", "Détails de l’erreur"),
        ("ERROR DETAILS", "DÉTAILS DE L’ERREUR"),
        ("Select the error text below, or press Ctrl+A to select all and Ctrl+C to copy.", "Sélectionnez le texte de l’erreur ci-dessous, ou appuyez sur Ctrl+A puis Ctrl+C pour le copier."),
        ("Copy Error Details", "Copier les détails de l’erreur"),
        ("Close", "Fermer"),
        ("FFXIV Launcher Enhancer Updates", "Mises à jour de FFXIV Launcher Enhancer"),
        ("UPDATE AVAILABLE", "MISE À JOUR DISPONIBLE"),
        ("A New Enhancer Version Is Available", "Une nouvelle version d’Enhancer est disponible"),
        ("What's New", "Nouveautés"),
        ("Update now or skip this version. If you choose Never Remind, you can still check manually under Settings → Updates.", "Mettez à jour maintenant ou ignorez cette version. Même avec « Ne plus rappeler », vous pouvez vérifier les mises à jour dans Paramètres → Mises à jour."),
        ("Never Remind", "Ne plus rappeler"),
        ("Skip This Version", "Ignorer cette version"),
        ("Update Now", "Mettre à jour"),
        ("General", "Général"),
        ("Interface", "Interface"),
        ("Theme", "Thème"),
        ("Choose between dark and light.", "Choisissez entre un thème sombre et clair."),
        ("Dark", "Sombre"),
        ("Light", "Clair"),
        ("Updates & Beta", "Mises à jour et bêta"),
        ("Hold Ctrl + Shift to unlock shortcut deletion.", "Maintenez Ctrl + Maj enfoncés pour déverrouiller la suppression des raccourcis."),
        ("Shortcut Color", "Couleur du raccourci"),
        ("Local Program", "Programme local"),
        ("Browse Program...", "Parcourir les programmes..."),
        ("Start with game", "Lancer avec le jeu"),
        ("Enter a valid hex color, such as #7256D8.", "Saisissez un code hexadécimal valide, par exemple #7256D8."),
        ("Invalid Shortcut Color", "Couleur de raccourci non valide"),
        ("Web shortcuts use http:// or https://. Local programs can be opened here or started with the game.", "Les raccourcis Web doivent utiliser http:// ou https://. Vous pouvez ouvrir un programme local ici ou le lancer avec le jeu."),
        ("Press the launch button again to close this account's existing game processes.", "Appuyez de nouveau sur le bouton de lancement pour fermer les processus de jeu déjà ouverts avec ce compte."),
        ("Choose an existing local program and enter a shortcut name.", "Choisissez un programme local existant et saisissez un nom de raccourci."),
        ("Unable to Add Shortcut", "Impossible d’ajouter le raccourci"),
        ("This local program has already been added.", "Ce programme local a déjà été ajouté."),
        ("Enter a shortcut name.", "Saisissez un nom de raccourci."),
        ("Enter a valid http:// or https:// URL.", "Saisissez une URL http:// ou https:// valide."),
        ("Invalid Website Shortcut", "Raccourci Web non valide"),
        ("Select an existing local program path.", "Sélectionnez un chemin vers un programme local existant."),
        ("Invalid Local Program", "Programme local non valide"),
        ("A shortcut name must be 1–36 characters.", "Le nom du raccourci doit comporter de 1 à 36 caractères."),
        ("Invalid Shortcut", "Raccourci non valide"),
        ("＋ Add XIVLauncher Account", "＋ Ajouter un compte XIVLauncher"),
        ("Hold Ctrl + Shift to arm deletion.", "Maintenez Ctrl + Shift pour activer la suppression."),
        ("Opening XIVLauncher. Sign in there and save the new account; Enhancer will detect it automatically.", "Ouverture de XIVLauncher. Connectez-vous et enregistrez le nouveau compte dans le lanceur ; Enhancer le détectera automatiquement."),
        ("No new account was detected. Complete the sign-in and save the account in XIVLauncher, then try syncing again.", "Aucun nouveau compte détecté. Terminez la connexion et enregistrez le compte dans XIVLauncher, puis relancez la synchronisation."),
        ("No New Account Detected", "Aucun nouveau compte détecté"),
        ("Unable to Add XIVLauncher Account", "Impossible d’ajouter le compte XIVLauncher"),
        ("This local program could not be found. Check its path in Settings.", "Ce programme local est introuvable. Vérifiez son chemin dans les paramètres."),
        ("Unable to open program", "Impossible d’ouvrir le programme"),
        ("This shortcut has an invalid URL. Check the URL in Settings.", "L’URL de ce raccourci est invalide. Vérifiez-la dans les paramètres."),
        ("Unable to open website", "Impossible d’ouvrir le site Web"),
        ("To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.", "Pour éviter toute suppression accidentelle, maintenez Ctrl + Shift en cliquant sur Supprimer."),
        ("Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.", "Suppression annulée. Maintenez Ctrl + Shift jusqu’à l’exécution de la suppression."),
        ("Confirm OTP Secret Deletion", "Confirmer la suppression du secret OTP"),
        ("Continue?", "Continuer ?"),
        ("Enhancer did not detect a new account within five minutes. Your existing accounts were not modified.\n\nFinish signing in and save the account in XIVLauncher, then try syncing again.", "Enhancer n’a détecté aucun nouveau compte en cinq minutes. Vos comptes existants n’ont pas été modifiés.\n\nTerminez la connexion dans XIVLauncher, enregistrez le compte et réessayez la synchronisation.")
,
        ("Yes", "Oui"),
        ("No", "Non"),
        ("Enabled", "Activé"),
        ("No account selected.", "Aucun compte sélectionné."),
        ("Account: {0}\nXIVLauncher password saved: {1}\nXIVLauncher OTP: {2}\nSteam service account: {3}", "Compte : {0}\nMot de passe XIVLauncher enregistré : {1}\nOTP XIVLauncher : {2}\nCompte de service Steam : {3}"),
        ("OTP secret configured", "Secret OTP configuré"),
        ("OTP enabled (manual entry available)", "OTP activé (saisie manuelle disponible)"),
        ("OTP is not enabled in XIVLauncher", "L’OTP n’est pas activé dans XIVLauncher"),
        ("No game process is running", "Aucun processus de jeu en cours"),
        ("Logging in; waiting for the game process...", "Connexion en cours ; en attente du processus de jeu..."),
        ("Waiting for this account's FFXIV game process to start...", "En attente du démarrage du processus FFXIV de ce compte..."),
        ("No game process tracked by Enhancer.", "Aucun processus de jeu n’est suivi par Enhancer."),
        ("FFXIV Running · {0}", "FFXIV en cours · {0}"),
        ("PID {0}", "PID {0}"),
        ("FFXIV Running · PID {0} · {1} · {2}", "FFXIV en cours · PID {0} · {1} · {2}"),
        ("Synced {0} account(s)", "{0} compte(s) synchronisé(s)"),
        ("Synced {0} account(s). Account passwords remain managed by XIVLauncher.", "{0} compte(s) synchronisé(s). Les mots de passe restent gérés par XIVLauncher."),
        ("Secret not saved; enter the code manually during login", "Secret non enregistré ; saisissez le code manuellement lors de la connexion"),
        ("OTP is not configured", "L’OTP n’est pas configuré"),
        ("{0} seconds until refresh", "Actualisation dans {0} secondes"),
        ("Select an account first, then choose the Dalamud plugin profile for that account.", "Sélectionnez d’abord un compte, puis le profil de plugins Dalamud correspondant."),
        ("Shared settings: use XIVLauncher's current plugins, settings, and shared folders.", "Paramètres partagés : utiliser les plugins, paramètres et dossiers partagés actuels de XIVLauncher."),
        ("This profile could not be found. Reverted to shared settings.", "Profil introuvable. Retour aux paramètres partagés."),
        ("Isolated environment: {0}. During login, XIVLauncher will be instructed not to load shared Dalamud. Enhancer will then load this profile into the account's game process. Installed plugins, standard devPlugins, plugin settings, UI, and VFS will all use this isolated data.", "Environnement isolé : {0}. Lors de la connexion, XIVLauncher ne chargera pas le Dalamud partagé. Enhancer chargera ensuite ce profil dans le processus de jeu du compte. Les plugins installés, devPlugins standard, paramètres des plugins, interface et VFS utiliseront ces données isolées."),
        ("Sync XIVLauncher Accounts", "Synchroniser les comptes XIVLauncher"),
        ("Local program path", "Chemin du programme local")
,
        ("Account {0} was added to XIVLauncher and synced with Enhancer.", "Le compte {0} a été ajouté à XIVLauncher et synchronisé avec Enhancer.")
,
        ("FFLogs", "FFLogs (analyse des journaux de combat)"),
        ("https://... or local program path", "https://... ou chemin du programme local"),
        ("Shortcut URL or local program path", "URL du raccourci ou chemin du programme local")
,
        ("Checking for the latest Beta...", "Recherche de la dernière version bêta..."),
        ("Beta is up to date ({0}).", "La version bêta est à jour ({0})."),
        ("Current Beta {0} is up to date.", "La version bêta actuelle {0} est à jour."),
        ("Beta update failed: {0}", "Échec de la mise à jour bêta : {0}"),
        ("Beta update failed. Your current version has not been changed.\n\n{0}", "Échec de la mise à jour bêta. Votre version actuelle n’a pas été modifiée.\n\n{0}"),
        ("Beta Update", "Mise à jour bêta"),
        ("Beta Update Failed", "Échec de la mise à jour bêta")
,
        ("XIVLauncher was closed before a new account was added. The Add Account button is ready again.", "XIVLauncher a été fermé avant l’ajout d’un nouveau compte. Le bouton d’ajout est de nouveau disponible.")
,
        ("Open the official XIVLauncher without auto-login to manage its settings and accounts.", "Ouvre le XIVLauncher officiel sans connexion automatique pour gérer ses paramètres et ses comptes."),
        ("Opened XIVLauncher without logging in.", "XIVLauncher a été ouvert sans connexion."),
        ("Unable to open XIVLauncher", "Impossible d’ouvrir XIVLauncher"),
        ("Unable to open XIVLauncher: {0}", "Impossible d’ouvrir XIVLauncher : {0}")
,
        ("Google Authenticator Import", "Importer Google Authenticator"),
        ("Import an exported Google Authenticator QR code or paste its migration link. Images and secrets are processed locally.", "Importez un QR code Google Authenticator exporté ou collez son lien de migration. Les images et secrets sont traités localement."),
        ("Migration Link", "Lien de migration"),
        ("Paste from Clipboard", "Coller depuis le presse-papiers"),
        ("Parse Link", "Analyser le lien"),
        ("Import QR Image(s)", "Importer des images QR"),
        ("Imported Entries", "Entrées importées"),
        ("Select a compatible entry to load its key into the Base32 field below.", "Sélectionnez une entrée compatible pour charger sa clé dans le champ Base32 ci-dessous."),
        ("All QR decoding is performed locally. No QR images or OTP secrets are uploaded.", "Le décodage des QR codes est effectué localement. Aucune image ni aucun secret OTP n’est envoyé."),
        ("Only the selected entry will be linked to the current XIVLauncher account. Other entries are not changed. You can also enter a Base32 key manually.", "Seule l’entrée sélectionnée sera associée au compte XIVLauncher actuel. Les autres entrées ne seront pas modifiées. Vous pouvez aussi saisir une clé Base32 manuellement."),
        ("Ready to import", "Prêt à importer"),
        ("Not compatible: {0}", "Incompatible : {0}"),
        ("Unnamed OTP entry", "Entrée OTP sans nom"),
        ("Algorithm: {0} · {1} digits · {2} ({3}s)", "Algorithme : {0} · {1} chiffres · {2} ({3}s)"),
        ("Found {0} OTP entries. {1} are compatible with Enhancer.", "{0} entrées OTP trouvées. {1} sont compatibles avec Enhancer."),
        ("No compatible entries were found. Enhancer currently supports TOTP, SHA-1, 6 digits and a 30-second period.", "Aucune entrée compatible trouvée. Enhancer prend actuellement en charge TOTP, SHA-1, 6 chiffres et une période de 30 secondes."),
        ("The clipboard does not contain an otpauth-migration link.", "Le presse-papiers ne contient aucun lien otpauth-migration."),
        ("No Google Authenticator migration QR code was found in the selected image.", "Aucun QR code de migration Google Authenticator n’a été trouvé dans l’image sélectionnée."),
        ("The QR image is too large to process safely.", "L’image QR est trop volumineuse pour être traitée en toute sécurité."),
        ("This QR export is incomplete. Found {0} of {1} QR codes.", "Cet export QR est incomplet. {0} QR codes sur {1} trouvés."),
        ("QR images from different multi-part exports cannot be combined. Import one export at a time.", "Les QR codes de plusieurs exports en plusieurs parties ne peuvent pas être combinés. Importez un seul export à la fois."),
        ("A QR batch segment was selected more than once. Remove duplicate images.", "Un segment du lot QR a été sélectionné plusieurs fois. Supprimez les images en double."),
        ("This entry uses HOTP. Enhancer currently supports time-based TOTP only.", "Cette entrée utilise HOTP. Enhancer prend actuellement uniquement en charge TOTP basé sur le temps."),
        ("This entry uses {0}. Enhancer currently supports SHA-1 only.", "Cette entrée utilise {0}. Enhancer prend actuellement uniquement en charge SHA-1."),
        ("This entry uses {0}-digit codes. Enhancer currently supports 6-digit codes only.", "Cette entrée utilise des codes à {0} chiffres. Enhancer prend actuellement uniquement en charge 6 chiffres."),
        ("This entry uses a {0}-second period. Enhancer currently supports 30-second codes only.", "Cette entrée utilise une période de {0} secondes. Enhancer prend actuellement uniquement en charge 30 secondes."),
        ("The OTP secret is shorter or longer than the key size supported by Enhancer.", "Le secret OTP est plus court ou plus long que la taille de clé prise en charge par Enhancer."),
        ("Reading QR images locally...", "Lecture locale des images QR..."),
        ("Unable to import QR data: {0}", "Impossible d’importer les données QR : {0}"),
        ("Too many QR images were selected. Select one Google Authenticator export at a time.", "Trop d’images QR sélectionnées. Sélectionnez un seul export Google Authenticator à la fois."),
        ("Paste QR Image (Ctrl+V)", "Coller l’image QR (Ctrl+V)"),
        ("Tip: Copy a QR image and press Ctrl+V anywhere in this window.", "Conseil : copiez une image QR et appuyez sur Ctrl+V n’importe où dans cette fenêtre."),
        ("No QR image is available in the clipboard. Copy a QR Code image first.", "Aucune image QR dans le presse-papiers. Copiez d’abord une image QR Code."),
        ("Unable to paste QR image: {0}", "Impossible de coller l’image QR : {0}")
    );

    private static readonly Dictionary<string, string> TraditionalChineseText = CreateMap(
        ("Settings", "設定"),
        ("XIVLauncher", "XIVLauncher"),
        ("Executable Path", "執行檔路徑"),
        ("Detect / Install", "自動偵測／安裝"),
        ("Browse...", "瀏覽..."),
        ("Open Folder", "開啟資料夾"),
        ("Close the XIVLauncher instance started by Enhancer when the game exits", "遊戲結束時，關閉由 Enhancer 啟動的 XIVLauncher"),
        ("Only the XIVLauncher instance linked to that game process is affected. FFXIV and launchers for other accounts are not affected.", "只會關閉與該遊戲程序關聯的 XIVLauncher，不影響 FFXIV 或其他帳號的啟動器。"),
        ("Updates", "更新"),
        ("Check whether a new version of FFXIV Launcher Enhancer is available.", "檢查 FFXIV Launcher Enhancer 是否有新版本。"),
        ("Sync XIVLauncher Accounts Now", "立即同步 XIVLauncher 帳號"),
        ("Accounts are synced automatically when Enhancer starts. Use this button to manually reload them when needed.", "Enhancer 啟動時會自動同步帳號。需要時可使用此按鈕重新載入。"),
        ("Check for updates and notify me when the app starts", "程式啟動時檢查更新並通知我"),
        ("Check for Updates", "檢查更新"),
        ("You can re-enable update notifications here after choosing Never Remind.", "選擇「不再提醒」後，可在此重新啟用更新通知。"),
        ("Beta Channel", "測試版通道"),
        ("Enable the Beta channel (try features before their stable release)", "啟用測試版通道（提前體驗正式版發布前的功能）"),
        ("Back Up Data & Install Latest Beta", "備份資料並安裝最新測試版"),
        ("Return to Stable", "返回正式版"),
        ("Restore Backup & Return to Stable", "還原備份並返回正式版"),
        ("Before installing Beta, Enhancer backs up its settings, isolated plugin profiles, and game session records. Beta is installed in a separate folder and will not overwrite Stable.", "安裝測試版前，會先備份 Enhancer 的設定、隔離插件設定檔與程序紀錄。測試版會安裝在獨立資料夾，不會覆蓋正式版。"),
        ("No valid Stable backup was found.", "找不到有效的正式版備份。"),
        ("This restores the Stable settings and plugin profiles backed up before switching to Beta, then launches Stable. Beta data remains in its separate folder and is not merged into Stable.", "執行後會還原切換測試版前的正式版設定與插件設定檔，再啟動正式版。測試版資料會留在獨立資料夾，不會混入正式版。"),
        ("Shortcuts", "捷徑"),
        ("Manage every shortcut in one place. Choose a recommended website or add your own custom link.", "在同一處管理所有捷徑。選擇推薦網站或新增自訂連結。"),
        ("Button Label", "按鈕標籤"),
        ("Add Shortcut", "新增捷徑"),
        ("Select a recommended website or create a custom shortcut.", "選擇推薦網站，或建立自訂捷徑。"),
        ("Custom Shortcut", "自訂捷徑"),
        ("Custom", "自訂"),
        ("Mog Station", "莫古站"),
        ("FFXIV Online Store", "水晶商城"),
        ("The Lodestone (Official Database)", "The Lodestone（官方資料庫）"),
        ("Universalis (Market Prices)", "Universalis（市場價格）"),
        ("Garland Tools (Database)", "Garland Tools（資料庫）"),
        ("Teamcraft (Crafting Tool)", "Teamcraft（製作工具）"),
        ("Huiji Wiki (Chinese Database)", "灰機 Wiki（中文資料庫）"),
        ("Huiji Wiki", "灰機 Wiki"),
        ("FFLogs (Combat Log Analysis)", "FFLogs（戰鬥紀錄分析）"),
        ("＋ Add Shortcut", "＋ 新增捷徑"),
        ("Shortcut Display Name", "捷徑顯示名稱"),
        ("Custom Shortcut URL (https://...)", "自訂捷徑網址（https://...）"),
        ("Only http:// and https:// URLs are accepted. Changes are saved when you click Save Settings.", "僅接受 http:// 與 https:// 網址。按下「儲存設定」後套用變更。"),
        ("Cancel", "取消"),
        ("Save Settings", "儲存設定"),
        ("Built-in Shortcut Settings", "內建捷徑設定"),
        ("Recommended", "推薦"),
        ("Custom URL", "自訂網址"),
        ("Disabled", "停用"),
        ("Delete", "刪除"),
        ("Settings saved.", "設定已儲存。"),
        ("FFXIV Launcher Enhancer", "FFXIV Launcher Enhancer"),
        ("FFXIV Launcher Enhancer Settings", "FFXIV Launcher Enhancer 設定"),
        ("A companion utility for XIVLauncher", "XIVLauncher 的輔助工具"),
        ("XIVLauncher Accounts", "XIVLauncher 帳號"),
        ("Not synced yet", "尚未同步"),
        ("Add an account in XIVLauncher first.", "請先在 XIVLauncher 中新增帳號。"),
        ("Account & OTP", "帳號與 OTP"),
        ("Select an account on the left", "請從左側選擇帳號"),
        ("No game process tracked for this account.", "目前沒有追蹤此帳號的遊戲程序。"),
        ("Dalamud Plugin Profile", "Dalamud 插件設定檔"),
        ("Manage...", "管理..."),
        ("Shared mode uses XIVLauncher's current plugins and settings.", "共用模式會使用 XIVLauncher 目前的插件與設定。"),
        ("Show OTP", "顯示 OTP"),
        ("Hide OTP", "隱藏 OTP"),
        ("One-Time Password", "一次性密碼"),
        ("Copy Code", "複製驗證碼"),
        ("Generated from the saved secret, or enter manually at login", "根據已儲存的密鑰產生，也可在登入時手動輸入。"),
        ("＋ Add Account Info", "＋ 新增帳號資訊"),
        ("Saved Account Info", "已儲存的帳號資訊"),
        ("Delete Account Info (Ctrl + Shift)", "刪除帳號資訊（Ctrl + Shift）"),
        ("Launch Game", "啟動遊戲"),
        ("Select the launch mode for this session", "選擇此工作階段的啟動模式"),
        ("Open XIVLauncher (No Login)", "開啟 XIVLauncher（不登入）"),
        ("Force Close & Relaunch（8 秒）", "強制關閉並重新啟動（8 秒）"),
        ("Normal", "一般模式"),
        ("Disable Dalamud", "停用 Dalamud"),
        ("Disable All Plugins", "停用所有插件"),
        ("Checking XIVLauncher...", "正在檢查 XIVLauncher..."),
        ("Language", "語言"),
        ("Choose the display language for FFXIV Launcher Enhancer.", "選擇 FFXIV Launcher Enhancer 的介面語言。"),
        ("English", "English"),
        ("Traditional Chinese", "繁體中文"),
        ("Update Beta", "更新測試版"),
        ("Add or update the OTP secret for the selected XIVLauncher account. The secret is securely stored in Windows Credential Manager and does not modify XIVLauncher's login data.", "新增或更新所選 XIVLauncher 帳號的 OTP 密鑰。密鑰會安全地保存在 Windows Credential Manager，不會修改 XIVLauncher 的登入資料。"),
        ("To delete this account's OTP secret, hold Ctrl + Shift while clicking the button below.", "若要刪除此帳號的 OTP 密鑰，請按住 Ctrl + Shift，再點擊下方按鈕。"),
        ("Add Account Info", "新增帳號資訊"),
        ("ACCOUNT SETUP", "帳號設定"),
        ("Link an OTP secret to the currently selected XIVLauncher account.", "將 OTP 密鑰連結至目前所選的 XIVLauncher 帳號。"),
        ("OTP Secret Key (Base32)", "OTP 密鑰（Base32）"),
        ("The secret is stored securely in Windows Credential Manager and scoped to this XIVLauncher account ID. It is not written to regular settings or used to modify your XIVLauncher password.", "密鑰會安全地保存在 Windows Credential Manager，並依照此 XIVLauncher 帳號 ID 分開管理。不會寫入一般設定，也不會修改 XIVLauncher 密碼。"),
        ("This account already has an OTP secret. Saving a new one will replace it.", "此帳號已設定 OTP 密鑰。儲存新密鑰會取代現有密鑰。"),
        ("Save Account Info", "儲存帳號資訊"),
        ("Dalamud Plugin Profile Management", "Dalamud 插件設定檔管理"),
        ("Create isolated plugin environments for different accounts. Shared mode uses XIVLauncher's current Dalamud data.", "為不同帳號建立隔離的插件環境。共用模式會使用 XIVLauncher 目前的 Dalamud 資料。"),
        ("Existing Profiles", "現有設定檔"),
        ("+ New Profile", "+ 新增設定檔"),
        ("Select a profile or create a new one.", "選擇設定檔，或建立新的設定檔。"),
        ("Profile Details", "設定檔詳細資料"),
        ("Profile Name", "設定檔名稱"),
        ("Description", "描述"),
        ("This profile stores installed plugins, dev plugins, dalamudConfig.json, pluginConfigs, UI positions, and VFS data separately.", "此設定檔會分別儲存已安裝插件、dev plugins、dalamudConfig.json、pluginConfigs、介面位置及 VFS 資料。"),
        ("Note: When cloning a profile, the standard devPlugins directory is copied and redirected to the new profile. External directories referenced by Dalamud remain unchanged.", "注意：複製設定檔時，標準 devPlugins 資料夾會一併複製，並改為指向新設定檔。Dalamud 引用的外部資料夾不會更動。"),
        ("Save Name / Description", "儲存名稱／描述"),
        ("Delete Profile", "刪除設定檔"),
        ("Create Dalamud Profile", "建立 Dalamud 設定檔"),
        ("Description (Optional)", "描述（選填）"),
        ("Creation Method", "建立方式"),
        ("Choose Empty to create a clean Dalamud environment with no installed plugins or settings. Choose another source to copy its plugins and settings.", "選擇「空白」可建立沒有已安裝插件或設定的 Dalamud 環境；選擇其他來源則會複製其插件和設定。"),
        ("Close all FFXIV game processes before cloning a profile to avoid copying plugin data while it is being written.", "複製設定檔前，請先關閉所有 FFXIV 遊戲程序，避免複製正在寫入的插件資料。"),
        ("Create Profile", "建立設定檔"),
        ("Back", "返回"),
        ("Done", "完成"),
        ("Error Details", "錯誤詳細資料"),
        ("ERROR DETAILS", "錯誤詳細資料"),
        ("Select the error text below, or press Ctrl+A to select all and Ctrl+C to copy.", "選取下方錯誤文字，或按 Ctrl+A 全選後按 Ctrl+C 複製。"),
        ("Copy Error Details", "複製錯誤詳細資料"),
        ("Close", "關閉"),
        ("FFXIV Launcher Enhancer Updates", "FFXIV Launcher Enhancer 更新"),
        ("UPDATE AVAILABLE", "有可用更新"),
        ("A New Enhancer Version Is Available", "有新版 Enhancer 可供更新"),
        ("What's New", "更新內容"),
        ("Update now or skip this version. If you choose Never Remind, you can still check manually under Settings → Updates.", "您可以立即更新或略過此版本。若選擇「不再提醒」，仍可在「設定 → 更新」手動檢查。"),
        ("Never Remind", "不再提醒"),
        ("Skip This Version", "略過此版本"),
        ("Update Now", "立即更新"),
        ("General", "一般"),
        ("Interface", "介面"),
        ("Theme", "主題"),
        ("Choose between dark and light.", "選擇深色或淺色介面主題。"),
        ("Dark", "深色"),
        ("Light", "淺色"),
        ("Updates & Beta", "更新與測試版"),
        ("Hold Ctrl + Shift to unlock shortcut deletion.", "按住 Ctrl + Shift 解鎖捷徑刪除。"),
        ("Shortcut Color", "捷徑顏色"),
        ("Local Program", "本機程式"),
        ("Browse Program...", "瀏覽程式..."),
        ("Start with game", "隨遊戲啟動"),
        ("Enter a valid hex color, such as #7256D8.", "請輸入有效的十六進位色碼，例如 #7256D8。"),
        ("Invalid Shortcut Color", "捷徑顏色無效"),
        ("Web shortcuts use http:// or https://. Local programs can be opened here or started with the game.", "網站捷徑請使用 http:// 或 https://。本機程式可從這裡開啟，也可設定為隨遊戲啟動。"),
        ("Press the launch button again to close this account's existing game processes.", "再次按下啟動按鈕即可關閉此帳號已開啟的遊戲程序。"),
        ("Choose an existing local program and enter a shortcut name.", "請選擇現有的本機程式並輸入捷徑名稱。"),
        ("Unable to Add Shortcut", "無法新增捷徑"),
        ("This local program has already been added.", "此本機程式已新增。"),
        ("Enter a shortcut name.", "請輸入捷徑名稱。"),
        ("Enter a valid http:// or https:// URL.", "請輸入有效的 http:// 或 https:// 網址。"),
        ("Invalid Website Shortcut", "網站捷徑無效"),
        ("Select an existing local program path.", "請選擇現有的本機程式路徑。"),
        ("Invalid Local Program", "本機程式無效"),
        ("A shortcut name must be 1–36 characters.", "捷徑名稱需為 1 至 36 個字元。"),
        ("Invalid Shortcut", "捷徑無效"),
        ("＋ Add XIVLauncher Account", "＋ 新增 XIVLauncher 帳號"),
        ("Hold Ctrl + Shift to arm deletion.", "按住 Ctrl + Shift 以啟用刪除。"),
        ("Opening XIVLauncher. Sign in there and save the new account; Enhancer will detect it automatically.", "正在開啟 XIVLauncher。請在啟動器中登入並儲存新帳號，Enhancer 會自動偵測。"),
        ("No new account was detected. Complete the sign-in and save the account in XIVLauncher, then try syncing again.", "沒有偵測到新帳號。請在 XIVLauncher 完成登入並儲存帳號，再重新同步。"),
        ("No New Account Detected", "未偵測到新帳號"),
        ("Unable to Add XIVLauncher Account", "無法新增 XIVLauncher 帳號"),
        ("This local program could not be found. Check its path in Settings.", "找不到這個本機程式，請至設定檢查程式路徑。"),
        ("Unable to open program", "無法開啟程式"),
        ("This shortcut has an invalid URL. Check the URL in Settings.", "此捷徑的網址無效，請至設定檢查網址。"),
        ("Unable to open website", "無法開啟網站"),
        ("To prevent accidental deletion, hold Ctrl + Shift while clicking Delete.", "為避免誤刪，請按住 Ctrl + Shift 再點擊刪除。"),
        ("Deletion cancelled. Hold Ctrl + Shift until the deletion is executed.", "已取消刪除。請持續按住 Ctrl + Shift，直到刪除程序執行。"),
        ("Confirm OTP Secret Deletion", "確認刪除 OTP 密鑰"),
        ("Continue?", "是否繼續？"),
        ("Enhancer did not detect a new account within five minutes. Your existing accounts were not modified.\n\nFinish signing in and save the account in XIVLauncher, then try syncing again.", "Enhancer 在五分鐘內沒有偵測到新帳號，現有帳號並未受到任何修改。\n\n請在 XIVLauncher 完成登入並儲存帳號，再重新同步。")
,
        ("Yes", "是"),
        ("No", "否"),
        ("Enabled", "已啟用"),
        ("No account selected.", "尚未選擇帳號。"),
        ("Account: {0}\nXIVLauncher password saved: {1}\nXIVLauncher OTP: {2}\nSteam service account: {3}", "帳號：{0}\nXIVLauncher 已儲存密碼：{1}\nXIVLauncher OTP：{2}\nSteam 服務帳號：{3}"),
        ("OTP secret configured", "已設定 OTP 金鑰"),
        ("OTP enabled (manual entry available)", "OTP 已啟用（可手動輸入）"),
        ("OTP is not enabled in XIVLauncher", "XIVLauncher 尚未啟用 OTP"),
        ("No game process is running", "目前沒有遊戲程序執行"),
        ("Logging in; waiting for the game process...", "登入中；正在等待遊戲程序..."),
        ("Waiting for this account's FFXIV game process to start...", "正在等待此帳號的 FFXIV 遊戲程序啟動..."),
        ("No game process tracked by Enhancer.", "Enhancer 目前沒有追蹤此帳號的遊戲程序。"),
        ("FFXIV Running · {0}", "FFXIV 執行中 · {0}"),
        ("PID {0}", "PID {0}"),
        ("FFXIV Running · PID {0} · {1} · {2}", "FFXIV 執行中 · PID {0} · {1} · {2}"),
        ("Synced {0} account(s)", "已同步 {0} 個帳號"),
        ("Synced {0} account(s). Account passwords remain managed by XIVLauncher.", "已同步 {0} 個帳號。帳號密碼仍由 XIVLauncher 管理。"),
        ("Secret not saved; enter the code manually during login", "尚未儲存金鑰；登入時請手動輸入驗證碼"),
        ("OTP is not configured", "尚未設定 OTP"),
        ("{0} seconds until refresh", "距離更新還有 {0} 秒"),
        ("Select an account first, then choose the Dalamud plugin profile for that account.", "請先選擇帳號，再選擇該帳號使用的 Dalamud 插件設定檔。"),
        ("Shared settings: use XIVLauncher's current plugins, settings, and shared folders.", "共用設定：使用 XIVLauncher 目前的插件、設定與共用資料夾。"),
        ("This profile could not be found. Reverted to shared settings.", "找不到此設定檔，已切回共用設定。"),
        ("Isolated environment: {0}. During login, XIVLauncher will be instructed not to load shared Dalamud. Enhancer will then load this profile into the account's game process. Installed plugins, standard devPlugins, plugin settings, UI, and VFS will all use this isolated data.", "隔離環境：{0}。登入時會要求 XIVLauncher 不載入共用 Dalamud，再由 Enhancer 將此設定檔載入該帳號的遊戲程序。已安裝插件、標準 devPlugins、插件設定、介面與 VFS 都會使用這份隔離資料。"),
        ("Sync XIVLauncher Accounts", "同步 XIVLauncher 帳號"),
        ("Local program path", "本機程式路徑")
,
        ("Account {0} was added to XIVLauncher and synced with Enhancer.", "已將帳號 {0} 新增至 XIVLauncher，並與 Enhancer 同步。")
,
        ("FFLogs", "FFLogs（戰鬥紀錄分析）"),
        ("https://... or local program path", "https://... 或本機程式路徑"),
        ("Shortcut URL or local program path", "捷徑網址或本機程式路徑")
,
        ("Checking for the latest Beta...", "正在檢查最新測試版..."),
        ("Beta is up to date ({0}).", "測試版已是最新版本（{0}）。"),
        ("Current Beta {0} is up to date.", "目前 Beta 版本 {0} 已是最新版本。"),
        ("Beta update failed: {0}", "測試版更新失敗：{0}"),
        ("Beta update failed. Your current version has not been changed.\n\n{0}", "測試版更新失敗，目前安裝的版本未受到變更。\n\n{0}"),
        ("Beta Update", "測試版更新"),
        ("Beta Update Failed", "測試版更新失敗")
,
        ("XIVLauncher was closed before a new account was added. The Add Account button is ready again.", "XIVLauncher 已關閉，尚未新增帳號。新增帳號按鈕已恢復，可以再次使用。")
,
        ("Open the official XIVLauncher without auto-login to manage its settings and accounts.", "開啟官方 XIVLauncher（不自動登入），方便管理啟動器與帳號設定。"),
        ("Opened XIVLauncher without logging in.", "已開啟 XIVLauncher（未自動登入）。"),
        ("Unable to open XIVLauncher", "無法開啟 XIVLauncher"),
        ("Unable to open XIVLauncher: {0}", "無法開啟 XIVLauncher：{0}")
,
        ("Google Authenticator Import", "Google Authenticator 匯入"),
        ("Import an exported Google Authenticator QR code or paste its migration link. Images and secrets are processed locally.", "匯入 Google Authenticator 匯出的 QR Code，或貼上遷移連結。圖片與密鑰都會在本機處理。"),
        ("Migration Link", "遷移連結"),
        ("Paste from Clipboard", "從剪貼簿貼上"),
        ("Parse Link", "解析連結"),
        ("Import QR Image(s)", "匯入 QR Code 圖片"),
        ("Imported Entries", "已辨識項目"),
        ("Select a compatible entry to load its key into the Base32 field below.", "選擇相容項目後，密鑰會自動填入下方的 Base32 欄位。"),
        ("All QR decoding is performed locally. No QR images or OTP secrets are uploaded.", "所有 QR Code 都在本機解析，不會上傳圖片或 OTP 密鑰。"),
        ("Only the selected entry will be linked to the current XIVLauncher account. Other entries are not changed. You can also enter a Base32 key manually.", "只有選取的項目會綁定至目前的 XIVLauncher 帳號，其他項目不會變更。也可以手動輸入 Base32 密鑰。"),
        ("Ready to import", "可匯入"),
        ("Not compatible: {0}", "不相容：{0}"),
        ("Unnamed OTP entry", "未命名 OTP 項目"),
        ("Algorithm: {0} · {1} digits · {2} ({3}s)", "演算法：{0} · {1} 位數 · {2}（{3} 秒）"),
        ("Found {0} OTP entries. {1} are compatible with Enhancer.", "找到 {0} 筆 OTP 項目，其中 {1} 筆與 Enhancer 相容。"),
        ("No compatible entries were found. Enhancer currently supports TOTP, SHA-1, 6 digits and a 30-second period.", "找不到相容項目。Enhancer 目前支援 TOTP、SHA-1、6 位數與 30 秒週期。"),
        ("The clipboard does not contain an otpauth-migration link.", "剪貼簿中沒有 otpauth-migration 遷移連結。"),
        ("No Google Authenticator migration QR code was found in the selected image.", "選取的圖片中找不到 Google Authenticator 遷移 QR Code。"),
        ("The QR image is too large to process safely.", "QR 圖片過大，無法安全處理。"),
        ("This QR export is incomplete. Found {0} of {1} QR codes.", "這批 QR 匯出資料不完整，只找到 {0} / {1} 張 QR Code。"),
        ("QR images from different multi-part exports cannot be combined. Import one export at a time.", "不同批次的多張 QR 匯出圖片不能混合，請一次匯入同一批次。"),
        ("A QR batch segment was selected more than once. Remove duplicate images.", "同一張 QR 批次圖片被選取多次，請移除重複圖片。"),
        ("This entry uses HOTP. Enhancer currently supports time-based TOTP only.", "此項目使用 HOTP。Enhancer 目前只支援時間型 TOTP。"),
        ("This entry uses {0}. Enhancer currently supports SHA-1 only.", "此項目使用 {0}。Enhancer 目前只支援 SHA-1。"),
        ("This entry uses {0}-digit codes. Enhancer currently supports 6-digit codes only.", "此項目使用 {0} 位數驗證碼。Enhancer 目前只支援 6 位數。"),
        ("This entry uses a {0}-second period. Enhancer currently supports 30-second codes only.", "此項目使用 {0} 秒週期。Enhancer 目前只支援 30 秒。"),
        ("The OTP secret is shorter or longer than the key size supported by Enhancer.", "OTP 密鑰長度超出 Enhancer 目前支援的範圍。"),
        ("Reading QR images locally...", "正在本機解析 QR 圖片..."),
        ("Unable to import QR data: {0}", "無法匯入 QR 資料：{0}"),
        ("Too many QR images were selected. Select one Google Authenticator export at a time.", "選取的 QR 圖片過多，請一次匯入一批 Google Authenticator 匯出資料。"),
        ("Paste QR Image (Ctrl+V)", "貼上 QR Code 圖片（Ctrl+V）"),
        ("Tip: Copy a QR image and press Ctrl+V anywhere in this window.", "提示：複製 QR Code 圖片後，在此視窗任意位置按 Ctrl+V 即可貼上。"),
        ("No QR image is available in the clipboard. Copy a QR Code image first.", "剪貼簿中沒有 QR 圖片，請先複製 QR Code 圖片。"),
        ("Unable to paste QR image: {0}", "無法貼上 QR 圖片：{0}"),
        ("Fonts", "字體"),
        ("Standalone Font Manager", "獨立字體管理器"),
        ("Manage FFXIV font packs without Dalamud or Penumbra.", "不依賴 Dalamud 或 Penumbra，管理 FFXIV 字體包。"),
        ("Font Generator", "字體產生器"),
        ("Create a font pack from fonts installed on Windows, including CJK glyph coverage.", "使用 Windows 已安裝的字體建立字體包，並可加入中日韓字元支援。"),
        ("For the International client, choose ChnAXIS to add Chinese glyphs; select a Windows font that contains the characters you need.", "國際服請選擇 ChnAXIS 補上中文字元，並選用包含所需字元的 Windows 字體。"),
        ("The official font generator can be installed on demand.", "可按需下載官方字體產生器。"),
        ("Download Font Generator", "下載字體產生器"),
        ("Open Font Generator", "開啟字體產生器"),
        ("Official FontChanger generator v0.0.0.13 is not installed. Enhancer can download and verify it for you.", "尚未安裝官方 FontChanger 產生器 v0.0.0.13。Enhancer 可以自動下載並驗證檔案。"),
        ("Official FontChanger generator is installed and ready.", "官方 FontChanger 產生器已安裝，可以使用。"),
        ("XivAlexander must be loaded by the game and Modding → Enable must be on. This manager only controls TTMP profiles; it does not inject the DLL.", "必須讓遊戲載入 XivAlexander，並開啟 Modding → Enable。此管理器只管理 TTMP 設定檔，不會注入 DLL。"),
        ("Disabling Dalamud or closing the XivAlexander control window does not unload its DLL from an already running game.", "停用 Dalamud 或關閉 XivAlexander 控制視窗，都不會卸載已在遊戲程序中載入的 DLL。"),
        ("XivAlexander Runtime", "XivAlexander 執行環境"),
        ("XivAlexander is required to load these font packs in-game. Install it separately and turn on Modding → Enable. Enhancer will not inject its DLL or enable automatic loading.", "遊戲內載入這些字體包必須使用 XivAlexander。請另外安裝並開啟 Modding → Enable。Enhancer 不會注入 DLL，也不會啟用自動載入。"),
        ("Mod folder: {0}", "Mod 資料夾：{0}"),
        ("Open Mod Folder", "開啟 Mod 資料夾"),
        ("Official XivAlexander Releases", "XivAlexander 官方下載"),
        ("Font Profiles", "字體設定檔"),
        ("Import TTMP2", "匯入 TTMP2"),
        ("Profile name (optional)", "設定檔名稱（選填）"),
        ("Optional display name for the imported font pack", "匯入字體包的顯示名稱（選填）"),
        ("No font profiles imported yet.", "尚未匯入任何字體設定檔。"),
        ("Profiles are shared by game instances using the same XivAlexander data folder. Changes normally require a game restart.", "使用相同 XivAlexander 資料資料夾的遊戲實例會共用這些設定檔。變更通常需要重新啟動遊戲。"),
        ("New profiles are imported disabled. Enable a profile, then restart the game to apply it.", "新匯入的設定檔預設為停用。啟用後請重新啟動遊戲套用。"),
        ("Import Font Pack", "匯入字體包"),
        ("{0} · Imported {1}", "{0} · 匯入時間：{1}"),
        ("Disable", "停用"),
        ("Enable", "啟用"),
        ("Preparing the official font generator and verifying its SHA-256...", "正在準備官方字體產生器並驗證 SHA-256..."),
        ("Downloading the official font generator... {0:P0}", "正在下載官方字體產生器... {0:P0}"),
        ("Font Generator launched. Export your font as a .ttmp2 pack, then import it here.", "字體產生器已啟動。請將字體匯出為 .ttmp2 字體包，再回到此處匯入。"),
        ("Unable to install or open Font Generator: {0}", "無法安裝或開啟字體產生器：{0}"),
        ("Unable to install or open Font Generator.\n\n{0}", "無法安裝或開啟字體產生器。\n\n{0}"),
        ("Imported font profile '{0}'. It is disabled by default; enable it when ready.", "已匯入字體設定檔「{0}」。預設為停用，準備好後再啟用。"),
        ("Unable to import font pack: {0}", "無法匯入字體包：{0}"),
        ("Unable to import this font pack.\n\n{0}", "無法匯入此字體包。\n\n{0}"),
        ("Font profile '{0}' is now {1}. Restart the game to apply the change.", "字體設定檔「{0}」現在為{1}。請重新啟動遊戲套用變更。"),
        ("A game process is running; the change will apply after you restart it.", "目前仍有遊戲程序執行；重新啟動遊戲後才會套用變更。"),
        ("Close all FFXIV game clients before changing font profiles. They share this folder, so profile changes are blocked while any game is running.", "變更字體設定檔前請先關閉所有 FFXIV 遊戲客戶端。由於這些遊戲共用同一資料夾，只要有任一遊戲執行中，就會禁止變更設定檔。"),
        ("Font Profiles In Use", "字體設定檔正在使用中"),
        ("Delete Font Profile", "刪除字體設定檔"),
        ("Delete the font profile '{0}' from the XivAlexander mod folder?", "確定要從 XivAlexander Mod 資料夾刪除字體設定檔「{0}」嗎？"),
        ("Deleted font profile '{0}'.", "已刪除字體設定檔「{0}」。"),
        ("Unable to change font profile", "無法變更字體設定檔"),
        ("Unable to delete font profile", "無法刪除字體設定檔"),
        ("Unable to open the XivAlexander mod folder", "無法開啟 XivAlexander Mod 資料夾"),
        ("Unable to open the official XivAlexander releases page", "無法開啟 XivAlexander 官方下載頁面"),
        ("Font profile is enabled", "字體設定檔已啟用"),
        ("Refresh Status", "重新檢查狀態"),
        ("XivAlexander default runtime config was not found. Status is unknown; a custom config folder may be in use.", "找不到 XivAlexander 預設執行設定檔，因此無法確認狀態；你可能使用了自訂設定資料夾。"),
        ("XivAlexander runtime config could not be read: {0}", "無法讀取 XivAlexander 執行設定：{0}"),
        ("No FFXIV client settings were found in config.runtime.json.", "config.runtime.json 中找不到 FFXIV 客戶端設定。"),
        ("XivAlexander Modding is enabled in {0}/{1} saved client configurations.", "XivAlexander Modding 已在 {0}/{1} 個已儲存的客戶端設定中啟用。"),
        ("This TexToolsMods folder is enabled in {0}/{1} saved client configurations.", "此 TexToolsMods 資料夾已在 {0}/{1} 個客戶端設定中啟用搜尋。"),
        ("Found {0} active TTMP pack(s) not managed by Enhancer. They may override font files in this profile.", "發現 {0} 個非 Enhancer 管理且正在啟用的 TTMP 模組，可能會覆蓋此字體設定檔中的字體檔案。"),
        ("An Enabled profile only removes its disable marker; it does not confirm that XivAlexander loaded the pack.", "設定檔顯示「已啟用」只代表已移除 disable 標記，並不代表 XivAlexander 已成功載入。"),
        ("Disabling Dalamud does not disable XivAlexander. Closing its control window does not unload its DLL from a running game; fully exit FFXIV after changing settings.", "停用 Dalamud 不會停用 XivAlexander。關閉 XivAlexander 控制視窗也不會卸載遊戲中已載入的 DLL；調整設定後必須完全結束 FFXIV 再重新啟動。"),
        ("Native Font Replacement is separate from TTMP profiles and can keep an older font replacement active.", "XivAlexander 原生 Font Replacement 與 TTMP 設定檔彼此獨立；若它仍啟用，舊字體替換就可能持續生效。"),
        ("XivAlexander native Font Replacement is enabled in {0}/{1} saved client configurations.", "XivAlexander 原生 Font Replacement 已在 {0}/{1} 個已儲存的客戶端設定中啟用。"),
        ("XivAlexander font runtime status refreshed.", "已重新檢查 XivAlexander 字體執行狀態。"),
        ("Show details", "顯示詳細資訊"),
        ("Hide details", "收起詳細資訊"),
        ("Runtime status unavailable. Default XivAlexander config was not found.", "無法取得執行狀態：找不到 XivAlexander 預設設定檔。"),
        ("A custom config directory may be in use. This reset button will only change Enhancer-managed profiles unless the default config is present.", "你可能使用自訂設定資料夾。若找不到預設設定檔，還原功能只會停用 Enhancer 管理的字體設定檔。"),
        ("XivAlexander config could not be read. Check the details before resetting fonts.", "無法讀取 XivAlexander 設定，請先查看詳細資訊再還原字體。"),
        ("No FFXIV client settings were found in the XivAlexander config.", "XivAlexander 設定檔中找不到 FFXIV 客戶端設定。"),
        ("Modding {0}/{3}  ·  TTMP paths {1}/{3}  ·  Native fonts {2}/{3}  ·  Enhancer profiles {4}", "Modding {0}/{3}  ·  TTMP 路徑 {1}/{3}  ·  原生字體 {2}/{3}  ·  Enhancer 設定檔 {4}"),
        ("Found {0} active TTMP pack(s) outside Enhancer. These are left untouched by Restore Original Fonts and may still change fonts.", "發現 {0} 個 Enhancer 以外仍啟用的 TTMP 模組。還原功能不會修改它們，因此仍可能影響字體。"),
        ("Restore Original Fonts disables Enhancer-managed profiles and XivAlexander native Font Replacement only. Other TTMP packs and game files are not changed.", "還原原始字體只會停用 Enhancer 管理的設定檔與 XivAlexander 原生 Font Replacement，不會修改其他 TTMP 模組或遊戲檔案。"),
        ("Disabling Dalamud does not unload XivAlexander. Fully exit FFXIV after changing settings, then relaunch the game.", "停用 Dalamud 不會卸載 XivAlexander。更改設定後請完全結束 FFXIV，再重新啟動遊戲。"),
        ("Restore Original Fonts", "還原原始字體"),
        ("This will disable every font profile imported by Enhancer and turn off XivAlexander native Font Replacement. A backup of config.runtime.json will be created before it is changed. Third-party TTMP packs and original game files will not be modified; other active font mods may still affect the result. Continue?", "這會停用所有由 Enhancer 匯入的字體設定檔，並關閉 XivAlexander 原生 Font Replacement。修改前會先備份 config.runtime.json。其他第三方 TTMP 模組與遊戲原始檔案不會被修改，但其他仍啟用的字體模組仍可能影響結果。要繼續嗎？"),
        ("Original font reset complete. Disabled {0} Enhancer profile(s) and {1} native Font Replacement setting(s).", "原始字體還原完成。已停用 {0} 個 Enhancer 字體設定檔與 {1} 個原生 Font Replacement 設定。"),
        ("XivAlexander config backup: {0}", "XivAlexander 設定備份位置：{0}"),
        ("{0} active third-party TTMP pack(s) were left unchanged and may still replace fonts.", "仍有 {0} 個第三方 TTMP 模組未變更，它們可能仍會替換字體。"),
        ("The default XivAlexander config was not found, so only Enhancer-managed profiles were reset. Check whether a custom config directory is in use.", "找不到 XivAlexander 預設設定檔，因此這次只停用了 Enhancer 管理的字體設定檔。請確認是否使用自訂設定資料夾。"),
        ("FFXIV is not running; injection can only be verified while the game is open.", "FFXIV 目前沒有執行；必須在遊戲開啟時才能確認注入狀態。"),
        ("XivAlexander is injected into FFXIV (PID {0}, version {1}).", "XivAlexander 已注入 FFXIV（PID {0}，版本 {1}）。"),
        ("version unknown", "版本未知"),
        ("FFXIV is running, but no XivAlexander module was found in its loaded modules.", "FFXIV 正在執行，但在已載入模組中找不到 XivAlexander。"),
        ("FFXIV is running, but module inspection failed: {0}", "FFXIV 正在執行，但無法檢查程序模組：{0}"),
        ("This manager checks for the XivAlexander DLL in a running FFXIV process and reads legacy and current client settings.", "此管理器會檢查 FFXIV 程序是否載入 XivAlexander DLL，並讀取新舊版本的客戶端設定。"),
        ("No XivAlexander per-client game configuration was found in the default config folder.", "預設設定資料夾中找不到 XivAlexander 的遊戲客戶端設定。"),
        ("A custom XivAlexander configuration folder may be in use. The default folder is %APPDATA%\\XivAlexander.", "可能使用了自訂 XivAlexander 設定資料夾。預設資料夾為 %APPDATA%\\XivAlexander。"),
        ("XivAlexander config could not be read. Check the details before enabling a font profile.", "無法讀取 XivAlexander 設定，啟用字體前請檢查詳細資訊。"),
        ("XivAlexander configuration read error: {0}", "讀取 XivAlexander 設定時發生錯誤：{0}"),
        ("XivAlexander config files exist, but no FFXIV client settings were found.", "找到 XivAlexander 設定檔，但其中沒有 FFXIV 客戶端項目。"),
        ("No per-client ffxiv_dx11.exe or ffxiv.exe configuration entries were found.", "找不到 ffxiv_dx11.exe 或 ffxiv.exe 的客戶端設定項目。"),
        ("Modding {0}/{3}  ·  TTMP path {1}/{3}  ·  Native fonts {2}/{3}  ·  Profiles {4}", "Modding {0}/{3}  ·  TTMP 路徑 {1}/{3}  ·  原生字體 {2}/{3}  ·  設定檔 {4}"),
        ("{0}: Modding {1}, TTMP search {2}, native Font Replacement {3}", "{0}：Modding {1}、TTMP 搜尋 {2}、原生 Font Replacement {3}"),
        ("A profile's Enabled state means its disable marker is removed; it does not prove the game has loaded the font pack yet.", "設定檔的「啟用」只代表已移除 disable 標記，並不代表遊戲已載入字體包。"),
        ("Close the game before changing profiles. Relaunch FFXIV after enabling a pack so XivAlexander can scan TexToolsMods.", "變更設定檔前請關閉遊戲。啟用字體包後重新啟動 FFXIV，讓 XivAlexander 重新掃描 TexToolsMods。"),
        ("No supported .ttmp, .ttmp2 or .mpl files were found.", "找不到支援的 .ttmp、.ttmp2 或 .mpl 檔案。"),
        ("Drop .ttmp, .ttmp2 or TTMPL.mpl files anywhere in this window to import.", "可將 .ttmp、.ttmp2 或 TTMPL.mpl 檔案拖曳到此視窗任意位置匯入。"),
        ("Import TTMP", "匯入 TTMP"),
        ("Import finished: {0} succeeded, {1} failed.", "匯入完成：成功 {0} 個，失敗 {1} 個。"),
        ("Import finished: {0} succeeded, {1} failed.\n\n{2}", "匯入完成：成功 {0} 個，失敗 {1} 個。\n\n{2}"),
        ("Imported {0} font profile(s). They are disabled by default; enable them and restart FFXIV to apply.", "已匯入 {0} 個字體設定檔。預設為停用，啟用後請重新啟動 FFXIV 套用。"),
        ("Enable XivAlexander Modding", "啟用 XivAlexander Modding"),
        ("XivAlexander Modding is disabled in one or more saved game profiles. Enable it for those profiles now? Enhancer will back up each changed game configuration first. This does not inject XivAlexander; it prepares the next game launch.", "一個或多個遊戲設定檔中的 XivAlexander Modding 尚未啟用。要立即啟用嗎？Enhancer 會先備份每個將被修改的遊戲設定檔。這不會注入 XivAlexander，只會準備下一次啟動遊戲。"),
        ("No XivAlexander per-client game configuration was found. Launch FFXIV once with XivAlexander, close the game, then try again.", "找不到 XivAlexander 客戶端遊戲設定。請先透過 XivAlexander 啟動一次 FFXIV，關閉遊戲後再試。"),
        ("No XivAlexander game configuration could be updated.", "沒有可更新的 XivAlexander 遊戲設定。"),
        ("XivAlexander Modding or the TexToolsMods search path could not be verified after updating the configuration.", "更新後仍無法確認 XivAlexander Modding 或 TexToolsMods 搜尋路徑已啟用。"),
        ("XivAlexander settings were updated. Backup created: {0}", "已更新 XivAlexander 設定。備份位置：{0}"),
        ("XivAlexander game config backup: {0}", "XivAlexander 遊戲設定備份：{0}"),
        ("Unable to read dropped folder: {0}", "無法讀取拖曳的資料夾：{0}"),
        ("Choose a .ttmp, .ttmp2, or .mpl font pack.", "請選擇 .ttmp、.ttmp2 或 .mpl 字體包。"),
        ("The selected TTMPL manifest has no matching TTMPD.mpd in the same folder.", "選取的 TTMPL manifest 所在資料夾沒有對應的 TTMPD.mpd。"),
        ("TTMPL.mpl is not valid JSON. The selected file may not be a FontChanger/TTMP manifest.", "TTMPL.mpl 不是有效 JSON，所選檔案可能不是 FontChanger／TTMP manifest。"),
        ("Unable to restore original fonts", "無法還原原始字體")
    );

    private static Dictionary<string, string> CreateMap(params (string Key, string Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, string> GetMap(string language) => language switch
    {
        Japanese => JapaneseText,
        German => GermanText,
        French => FrenchText,
        TraditionalChinese => TraditionalChineseText,
        _ => EmptyText
    };

    private static readonly IReadOnlyDictionary<string, string> EmptyText =
        new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly Regex BackupSummaryPattern = new(
        @"^Backup version v(.+?) · (.+?) · ([\d,.]+) files$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex VersionSummaryPattern = new(
        @"^Current version v(.+?)\s+→\s+Latest version v(.+?)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);


    public static string Normalize(string? language) =>
        language?.ToLowerInvariant() switch
        {
            "ja-jp" => Japanese,
            "de-de" => German,
            "fr-fr" => French,
            "zh-tw" => TraditionalChinese,
            _ => English
        };

    public static string Translate(string value) => Translate(value, CurrentLanguage);

    public static string Translate(string value, string? language)
    {
        var code = Normalize(language);
        if (code == English)
            return value;

        var match = BackupSummaryPattern.Match(value);
        if (match.Success)
            return FormatBackupSummary(code, match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);

        match = VersionSummaryPattern.Match(value);
        if (match.Success)
            return FormatVersionSummary(code, match.Groups[1].Value, match.Groups[2].Value);

        return GetMap(code).TryGetValue(value, out var translated) ? translated : value;
    }

    public static string Format(string template, string? language, params object?[] args)
    {
        var translatedTemplate = Translate(template, language);
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, translatedTemplate, args);
    }

    public static string FormatRestartButton(int seconds, bool relaunch, string? language)
    {
        var code = Normalize(language);
        var template = code switch
        {
            Japanese => relaunch ? "強制終了して再起動（{0}秒）" : "強制終了（{0}秒）",
            German => relaunch ? "Beenden und neu starten ({0} Sek.)" : "Beenden ({0} Sek.)",
            French => relaunch ? "Forcer la fermeture et relancer ({0} s)" : "Forcer la fermeture ({0} s)",
            TraditionalChinese => relaunch ? "強制關閉並重新啟動（{0} 秒）" : "強制關閉（{0} 秒）",
            _ => relaunch ? "Force Close & Relaunch ({0} sec)" : "Force Close ({0} sec)"
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, seconds);
    }

    public static string FormatRestartPrompt(string details, string launchMode, bool relaunch, string? language)
    {
        var code = Normalize(language);
        var template = code switch
        {
            Japanese => relaunch
                ? "⚠ このアカウントで起動したFFXIVを検出しました：{0}。8秒以内にこのボタンをもう一度押すと、これらのゲームプロセスを強制終了して「{1}」モードで再起動します。強制終了すると未保存の進行状況が失われる場合があります。他のアカウントで起動したゲームには影響しません。"
                : "⚠ このアカウントで起動したFFXIVを検出しました：{0}。8秒以内にこのボタンをもう一度押すと、これらのゲームプロセスを強制終了します。強制終了すると未保存の進行状況が失われる場合があります。他のアカウントで起動したゲームには影響しません。",
            German => relaunch
                ? "⚠ Von diesem Konto gestartete FFXIV-Prozesse wurden gefunden: {0}. Drücke diese Schaltfläche innerhalb von 8 Sekunden erneut, um die Prozesse zu beenden und im Modus „{1}“ neu zu starten. Ungespeicherter Fortschritt kann dabei verloren gehen. Spiele anderer Konten bleiben unberührt."
                : "⚠ Von diesem Konto gestartete FFXIV-Prozesse wurden gefunden: {0}. Drücke diese Schaltfläche innerhalb von 8 Sekunden erneut, um die Prozesse zu beenden. Ungespeicherter Fortschritt kann dabei verloren gehen. Spiele anderer Konten bleiben unberührt.",
            French => relaunch
                ? "⚠ Des processus FFXIV lancés par ce compte ont été détectés : {0}. Appuyez de nouveau sur ce bouton dans les 8 secondes pour les fermer et relancer le jeu avec le mode « {1} ». La fermeture forcée peut faire perdre la progression non enregistrée. Les jeux lancés par d’autres comptes ne seront pas affectés."
                : "⚠ Des processus FFXIV lancés par ce compte ont été détectés : {0}. Appuyez de nouveau sur ce bouton dans les 8 secondes pour les fermer. La fermeture forcée peut faire perdre la progression non enregistrée. Les jeux lancés par d’autres comptes ne seront pas affectés.",
            TraditionalChinese => relaunch
                ? "⚠ 偵測到此帳號啟動的 FFXIV：{0}。請在 8 秒內再次按下此按鈕，強制關閉遊戲程序並以「{1}」模式重新啟動。強制關閉可能會造成尚未儲存的進度遺失；其他帳號啟動的遊戲不受影響。"
                : "⚠ 偵測到此帳號啟動的 FFXIV：{0}。請在 8 秒內再次按下此按鈕，強制關閉這些遊戲程序。強制關閉可能會造成尚未儲存的進度遺失；其他帳號啟動的遊戲不受影響。",
            _ => relaunch
                ? "⚠ FFXIV launched by this account was detected: {0}. Press this button again within 8 seconds to force-close these game processes and relaunch using \"{1}\". Force-closing may cause unsaved progress to be lost. Games launched by other accounts will not be affected."
                : "⚠ FFXIV launched by this account was detected: {0}. Press this button again within 8 seconds to force-close these game processes. Force-closing may cause unsaved progress to be lost. Games launched by other accounts will not be affected."
        };
        return relaunch
            ? string.Format(System.Globalization.CultureInfo.InvariantCulture, template, details, launchMode)
            : string.Format(System.Globalization.CultureInfo.InvariantCulture, template, details);
    }

    public static string FormatRelaunchStatus(string processList, string launchMode, string? language)
    {
        var template = Normalize(language) switch
        {
            Japanese => "以前のゲームプロセスを終了しました（{0}）。「{1}」モードで再起動します。",
            German => "Vorherige Spielprozesse wurden beendet ({0}). Das Spiel wird im Modus „{1}“ neu gestartet.",
            French => "Les processus de jeu précédents ont été fermés ({0}). Le jeu va redémarrer avec le mode « {1} ».",
            TraditionalChinese => "已關閉先前的遊戲程序（{0}），正在以「{1}」模式重新啟動。",
            _ => "Closed previous game processes ({0}). Preparing to relaunch with \"{1}\"."
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, processList, launchMode);
    }

    public static string FormatProgramLaunchFailure(string shortcutName, string? language)
    {
        var template = Normalize(language) switch
        {
            Japanese => "ゲーム起動時プログラム「{0}」を開けませんでした。",
            German => "Das Programm „{0}“ konnte beim Spielstart nicht geöffnet werden.",
            French => "Le programme « {0} » n’a pas pu être ouvert au démarrage du jeu.",
            TraditionalChinese => "無法在遊戲啟動時開啟程式「{0}」。",
            _ => "Could not open the game-start program \"{0}\"."
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, shortcutName);
    }

    public static string FormatOtpDeleteConfirmation(string accountName, string? language)
    {
        var template = Normalize(language) switch
        {
            Japanese => "アカウント {0} の OTP シークレットを完全に削除します。\n\nXIVLauncher のアカウントとパスワードには影響しません。\n\n続行しますか？",
            German => "Der OTP-Schlüssel für Konto {0} wird dauerhaft gelöscht.\n\nDein XIVLauncher-Konto und Passwort bleiben unverändert.\n\nFortfahren?",
            French => "Le secret OTP du compte {0} sera définitivement supprimé.\n\nVotre compte et votre mot de passe XIVLauncher ne seront pas affectés.\n\nContinuer ?",
            TraditionalChinese => "這將永久刪除帳號 {0} 的 OTP 密鑰。\n\n不會影響你的 XIVLauncher 帳號與密碼。\n\n確定繼續嗎？",
            _ => "This will permanently delete the OTP secret for {0}.\n\nYour XIVLauncher account and password will not be affected.\n\nContinue?"
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, accountName);
    }

    public static string FormatClosedSessionStatus(string processList, string? language)
    {
        var template = Normalize(language) switch
        {
            Japanese => "以前のゲームプロセスを終了しました（{0}）。起動モードが同じため、ゲームは再起動していません。",
            German => "Vorherige Spielprozesse wurden beendet ({0}). Der Spielmodus ist unverändert, daher wurde das Spiel nicht neu gestartet.",
            French => "Les processus de jeu précédents ont été fermés ({0}). Le mode étant identique, le jeu n’a pas été relancé.",
            TraditionalChinese => "已關閉先前的遊戲程序（{0}）。由於啟動模式相同，遊戲並未重新啟動。",
            _ => "Closed previous game processes ({0}). The launch mode is unchanged, so the game was not restarted."
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, processList);
    }

    private static string FormatBackupSummary(string language, string version, string date, string files)
    {
        var template = language switch
        {
            Japanese => "バックアップ v{0} · {1} · {2} ファイル",
            German => "Sicherung v{0} · {1} · {2} Dateien",
            French => "Sauvegarde v{0} · {1} · {2} fichiers",
            TraditionalChinese => "備份版本 v{0} · {1} · {2} 個檔案",
            _ => "Backup version v{0} · {1} · {2} files"
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, version, date, files);
    }

    private static string FormatVersionSummary(string language, string current, string latest)
    {
        var template = language switch
        {
            Japanese => "現在のバージョン v{0}    →    最新バージョン v{1}",
            German => "Aktuelle Version v{0}    →    Neueste Version v{1}",
            French => "Version actuelle v{0}    →    dernière version v{1}",
            TraditionalChinese => "目前版本 v{0}    →    最新版本 v{1}",
            _ => "Current version v{0}    →    Latest version v{1}"
        };
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, current, latest);
    }

    public static void Apply(DependencyObject root, string? language)
    {
        var code = Normalize(language);
        ApplyToElement(root, code);

        if (root is ComboBox comboBox)
        {
            foreach (var item in comboBox.Items)
                if (item is ComboBoxItem comboItem)
                    ApplyToElement(comboItem, code);
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
            Apply(root, code, i);
    }

    private static void Apply(DependencyObject root, string language, int childIndex)
    {
        var child = System.Windows.Media.VisualTreeHelper.GetChild(root, childIndex);
        ApplyToElement(child, language);

        if (child is ComboBox comboBox)
        {
            foreach (var item in comboBox.Items)
                if (item is ComboBoxItem comboItem)
                    ApplyToElement(comboItem, language);
        }

        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(child);
        for (var i = 0; i < count; i++)
            Apply(child, language, i);
    }

    private static void ApplyToElement(DependencyObject element, string language)
    {
        if (element is TextBlock or Button or CheckBox or ComboBoxItem && IsLanguageSelectorContent(element))
            return;

        if (element is Window)
            ApplyText(element, Window.TitleProperty, language);
        if (element is FrameworkElement)
            ApplyText(element, FrameworkElement.ToolTipProperty, language);
        if (element is TabItem)
            ApplyText(element, HeaderedContentControl.HeaderProperty, language);
        if (element is TextBlock)
            ApplyText(element, TextBlock.TextProperty, language);
        if (element is Button)
            ApplyText(element, Button.ContentProperty, language);
        if (element is CheckBox)
            ApplyText(element, CheckBox.ContentProperty, language);
        if (element is ComboBoxItem)
            ApplyText(element, ComboBoxItem.ContentProperty, language);
    }

    private static bool IsLanguageSelectorContent(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = System.Windows.Media.VisualTreeHelper.GetParent(current))
        {
            if (current is ComboBoxItem item && IsLanguageOption(item))
                return true;
            if (current is ComboBox comboBox &&
                string.Equals(comboBox.Name, "LanguageComboBox", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static bool IsLanguageOption(ComboBoxItem item) =>
        ItemsControl.ItemsControlFromItemContainer(item) is ComboBox comboBox &&
        string.Equals(comboBox.Name, "LanguageComboBox", StringComparison.Ordinal);

    private static void ApplyText(DependencyObject element, DependencyProperty property, string language)
    {
        if (element.GetValue(property) is not string current)
            return;

        var values = TextValues.GetOrCreateValue(element);
        if (!values.TryGetValue(property, out var state))
        {
            state = new TextValueState(current);
            values[property] = state;
        }
        else if (!string.Equals(current, state.LastApplied, StringComparison.Ordinal) &&
                 !string.Equals(current, state.Source, StringComparison.Ordinal))
        {
            state.Source = current;
        }

        var translated = Translate(state.Source, language);
        state.LastApplied = translated;
        element.SetCurrentValue(property, translated);
    }
}

