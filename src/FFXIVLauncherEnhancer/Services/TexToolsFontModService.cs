using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using xivModdingFramework;
using xivModdingFramework.Cache;
using xivModdingFramework.General.Enums;
using xivModdingFramework.Helpers;
using xivModdingFramework.Mods;
using xivModdingFramework.Mods.DataContainers;
using xivModdingFramework.Mods.Enums;
using xivModdingFramework.Mods.FileTypes;
using xivModdingFramework.SqPack.FileTypes;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Installs font-only TTMP2 selections through TexTools' transaction engine.
/// This class deliberately contains no SqPack DAT or INDEX writer.
/// </summary>
public sealed class TexToolsFontModService
{
    private const string StateFileName = "texTools-font-install.json";
    private const string ModPackNamePrefix = "FFXIV Launcher Enhancer Font";
    private const string SourceApplication = "FFXIV Launcher Enhancer";
    internal static readonly SemaphoreSlim OperationGate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] RequiredCacheTables =
    [
        "meta",
        "characters",
        "items",
        "ui",
        "furniture",
        "monsters",
        "nice_root_names",
        "dependencies_children",
        "dependencies_parents",
        "dependencies_children_queue",
        "dependencies_parents_queue"
    ];

    private readonly SqPackFontPackageService _packageService;

    public TexToolsFontModService(SqPackFontPackageService? packageService = null)
    {
        _packageService = packageService ?? new SqPackFontPackageService();
    }

    public TexToolsFontInstallState GetInstallState(SqPackFontProfile profile)
    {
        var state = ReadInstallState(profile);
        if (state is null)
            return new TexToolsFontInstallState(false, false, null, null);

        return new TexToolsFontInstallState(
            true,
            state.IsEnabled,
            state.GameSqPackDirectory,
            state.ModPackName);
    }

    /// <summary>
    /// Counts only install records created by this Enhancer instance for the
    /// selected FFXIV installation. This deliberately ignores every other
    /// TexTools mod pack.
    /// </summary>
    public int GetManagedFontInstallCount(string gameFolderPath)
    {
        if (string.IsNullOrWhiteSpace(gameFolderPath))
            return 0;

        string sqPackDirectory;
        try
        {
            sqPackDirectory = ResolveSqPackDirectory(gameFolderPath);
        }
        catch (Exception ex) when (
            ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return 0;
        }

        return FindManagedFontInstallations(sqPackDirectory).Count;
    }

    /// <summary>
    /// Uses TexTools' own SqPack reader to decode selected FDT resources, then
    /// checks that visible glyphs do not reference texture pages the game does
    /// not load for the corresponding font family.
    /// </summary>
    public async Task<IReadOnlyList<FontTextureCompatibilityIssue>> ValidateFontPackageCompatibilityAsync(
        string profileId,
        SqPackFontApplyPlan plan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        cancellationToken.ThrowIfCancellationRequested();

        var fdtResources = plan.Resources
            .Where(x => Path.GetExtension(x.FullPath).Equals(".fdt", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (fdtResources.Length == 0)
            return Array.Empty<FontTextureCompatibilityIssue>();

        // Read only FDT ranges. These remain SqPack-encoded MPD blobs, not raw FDT files.
        var encodedPayloads = _packageService.ReadFdtResourcePayloads(profileId, plan);
        var issues = new List<FontTextureCompatibilityIssue>();

        // TTMP2 packages can reuse one MPD range for standard, lobby and localized
        // font paths. Decode each unique range once, then validate each destination
        // path against its own game's font texture limit.
        foreach (var group in fdtResources.GroupBy(x => (x.ModOffset, x.ModSize)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var representative = group.First();
            if (!encodedPayloads.TryGetValue(representative.FullPath, out var encodedPayload))
            {
                throw new InvalidDataException(
                    $"The TTMP2 package is missing the encoded MPD payload for '{representative.FullPath}'.");
            }

            byte[] decompressedFdt;
            try
            {
                // This is the pinned upstream TexTools implementation. Never inspect
                // MPD bytes directly as FDT data: MPD ranges are SqPack-compressed.
                decompressedFdt = await Dat.ReadSqPackFile(encodedPayload).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidDataException(
                    $"TexTools could not decode the SqPack font resource '{representative.FullPath}'.",
                    ex);
            }

            foreach (var resource in group)
            {
                var issue = FdtTextureCompatibilityValidator.Inspect(resource.FullPath, decompressedFdt);
                if (issue is not null)
                    issues.Add(issue);
            }
        }

        return issues;
    }

    public async Task<TexToolsFontInstallResult> InstallOrEnableAsync(
        string gameFolderPath,
        SqPackFontProfile profile,
        SqPackFontApplyPlan plan,
        IProgress<TexToolsFontEngineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(plan);
        if (!string.Equals(profile.Id, plan.ProfileId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The selected font plan belongs to a different TTMP2 package.");

        var operationStage = "waiting for the font operation lock";
        await OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            operationStage = "checking for running FFXIV clients";
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientProcesses();

            operationStage = "resolving the FFXIV SqPack directory";
            var sqPackDirectory = ResolveSqPackDirectory(gameFolderPath);

            operationStage = "initializing the TexTools framework and its temporary paths";
            await EnsureFrameworkInitializedAsync(sqPackDirectory, cancellationToken).ConfigureAwait(false);

            progress?.Report(new TexToolsFontEngineProgress(0.05, "Reading TTMP2 through TexTools..."));
            // Use TexTools' own manifest reader before either installing or re-enabling
            // an existing profile. The font-atlas check must protect both paths.
            operationStage = "reading the TTMP2 manifest through TexTools";
            var manifest = await TTMP.GetModpackList(profile.PackagePath).ConfigureAwait(false);
            var fontResources = SelectFontResources(manifest, plan);
            if (fontResources.Count == 0)
                throw new InvalidDataException("The selected TTMP2 options contain no common/font FDT or TEX resources.");

            operationStage = "decoding FDT resources and checking glyph texture-page compatibility";
            var compatibilityIssues = await ValidateFontPackageCompatibilityAsync(
                profile.Id,
                plan,
                cancellationToken).ConfigureAwait(false);
            if (compatibilityIssues.Count > 0)
                throw new InvalidDataException(FdtTextureCompatibilityValidator.FormatIssues(compatibilityIssues));

            operationStage = "checking the original game font resources and TexTools mod list";
            var unsafeBaseResources = await FindUnsafeFontBaseResourcesAsync(fontResources);
            if (unsafeBaseResources.Count > 0)
                throw new InvalidOperationException(BuildUnsafeBaseResourceMessage(unsafeBaseResources));

            operationStage = "checking the existing Enhancer font installation record";
            var selectionFingerprint = CreateSelectionFingerprint(plan);
            var existing = ReadInstallState(profile);
            if (existing is not null)
            {
                EnsureSameGameInstallation(existing, sqPackDirectory);
                if (!string.Equals(existing.PackageSha256, plan.PackageSha256, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(existing.SelectionFingerprint, selectionFingerprint, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "This font package is already installed with a different option selection. Disable and uninstall it before installing a different selection.");
                }

                if (!await ModPackExistsAsync(existing.ModPackName).ConfigureAwait(false))
                    throw new InvalidOperationException(
                        "Enhancer has an installation record, but TexTools no longer has the corresponding mod pack in its mod list. Remove this stale Enhancer profile record and import the package again.");

                var oldWriteState = XivCache.GameWriteEnabled;
                try
                {
                    operationStage = "re-enabling the existing font mod through TexTools";
                    XivCache.GameWriteEnabled = true;
                    progress?.Report(new TexToolsFontEngineProgress(0.1, "Enabling the font mod through TexTools..."));
                    await Modding.SetModpackState(EModState.Enabled, existing.ModPackName).ConfigureAwait(false);
                    var enabled = existing with { IsEnabled = true, UpdatedAtUtc = DateTimeOffset.UtcNow };
                    WriteInstallState(profile, enabled);
                    progress?.Report(new TexToolsFontEngineProgress(1.0, "Font mod enabled. Restart FFXIV to load it."));
                    return new TexToolsFontInstallResult(existing.ModPackName, plan.Resources.Count, true);
                }
                finally
                {
                    XivCache.GameWriteEnabled = oldWriteState;
                }
            }

            operationStage = "preparing the TexTools font mod pack";
            var uniqueModPackName = $"{ModPackNamePrefix} {profile.Id}";
            var modPack = new ModPack(new HashSet<string>())
            {
                Name = uniqueModPackName,
                Author = string.IsNullOrWhiteSpace(manifest.Author) ? "SIF Shifts" : manifest.Author,
                Version = string.IsNullOrWhiteSpace(manifest.Version) ? "1.0" : manifest.Version,
                Url = manifest.Url ?? string.Empty
            };

            foreach (var entry in fontResources)
                entry.ModPackEntry = modPack;

            var importSettings = new ModPackImportSettings
            {
                SourceApplication = SourceApplication,
                AutoAssignSkinMaterials = false,
                UpdateEndwalkerFiles = false,
                UpdatePartialEndwalkerFiles = false,
                ProgressReporter = new Progress<(int current, int total, string message)>(value =>
                {
                    var percent = value.total <= 0 ? 0 : Math.Clamp((double)value.current / value.total, 0, 1);
                    progress?.Report(new TexToolsFontEngineProgress(
                        0.1 + percent * 0.75,
                        string.IsNullOrWhiteSpace(value.message) ? "TexTools is importing font resources..." : value.message));
                })
            };

            var oldGameWriteState = XivCache.GameWriteEnabled;
            ModTransaction? transaction = null;
            try
            {
                operationStage = "creating the TexTools game-file transaction";
                XivCache.GameWriteEnabled = true;
                progress?.Report(new TexToolsFontEngineProgress(
                    0.1, $"Starting a TexTools transaction for {fontResources.Count} font resource(s)..."));

                // Do not rely on TexTools' process-wide default transaction settings.
                // A first operation in a fresh process must always have an explicit,
                // non-null game target even before any other framework UI has run.
                var transactionSettings = new ModTransactionSettings
                {
                    StorageType = EFileStorageType.CompressedIndividual,
                    Target = ETransactionTarget.GameFiles,
                    TargetPath = sqPackDirectory,
                    Unsafe = false
                };
                transaction = await ModTransaction.BeginTransaction(
                    writeEnabled: true,
                    modpack: modPack,
                    settings: transactionSettings).ConfigureAwait(false);

                // Delegate MPD extraction, compressed resource handling, SqPack
                // decoding, index updates and rollback semantics to TexTools itself.
                // Do not duplicate these steps in FFXIVLauncherEnhancer.
                operationStage = "importing the selected FDT/TEX resources through TexTools";
                var importResult = await TTMP.ImportModPackAsync(
                    profile.PackagePath,
                    fontResources,
                    importSettings,
                    transaction).ConfigureAwait(false);

                if (importResult.Imported is null || importResult.Imported.Count != fontResources.Count ||
                    (importResult.NotImported?.Count ?? 0) != 0)
                {
                    var importedCount = importResult.Imported?.Count ?? 0;
                    throw new InvalidDataException(
                        $"TexTools imported {importedCount} of {fontResources.Count} selected font resources. The transaction will be cancelled.");
                }

                operationStage = "committing the TexTools game-file transaction";
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new TexToolsFontEngineProgress(0.9, "Committing TexTools transaction..."));
                await ModTransaction.CommitTransaction(transaction).ConfigureAwait(false);
                transaction = null;

                var state = new FontInstallMetadata(
                    profile.Id,
                    uniqueModPackName,
                    sqPackDirectory,
                    plan.PackageSha256,
                    selectionFingerprint,
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    true,
                    1);
                WriteInstallState(profile, state);

                progress?.Report(new TexToolsFontEngineProgress(1.0, "TexTools font transaction committed. Restart FFXIV to load the font."));
                return new TexToolsFontInstallResult(uniqueModPackName, fontResources.Count, false);
            }
            catch
            {
                if (transaction is not null && ModTransaction.ActiveTransaction == transaction)
                {
                    try
                    {
                        await ModTransaction.CancelTransaction(transaction, graceful: true).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Preserve the original import/commit exception.
                    }
                }
                throw;
            }
            finally
            {
                transaction?.Dispose();
                XivCache.GameWriteEnabled = oldGameWriteState;
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var diagnosticPath = WriteFontOperationDiagnosticLog(
                "InstallOrEnable",
                operationStage,
                gameFolderPath,
                profile,
                ex);
            if (!string.IsNullOrWhiteSpace(diagnosticPath))
            {
                throw new InvalidOperationException(
                    $"{ex.Message}{Environment.NewLine}{Environment.NewLine}Diagnostic log: {diagnosticPath}",
                    ex);
            }

            throw;
        }
        finally
        {
            OperationGate.Release();
        }
    }

    public async Task SetEnabledAsync(
        string gameFolderPath,
        SqPackFontProfile profile,
        bool enabled,
        IProgress<TexToolsFontEngineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureNoGameClientProcesses();
            var sqPackDirectory = ResolveSqPackDirectory(gameFolderPath);
            await EnsureFrameworkInitializedAsync(sqPackDirectory, cancellationToken).ConfigureAwait(false);

            var state = ReadInstallState(profile)
                ?? throw new InvalidOperationException("This font package has not been installed through TexTools yet.");
            EnsureSameGameInstallation(state, sqPackDirectory);

            if (!await ModPackExistsAsync(state.ModPackName).ConfigureAwait(false))
                throw new InvalidOperationException("The font mod is missing from the TexTools mod list. Re-import this font package.");

            var oldWriteState = XivCache.GameWriteEnabled;
            try
            {
                XivCache.GameWriteEnabled = true;
                progress?.Report(new TexToolsFontEngineProgress(
                    0.2, enabled ? "Enabling font mod through TexTools..." : "Disabling font mod through TexTools..."));
                await Modding.SetModpackState(
                    enabled ? EModState.Enabled : EModState.Disabled,
                    state.ModPackName).ConfigureAwait(false);

                WriteInstallState(profile, state with
                {
                    IsEnabled = enabled,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                });
                progress?.Report(new TexToolsFontEngineProgress(
                    1.0, enabled ? "Font mod enabled." : "Font mod disabled."));
            }
            finally
            {
                XivCache.GameWriteEnabled = oldWriteState;
            }
        }
        finally
        {
            OperationGate.Release();
        }
    }

    public async Task UninstallAsync(
        string gameFolderPath,
        SqPackFontProfile profile,
        IProgress<TexToolsFontEngineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureNoGameClientProcesses();
            var state = ReadInstallState(profile);
            if (state is null)
                return;

            var sqPackDirectory = ResolveSqPackDirectory(gameFolderPath);
            EnsureSameGameInstallation(state, sqPackDirectory);
            await EnsureFrameworkInitializedAsync(sqPackDirectory, cancellationToken).ConfigureAwait(false);

            var oldWriteState = XivCache.GameWriteEnabled;
            try
            {
                XivCache.GameWriteEnabled = true;
                progress?.Report(new TexToolsFontEngineProgress(0.2, "Removing the font mod and restoring its previous resource offsets..."));

                if (await ModPackExistsAsync(state.ModPackName).ConfigureAwait(false))
                    await Modding.DeleteModPack(state.ModPackName).ConfigureAwait(false);

                DeleteInstallState(profile);
                progress?.Report(new TexToolsFontEngineProgress(
                    1.0, "TexTools removed the font mod. The resource offsets have been returned to their previous state."));
            }
            finally
            {
                XivCache.GameWriteEnabled = oldWriteState;
            }
        }
        finally
        {
            OperationGate.Release();
        }
    }

    /// <summary>
    /// Removes every font mod pack that Enhancer itself installed into the
    /// selected game installation, using TexTools' own uninstall transaction.
    /// Imported TTMP2 packages are retained for later reuse.
    /// </summary>
    public async Task<TexToolsFontResetResult> RestoreDefaultFontsAsync(
        string gameFolderPath,
        IProgress<TexToolsFontEngineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        await OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            EnsureNoGameClientProcesses();

            var sqPackDirectory = ResolveSqPackDirectory(gameFolderPath);
            var installations = FindManagedFontInstallations(sqPackDirectory);
            if (installations.Count == 0)
                return new TexToolsFontResetResult(0, 0);

            await EnsureFrameworkInitializedAsync(sqPackDirectory, cancellationToken).ConfigureAwait(false);

            var oldWriteState = XivCache.GameWriteEnabled;
            var removedModPacks = 0;
            var staleRecordsCleaned = 0;
            try
            {
                XivCache.GameWriteEnabled = true;

                for (var index = 0; index < installations.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (profile, state) = installations[index];
                    var percent = (double)index / installations.Count;
                    progress?.Report(new TexToolsFontEngineProgress(
                        0.1 + percent * 0.85,
                        $"Restoring font defaults ({index + 1}/{installations.Count}): {profile.Name}..."));

                    try
                    {
                        if (await ModPackExistsAsync(state.ModPackName).ConfigureAwait(false))
                        {
                            await Modding.DeleteModPack(state.ModPackName).ConfigureAwait(false);
                            removedModPacks++;
                        }
                        else
                        {
                            // The game no longer contains this recorded pack. Remove
                            // only Enhancer's stale sidecar record; never touch other packs.
                            staleRecordsCleaned++;
                        }

                        DeleteInstallState(profile);
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException(
                            $"Font restore stopped after processing {removedModPacks + staleRecordsCleaned} of {installations.Count} Enhancer-managed font profile(s). " +
                            $"The remaining install records were preserved so you can safely retry. Failed profile: '{profile.Name}'.",
                            ex);
                    }
                }

                progress?.Report(new TexToolsFontEngineProgress(
                    1.0,
                    "Enhancer-managed font mods have been removed through TexTools. Restart FFXIV to load the previous resource state."));

                return new TexToolsFontResetResult(removedModPacks, staleRecordsCleaned);
            }
            finally
            {
                XivCache.GameWriteEnabled = oldWriteState;
            }
        }
        finally
        {
            OperationGate.Release();
        }
    }

    private static List<ModsJson> SelectFontResources(
        ModPackJson manifest,
        SqPackFontApplyPlan plan)
    {
        var selectedKeys = new HashSet<string>(
            plan.SelectedOptionKeys,
            StringComparer.OrdinalIgnoreCase);
        var selected = new List<ModsJson>();

        if (manifest.SimpleModsList is { Count: > 0 })
        {
            if (selectedKeys.Count > 0)
                throw new InvalidDataException("A simple TTMP2 package cannot have wizard option selections.");
            selected.AddRange(manifest.SimpleModsList);
        }
        else if (manifest.ModPackPages is { Count: > 0 })
        {
            var recognizedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var page in manifest.ModPackPages)
            {
                foreach (var group in page.ModGroups ?? [])
                {
                    var selectedInGroup = (group.OptionList ?? [])
                        .Where(option => selectedKeys.Contains(
                            SqPackFontPackageService.CreateOptionKey(
                                page.PageIndex, group.GroupName ?? string.Empty, option.Name ?? string.Empty)))
                        .ToArray();

                    if (string.IsNullOrWhiteSpace(group.SelectionType) ||
                        group.SelectionType.Contains("single", StringComparison.OrdinalIgnoreCase))
                    {
                        if (selectedInGroup.Length > 1)
                            throw new InvalidOperationException(
                                $"The '{group.GroupName}' option group allows only one selection.");
                    }

                    foreach (var option in selectedInGroup)
                    {
                        recognizedKeys.Add(SqPackFontPackageService.CreateOptionKey(
                            page.PageIndex, group.GroupName ?? string.Empty, option.Name ?? string.Empty));
                        if (option.ModsJsons is not null)
                            selected.AddRange(option.ModsJsons);
                    }
                }
            }

            if (recognizedKeys.Count != selectedKeys.Count)
                throw new InvalidDataException("The selected TTMP2 wizard options no longer match the package manifest.");
        }
        else
        {
            throw new InvalidDataException("The TTMP2 package contains no supported simple or wizard resource list.");
        }

        var fonts = selected.Where(IsSupportedFontResource).ToList();
        if (fonts.Count != plan.Resources.Count)
            throw new InvalidDataException(
                $"TexTools found {fonts.Count} font resource(s), but the validated preview contains {plan.Resources.Count}. Reopen the package and preview it again.");

        var expected = plan.Resources.ToDictionary(x => x.FullPath, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in fonts)
        {
            if (!seen.Add(entry.FullPath))
                throw new InvalidDataException($"The selected options contain duplicate font resource '{entry.FullPath}'.");

            if (!expected.TryGetValue(entry.FullPath, out var item) ||
                item.ModOffset != entry.ModOffset ||
                item.ModSize != entry.ModSize ||
                !string.Equals(item.DatFile, entry.DatFile, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"TexTools' TTMP2 manifest data does not match the validated font preview for '{entry.FullPath}'.");
            }
        }

        return fonts;
    }

    private static bool IsSupportedFontResource(ModsJson entry)
    {
        if (entry is null || string.IsNullOrWhiteSpace(entry.FullPath))
            return false;

        var path = entry.FullPath.Replace('\\', '/').TrimStart('/');
        if (!path.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase))
            return false;
        if (path.Split('/').Any(part => part is "." or ".."))
            throw new InvalidDataException($"The TTMP2 package contains an unsafe font resource path: {entry.FullPath}");

        var extension = Path.GetExtension(path);
        if (!extension.Equals(".fdt", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".tex", StringComparison.OrdinalIgnoreCase))
            return false;

        var datBase = (entry.DatFile ?? string.Empty).Split('.')[0];
        if (!datBase.Equals("000000", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException(
                $"The font package references an unsupported SqPack repository '{entry.DatFile}' for '{entry.FullPath}'.");

        if (entry.ModOffset < 0 || entry.ModSize <= 0)
            throw new InvalidDataException($"The TTMP2 payload range is invalid for '{entry.FullPath}'.");

        return true;
    }

    /// <summary>
    /// Restores the pinned TexTools SQL schemas and root databases from the
    /// Enhancer assembly. This makes the single-file Beta installer and the
    /// standalone portable EXE self-contained even when no Resources folder
    /// was installed beside the executable.
    /// </summary>
    private static void EnsureFrameworkRuntimeResources()
    {
        const string sqlPrefix = "FFXIVLauncherEnhancer.TexTools.Resources.SQL.";
        const string dbPrefix = "FFXIVLauncherEnhancer.TexTools.Resources.DB.";
        var assembly = typeof(TexToolsFontModService).Assembly;
        var resourceNames = assembly.GetManifestResourceNames();

        var requiredResources = new[]
        {
            sqlPrefix + "CreateCacheDB.sql",
            sqlPrefix + "CreateRootCacheDB.sql",
            dbPrefix + "item_sets.db",
            dbPrefix + "shader_info.db",
            dbPrefix + "uv_heuristics.db"
        };

        var missingEmbedded = requiredResources
            .Where(name => !resourceNames.Contains(name, StringComparer.Ordinal))
            .ToArray();
        if (missingEmbedded.Length > 0)
        {
            throw new InvalidDataException(
                "The TexTools runtime resources were not embedded in this Enhancer build: " +
                string.Join(", ", missingEmbedded) +
                ". Reinstall the latest complete Beta package.");
        }

        foreach (var resourceName in resourceNames)
        {
            string? relativePath = null;
            if (resourceName.StartsWith(sqlPrefix, StringComparison.Ordinal))
                relativePath = Path.Combine("Resources", "SQL", resourceName[sqlPrefix.Length..]);
            else if (resourceName.StartsWith(dbPrefix, StringComparison.Ordinal))
                relativePath = Path.Combine("Resources", "DB", resourceName[dbPrefix.Length..]);

            if (relativePath is null)
                continue;

            var destination = Path.Combine(AppContext.BaseDirectory, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

            using var resourceStream = assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidDataException($"Embedded TexTools resource could not be opened: {resourceName}");

            if (File.Exists(destination) && new FileInfo(destination).Length == resourceStream.Length)
                continue;

            var temporary = destination + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                using (var output = new FileStream(
                           temporary,
                           FileMode.CreateNew,
                           FileAccess.Write,
                           FileShare.None))
                {
                    resourceStream.CopyTo(output);
                    output.Flush(flushToDisk: true);
                }

                File.Move(temporary, destination, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        foreach (var required in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "Resources", "SQL", "CreateCacheDB.sql"),
                     Path.Combine(AppContext.BaseDirectory, "Resources", "SQL", "CreateRootCacheDB.sql"),
                     Path.Combine(AppContext.BaseDirectory, "Resources", "DB", "item_sets.db"),
                     Path.Combine(AppContext.BaseDirectory, "Resources", "DB", "shader_info.db"),
                     Path.Combine(AppContext.BaseDirectory, "Resources", "DB", "uv_heuristics.db")
                 })
        {
            if (!File.Exists(required))
                throw new FileNotFoundException(
                    "The TexTools runtime asset could not be extracted from the Enhancer executable.",
                    required);
        }
    }

    private static void EnsureFrameworkCacheSchema(string sqPackDirectory)
    {
        var schemaPath = Path.Combine(
            AppContext.BaseDirectory,
            "Resources",
            "SQL",
            "CreateCacheDB.sql");

        if (!File.Exists(schemaPath))
        {
            throw new FileNotFoundException(
                "The TexTools cache schema file is missing from the Enhancer installation. Reinstall the latest Beta build.",
                schemaPath);
        }

        var gameDirectory = Path.GetFullPath(Path.Combine(sqPackDirectory, "..", ".."));
        var cachePath = Path.Combine(gameDirectory, "mod_cache.db");
        if (!File.Exists(cachePath))
            return; // First-time cache creation is handled by xivModdingFramework.

        var schemaSql = File.ReadAllText(schemaPath);
        var safeSchemaSql = Regex.Replace(
            schemaSql,
            @"\bCREATE\s+TABLE\s+(?!IF\s+NOT\s+EXISTS\b)",
            "CREATE TABLE IF NOT EXISTS ",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        HashSet<string> existingTables;
        using (var connection = OpenCacheDatabase(cachePath))
        using (var command = new SQLiteCommand(
                   "SELECT name FROM sqlite_master WHERE type = 'table';",
                   connection))
        using (var reader = command.ExecuteReader())
        {
            existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
                existingTables.Add(reader.GetString(0));
        }

        var missingTables = RequiredCacheTables
            .Where(table => !existingTables.Contains(table))
            .ToArray();
        if (missingTables.Length == 0)
            return;

        var backupDirectory = BackupFrameworkCache(gameDirectory, cachePath);
        using (var connection = OpenCacheDatabase(cachePath))
        using (var command = new SQLiteCommand(safeSchemaSql, connection))
        {
            command.ExecuteNonQuery();
        }

        using (var connection = OpenCacheDatabase(cachePath))
        using (var command = new SQLiteCommand(
                   "SELECT name FROM sqlite_master WHERE type = 'table';",
                   connection))
        using (var reader = command.ExecuteReader())
        {
            existingTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (reader.Read())
                existingTables.Add(reader.GetString(0));
        }

        var remainingTables = RequiredCacheTables
            .Where(table => !existingTables.Contains(table))
            .ToArray();
        if (remainingTables.Length > 0)
        {
            throw new InvalidDataException(
                "The TexTools cache database could not be repaired. Missing tables: " +
                string.Join(", ", remainingTables) +
                $". A copy of the previous cache was preserved at: {backupDirectory}");
        }
    }

    private static SQLiteConnection OpenCacheDatabase(string cachePath)
    {
        var builder = new SQLiteConnectionStringBuilder
        {
            DataSource = cachePath,
            Version = 3,
            Pooling = false,
            FailIfMissing = true
        };

        var connection = new SQLiteConnection(builder.ConnectionString)
        {
            BusyTimeout = 5000
        };
        connection.Open();
        return connection;
    }

    private static string BackupFrameworkCache(string gameDirectory, string cachePath)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var installKey = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(
                Path.GetFullPath(gameDirectory).ToUpperInvariant())))[..16];
        var backupDirectory = Path.Combine(
            localAppData,
            "SIF Shifts",
            "FFXIVLauncherEnhancer",
            "TexToolsCacheBackups",
            installKey,
            DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmssfff"));

        Directory.CreateDirectory(backupDirectory);

        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var source = cachePath + suffix;
            if (!File.Exists(source))
                continue;

            var destination = Path.Combine(backupDirectory, Path.GetFileName(source));
            File.Copy(source, destination, overwrite: false);
        }

        var manifest = string.Join(
            Environment.NewLine,
            new[]
            {
                "TexTools cache schema repair backup",
                $"CreatedUtc={DateTimeOffset.UtcNow:O}",
                $"GameDirectory={Path.GetFullPath(gameDirectory)}",
                $"CacheFile={cachePath}",
                "The cache is derived data. No FFXIV DAT, INDEX, INDEX2, modlist, or user font package files are changed."
            });
        File.WriteAllText(Path.Combine(backupDirectory, "backup-info.txt"), manifest);
        return backupDirectory;
    }

    private static async Task<IReadOnlyList<string>> FindUnsafeFontBaseResourcesAsync(
        IReadOnlyList<ModsJson> fontResources)
    {
        using var readOnlyTransaction = ModTransaction.BeginReadonlyTransaction();
        var modList = await readOnlyTransaction.GetModList().ConfigureAwait(false);
        var conflicts = new List<string>();

        foreach (var entry in fontResources)
        {
            var originalOffset = await readOnlyTransaction
                .Get8xDataOffset(entry.FullPath, forceOriginal: true)
                .ConfigureAwait(false);
            var existingMod = modList.GetMod(entry.FullPath);

            var datIsOriginal = true;
            var datNumber = -1;
            if (originalOffset != 0)
            {
                var dataFile = IOUtil.GetDataFileFromPath(entry.FullPath);
                datNumber = IOUtil.Offset8xToParts(originalOffset).DatNum;
                try
                {
                    datIsOriginal = Dat.IsOriginalDat(dataFile, datNumber);
                }
                catch
                {
                    datIsOriginal = false;
                }
            }

            if (existingMod is null && datIsOriginal)
                continue;

            var description = originalOffset == 0
                ? "base offset is 0 (new resource)"
                : $"base offset is DAT{datNumber} ({(datIsOriginal ? "original" : "marked modified")})";

            var owner = existingMod is null
                ? "no matching TexTools mod-list entry"
                : string.IsNullOrWhiteSpace(existingMod.Value.ModPack)
                    ? "an unassigned existing TexTools mod"
                    : $"TexTools mod pack '{existingMod.Value.ModPack}'";

            conflicts.Add($"{entry.FullPath} — {description}; {owner}");
        }

        return conflicts;
    }

    private static string BuildUnsafeBaseResourceMessage(IReadOnlyList<string> conflicts)
    {
        var details = string.Join(
            Environment.NewLine,
            conflicts.Select(value => " • " + value));

        return
            "TexTools stopped before writing because one or more selected font resources do not have a safe, unmodified base resource. No game files were changed." +
            Environment.NewLine + Environment.NewLine +
            details +
            Environment.NewLine + Environment.NewLine +
            "How to resolve:" + Environment.NewLine +
            "• If a resource is already owned by a TexTools mod pack, uninstall that overlapping font pack in TexTools first; simply disabling it leaves its mod-list record in place." +
            Environment.NewLine +
            "• If its saved base offset is itself in a DAT marked as modified, or there is no matching TexTools mod-list entry, the resource has an untracked/stacked modification. Use XIVLauncher’s Repair game files to restore the official resource, then retry." +
            Environment.NewLine +
            "Do not delete the .modlist file or DAT files manually.";
    }

    private static void EnsureFrameworkTemporaryDirectory()
    {
        // Repeat here as a defensive guard for direct Font Manager service use.
        // App.OnStartup normally sets this before any SQLite access.
        SQLiteSingleFileCompatibility.Configure();

        var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var tempBase = string.IsNullOrWhiteSpace(localApplicationData)
            ? Path.GetTempPath()
            : localApplicationData;

        var preferredDirectory = Path.Combine(
            tempBase,
            "FFXIVLauncherEnhancer",
            "TexToolsTemp");

        try
        {
            Directory.CreateDirectory(preferredDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            preferredDirectory = Path.Combine(
                Path.GetTempPath(),
                "FFXIVLauncherEnhancer",
                "TexToolsTemp");
            Directory.CreateDirectory(preferredDirectory);
        }

        // TexTools' IOUtil.GetFrameworkTempFolder combines this property with
        // "xivmf". Set it explicitly rather than relying on an ambient framework
        // configuration file that may not have been initialized in this process.
        XivCache.FrameworkSettings ??= new xivModdingFramework.Cache.FrameworkSettings();
        XivCache.FrameworkSettings.TempDirectory = preferredDirectory;

        var configuredDirectory = XivCache.FrameworkSettings.TempDirectory;
        if (string.IsNullOrWhiteSpace(configuredDirectory))
            throw new InvalidOperationException("TexTools did not accept a valid temporary directory.");

        Directory.CreateDirectory(configuredDirectory);
        Directory.CreateDirectory(Path.Combine(configuredDirectory, "xivmf"));
    }

    private static string WriteFontOperationDiagnosticLog(
        string operation,
        string stage,
        string gameFolderPath,
        SqPackFontProfile profile,
        Exception exception)
    {
        try
        {
            var localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var logRoot = string.IsNullOrWhiteSpace(localApplicationData)
                ? Path.GetTempPath()
                : localApplicationData;
            var logDirectory = Path.Combine(logRoot, "FFXIVLauncherEnhancer", "Logs");
            Directory.CreateDirectory(logDirectory);

            var logPath = Path.Combine(
                logDirectory,
                $"font-operation-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.log");

            var content = string.Join(
                Environment.NewLine,
                "FFXIV Launcher Enhancer TexTools Font Operation Diagnostic",
                $"TimestampUtc={DateTimeOffset.UtcNow:O}",
                $"Operation={operation}",
                $"Stage={stage}",
                $"ProfileId={profile.Id}",
                $"ProfileName={profile.Name}",
                $"GameFolder={gameFolderPath}",
                $"ApplicationBaseDirectory={AppContext.BaseDirectory}",
                $"FrameworkTempDirectory={XivCache.FrameworkSettings?.TempDirectory}",
                string.Empty,
                "Exception:",
                exception.ToString());

            File.WriteAllText(logPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            Trace.WriteLine($"TexTools font operation failed at '{stage}'. Diagnostic: {logPath}");
            Trace.WriteLine(exception);
            return logPath;
        }
        catch (Exception logException)
        {
            Trace.WriteLine("Unable to write TexTools font operation diagnostic log.");
            Trace.WriteLine(logException);
            Trace.WriteLine(exception);
            return string.Empty;
        }
    }

    internal static async Task EnsureFrameworkInitializedAsync(
        string sqPackDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Give every first-run transaction an explicit, writable temp root before
        // any TexTools cache, mod-list or transaction code can request a temp path.
        EnsureFrameworkTemporaryDirectory();

        // xivModdingFramework resolves Resources/SQL and Resources/DB relative to
        // the entry assembly directory. For single-file apps Assembly.Location
        // can be empty, so keep the process working directory at the app folder.
        if (string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            throw new InvalidOperationException("The Enhancer application base directory is unavailable.");
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        EnsureFrameworkRuntimeResources();
        EnsureFrameworkCacheSchema(sqPackDirectory);

        if (!XivCache.Initialized ||
            !string.Equals(
                Path.GetFullPath(XivCache.GameInfo.GameDirectory.FullName),
                Path.GetFullPath(sqPackDirectory),
                StringComparison.OrdinalIgnoreCase))
        {
            if (ModTransaction.ActiveTransaction is not null)
                throw new InvalidOperationException("A TexTools transaction is already active; close it before switching game installations.");

            var gameInfo = new GameInfo(new DirectoryInfo(sqPackDirectory), XivLanguage.English);
            await XivCache.SetGameInfo(gameInfo, enableCacheWorker: false).ConfigureAwait(false);
        }

        await XivCache.SetCacheWorkerState(false).ConfigureAwait(false);
        EnsureFrameworkModListExists(sqPackDirectory);
    }

    /// <summary>
    /// Some framework entry paths can initialize Modding before the selected game
    /// is assigned, causing its static-constructor bootstrap to return early.
    /// Re-run the pinned framework's own CreateModlist method after GameInfo is set.
    /// A missing list on a clean installation is a valid empty-mod state, not an error.
    /// </summary>
    private static void EnsureFrameworkModListExists(string sqPackDirectory)
    {
        var gameRoot = new DirectoryInfo(sqPackDirectory).Parent?.Parent
            ?? throw new DirectoryNotFoundException(
                $"Cannot resolve the FFXIV game root from SqPack directory: {sqPackDirectory}");

        var modListPath = Path.Combine(gameRoot.FullName, "XivMods.json");
        if (File.Exists(modListPath))
            return;

        var createMethod = typeof(Modding).GetMethod(
            "CreateModlist",
            BindingFlags.Static | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(bool)],
            modifiers: null);

        if (createMethod is null)
        {
            throw new MissingMethodException(
                "The pinned TexTools framework does not expose its expected CreateModlist bootstrap method.");
        }

        try
        {
            createMethod.Invoke(null, [false]);
        }
        catch (TargetInvocationException ex)
        {
            throw new IOException(
                $"TexTools could not create its mod list at '{modListPath}'. Check that the FFXIV game folder is writable and Enhancer has administrator permission.",
                ex.InnerException ?? ex);
        }

        if (!File.Exists(modListPath))
        {
            throw new IOException(
                $"TexTools did not create its required mod list: '{modListPath}'. A clean game installation may not have XivMods.json yet; Enhancer attempted the framework's empty-list bootstrap but the file is still missing.");
        }
    }

    private static async Task<bool> ModPackExistsAsync(string modPackName)
    {
        using var readOnlyTransaction = ModTransaction.BeginReadonlyTransaction();
        var modList = await readOnlyTransaction.GetModList().ConfigureAwait(false);
        return modList.GetModPack(modPackName) is not null;
    }

    internal static string ResolveSqPackDirectory(string gameFolderPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameFolderPath);
        var selected = Path.GetFullPath(gameFolderPath.Trim());
        string? candidate = null;

        if (Path.GetFileName(selected).Equals("ffxiv", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(Path.GetDirectoryName(selected) ?? string.Empty).Equals("sqpack", StringComparison.OrdinalIgnoreCase))
        {
            candidate = selected;
        }
        else if (Path.GetFileName(selected).Equals("sqpack", StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(selected, "ffxiv");
        }
        else if (File.Exists(Path.Combine(selected, "ffxiv_dx11.exe")) ||
                 File.Exists(Path.Combine(selected, "ffxivgame.exe")))
        {
            candidate = Path.Combine(selected, "sqpack", "ffxiv");
        }
        else if (Directory.Exists(Path.Combine(selected, "game", "sqpack", "ffxiv")))
        {
            candidate = Path.Combine(selected, "game", "sqpack", "ffxiv");
        }

        if (candidate is null || !Directory.Exists(candidate))
            throw new DirectoryNotFoundException(
                "Select the FFXIV game folder containing ffxiv_dx11.exe, or the game\\sqpack\\ffxiv folder.");

        var gameDirectory = Path.GetFullPath(Path.Combine(candidate, "..", ".."));
        if (!File.Exists(Path.Combine(gameDirectory, "ffxivgame.ver")))
            throw new FileNotFoundException(
                "The selected folder does not contain the FFXIV version file ffxivgame.ver.",
                Path.Combine(gameDirectory, "ffxivgame.ver"));

        return Path.GetFullPath(candidate);
    }

    internal static void EnsureNoGameClientProcesses()
    {
        foreach (var processName in new[] { "ffxiv_dx11", "ffxiv" })
        {
            var processes = Process.GetProcessesByName(processName);
            try
            {
                if (processes.Length > 0)
                    throw new InvalidOperationException(
                        "Close every FFXIV game client before importing, enabling, disabling or removing a font mod. TexTools writes resources as part of a transaction.");
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }
    }

    private static string CreateSelectionFingerprint(SqPackFontApplyPlan plan)
    {
        var value = string.Join("\n", plan.SelectedOptionKeys
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    private static void EnsureSameGameInstallation(FontInstallMetadata state, string sqPackDirectory)
    {
        if (!string.Equals(
                Path.GetFullPath(state.GameSqPackDirectory),
                Path.GetFullPath(sqPackDirectory),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "This font profile is installed in a different FFXIV installation. Select that installation and uninstall the font before moving the profile.");
        }
    }

    private IReadOnlyList<(SqPackFontProfile Profile, FontInstallMetadata State)> FindManagedFontInstallations(
        string sqPackDirectory)
    {
        var targetDirectory = NormalizeDirectoryPath(sqPackDirectory);
        var installations = new List<(SqPackFontProfile Profile, FontInstallMetadata State)>();

        foreach (var profile in _packageService.GetProfiles())
        {
            FontInstallMetadata? state;
            try
            {
                state = ReadInstallState(profile);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException)
            {
                // A damaged or inaccessible profile record is not safe to treat
                // as an Enhancer-owned install, so leave it untouched.
                continue;
            }

            if (state is null ||
                string.IsNullOrWhiteSpace(state.GameSqPackDirectory) ||
                !string.Equals(state.ProfileId, profile.Id, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    state.ModPackName,
                    $"{ModPackNamePrefix} {profile.Id}",
                    StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                if (string.Equals(
                        NormalizeDirectoryPath(state.GameSqPackDirectory),
                        targetDirectory,
                        StringComparison.OrdinalIgnoreCase))
                {
                    installations.Add((profile, state));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                // Invalid stored paths never authorize a game-file operation.
            }
        }

        return installations
            .OrderBy(x => x.State.InstalledAtUtc)
            .ThenBy(x => x.Profile.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string NormalizeDirectoryPath(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private FontInstallMetadata? ReadInstallState(SqPackFontProfile profile)
    {
        var directory = GetProfileDirectory(profile);
        var path = Path.Combine(directory, StateFileName);
        if (!File.Exists(path))
            return null;

        return JsonSerializer.Deserialize<FontInstallMetadata>(
            File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("The TexTools font installation record is invalid.");
    }

    private void WriteInstallState(SqPackFontProfile profile, FontInstallMetadata state)
    {
        var directory = GetProfileDirectory(profile);
        var path = Path.Combine(directory, StateFileName);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(state, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }

    private void DeleteInstallState(SqPackFontProfile profile)
    {
        var path = Path.Combine(GetProfileDirectory(profile), StateFileName);
        if (File.Exists(path))
            File.Delete(path);
    }

    private string GetProfileDirectory(SqPackFontProfile profile)
    {
        var directory = Path.GetFullPath(
            Path.GetDirectoryName(profile.PackagePath)
            ?? throw new InvalidOperationException("The stored TTMP2 package directory is unavailable."));
        var root = Path.GetFullPath(_packageService.ProfilesDirectory);
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (!directory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The font profile is outside the Enhancer-managed package directory.");
        return directory;
    }

    private sealed record FontInstallMetadata(
        string ProfileId,
        string ModPackName,
        string GameSqPackDirectory,
        string PackageSha256,
        string SelectionFingerprint,
        DateTimeOffset InstalledAtUtc,
        DateTimeOffset UpdatedAtUtc,
        bool IsEnabled,
        int FormatVersion);
}

public sealed record TexToolsFontInstallState(
    bool IsInstalled,
    bool IsEnabled,
    string? GameSqPackDirectory,
    string? ModPackName);

public sealed record TexToolsFontInstallResult(
    string ModPackName,
    int ResourceCount,
    bool WasAlreadyInstalled);

public sealed record TexToolsFontEngineProgress(
    double Percent,
    string Message);

public sealed record TexToolsFontResetResult(
    int RemovedModPacks,
    int StaleInstallRecordsCleaned);
