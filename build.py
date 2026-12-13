import json
import os
import re
import urllib.error
import urllib.request
from datetime import datetime, timezone
from time import time

REPO_OWNER = "AlexFlipnote"
REPO_NAME = "XIV_HolyPlugin"
PLUGIN_NAME = "HoliestFluffiness"

# Manifest fields filled in only when HoliestFluffiness.json doesn't set them
DEFAULTS = {
    "IsHide": False,
    "IsTestingExclusive": False,
    "ApplicableVersion": "any",
}

RELEASES_URL = f"https://api.github.com/repos/{REPO_OWNER}/{REPO_NAME}/releases"


def get_version():
    tag = os.environ.get("RELEASE_TAG", "")
    return tag.lstrip("v")


def get_dalamud_api_level():
    with open(f"{PLUGIN_NAME}/{PLUGIN_NAME}.csproj", "r") as f:
        content = f.read()
    match = re.search(r"Dalamud\.NET\.Sdk/(\d+)", content)
    if not match:
        # A wrong API level makes Dalamud refuse the plugin, so never guess one
        raise ValueError(f"Could not find the Dalamud.NET.Sdk version in {PLUGIN_NAME}.csproj")
    return int(match.group(1))


def _api_get(url):
    token = os.environ.get("GITHUB_TOKEN", "")
    req = urllib.request.Request(url)
    req.add_header("Accept", "application/vnd.github+json")
    if token:
        req.add_header("Authorization", f"token {token}")
    with urllib.request.urlopen(req) as resp:
        return json.loads(resp.read())


def get_all_releases():
    """Every release, newest first, fetched once and shared by everything that needs it."""
    releases = []
    page = 1
    while True:
        try:
            batch = _api_get(f"{RELEASES_URL}?per_page=100&page={page}")
        except (urllib.error.URLError, json.JSONDecodeError) as e:
            print(f"Could not fetch releases page {page}: {e}")
            break
        if not batch:
            break
        releases.extend(batch)
        page += 1
    return releases


def get_release(tag, releases):
    # A release published seconds ago can be missing from the list, so fall back to asking for it by tag
    found = next((r for r in releases if r.get("tag_name") == tag), None)
    if found is not None:
        return found
    try:
        return _api_get(f"{RELEASES_URL}/tags/{tag}")
    except (urllib.error.URLError, json.JSONDecodeError) as e:
        print(f"Could not fetch release {tag}: {e}")
        return {}


def get_total_download_count(releases):
    return sum(asset.get("download_count", 0) for release in releases for asset in release.get("assets", []))


def get_changelog(release):
    body = (release.get("body") or "").strip()
    if not body:
        return None

    # Drop the auto-generated compare link, the plugin installer has no use for it
    body = re.sub(r"\n*\*\*Full Changelog\*\*:.*$", "", body).strip()
    return body or None


def get_published_at(release):
    published = release.get("published_at") or release.get("created_at")
    if not published:
        return None
    try:
        stamp = datetime.strptime(published, "%Y-%m-%dT%H:%M:%SZ")
        return int(stamp.replace(tzinfo=timezone.utc).timestamp())
    except ValueError:
        return None


def get_last_update(assembly_version, fallback=None):
    try:
        with open("repo.json", "r") as f:
            previous = json.load(f)
        if isinstance(previous, list) and previous:
            prev = previous[0]
            if prev.get("AssemblyVersion") == assembly_version:
                return int(prev["LastUpdate"])
    except (FileNotFoundError, json.JSONDecodeError, KeyError, TypeError, ValueError):
        pass
    return fallback if fallback is not None else int(time())


CHANGELOG_PATH = f"{PLUGIN_NAME}/changelog.json"
CHANGELOG_COUNT = 10


def bundle_changelog():
    """Write the latest release notes to a JSON file that the build embeds into the DLL.

    The plugin shows these in its About page without ever touching the network itself.
    """
    try:
        releases = _api_get(f"{RELEASES_URL}?per_page={CHANGELOG_COUNT}")
    except (urllib.error.URLError, json.JSONDecodeError) as e:
        print(f"Could not fetch releases for the changelog: {e}")
        releases = []

    entries = []
    for release in releases:
        if release.get("draft"):
            continue
        published = get_published_at(release)
        entries.append({
            "tag": release.get("tag_name", ""),
            "date": datetime.fromtimestamp(published, timezone.utc).strftime("%Y-%m-%d") if published else "",
            "notes": get_changelog(release) or "",
        })

    with open(CHANGELOG_PATH, "w", encoding="utf-8") as f:
        json.dump(entries, f, indent=2, ensure_ascii=False)
    print(f"Bundled {len(entries)} releases into {CHANGELOG_PATH}")


def main():
    version = get_version()
    if not version:
        raise ValueError("RELEASE_TAG environment variable is not set")

    with open(f"{PLUGIN_NAME}/{PLUGIN_NAME}.json", "r") as f:
        manifest = json.load(f)

    manifest["InternalName"] = PLUGIN_NAME
    manifest["AssemblyVersion"] = version
    manifest["DalamudApiLevel"] = get_dalamud_api_level()
    manifest.setdefault("IconUrl", f"https://raw.githubusercontent.com/{REPO_OWNER}/{REPO_NAME}/master/{PLUGIN_NAME}/Images/icon.png")
    manifest.setdefault("ImageUrls", [])

    for key, value in DEFAULTS.items():
        manifest.setdefault(key, value)

    tag = os.environ.get("RELEASE_TAG", version)
    download_url = f"https://github.com/{REPO_OWNER}/{REPO_NAME}/releases/download/{tag}/latest.zip"
    manifest["DownloadLinkInstall"] = download_url
    manifest["DownloadLinkTesting"] = download_url
    manifest["DownloadLinkUpdate"] = download_url

    releases = get_all_releases()
    release = get_release(tag, releases)
    changelog = get_changelog(release)
    if changelog:
        manifest["Changelog"] = changelog

    manifest["DownloadCount"] = get_total_download_count(releases)
    manifest["LastUpdate"] = get_last_update(version, get_published_at(release))

    with open("repo.json", "w") as f:
        json.dump([manifest], f, indent=4)

    dist_manifest_path = f"dist/{PLUGIN_NAME}/{PLUGIN_NAME}.json"
    if os.path.exists(dist_manifest_path):
        with open(dist_manifest_path, "w") as f:
            json.dump(manifest, f, indent=4)

    print(f"Generated repo.json for {PLUGIN_NAME} v{version}")
    print(f"Changelog: {len(changelog)} chars" if changelog else "Changelog: none found on the release")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description="Release helpers for the plugin.")
    parser.add_argument("command", nargs="?", choices=["repo", "changelog"], default="repo",
                        help="repo (default): write repo.json for RELEASE_TAG; changelog: bundle recent release notes")
    if parser.parse_args().command == "changelog":
        bundle_changelog()
    else:
        main()
