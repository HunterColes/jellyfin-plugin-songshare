<p align="center">
  <img src="docs/images/hero.png" alt="Song Share: send someone one song from your Jellyfin, not the keys to your account" width="860"/>
</p>

<p align="center">
  <b>A Jellyfin plugin that copies a link to one song.</b><br/>
  Your friend taps it and presses play. No account, no app, and an hour later the link is dead.
</p>

<p align="center">
  <a href="https://github.com/HunterColes/jellyfin-plugin-songshare/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/HunterColes/jellyfin-plugin-songshare?label=release"/></a>
  <a href="https://github.com/HunterColes/jellyfin-plugin-songshare/actions/workflows/tests.yml"><img alt="Tests" src="https://github.com/HunterColes/jellyfin-plugin-songshare/actions/workflows/tests.yml/badge.svg?branch=main"/></a>
  <img alt="Jellyfin 12.4" src="https://img.shields.io/badge/Jellyfin-12.4-00a4dc?logo=jellyfin&logoColor=white"/>
  <img alt="No extra container" src="https://img.shields.io/badge/extra%20containers-none-2ea44f"/>
  <a href="LICENSE"><img alt="GPL-3.0 licence" src="https://img.shields.io/badge/licence-GPL--3.0-blue"/></a>
</p>

<p align="center">
  <a href="#install">Install</a> ·
  <a href="#why">Why</a> ·
  <a href="#what-a-link-can-and-cannot-do">Security</a> ·
  <a href="#good-to-know">Good to know</a> ·
  <a href="#develop">Develop</a>
</p>

<table align="center">
  <tr>
    <td align="center"><b>1. Three dots, Copy song link</b></td>
    <td align="center"><b>2. Paste it to a friend, they press play</b></td>
  </tr>
  <tr>
    <td align="center"><img src="docs/images/menu.png" alt="Copy song link in a song's menu" width="270"/></td>
    <td align="center"><img src="docs/images/page.png" alt="The page a link opens, with the cover and a player" width="270"/></td>
  </tr>
</table>

## Why

Jellyfin has "Copy Stream URL", but that address has your access token in it. Paste it in a group chat and you have handed out a key to your whole account.

A Song Share link holds a random code instead. The code opens one song, then expires.

## Install

1. In Jellyfin, open **Dashboard > Plugins** and add a repository with this address:

   ```
   https://raw.githubusercontent.com/HunterColes/jellyfin-plugin-songshare/main/manifest.json
   ```

2. Install **Song Share** from the catalogue and restart Jellyfin.
3. Refresh the web page and open the three dots on any song.

By hand: unpack the zip from [the latest release](https://github.com/HunterColes/jellyfin-plugin-songshare/releases/latest) into `plugins/SongShare/` in Jellyfin's config folder and restart.

It needs Jellyfin 12.4. Nothing else: no second container, no other plugin, and no file of Jellyfin's web interface is changed.

## Settings

<p align="center"><img src="docs/images/settings.png" alt="The settings: how long links work, public addresses, and a button that cancels every link" width="640"/></p>

Links last an hour unless you set anything from 1 minute to 7 days. One button cancels every active link.

## What a link can and cannot do

- It opens the page, the audio file and the cover of **one song**. The page shows no item id, file path or user, and runs no script.
- The code is 256 random bits. The server keeps only its SHA-256 hash, in a file only Jellyfin's user can read.
- Only a signed-in user with download permission can make one, for a song they can see. Both are checked again on every request, so a link dies when its maker loses the permission, the library or the account. 50 active links per user.
- It answers only **private and Tailscale addresses**, also when a proxy reports a public visitor. A setting turns this off.
- Every wrong, expired or cancelled code gets the same empty 404.

Found a hole? Please report it through [a private security advisory](https://github.com/HunterColes/jellyfin-plugin-songshare/security/advisories/new).

## Good to know

- **No preview cards for private servers.** Telegram, Discord and similar services build previews on their own servers, which cannot reach your home network. The link shows as plain text, with the song's title at the end. Tapping it works.
- Anyone on the network who has the link can open it, and save the song, until it expires.
- The button is in the web interface and the apps that wrap it, not in separate music apps such as Finamp.
- Songs play as they are, without conversion: MP3, FLAC, AAC, Ogg Vorbis, Opus and WAV. Others, such as Apple Lossless, are refused when the link is made.
- The code is part of the address, so a reverse proxy's access log shows it.
- A home network with public IPv6 addresses (2xxx:) counts as public. Reach Jellyfin over IPv4 or Tailscale there.
- Not this plugin's doing, but worth knowing: Jellyfin 12.4 itself serves `/Audio/<item id>/stream` without a sign-in to anyone who knows a song's item id. Song Share never shows that id.

## How it was made

Claude, an AI, wrote most of this plugin, at the direction of [Hunter Coles](https://github.com/HunterColes), who runs it on his own server. Before the first release a separate AI review attacked it on a live test server; what it found was fixed or is listed above. The unit tests and the end-to-end checks, which also try to misuse links, are in this repository, so you can run them yourself.

## Develop

Needs Docker and Python 3 only; `tools/dn` runs dotnet in a container.

```sh
tools/dn test tests/Jellyfin.Plugin.SongShare.Tests   # unit tests
tools/testserver up                                   # throwaway Jellyfin on 127.0.0.1:18096
python3 tools/e2e.py                                  # tries the links, and tries to misuse them
tools/testserver down
tools/dn publish src/Jellyfin.Plugin.SongShare -c Release -o /src/dist   # build the plugin
```

Bug reports and ideas are welcome in [the issues](https://github.com/HunterColes/jellyfin-plugin-songshare/issues). The bands and covers in the pictures are made up.

## Licence

GPL-3.0, like Jellyfin. Not affiliated with the Jellyfin project.

<p align="center"><sub>By the maker of <a href="https://github.com/HunterColes/PokerPayout">Poker Payout</a>, a free Android app for home poker nights.</sub></p>
