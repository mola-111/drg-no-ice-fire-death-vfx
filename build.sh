#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
MANIFEST="${ROOT_DIR}/manifest/targets.json"
USMAP="${ROOT_DIR}/tools/reference/FSD-27284476.usmap"
UNREALPAK="${ROOT_DIR}/tools/DRGPacker4.27-Linux/UnrealPak/Engine/Binaries/Linux/UnrealPak"
REPAK="${ROOT_DIR}/tools/bin/repak"
MODBUILDER_DLL="${ROOT_DIR}/src/ModBuilder/bin/Release/net10.0/ModBuilder.dll"
MODVERIFIER_DLL="${ROOT_DIR}/src/ModVerifier/bin/Release/net10.0/ModVerifier.dll"
STAGE_DIR="${ROOT_DIR}/build/stage"
DIST_DIR="${ROOT_DIR}/dist"
FILELIST="${ROOT_DIR}/build/pak_filelist.txt"
REF_NIAGARA="${ROOT_DIR}/tools/reference/NS_JumpPad/NS_JumpPad.uasset"

OUT_NAME="NoIceFireDeathVFX_P"
STOCK_PAK=""
SKIP_SELF_TEST=0
FILTER_FLAGS=()

usage() {
  cat <<'EOF'
Usage: ./build.sh [options]

Options:
  --only-frozen           Only override frozen shatter death effects (Cascade)
  --only-fire             Only override fire/burn/cooked death effects (Niagara)
  --no-cooked             Exclude thermal/cooked death effects
  --include-freeze-start  Also remove P_Freeze_Medium freeze-onset mist (kept by default)
  --stock-pak <path>      Patch in-place from a local FSD-WindowsNoEditor.pak instead of standalone build
  --out-name <name>       Output PAK base name (default: NoIceFireDeathVFX_P)
  --skip-self-test        Skip StockPatcher offline self-test on NS_JumpPad
  -h, --help              Show this help
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --only-frozen|--only-fire|--no-cooked|--include-freeze-start)
      FILTER_FLAGS+=("$1")
      shift
      ;;
    --stock-pak)
      STOCK_PAK="$2"
      shift 2
      ;;
    --out-name)
      OUT_NAME="$2"
      shift 2
      ;;
    --skip-self-test)
      SKIP_SELF_TEST=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      usage >&2
      exit 1
      ;;
  esac
done

VERSION="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "${MANIFEST}")"
PAK_PATH="${DIST_DIR}/${OUT_NAME}.pak"
ZIP_NAME="NoIceFireDeathVFX-v${VERSION}.zip"
if [[ "${OUT_NAME}" != "NoIceFireDeathVFX_P" ]]; then
  ZIP_NAME="${OUT_NAME%_P}-v${VERSION}.zip"
fi
ZIP_PATH="${DIST_DIR}/${ZIP_NAME}"

echo "=== [1/7] Verifying target manifest against DRG Season 7 AssetRegistry ==="
python3 "${ROOT_DIR}/scripts/check_registry.py"

echo "=== [2/7] Building ModBuilder & ModVerifier (Release) ==="
dotnet build "${ROOT_DIR}/src/ModBuilder/ModBuilder.csproj" -c Release --nologo -v quiet
dotnet build "${ROOT_DIR}/src/ModVerifier/ModVerifier.csproj" -c Release --nologo -v quiet

echo "=== [3/7] Generating overridden UE 4.27 assets -> build/stage ==="
rm -rf "${STAGE_DIR}"
mkdir -p "${STAGE_DIR}" "${DIST_DIR}"

if [[ -n "${STOCK_PAK}" ]]; then
  dotnet "${MODBUILDER_DLL}" patch-stock \
    --manifest "${MANIFEST}" \
    --stock-pak "${STOCK_PAK}" \
    --repak "${REPAK}" \
    --out "${STAGE_DIR}" \
    "${FILTER_FLAGS[@]}"
else
  dotnet "${MODBUILDER_DLL}" build-standalone \
    --manifest "${MANIFEST}" \
    --out "${STAGE_DIR}" \
    "${FILTER_FLAGS[@]}"
fi

echo "=== [4/7] Packing ${PAK_PATH} with UnrealPak 4.27 ==="
rm -f "${PAK_PATH}" "${ZIP_PATH}" "${FILELIST}"
echo "\"${STAGE_DIR}/FSD/Content/**\" \"../../../FSD/Content/**\"" > "${FILELIST}"
"${UNREALPAK}" "${PAK_PATH}" -Create="${FILELIST}" -platform="Windows" -compress

echo "=== [5/7] Verifying PAK with UnrealPak, repak, and ModVerifier (CUE4Parse + UAssetAPI) ==="
"${UNREALPAK}" "${PAK_PATH}" -Verify
"${UNREALPAK}" "${PAK_PATH}" -List

echo "--- repak info ---"
"${REPAK}" info "${PAK_PATH}"
echo "--- repak list ---"
"${REPAK}" list "${PAK_PATH}"

TMP_UNPACK="$(mktemp -d)"
trap 'rm -rf "${TMP_UNPACK}"' EXIT

"${REPAK}" unpack "${PAK_PATH}" -o "${TMP_UNPACK}"
echo "--- SHA-256 stage vs repak unpack check ---"
checked=0
while IFS= read -r -d '' stage_file; do
  rel="${stage_file#"${STAGE_DIR}/"}"
  unpacked_file="${TMP_UNPACK}/${rel}"
  if [[ ! -f "${unpacked_file}" ]]; then
    echo "FAIL: Missing unpacked file: ${rel}" >&2
    exit 1
  fi
  h1="$(sha256sum "${stage_file}" | awk '{print $1}')"
  h2="$(sha256sum "${unpacked_file}" | awk '{print $1}')"
  if [[ "${h1}" != "${h2}" ]]; then
    echo "FAIL: SHA-256 mismatch for ${rel}: stage=${h1} unpacked=${h2}" >&2
    exit 1
  fi
  checked=$((checked + 1))
done < <(find "${STAGE_DIR}" -type f -print0 | sort -z)
echo "PASS: ${checked} unpacked file(s) match build/stage byte-for-byte."

dotnet "${MODVERIFIER_DLL}" verify-pak \
  --pak "${PAK_PATH}" \
  --manifest "${MANIFEST}" \
  --usmap "${USMAP}" \
  --stage "${STAGE_DIR}" \
  "${FILTER_FLAGS[@]}"

echo "=== [6/7] Offline StockPatcher self-test ==="
if [[ "${SKIP_SELF_TEST}" -eq 0 && -f "${REF_NIAGARA}" ]]; then
  TMP_PATCH="$(mktemp -d)"
  PATCHED_UASSET="${TMP_PATCH}/NS_JumpPad_patched.uasset"
  dotnet "${MODBUILDER_DLL}" patch-single-niagara "${REF_NIAGARA}" "${PATCHED_UASSET}"
  dotnet "${MODVERIFIER_DLL}" verify-niagara-file \
    --uasset "${PATCHED_UASSET}" \
    --usmap "${USMAP}" \
    --expect-all-emitters-disabled
  rm -rf "${TMP_PATCH}"
else
  echo "Skipped StockPatcher self-test."
fi

echo "=== [7/7] Creating distribution ZIP and SHA256SUMS.txt ==="
(
  cd "${DIST_DIR}"
  rm -f "${ZIP_NAME}"
  python3 -c '
import sys, zipfile
zip_path, pak_name = sys.argv[1], sys.argv[2]
with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
    zf.write(pak_name, arcname=pak_name)
' "${ZIP_NAME}" "${OUT_NAME}.pak"
  sha256sum "${OUT_NAME}.pak" "${ZIP_NAME}" > SHA256SUMS.txt
)

echo ""
echo "=== BUILD & VERIFY COMPLETE ==="
ls -lh "${DIST_DIR}"
cat "${DIST_DIR}/SHA256SUMS.txt"
