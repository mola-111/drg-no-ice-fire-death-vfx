namespace ModBuilder;

internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0)
            {
                PrintUsage();
                return 1;
            }

            switch (args[0])
            {
                case "inspect":
                    if (args.Length < 2) { PrintUsage(); return 1; }
                    return Inspector.Run(args[1], args.Length >= 3 ? args[2] : null);

                case "build-standalone":
                    return RunBuildStandalone(args.Skip(1).ToArray());

                case "patch-stock":
                    return RunPatchStock(args.Skip(1).ToArray());

                case "patch-single-niagara":
                    if (args.Length < 3) { PrintUsage(); return 1; }
                    int disabled = StockPatcher.PatchNiagaraSystemFile(args[1], args[2]);
                    Console.WriteLine($"Disabled {disabled} Niagara emitter handle(s): {args[1]} -> {args[2]}");
                    return 0;

                case "patch-single-particle":
                    if (args.Length < 3) { PrintUsage(); return 1; }
                    int edits = StockPatcher.PatchParticleSystemFile(args[1], args[2]);
                    Console.WriteLine($"Applied {edits} Cascade particle edit(s): {args[1]} -> {args[2]}");
                    return 0;

                default:
                    Console.Error.WriteLine($"Unknown command: {args[0]}");
                    PrintUsage();
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FATAL: {ex}");
            return 1;
        }
    }

    private static int RunBuildStandalone(string[] args)
    {
        string manifestPath = null;
        string outDir = null;
        bool onlyFrozen = false, onlyFire = false, noCooked = false, includeFreezeStart = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--manifest": manifestPath = args[++i]; break;
                case "--out": outDir = args[++i]; break;
                case "--only-frozen": onlyFrozen = true; break;
                case "--only-fire": onlyFire = true; break;
                case "--no-cooked": noCooked = true; break;
                case "--include-freeze-start": includeFreezeStart = true; break;
                default: throw new ArgumentException($"Unknown flag: {args[i]}");
            }
        }

        if (string.IsNullOrEmpty(manifestPath) || string.IsNullOrEmpty(outDir))
            throw new ArgumentException("Required flags: --manifest <path> --out <dir>");

        var manifest = TargetManifest.Load(manifestPath);
        var selected = manifest.Filter(onlyFrozen, onlyFire, noCooked, includeFreezeStart);
        Console.WriteLine($"Building standalone cooked UE 4.27 overrides for {selected.Count} target(s) -> {outDir}");

        foreach (var t in selected)
        {
            var asset = t.Class switch
            {
                "ParticleSystem" => ParticleSystemBuilder.Build(t.PackagePath, t.Id),
                "NiagaraSystem" => NiagaraSystemBuilder.Build(t.PackagePath, t.Id),
                _ => throw new NotSupportedException($"Unsupported asset class: {t.Class}"),
            };

            string dstUasset = Path.Combine(outDir, $"{t.ContentPath}.uasset");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dstUasset))!);
            asset.Write(dstUasset);

            long uassetLen = new FileInfo(dstUasset).Length;
            long uexpLen = new FileInfo(Path.ChangeExtension(dstUasset, ".uexp")).Length;
            Console.WriteLine($"  [BUILT {t.Class,-14}] {t.PackagePath} (uasset={uassetLen} B, uexp={uexpLen} B)");
        }

        Console.WriteLine($"Done: wrote {selected.Count * 2} files.");
        return 0;
    }

    private static int RunPatchStock(string[] args)
    {
        string manifestPath = null;
        string stockPak = null;
        string repakPath = null;
        string outDir = null;
        bool onlyFrozen = false, onlyFire = false, noCooked = false, includeFreezeStart = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--manifest": manifestPath = args[++i]; break;
                case "--stock-pak": stockPak = args[++i]; break;
                case "--repak": repakPath = args[++i]; break;
                case "--out": outDir = args[++i]; break;
                case "--only-frozen": onlyFrozen = true; break;
                case "--only-fire": onlyFire = true; break;
                case "--no-cooked": noCooked = true; break;
                case "--include-freeze-start": includeFreezeStart = true; break;
                default: throw new ArgumentException($"Unknown flag: {args[i]}");
            }
        }

        if (string.IsNullOrEmpty(manifestPath) || string.IsNullOrEmpty(stockPak) ||
            string.IsNullOrEmpty(repakPath) || string.IsNullOrEmpty(outDir))
            throw new ArgumentException("Required flags: --manifest <path> --stock-pak <path> --repak <path> --out <dir>");

        var manifest = TargetManifest.Load(manifestPath);
        var selected = manifest.Filter(onlyFrozen, onlyFire, noCooked, includeFreezeStart);
        return StockPatcher.PatchFromStockPak(stockPak, repakPath, manifest, selected, outDir);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage:");
        Console.WriteLine("  ModBuilder inspect <uasset> [outJson]");
        Console.WriteLine("  ModBuilder build-standalone --manifest <targets.json> --out <dir> [--only-frozen|--only-fire] [--no-cooked] [--include-freeze-start]");
        Console.WriteLine("  ModBuilder patch-stock --manifest <targets.json> --stock-pak <FSD-WindowsNoEditor.pak> --repak <repak> --out <dir> [filter flags]");
        Console.WriteLine("  ModBuilder patch-single-niagara <in.uasset> <out.uasset>");
        Console.WriteLine("  ModBuilder patch-single-particle <in.uasset> <out.uasset>");
    }
}
