#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
NuGet 本地镜像：因本机 Schannel 故障（SEC_E_NO_CREDENTIALS），dotnet 无法走 HTTPS。
此脚本用 Python(OpenSSL) 从 nuget.org 解析依赖闭包并下载 nupkg 到本地 flatcontainer 目录，
之后用 `python -m http.server` 提供纯 HTTP 源，dotnet restore 走该源完成构建。

用法:
    python tools/mirror_feed.py <feed_root> [--roots "id:spec,id:spec,..."]
    python tools/mirror_feed.py E:\\whotfisusingmyport\\.nuget-feed
"""
import io
import json
import os
import re
import sys
import urllib.request
import zipfile
import xml.etree.ElementTree as ET

FLATCONTAINER = "https://api.nuget.org/v3-flatcontainer"
UA = {"User-Agent": "whotfisusingmyport-feed-mirror/1.0"}
TIMEOUT = 120

DEFAULT_ROOTS = [
    ("avalonia", "11.3.*"),
    ("avalonia.desktop", "11.3.*"),
    ("avalonia.themes.fluent", "11.3.*"),
    ("avalonia.fonts.inter", "11.3.*"),
    ("avalonia.controls.datagrid", "11.3.*"),
    ("system.management", "8.0.0"),
]

NUSPEC_NS = re.compile(r"\{[^}]*\}")


def localname(tag):
    return NUSPEC_NS.sub("", tag)


def http_get(url, binary=False):
    req = urllib.request.Request(url, headers=UA)
    with urllib.request.urlopen(req, timeout=TIMEOUT) as r:
        data = r.read()
    return data if binary else data.decode("utf-8", errors="replace")


def parse_version(v):
    v = v.strip().lstrip("vV")
    m = re.match(r"(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?", v)
    if not m:
        return None
    return tuple(int(x or 0) for x in m.groups()), "-" in v


def version_key(s):
    return tuple(int(x) for x in re.findall(r"\d+", s)[:4])


def versions_of(id_lower):
    url = f"{FLATCONTAINER}/{id_lower}/index.json"
    try:
        data = json.loads(http_get(url))
        return data.get("versions", [])
    except Exception as e:
        print(f"  !! versions_of({id_lower}) failed: {e}")
        return []


class Range:
    def __init__(self, spec):
        self.spec = spec.strip()
        self.floating = "*" in self.spec
        m = re.match(r"^([\[(]?)([^,\]]+?)(?:,([^\]\[]*))?([\])]?)$", self.spec)
        if m:
            self.lo_inc = m.group(1) != "("
            self.min_str = m.group(2).strip() or None
            self.has_hi = m.group(3) is not None
            self.max_str = m.group(3).strip() if m.group(3) else None
            self.hi_inc = m.group(4) == "]"
        else:
            self.lo_inc, self.min_str, self.has_hi, self.max_str, self.hi_inc = True, self.spec, False, None, False

    def _sat(self, t, inc, val):
        if val is None:
            return True
        tup, _ = parse_version(val)
        if tup is None:
            return True
        if t < tup:
            return False
        if t > tup:
            return True
        return inc

    def in_range(self, version):
        tup, pre = parse_version(version)
        if tup is None:
            return False
        if not self._sat(tup, self.lo_inc, self.min_str):
            return False
        if self.has_hi and not self._sat(tup, self.hi_inc, self.max_str):
            return False
        if self.floating:
            prefix = self.spec.replace("*", "")
            if not version.startswith(prefix):
                return False
        return True

    def pick(self, candidates):
        cands = [c for c in candidates if self.in_range(c)]
        if not cands:
            return None
        stable = [c for c in cands if "-" not in c]
        pool = stable if stable else cands
        if self.floating:
            return max(pool, key=version_key)
        return min(pool, key=version_key)


def pick_best_group(groups):
    def score(tf):
        tf = (tf or "").lower()
        if "net8.0" in tf:
            return 4
        if "net7.0" in tf or "net6.0" in tf:
            return 3
        if "netstandard2.1" in tf:
            return 2
        if "netstandard2.0" in tf:
            return 2
        if "net5.0" in tf:
            return 1
        return 0

    best, best_score = None, -1
    for tf, deps in groups:
        s = score(tf)
        if deps and s > best_score:
            best, best_score = deps, s
    return best or []


def nuspec_deps_from_nupkg(nupkg_path):
    """Read nuspec inside a local .nupkg, return dependency (id, range) list for best framework group."""
    with zipfile.ZipFile(nupkg_path) as z:
        names = [n for n in z.namelist() if n.lower().endswith(".nuspec")]
        if not names:
            return []
        xml_data = z.read(names[0]).decode("utf-8", errors="replace")
    try:
        root = ET.fromstring(xml_data)
    except Exception as e:
        print(f"  !! nuspec XML parse fail: {e}")
        return []

    groups = []
    for el in root.iter():
        tag = localname(el.tag)
        if tag == "dependencies":
            direct = []
            for child in el:
                if localname(child.tag) == "group":
                    tf = child.get("targetFramework", "")
                    deps = [(d.get("id", "").lower(), d.get("version", "*"))
                            for d in child if localname(d.tag) == "dependency" and d.get("id")]
                    groups.append((tf, deps))
                elif localname(child.tag) == "dependency" and child.get("id"):
                    direct.append((child.get("id", "").lower(), child.get("version", "*")))
            if direct:
                groups.append(("", direct))
    return pick_best_group(groups)


def main():
    feed_root = sys.argv[1]
    roots = DEFAULT_ROOTS
    for a in sys.argv[2:]:
        if a.startswith("--roots="):
            roots = []
            for p in a[len("--roots="):].split(","):
                if ":" in p:
                    pid, spec = p.split(":", 1)
                    roots.append((pid.strip().lower(), spec.strip()))
                else:
                    roots.append((p.strip().lower(), "*"))

    flat = os.path.join(feed_root, "v3-flatcontainer")
    os.makedirs(flat, exist_ok=True)

    v3dir = os.path.join(feed_root, "v3")
    os.makedirs(v3dir, exist_ok=True)
    idx = {
        "version": "3.0.0",
        "resources": [
            {"@id": "http://127.0.0.1:8756/v3-flatcontainer/", "@type": "PackageBaseAddress/3.0.0"}
        ],
    }
    with open(os.path.join(v3dir, "index.json"), "w", encoding="utf-8") as f:
        json.dump(idx, f)

    queue = list(roots)
    seen = set()
    added = 0
    while queue:
        pid, spec = queue.pop(0)
        key = (pid, spec)
        if key in seen:
            continue
        seen.add(key)
        rng = Range(spec)
        cands = versions_of(pid)
        if not cands:
            print(f"!! no versions for {pid} ({spec})")
            continue
        chosen = rng.pick(cands)
        if not chosen:
            print(f"!! nothing satisfies {pid} {spec} (have {len(cands)} versions)")
            continue
        dest_dir = os.path.join(flat, pid, chosen)
        nupkg = os.path.join(dest_dir, f"{pid}.{chosen}.nupkg")
        if not os.path.exists(nupkg):
            os.makedirs(dest_dir, exist_ok=True)
            data = http_get(f"{FLATCONTAINER}/{pid}/{chosen}/{pid}.{chosen}.nupkg", binary=True)
            with open(nupkg, "wb") as f:
                f.write(data)
            added += 1
            print(f"+ {pid} {chosen}")
        else:
            print(f"= {pid} {chosen} (cached)")

        vindex_path = os.path.join(flat, pid, "index.json")
        existing = []
        if os.path.exists(vindex_path):
            existing = json.load(open(vindex_path, encoding="utf-8")).get("versions", [])
        if chosen not in existing:
            existing.append(chosen)
            with open(vindex_path, "w", encoding="utf-8") as f:
                json.dump({"versions": sorted(existing, key=version_key)}, f)

        deps = nuspec_deps_from_nupkg(nupkg)
        known = {r[0] for r in roots} | {s[0] for s in seen} | {q[0] for q in queue}
        for did, dspec in deps:
            if did and did not in known:
                queue.append((did, dspec))
    print(f"DONE: {added} new packages in {feed_root}")


if __name__ == "__main__":
    main()
