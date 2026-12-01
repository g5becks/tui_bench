#!/usr/bin/env python3
"""Fetch NuGet version lists and nuspec details via v3-flatcontainer (no gzip issues)."""
import json
import os
import urllib.request
import urllib.error
import xml.etree.ElementTree as ET

PACKAGES = [
    "Terminal.Gui",
    "XenoAtom.Terminal.UI",
    "XenoAtom.Terminal",
    "XenoAtom.Ansi",
    "XenoAtom.Terminal.UI.Extensions.CodeEditor.TextMateSharp",
    "XenoAtom.Terminal.UI.Extensions.Screenshot",
    "XenoAtom.Terminal.UI.Extensions.Markdown",
    "SharpConsoleUI",
    "Hex1b",
    "Consolonia",
    "Consolonia.Core",
    "RazorConsole.Core",
    "Jumbee.Console",
    "Jumbee.Console.Snapshot",
    "Jumbee.Console.Documents",
    "TUIKit",
    "Ratatui.cs",
    "Spectre.Tui",
    "Spectre.Tui.App",
    "Spectre.Console",
    "Elwood.ConsoleFramework",
    "Terminal.Gui.Elmish",
    "OnurGumus.Terminal.Gui.Elmish",
    "FsSpectre",
    "PrettyPrompt",
    "SixPix",
    "ScottPlot",
    "Terminal.Gui.Chart",
    "TextMateSharp",
]

def fetch_text(url: str):
    req = urllib.request.Request(url, headers={"User-Agent": "tui-bench-research/1.0"})
    try:
        with urllib.request.urlopen(req, timeout=15) as resp:
            return resp.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        return None
    except Exception:
        return None

def inspect_nuspec(pkg: str, version: str):
    lower = pkg.lower()
    vlow = version.lower()
    xml_text = fetch_text(f"https://api.nuget.org/v3-flatcontainer/{lower}/{vlow}/{lower}.nuspec")
    if not xml_text:
        return None
    root = ET.fromstring(xml_text)
    ns = {"n": root.tag.split("}")[0].strip("{")} if "}" in root.tag else {}
    def find_txt(tag):
        el = root.find(f".//n:{tag}", ns) if ns else root.find(f".//{tag}")
        return el.text if el is not None else None
    lic_el = root.find(".//n:license", ns) if ns else root.find(".//license")
    groups = []
    for g in (root.findall(".//n:dependencies/n:group", ns) if ns else root.findall(".//dependencies/group")):
        tfm = g.attrib.get("targetFramework")
        deps = [f"{d.attrib.get('id')} {d.attrib.get('version', '')}".strip()
                for d in (g.findall("n:dependency", ns) if ns else g.findall("dependency"))]
        groups.append({"targetFramework": tfm, "dependencies": deps})
    return {
        "version": find_txt("version"),
        "authors": find_txt("authors"),
        "license": lic_el.text if lic_el is not None else find_txt("licenseUrl"),
        "licenseType": lic_el.attrib.get("type") if lic_el is not None else None,
        "projectUrl": find_txt("projectUrl"),
        "description": (find_txt("description") or "")[:300],
        "dependencyGroups": groups,
    }

def main():
    results = {}
    for pkg in PACKAGES:
        lower = pkg.lower()
        txt = fetch_text(f"https://api.nuget.org/v3-flatcontainer/{lower}/index.json")
        if not txt:
            results[pkg] = {"found": False}
            print(f"{pkg}: NOT FOUND on NuGet")
            continue
        versions = json.loads(txt).get("versions", [])
        stable = [v for v in versions if "-" not in v]
        latest_any = versions[-1] if versions else None
        latest_stable = stable[-1] if stable else None
        nuspec_latest = inspect_nuspec(pkg, latest_any) if latest_any else None
        nuspec_stable = inspect_nuspec(pkg, latest_stable) if (latest_stable and latest_stable != latest_any) else nuspec_latest
        results[pkg] = {
            "found": True,
            "totalVersions": len(versions),
            "latestStable": latest_stable,
            "latestAny": latest_any,
            "latestNuspec": nuspec_latest,
            "stableNuspec": nuspec_stable,
        }
        tfms = [g["targetFramework"] for g in (nuspec_latest or {}).get("dependencyGroups", [])]
        lic = (nuspec_latest or {}).get("license")
        print(f"{pkg}: count={len(versions)} stable={latest_stable} latest={latest_any} lic={lic} tfms={tfms}")

    os.makedirs("results/raw", exist_ok=True)
    with open("results/raw/nuget_packages.json", "w") as f:
        json.dump(results, f, indent=2)

if __name__ == "__main__":
    main()
