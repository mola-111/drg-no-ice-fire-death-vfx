using System.Security.Cryptography;
using System.Text;
using UAssetAPI;
using UAssetAPI.UnrealTypes;

namespace ModBuilder;

/// <summary>
/// Shared helpers for synthesizing deterministic, unversioned UE 4.27 cooked packages
/// matching Deep Rock Galactic Season 7 (Steam build 27284476).
/// </summary>
internal static class PackageFactory
{
    public static Guid DeterministicGuid(string seed)
    {
        // RFC 4122-style deterministic v5-like GUID derived from SHA-256 of package path/purpose.
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        byte[] g = new byte[16];
        Array.Copy(hash, 0, g, 0, 16);
        g[6] = (byte)((g[6] & 0x0F) | 0x50);
        g[8] = (byte)((g[8] & 0x3F) | 0x80);
        return new Guid(g);
    }

    public static UAsset CreateCookedUe427Package(string packagePath)
    {
        var guid = DeterministicGuid($"drg-pkg:{packagePath}");
        var json = $$"""
        {
          "$type": "UAssetAPI.UAsset, UAssetAPI",
          "CustomSerializationFlags": "None",
          "UseSeparateBulkDataFiles": true,
          "IsUnversioned": true,
          "FileVersionLicenseeUE": 0,
          "ObjectVersion": "VER_UE4_CORRECT_LICENSEE_FLAG",
          "ObjectVersionUE5": "UNKNOWN",
          "CustomVersionContainer": [
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{375EC13C-06E4-48FB-B500-84F0262A717E}", "FriendlyName": "FCoreObjectVersion", "Version": 4 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{E4B068ED-F494-42E9-A231-DA0B2E46BB41}", "FriendlyName": "FEditorObjectVersion", "Version": 40 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{CFFC743F-43B0-4480-9391-14DF171D2073}", "FriendlyName": "FFrameworkObjectVersion", "Version": 37 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{7B5AE74C-D270-4C10-A958-57980B212A5A}", "FriendlyName": "FSequencerObjectVersion", "Version": 13 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{29E575DD-E0A3-4627-9D10-D276232CDCEA}", "FriendlyName": "FAnimPhysObjectVersion", "Version": 17 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{601D1886-AC64-4F84-AA16-D3DE0DEAC7D6}", "FriendlyName": "FFortniteMainBranchObjectVersion", "Version": 47 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{F2AED0AC-9AFE-416F-8664-AA7FFA26D6FC}", "FriendlyName": "FNiagaraObjectVersion", "Version": 1 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{717F9EE7-E9B0-493A-88B3-91321B388107}", "FriendlyName": "FAssetRegistryVersion", "Version": 17 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{9C54D522-A826-4FBE-9421-074661B482D0}", "FriendlyName": "FReleaseObjectVersion", "Version": 43 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{E7086368-6B23-4C58-8439-1B7016265E91}", "FriendlyName": "FFortniteReleaseBranchCustomObjectVersion", "Version": 1 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{D89B5E42-24BD-4D46-8412-ACA8DF641779}", "FriendlyName": "FUE5ReleaseStreamObjectVersion", "Version": 0 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{FCF57AFA-5076-4283-B9A9-E658FFA02D32}", "FriendlyName": "FNiagaraCustomVersion", "Version": 68 },
            { "$type": "UAssetAPI.CustomVersion, UAssetAPI", "Key": "{59DA5D52-4948-1232-7859-78B88BE9B870}", "FriendlyName": "FUE5SpecialProjectStreamObjectVersion", "Version": 0 }
          ],
          "OtherAssetsFailedToAccess": [],
          "LegacyFileVersion": -7,
          "DataResourceVersion": "Invalid",
          "UsesEventDrivenLoader": true,
          "WillSerializeNameHashes": true,
          "AssetRegistryDependencyDataOffset": -1,
          "AssetRegistryRecords": [],
          "AdditionalFiles": "wYMqng==",
          "Generations": [],
          "PackageGuid": "{{{guid.ToString().ToUpperInvariant()}}}",
          "PersistentGuid": "{00000000-0000-0000-0000-000000000000}",
          "RecordedEngineVersion": { "$type": "UAssetAPI.FEngineVersion, UAssetAPI", "Major": 0, "Minor": 0, "Patch": 0, "Changelist": 0, "Branch": null },
          "RecordedCompatibleWithEngineVersion": { "$type": "UAssetAPI.FEngineVersion, UAssetAPI", "Major": 0, "Minor": 0, "Patch": 0, "Changelist": 0, "Branch": null },
          "ChunkIDs": [],
          "PackageSource": 0,
          "FolderName": "None",
          "CompressionFlags": 0,
          "AdditionalPackagesToCook": [],
          "NamesReferencedFromExportDataCount": 0,
          "PayloadTocOffset": -1,
          "DataResourceOffset": -1,
          "doWeHaveAssetRegistryData": true,
          "doWeHaveWorldTileInfo": false,
          "PackageFlags": "PKG_FilterEditorOnly",
          "HasUnversionedProperties": false,
          "NameMap": ["None"],
          "Imports": [],
          "Exports": [],
          "DependsMap": []
        }
        """;

        var asset = UAsset.DeserializeJson(json);
        asset.AddNameReference(FString.FromString(packagePath));
        return asset;
    }

    public static FPackageIndex AddImport(
        UAsset asset,
        string classPackage,
        string className,
        int outerIndex,
        string objectName)
    {
        asset.AddNameReference(FString.FromString(classPackage));
        asset.AddNameReference(FString.FromString(className));
        asset.AddNameReference(FString.FromString(objectName));
        var imp = new Import(
            classPackage,
            className,
            new FPackageIndex(outerIndex),
            objectName,
            false,
            asset);
        asset.Imports.Add(imp);
        return new FPackageIndex(-asset.Imports.Count);
    }

    public static void FinalizeHeaders(UAsset asset)
    {
        foreach (var exp in asset.Exports)
        {
            if (exp.ObjectName != null)
                AddNameSafe(asset, exp.ObjectName.ToString());
            if (exp is UAssetAPI.ExportTypes.NormalExport ne && ne.Data != null)
            {
                foreach (var prop in ne.Data)
                    RegisterPropertyNames(asset, prop);
            }
        }

        asset.DependsMap = new List<int[]>();
        for (int i = 0; i < asset.Exports.Count; i++)
            asset.DependsMap.Add(Array.Empty<int>());
        asset.Generations = new List<FGenerationInfo>
        {
            new(asset.Exports.Count, asset.GetNameMapIndexList().Count)
        };
    }

    private static void AddNameSafe(UAsset asset, string s)
    {
        if (!string.IsNullOrEmpty(s))
            asset.AddNameReference(FString.FromString(s));
    }

    private static void RegisterPropertyNames(UAsset asset, UAssetAPI.PropertyTypes.Objects.PropertyData prop)
    {
        if (prop == null) return;
        if (prop.Name != null) AddNameSafe(asset, prop.Name.ToString());
        if (prop.PropertyType != null) AddNameSafe(asset, prop.PropertyType.Value);

        switch (prop)
        {
            case UAssetAPI.PropertyTypes.Structs.StructPropertyData sp:
                if (sp.StructType != null) AddNameSafe(asset, sp.StructType.ToString());
                if (sp.Value != null)
                    foreach (var child in sp.Value)
                        RegisterPropertyNames(asset, child);
                break;
            case UAssetAPI.PropertyTypes.Objects.ArrayPropertyData ap:
                if (ap.ArrayType != null) AddNameSafe(asset, ap.ArrayType.ToString());
                if (ap.DummyStruct != null) RegisterPropertyNames(asset, ap.DummyStruct);
                if (ap.Value != null)
                    foreach (var child in ap.Value)
                        RegisterPropertyNames(asset, child);
                break;
            case UAssetAPI.PropertyTypes.Objects.MapPropertyData mp:
                if (mp.KeyType != null) AddNameSafe(asset, mp.KeyType.ToString());
                if (mp.ValueType != null) AddNameSafe(asset, mp.ValueType.ToString());
                if (mp.Value != null)
                {
                    foreach (var kv in mp.Value)
                    {
                        RegisterPropertyNames(asset, kv.Key);
                        RegisterPropertyNames(asset, kv.Value);
                    }
                }
                break;
            case UAssetAPI.PropertyTypes.Objects.EnumPropertyData ep:
                if (ep.EnumType != null) AddNameSafe(asset, ep.EnumType.ToString());
                if (ep.InnerType != null) AddNameSafe(asset, ep.InnerType.ToString());
                if (ep.Value != null) AddNameSafe(asset, ep.Value.ToString());
                break;
            case UAssetAPI.PropertyTypes.Objects.BytePropertyData bp:
                if (bp.EnumType != null) AddNameSafe(asset, bp.EnumType.ToString());
                if (bp.EnumValue != null) AddNameSafe(asset, bp.EnumValue.ToString());
                break;
        }
    }
}
