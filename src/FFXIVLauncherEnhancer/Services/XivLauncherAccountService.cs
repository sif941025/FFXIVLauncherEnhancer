using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FFXIVLauncherEnhancer.Services;

public sealed class XivLauncherAccountService : IDisposable
{
    private readonly string _accountsPath;
    private FileSystemWatcher? _watcher;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public event EventHandler? AccountsChanged;

    public string AccountsPath => _accountsPath;

    public XivLauncherAccountService()
    {
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        _accountsPath = Path.Combine(roaming, "XIVLauncher", "accountsList.json");
    }

    public IReadOnlyList<XivLauncherAccount> LoadAccounts()
    {
        if (!File.Exists(_accountsPath))
            return [];

        try
        {
            var json = File.ReadAllText(_accountsPath);
            var records = JsonSerializer.Deserialize<List<AccountRecord>>(json, JsonOptions) ?? [];
            return records
                .Where(x => !string.IsNullOrWhiteSpace(x.UserName))
                .Select(x => new XivLauncherAccount(
                    x.UserName!.ToLowerInvariant(),
                    x.SavePassword,
                    x.UseOtp,
                    x.UseSteamServiceAccount,
                    x.ChosenCharacterName,
                    x.ChosenCharacterWorld))
                .ToList();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The XIVLauncher account list could not be parsed. The original file has not been modified.", ex);
        }
        catch (IOException ex)
        {
            throw new IOException("Unable to read the XIVLauncher account list.", ex);
        }
    }

    public void StartWatching()
    {
        if (_watcher is not null || !Directory.Exists(Path.GetDirectoryName(_accountsPath)))
            return;

        _watcher = new FileSystemWatcher(Path.GetDirectoryName(_accountsPath)!, Path.GetFileName(_accountsPath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };
        _watcher.Changed += OnChanged;
        _watcher.Created += OnChanged;
        _watcher.Renamed += OnChanged;
    }

    private void OnChanged(object sender, FileSystemEventArgs e) =>
        AccountsChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        if (_watcher is null)
            return;

        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _watcher = null;
    }

    private sealed class AccountRecord
    {
        [JsonPropertyName("UserName")]
        public string? UserName { get; set; }

        [JsonPropertyName("SavePassword")]
        public bool SavePassword { get; set; }

        [JsonPropertyName("UseOtp")]
        public bool UseOtp { get; set; }

        [JsonPropertyName("UseSteamServiceAccount")]
        public bool UseSteamServiceAccount { get; set; }

        [JsonPropertyName("ChosenCharacterName")]
        public string? ChosenCharacterName { get; set; }

        [JsonPropertyName("ChosenCharacterWorld")]
        public string? ChosenCharacterWorld { get; set; }
    }
}

public sealed record XivLauncherAccount(
    string UserName,
    bool SavePassword,
    bool UseOtp,
    bool UseSteamServiceAccount,
    string? CharacterName,
    string? CharacterWorld)
{
    // Mirrors XIVLauncher's XivAccount.Id so OTP remains attached to the same entry.
    public string Id => $"{UserName}-{UseOtp}-{UseSteamServiceAccount}";
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(CharacterName) && !string.IsNullOrWhiteSpace(CharacterWorld)
            ? $"{CharacterName} @ {CharacterWorld}"
            : UserName;
    public string OtpStatus { get; set; } = "OTP status has not been checked";
    public string SessionStatus { get; set; } = "Game has not been launched";
}
