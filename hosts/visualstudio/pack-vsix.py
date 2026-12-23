#!/usr/bin/env python3
"""Packs the Visual Studio extension (Phase 12) on any OS: the built package, WebView2, the hand-written pkgdef and
manifest, the published designer server, and the manifest.json and catalog.json Visual Studio's installer reads.

  dotnet build hosts/visualstudio -c Release
  dotnet publish src/WinFormsNT.Designer.Server -c Release -o hosts/visualstudio/server
  python3 hosts/visualstudio/fetch-templates.py
  python3 hosts/visualstudio/pack-vsix.py --version 0.1.250 [--out winforms-nt-designer.vsix]

The template pack (IceTeaGroup.WinForms-NT.Templates, the dotnet new templates) that fetch-templates.py put in templates/ goes in
ProjectTemplates/, with Templates.pkgdef, which points Visual Studio's template engine at it: the templates then show in
New Project and Add New Item without dotnet new install. Without a pack the VSIX has no templates (--require-templates
refuses that).

vsix/ItemTemplates/ has the extension's own item templates, Inherited Form and Inherited User Control, whose wizard
(InheritedItemWizard) asks for the base class. Visual Studio finds them by a template manifest (.vstman), which the
VSSDK's build writes on Windows (VsixUtil createTemplateManifests); this script writes the same.
"""
import argparse
import glob
import hashlib
import json
import os
import re
import subprocess
import xml.etree.ElementTree as ET
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
IDENTITY = "WinFormsNT.Designer.VisualStudio.13ec476a"
WEBVIEW2 = "1.0.2592.51"
TEMPLATES = "IceTeaGroup.WinForms-NT.Templates"


def template_pack(folder):
    """(version, path) of the one template pack in folder, or None."""
    packs = sorted(glob.glob(os.path.join(folder, f"{TEMPLATES}.[0-9]*.nupkg")))
    if len(packs) > 1:
        raise SystemExit(f"More than one {TEMPLATES} package in {folder}: {', '.join(map(os.path.basename, packs))}.")
    if not packs:
        return None
    return os.path.basename(packs[0])[len(TEMPLATES) + 1:-len(".nupkg")], packs[0]


def templates_pkgdef(version):
    """Visual Studio's template engine installs the packs of the folder a TemplateEngine\\Templates key names."""
    return ("; The dotnet new templates of IceTeaGroup.WinForms-NT.Templates, bundled in ProjectTemplates (pack-vsix.py writes this file).\r\n"
            f"[$RootKey$\\TemplateEngine\\Templates\\{TEMPLATES}\\{version}]\r\n"
            '"InstalledPath"="$PackageFolder$\\ProjectTemplates"\r\n')


ITEM_TEMPLATES = os.path.join(HERE, "vsix", "ItemTemplates")
VSTEMPLATE = "http://schemas.microsoft.com/developer/vstemplate/2005"
VSTEMPLATE_MANIFEST = "http://schemas.microsoft.com/developer/vstemplatemanifest/2015"
TEMPLATE_MANIFEST = "ItemTemplates/templateManifest0.1033.vstman"


def part_name(path):
    """A file's name in the VSIX: a part name of the package format, in which a space is %20 (the installer writes the space)."""
    return path.replace(" ", "%20")


def item_template_files():
    """(path in the VSIX, file on disk) of the extension's own item templates."""
    for root, folders, names in os.walk(ITEM_TEMPLATES):
        folders.sort()
        for name in sorted(names):
            path = os.path.join(root, name)
            yield part_name("ItemTemplates/" + os.path.relpath(path, ITEM_TEMPLATES).replace(os.sep, "/")), path


def item_templates_manifest():
    """The .vstman of the item templates: each one's folder, file and TemplateData."""
    lines = [f'<VSTemplateManifest Version="1.0" Locale="1033" xmlns="{VSTEMPLATE_MANIFEST}">']
    for name, path in item_template_files():
        if not name.endswith(".vstemplate"):
            continue
        folder = os.path.relpath(os.path.dirname(path), ITEM_TEMPLATES).replace(os.sep, "\\")
        with open(path, encoding="utf-8") as f:
            text = f.read()
        kind = ET.fromstring(text.encode("utf-8")).get("Type")
        data = re.search(r"<TemplateData>.*?</TemplateData>", text, re.DOTALL)[0].replace("<TemplateData>", f'<TemplateData xmlns="{VSTEMPLATE}">', 1)
        lines += [f'  <VSTemplateContainer TemplateType="{kind}">', f"    <RelativePathOnDisk>{folder}</RelativePathOnDisk>",
                  f"    <TemplateFileName>{os.path.basename(name)}</TemplateFileName>", f"    <VSTemplateHeader>{data}</VSTemplateHeader>", "  </VSTemplateContainer>"]
    return "\n".join(lines + ["</VSTemplateManifest>", ""])


def pkgdef():
    """The hand-written pkgdef, with the hash of registration.json that makes Visual Studio read a changed one again."""
    with open(os.path.join(HERE, "vsix", "registration.json"), "rb") as f:
        tag = hashlib.sha256(f.read().replace(b"\r\n", b"\n")).hexdigest()[:16]
    with open(os.path.join(HERE, "vsix", "WinFormsNT.Designer.VisualStudio.pkgdef"), encoding="utf-8", newline="") as f:
        return f.read().replace("$settingsCacheTag$", tag)


def packages_folder():
    out = subprocess.run(["dotnet", "nuget", "locals", "global-packages", "--list"], capture_output=True, text=True, check=True).stdout
    return out.split(":", 1)[1].strip()


def files(args):
    """(path in the VSIX, file on disk) of the extension's files."""
    build = os.path.join(HERE, "bin", "Release", "net472")
    webview = os.path.join(packages_folder(), "microsoft.web.webview2", WEBVIEW2)
    yield "WinFormsNT.Designer.VisualStudio.dll", os.path.join(build, "WinFormsNT.Designer.VisualStudio.dll")
    # The options in Visual Studio 2026's Options page.
    yield "registration.json", os.path.join(HERE, "vsix", "registration.json")
    # The extension's icon and preview image in Manage Extensions (the manifest's Icon and PreviewImage).
    for name in ("Icon90.png", "Preview200.png"):
        yield "images/" + name, os.path.join(HERE, "vsix", "images", name)
    for name in ("Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.Wpf.dll"):
        yield name, os.path.join(webview, "lib", "net462", name)
    for arch in ("win-x64", "win-arm64"):
        yield f"runtimes/{arch}/native/WebView2Loader.dll", os.path.join(webview, "runtimes", arch, "native", "WebView2Loader.dll")
    yield from item_template_files()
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
    parser.add_argument("--templates", default=os.path.join(HERE, "templates"), help="the folder with the template pack")
    parser.add_argument("--require-templates", action="store_true")
    args = parser.parse_args()
    if not os.path.isfile(os.path.join(args.server, "winforms-nt-designer.dll")):
        raise SystemExit(f"No published server in {args.server} (dotnet publish src/WinFormsNT.Designer.Server -o ...).")

    entries = list(files(args))
    with open(os.path.join(HERE, "vsix", "extension.vsixmanifest"), encoding="utf-8") as f:
        manifest = f.read().replace("$version$", args.version)
    generated = {"WinFormsNT.Designer.VisualStudio.pkgdef": pkgdef(), TEMPLATE_MANIFEST: item_templates_manifest()}
    pack = template_pack(args.templates)
    if pack:
        pack_version, pack_path = pack
        entries.append(("ProjectTemplates/" + os.path.basename(pack_path), pack_path))
        generated["Templates.pkgdef"] = templates_pkgdef(pack_version)
        manifest = manifest.replace("  </Assets>", '    <Asset Type="Microsoft.VisualStudio.VsPackage" d:Source="File" Path="Templates.pkgdef" />\n  </Assets>')
        print(f"Templates: {TEMPLATES} {pack_version}")
    elif args.require_templates:
        raise SystemExit(f"No {TEMPLATES} package in {args.templates} (python3 hosts/visualstudio/fetch-templates.py).")
    else:
        print(f"No {TEMPLATES} package in {args.templates}: the VSIX has no templates.")
    names = [name for name, _ in entries] + list(generated)
    size = sum(os.path.getsize(path) for _, path in entries) + len(manifest) + sum(len(text) for text in generated.values())
    extension_dir = "[installdir]\\Common7\\IDE\\Extensions\\WinFormsNT.Designer"
    dependencies = {"Microsoft.VisualStudio.Component.CoreEditor": "[17.0,)"}
    package_json = {
        "id": IDENTITY, "version": args.version, "type": "Vsix", "vsixId": IDENTITY, "extensionDir": extension_dir,
        "files": [{"fileName": "/extension.vsixmanifest", "sha256": None}] + [{"fileName": "/" + name, "sha256": None} for name in names],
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
    extensions = sorted({os.path.splitext(name)[1].lstrip(".").lower() for name in names if "." in os.path.basename(name)} | {"json"})
    content_types = ['<?xml version="1.0" encoding="utf-8"?>', '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">',
                     '  <Default Extension="vsixmanifest" ContentType="text/xml" />']
    content_types += [f'  <Default Extension="{e}" ContentType="application/octet-stream" />' for e in extensions if e != "vsixmanifest"]
    content_types.append("</Types>")

    with zipfile.ZipFile(args.out, "w", zipfile.ZIP_DEFLATED) as vsix:
        vsix.writestr("extension.vsixmanifest", manifest)
        for name, path in entries:
            vsix.write(path, name)
        for name, text in generated.items():
            vsix.writestr(name, text)
        vsix.writestr("manifest.json", json.dumps(package_json, separators=(",", ":")))
        vsix.writestr("catalog.json", json.dumps(catalog, separators=(",", ":")))
        vsix.writestr("[Content_Types].xml", "\n".join(content_types))
    print(f"{args.out}: {len(names) + 4} files, {os.path.getsize(args.out) // 1024} KB")


if __name__ == "__main__":
    main()
