using UAssetAPI;
using UAssetAPI.ExportTypes;
using UAssetAPI.PropertyTypes.Objects;
using UAssetAPI.PropertyTypes.Structs;
using UAssetAPI.UnrealTypes;

namespace ModBuilder;

/// <summary>
/// Builds a minimal, clean, cooked UE 4.27 empty 0-emitter UNiagaraSystem (.uasset + .uexp)
/// with valid SystemSpawnScript and SystemUpdateScript subobjects.
/// Verified against UE 4.27 cooked UNiagaraSystem layout (NS_JumpPad) and DRG Season 7 headers.
/// </summary>
internal static class NiagaraSystemBuilder
{
    // UE 4.27 VectorVM EVectorVMOp::done opcode (verified at tail of NS_JumpPad SystemSpawnScript/SystemUpdateScript)
    private const byte VectorVmOpDone = 0x00;

    // UE 4.27 Niagara compiler version GUID (engine constant from cooked UE 4.27 NiagaraSystem)
    private static readonly Guid Ue427CompilerVersionId = new("375F6E63-7F21-44F2-AD4E-C3870AB6472D");

    public static UAsset Build(string packagePath, string assetName)
    {
        var asset = PackageFactory.CreateCookedUe427Package(packagePath);

        // Pure engine/Niagara imports only (zero game-specific or third-party references)
        var pkgCore = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Package", 0, "/Script/CoreUObject");
        var pkgNiagara = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Package", 0, "/Script/Niagara");
        var clsNiagaraSystem = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Class", pkgNiagara.Index, "NiagaraSystem");
        var defNiagaraSystem = PackageFactory.AddImport(asset, "/Script/Niagara", "NiagaraSystem", pkgNiagara.Index, "Default__NiagaraSystem");
        var clsNiagaraScript = PackageFactory.AddImport(asset, "/Script/CoreUObject", "Class", pkgNiagara.Index, "NiagaraScript");
        var defNiagaraScript = PackageFactory.AddImport(asset, "/Script/Niagara", "NiagaraScript", pkgNiagara.Index, "Default__NiagaraScript");

        // Export indices:
        //   +1: <assetName> (UNiagaraSystem)
        //   +2: SystemSpawnScript (UNiagaraScript, Outer = +1)
        //   +3: SystemUpdateScript (UNiagaraScript, Outer = +1)
        var systemIdx = new FPackageIndex(1);
        var spawnScriptIdx = new FPackageIndex(2);
        var updateScriptIdx = new FPackageIndex(3);

        var systemExport = new NormalExport(asset, BitConverter.GetBytes(0)) // int32 EmitterCompiledDataNum = 0
        {
            ObjectName = FName.FromString(asset, assetName),
            ClassIndex = clsNiagaraSystem,
            SuperIndex = new FPackageIndex(0),
            TemplateIndex = defNiagaraSystem,
            OuterIndex = new FPackageIndex(0),
            ObjectFlags = EObjectFlags.RF_Public | EObjectFlags.RF_Standalone | EObjectFlags.RF_Transactional,
            bIsAsset = true,
            ObjectGuid = null,
            SerializationBeforeCreateDependencies = new List<FPackageIndex> { clsNiagaraSystem, defNiagaraSystem },
            CreateBeforeSerializationDependencies = new List<FPackageIndex> { spawnScriptIdx, updateScriptIdx },
            SerializationBeforeSerializationDependencies = new List<FPackageIndex>(),
            CreateBeforeCreateDependencies = new List<FPackageIndex>(),
            Data = new List<PropertyData>
            {
                new BoolPropertyData(FName.FromString(asset, "bRequireCurrentFrameData")) { Value = false },
                new BoolPropertyData(FName.FromString(asset, "bFixedBounds")) { Value = true },
                MakeEmptyStructArray(asset, "EmitterHandles", "NiagaraEmitterHandle"),
                new ObjectPropertyData(FName.FromString(asset, "SystemSpawnScript")) { Value = spawnScriptIdx },
                new ObjectPropertyData(FName.FromString(asset, "SystemUpdateScript")) { Value = updateScriptIdx },
                BuildSystemCompiledData(asset),
                BuildExposedParameters(asset),
                new StructPropertyData(FName.FromString(asset, "FixedBounds"), FName.FromString(asset, "Box"))
                {
                    SerializeNone = true,
                    Value = new List<PropertyData>
                    {
                        new BoxPropertyData(FName.FromString(asset, "FixedBounds"))
                        {
                            Value = new TBox<FVector>(
                                new FVector(-100.0, -100.0, -100.0),
                                new FVector(100.0, 100.0, 100.0),
                                1)
                        }
                    }
                },
                new BoolPropertyData(FName.FromString(asset, "bAutoDeactivate")) { Value = true },
            }
        };

        var spawnScriptExport = BuildScriptExport(
            asset,
            packagePath,
            "SystemSpawnScript",
            "ENiagaraScriptUsage::SystemSpawnScript",
            clsNiagaraScript,
            defNiagaraScript,
            systemIdx);

        var updateScriptExport = BuildScriptExport(
            asset,
            packagePath,
            "SystemUpdateScript",
            "ENiagaraScriptUsage::SystemUpdateScript",
            clsNiagaraScript,
            defNiagaraScript,
            systemIdx);

        asset.Exports.Add(systemExport);
        asset.Exports.Add(spawnScriptExport);
        asset.Exports.Add(updateScriptExport);

        PackageFactory.FinalizeHeaders(asset);
        return asset;
    }

    private static NormalExport BuildScriptExport(
        UAsset asset,
        string packagePath,
        string scriptName,
        string usageEnumValue,
        FPackageIndex clsNiagaraScript,
        FPackageIndex defNiagaraScript,
        FPackageIndex outerSystemIdx)
    {
        // Note: CPU NiagaraSystem scripts (SystemSpawnScript/SystemUpdateScript) have 0 trailing bytes
        // (verified on UE 4.27 NS_JumpPad: Extras len == 0; CUE4Parse checks Ar.Position == validPos).
        var compileHash = PackageFactory.DeterministicGuid($"niagara-hash:{packagePath}:{scriptName}").ToByteArray();
        var hash20 = new byte[20];
        Array.Copy(compileHash, 0, hash20, 0, 16);

        return new NormalExport(asset, Array.Empty<byte>())
        {
            ObjectName = FName.FromString(asset, scriptName),
            ClassIndex = clsNiagaraScript,
            SuperIndex = new FPackageIndex(0),
            TemplateIndex = defNiagaraScript,
            OuterIndex = outerSystemIdx,
            ObjectFlags = EObjectFlags.RF_Transactional,
            bIsAsset = false,
            ObjectGuid = null,
            SerializationBeforeCreateDependencies = new List<FPackageIndex> { clsNiagaraScript, defNiagaraScript },
            CreateBeforeSerializationDependencies = new List<FPackageIndex>(),
            SerializationBeforeSerializationDependencies = new List<FPackageIndex>(),
            CreateBeforeCreateDependencies = new List<FPackageIndex> { outerSystemIdx },
            Data = new List<PropertyData>
            {
                new EnumPropertyData(FName.FromString(asset, "Usage"))
                {
                    EnumType = FName.FromString(asset, "ENiagaraScriptUsage"),
                    Value = FName.FromString(asset, usageEnumValue),
                },
                new StructPropertyData(
                    FName.FromString(asset, "RapidIterationParameters"),
                    FName.FromString(asset, "NiagaraParameterStore"))
                {
                    SerializeNone = true,
                    Value = new List<PropertyData>(),
                },
                new StructPropertyData(
                    FName.FromString(asset, "ScriptExecutionParamStore"),
                    FName.FromString(asset, "NiagaraScriptExecutionParameterStore"))
                {
                    SerializeNone = true,
                    Value = new List<PropertyData>
                    {
                        new IntPropertyData(FName.FromString(asset, "ParameterSize")) { Value = 0 },
                        new UInt32PropertyData(FName.FromString(asset, "PaddedParameterSize")) { Value = 0 },
                        MakeEmptyStructArray(asset, "SortedParameterOffsets", "NiagaraVariableWithOffset"),
                        new ArrayPropertyData(FName.FromString(asset, "ParameterData"))
                        {
                            ArrayType = FName.FromString(asset, "ByteProperty"),
                            Value = Array.Empty<PropertyData>(),
                        },
                    }
                },
                new StructPropertyData(
                    FName.FromString(asset, "CachedScriptVMId"),
                    FName.FromString(asset, "NiagaraVMExecutableDataId"))
                {
                    SerializeNone = true,
                    Value = new List<PropertyData>
                    {
                        new StructPropertyData(
                            FName.FromString(asset, "CompilerVersionID"),
                            FName.FromString(asset, "Guid"))
                        {
                            SerializeNone = true,
                            Value = new List<PropertyData>
                            {
                                new GuidPropertyData(FName.FromString(asset, "CompilerVersionID"))
                                {
                                    Value = Ue427CompilerVersionId
                                }
                            }
                        },
                        new EnumPropertyData(FName.FromString(asset, "ScriptUsageType"))
                        {
                            EnumType = FName.FromString(asset, "ENiagaraScriptUsage"),
                            Value = FName.FromString(asset, usageEnumValue),
                        },
                        new BoolPropertyData(FName.FromString(asset, "bUsesRapidIterationParams")) { Value = false },
                        new StructPropertyData(
                            FName.FromString(asset, "BaseScriptCompileHash"),
                            FName.FromString(asset, "NiagaraCompileHash"))
                        {
                            SerializeNone = true,
                            Value = new List<PropertyData>
                            {
                                MakeByteArray(asset, "DataHash", hash20)
                            }
                        },
                    }
                },
                new StructPropertyData(
                    FName.FromString(asset, "CachedScriptVM"),
                    FName.FromString(asset, "NiagaraVMExecutableData"))
                {
                    SerializeNone = true,
                    Value = new List<PropertyData>
                    {
                        MakeByteArray(asset, "ByteCode", new[] { VectorVmOpDone }),
                        new IntPropertyData(FName.FromString(asset, "NumTempRegisters")) { Value = 0 },
                        new IntPropertyData(FName.FromString(asset, "NumUserPtrs")) { Value = 0 },
                        MakeByteArray(asset, "ScriptLiterals", Array.Empty<byte>()),
                        new EnumPropertyData(FName.FromString(asset, "LastCompileStatus"))
                        {
                            EnumType = FName.FromString(asset, "ENiagaraScriptCompileStatus"),
                            Value = FName.FromString(asset, "ENiagaraScriptCompileStatus::NCS_UpToDate"),
                        },
                    }
                },
            }
        };
    }

    private static StructPropertyData BuildSystemCompiledData(UAsset asset)
    {
        return new StructPropertyData(
            FName.FromString(asset, "SystemCompiledData"),
            FName.FromString(asset, "NiagaraSystemCompiledData"))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                BuildEmptyParamStore(asset, "InstanceParamStore", "NiagaraParameterStore"),
                BuildEmptyDataSetCompiledData(asset, "DataSetCompiledData"),
                BuildEmptyDataSetCompiledData(asset, "SpawnInstanceParamsDataSetCompiledData"),
                BuildEmptyDataSetCompiledData(asset, "UpdateInstanceParamsDataSetCompiledData"),
                MakeEmptyStructArray(asset, "SpawnInstanceEmitterBindings", "NiagaraParameterDataSetBindingCollection"),
                BuildEmptyBindingCollection(asset, "UpdateInstanceSystemBinding"),
                BuildEmptyBindingCollection(asset, "UpdateInstanceOwnerBinding"),
                MakeEmptyStructArray(asset, "UpdateInstanceEmitterBindings", "NiagaraParameterDataSetBindingCollection"),
            }
        };
    }

    private static StructPropertyData BuildExposedParameters(UAsset asset)
    {
        return new StructPropertyData(
            FName.FromString(asset, "ExposedParameters"),
            FName.FromString(asset, "NiagaraUserRedirectionParameterStore"))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                new MapPropertyData(FName.FromString(asset, "UserParameterRedirects"))
                {
                    KeyType = FName.FromString(asset, "StructProperty"),
                    ValueType = FName.FromString(asset, "StructProperty"),
                    Value = new UAssetAPI.UnrealTypes.TMap<PropertyData, PropertyData>(),
                },
                MakeEmptyStructArray(asset, "SortedParameterOffsets", "NiagaraVariableWithOffset"),
                MakeByteArray(asset, "ParameterData", Array.Empty<byte>()),
            }
        };
    }

    private static StructPropertyData BuildEmptyParamStore(UAsset asset, string name, string structType)
    {
        return new StructPropertyData(FName.FromString(asset, name), FName.FromString(asset, structType))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                MakeEmptyStructArray(asset, "SortedParameterOffsets", "NiagaraVariableWithOffset"),
                MakeByteArray(asset, "ParameterData", Array.Empty<byte>()),
            }
        };
    }

    private static StructPropertyData BuildEmptyDataSetCompiledData(UAsset asset, string name)
    {
        return new StructPropertyData(
            FName.FromString(asset, name),
            FName.FromString(asset, "NiagaraDataSetCompiledData"))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                MakeEmptyStructArray(asset, "Variables", "NiagaraVariable"),
                MakeEmptyStructArray(asset, "VariableLayouts", "NiagaraVariableLayoutInfo"),
                new UInt32PropertyData(FName.FromString(asset, "TotalFloatComponents")) { Value = 0 },
                new UInt32PropertyData(FName.FromString(asset, "TotalInt32Components")) { Value = 0 },
                new UInt32PropertyData(FName.FromString(asset, "TotalHalfComponents")) { Value = 0 },
            }
        };
    }

    private static StructPropertyData BuildEmptyBindingCollection(UAsset asset, string name)
    {
        return new StructPropertyData(
            FName.FromString(asset, name),
            FName.FromString(asset, "NiagaraParameterDataSetBindingCollection"))
        {
            SerializeNone = true,
            Value = new List<PropertyData>
            {
                MakeEmptyStructArray(asset, "FloatOffsets", "NiagaraParameterDataSetBinding"),
                MakeEmptyStructArray(asset, "Int32Offsets", "NiagaraParameterDataSetBinding"),
            }
        };
    }

    private static ArrayPropertyData MakeEmptyStructArray(UAsset asset, string propName, string structType)
    {
        var name = FName.FromString(asset, propName);
        var sType = FName.FromString(asset, structType);
        return new ArrayPropertyData(name)
        {
            ArrayType = FName.FromString(asset, "StructProperty"),
            DummyStruct = new StructPropertyData(name, sType)
            {
                StructGUID = Guid.Empty,
            },
            Value = Array.Empty<PropertyData>(),
        };
    }

    private static ArrayPropertyData MakeByteArray(UAsset asset, string name, byte[] bytes)
    {
        var items = new PropertyData[bytes.Length];
        for (int i = 0; i < bytes.Length; i++)
        {
            items[i] = new BytePropertyData(FName.DefineDummy(asset, i.ToString()))
            {
                ByteType = BytePropertyType.Byte,
                Value = bytes[i],
            };
        }
        return new ArrayPropertyData(FName.FromString(asset, name))
        {
            ArrayType = FName.FromString(asset, "ByteProperty"),
            Value = items,
        };
    }
}
