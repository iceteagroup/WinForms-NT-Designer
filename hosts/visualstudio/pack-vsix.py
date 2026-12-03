#!/usr/bin/env python3
"""Packs the Visual Studio extension (Phase 12) on any OS: the built package, WebView2, the hand-written pkgdef and
manifest, the published designer server, and the manifest.json and catalog.json Visual Studio's installer reads.

  dotnet build hosts/visualstudio -c Release
  dotnet publish src/WinFormsNT.Designer.Server -c Release -o hosts/visualstudio/server
  python3 hosts/visualstudio/pack-vsix.py --version 0.1.250 [--out winforms-nt-designer.vsix]
"""
import argparse
import json
import os
import subprocess
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
IDENTITY = "WinFormsNT.Designer.VisualStudio.13ec476a"
WEBVIEW2 = "1.0.2592.51"


def packages_folder():
    out = subprocess.run(["dotnet", "nuget", "locals", "global-packages", "--list"], capture_output=True, text=True, check=True).stdout
    return out.split(":", 1)[1].strip()


def files(args):
    """(path in the VSIX, file on disk) of the extension's files."""
    build = os.path.join(HERE, "bin", "Release", "net472")
    webview = os.path.join(packages_folder(), "microsoft.web.webview2", WEBVIEW2)
    yield "WinFormsNT.Designer.VisualStudio.dll", os.path.join(build, "WinFormsNT.Designer.VisualStudio.dll")
    yield "WinFormsNT.Designer.VisualStudio.pkgdef", os.path.join(HERE, "vsix", "WinFormsNT.Designer.VisualStudio.pkgdef")
    # The extension's icon and preview image in Manage Extensions (the manifest's Icon and PreviewImage).
    for name in ("Icon90.png", "Preview200.png"):
        yield "images/" + name, os.path.join(HERE, "vsix", "images", name)
    for name in ("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll"):
        yield name, os.path.join(webview, "lib", "net462", name)
    for arch in ("win-x64", "win-arm64"):
        yield f"runtimes/{arch}/native/WebView2Loader.dll", os.path.join(webview, "runtimes", arch, "native", "WebView2Loader.dll")
    for root, _, names in os.walk(args.server):
        for name in names:
            if "." not in name:
                continue  # the apphost of a non-Windows publish: the extension runs the server with dotnet
            path = os.path.join(root, name)
            yield "server/" + os.path.relpath(path, args.server).replace(os.sep, "/"), path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--version", required=True)
    parser.add_argument("--server", default=os.path.join(HERE, "server"))
    parser.add_argument("--out", default=os.path.join(HERE, "winforms-nt-designer.vsix"))
    args = parser.parse_args()
    if not os.path.isfile(os.path.join(args.server, "winforms-nt-designer.dll")):
        raise SystemExit(f"No published server in {args.server} (dotnet publish src/WinFormsNT.Designer.Server -o ...).")

    entries = list(files(args))
    with open(os.path.join(HERE, "vsix", "extension.vsixmanifest"), encoding="utf-8") as f:
        manifest = f.read().replace("$version$", args.version)
    size = sum(os.path.getsize(path) for _, path in entries) + len(manifest)
    extension_dir = "[installdir]\\Common7\\IDE\\Extensions\\WinFormsNT.Designer"
    dependencies = {"Microsoft.VisualStudio.Component.CoreEditor": "[17.0,)"}
    package_json = {
        "id": IDENTITY, "version": args.version, "type": "Vsix", "vsixId": IDENTITY, "extensionDir": extension_dir,
        "files": [{"fileName": "/extension.vsixmanifest", "sha256": None}] + [{"fileName": "/" + name, "sha256": None} for name, _ in entries],
        "installSizes": {"targetDrive": size}, "dependencies": dependencies,
    }
    catalog = {
        "manifestVersion": "1.1",
        "info": {"id": f"{IDENTITY},version={args.version}", "manifestType": "Extension"},
        "packages": [
            {"id": f"Component.{IDENTITY}", "version": args.version, "type": "Component", "extension": True,
             "dependencies": {IDENTITY: args.version, **dependencies},
             "localizedResources": [{"language": "en-US", "title": "WinForms NT Designer", "description": "The visual form designer for winforms-nt."}]},
            {"id": IDENTITY, "version": args.version, "type": "Vsix",
             "payloads": [{"fileName": os.path.basename(args.out), "size": size}],
             "vsixId": IDENTITY, "extensionDir": extension_dir, "installSizes": {"targetDrive": size}},
        ],
    }
    extensions = sorted({os.path.splitext(name)[1].lstrip(".").lower() for name, _ in entries if "." in os.path.basename(name)} | {"json"})
    content_types = ['<?xml version="1.0" encoding="utf-8"?>', '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">',
                     '  <Default Extension="vsixmanifest" ContentType="text/xml" />']
    content_types += [f'  <Default Extension="{e}" ContentType="application/octet-stream" />' for e in extensions if e != "vsixmanifest"]
    content_types.append("</Types>")

    with zipfile.ZipFile(args.out, "w", zipfile.ZIP_DEFLATED) as vsix:
        vsix.writestr("extension.vsixmanifest", manifest)
        for name, path in entries:
            vsix.write(path, name)
        vsix.writestr("manifest.json", json.dumps(package_json, separators=(",", ":")))
        vsix.writestr("catalog.json", json.dumps(catalog, separators=(",", ":")))
        vsix.writestr("[Content_Types].xml", "\n".join(content_types))
    print(f"{args.out}: {len(entries) + 4} files, {os.path.getsize(args.out) // 1024} KB")


if __name__ == "__main__":
    main()
