# Deep Rock Galactic — No Ice & Fire Death VFX

![No Ice & Fire Death VFX Cover](dist/modio_cover.png)

A pure client-side asset-replacement `.pak` mod for **Deep Rock Galactic Season 7** (Steam build `27284476`, Unreal Engine `4.27.2`) that removes enemy **frozen shatter** and **fire / burn / cooked death** particle VFX while keeping essential combat readability cues intact.

- Zero Blueprint or UE4SS dependencies
- Pure engine imports only (`/Script/CoreUObject`, `/Script/Engine`, `/Script/Niagara`)
- **Verified**-compatible for vanilla lobbies (works with Mint, mod.io, or local `FSD/Content/Paks`)

---

## Downloads / Ready-to-Use Files

| File | Purpose |
|------|---------|
| [`dist/NoIceFireDeathVFX_P.pak`](dist/NoIceFireDeathVFX_P.pak) | Ready-to-use Unreal Engine 4.27 patch PAK (`19,064` bytes, Zlib-compressed, PAK V11) |
| [`dist/NoIceFireDeathVFX-v1.0.0.zip`](dist/NoIceFireDeathVFX-v1.0.0.zip) | Standard Mint / mod.io archive containing `NoIceFireDeathVFX_P.pak` at root |
| [`dist/SHA256SUMS.txt`](dist/SHA256SUMS.txt) | SHA-256 checksums for `.pak` and `.zip` |
| [`dist/modio_cover.png`](dist/modio_cover.png) | 16:9 cover image (`1344 × 756` PNG) ready for mod.io |

---

## Installation

### Option A: Mint (Recommended)
1. Download `dist/NoIceFireDeathVFX_P.pak` or `dist/NoIceFireDeathVFX-v1.0.0.zip`.
2. Drag and drop the `.pak` or `.zip` directly into **Mint** (*Add mods...*).
3. Close Deep Rock Galactic and click **Install mods**.

### Option B: Manual Local Install
Copy `dist/NoIceFireDeathVFX_P.pak` into your Deep Rock Galactic installation folder:

```text
<Steam>/steamapps/common/Deep Rock Galactic/FSD/Content/Paks/NoIceFireDeathVFX_P.pak
```

> Keep the `_P` suffix at the end of the filename so Unreal Engine loads it as a higher-priority patch PAK over the base game archive.

### Option C: mod.io
Upload `dist/NoIceFireDeathVFX-v1.0.0.zip` (which contains only `NoIceFireDeathVFX_P.pak` at the archive root) along with `dist/modio_cover.png` as the 16:9 logo/cover image. Recommended category: **Visual** (**Verified**).

---

## Overridden Season 7 Assets

All asset paths and Unreal classes were verified against DRG Season 7 `AssetRegistry.bin` (54,808 packages) and `AssetSnapshot.txt` (108,880 entries). Full package paths are defined in [`manifest/targets.json`](manifest/targets.json).

| # | Asset ID | Class | Category | Description | Default |
|---|----------|-------|----------|-------------|---------|
| 1 | `P_FrozenDie` | `ParticleSystem` | `frozen_shatter` | Main frozen enemy shatter death explosion (`UDeathComponent::FrozenDeathParticles`) | Yes |
| 2 | `P_FrozendetonatorDeath` | `ParticleSystem` | `frozen_shatter` | Frozen Bulk / Crassus Detonator shatter death burst | Yes |
| 3 | `P_IceBreak_Medium` | `ParticleSystem` | `frozen_shatter` | Ice chunk break/shatter burst (`FrozenScaledMeshAffliction.EndParticles`) | Yes |
| 4 | `P_Frozen_Impact` | `ParticleSystem` | `frozen_shatter` | Frozen enemy hit/drill/shatter impact shards and smoke (`Art/FromPersonalFolders/`) | Yes |
| 5 | `P_FrozenDeath_FlyingBug` | `ParticleSystem` | `frozen_shatter` | Mactera / flying enemies frozen shatter death | Yes |
| 6 | `P_FrozenDeath_Spider_Small` | `ParticleSystem` | `frozen_shatter` | Glyphid Swarmer / small spider frozen shatter death | Yes |
| 7 | `P_FrozenDeath_EnemySpawner` | `ParticleSystem` | `frozen_shatter` | Brood Nexus / enemy spawner frozen shatter death | Yes |
| 8 | `P_FrozenDeath_Scrab` | `ParticleSystem` | `frozen_shatter` | Season 7 Ossiran Scrab frozen shatter death | Yes |
| 9 | `NS_BurnUpDeath` | `NiagaraSystem` | `fire_death` | Enemy burning-death ash and evaporation VFX (`EDeathType::Burned`) | Yes |
| 10 | `NS_Cooked_Death` | `NiagaraSystem` | `fire_death` (`cooked`) | Thermal / Wave Cooker cooked death disintegration (`CookedDeathParticles`) | Yes |
| 11 | `NS_Crawler_Cooked_Death` | `NiagaraSystem` | `fire_death` (`cooked`) | Core Spawn Crawler cooked/thermal death disintegration | Yes |
| 12 | `P_Freeze_Medium` | `ParticleSystem` | `freeze_start` | Optional freeze-onset mist burst (kept by default for readability) | No (`--include-freeze-start`) |

### Intentionally Preserved Gameplay Cues
- `P_Burning_Small` / `Medium` / `Large` / `Huge` — active burning status flames on living enemies
- `BurnBaseShader` / `M_DissolveBase` — corpse dissolve shaders (altering these can break corpse despawning)
- `NS_IceExplosion` — AoE ice explosion telegraph
- `P_Freeze_Medium` — freeze-onset mist feedback (opt-in removal via `--include-freeze-start`)

---

## Building & Customizing From Source

### Prerequisites
- Linux x86_64
- `.NET 10 SDK`
- `Python 3.12+`
- External tools & reference files placed under the gitignored `tools/` directory (not bundled in this repository):
  - `tools/DRGPacker4.27-Linux/UnrealPak/Engine/Binaries/Linux/UnrealPak` (native Linux UE 4.27 `UnrealPak` from `DRG-Modding/tools`)
  - `tools/bin/repak` (`repak_cli` built from `trumank/repak`)
  - `tools/deps/UAssetAPI` (`atenfyr/UAssetAPI` v2.0, `net10.0`)
  - `tools/deps/CUE4Parse` (`FabianFG/CUE4Parse` v1.2.2, `net10.0`)
  - `tools/reference/AssetRegistry.bin`, `tools/reference/AssetSnapshot.txt`, and `tools/reference/FSD-27284476.usmap` (DRG Season 7 build `27284476`)
  - Optional: `tools/reference/NS_JumpPad/NS_JumpPad.uasset` (+ `.uexp`) for the offline `StockPatcher` self-test (use `--skip-self-test` if omitted)

### Build Options

```bash
# Default standalone build (11 targets: 8 frozen shatter + 3 fire/cooked death)
./build.sh

# Only remove frozen shatter death VFX
./build.sh --only-frozen --out-name NoIceDeathVFX_P

# Only remove fire / burn / cooked death VFX
./build.sh --only-fire --out-name NoFireDeathVFX_P

# Exclude thermal / Wave Cooker (cooked) death VFX
./build.sh --no-cooked

# Also remove freeze-onset mist (P_Freeze_Medium)
./build.sh --include-freeze-start

# Patch in-place from a local FSD-WindowsNoEditor.pak instead of generating standalone empty assets
./build.sh --stock-pak /path/to/FSD-WindowsNoEditor.pak
```

### Automated Verification Pipeline
`./build.sh` runs 7 stages automatically:
1. **`scripts/check_registry.py`** — validates every target path and class in `manifest/targets.json` against DRG Season 7 `AssetRegistry.bin` and `AssetSnapshot.txt`.
2. **`dotnet build` (Release)** — compiles `src/ModBuilder` and `src/ModVerifier`.
3. **`ModBuilder`** — generates clean cooked UE 4.27 `.uasset` + `.uexp` files (`build-standalone`, or `patch-stock` with `--stock-pak`).
4. **`UnrealPak`** — creates a Zlib-compressed PAK V11 mounted at `../../../FSD/Content/`.
5. **Triple Verification**:
   - `UnrealPak -Verify` and `-List`
   - `repak info`, `repak list`, and `repak unpack` with byte-for-byte SHA-256 comparison against `build/stage/`
   - `ModVerifier verify-pak` using both `CUE4Parse` (`FSD-27284476.usmap`) full deserialization and `UAssetAPI` header, import whitelist, EDL dependency graph, and byte-identical SHA-256 round-trip checks
6. **Offline `StockPatcher` Self-Test** — disables emitters in a temporary copy of `NS_JumpPad.uasset` (never placed in `dist/`) and verifies with both parsers.
7. **Packaging** — builds `dist/NoIceFireDeathVFX-v1.0.0.zip` and `dist/SHA256SUMS.txt`.

---

## In-Game Verification Checklist

Recommended in a solo mission or sandbox test lobby:
- [ ] **Cryo Cannon**: Freeze and shatter Glyphid Grunts / Praetorians — no ice shard explosion or smoke; audio and damage behave normally.
- [ ] **Flamethrower**: Ignite enemies — living enemies still display burning flames (`P_Burning_*`), with no ash/evaporation death burst (`NS_BurnUpDeath`).
- [ ] **Wave Cooker / Thermal Shock**: Kill enemies and Core Spawn Crawlers with thermal/cooked damage — no `NS_Cooked_Death` or `NS_Crawler_Cooked_Death` particles.
- [ ] **Frozen Bulk Detonator**: Kill while frozen — no `P_FrozendetonatorDeath` shatter burst.
- [ ] **Mactera / Swarmer / Brood Nexus / Ossiran Scrab**: Frozen shatter kills emit no death particles, corpses despawn cleanly, and no crashes occur.

---

## Notes
- No copyrighted game assets, third-party binaries, or reference dumps are included in this repository or in `dist/`.
- `src/ModBuilder/build-standalone` synthesizes minimal empty UE 4.27 `UParticleSystem` and `UNiagaraSystem` packages referencing only `/Script/CoreUObject`, `/Script/Engine`, and `/Script/Niagara`.
