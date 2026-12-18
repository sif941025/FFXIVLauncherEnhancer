using System.IO;
using System.Linq;
using xivModdingFramework.Cache;
using xivModdingFramework.Helpers;
using xivModdingFramework.Mods;
using xivModdingFramework.Mods.DataContainers;
using xivModdingFramework.Mods.Enums;
using xivModdingFramework.Mods.FileTypes;
using xivModdingFramework.Mods.FileTypes.PMP;
using xivModdingFramework.SqPack.FileTypes;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Supported write destinations for TexTools mod imports.
/// </summary>
public enum TexToolsModImportTarget
{
    GameFiles,
    PenumbraModFolder
}

/// <summary>
/// Loads mod packs with the native TexTools readers and applies them through
/// xivModdingFramework's game-file or Penumbra-folder transaction target.
/// </summary>
public sealed class TexToolsModImportService
{
    private const string SourceApplication = "FFXIV Launcher Enhancer";

    public async Task<TexToolsModPackagePreview> LoadPreviewAsync(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var fullPath = Path.GetFullPath(sourcePath);

        if (!File.Exists(fullPath) && !Directory.Exists(fullPath))
            throw new FileNotFoundException("The selected mod package or Penumbra folder does not exist.", fullPath);

        var type = TTMP.GetModpackType(fullPath);
        if (type == TTMP.EModpackType.Invalid)
            throw new InvalidDataException(
                "TexTools does not recognize this package. Supported inputs are .PMP, .TTMP, .TTMP2, Penumbra mod folders and their meta.json files.");

        if (type == TTMP.EModpackType.Pmp)
        {
            var isPmpArchive = File.Exists(fullPath) &&
                Path.GetExtension(fullPath).Equals(".pmp", StringComparison.OrdinalIgnoreCase);
            var loaded = await PMP.LoadPMP(fullPath, jsonOnly: false, includeImages: true)
                .ConfigureAwait(false);
            try
            {
                var wizard = await WizardData.FromPmp(loaded.pmp, loaded.path).ConfigureAwait(false);
                return new TexToolsModPackagePreview(
                    fullPath,
                    type,
                    wizard,
                    loaded.path,
                    ownsWorkingDirectory: isPmpArchive,
                    loaded.pmp);
            }
            catch
            {
                if (isPmpArchive)
                    IOUtil.DeleteTempDirectory(loaded.path);
                throw;
            }
        }

        var unzipped = await TTMP.UnzipTtmp(fullPath).ConfigureAwait(false);
        try
        {
            var wizard = type == TTMP.EModpackType.TtmpWizard
                ? await WizardData.FromWizardTtmp(unzipped.Mpl, unzipped.UnzipFolder).ConfigureAwait(false)
                : await WizardData.FromSimpleTtmp(unzipped.Mpl, unzipped.UnzipFolder).ConfigureAwait(false);

            return new TexToolsModPackagePreview(
                fullPath,
                type,
                wizard,
                unzipped.UnzipFolder,
                ownsWorkingDirectory: true,
                pmp: null);
        }
        catch
        {
            IOUtil.DeleteTempDirectory(unzipped.UnzipFolder);
            throw;
        }
    }

    public async Task<TexToolsModImportResult> ImportAsync(
        TexToolsModPackagePreview preview,
        string gameFolderPath,
        IProgress<TexToolsModImportProgress>? progress = null,
        CancellationToken cancellationToken = default,
        TexToolsModImportTarget target = TexToolsModImportTarget.GameFiles,
        string? penumbraModDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!Enum.IsDefined(target))
            throw new ArgumentOutOfRangeException(nameof(target), target, "Unknown TexTools import destination.");

        await TexToolsFontModService.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var writesGameFiles = target == TexToolsModImportTarget.GameFiles;
            if (writesGameFiles)
                TexToolsFontModService.EnsureNoGameClientProcesses();

            var sqPackDirectory = TexToolsFontModService.ResolveSqPackDirectory(gameFolderPath);
            await TexToolsFontModService.EnsureFrameworkInitializedAsync(
                sqPackDirectory, cancellationToken).ConfigureAwait(false);

            if (ModTransaction.ActiveTransaction is not null)
                throw new InvalidOperationException(
                    "Another TexTools transaction is already active. Close the other mod operation and try again.");

            var progressAdapter = new Progress<(int current, int total, string message)>(value =>
            {
                progress?.Report(new TexToolsModImportProgress(
                    value.current,
                    value.total,
                    value.message ?? string.Empty));
            });

            var settings = new ModPackImportSettings
            {
                SourceApplication = SourceApplication,
                AutoAssignSkinMaterials = true,
                UpdateEndwalkerFiles = true,
                UpdatePartialEndwalkerFiles = true,
                ProgressReporter = progressAdapter
            };

            var fontIssues = await ValidateSelectedFontResourcesAsync(preview, cancellationToken)
                .ConfigureAwait(false);
            if (fontIssues.Count > 0)
                throw new InvalidDataException(FdtTextureCompatibilityValidator.FormatIssues(fontIssues));

            var previousTransactionSettings = ModTransaction.GetDefaultSettings()
                ?? throw new InvalidOperationException("TexTools default transaction settings are unavailable.");
            var previousGameWriteEnabled = XivCache.GameWriteEnabled;
            var defaultSettingsChanged = false;
            var destinationDirectoryCreated = false;
            var transactionCommitted = false;
            string? destinationPath = null;

            try
            {
                ModTransactionSettings transactionSettings;
                if (writesGameFiles)
                {
                    // Re-check immediately before starting the write transaction. The game
                    // may have been launched while the package preview was being prepared.
                    TexToolsFontModService.EnsureNoGameClientProcesses();
                    XivCache.GameWriteEnabled = true;

                    transactionSettings = new ModTransactionSettings
                    {
                        StorageType = EFileStorageType.CompressedIndividual,
                        Target = ETransactionTarget.GameFiles,
                        TargetPath = sqPackDirectory,
                        Unsafe = false
                    };
                }
                else
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(penumbraModDirectory);
                    var modDirectory = Path.GetFullPath(penumbraModDirectory.Trim());
                    if (!Directory.Exists(modDirectory))
                        throw new DirectoryNotFoundException(
                            "The selected Penumbra Mod Directory does not exist. Choose the Mod Directory shown in Penumbra Settings.");

                    destinationPath = TexToolsPenumbraDestinationPath.GetUniqueDirectoryPath(
                        modDirectory, preview.PackageName);

                    if (Directory.Exists(preview.SourcePath) &&
                        IsPathWithinDirectory(preview.SourcePath, destinationPath))
                    {
                        throw new InvalidOperationException(
                            "The selected source folder is the Penumbra Mod Directory itself. Choose an individual mod folder or a mod package file instead.");
                    }

                    // The framework writes a standalone Penumbra-style mod folder here,
                    // rather than writing any FFXIV DAT/INDEX resources.
                    Directory.CreateDirectory(destinationPath);
                    destinationDirectoryCreated = true;

                    transactionSettings = new ModTransactionSettings
                    {
                        StorageType = EFileStorageType.UncompressedIndividual,
                        Target = ETransactionTarget.PenumbraModFolder,
                        TargetPath = destinationPath,
                        Unsafe = false
                    };
                }

                ModTransaction.SetDefaultTransactionSettings(transactionSettings);
                defaultSettingsChanged = true;

                List<string> imported;
                List<string> notImported;
                float duration;

                progress?.Report(new TexToolsModImportProgress(
                    0, 0,
                    writesGameFiles
                        ? "Starting TexTools game-file transaction..."
                        : "Starting TexTools Penumbra-folder transaction..."));

                if (preview.PackageType == TTMP.EModpackType.Pmp)
                {
                    var pmp = preview.Pmp
                        ?? throw new InvalidDataException("The loaded Penumbra package data is missing.");

                    // Apply the user's current choices to the native Penumbra JSON model.
                    preview.WizardData.FinalizePmpSelections();
                    var result = await PMP.ImportPMP(
                        pmp,
                        preview.WorkingDirectory,
                        settings,
                        tx: null).ConfigureAwait(false);

                    imported = result.Imported ?? [];
                    notImported = result.NotImported ?? [];
                    duration = result.Duration;
                }
                else if (target == TexToolsModImportTarget.PenumbraModFolder)
                {
                    // A TTMP's selected-resource list is sufficient for a flat game-file
                    // import, but it discards the original wizard structure. Convert the
                    // complete WizardData model to a PMP first so Penumbra receives the
                    // original pages, groups, option types, descriptions, images, default
                    // selections, and per-option file/manipulation payloads.
                    var temporaryPmpPath = Path.Combine(
                        Path.GetTempPath(),
                        "FFXIVLauncherEnhancer-" + Guid.NewGuid().ToString("N") + ".pmp");
                    string? convertedPmpDirectory = null;
                    try
                    {
                        if (preview.WizardData.DataPages
                            .SelectMany(page => page.Groups)
                            .Any(group => group.GroupType == EGroupType.Combining))
                        {
                            throw new InvalidDataException(
                                "This TTMP contains a Combining option group. The pinned TexTools framework does not support converting that group to PMP yet, so the import was stopped rather than silently flattening or losing its options.");
                        }

                        await preview.WizardData.WritePmp(
                            temporaryPmpPath,
                            zip: true,
                            saveExtraFiles: true).ConfigureAwait(false);

                        var converted = await PMP.LoadPMP(
                            temporaryPmpPath,
                            jsonOnly: false,
                            includeImages: true).ConfigureAwait(false);
                        convertedPmpDirectory = converted.path;

                        var result = await PMP.ImportPMP(
                            converted.pmp,
                            converted.path,
                            settings,
                            tx: null).ConfigureAwait(false);

                        imported = result.Imported ?? [];
                        notImported = result.NotImported ?? [];
                        duration = result.Duration;
                    }
                    catch (NotImplementedException ex)
                    {
                        throw new InvalidDataException(
                            "This TTMP contains an option type that the pinned TexTools framework cannot convert to a Penumbra mod while preserving its settings. No flattened import was performed, because that would silently remove the original options.",
                            ex);
                    }
                    finally
                    {
                        if (!string.IsNullOrWhiteSpace(convertedPmpDirectory))
                            IOUtil.DeleteTempDirectory(convertedPmpDirectory);

                        if (File.Exists(temporaryPmpPath))
                        {
                            try { File.Delete(temporaryPmpPath); }
                            catch { /* Best-effort cleanup of the temporary conversion archive. */ }
                        }
                    }
                }
                else
                {
                    var selectedMods = GetSelectedTtmpResources(preview.WizardData);
                    if (selectedMods.Count == 0)
                        throw new InvalidOperationException(
                            "No mod resources are selected. Select at least one option before importing.");

                    var result = await TTMP.ImportModPackAsync(
                        preview.SourcePath,
                        selectedMods,
                        settings,
                        tx: null).ConfigureAwait(false);

                    imported = result.Imported ?? [];
                    notImported = result.NotImported ?? [];
                    duration = result.Duration;
                }

                // The framework commits its transaction before returning. Do not
                // observe cancellation after that point: doing so could make the
                // failure cleanup delete a Penumbra folder that was already committed.
                if (duration < 0)
                    throw new OperationCanceledException("TexTools cancelled the mod import.");

                if (imported.Count == 0)
                    throw new InvalidDataException(
                        "TexTools did not import any resources. No changes were committed.");

                transactionCommitted = true;
                progress?.Report(new TexToolsModImportProgress(
                    imported.Count,
                    imported.Count,
                    writesGameFiles
                        ? "TexTools game-file transaction committed."
                        : "TexTools Penumbra-folder transaction committed."));

                return new TexToolsModImportResult(
                    imported.Count,
                    notImported.Count,
                    duration,
                    imported,
                    notImported,
                    destinationPath);
            }
            finally
            {
                if (defaultSettingsChanged)
                    ModTransaction.SetDefaultTransactionSettings(previousTransactionSettings);

                // GameWriteEnabled is process-wide framework state. Restore it even
                // after failed imports so a Penumbra export cannot leave raw writes enabled.
                XivCache.GameWriteEnabled = previousGameWriteEnabled;

                if (destinationDirectoryCreated && !transactionCommitted &&
                    !string.IsNullOrWhiteSpace(destinationPath) && Directory.Exists(destinationPath))
                {
                    try
                    {
                        // This folder was allocated by this operation and is safe to
                        // remove if the transaction failed before completing.
                        Directory.Delete(destinationPath, recursive: true);
                    }
                    catch
                    {
                        // Preserve the original import exception; a partial folder can
                        // be inspected or removed manually if the filesystem is locked.
                    }
                }
            }
        }
        finally
        {
            TexToolsFontModService.OperationGate.Release();
        }
    }

    private static bool IsPathWithinDirectory(string directoryPath, string candidatePath)
    {
        var directory = Path.GetFullPath(directoryPath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(candidatePath)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var directoryPrefix = directory + Path.DirectorySeparatorChar;

        return candidate.Equals(directory, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(directory + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reads the installed packages directly from TexTools' native ModList (XivMods.json).
    /// This is the source of truth for both the Fonts and Mods views.
    /// </summary>
    public async Task<IReadOnlyList<TexToolsInstalledModPack>> GetInstalledModPacksAsync(
        string gameFolderPath,
        CancellationToken cancellationToken = default)
    {
        await TexToolsFontModService.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Listing is read-only, so it remains available while FFXIV is running.
            var sqPackDirectory = TexToolsFontModService.ResolveSqPackDirectory(gameFolderPath);
            await TexToolsFontModService.EnsureFrameworkInitializedAsync(
                sqPackDirectory, cancellationToken).ConfigureAwait(false);
            return await ReadInstalledModPacksCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TexToolsFontModService.OperationGate.Release();
        }
    }

    public async Task SetModPackEnabledAsync(
        string gameFolderPath,
        string modPackName,
        bool enabled,
        CancellationToken cancellationToken = default)
    {
        await ExecuteModPackActionAsync(
            gameFolderPath,
            modPackName,
            async () => await Modding.SetModpackState(
                enabled ? EModState.Enabled : EModState.Disabled,
                modPackName).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    public async Task UninstallModPackAsync(
        string gameFolderPath,
        string modPackName,
        CancellationToken cancellationToken = default)
    {
        await ExecuteModPackActionAsync(
            gameFolderPath,
            modPackName,
            async () => await Modding.DeleteModPack(modPackName).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Restores the font-only mod packs to their previous TexTools resource offsets.
    /// Mixed packages are deliberately excluded so unrelated assets are not removed.
    /// </summary>
    public async Task<int> RestoreDefaultFontModsAsync(
        string gameFolderPath,
        CancellationToken cancellationToken = default)
    {
        await TexToolsFontModService.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            TexToolsFontModService.EnsureNoGameClientProcesses();
            var sqPackDirectory = TexToolsFontModService.ResolveSqPackDirectory(gameFolderPath);
            await TexToolsFontModService.EnsureFrameworkInitializedAsync(
                sqPackDirectory, cancellationToken).ConfigureAwait(false);

            var installed = await ReadInstalledModPacksCoreAsync(cancellationToken).ConfigureAwait(false);
            // Preserve font packs installed directly by TexTools or other tools.
            // Restore Default Fonts only removes font-only packs imported by Enhancer.
            var fontOnlyPacks = installed
                .Where(x => x.IsFontOnly && x.IsEnhancerManaged)
                .Select(x => x.Name)
                .ToArray();
            if (fontOnlyPacks.Length == 0)
                return 0;

            await WithGameWriteSettingsAsync(sqPackDirectory, async () =>
            {
                foreach (var name in fontOnlyPacks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await Modding.DeleteModPack(name).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

            return fontOnlyPacks.Length;
        }
        finally
        {
            TexToolsFontModService.OperationGate.Release();
        }
    }

    private async Task ExecuteModPackActionAsync(
        string gameFolderPath,
        string modPackName,
        Func<Task> action,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modPackName);
        await TexToolsFontModService.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            TexToolsFontModService.EnsureNoGameClientProcesses();
            var sqPackDirectory = TexToolsFontModService.ResolveSqPackDirectory(gameFolderPath);
            await TexToolsFontModService.EnsureFrameworkInitializedAsync(
                sqPackDirectory, cancellationToken).ConfigureAwait(false);

            await WithGameWriteSettingsAsync(sqPackDirectory, action).ConfigureAwait(false);
        }
        finally
        {
            TexToolsFontModService.OperationGate.Release();
        }
    }

    private static async Task WithGameWriteSettingsAsync(
        string sqPackDirectory,
        Func<Task> action)
    {
        var oldWriteState = XivCache.GameWriteEnabled;
        var previousSettings = ModTransaction.GetDefaultSettings();
        if (previousSettings is null)
            throw new InvalidOperationException("TexTools default transaction settings are unavailable.");

        var gameSettings = new ModTransactionSettings
        {
            StorageType = EFileStorageType.CompressedIndividual,
            Target = ETransactionTarget.GameFiles,
            TargetPath = sqPackDirectory,
            Unsafe = false
        };

        ModTransaction.SetDefaultTransactionSettings(gameSettings);
        try
        {
            XivCache.GameWriteEnabled = true;
            await action().ConfigureAwait(false);
        }
        finally
        {
            XivCache.GameWriteEnabled = oldWriteState;
            ModTransaction.SetDefaultTransactionSettings(previousSettings.Value);
        }
    }

    private static async Task<IReadOnlyList<TexToolsInstalledModPack>> ReadInstalledModPacksCoreAsync(
        CancellationToken cancellationToken)
    {
        using var transaction = ModTransaction.BeginReadonlyTransaction();
        var modList = await transaction.GetModList().ConfigureAwait(false);
        var result = new List<TexToolsInstalledModPack>();

        foreach (var pack in modList.GetModPacks().OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mods = pack.GetMods(modList).Where(x => x.Valid).ToArray();
            var states = new List<EModState>(mods.Length);

            foreach (var mod in mods)
            {
                cancellationToken.ThrowIfCancellationRequested();
                states.Add(await mod.GetState(transaction).ConfigureAwait(false));
            }

            var enabledCount = states.Count(x => x == EModState.Enabled);
            var disabledCount = states.Count(x => x == EModState.Disabled);
            var stateLabel = states.Count == 0
                ? "No resources"
                : enabledCount == states.Count
                    ? "Enabled"
                    : disabledCount == states.Count
                        ? "Disabled"
                        : "Mixed / invalid";

            var fontCount = mods.Count(IsFontResource);
            var sources = string.Join(
                ", ",
                mods.Select(x => x.SourceApplication)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(x => x, StringComparer.OrdinalIgnoreCase));

            result.Add(new TexToolsInstalledModPack(
                pack.Name,
                pack.Author ?? string.Empty,
                pack.Version ?? string.Empty,
                mods.Length,
                stateLabel,
                fontCount > 0,
                mods.Length > 0 && fontCount == mods.Length,
                fontCount,
                sources));
        }

        return result;
    }

    private static bool IsFontResource(Mod mod) =>
        mod.FilePath.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase) ||
        mod.FilePath.StartsWith("common\\font\\", StringComparison.OrdinalIgnoreCase);

    private static List<ModsJson> GetSelectedTtmpResources(WizardData wizard)
    {
        // Use the framework's own selection finalizer. It handles default options,
        // TTMP selection semantics and ModPackEntry linkage exactly as TexTools does.
        return wizard.FinalizeTttmpSelections();
    }

    private static async Task<List<FontTextureCompatibilityIssue>> ValidateSelectedFontResourcesAsync(
        TexToolsModPackagePreview preview,
        CancellationToken cancellationToken)
    {
        var issues = new List<FontTextureCompatibilityIssue>();

        if (preview.Pmp is not null)
        {
            preview.WizardData.FinalizePmpSelections();
            var files = EnumerateSelectedPmpFiles(preview.Pmp);
            foreach (var file in files.Where(x =>
                         x.InternalPath.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase) &&
                         Path.GetExtension(x.InternalPath).Equals(".fdt", StringComparison.OrdinalIgnoreCase)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sourcePath = ResolvePackageFile(preview.WorkingDirectory, file.SourcePath);
                var raw = await File.ReadAllBytesAsync(sourcePath, cancellationToken).ConfigureAwait(false);
                var issue = FdtTextureCompatibilityValidator.Inspect(file.InternalPath, raw);
                if (issue is not null)
                    issues.Add(issue);
            }

            return issues;
        }

        var ttmpMods = GetSelectedTtmpResources(preview.WizardData);
        var mpdPath = Path.Combine(preview.WorkingDirectory, "TTMPD.mpd");
        foreach (var mod in ttmpMods.Where(x =>
                     x.FullPath.StartsWith("common/font/", StringComparison.OrdinalIgnoreCase) &&
                     Path.GetExtension(x.FullPath).Equals(".fdt", StringComparison.OrdinalIgnoreCase)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = new FileStorageInformation
            {
                StorageType = EFileStorageType.CompressedBlob,
                RealPath = mpdPath,
                RealOffset = mod.ModOffset,
                FileSize = mod.ModSize
            };
            var raw = await TransactionDataHandler.GetUncompressedFile(info).ConfigureAwait(false);
            var issue = FdtTextureCompatibilityValidator.Inspect(mod.FullPath, raw);
            if (issue is not null)
                issues.Add(issue);
        }

        return issues;
    }

    private static IEnumerable<(string InternalPath, string SourcePath)> EnumerateSelectedPmpFiles(PMPJson pmp)
    {
        if (pmp.DefaultMod is PmpStandardOptionJson defaultMod)
        {
            foreach (var file in defaultMod.Files)
                yield return (file.Key, file.Value);
        }

        foreach (var group in pmp.Groups)
        {
            var selected = group.SelectedSettings ?? group.DefaultSettings;
            if (group.Type == "Single")
            {
                var index = (int)selected;
                if (index >= 0 && index < group.Options.Count &&
                    group.Options[index] is PmpStandardOptionJson option)
                {
                    foreach (var file in option.Files)
                        yield return (file.Key, file.Value);
                }
            }
            else if (group.Type == "Multi")
            {
                for (var index = 0; index < group.Options.Count && index < 64; index++)
                {
                    if ((selected & (1UL << index)) == 0 ||
                        group.Options[index] is not PmpStandardOptionJson option)
                        continue;

                    foreach (var file in option.Files)
                        yield return (file.Key, file.Value);
                }
            }
            else if (group is PMPCombiningGroupJson combining)
            {
                var container = combining.GetSelectedContainer(selected);
                if (container is null)
                    continue;

                foreach (var file in container.Files)
                    yield return (file.Key, file.Value);
            }
        }
    }

    private static string ResolvePackageFile(string root, string relativePath)
    {
        var fullRoot = Path.GetFullPath(root);
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relativePath));
        var prefix = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The Penumbra package contains a path that escapes its extracted folder.");
        }

        if (!File.Exists(fullPath))
            throw new FileNotFoundException("A file referenced by the Penumbra mod pack is missing.", fullPath);

        return fullPath;
    }
}

public sealed class TexToolsModPackagePreview : IDisposable
{
    private readonly bool _ownsWorkingDirectory;
    private bool _disposed;

    internal TexToolsModPackagePreview(
        string sourcePath,
        TTMP.EModpackType packageType,
        WizardData wizardData,
        string workingDirectory,
        bool ownsWorkingDirectory,
        PMPJson? pmp)
    {
        SourcePath = sourcePath;
        PackageType = packageType;
        WizardData = wizardData;
        WorkingDirectory = workingDirectory;
        _ownsWorkingDirectory = ownsWorkingDirectory;
        Pmp = pmp;
    }

    public string SourcePath { get; }
    public TTMP.EModpackType PackageType { get; }
    public WizardData WizardData { get; }
    public string WorkingDirectory { get; }
    internal PMPJson? Pmp { get; }

    // PMP.ImportPMP writes pmp.Meta.Name/Author into TexTools' native ModList.
    // Use those exact values for post-import registration checks; the Wizard
    // display metadata is presentation data and may be localized or transformed.
    public string PackageName => Pmp?.Meta?.Name ?? WizardData.MetaPage.Name;
    public string Author => Pmp?.Meta?.Author ?? WizardData.MetaPage.Author;
    public int PageCount => WizardData.DataPages.Count;
    public int GroupCount => WizardData.DataPages.Sum(x => x.Groups.Count);
    public int OptionCount => WizardData.DataPages.Sum(x => x.Groups.Sum(y => y.Options.Count));
    public int ResourceCount => WizardData.DataPages
        .Sum(x => x.Groups.Sum(y => y.Options.Sum(z => z.StandardData?.Files.Count ?? 0)));

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_ownsWorkingDirectory)
            IOUtil.DeleteTempDirectory(WorkingDirectory);
    }
}

public sealed record TexToolsModImportProgress(int Current, int Total, string Message);

public sealed record TexToolsModImportResult(
    int ImportedCount,
    int NotImportedCount,
    float DurationSeconds,
    IReadOnlyList<string> ImportedPaths,
    IReadOnlyList<string> NotImportedPaths,
    string? DestinationPath = null);

public sealed record TexToolsInstalledModPack(
    string Name,
    string Author,
    string Version,
    int ResourceCount,
    string State,
    bool ContainsFontResources,
    bool IsFontOnly,
    int FontResourceCount,
    string SourceApplication)
{
    public string CategoryLabel => LocalizationService.Translate(
        IsFontOnly ? "Font" : ContainsFontResources ? "Mixed" : "Mod",
        LocalizationService.CurrentLanguage);

    public string StateLabel =>
        LocalizationService.Translate(State, LocalizationService.CurrentLanguage);

    public bool IsEnhancerManaged =>
        SourceApplication.Contains("FFXIV Launcher Enhancer", StringComparison.OrdinalIgnoreCase);

    public string VersionLabel => string.IsNullOrWhiteSpace(Version) ? "—" : Version;
    public string AuthorLabel => string.IsNullOrWhiteSpace(Author)
        ? LocalizationService.Translate("Unknown", LocalizationService.CurrentLanguage)
        : Author;
    public string SourceLabel => string.IsNullOrWhiteSpace(SourceApplication) ? "—" : SourceApplication;
}
