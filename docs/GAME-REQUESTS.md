# Game requests (trial, 2026-12-18)

Players ask for games the library doesn't have. RomBox sends the request to **GG Requestz**, a
request server with its own accounts and approvals. An approved request goes from GG Requestz to
**ROMarr**, which searches Prowlarr, downloads with qBittorrent or SABnzbd, and imports the game.
RomBox never talks to ROMarr: ROMarr's key gives full control of it.

## In RomBox

- **Settings > Game Requests:** the request server's address and the player's own account on it.
  Saved in `config.cfg` under `[Requests]`.
- **Request a Game** (start menu, Library group) shows once a server is set: search by name, pick
  the console, send. A keyboard types into the search. A controller uses the letter grid.
- **My Requests** lists the player's requests and where each stands.
- Results say "In your library" when a game in the library has the same IGDB id.
- Code: `scripts/backends/GameRequestsClient.cs`, `scripts/ui/GameRequestPanel.cs`.

The client signs in with `POST /api/auth/basic/login` and sends the `basic_auth_session` cookie
itself. It searches with `GET /api/search`, requests with `POST /api/request`, and lists requests
with `GET /api/request`. A 409 means someone already asked for that game.

## The trial server

On the home server, `~/.docker/requests-test` (its own compose project, apart from the media stack):

| Service | Address | Notes |
| --- | --- | --- |
| GG Requestz | `http://192.168.1.12:12142` | Admin account `admin`; passwords in `.env` |
| ROMarr | `http://192.168.1.12:12141` | Imports into `/mnt/pool/romarr-test`, outside the RomM library |

- Ports are bound to the LAN address only.
- ROMarr uses Prowlarr (all its indexers), qBittorrent and SABnzbd, under the `romarr-test`
  category.
- GG Requestz reads RomM with a read-only token to mark games already owned, and sends approved
  requests to ROMarr's webhook.
- `NODE_ENV` is `staging`, because `production` marks the sign-in cookie Secure and browsers drop
  it on plain http. Set it back to `production` once the server is behind HTTPS.
- Sign-up is off. To add a player, turn it on (`system.registration_enabled` in
  `ggr_system_settings`), have them register, and turn it off again.
- Search needs IGDB keys (`IGDB_CLIENT_ID`, `IGDB_CLIENT_SECRET` in `.env`).

## Later

- Requests from outside the home network need GG Requestz behind HTTPS (a DNS record and a Caddy
  site).
- Games whose files were removed stay in RomM marked missing. RomBox could offer "Request again".
- Moving imports from the test folder into the RomM library.
