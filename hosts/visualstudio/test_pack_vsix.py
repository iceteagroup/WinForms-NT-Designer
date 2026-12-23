#!/usr/bin/env python3
"""Checks the VSIX pack-vsix.py wrote, on any OS: its contents, the manifest Visual Studio's
installer reads, the hand-written pkgdef's GUIDs against src/Guids.cs, and the settings of registration.json (Visual
Studio 2026's Options page) against src/Options.cs.

  python3 hosts/visualstudio/pack-vsix.py --version 0.1.250
  python3 hosts/visualstudio/test_pack_vsix.py [--vsix hosts/visualstudio/winforms-nt-designer.vsix] [--templates]

--templates: the VSIX must bundle the template pack (ProjectTemplates/IceTeaGroup.WinForms-NT.Templates.<version>.nupkg and
Templates.pkgdef); without it, a bundled pack is still checked.

Exits with 1 and one line per failed check.
"""
import argparse
import hashlib
import json
import os
import re
import sys
import xml.etree.ElementTree as ET
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))

# The extension's own item templates (vsix/ItemTemplates), as the VSIX names them.
ITEM_TEMPLATES = [f"ItemTemplates/{language}/WinForms%20NT/1033/{item}" for language in ("CSharp", "VisualBasic") for item in ("InheritedForm", "InheritedUserControl")]


def item_template_entries(folder):
    """The files of one item template: its .vstemplate, the files it creates and its icon."""
    item, extension = folder.rsplit("/", 1)[1], "cs" if "/CSharp/" in folder else "vb"
    file = item[len("Inherited"):]
    return [f"{folder}/{name}" for name in (f"{item}.vstemplate", f"{file}.{extension}", f"{file}.Designer.{extension}", f"{file}.resx", "icon.png")]


# Every entry of the VSIX outside server/. A file added to or dropped from the extension changes this list on purpose.
EXTENSION_ENTRIES = [
    "[Content_Types].xml",
    "Microsoft.Web.WebView2.Core.dll",
    "Microsoft.Web.WebView2.Wpf.dll",
    "WinFormsNT.Designer.VisualStudio.dll",
    "WinFormsNT.Designer.VisualStudio.pkgdef",
    "catalog.json",
    "extension.vsixmanifest",
    "images/Icon90.png",
    "images/Preview200.png",
    "manifest.json",
    "registration.json",
    "runtimes/win-arm64/native/WebView2Loader.dll",
    "runtimes/win-x64/native/WebView2Loader.dll",
    "ItemTemplates/templateManifest0.1033.vstman",
] + [entry for folder in ITEM_TEMPLATES for entry in item_template_entries(folder)]

# What the extension starts (ServerManager: dotnet server/winforms-nt-designer.dll) and the page the server serves.
SERVER_ENTRIES = [
    "server/winforms-nt-designer.dll",
    "server/winforms-nt-designer.deps.json",
    "server/winforms-nt-designer.runtimeconfig.json",
    "server/wwwroot/index.html",
    "server/wwwroot/app.js",
    "server/wwwroot/styles.css",
]

# The template pack and the pkgdef that registers it (pack-vsix.py, when fetch-templates.py got the pack).
TEMPLATES = "IceTeaGroup.WinForms-NT.Templates"
TEMPLATE_PACK = re.compile(r"ProjectTemplates/" + re.escape(TEMPLATES) + r"\.(\d+\.\d+\.\d+(?:-[0-9A-Za-z.]+)?)\.nupkg")

# The entries the installer's manifest.json does not list: itself and the two files written beside it.
UNLISTED = {"manifest.json", "catalog.json", "[Content_Types].xml"}

# The constants of src/Guids.cs the pkgdef registers (the others are used in code only).
REGISTERED = ["Package", "EditorFactory", "ToolboxWindow", "PropertiesWindow", "OutlineWindow", "OptionsPage"]

# Visual Studio's own GUIDs the pkgdef names.
VISUAL_STUDIO = {
    "7651a703-06e5-11d1-8ebd-00a0c90f26ea": "the Designer logical view",
    "b1e99781-ab81-11d0-b683-00aa00a3ee26": "the Toolbox window",
    "eefa5220-e298-11d0-8f78-00a0c9110057": "the Properties window",
    "3ae79031-e1bc-11d0-8f78-00a0c9110057": "Solution Explorer",
    "e80ef1cb-6d64-4609-8faa-feacfd3bc89f": "the UI context ShellInitialized",
    "f1536ef8-92ec-443c-9ed7-fdadf150da82": "the UI context SolutionExists",
}

GUID = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")


def source_guids():
    """The constants of src/Guids.cs: name -> GUID (lower case)."""
    with open(os.path.join(HERE, "src", "Guids.cs"), encoding="utf-8") as f:
        return {name: value.lower() for name, value in re.findall(r'public const string (\w+) = "([^"]+)";', f.read())}


def check_contents(names):
    """The entries outside server/ are the committed list; the server's required files are there."""
    failures = []
    outside = sorted(n for n in names if not n.startswith("server/") and not TEMPLATE_PACK.fullmatch(n) and n != "Templates.pkgdef")
    for name in sorted(set(outside) - set(EXTENSION_ENTRIES)):
        failures.append(f"an entry that is not in the list of test_pack_vsix.py: {name}")
    for name in sorted(set(EXTENSION_ENTRIES) - set(outside)):
        failures.append(f"an entry is missing: {name}")
    for name in sorted(n for n in set(names) if names.count(n) > 1):
        failures.append(f"an entry is there twice: {name}")
    for name in SERVER_ENTRIES:
        if name not in names:
            failures.append(f"a file of the designer server is missing: {name}")
    return failures


def check_manifest(names, manifest):
    """manifest.json lists every entry (the installer copies only what it lists), and nothing else."""
    failures = []
    listed = [f.get("fileName") for f in manifest.get("files", [])]
    expected = {"/" + n for n in names if n not in UNLISTED}
    for name in sorted(expected - set(listed)):
        failures.append(f"manifest.json does not list {name}")
    for name in sorted(set(listed) - expected):
        failures.append(f"manifest.json lists {name}, which is not in the VSIX")
    if len(listed) != len(set(listed)):
        failures.append("manifest.json lists a file twice")
    return failures


def check_content_types(names, content_types):
    """[Content_Types].xml has a default for every extension (an entry without one is refused by the installer)."""
    known = {e.lower() for e in re.findall(r'<Default Extension="([^"]+)"', content_types)}
    missing = sorted({os.path.splitext(n)[1].lstrip(".").lower() for n in names if n != "[Content_Types].xml"} - known)
    return [f"[Content_Types].xml has no default for .{e}" for e in missing]


def check_identity(manifest, catalog, vsixmanifest):
    """One identity and one version in the three files."""
    failures = []
    identity = re.search(r'<Identity Id="([^"]+)" Version="([^"]+)"', vsixmanifest)
    if not identity:
        return ["extension.vsixmanifest has no Identity"]
    name, version = identity.groups()
    if "$" in version or not re.fullmatch(r"\d+(\.\d+){1,3}", version):
        failures.append(f"extension.vsixmanifest has the version '{version}'")
    if (manifest.get("id"), manifest.get("version")) != (name, version):
        failures.append(f"manifest.json is {manifest.get('id')} {manifest.get('version')}, extension.vsixmanifest is {name} {version}")
    if catalog.get("info", {}).get("id") != f"{name},version={version}":
        failures.append(f"catalog.json is {catalog.get('info', {}).get('id')}, extension.vsixmanifest is {name} {version}")
    return failures


def check_pkgdef(pkgdef, guids):
    """The pkgdef's GUIDs are those of src/Guids.cs (it is written by hand)."""
    failures = []
    for name in REGISTERED:
        if name not in guids:
            failures.append(f"src/Guids.cs has no {name}")
    registrations = {
        "Package": r"\[\$RootKey\$\\Packages\\\{%s\}\]",
        "EditorFactory": r"\[\$RootKey\$\\Editors\\\{%s\}\]",
        "ToolboxWindow": r"\[\$RootKey\$\\ToolWindows\\\{%s\}\]",
        "PropertiesWindow": r"\[\$RootKey\$\\ToolWindows\\\{%s\}\]",
        "OutlineWindow": r"\[\$RootKey\$\\ToolWindows\\\{%s\}\]",
        "OptionsPage": r'"Page"="\{%s\}"',
    }
    for name, pattern in registrations.items():
        if name in guids and not re.search(pattern % re.escape(guids[name]), pkgdef, re.IGNORECASE):
            failures.append(f"the pkgdef does not register Guids.{name} ({guids[name]})")
    ours = {guids[name] for name in REGISTERED if name in guids}
    for guid in sorted({g.lower() for g in GUID.findall(pkgdef)}):
        if guid not in ours and guid not in VISUAL_STUDIO:
            failures.append(f"the pkgdef names {guid}, which is neither a registered constant of src/Guids.cs nor one of Visual Studio's")
    return failures


def check_settings(registration, options, page):
    """registration.json has the options of src/Options.cs, with the same names, descriptions, categories and defaults."""
    failures = []
    settings, categories = registration["properties"], registration["categories"]
    pages = [c.get("legacyOptionPageId") for c in categories.values() if "legacyOptionPageId" in c]
    if pages != [page]:
        failures.append(f"registration.json has the page {pages}, src/Guids.cs has {page}")
    text = r'"((?:[^"\\]|\\.)*)"'
    # One option: its attributes, one a line, then the property.
    declared = re.findall(r"((?:^ *\[.*\]\r?\n)+) *public (\w+) (\w+)", options, re.MULTILINE)
    monikers = []
    for attributes, kind, name in (d for d in declared if "[DisplayName(" in d[0]):
        value = {a: re.search(rf"\[{a}\({text}\)\]", attributes) for a in ("Category", "DisplayName", "Description", "Setting")}
        value = {a: json.loads(f'"{m[1]}"') if m else None for a, m in value.items()}
        moniker = value["Setting"]
        setting = settings.get(moniker)
        monikers.append(moniker)
        if setting is None:
            failures.append(f"registration.json has no setting {moniker} (the option {name})")
            continue
        default = re.search(r"\[DefaultValue\((.*)\)\]", attributes)[1]
        default = json.loads(default) if kind in ("bool", "int", "string") else default.split(".")[-1]
        kinds = {"bool": "boolean", "int": "integer"}
        for what, wanted, got in (
            ("title", value["DisplayName"], setting.get("title")),
            ("description", value["Description"], setting.get("description")),
            ("type", kinds.get(kind, "string"), setting.get("type")),
            ("default", default, setting.get("default")),
            ("category", value["Category"], categories.get(moniker.rsplit(".", 1)[0], {}).get("title")),
        ):
            if wanted != got:
                failures.append(f"registration.json: the {what} of {moniker} is {got!r}, src/Options.cs has {wanted!r}")
        if kind not in ("bool", "int", "string"):
            members = re.search(rf"enum {kind}\s*\{{([^}}]*)\}}", options)[1]
            if [m.strip() for m in members.split(",") if m.strip()] != setting.get("enum"):
                failures.append(f"registration.json: the values of {moniker} are not those of {kind}")
    if not monikers:
        failures.append("src/Options.cs: no option was found")
    for moniker in sorted(set(settings) - set(monikers)):
        failures.append(f"registration.json has the setting {moniker}, which no option of src/Options.cs has")
    return failures


def check_templates(names, vsixmanifest, read, required):
    """The bundled template pack: one package, registered by Templates.pkgdef under its version, an asset of the manifest."""
    packs = [m for m in map(TEMPLATE_PACK.fullmatch, names) if m]
    others = [n for n in names if n.startswith("ProjectTemplates/") and not TEMPLATE_PACK.fullmatch(n)]
    failures = [f"ProjectTemplates has a file that is not the template pack: {n}" for n in others]
    if not packs:
        if required:
            failures.append(f"the VSIX has no {TEMPLATES} package (python3 hosts/visualstudio/fetch-templates.py)")
        if "Templates.pkgdef" in names:
            failures.append("Templates.pkgdef is there without a template pack")
        return failures
    if len(packs) > 1:
        return failures + ["ProjectTemplates has more than one template pack"]
    version = packs[0].group(1)
    if "Templates.pkgdef" not in names:
        return failures + ["the template pack is there without Templates.pkgdef"]
    pkgdef = read("Templates.pkgdef").decode("utf-8")
    key = "[$RootKey$\\TemplateEngine\\Templates\\%s\\%s]" % (TEMPLATES, version)
    if key not in pkgdef:
        failures.append(f"Templates.pkgdef has no key {key}")
    if '"InstalledPath"="$PackageFolder$\\ProjectTemplates"' not in pkgdef:
        failures.append("Templates.pkgdef does not point InstalledPath at $PackageFolder$\\ProjectTemplates")
    if 'Path="Templates.pkgdef"' not in vsixmanifest:
        failures.append("extension.vsixmanifest has no asset Templates.pkgdef")
    return failures


def check_item_templates(names, vsixmanifest, read, version):
    """The extension's item templates: listed in the template manifest, their files there, their wizard the extension's."""
    failures = []
    template, listing = "{http://schemas.microsoft.com/developer/vstemplate/2005}", "{http://schemas.microsoft.com/developer/vstemplatemanifest/2015}"
    if '<Asset Type="Microsoft.VisualStudio.ItemTemplate" d:Source="File" Path="ItemTemplates" />' not in vsixmanifest:
        failures.append("extension.vsixmanifest has no asset ItemTemplates")
    assembly = f"WinFormsNT.Designer.VisualStudio, Version={version}.0, Culture=neutral, PublicKeyToken=null"
    if f'Path="WinFormsNT.Designer.VisualStudio.dll" AssemblyName="{assembly}"' not in vsixmanifest:
        failures.append(f"extension.vsixmanifest has no assembly asset {assembly}, which the wizards load")
    listed = {}
    for container in ET.fromstring(read("ItemTemplates/templateManifest0.1033.vstman")).iter(listing + "VSTemplateContainer"):
        folder = container.findtext(listing + "RelativePathOnDisk").replace("\\", "/").replace(" ", "%20")
        listed[f"ItemTemplates/{folder}/{container.findtext(listing + 'TemplateFileName')}"] = container
    templates = {n for n in names if n.endswith(".vstemplate")}
    for name in sorted(templates ^ set(listed)):
        failures.append(f"{name} is {'not in the template manifest' if name in templates else 'in the template manifest but not in the VSIX'}")
    ids = []
    for name in sorted(templates & set(listed)):
        folder, root = name.rsplit("/", 1)[0], ET.fromstring(read(name))
        ids.append(root.findtext(f"{template}TemplateData/{template}TemplateID"))
        header = listed[name].find(f"{listing}VSTemplateHeader/{template}TemplateData")
        if [(e.tag, e.text) for e in header] != [(e.tag, e.text) for e in root.find(template + "TemplateData")]:
            failures.append(f"the template manifest has other data than {name}")
        for file in [root.findtext(f"{template}TemplateData/{template}Icon")] + [e.text for e in root.iter(template + "ProjectItem")]:
            if f"{folder}/{file}" not in names:
                failures.append(f"{name} names {file}, which is not in the VSIX")
        wizard = root.find(template + "WizardExtension")
        if (wizard.findtext(template + "Assembly"), wizard.findtext(template + "FullClassName")) != (assembly, "WinFormsNT.Designer.VisualStudio.InheritedItemWizard"):
            failures.append(f"{name} does not name the extension's wizard")
        kind = root.find(f"{template}TemplateContent/{template}CustomParameters/{template}CustomParameter[@Name='$baseclasskind$']")
        if kind is None or kind.get("Value") != ("form" if folder.endswith("InheritedForm") else "userControl"):
            failures.append(f"{name} has the wrong $baseclasskind$")
    if len(set(ids)) != len(ids):
        failures.append("two item templates have one TemplateID")
    return failures


def assembly_version():
    with open(os.path.join(HERE, "WinFormsNT.Designer.VisualStudio.csproj"), encoding="utf-8") as f:
        return re.search(r"<Version>([^<]+)</Version>", f.read())[1]


def check(vsix_path, templates=False):
    failures = []
    with open(os.path.join(HERE, "vsix", "WinFormsNT.Designer.VisualStudio.pkgdef"), "rb") as f:
        source_pkgdef = f.read()
    with zipfile.ZipFile(vsix_path) as vsix:
        names = vsix.namelist()
        failures += check_contents(names)
        if any(n not in names for n in ("manifest.json", "catalog.json", "extension.vsixmanifest", "[Content_Types].xml", "WinFormsNT.Designer.VisualStudio.pkgdef")):
            return failures
        manifest = json.loads(vsix.read("manifest.json"))
        catalog = json.loads(vsix.read("catalog.json"))
        failures += check_manifest(names, manifest)
        failures += check_content_types(names, vsix.read("[Content_Types].xml").decode("utf-8"))
        failures += check_identity(manifest, catalog, vsix.read("extension.vsixmanifest").decode("utf-8"))
        failures += check_templates(names, vsix.read("extension.vsixmanifest").decode("utf-8"), vsix.read, templates)
        if "ItemTemplates/templateManifest0.1033.vstman" in names:
            failures += check_item_templates(names, vsix.read("extension.vsixmanifest").decode("utf-8"), vsix.read, assembly_version())
        packed_pkgdef = vsix.read("WinFormsNT.Designer.VisualStudio.pkgdef")
        registration = vsix.read("registration.json") if "registration.json" in names else b"{}"
    tag = hashlib.sha256(registration.replace(b"\r\n", b"\n")).hexdigest()[:16].encode()
    source_pkgdef = source_pkgdef.replace(b"$settingsCacheTag$", tag)
    # Line endings aside (a checkout may convert them), the packed pkgdef is the committed one with the hash of registration.json.
    if packed_pkgdef.replace(b"\r\n", b"\n") != source_pkgdef.replace(b"\r\n", b"\n"):
        failures.append("the packed pkgdef is not vsix/WinFormsNT.Designer.VisualStudio.pkgdef")
    failures += check_pkgdef(packed_pkgdef.decode("utf-8"), source_guids())
    if b"SettingsManifests\\{" + source_guids()["Package"].encode() + b"}" not in packed_pkgdef:
        failures.append("the pkgdef does not register registration.json for the package")
    if "registration.json" in names:
        with open(os.path.join(HERE, "src", "Options.cs"), encoding="utf-8") as f:
            failures += check_settings(json.loads(registration), f.read(), source_guids()["OptionsPage"])
    return failures


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--vsix", default=os.path.join(HERE, "winforms-nt-designer.vsix"))
    parser.add_argument("--templates", action="store_true", help="the VSIX must bundle the template pack")
    args = parser.parse_args()
    if not os.path.isfile(args.vsix):
        raise SystemExit(f"No VSIX at {args.vsix} (python3 hosts/visualstudio/pack-vsix.py --version ...).")
    failures = check(args.vsix, args.templates)
    for failure in failures:
        print(f"FAILED: {failure}")
    if failures:
        raise SystemExit(1)
    print(f"{args.vsix}: contents, manifest and pkgdef GUIDs are as expected.")


if __name__ == "__main__":
    main()
