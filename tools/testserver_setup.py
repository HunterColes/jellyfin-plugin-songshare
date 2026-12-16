"""Finishes the test server's setup wizard: admin, a second user, one music library. Standard library only."""
import json, pathlib, time, urllib.error, urllib.request

BASE = "http://127.0.0.1:18096"
ROOT = pathlib.Path(__file__).resolve().parent.parent
ENV = dict(line.split("=", 1) for line in (ROOT / ".testserver/env").read_text().split())


def call(method, path, body=None, token=None, headers=None):
    """Returns (status, headers, bytes) and never raises on an HTTP error status."""
    auth = 'MediaBrowser Client="test", Device="test", DeviceId="test", Version="1"' + (f', Token="{token}"' if token else "")
    request = urllib.request.Request(BASE + path, method=method, data=None if body is None else json.dumps(body).encode(),
                                     headers={"Authorization": auth, "Content-Type": "application/json", **(headers or {})})
    try:
        with urllib.request.urlopen(request, timeout=30) as r:
            return r.status, r.headers, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.headers, e.read()


def login(name, password):
    status, _, body = call("POST", "/Users/AuthenticateByName", {"Username": name, "Pw": password})
    assert status == 200, (status, body[:200])
    data = json.loads(body)
    return data["AccessToken"], data["User"]["Id"]


def wait(check, what, seconds=120):
    end = time.time() + seconds
    while time.time() < end:
        try:
            if result := check():
                return result
        except OSError:
            pass
        time.sleep(1)
    raise SystemExit(f"timed out: {what}")


def ok(result):
    assert result[0] < 300, result
    return result


if __name__ == "__main__":
    wait(lambda: call("GET", "/Startup/Configuration")[0] == 200, "server start")
    wait(lambda: call("GET", "/Startup/User")[0] == 200, "first user")
    ok(call("POST", "/Startup/User", {"Name": "admin", "Password": ENV["ADMIN_PW"]}))
    ok(call("POST", "/Startup/Complete"))
    admin, _ = login("admin", ENV["ADMIN_PW"])
    ok(call("POST", "/Library/VirtualFolders?name=Music&collectionType=music&paths=/media&refreshLibrary=true", {"LibraryOptions": {}}, admin))
    ok(call("POST", "/Users/New", {"Name": "friend", "Password": ENV["USER_PW"]}, admin))
    titles = {"Clair de <b>Lune</b>", "Second Song", "Lossless Apple"}  # files appear first, their tags a little later
    names = lambda: {i["Name"] for i in json.loads(call("GET", "/Items?recursive=true&includeItemTypes=Audio", token=admin)[2])["Items"]}
    for _ in range(8):  # the first scan can start before the new library is in place and find nothing
        end = time.time() + 15
        while names() != titles and time.time() < end:
            time.sleep(1)
        if names() == titles:
            break
        ok(call("POST", "/Library/Refresh", token=admin))
    else:
        raise SystemExit("timed out: library scan")
    print("ready:", BASE)
