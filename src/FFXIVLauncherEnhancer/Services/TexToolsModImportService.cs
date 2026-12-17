using System.IO;
using System.Linq;
using xivModdingFramework.Cache;
using xivModdingFramework.Helpers;
using xivModdingFramework.Mods;
using xivModdingFramework.Mods.DataContainers;
using xivModdingFramework.Mods.FileTypes;
using xivModdingFramework.Mods.FileTypes.PMP;
using xivModdingFramework.SqPack.FileTypes;

namespace FFXIVLauncherEnhancer.Services;

/// <summary>
/// Loads and imports mod packs with the same native TexTools/xivModdingFramework
/// readers and transaction engine used by TexTools. No custom DAT/INDEX writer
/// or custom PMP/TTMP payload parser is used here.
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
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        await TexToolsFontModService.OperationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        ModTransaction? transaction = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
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

            XivCache.GameWriteEnabled = true;
            var transactionSettings = new ModTransactionSettings
            {
                StorageType = EFileStorageType.CompressedIndividual,
                Target = ETransactionTarget.GameFiles,
                TargetPath = sqPackDirectory,
                Unsafe = false
            };

            progress?.Report(new TexToolsModImportProgress(0, 0, "Starting TexTools transaction..."));
            transaction = await ModTransaction.BeginTransaction(
                writeEnabled: true,
                settings: transactionSettings).ConfigureAwait(false);

            List<string> imported;
            List<string> notImported;
            float duration;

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
                    transaction).ConfigureAwait(false);

                imported = result.Imported ?? [];
                notImported = result.NotImported ?? [];
                duration = result.Duration;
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
                    transaction).ConfigureAwait(false);

                imported = result.Imported ?? [];
                notImported = result.NotImported ?? [];
                duration = result.Duration;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (duration < 0)
                throw new OperationCanceledException("TexTools cancelled the mod import.");

            if (imported.Count == 0)
                throw new InvalidDataException(
                    "TexTools did not import any resources. The transaction will be cancelled.");

            progress?.Report(new TexToolsModImportProgress(
                imported.Count,
                imported.Count,
                "Committing TexTools transaction..."));

            await ModTransaction.CommitTransaction(transaction).ConfigureAwait(false);
            transaction = null;

            return new TexToolsModImportResult(
                imported.Count,
                notImported.Count,
                duration,
                imported,
                notImported);
        }
        catch
        {
            if (transaction is not null &&
                transaction.State is not ETransactionState.Closed and not ETransactionState.Invalid)
            {
                try
                {
                    await ModTransaction.CancelTransaction(transaction, graceful: true)
                        .ConfigureAwait(false);
                }
                catch (Exception rollbackException)
                {
                    System.Diagnostics.Trace.WriteLine("TexTools mod-import rollback failed.");
                    System.Diagnostics.Trace.WriteLine(rollbackException);
                }
            }

            throw;
        }
        finally
        {
            TexToolsFontModService.OperationGate.Release();
        }
    }

    private static List<ModsJson> GetSelectedTtmpResources(WizardData wizard)
    {
        var selected = new List<ModsJson>();
        foreach (var page in wizard.DataPages)
        {
            foreach (var group in page.Groups)
            {
                if (group.ModOption is not ModGroupJson sourceGroup)
                    continue;

                var count = Math.Min(group.Options.Count, sourceGroup.OptionList?.Count ?? 0);
                for (var index = 0; index < count; index++)
                {
                    if (!group.Options[index].Selected)
                        continue;

                    var rawOption = sourceGroup.OptionList[index];
                    if (rawOption.ModsJsons is not null)
                        selected.AddRange(rawOption.ModsJsons);
                }
            }
        }

        foreach (var mod in selected)
            mod.ModPackEntry = wizard.ModPack;

        return selected;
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

    public string PackageName => WizardData.MetaPage.Name;
    public string Author => WizardData.MetaPage.Author;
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
    IReadOnlyList<string> NotImportedPaths);
