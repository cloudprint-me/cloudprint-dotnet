#!/usr/bin/env bash
set -euo pipefail

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
project="$work/Consumer"
# A cached copy of the same version must not mask a broken package.
export NUGET_PACKAGES="$work/packages"
version=$(dotnet msbuild src/CloudPrint/CloudPrint.csproj -nologo -property:Configuration=Release -getProperty:PackageVersion)
packages=(artifacts/*.nupkg)
if [[ ${#packages[@]} != 1 || ! -s "artifacts/CloudPrint.$version.nupkg" ]]; then
  echo "Expected only CloudPrint.$version.nupkg in artifacts/. Check the build output." >&2
  exit 1
fi
dotnet new console -f net10.0 --no-restore -o "$project"
dotnet add "$project" package CloudPrint --version "$version" --source "$PWD/artifacts"
for asset in README.md LICENSE icon.png; do
  cmp "$asset" "$NUGET_PACKAGES/cloudprint/$version/$asset"
done
awk -v dir="$project" '
  FNR == 1 {
    if (NR > 1 && (!examples || out != "")) exit 1
    examples = 0
  }
  /^```csharp$/ { examples++; n++; out = dir "/" (n == 1 ? "Program" : "Example" n) ".cs"; next }
  /^```$/ { out = ""; next }
  out != "" { print > out }
  END { if (!examples || out != "") exit 1 }
' README.md docs/*.md
dotnet build "$project" -c Release --no-restore -warnaserror

# Compile the runnable console example against the same freshly installed package.
cp examples/Program.cs "$project/Program.cs"
dotnet build "$project" -c Release --no-restore -warnaserror
console="$project/bin/Release/net10.0/Consumer.dll"
dotnet "$console" --help
dotnet "$console" errors

# Every print command must stop before loading credentials without --submit.
unset CLOUDPRINT_CLIENT_ID CLOUDPRINT_CLIENT_SECRET CLOUDPRINT_DOCUMENT_URL
check_confirmation() {
  local output status=0
  output=$(dotnet "$console" "$@" 2>&1) || status=$?
  if [[ $status != 2 || $output != *--submit* ]]; then
    echo "$1 must require --submit before printing." >&2
    exit 1
  fi
}
printer=00000000-0000-4000-8000-000000000001
check_confirmation pdf "$printer" invoice.pdf sample-key
check_confirmation zpl "$printer" label.zpl sample-key
check_confirmation url "$printer" sample-key

# A missing key must never turn the confirmation flag into the key.
check_missing_key() {
  local output status=0
  output=$(dotnet "$console" "$@" 2>&1) || status=$?
  if [[ $status != 2 || $output != *"idempotency key"* ]]; then
    echo "$1 must reject --submit in place of an idempotency key." >&2
    exit 1
  fi
}
for command in pdf zpl; do
  check_missing_key "$command" "$printer" document --submit
  check_missing_key "$command" "$printer" document --submit --submit
done
check_missing_key url "$printer" --submit
check_missing_key url "$printer" --submit --submit
