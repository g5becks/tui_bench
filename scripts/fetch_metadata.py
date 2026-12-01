#!/usr/bin/env python3
"""Fetch authoritative NuGet and GitHub metadata for candidate TUI frameworks."""
import json
import os
import urllib.request
import urllib.error
from datetime import datetime, timezone

REPOS = [
    ("Terminal.Gui", "tui-cs/Terminal.Gui", ["Terminal.Gui"]),
    ("XenoAtom.Terminal.UI", "XenoAtom/XenoAtom.Terminal.UI", ["XenoAtom.Terminal.UI", "XenoAtom.Terminal", "XenoAtom.Terminal.UI.Extensions.CodeEditor.TextMateSharp", "XenoAtom.Terminal.UI.Extensions.Screenshot"]),
    ("SharpConsoleUI", "nickprotop/ConsoleEx", ["SharpConsoleUI"]),
    ("Hex1b", "mitchdenny/hex1b", ["Hex1b"]),
    ("Consolonia", "jinek/Consolonia", ["Consolonia", "Consolonia.Core", "Consolonia.Controls"]),
    ("Consolonia_org_check", "Consolonia/Consolonia", []),
    ("RazorConsole", "RazorConsole/RazorConsole", ["RazorConsole.Core"]),
    ("Jumbee.Console", "allisterb/Jumbee.Console", ["Jumbee.Console", "Jumbee.Console.Snapshot", "Jumbee.Console.Documents"]),
    ("TUIKit", "jchristn/TUIKit", ["TUIKit"]),
    ("Ratatui.cs", "holo-q/Ratatui.cs", ["Ratatui.cs"]),
    ("Spectre.Tui", "spectreconsole/spectre.tui", ["Spectre.Tui", "Spectre.Tui.App"]),
    ("Spectre.Console", "spectreconsole/spectre.console", ["Spectre.Console"]),
    ("ConsoleFramework", "igor-kostromin/consoleframework", ["Elwood.ConsoleFramework"]),
    ("Terminal.Gui.Elmish", "Hardt-Coded/Terminal.Gui.Elmish", ["Terminal.Gui.Elmish", "OnurGumus.Terminal.Gui.Elmish"]),
    ("FsSpectre", "galassie/fs-spectre", ["FsSpectre"]),
    ("PrettyPrompt", "riezebosch/PrettyPrompt", ["PrettyPrompt"]),
    ("Sixel_trackd", "trackd/Sixel", ["Sixel"]),
    ("SixPix.NET", "teramako/SixPix.NET", ["SixPix"]),
    ("ScottPlot", "ScottPlot/ScottPlot", ["ScottPlot"]),
]

def fetch_json(url: str, headers=None):
    req = urllib.request.Request(url, headers=headers or {"User-Agent": "tui-bench-research/1.0"})
    try:
        with urllib.request.urlopen(req, timeout=15) as resp:
            return json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as e:
        return {"_error": f"HTTP {e.code}: {e.reason}", "_url": url}
    except Exception as e:
        return {"_error": str(e), "_url": url}

def get_nuget_info(pkg_id: str):
    lower = pkg_id.lower()
    reg = fetch_json(f"https://api.nuget.org/v3/registration5-gz-semver2/{lower}/index.json")
    if "_error" in reg:
        # try uncompressed registration5-semver2
        reg = fetch_json(f"https://api.nuget.org/v3/registration5-semver2/{lower}/index.json")
    if "_error" in reg:
        return reg

    items = []
    for page in reg.get("items", []):
        page_items = page.get("items")
        if page_items is None and "@id" in page:
            page_data = fetch_json(page["@id"])
            page_items = page_data.get("items", [])
        if page_items:
            items.extend(page_items)

    versions = []
    for it in items:
        cat = it.get("catalogEntry", {})
        if cat.get("listed", True):
            versions.append({
                "version": cat.get("version"),
                "published": cat.get("published"),
                "licenseExpression": cat.get("licenseExpression"),
                "licenseUrl": cat.get("licenseUrl"),
                "projectUrl": cat.get("projectUrl"),
                "dependencyGroups": [
                    {
                        "targetFramework": g.get("targetFramework"),
                        "dependencies": [d.get("id") + " " + (d.get("range") or "") for d in g.get("dependencies", [])]
                    }
                    for g in cat.get("dependencyGroups", [])
                ]
            })
    stable = [v for v in versions if "-" not in (v["version"] or "")]
    latest_any = versions[-1] if versions else None
    latest_stable = stable[-1] if stable else None
    return {
        "packageId": pkg_id,
        "totalListedVersions": len(versions),
        "firstPublished": versions[0]["published"] if versions else None,
        "latestStable": latest_stable,
        "latestAny": latest_any,
    }

def get_github_info(repo: str):
    headers = {"User-Agent": "tui-bench-research/1.0", "Accept": "application/vnd.github+json"}
    tok = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if tok:
        headers["Authorization"] = f"Bearer {tok}"
    meta = fetch_json(f"https://api.github.com/repos/{repo}", headers)
    if "_error" in meta:
        return meta
    releases = fetch_json(f"https://api.github.com/repos/{repo}/releases?per_page=5", headers)
    commits = fetch_json(f"https://api.github.com/repos/{repo}/commits?per_page=5", headers)
    return {
        "full_name": meta.get("full_name"),
        "html_url": meta.get("html_url"),
        "description": meta.get("description"),
        "archived": meta.get("archived"),
        "created_at": meta.get("created_at"),
        "pushed_at": meta.get("pushed_at"),
        "stargazers_count": meta.get("stargazers_count"),
        "forks_count": meta.get("forks_count"),
        "open_issues_count": meta.get("open_issues_count"),
        "license": (meta.get("license") or {}).get("spdx_id"),
        "default_branch": meta.get("default_branch"),
        "recent_releases": [
            {"tag": r.get("tag_name"), "published_at": r.get("published_at"), "prerelease": r.get("prerelease")}
            for r in releases
        ] if isinstance(releases, list) else releases,
        "recent_commits": [
            {"sha": (c.get("sha") or "")[:7], "date": ((c.get("commit") or {}).get("author") or {}).get("date"), "msg": ((c.get("commit") or {}).get("message") or "").splitlines()[0]}
            for c in commits
        ] if isinstance(commits, list) else commits,
    }

def main():
    out = {
        "fetched_at": datetime.now(timezone.utc).isoformat(),
        "candidates": {}
    }
    for name, repo, pkgs in REPOS:
        print(f"Fetching {name} ({repo})...", flush=True)
        out["candidates"][name] = {
            "repo": repo,
            "github": get_github_info(repo),
            "nuget": {p: get_nuget_info(p) for p in pkgs}
        }
    os.makedirs("results/raw", exist_ok=True)
    with open("results/raw/framework_metadata.json", "w") as f:
        json.dump(out, f, indent=2)
    print("Saved results/raw/framework_metadata.json")

if __name__ == "__main__":
    main()
