using System;
using System.Collections.Generic;
using System.Linq;

namespace FFXIVLauncherEnhancer.Models;

public sealed record Ttmp2ResourceEntry(
    string Name,
    string Category,
    string FullPath,
    long ModOffset,
    long ModSize,
    string DatFile,
    bool IsDefault,
    string ResourceType,
    bool IsPathSafe,
    bool IsPayloadRangeValid,
    int? PageIndex,
    string? GroupName,
    string? OptionName)
{
    public bool IsFontRelated =>
        ResourceType is "FDT" ||
        (ResourceType is "TEX" && FullPath.Contains("font", StringComparison.OrdinalIgnoreCase));

    public bool IsSafeCandidate => IsPathSafe && IsPayloadRangeValid;

    public string ValidationStatus => IsSafeCandidate ? "Valid" : "Invalid";
}

public sealed record Ttmp2OptionSummary(
    int PageIndex,
    string GroupName,
    string Name,
    string Description,
    string SelectionType,
    int ResourceCount,
    int FontResourceCount);

public sealed record Ttmp2InspectionResult(
    string PackagePath,
    string PackageName,
    string Author,
    string PackageVersion,
    string TtmpVersion,
    string PackageType,
    string MinimumFrameworkVersion,
    string MplEntryName,
    string MpdEntryName,
    long MpdLength,
    IReadOnlyList<Ttmp2ResourceEntry> Resources,
    IReadOnlyList<Ttmp2OptionSummary> Options,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;

    public int FontResourceCount => Resources.Count(x => x.IsFontRelated);

    public int FdtResourceCount => Resources.Count(x => x.ResourceType == "FDT");

    public int TexResourceCount => Resources.Count(x => x.ResourceType == "TEX");

    public int DefaultResourceCount => Resources.Count(x => x.IsDefault);

    public int UnsafeResourceCount => Resources.Count(x => !x.IsSafeCandidate);

    public long TotalDeclaredPayloadBytes =>
        Resources.Where(x => x.IsPayloadRangeValid).Sum(x => x.ModSize);
}
