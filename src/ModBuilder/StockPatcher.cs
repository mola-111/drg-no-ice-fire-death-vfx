using System.Diagnostics;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace ModBuilder;

/// <summary>
/// In-place stock asset patcher for users who have Deep Rock Galactic's FSD-WindowsNoEditor.pak locally.
/// Disables emitters inside stock Cascade UParticleSystem and Niagara UNiagaraSystem assets
/// without replacing the asset structure.
/// </summary>
internal static class StockPatcher
{
    public static int PatchParticleSystemFile(string inputUasset, string outputUasset)
    {
        var asset = new UAsset(inputUasset, EngineVersion.VER_UE4_27);
        int changes = 0;

        foreach (var exp in asset.Exports.OfType<NormalExport>())
        {
            var cls = exp.GetExportClassType()?.ToString();
            if (cls == "ParticleLODLevel")
            {
                var enabled = exp.Data.OfType<BoolPropertyData>()
                    .FirstOrDefault(p => p.Name.ToString() == "bEnabled");
                if (enabled == null)
                {
                    asset.AddNameReference(FString.FromString("BoolProperty"));
                    enabled = new BoolPropertyData(FName.FromString(asset, "bEnabled")) { Value = false };
                    exp.Data.Add(enabled);
                    changes++;
                }
                else if (enabled.Value)
                {
                    enabled.Value = false;
                    changes++;
                }
            }
            else if (cls == "ParticleModuleSpawn")
            {
                var burstList = exp.Data.OfType<ArrayPropertyData>()
                    .FirstOrDefault(p => p.Name.ToString() == "BurstList");
                if (burstList is { Value.Length: > 0 })
                {
                    burstList.DummyStruct ??= burstList.Value[0] as StructPropertyData;
                    burstList.Value = Array.Empty<PropertyData>();
                    changes++;
                }

                var rateScale = exp.Data.OfType<StructPropertyData>()
                    .FirstOrDefault(p => p.Name.ToString() == "RateScale");
                if (rateScale != null)
                {
                    changes += ZeroRawDistributionFloat(rateScale);
                }

                var rate = exp.Data.OfType<StructPropertyData>()
                    .FirstOrDefault(p => p.Name.ToString() == "Rate");
                if (rate != null)
                {
                    changes += ZeroRawDistributionFloat(rate);
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputUasset))!);
        asset.Write(outputUasset);
        return changes;
    }

    public static int PatchNiagaraSystemFile(string inputUasset, string outputUasset)
    {
        var asset = new UAsset(inputUasset, EngineVersion.VER_UE4_27);
        int disabledEmitters = 0;

        foreach (var exp in asset.Exports.OfType<NormalExport>())
        {
            if (exp.GetExportClassType()?.ToString() != "NiagaraSystem")
                continue;

            var handles = exp.Data.OfType<ArrayPropertyData>()
                .FirstOrDefault(p => p.Name.ToString() == "EmitterHandles");
            if (handles?.Value == null)
                continue;

            foreach (var elem in handles.Value.OfType<StructPropertyData>())
            {
                var isEnabled = elem.Value?.OfType<BoolPropertyData>()
                    .FirstOrDefault(p => p.Name.ToString() == "bIsEnabled");
                if (isEnabled == null)
                {
                    asset.AddNameReference(FString.FromString("BoolProperty"));
                    elem.Value ??= new List<PropertyData>();
                    elem.Value.Add(new BoolPropertyData(FName.FromString(asset, "bIsEnabled")) { Value = false });
                    disabledEmitters++;
                }
                else if (isEnabled.Value)
                {
                    isEnabled.Value = false;
                    disabledEmitters++;
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputUasset))!);
        asset.Write(outputUasset);
        return disabledEmitters;
    }

    public static int PatchFromStockPak(
        string stockPakPath,
        string repakPath,
        TargetManifest manifest,
        List<TargetEntry> selected,
        string outputDir)
    {
        if (!File.Exists(stockPakPath))
            throw new FileNotFoundException($"Stock pak not found: {stockPakPath}");
        if (!File.Exists(repakPath))
            throw new FileNotFoundException($"repak binary not found: {repakPath}");

        string tmpExtract = Path.Combine(Path.GetTempPath(), $"drg_stock_extract_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpExtract);
        try
        {
            var psi = new ProcessStartInfo(repakPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("unpack");
            psi.ArgumentList.Add(stockPakPath);
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add(tmpExtract);
            foreach (var t in selected)
            {
                psi.ArgumentList.Add("-i");
                psi.ArgumentList.Add($"{t.ContentPath}.*");
            }
            using (var proc = Process.Start(psi)!)
            {
                string stderr = proc.StandardError.ReadToEnd();
                string stdout = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit();
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException($"repak unpack failed ({proc.ExitCode}): {stdout}\n{stderr}");
            }

            foreach (var t in selected)
            {
                string srcUasset = Path.Combine(tmpExtract, $"{t.ContentPath}.uasset");
                string dstUasset = Path.Combine(outputDir, $"{t.ContentPath}.uasset");
                if (!File.Exists(srcUasset))
                    throw new FileNotFoundException($"Target missing from extracted stock pak: {t.ContentPath}.uasset");

                if (t.Class == "ParticleSystem")
                {
                    int n = PatchParticleSystemFile(srcUasset, dstUasset);
                    Console.WriteLine($"  [PATCHED Cascade] {t.Id}: {n} emitter/spawn edits -> {dstUasset}");
                }
                else if (t.Class == "NiagaraSystem")
                {
                    int n = PatchNiagaraSystemFile(srcUasset, dstUasset);
                    Console.WriteLine($"  [PATCHED Niagara] {t.Id}: {n} emitter handle(s) disabled -> {dstUasset}");
                }
            }
        }
        finally
        {
            if (Directory.Exists(tmpExtract))
                Directory.Delete(tmpExtract, recursive: true);
        }
        return 0;
    }

    private static int ZeroRawDistributionFloat(StructPropertyData rawDist)
    {
        int edits = 0;
        if (rawDist.Value == null) return 0;

        foreach (var field in rawDist.Value)
        {
            if (field is FloatPropertyData fp && fp.Name.ToString() is "MinValue" or "MaxValue")
            {
                if (fp.Value != 0.0f) { fp.Value = 0.0f; edits++; }
            }
            else if (field is StructPropertyData sp && sp.Name.ToString() == "LookupTable" && sp.Value != null)
            {
                var vals = sp.Value.OfType<ArrayPropertyData>().FirstOrDefault(a => a.Name.ToString() == "Values");
                if (vals?.Value != null)
                {
                    foreach (var v in vals.Value.OfType<FloatPropertyData>())
                    {
                        if (v.Value != 0.0f) { v.Value = 0.0f; edits++; }
                    }
                }
            }
        }
        return edits;
    }
}
