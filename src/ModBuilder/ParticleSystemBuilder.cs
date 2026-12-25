using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace ModBuilder;

/// <summary>
/// Builds a minimal, clean, cooked UE 4.27 empty Cascade UParticleSystem (.uasset + .uexp).
/// Zero emitters, bAutoDeactivate = true, fixed valid bounds, pure /Script/Engine imports only.
/// </summary>
internal static class ParticleSystemBuilder
{
    public static UAsset Build(string packagePath, string assetName)
    {
        var asset = PackageFactory.CreateCookedUe427Package(packagePath);

        var pkgCore = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Package", 0, "/Script/CoreUObject");
        var pkgEngine = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Package", 0, "/Script/Engine");
        var clsParticleSystem = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Class", pkgEngine.Index, "ParticleSystem");
        var defParticleSystem = PackageFactory.AddImport(asset, "/Script/Engine", "ParticleSystem", pkgEngine.Index, "Default__ParticleSystem");

        var emittersProp = new ArrayPropertyData(FName.FromString(asset, "Emitters"))
        {
            ArrayType = FName.FromString(asset, "ObjectProperty"),
            Value = Array.Empty<PropertyData>(),
        };

        var boundsStruct = new StructPropertyData(
            FName.FromString(asset, "FixedRelativeBoundingBox"),
            FName.FromString(asset, "Box"))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                new BoxPropertyData(FName.FromString(asset, "FixedRelativeBoundingBox"))
                {
                    Value = new TBox<FVector>(
                        new FVector(-100.0, -100.0, -100.0),
                        new FVector(100.0, 100.0, 100.0),
                        1)
                }
            }
        };

        var export = new NormalExport(asset, Array.Empty<byte>())
        {
            ObjectName = FName.FromString(asset, assetName),
            ClassIndex = clsParticleSystem,
            SuperIndex = new FPackageIndex(0),
            TemplateIndex = defParticleSystem,
            OuterIndex = new FPackageIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone,
            bForcedExport = false,
            bNotForClient = false,
            bNotForServer = false,
            bIsAsset = true,
            GeneratePublicHash = false,
            ObjectGuid = null,
            SerializationBeforeCreateDependencies = new List<FPackageIndex> { clsParticleSystem, defParticleSystem },
            CreateBeforeSerializationDependencies = new List<FPackageIndex>(),
            SerializationBeforeSerializationDependencies = new List<FPackageIndex>(),
            CreateBeforeCreateDependencies = new List<FPackageIndex>(),
            Data = new List<PropertyData>
            {
                emittersProp,
                new BoolPropertyData(FName.FromString(asset, "bUseFixedRelativeBoundingBox")) { Value = true },
                boundsStruct,
                new FloatPropertyData(FName.FromString(asset, "SecondsBeforeInactive")) { Value = 0.0f },
                new BoolPropertyData(FName.FromString(asset, "bAutoDeactivate")) { Value = true },
            }
        };

        asset.Exports.Add(export);
        PackageFactory.FinalizeHeaders(asset);
        return asset;
    }
}
