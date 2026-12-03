#!/usr/bin/env bash
# Rebuilds the winforms-nt packages in packages/ and points WinFormsNTVersion and SdmVersion
# (Versions.props) at them. See packages/README.md.
#
#   tools/update-winforms-nt.sh                    # the head of the default ref, in a temporary clone
#   tools/update-winforms-nt.sh <branch|commit>    # another branch or commit
#   WINFORMS_NT_SOURCE=/path/to/clone tools/update-winforms-nt.sh   # pack an existing clone at its HEAD
#
# Packs:
#   WinFormsNT                  src/System.Windows.Forms           (controls, theme engine, headless platform; the
#                                                                    design assembly System.Windows.Forms.Design in lib/)
#   WinFormsNT.Win32            src/System.Windows.Forms.Win32     (the native backend of Windows)
#   WinFormsNT.Mac              src/System.Windows.Forms.Mac       (the native backend of macOS)
#   WinFormsNT.WebView.Mac      src/System.Windows.Forms.WebView.Mac (the Objective-C binding the Mac backend uses)
#   WinFormsNT.X11              src/System.Windows.Forms.X11       (the native backend of Linux and FreeBSD)
# The designer opens editor dialogs on the backend of the OS it runs on; the design surface stays headless.
# System.Drawing.Managed is the package this winforms-nt commit references: SystemDrawing-NT from nuget.org, or a
# Managed.System.Drawing that winforms-nt keeps in its packages/ folder (copied here).
#
# Needs read access to iceteagroup/WinForms-NT (git credentials) and the .NET SDK.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
REF=${1:-main}
URL=https://github.com/iceteagroup/WinForms-NT
PREFIX=${WINFORMS_NT_VERSION_PREFIX:-0.1.0-nt}
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

if [ -n "${WINFORMS_NT_SOURCE:-}" ]; then
  SRC=$WINFORMS_NT_SOURCE
  BRANCH=$(git -C "$SRC" rev-parse --abbrev-ref HEAD)
  if [ -n "$(git -C "$SRC" status --porcelain)" ]; then
    echo "error: $SRC has uncommitted changes; commit them so the package records an exact commit." >&2
    exit 1
  fi
else
  SRC=$WORK/winforms-nt
  git clone --quiet --filter=blob:none "$URL" "$SRC"
  git -C "$SRC" checkout --quiet "$REF"
  BRANCH=$REF
fi

SHA=$(git -C "$SRC" rev-parse HEAD)
VERSION="$PREFIX.$(git -C "$SRC" show -s --format=%cd --date=format:%Y%m%d HEAD).${SHA:0:7}"

# Package ids are set from outside so the winforms-nt sources stay untouched. The assembly names (and the assembly
# versions) are the ones winforms-nt builds; only the package identity and version are ours.
cat > "$WORK/pack.props" <<'EOF'
<Project>
  <PropertyGroup>
    <PackageId Condition="'$(MSBuildProjectName)' == 'System.Windows.Forms'">WinFormsNT</PackageId>
    <PackageId Condition="'$(MSBuildProjectName)' == 'System.Windows.Forms.Win32'">WinFormsNT.Win32</PackageId>
    <PackageId Condition="'$(MSBuildProjectName)' == 'System.Windows.Forms.Mac'">WinFormsNT.Mac</PackageId>
    <PackageId Condition="'$(MSBuildProjectName)' == 'System.Windows.Forms.WebView.Mac'">WinFormsNT.WebView.Mac</PackageId>
    <PackageId Condition="'$(MSBuildProjectName)' == 'System.Windows.Forms.X11'">WinFormsNT.X11</PackageId>
    <Authors>WinForms-NT</Authors>
    <Description>WinForms-NT: Windows Forms without native windows, drawn by System.Drawing.Managed. Assembly names are the Windows Forms ones.</Description>
    <IncludeSymbols>false</IncludeSymbols>
  </PropertyGroup>
</Project>
EOF

PROJECTS="System.Windows.Forms System.Windows.Forms.Win32 System.Windows.Forms.WebView.Mac System.Windows.Forms.Mac System.Windows.Forms.X11"
for proj in $PROJECTS; do
  dotnet pack "$SRC/src/$proj/$proj.csproj" -c Release --nologo -v q \
    -p:CustomBeforeMicrosoftCommonProps="$WORK/pack.props" \
    -p:PackageVersion="$VERSION" \
    -p:RepositoryUrl="$URL" -p:RepositoryBranch="$BRANCH" -p:RepositoryCommit="$SHA" \
    -o "$WORK/out"
done

# System.Drawing.Managed: the package this winforms-nt commit names. Either SystemDrawing-NT from nuget.org (nothing to
# copy) or a Managed.System.Drawing built from an SDM branch, which winforms-nt keeps in its packages/ folder.
SDM_VERSION=$(sed -n 's#.*<SdmVersion>\(.*\)</SdmVersion>.*#\1#p' "$SRC/Directory.Build.props")
SDM_ID=$(sed -n 's#.*<SdmPackageId>\(.*\)</SdmPackageId>.*#\1#p' "$SRC/Directory.Build.props")
SDM_ID=${SDM_ID:-Managed.System.Drawing}
SDM_PKG="$SRC/packages/$SDM_ID.$SDM_VERSION.nupkg"
if [ "$SDM_ID" = Managed.System.Drawing ] && [ ! -f "$SDM_PKG" ]; then
  echo "error: $SDM_PKG not found (SdmVersion $SDM_VERSION)" >&2
  exit 1
fi

rm -f "$ROOT"/packages/WinFormsNT*.nupkg "$ROOT"/packages/Managed.System.Drawing.*.nupkg
cp "$WORK"/out/WinFormsNT*."$VERSION".nupkg "$ROOT/packages/"
if [ -f "$SDM_PKG" ]; then cp "$SDM_PKG" "$ROOT/packages/"; fi

sed -i.bak \
  -e "s#<WinFormsNTVersion>.*</WinFormsNTVersion>#<WinFormsNTVersion>$VERSION</WinFormsNTVersion>#" \
  -e "s#<SdmVersion>.*</SdmVersion>#<SdmVersion>$SDM_VERSION</SdmVersion>#" \
  -e "s#<SdmPackageId>.*</SdmPackageId>#<SdmPackageId>$SDM_ID</SdmPackageId>#" \
  "$ROOT/Versions.props"
rm -f "$ROOT/Versions.props.bak"

# A package rebuilt with the same version would otherwise come from the NuGet cache.
CACHE=${NUGET_PACKAGES:-$HOME/.nuget/packages}
for id in winformsnt winformsnt.win32 winformsnt.mac winformsnt.webview.mac winformsnt.x11; do
  rm -rf "${CACHE:?}/$id/$VERSION"
done

echo "WinFormsNT $VERSION ($BRANCH @ ${SHA:0:7}); $SDM_ID $SDM_VERSION."
echo "Update the table in packages/README.md, build, test, and commit packages/ with Versions.props."
