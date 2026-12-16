# Song Share for Jellyfin

Adds **Copy song link** to the three-dots menu of a song in Jellyfin's web interface. The link opens a small page with the cover, the title and a player. Whoever opens it needs no account.

Jellyfin's own "Copy Stream URL" puts your access token in the link, which is a key to your whole account. A Song Share link holds a random code that opens one song and then expires.

For Jellyfin 12.4. It runs inside Jellyfin: no extra container, and no file of Jellyfin's web interface is changed.

## What a link can and cannot do

- The code is 256 random bits. The server keeps only its SHA-256 hash, in `<data>/songshare/shares.json`, readable only by the server's user.
- It works for one hour. An administrator can set 1 minute to 7 days under Dashboard > Plugins > Song Share, and cancel every active link there.
- It opens the page, the audio file and the cover of that one song. The page shows no item id, file path or user.
- Only a signed-in user with download permission can make one, for a song they can see. Both are checked again on every request, so a link dies when its maker loses the permission, the library or the account. 50 active links per user.
- It answers only private and Tailscale addresses, also when a proxy reports a public visitor. A setting turns this off. A home network with public IPv6 addresses (2xxx:) counts as public, so reach Jellyfin over IPv4 or Tailscale there.
- Every wrong, expired or cancelled code gets the same empty 404.

## Limits

- Anyone on the network who has the link can open it, and save the song, until it expires.
- The code is part of the address, so a reverse proxy's access log shows it.
- Telegram, Discord and similar services build previews from their own servers. They cannot reach a private address, so a link shows there as plain text.
- The button is in the web interface and the apps that wrap it, not in separate music apps such as Finamp.
- Songs play as they are, without conversion: MP3, FLAC, AAC, Ogg Vorbis, Opus and WAV. Others, such as Apple Lossless, are refused when the link is made.
- Not this plugin's doing, but worth knowing: Jellyfin 12.4 itself serves `/Audio/<item id>/stream` without a sign-in to anyone who knows a song's item id.

## Install

```sh
tools/dn publish src/Jellyfin.Plugin.SongShare -c Release -o /src/dist
```

Copy `dist/Jellyfin.Plugin.SongShare.dll` to `plugins/SongShare/` in Jellyfin's config folder, owned by the user Jellyfin runs as, and restart Jellyfin. To remove it, delete that folder and restart.

## Develop

Needs Docker and Python 3 only; `tools/dn` runs dotnet in a container.

```sh
tools/dn test tests/Jellyfin.Plugin.SongShare.Tests   # unit tests
tools/testserver up                                   # throwaway Jellyfin on 127.0.0.1:18096
python3 tools/e2e.py                                  # tries the links, and tries to misuse them
tools/testserver down
```

## License

GPL-3.0, like Jellyfin.
