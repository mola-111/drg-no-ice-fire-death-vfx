using System.Text;
using Newtonsoft.Json;
using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace ModBuilder;

internal static class Inspector
{
    public static int Run(string uassetPath, string outJsonPath = null)
    {
        var asset = new UAsset(uassetPath, EngineVersion.VER_UE4_27);
        Console.WriteLine($"=== ASSET: {uassetPath} ===");
        Console.WriteLine($"LegacyFileVersion: {asset.LegacyFileVersion}");
        Console.WriteLine($"ObjectVersion: {asset.ObjectVersion} (IsUnversioned={asset.IsUnversioned})");
        Console.WriteLine($"ObjectVersionUE5: {asset.ObjectVersionUE5}");
        Console.WriteLine($"PackageFlags: {asset.PackageFlags} (0x{(uint)asset.PackageFlags:X8})");
        Console.WriteLine($"UsesEventDrivenLoader: {asset.UsesEventDrivenLoader}");
        Console.WriteLine($"UseSeparateBulkDataFiles: {asset.UseSeparateBulkDataFiles}");
        Console.WriteLine($"WillSerializeNameHashes: {asset.WillSerializeNameHashes}");
        Console.WriteLine($"IsFilterEditorOnly: {asset.IsFilterEditorOnly}");
        Console.WriteLine($"FolderName: {asset.FolderName}");
        Console.WriteLine($"CustomVersionContainer ({asset.CustomVersionContainer.Count}):");
        foreach (var cv in asset.CustomVersionContainer)
        {
            Console.WriteLine($"  {cv.FriendlyName} ({cv.Key}) = {cv.Version}");
        }
        Console.WriteLine($"Imports ({asset.Imports.Count}):");
        for (int i = 0; i < asset.Imports.Count; i++)
        {
            var imp = asset.Imports[i];
            if (imp.ObjectName.ToString().Contains("Niagara") || imp.ObjectName.ToString().Contains("Script") ||
                imp.ObjectName.ToString().Contains("Particle") || imp.ObjectName.ToString().Contains("Package") ||
                imp.OuterIndex.Index == 0 || i < 20)
            {
                Console.WriteLine($"  -{i + 1,3}: outer={imp.OuterIndex.Index,3} cls={imp.ClassPackage}.{imp.ClassName} name={imp.ObjectName}");
            }
        }
        Console.WriteLine($"Exports ({asset.Exports.Count}):");
        for (int i = 0; i < asset.Exports.Count; i++)
        {
            var exp = asset.Exports[i];
            var clsName = exp.GetExportClassType()?.ToString() ?? "?";
            if (clsName is "NiagaraSystem" or "NiagaraScript" or "NiagaraEmitter" or "ParticleSystem" or "BlueprintGeneratedClass" ||
                exp.ObjectName.ToString().StartsWith("Default__"))
            {
                Console.WriteLine($"  +{i + 1,3}: outer={exp.OuterIndex,3} cls={clsName} name={exp.ObjectName} flags={exp.ObjectFlags} isAsset={exp.bIsAsset} type={exp.GetType().Name} extrasLen={exp.Extras?.Length ?? 0}");
                Console.WriteLine($"       SBC=[{string.Join(",", exp.SerializationBeforeCreateDependencies.Select(x => x.Index))}]");
                Console.WriteLine($"       CBS=[{string.Join(",", exp.CreateBeforeSerializationDependencies.Select(x => x.Index))}]");
                Console.WriteLine($"       SBS=[{string.Join(",", exp.SerializationBeforeSerializationDependencies.Select(x => x.Index))}]");
                Console.WriteLine($"       CBC=[{string.Join(",", exp.CreateBeforeCreateDependencies.Select(x => x.Index))}]");
                if (exp.Extras is { Length: > 0 })
                {
                    var head = BitConverter.ToString(exp.Extras.Take(32).ToArray());
                    Console.WriteLine($"       Extras[0..32]: {head}");
                }
                if (exp is NormalExport ne && clsName is "NiagaraSystem" or "NiagaraScript" or "ParticleSystem")
                {
                    Console.WriteLine($"       ObjectGuid: {ne.ObjectGuid}");
                    Console.WriteLine($"       Properties ({ne.Data.Count}):");
                    foreach (var p in ne.Data)
                    {
                        Console.WriteLine($"         - {p.Name} ({p.GetType().Name}, type={p.PropertyType})");
                        if (p is StructPropertyData sp)
                        {
                            Console.WriteLine($"             StructType={sp.StructType} ValueCount={sp.Value?.Count ?? 0}");
                            if (p.Name.ToString() == "CachedScriptVM" && sp.Value != null)
                            {
                                foreach (var sub in sp.Value)
                                {
                                    if (sub is ArrayPropertyData ap)
                                        Console.WriteLine($"               {sub.Name}: Array<{ap.ArrayType}> count={ap.Value?.Length ?? 0}" +
                                            (sub.Name.ToString() is "ByteCode" or "OptimizedByteCode" && ap.Value is { Length: > 0 }
                                                ? $" bytes=[{string.Join(" ", ap.Value.Take(16).Select(b => ((BytePropertyData)b).Value.ToString("X2")))} ... {((BytePropertyData)ap.Value.Last()).Value:X2}]"
                                                : ""));
                                    else if (sub is EnumPropertyData ep)
                                        Console.WriteLine($"               {sub.Name}: Enum({ep.EnumType}) = {ep.Value}");
                                    else if (sub is BytePropertyData bp)
                                        Console.WriteLine($"               {sub.Name}: Byte({bp.ByteType}) = {bp.Value} / {bp.EnumValue}");
                                    else if (sub is IntPropertyData ip)
                                        Console.WriteLine($"               {sub.Name}: Int = {ip.Value}");
                                    else if (sub is BoolPropertyData blp)
                                        Console.WriteLine($"               {sub.Name}: Bool = {blp.Value}");
                                    else
                                        Console.WriteLine($"               {sub.Name}: {sub.GetType().Name}");
                                }
                            }
                            if (p.Name.ToString() == "SystemCompiledData" && sp.Value != null)
                            {
                                foreach (var sub in sp.Value)
                                {
                                    if (sub is StructPropertyData ssp)
                                        Console.WriteLine($"               {sub.Name}: Struct({ssp.StructType}) fields=[{string.Join(",", ssp.Value?.Select(x => x.Name.ToString()) ?? Array.Empty<string>())}]");
                                    else if (sub is ArrayPropertyData ap)
                                        Console.WriteLine($"               {sub.Name}: Array<{ap.ArrayType}> count={ap.Value?.Length ?? 0}");
                                    else
                                        Console.WriteLine($"               {sub.Name}: {sub.GetType().Name}");
                                }
                            }
                        }
                        else if (p is ArrayPropertyData ap)
                        {
                            Console.WriteLine($"             ArrayType={ap.ArrayType} count={ap.Value?.Length ?? 0}");
                        }
                        else if (p is ObjectPropertyData op)
                        {
                            Console.WriteLine($"             ObjIndex={op.Value.Index}");
                        }
                        else if (p is EnumPropertyData ep)
                        {
                            Console.WriteLine($"             EnumType={ep.EnumType} Value={ep.Value}");
                        }
                        else if (p is BoolPropertyData bp)
                        {
                            Console.WriteLine($"             Value={bp.Value}");
                        }
                    }
                }
            }
        }
        if (!string.IsNullOrEmpty(outJsonPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outJsonPath))!);
            File.WriteAllText(outJsonPath, asset.SerializeJson(Formatting.Indented), Encoding.UTF8);
            Console.WriteLine($"Wrote JSON to {outJsonPath}");
        }
        return 0;
    }
}
