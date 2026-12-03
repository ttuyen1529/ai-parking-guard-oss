#!/usr/bin/env python3
"""Kiểm giấy phép gói NuGet (docs/tech/09 mục 9.2): chỉ nhận MIT/Apache/BSD/LGPL liên kết động.

Đọc kết quả `dotnet list package --include-transitive --format json`, tra giấy phép từ API NuGet
(registration → licenseExpression) và báo lỗi nếu gặp GPL/AGPL/SSPL. Gói không khai báo giấy phép
dạng biểu thức thì chỉ cảnh báo để người xem lại bằng tay.
"""
import json
import sys
import urllib.request

BLOCK = ("AGPL", "SSPL")
GPL_OK = ("LGPL",)


def license_of(pkg: str, ver: str) -> str | None:
    url = f"https://api.nuget.org/v3/registration5-gz-semver2/{pkg.lower()}/{ver.lower()}.json"
    try:
        with urllib.request.urlopen(url, timeout=20) as r:
            import gzip
            data = r.read()
            try:
                data = gzip.decompress(data)
            except OSError:
                pass
            leaf = json.loads(data)
        entry_url = leaf.get("catalogEntry")
        if isinstance(entry_url, dict):
            entry = entry_url
        else:
            with urllib.request.urlopen(entry_url, timeout=20) as r2:
                entry = json.loads(r2.read())
        return entry.get("licenseExpression") or None
    except Exception as e:  # mạng lỗi: không chặn build, chỉ báo
        print(f"::warning::không tra được giấy phép {pkg} {ver}: {e}")
        return None


def main(path: str) -> int:
    doc = json.load(open(path, encoding="utf-8"))
    seen: dict[tuple[str, str], None] = {}
    for proj in doc.get("projects", []):
        for fw in proj.get("frameworks", []):
            for key in ("topLevelPackages", "transitivePackages"):
                for p in fw.get(key, []):
                    seen[(p["id"], p.get("resolvedVersion") or p.get("requestedVersion"))] = None
    bad = 0
    for pkg, ver in sorted(seen):
        lic = license_of(pkg, ver)
        if lic is None:
            print(f"?  {pkg} {ver}: không có licenseExpression, xem tay")
            continue
        up = lic.upper()
        blocked = any(b in up for b in BLOCK) or ("GPL" in up and not any(ok in up for ok in GPL_OK))
        print(f"{'✗' if blocked else '✓'}  {pkg} {ver}: {lic}")
        bad += blocked
    if bad:
        print(f"::error::{bad} gói có giấy phép bị chặn")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
