"""Packs dist/ into a release zip and adds that version to manifest.json, the file Jellyfin's plugin catalogue reads.

Build first (README, "Develop"), then: python3 tools/release.py "What changed"
"""
import datetime, hashlib, json, pathlib, re, sys, zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
REPO = "HunterColes/jellyfin-plugin-songshare"
props = (ROOT / "Directory.Build.props").read_text()
version = re.search(r"<Version>(.+?)</Version>", props)[1]
abi = re.search(r"<JellyfinVersion>(.+?)</JellyfinVersion>", props)[1] + ".0"
tag = "v" + version.removesuffix(".0")

archive = ROOT / "dist" / f"songshare-{tag}.zip"
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as z:
    z.write(ROOT / "dist/Jellyfin.Plugin.SongShare.dll", "Jellyfin.Plugin.SongShare.dll")

path = ROOT / "manifest.json"
manifest = json.loads(path.read_text())
manifest[0]["versions"] = [{
    "version": version,
    "changelog": sys.argv[1],
    "targetAbi": abi,
    "sourceUrl": f"https://github.com/{REPO}/releases/download/{tag}/{archive.name}",
    "checksum": hashlib.md5(archive.read_bytes()).hexdigest(),  # MD5 is what Jellyfin checks
    "timestamp": datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%dT%H:%M:%SZ"),
}] + [v for v in manifest[0]["versions"] if v["version"] != version]
path.write_text(json.dumps(manifest, indent=2, ensure_ascii=False) + "\n")
print(tag, archive)
