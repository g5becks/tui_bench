#!/usr/bin/env python3
"""Inspect cached NuGet packages in .nuget_pkgs for licenses, native binaries, TFMs, and XML doc APIs."""
import glob
import json
import os
import xml.etree.ElementTree as ET

PKGS_DIR = ".nuget_pkgs"
TARGET_PKGS = [
    "terminal.gui",
    "xenoatom.terminal.ui",
    "xenoatom.terminal",
    "sharpconsoleui",
    "hex1b",
    "consolonia",
    "consolonia.core",
    "razorconsole.core",
    "jumbee.console",
    "tuikit",
    "ratatui.cs",
    "termina",
    "spectre.tui",
    "spectre.tui.app",
    "terminalninja",
    "consoleforge",
    "sagetui",
    "spectre.console",
]

report = {}
for pkg in TARGET_PKGS:
    pdir = os.path.join(PKGS_DIR, pkg)
    if not os.path.isdir(pdir):
        report[pkg] = {"installed": False}
        continue
    vers = sorted(os.listdir(pdir))
    vdir = os.path.join(pdir, vers[-1])
    runtimes = []
    rt_root = os.path.join(vdir, "runtimes")
    if os.path.isdir(rt_root):
        for r, _, files in os.walk(rt_root):
            for f in files:
                runtimes.append(os.path.relpath(os.path.join(r, f), vdir))
    licenses = []
    for f in os.listdir(vdir):
        if "licen" in f.lower() or "copying" in f.lower() or "notice" in f.lower():
            licenses.append(f)
    libs = []
    lib_root = os.path.join(vdir, "lib")
    if os.path.isdir(lib_root):
        libs = sorted(os.listdir(lib_root))

    xml_types = set()
    for xml_path in glob.glob(os.path.join(vdir, "lib", "*", "*.xml")):
        try:
            tree = ET.parse(xml_path)
            for m in tree.findall(".//member"):
                name = m.attrib.get("name", "")
                if name.startswith("T:"):
                    xml_types.add(name[2:])
        except Exception:
            pass

    report[pkg] = {
        "installed": True,
        "version": vers[-1],
        "tfms": libs,
        "native_runtime_files": runtimes,
        "license_files": licenses,
        "documented_types_count": len(xml_types),
        "sample_types": sorted(xml_types)[:40],
    }

os.makedirs("results/raw", exist_ok=True)
with open("results/raw/cached_package_inspection.json", "w") as f:
    json.dump(report, f, indent=2)

for pkg, info in report.items():
    if not info.get("installed"):
        print(f"{pkg}: NOT INSTALLED")
    else:
        print(f"{pkg} {info['version']} | tfms={info['tfms']} | native={len(info['native_runtime_files'])} {info['native_runtime_files'][:4]} | lic={info['license_files']} | types={info['documented_types_count']}")
