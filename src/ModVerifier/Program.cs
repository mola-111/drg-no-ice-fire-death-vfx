using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Niagara;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Assets.Objects.Properties;
using CUE4Parse.UE4.Objects.Niagara;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Versions;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace ModVerifier;

internal static class Program
{
    private static readonly HashSet<string> AllowedImportRoots = new(StringComparer.Ordinal)
    {
        "/Script/CoreUObject",
        "/Script/Engine",
        "/Script/Niagara",
    };

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            return args[0] switch
            {
                "verify-pak" => RunVerifyPak(args.Skip(1).ToArray()),
                "verify-niagara-file" => RunVerifyNiagaraFile(args.Skip(1).ToArray()),
                _ => UnknownCommand(args[0]),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"VERIFY FAIL: {ex}");
            return 1;
        }
    }

    private static int UnknownCommand(string cmd)
    {
        Console.Error.WriteLine($"Unknown command: {cmd}");
        PrintUsage();
        return 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  ModVerifier verify-pak --pak <mod.pak> --manifest <targets.json> --usmap <FSD.usmap> [--stage <dir>] [--only-frozen|--only-fire] [--no-cooked] [--include-freeze-start]");
        Console.WriteLine("  ModVerifier verify-niagara-file --uasset <path.uasset> --usmap <FSD.usmap> [--expect-all-emitters-disabled]");
    }

    private static int RunVerifyPak(string[] args)
    {
        string pakPath = null;
        string manifestPath = null;
        string usmapPath = null;
        string stageDir = null;
        bool onlyFrozen = false, onlyFire = false, noCooked = false, includeFreezeStart = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pak": pakPath = args[++i]; break;
                case "--manifest": manifestPath = args[++i]; break;
                case "--usmap": usmapPath = args[++i]; break;
                case "--stage": stageDir = args[++i]; break;
                case "--only-frozen": onlyFrozen = true; break;
                case "--only-fire": onlyFire = true; break;
                case "--no-cooked": noCooked = true; break;
                case "--include-freeze-start": includeFreezeStart = true; break;
                default: throw new ArgumentException($"Unknown flag: {args[i]}");
            }
        }

        if (string.IsNullOrEmpty(pakPath) || string.IsNullOrEmpty(manifestPath) || string.IsNullOrEmpty(usmapPath))
            throw new ArgumentException("Required flags: --pak <path> --manifest <path> --usmap <path>");

        pakPath = Path.GetFullPath(pakPath);
        usmapPath = Path.GetFullPath(usmapPath);
        if (!File.Exists(pakPath)) throw new FileNotFoundException($"PAK not found: {pakPath}");
        if (!File.Exists(usmapPath)) throw new FileNotFoundException($"USMAP not found: {usmapPath}");

        var manifest = TargetManifest.Load(manifestPath);
        var selected = manifest.Filter(onlyFrozen, onlyFire, noCooked, includeFreezeStart);

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"drg_verify_{Guid.NewGuid():N}");
        string pakDir = Path.Combine(tmpRoot, "pak");
        string extractDir = Path.Combine(tmpRoot, "extracted");
        string roundtripDir = Path.Combine(tmpRoot, "roundtrip");
        Directory.CreateDirectory(pakDir);
        Directory.CreateDirectory(extractDir);
        Directory.CreateDirectory(roundtripDir);

        try
        {
            string linkPath = Path.Combine(pakDir, Path.GetFileName(pakPath));
            File.CreateSymbolicLink(linkPath, pakPath);

            using var provider = new DefaultFileProvider(
                pakDir,
                SearchOption.TopDirectoryOnly,
                new VersionContainer(EGame.GAME_UE4_27),
                StringComparer.OrdinalIgnoreCase);
            provider.MappingsContainer = new FileUsmapTypeMappingsProvider(usmapPath);
            provider.Initialize();
            provider.Mount();

            int expectedFileCount = selected.Count * 2;
            Console.WriteLine($"[CUE4Parse] Mounted {Path.GetFileName(pakPath)}: {provider.Files.Count} file(s) (expected {expectedFileCount})");
            if (provider.Files.Count != expectedFileCount)
            {
                var actual = string.Join(", ", provider.Files.Keys.OrderBy(k => k));
                throw new InvalidDataException($"Unexpected file count in PAK: got {provider.Files.Count}, expected {expectedFileCount}. Files: {actual}");
            }

            foreach (var t in selected)
            {
                string expectedUasset = $"{t.ContentPath}.uasset";
                string expectedUexp = $"{t.ContentPath}.uexp";
                AssertCondition(provider.Files.ContainsKey(expectedUasset), $"Missing in PAK: {expectedUasset}");
                AssertCondition(provider.Files.ContainsKey(expectedUexp), $"Missing in PAK: {expectedUexp}");
            }

            int cascadeCount = 0;
            int niagaraCount = 0;

            foreach (var t in selected)
            {
                Console.WriteLine($"Checking [{t.Class}] {t.ContentPath} ...");

                // 1) CUE4Parse full deserialization check
                var pkg = provider.LoadPackage(t.ContentPath);
                var exports = pkg.GetExports().ToArray();

                if (t.Class == "ParticleSystem")
                {
                    VerifyCue4ParseParticleSystem(t, exports);
                    cascadeCount++;
                }
                else if (t.Class == "NiagaraSystem")
                {
                    VerifyCue4ParseNiagaraSystem(t, exports);
                    niagaraCount++;
                }
                else
                {
                    throw new NotSupportedException($"Unsupported target class: {t.Class}");
                }

                // 2) Extract bytes from PAK and optionally compare against build/stage
                byte[] uassetBytes = provider.SaveAsset($"{t.ContentPath}.uasset");
                byte[] uexpBytes = provider.SaveAsset($"{t.ContentPath}.uexp");

                string extUasset = Path.Combine(extractDir, $"{t.ContentPath}.uasset");
                string extUexp = Path.Combine(extractDir, $"{t.ContentPath}.uexp");
                Directory.CreateDirectory(Path.GetDirectoryName(extUasset)!);
                File.WriteAllBytes(extUasset, uassetBytes);
                File.WriteAllBytes(extUexp, uexpBytes);

                if (!string.IsNullOrEmpty(stageDir))
                {
                    string stageUasset = Path.Combine(stageDir, $"{t.ContentPath}.uasset");
                    string stageUexp = Path.Combine(stageDir, $"{t.ContentPath}.uexp");
                    AssertShaEqual(stageUasset, extUasset, $"PAK vs stage (.uasset) {t.Id}");
                    AssertShaEqual(stageUexp, extUexp, $"PAK vs stage (.uexp) {t.Id}");
                }

                // 3) UAssetAPI independent header, import whitelist, EDL graph, and byte-identical round-trip
                string rtUasset = Path.Combine(roundtripDir, $"{t.ContentPath}.uasset");
                string rtUexp = Path.Combine(roundtripDir, $"{t.ContentPath}.uexp");
                Directory.CreateDirectory(Path.GetDirectoryName(rtUasset)!);

                VerifyUAssetAuditAndRoundTrip(t, extUasset, extUexp, rtUasset, rtUexp);
            }

            Console.WriteLine($"VERIFY PASS: {selected.Count} target(s) ({cascadeCount} Cascade, {niagaraCount} Niagara) passed CUE4Parse + UAssetAPI + import whitelist + EDL + byte-identical round-trip.");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    private static void VerifyCue4ParseParticleSystem(TargetEntry t, UObject[] exports)
    {
        AssertCondition(exports.Length == 1, $"{t.Id}: expected 1 export, got {exports.Length}");
        var exp = exports[0];
        AssertCondition(
            exp is UParticleSystem || string.Equals(exp.ExportType, "ParticleSystem", StringComparison.Ordinal),
            $"{t.Id}: expected ParticleSystem export, got {exp.GetType().Name} ({exp.ExportType})");
        AssertCondition(string.Equals(exp.Name, t.Id, StringComparison.Ordinal),
            $"{t.Id}: export name mismatch, got '{exp.Name}'");

        var emitters = exp.GetOrDefault<UScriptArray>("Emitters");
        AssertCondition(emitters != null && emitters.Properties.Count == 0,
            $"{t.Id}: expected empty Emitters array, got {(emitters == null ? "null" : emitters.Properties.Count.ToString())}");

        bool autoDeactivate = exp.GetOrDefault<bool>("bAutoDeactivate", false);
        AssertCondition(autoDeactivate, $"{t.Id}: expected bAutoDeactivate == true");

        Console.WriteLine($"  [CUE4Parse OK] {t.Id}: UParticleSystem, Emitters=0, bAutoDeactivate=true");
    }

    private static void VerifyCue4ParseNiagaraSystem(TargetEntry t, UObject[] exports)
    {
        AssertCondition(exports.Length == 3, $"{t.Id}: expected 3 exports, got {exports.Length}");

        var sys = exports.OfType<UNiagaraSystem>()
            .FirstOrDefault(e => string.Equals(e.Name, t.Id, StringComparison.Ordinal));
        AssertCondition(sys != null, $"{t.Id}: UNiagaraSystem export '{t.Id}' not found");

        var handles = sys!.GetOrDefault<UScriptArray>("EmitterHandles");
        AssertCondition(handles != null && handles.Properties.Count == 0,
            $"{t.Id}: expected empty EmitterHandles array, got {(handles == null ? "null" : handles.Properties.Count.ToString())}");

        AssertCondition(sys.NiagaraEmitterCompiledDataStructs != null && sys.NiagaraEmitterCompiledDataStructs.Count == 0,
            $"{t.Id}: expected NiagaraEmitterCompiledDataStructs.Count == 0, got {(sys.NiagaraEmitterCompiledDataStructs == null ? "null" : sys.NiagaraEmitterCompiledDataStructs.Count.ToString())}");

        bool autoDeactivate = sys.GetOrDefault<bool>("bAutoDeactivate", false);
        AssertCondition(autoDeactivate, $"{t.Id}: expected bAutoDeactivate == true");

        var spawnRef = sys.GetOrDefault<CUE4Parse.UE4.Objects.UObject.FPackageIndex>("SystemSpawnScript");
        var updateRef = sys.GetOrDefault<CUE4Parse.UE4.Objects.UObject.FPackageIndex>("SystemUpdateScript");
        AssertCondition(spawnRef != null && spawnRef.ResolvedObject?.Load() is UNiagaraScript,
            $"{t.Id}: SystemSpawnScript did not resolve to UNiagaraScript");
        AssertCondition(updateRef != null && updateRef.ResolvedObject?.Load() is UNiagaraScript,
            $"{t.Id}: SystemUpdateScript did not resolve to UNiagaraScript");

        var scripts = exports.OfType<UNiagaraScript>().ToList();
        AssertCondition(scripts.Count == 2, $"{t.Id}: expected 2 UNiagaraScript exports, got {scripts.Count}");

        foreach (var script in scripts)
        {
            AssertCondition(script.Name is "SystemSpawnScript" or "SystemUpdateScript",
                $"{t.Id}: unexpected UNiagaraScript name '{script.Name}'");
            AssertCondition(script.LoadedScriptResources == null || script.LoadedScriptResources.Length == 0,
                $"{t.Id}/{script.Name}: expected empty LoadedScriptResources");

            var vm = GetFallbackStruct(script, "CachedScriptVM");
            AssertCondition(vm != null, $"{t.Id}/{script.Name}: missing CachedScriptVM struct");

            var byteCode = vm!.GetOrDefault<UScriptArray>("ByteCode");
            AssertCondition(byteCode != null && byteCode.Properties.Count == 1,
                $"{t.Id}/{script.Name}: expected ByteCode length 1, got {(byteCode == null ? "null" : byteCode.Properties.Count.ToString())}");
            var op0 = byteCode!.Properties[0] as ByteProperty;
            AssertCondition(op0 != null && op0.Value == 0x00,
                $"{t.Id}/{script.Name}: expected ByteCode[0] == 0x00 (VectorVM done)");

            var statusProp = vm.Properties.FirstOrDefault(p => p.Name.Text == "LastCompileStatus")?.Tag;
            string statusStr = statusProp switch
            {
                EnumProperty ep => ep.Value.Text,
                NameProperty np => np.Value.Text,
                _ => statusProp?.GenericValue?.ToString() ?? "",
            };
            AssertCondition(statusStr.Contains("NCS_UpToDate", StringComparison.Ordinal),
                $"{t.Id}/{script.Name}: expected LastCompileStatus NCS_UpToDate, got '{statusStr}'");
        }

        Console.WriteLine($"  [CUE4Parse OK] {t.Id}: UNiagaraSystem, EmitterHandles=0, CompiledData=0, bAutoDeactivate=true, 2x UNiagaraScript (ByteCode=[0x00], NCS_UpToDate)");
    }

    private static FStructFallback GetFallbackStruct(AbstractPropertyHolder holder, string propName)
    {
        var prop = holder.Properties.FirstOrDefault(p => p.Name.Text == propName)?.Tag as StructProperty;
        return prop?.Value?.StructType as FStructFallback;
    }

    private static void VerifyUAssetAuditAndRoundTrip(
        TargetEntry t,
        string srcUasset,
        string srcUexp,
        string rtUasset,
        string rtUexp)
    {
        var ua = new UAsset(srcUasset, EngineVersion.VER_UE4_27);
        AssertCondition(ua.UsesEventDrivenLoader, $"{t.Id}: UsesEventDrivenLoader must be true");
        AssertCondition(ua.UseSeparateBulkDataFiles, $"{t.Id}: UseSeparateBulkDataFiles must be true");
        AssertCondition(ua.IsUnversioned, $"{t.Id}: IsUnversioned must be true");
        AssertCondition(!ua.HasUnversionedProperties, $"{t.Id}: HasUnversionedProperties must be false");
        AssertCondition(ua.PackageFlags.HasFlag(UAssetAPI.UnrealTypes.EPackageFlags.PKG_FilterEditorOnly),
            $"{t.Id}: PKG_FilterEditorOnly flag must be set");

        foreach (var imp in ua.Imports)
        {
            if (imp.OuterIndex.Index == 0)
            {
                string rootName = imp.ObjectName.ToString();
                AssertCondition(AllowedImportRoots.Contains(rootName),
                    $"{t.Id}: forbidden root import '{rootName}' (allowed: {string.Join(", ", AllowedImportRoots)})");
            }
        }

        int impCount = ua.Imports.Count;
        int expCount = ua.Exports.Count;
        for (int i = 0; i < expCount; i++)
        {
            int selfIdx = i + 1;
            var exp = ua.Exports[i];
            CheckDeps(t.Id, selfIdx, "SBC", exp.SerializationBeforeCreateDependencies, impCount, expCount);
            CheckDeps(t.Id, selfIdx, "CBS", exp.CreateBeforeSerializationDependencies, impCount, expCount);
            CheckDeps(t.Id, selfIdx, "SBS", exp.SerializationBeforeSerializationDependencies, impCount, expCount);
            CheckDeps(t.Id, selfIdx, "CBC", exp.CreateBeforeCreateDependencies, impCount, expCount);
        }

        ua.Write(rtUasset);
        AssertShaEqual(srcUasset, rtUasset, $"UAssetAPI round-trip (.uasset) {t.Id}");
        AssertShaEqual(srcUexp, rtUexp, $"UAssetAPI round-trip (.uexp) {t.Id}");

        Console.WriteLine($"  [UAssetAPI OK] {t.Id}: {impCount} import(s) whitelisted, {expCount} export(s) EDL valid, SHA-256 round-trip identical");
    }

    private static void CheckDeps(
        string id,
        int selfIdx,
        string label,
        List<UAssetAPI.UnrealTypes.FPackageIndex> deps,
        int impCount,
        int expCount)
    {
        if (deps == null) return;
        foreach (var d in deps)
        {
            int idx = d.Index;
            bool valid = (idx >= -impCount && idx <= -1) || (idx >= 1 && idx <= expCount);
            AssertCondition(valid, $"{id} export #{selfIdx} {label}: out-of-bounds dependency index {idx}");
            AssertCondition(idx != selfIdx, $"{id} export #{selfIdx} {label}: self-dependency detected");
        }
    }

    private static int RunVerifyNiagaraFile(string[] args)
    {
        string uassetPath = null;
        string usmapPath = null;
        bool expectAllDisabled = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--uasset": uassetPath = args[++i]; break;
                case "--usmap": usmapPath = args[++i]; break;
                case "--expect-all-emitters-disabled": expectAllDisabled = true; break;
                default: throw new ArgumentException($"Unknown flag: {args[i]}");
            }
        }

        if (string.IsNullOrEmpty(uassetPath) || string.IsNullOrEmpty(usmapPath))
            throw new ArgumentException("Required flags: --uasset <path> --usmap <path>");

        uassetPath = Path.GetFullPath(uassetPath);
        string uexpPath = Path.ChangeExtension(uassetPath, ".uexp");
        usmapPath = Path.GetFullPath(usmapPath);
        AssertCondition(File.Exists(uassetPath), $"Missing uasset: {uassetPath}");
        AssertCondition(File.Exists(uexpPath), $"Missing uexp: {uexpPath}");

        string tmpRoot = Path.Combine(Path.GetTempPath(), $"drg_verify_niagara_{Guid.NewGuid():N}");
        string stageContent = Path.Combine(tmpRoot, "FSD", "Content", "Test");
        string rtDir = Path.Combine(tmpRoot, "roundtrip");
        Directory.CreateDirectory(stageContent);
        Directory.CreateDirectory(rtDir);

        try
        {
            string baseName = Path.GetFileNameWithoutExtension(uassetPath);
            string dstUasset = Path.Combine(stageContent, $"{baseName}.uasset");
            string dstUexp = Path.Combine(stageContent, $"{baseName}.uexp");
            File.Copy(uassetPath, dstUasset);
            File.Copy(uexpPath, dstUexp);

            using var provider = new DefaultFileProvider(
                tmpRoot,
                SearchOption.AllDirectories,
                new VersionContainer(EGame.GAME_UE4_27),
                StringComparer.OrdinalIgnoreCase);
            provider.MappingsContainer = new FileUsmapTypeMappingsProvider(usmapPath);
            provider.Initialize();
            provider.Mount();

            string uassetKey = provider.Files.Keys
                .FirstOrDefault(k => k.EndsWith($"/{baseName}.uasset", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(k, $"{baseName}.uasset", StringComparison.OrdinalIgnoreCase))
                ?? throw new FileNotFoundException(
                    $"CUE4Parse did not index {baseName}.uasset (indexed: {string.Join(", ", provider.Files.Keys)})");
            var pkg = provider.LoadPackage(uassetKey);
            var sys = pkg.GetExports().OfType<UNiagaraSystem>().FirstOrDefault();
            AssertCondition(sys != null, $"{baseName}: CUE4Parse did not deserialize UNiagaraSystem");

            var handles = sys!.GetOrDefault<UScriptArray>("EmitterHandles");
            AssertCondition(handles != null && handles.Properties.Count > 0,
                $"{baseName}: expected non-empty EmitterHandles in CUE4Parse");

            int total = handles!.Properties.Count;
            int disabled = 0;
            foreach (var item in handles.Properties)
            {
                var st = (item as StructProperty)?.Value?.StructType as FStructFallback;
                AssertCondition(st != null, $"{baseName}: EmitterHandles element is not FStructFallback");
                bool isEnabled = st!.GetOrDefault<bool>("bIsEnabled", true);
                if (!isEnabled) disabled++;
            }

            if (expectAllDisabled)
            {
                AssertCondition(disabled == total,
                    $"{baseName}: expected all {total} emitters disabled in CUE4Parse, got {disabled}/{total}");
            }

            // UAssetAPI verification + round-trip check
            var ua = new UAsset(uassetPath, EngineVersion.VER_UE4_27);
            var uaSys = ua.Exports.OfType<NormalExport>()
                .FirstOrDefault(e => e.GetExportClassType()?.ToString() == "NiagaraSystem");
            AssertCondition(uaSys != null, $"{baseName}: UAssetAPI did not find NiagaraSystem export");

            var uaHandles = uaSys!.Data.OfType<ArrayPropertyData>()
                .FirstOrDefault(p => p.Name.ToString() == "EmitterHandles");
            AssertCondition(uaHandles?.Value != null && uaHandles.Value.Length == total,
                $"{baseName}: UAssetAPI EmitterHandles count mismatch");

            if (expectAllDisabled)
            {
                foreach (var elem in uaHandles!.Value.OfType<StructPropertyData>())
                {
                    var b = elem.Value?.OfType<BoolPropertyData>()
                        .FirstOrDefault(p => p.Name.ToString() == "bIsEnabled");
                    AssertCondition(b != null && !b.Value,
                        $"{baseName}: UAssetAPI found emitter without bIsEnabled=false");
                }
            }

            string rtUasset = Path.Combine(rtDir, $"{baseName}.uasset");
            ua.Write(rtUasset);
            AssertCondition(File.Exists(rtUasset) && File.Exists(Path.ChangeExtension(rtUasset, ".uexp")),
                $"{baseName}: UAssetAPI round-trip write failed");

            Console.WriteLine($"VERIFY NIAGARA PASS: {baseName} ({disabled}/{total} emitter(s) disabled, CUE4Parse + UAssetAPI round-trip OK)");
            return 0;
        }
        finally
        {
            if (Directory.Exists(tmpRoot))
                Directory.Delete(tmpRoot, recursive: true);
        }
    }

    private static void AssertCondition(bool cond, string message)
    {
        if (!cond)
            throw new InvalidDataException(message);
    }

    private static void AssertShaEqual(string expectedPath, string actualPath, string label)
    {
        string expectedHash = Sha256Hex(expectedPath);
        string actualHash = Sha256Hex(actualPath);
        if (!string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"{label}: SHA-256 mismatch!\n  expected ({expectedPath}): {expectedHash}\n  actual   ({actualPath}): {actualHash}");
        }
    }

    private static string Sha256Hex(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}

internal sealed class TargetManifest
{
    [JsonPropertyName("modName")]
    public string ModName { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; }

    [JsonPropertyName("targets")]
    public List<TargetEntry> Targets { get; set; } = new();

    public static TargetManifest Load(string path)
    {
        var json = File.ReadAllText(path);
        var manifest = JsonSerializer.Deserialize<TargetManifest>(json)
            ?? throw new InvalidDataException($"Failed to parse manifest: {path}");
        if (manifest.Targets.Count == 0)
            throw new InvalidDataException($"Manifest contains no targets: {path}");
        return manifest;
    }

    public List<TargetEntry> Filter(bool onlyFrozen, bool onlyFire, bool noCooked, bool includeFreezeStart)
    {
        var selected = new List<TargetEntry>();
        foreach (var t in Targets)
        {
            if (t.Category == "freeze_start")
            {
                if (includeFreezeStart && !onlyFire)
                    selected.Add(t);
                continue;
            }
            if (!t.DefaultEnabled)
                continue;
            if (onlyFrozen && t.Category != "frozen_shatter")
                continue;
            if (onlyFire && t.Category != "fire_death")
                continue;
            if (noCooked && t.Subcategory == "cooked")
                continue;
            selected.Add(t);
        }
        return selected;
    }
}

internal sealed class TargetEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("category")]
    public string Category { get; set; }

    [JsonPropertyName("subcategory")]
    public string Subcategory { get; set; }

    [JsonPropertyName("defaultEnabled")]
    public bool DefaultEnabled { get; set; } = true;

    [JsonPropertyName("class")]
    public string Class { get; set; }

    [JsonPropertyName("contentPath")]
    public string ContentPath { get; set; }
}
