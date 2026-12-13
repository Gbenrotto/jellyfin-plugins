#!/usr/bin/env python3
"""Can They Watch: end-to-end check on a throwaway Jellyfin container.

Usage: check.py <image> <plugin zip> [port] [other plugin zip to install alongside]
  e.g. check.py jellyfin/jellyfin:12.4 artifacts/can-they-watch/can-they-watch_0.1.1.1_abi-12.0.0.0.zip 8711

Makes small test videos with the image's own ffmpeg, sets up three libraries, three test users
(rating limit + blocked tag, allowed tag, disabled) and one playlist, then checks every verdict,
the auth matrix, input handling, the scheduled task and the log. Test passwords only.
Exit status 0 only if every check passes. KEEP=1 leaves the server running (for screenshots). Writes the last report as JSON next to the zip
(<zip>.report.json) for the record.
"""
import json
import os
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile

IMAGE, ZIP = sys.argv[1], os.path.realpath(sys.argv[2])
PORT = int(sys.argv[3]) if len(sys.argv) > 3 else 8711
# Optional: another plugin zip installed alongside (e.g. Upgrade Preflight) to catch clashes
# between plugins, such as two API types with the same name breaking /api-docs.
ALSO = os.path.realpath(sys.argv[4]) if len(sys.argv) > 4 else None
NAME = f"ctw-it-{PORT}"
BASE = f"http://127.0.0.1:{PORT}"
ADMIN, ADMIN_PW = "admin", "integration-test-only"
KID_PW = "kid-test-only"
FFMPEG = "/usr/lib/jellyfin-ffmpeg/ffmpeg"
XSS = "<img src=x onerror=alert(1)>"
failures = 0
# No online metadata or images: with internet access (as on CI runners) Jellyfin would match the
# test files to real films and shows and rename them. Listing a type with no fetchers turns them off.
OFFLINE = [{"Type": t, "MetadataFetchers": [], "ImageFetchers": []} for t in ("Movie", "Series", "Season", "Episode", "BoxSet")]


def check(label, got, want):
    global failures
    ok = got == want
    print(f"  {'ok  ' if ok else 'FAIL'} {label} ({got!r}{'' if ok else f', want {want!r}'})")
    failures += 0 if ok else 1


def http(method, path, token=None, body=None, query=None, auth_header=True):
    url = BASE + path + ("?" + urllib.parse.urlencode(query) if query else "")
    data = None if body is None else json.dumps(body).encode()
    req = urllib.request.Request(url, data=data, method=method)
    req.add_header("Content-Type", "application/json")
    if token and auth_header:
        req.add_header("Authorization", f'MediaBrowser Client="it", Device="it", DeviceId="it", Version="1", Token="{token}"')
    try:
        with urllib.request.urlopen(req, timeout=120) as r:
            raw = r.read()
            return r.status, (json.loads(raw) if raw and raw[:1] in (b"{", b"[") else raw)
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def login(user, pw):
    req = urllib.request.Request(BASE + "/Users/AuthenticateByName", method="POST",
                                 data=json.dumps({"Username": user, "Pw": pw}).encode())
    req.add_header("Content-Type", "application/json")
    req.add_header("Authorization", 'MediaBrowser Client="it", Device="it", DeviceId="it-' + user + '", Version="1"')
    with urllib.request.urlopen(req, timeout=60) as r:
        return json.loads(r.read())["AccessToken"]


def make_media(root):
    """Test videos: (relative path, width, height, audio language, nfo xml or None)."""
    films = [
        ("movies/Alpha (2020)/Alpha (2020).mkv", 1920, 800, "eng", "<movie><title>Alpha</title><year>2020</year><mpaa>PG</mpaa></movie>"),
        ("movies/Bravo (2019)/Bravo (2019).mkv", 1280, 720, "fre", "<movie><title>Bravo</title><year>2019</year><mpaa>R</mpaa></movie>"),
        ("movies/Charlie (2018)/Charlie (2018).mkv", 640, 480, "eng", "<movie><title>Charlie</title><year>2018</year><mpaa>G</mpaa><tag>scary</tag></movie>"),
        ("movies/Delta (2017)/Delta (2017).mkv", 1920, 1080, "eng", "<movie><title>Delta</title><year>2017</year></movie>"),
        ("movies/Echo (2016)/Echo (2016).mkv", 1280, 720, "eng", f"<movie><title>Echo</title><year>2016</year><mpaa>G</mpaa><tag>kids</tag></movie>"),
        ("movies/Foxtrot (2015)/Foxtrot (2015).mkv", 1280, 720, "eng", f"<movie><title>{XSS.replace('<', '&lt;').replace('>', '&gt;')}</title><year>2015</year><mpaa>G</mpaa></movie>"),
        ("movies/Golf (2014)/Golf (2014).mkv", 1280, 720, "eng", "<movie><title>Golf</title><year>2014</year><mpaa>G</mpaa></movie>"),
        ("grown/Hotel (2013)/Hotel (2013).mkv", 1920, 1080, "eng", "<movie><title>Hotel</title><year>2013</year><mpaa>G</mpaa></movie>"),
        ("tv/Show/Season 01/Show S01E01.mkv", 1280, 720, "eng", None),
        ("tv/Show/Season 01/Show S01E02.mkv", 1280, 720, "eng", None),
        ("tv/Show/Specials/Show S00E01.mkv", 1280, 720, "eng", None),
    ]
    for rel, w, h, lang, nfo in films:
        path = os.path.join(root, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        if nfo:
            with open(os.path.join(os.path.dirname(path), "movie.nfo"), "w", encoding="utf-8") as f:
                f.write(nfo)
    with open(os.path.join(root, "tv/Show/tvshow.nfo"), "w", encoding="utf-8") as f:
        f.write("<tvshow><title>Show</title><mpaa>G</mpaa></tvshow>")
    # One ffmpeg container makes every file.
    cmds = " && ".join(
        f"{FFMPEG} -loglevel error -f lavfi -i testsrc=size={w}x{h}:rate=5 -f lavfi -i sine=frequency=440 -t 2 "
        f"-map 0:v -map 1:a -c:v libx264 -preset ultrafast -c:a aac -metadata:s:a:0 language={lang} '/media/{rel}'"
        for rel, w, h, lang, _ in films)
    subprocess.run(["docker", "run", "--rm", "--user", f"{os.getuid()}:{os.getgid()}", "-v", f"{root}:/media",
                    "--entrypoint", "sh", IMAGE, "-c", cmds], check=True)


def wait_json():
    for _ in range(150):
        try:
            with urllib.request.urlopen(BASE + "/System/Info/Public", timeout=5) as r:
                if b'"Version"' in r.read():
                    return
        except (urllib.error.URLError, ConnectionError, TimeoutError):
            pass
        time.sleep(2)
    raise SystemExit("server did not start")


def wait_scan(token):
    # Let the library scan start, then wait for it to finish.
    time.sleep(5)
    for _ in range(120):
        _, tasks = http("GET", "/ScheduledTasks", token)
        scan = next(t for t in tasks if t["Key"] == "RefreshLibrary")
        if scan["State"] == "Idle":
            return
        time.sleep(2)
    raise SystemExit("library scan did not finish")


def items(token, **query):
    q = {"Recursive": "true", "Fields": "Path,Tags,OfficialRating"}
    q.update(query)
    _, r = http("GET", "/Items", token, query=q)
    return r["Items"]


def main():
    work = tempfile.mkdtemp(prefix="ctw-it-")
    media = os.path.join(work, "media")
    config = os.path.join(work, "config")
    os.makedirs(media)
    plugin_dir = os.path.join(config, "plugins", "CanTheyWatch_test")
    os.makedirs(plugin_dir)
    with zipfile.ZipFile(ZIP) as z:
        z.extractall(plugin_dir)
    if ALSO:
        with zipfile.ZipFile(ALSO) as z:
            z.extractall(os.path.join(config, "plugins", "Also_test"))
    try:
        make_media(media)
        subprocess.run(["docker", "run", "-d", "--name", NAME, "--user", f"{os.getuid()}:{os.getgid()}",
                        "-p", f"{PORT}:8096", "-v", f"{config}:/config", "-v", f"{media}:/media", IMAGE],
                       check=True, stdout=subprocess.DEVNULL)
        wait_json()
        http("POST", "/Startup/Configuration", body={"UICulture": "en-US", "MetadataCountryCode": "US", "PreferredMetadataLanguage": "en"})
        http("GET", "/Startup/User")
        http("POST", "/Startup/User", body={"Name": ADMIN, "Password": ADMIN_PW})
        http("POST", "/Startup/Complete")
        admin = login(ADMIN, ADMIN_PW)
        _, info = http("GET", "/System/Info", admin)
        print(f"{IMAGE} (server {info['Version']}), {os.path.basename(ZIP)}" + (f" + {os.path.basename(ALSO)}" if ALSO else ""))
        docs = http("GET", "/api-docs/openapi.json")
        check("API docs page loads", docs[0], 200)
        if ALSO:
            _, plugins = http("GET", "/Plugins", admin)
            check("Both plugins Active", sorted(p["Status"] for p in plugins if p["Name"] in ("Can They Watch", "Upgrade Preflight")), ["Active", "Active"])

        for name, ctype, path in (("Movies", "movies", "/media/movies"), ("TV", "tvshows", "/media/tv"), ("Grown-ups", "movies", "/media/grown")):
            http("POST", "/Library/VirtualFolders", admin,
                 body={"LibraryOptions": {"EnableRealtimeMonitor": False, "PathInfos": [{"Path": path}], "TypeOptions": OFFLINE}},
                 query={"name": name, "collectionType": ctype, "refreshLibrary": "false"})
        http("POST", "/Library/Refresh", admin)
        wait_scan(admin)

        by_name = {i["Name"]: i for i in items(admin, IncludeItemTypes="Movie")}
        series = items(admin, IncludeItemTypes="Series")[0]
        check("test films found", sorted(by_name), sorted(["Alpha", "Bravo", "Charlie", "Delta", "Echo", XSS, "Golf", "Hotel"]))

        # Users.
        _, ratings = http("GET", "/Localization/ParentalRatings", admin)
        pg = next(r for r in ratings if r["Name"] == "PG")
        pg_score = (pg.get("RatingScore") or {}).get("score", pg.get("Value"))
        _, folders = http("GET", "/Library/MediaFolders", admin)
        lib = {f["Name"]: f["Id"] for f in folders["Items"]}

        def make_user(name, **policy):
            _, u = http("POST", "/Users/New", admin, body={"Name": name, "Password": KID_PW})
            _, full = http("GET", f"/Users/{u['Id']}", admin)
            p = full["Policy"]
            p.update(policy)
            status, _ = http("POST", f"/Users/{u['Id']}/Policy", admin, body=p)
            assert status in (200, 204), f"policy for {name}: {status}"
            return u["Id"]

        kid = make_user("kid", MaxParentalRating=pg_score, BlockUnratedItems=["Movie"], BlockedTags=["scary"],
                        EnableAllFolders=False, EnabledFolders=[lib["Movies"], lib["TV"]])
        tagged = make_user("tagged", AllowedTags=["kids"])
        disabled = make_user("disabled", IsDisabled=True)
        # Kid prefers English audio.
        _, kidfull = http("GET", f"/Users/{kid}", admin)
        cfg = kidfull["Configuration"]
        cfg["AudioLanguagePreference"] = "eng"
        http("POST", f"/Users/{kid}/Configuration", admin, body=cfg)

        # Playlist: every film, then the series.
        order = ["Alpha", "Bravo", "Charlie", "Delta", "Echo", XSS, "Golf", "Hotel"]
        _, pl = http("POST", "/Playlists", admin, body={"Name": "Family night", "Ids": [by_name[n]["Id"] for n in order] + [series["Id"]], "UserId": None, "MediaType": "Video"})
        playlist = pl["Id"]

        # Golf: delete the file but keep the item (no rescan) -> Playable fails.
        os.remove(os.path.join(media, "movies/Golf (2014)/Golf (2014).mkv"))

        # ---- Auth matrix and input handling ----
        kid_token = login("kid", KID_PW)
        q = {"listId": playlist, "userId": kid}
        check("Lists as admin", http("GET", "/CanTheyWatch/Lists", admin)[0], 200)
        check("Lists anonymous", http("GET", "/CanTheyWatch/Lists")[0], 401)
        check("Lists as ordinary user", http("GET", "/CanTheyWatch/Lists", kid_token)[0], 403)
        check("Run as ordinary user", http("POST", "/CanTheyWatch/Report/Run", kid_token, query=q)[0], 403)
        check("Report anonymous", http("GET", "/CanTheyWatch/Report", query=q)[0], 401)
        # A token in the query string is accepted on 10.11 and refused on 12.x; either way the
        # plugin must behave exactly like Jellyfin's own admin endpoints.
        core = http("GET", "/System/Info", query={"api_key": admin})[0]
        check("Report via api_key matches /System/Info (" + str(core) + ")", http("GET", "/CanTheyWatch/Report", query={**q, "api_key": admin})[0], core)
        # Jellyfin's JSON settings drop null properties, so "no report yet" arrives as {}.
        check("Report before any run is empty", http("GET", "/CanTheyWatch/Report", admin, query=q)[1].get("Report"), None)
        check("junk listId", http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": "../../etc/passwd", "userId": kid})[0], 400)
        check("missing userId", http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": playlist})[0], 400)
        check("unknown list", http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": "0123456789abcdef0123456789abcdef", "userId": kid})[0], 404)
        check("film is not a list", http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": by_name["Alpha"]["Id"], "userId": kid})[0], 404)
        check("unknown user", http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": playlist, "userId": "0123456789abcdef0123456789abcdef"})[0], 404)
        _, lists = http("GET", "/CanTheyWatch/Lists", admin)
        check("lists offered", sorted(l["Kind"] + ":" + l["Name"] for l in lists), ["Playlist:Family night", "Series:Show"])

        # ---- The kid's report ----
        status, rep = http("POST", "/CanTheyWatch/Report/Run", admin, query=q)
        check("run for kid", status, 200)
        rows = {i["Name"].split(" (")[0]: i for i in rep["Items"]}
        check("verdict", rep["Verdict"], "NotReady")
        # Jellyfin expands a series into its episodes when it is added to a playlist, special
        # included, so the playlist really holds 11 entries and all are checked.
        check("item count (8 films + 3 episodes the playlist holds)", len(rep["Items"]), 11)
        check("Alpha visible", rows["Alpha"]["Visible"]["Status"], "Pass")
        check("Alpha widescreen counts as 1080p", rows["Alpha"]["Quality"]["Detail"], "1080p (1920x800)")
        check("Alpha English audio", rows["Alpha"]["Language"]["Status"], "Pass")
        check("Bravo hidden by rating", rows["Bravo"]["Visible"]["Detail"], "Rated R, above this user's maximum rating.")
        check("Bravo no English audio", rows["Bravo"]["Language"]["Status"], "Fail")
        check("Charlie hidden by blocked tag", rows["Charlie"]["Visible"]["Detail"], "It has the tag \"scary\", which is blocked for this user.")
        check("Delta hidden as unrated", rows["Delta"]["Visible"]["Detail"], "It has no age rating, and this user is set to block unrated items.")
        check("Echo visible", rows["Echo"]["Visible"]["Status"], "Pass")
        check("XSS title comes back as plain text", XSS in rows, True)
        check("Golf file missing", rows["Golf"]["Playable"]["Detail"], "The file is missing from disk.")
        check("Hotel hidden by library access", rows["Hotel"]["Visible"]["Detail"], "It is in the library \"Grown-ups\", which this user cannot open.")
        check("episodes in order", [i["Name"] for i in rep["Items"][-2:]], ["Show S01E01 Show S01E01", "Show S01E02 Show S01E02"])
        check("saved report matches", http("GET", "/CanTheyWatch/Report", admin, query=q)[1]["Report"]["GeneratedUtc"], rep["GeneratedUtc"])

        # ---- Allowed-tag user ----
        _, rep2 = http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": playlist, "userId": tagged})
        rows2 = {i["Name"].split(" (")[0]: i for i in rep2["Items"]}
        check("allowed tag: Echo visible", rows2["Echo"]["Visible"]["Status"], "Pass")
        check("allowed tag: Golf hidden", rows2["Golf"]["Visible"]["Detail"], "This user only sees items tagged \"kids\", and this item has none of those tags.")

        # ---- Disabled user ----
        _, rep3 = http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": playlist, "userId": disabled})
        check("disabled account summary", rep3["Summary"], "Not ready: this account cannot sign in.")

        # ---- Series as the list, with a minimum resolution ----
        _, plugin_cfg = http("GET", "/Plugins/b4acbdd8-6131-412e-b185-c3453cd40d8c/Configuration", admin)
        plugin_cfg["MinimumHeight"] = 1080
        plugin_cfg["SavedChecks"] = [{"ListId": series["Id"], "UserId": kid}]
        check("save settings", http("POST", "/Plugins/b4acbdd8-6131-412e-b185-c3453cd40d8c/Configuration", admin, body=plugin_cfg)[0] in (200, 204), True)
        _, rep4 = http("POST", "/CanTheyWatch/Report/Run", admin, query={"listId": series["Id"], "userId": kid})
        check("series: 720p fails a 1080p minimum", rep4["Items"][0]["Quality"]["Detail"], "720p, below the minimum of 1080p.")
        check("series: specials note", "Specials (season 0) are left out." in rep4["Notes"], True)
        check("series: special left out", [i["Name"] for i in rep4["Items"]], ["Show S01E01 Show S01E01", "Show S01E02 Show S01E02"])

        # ---- Scheduled task ----
        _, tasks = http("GET", "/ScheduledTasks", admin)
        task = next(t for t in tasks if t["Key"] == "CanTheyWatchRecheck")
        check("weekly trigger", task["Triggers"][0]["Type"], "WeeklyTrigger")
        before = rep4["GeneratedUtc"]
        time.sleep(1)
        http("POST", f"/ScheduledTasks/Running/{task['Id']}", admin)
        result = None
        for _ in range(60):
            _, t = http("GET", f"/ScheduledTasks/{task['Id']}", admin)
            if t["State"] == "Idle" and t.get("LastExecutionResult"):
                result = t["LastExecutionResult"]["Status"]
                break
            time.sleep(1)
        check("scheduled task", result, "Completed")
        after = http("GET", "/CanTheyWatch/Report", admin, query={"listId": series["Id"], "userId": kid})[1]["Report"]["GeneratedUtc"]
        check("task rebuilt the saved pair", after != before, True)

        # ---- Page, plugin state, log ----
        check("dashboard page", http("GET", "/web/ConfigurationPage", query={"name": "Can They Watch"})[0], 200)
        _, plugins = http("GET", "/Plugins", admin)
        check("plugin status", next((p["Status"] for p in plugins if p["Name"] == "Can They Watch"), "missing"), "Active")
        logs = subprocess.run(["docker", "logs", NAME], capture_output=True, text=True).stdout + \
            subprocess.run(["docker", "logs", NAME], capture_output=True, text=True).stderr
        bad = [l for l in logs.splitlines() if "CanTheyWatch" in l and any(k in l for k in ("TypeLoad", "MissingMethod", "Could not load", "Exception"))]
        check("plugin errors in log", bad, [])
        leaked = [l for l in logs.splitlines() if "Can They Watch:" in l and any(n in l for n in ("kid", "Alpha", "Bravo", "/media/"))]
        check("names or paths in Information logs", leaked, [])

        with open(ZIP + ".report.json", "w", encoding="utf-8") as f:
            json.dump(rep, f, indent=2)
    finally:
        if os.environ.get("KEEP") == "1":
            print(f"KEEP=1: server left running at {BASE} (user {ADMIN}); remove with: docker rm -f {NAME}")
        else:
            subprocess.run(["docker", "rm", "-f", NAME], capture_output=True)
            shutil.rmtree(work, ignore_errors=True)
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
