#!/usr/bin/env python3
"""Verify every target asset in manifest/targets.json against DRG Season 7 AssetSnapshot.txt and AssetRegistry.bin."""

import json
import struct
import sys
from pathlib import Path


def load_snapshot(path: Path) -> dict[str, int]:
    files: dict[str, int] = {}
    with path.open("r", encoding="utf-8", errors="replace") as f:
        for line in f:
            line = line.strip()
            if " | " not in line:
                continue
            rel_path, size_str = line.split(" | ", 1)
            try:
                files[rel_path.strip()] = int(size_str.strip())
            except ValueError:
                pass
    return files


def load_asset_registry_classes(path: Path) -> dict[str, list[tuple[str, str]]]:
    """Parse UE 4.27 FAssetRegistryState (Ver 8 FixedTags) and return {PackageName: [(AssetName, AssetClass)]}."""
    data = path.read_bytes()
    pos = 0
    guid = data[pos : pos + 16]
    pos += 16
    (ver,) = struct.unpack_from("<i", data, pos)
    pos += 4
    expected_guid = bytes.fromhex("e79e7f713a49b0e93291b3880781381b")
    if guid != expected_guid:
        raise ValueError(f"Unexpected AssetRegistry GUID: {guid.hex()}")
    if ver != 8:
        raise ValueError(f"Expected AssetRegistry version 8 (FixedTags), got {ver}")

    num_names, _num_str_bytes, _hash_ver = struct.unpack_from("<IIQ", data, pos)
    pos += 16
    pos += num_names * 8  # hashes
    headers = data[pos : pos + num_names * 2]
    pos += num_names * 2
    names: list[str] = []
    for i in range(num_names):
        b0, b1 = headers[2 * i], headers[2 * i + 1]
        is_utf16 = (b0 & 0x80) != 0
        length = ((b0 & 0x7F) << 8) | b1
        if is_utf16:
            s = data[pos : pos + length * 2].decode("utf-16le", "replace")
            pos += length * 2
        else:
            s = data[pos : pos + length].decode("utf-8", "replace")
            pos += length
        names.append(s)

    def read_fname() -> str:
        nonlocal pos
        (idx,) = struct.unpack_from("<I", data, pos)
        pos += 4
        num = 0
        if idx & 0x80000000:
            idx -= 0x80000000
            (num,) = struct.unpack_from("<I", data, pos)
            pos += 4
        base = names[idx]
        return f"{base}_{num - 1}" if num > 0 else base

    def skip_fname() -> None:
        nonlocal pos
        (idx,) = struct.unpack_from("<I", data, pos)
        pos += 4
        if idx & 0x80000000:
            pos += 4

    def skip_fstr() -> None:
        nonlocal pos
        (n,) = struct.unpack_from("<i", data, pos)
        pos += 4
        if n > 0:
            pos += n
        elif n < 0:
            pos += (-n) * 2

    # FStore
    (magic,) = struct.unpack_from("<I", data, pos)
    pos += 4
    if magic not in (0x12345678, 0x12345679):
        raise ValueError(f"Bad FStore magic: {hex(magic)}")
    nums = struct.unpack_from("<11i", data, pos)
    pos += 44
    if magic == 0x12345679:
        pos += 4
        for _ in range(nums[4]):
            skip_fstr()
    pos += nums[0] * 4  # NumberlessNames
    for _ in range(nums[1]):
        skip_fname()
    pos += nums[2] * 12  # NumberlessExportPaths
    for _ in range(nums[3]):
        skip_fname()
        skip_fname()
        skip_fname()
    if magic == 0x12345678:
        for _ in range(nums[4]):
            skip_fstr()
    pos += nums[5] * 4 + nums[6] * 4 + nums[7] + nums[8] * 2 + nums[9] * 8
    for _ in range(nums[10]):
        skip_fname()
        pos += 4
    (end_magic,) = struct.unpack_from("<I", data, pos)
    pos += 4
    if end_magic != 0x87654321:
        raise ValueError(f"Bad FStore end magic: {hex(end_magic)}")

    (num_assets,) = struct.unpack_from("<i", data, pos)
    pos += 4
    result: dict[str, list[tuple[str, str]]] = {}
    for _ in range(num_assets):
        _old_obj = read_fname()
        _pkg_path = read_fname()
        asset_class = read_fname()
        pkg_name = read_fname()
        asset_name = read_fname()
        pos += 8  # Tag map handle
        (nbundles,) = struct.unpack_from("<i", data, pos)
        pos += 4
        for _ in range(nbundles):
            skip_fname()
            (nentry,) = struct.unpack_from("<i", data, pos)
            pos += 4
            for _ in range(nentry):
                skip_fname()
                skip_fstr()
        (nchunks,) = struct.unpack_from("<i", data, pos)
        pos += 4 + nchunks * 4
        pos += 4  # PackageFlags
        result.setdefault(pkg_name, []).append((asset_name, asset_class))
    return result


def main() -> int:
    root = Path(__file__).resolve().parent.parent
    manifest_path = root / "manifest" / "targets.json"
    snapshot_path = root / "tools" / "reference" / "AssetSnapshot.txt"
    registry_path = root / "tools" / "reference" / "AssetRegistry.bin"

    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    snapshot = load_snapshot(snapshot_path)
    registry = load_asset_registry_classes(registry_path)

    print(f"Loaded AssetSnapshot ({len(snapshot)} entries) and AssetRegistry ({len(registry)} packages)")

    errors = 0
    checked_default = 0
    for target in manifest["targets"]:
        tid = target["id"]
        cpath = target["contentPath"]
        ppath = target["packagePath"]
        expected_cls = target["class"]
        is_default = target.get("defaultEnabled", True)

        uasset_rel = f"{cpath}.uasset"
        uexp_rel = f"{cpath}.uexp"
        has_uasset = uasset_rel in snapshot
        has_uexp = uexp_rel in snapshot
        reg_entries = registry.get(ppath, [])
        matching = [cls for name, cls in reg_entries if name == tid and cls == expected_cls]

        status = "OK"
        if not has_uasset or not has_uexp:
            status = f"FAIL (missing snapshot file: uasset={has_uasset}, uexp={has_uexp})"
            errors += 1
        elif not matching:
            status = f"FAIL (registry mismatch: expected {tid}:{expected_cls}, got {reg_entries})"
            errors += 1
        elif is_default:
            checked_default += 1

        tag = "DEFAULT" if is_default else "OPT    "
        sizes = f"uasset={snapshot.get(uasset_rel, -1)} uexp={snapshot.get(uexp_rel, -1)}"
        print(f"  [{tag}] [{expected_cls:14s}] {ppath} ({sizes}) -> {status}")

    if errors:
        print(f"\nERROR: {errors} target(s) failed verification.", file=sys.stderr)
        return 1

    print(f"\nPASS: All {len(manifest['targets'])} manifest targets verified ({checked_default} default-enabled, {len(manifest['targets']) - checked_default} optional).")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
