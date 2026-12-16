"""End-to-end checks against tools/testserver, as a guest with nothing but a link. Standard library only."""
import json, pathlib, sys, time
from testserver_setup import ENV, call, login

failed = 0


def check(name, good, seen=""):
    global failed
    failed += not good
    print("ok  " if good else "FAIL", name, "" if good else seen)


def api(method, path, body=None, token=None, headers=None):
    status, head, raw = call(method, path, body, token, headers)
    return status, head, (json.loads(raw) if raw and "json" in (head.get("Content-Type") or "") else raw)


admin, admin_id = login("admin", ENV["ADMIN_PW"])
friend, friend_id = login("friend", ENV["USER_PW"])
songs = {s["Name"]: s["Id"] for s in api("GET", "/Items?recursive=true&includeItemTypes=Audio", token=admin)[2]["Items"]}
mp3, flac, alac = songs["Clair de <b>Lune</b>"], songs["Second Song"], songs["Lossless Apple"]
album = api("GET", "/Items?recursive=true&includeItemTypes=MusicAlbum", token=admin)[2]["Items"][0]["Id"]
make = lambda item, token: api("POST", f"/SongShare/Shares/{item}", token=token)
parts = lambda made: ("/" + made["Path"], "/SongShare/m/" + made["Path"].split("/")[2])

# making links
check("no sign-in, no link", make(mp3, None)[0] == 401)
check("an album is not a song", make(album, admin)[0] == 404)
check("Apple Lossless is refused", make(alac, admin)[0] == 415, make(alac, admin))
check("unknown song", make("0" * 31 + "1", admin)[0] == 404)
check("an API key cannot share", (api("POST", "/Auth/Keys?app=e2e", token=admin)[0] < 300) and make(
    mp3, api("GET", "/Auth/Keys", token=admin)[2]["Items"][0]["AccessToken"])[0] == 403)
status, _, made = make(mp3, friend)
check("a user makes a link", status == 200 and made["Minutes"] == 60, made)
page, media = parts(made)
check("the link holds no access token", friend not in json.dumps(made) and "api_key" not in page.lower())

# opening them without signing in
status, head, body = call("GET", page)
text = body.decode()
check("the page opens", status == 200 and "Clair de &lt;b&gt;Lune&lt;/b&gt;" in text, text[:300])
check("the page has no script and a strict policy", "<script" not in text and "default-src 'none'" in head["Content-Security-Policy"])
check("the page repeats its rules for proxies that replace headers", 'http-equiv="Content-Security-Policy" content="default-src' in text and 'name="referrer" content="no-referrer"' in text)
check("no caching, no referrer, no indexing", (head["Cache-Control"], head["Referrer-Policy"], head["X-Robots-Tag"]) == ("no-store", "no-referrer", "noindex, nofollow"), dict(head))
check("no ids, paths or tokens on the page", not any(s in text for s in (mp3, friend_id, friend, "/media/Artist")))
status, head, body = call("GET", media + "/audio")
check("the song plays", status == 200 and head["Content-Type"] == "audio/mpeg" and len(body) > 50_000)
status, head, part = call("GET", media + "/audio", headers={"Range": "bytes=100-199"})
check("seeking works", status == 206 and part == body[100:200])
check("the cover shows", call("GET", media + "/cover")[1]["Content-Type"] == "image/jpeg")
flac_media = parts(make(flac, friend)[2])[1]
check("FLAC plays", call("GET", flac_media + "/audio")[1]["Content-Type"] == "audio/flac")

# what a link must not open
code = media.rsplit("/", 1)[1]
# Jellyfin itself serves /Audio/<item id>/stream to anyone who knows the id, so links must never show one (checked above).
for path in ("/Items", "/Users", f"/Items/{mp3}/Download", "/System/Info"):
    for how in ({"headers": {"X-Emby-Token": code}}, {}):
        got = call("GET", path + ("" if how else f"?api_key={code}"), **how)[0]
        check(f"the code is no key to {path} ({'header' if how else 'query'})", got in (401, 403), got)
nothing = [call("GET", p) for p in (f"/SongShare/m/{'A' * 43}/audio", f"/SongShare/s/{'A' * 43}/x", "/SongShare/m/..%2f..%2fetc/audio", f"/SongShare/m/{code[:-1]}/audio", "/SongShare/s/%20/x", "/SongShare/m/%20/audio")]
check("wrong codes: one empty 404", all(s == 404 and b == b"" for s, _, b in nothing), [(s, b) for s, _, b in nothing])
for header in ("X-Forwarded-For", "CF-Connecting-IP", "X-Real-IP"):
    got = call("GET", page, headers={header: "8.8.8.8"})[0]
    check(f"a public visitor by {header} is refused", got == 404, got)
check("a tailnet visitor is not", call("GET", page, headers={"X-Forwarded-For": "100.64.0.9"})[0] == 200)
check("a user cannot count or cancel everyone's", api("GET", "/SongShare/Admin/Count", token=friend)[0] == 403 and api("DELETE", "/SongShare/Admin/Shares", token=friend)[0] == 403)

song_file = pathlib.Path(__file__).resolve().parent.parent / ".testserver/media/Artist/Album/1.mp3"
song_file.rename(song_file.with_suffix(".away"))
status, _, body = call("GET", media + "/audio")
song_file.with_suffix(".away").rename(song_file)
check("a missing file is the same empty 404", status == 404 and body == b"", (status, body))

# links die with permission, cancelling, the account, and time
alive = lambda m: call("GET", m + "/audio", headers={"Range": "bytes=0-9"})[0] == 206
policy = api("GET", f"/Users/{friend_id}", token=admin)[2]["Policy"]
def set_policy(**change):
    status = api("POST", f"/Users/{friend_id}/Policy", {**policy, **change}, admin)[0]
    assert status == 204, status
set_policy(EnableContentDownloading=False)
check("no download permission: link dead, no new links", not alive(media) and make(mp3, friend)[0] == 403)
set_policy(EnableAllFolders=False, EnabledFolders=[])
check("no access to the library: link dead", not alive(media))
set_policy(IsDisabled=True)
check("account disabled: link dead", not alive(media))
set_policy()
friend, _ = login("friend", ENV["USER_PW"])
check("permission back: link back", alive(media))
other = parts(make(mp3, admin)[2])[1]
check("cancelling mine leaves others", api("DELETE", "/SongShare/Shares", token=friend)[0] == 200 and not alive(media) and alive(other))
check("admin cancels all", api("DELETE", "/SongShare/Admin/Shares", token=admin)[0] == 200 and not alive(other))
plugin = next(p for p in api("GET", "/Plugins", token=admin)[2] if p["Name"] == "Song Share")["Id"]
config = api("GET", f"/Plugins/{plugin}/Configuration", token=admin)[2]
api("POST", f"/Plugins/{plugin}/Configuration", {**config, "LinkMinutes": 1}, admin)
short = parts(make(mp3, friend)[2])[1]
check("a one-minute link works now", alive(short))
time.sleep(61)
check("and is dead a minute later", not alive(short))
api("POST", f"/Plugins/{plugin}/Configuration", config, admin)

# Jellyfin's own page still works
status, head, body = call("GET", "/web/", headers={"Accept-Encoding": "gzip"})
check("the web interface gets the script", status == 200 and body.count(b"SongShare/client.js") == 1)
check("the script is served", b"Copy song link" in call("GET", "/SongShare/client.js")[2])
sys.exit(bool(failed))
