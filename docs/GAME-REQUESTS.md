# Game requests (trial, 2026-12-18)

Players ask for games the library doesn't have. RomBox sends the request to **GG Requestz**, a
request server with its own accounts and approvals. An approved request goes from GG Requestz to
**ROMarr**, which searches Prowlarr, downloads with qBittorrent or SABnzbd, and imports the game.
RomBox never talks to ROMarr: ROMarr's key gives full control of it.

## In RomBox

- **Settings > Game Requests:** the request server's address and the player's own account on it.
  Saved in `config.cfg` under `[Requests]`.
- **Request a Game** (start menu, Library group) shows once a server is set. It opens a full-screen
  panel laid out like the Overseerr and Jellyseerr request apps, with a sidebar of three pages:
  - **Discover:** a search bar over rows of covers. "Your Requests", "Popular", "New Releases" and
    "Recently Added to the Library". A row with nothing in it is left out.
  - **Search:** an on-screen keyboard beside a wall of covers that fills in as you type. A keyboard
    types straight in from Discover or Search; a controller uses the on-screen keys.
  - **My Requests:** one wide card per request: the game's artwork as a banner, its cover, title,
    console, the date it was asked for, and a coloured status pill. Filters along the top: All,
    Waiting, Approved, Added, Turned Down.
- Picking a cover opens the game's page: its artwork blurred across the background, the cover, title,
  year, consoles, genres, a summary, a box of facts and a **Request** button. Request asks which
  console, then sends it. A game in the library, or one already waiting or approved, has no
  Request button. A request that was turned down or cancelled can be sent again.
- Status badges: green for "In your library" and "Added to the library", yellow for "Waiting for
  approval", indigo for "Approved, being found", red for "Turned down", grey for "Cancelled". A
  game shows "In your library" when the library has a game with the same IGDB id, or when the
  request server lists it from RomM.
- Controller: the D-pad moves, A picks, B steps back a page and then closes, LB and RB step
  through the sidebar's pages, Y opens or clears the search, X deletes a letter while searching.
- Code: `scripts/backends/GameRequestsClient.cs`, `scripts/ui/GameRequestPanel.cs` and the screens
  in `scripts/ui/requests/`.

The client signs in with `POST /api/auth/basic/login` and sends the `basic_auth_session` cookie
itself. It reads:

| Endpoint | Used for |
| --- | --- |
| `GET /api/search?q=&per_page=` | Search, and finding a request's game by its name |
| `GET /api/games/popular?limit=` | Discover: Popular |
| `GET /api/games/recent?limit=` | Discover: New Releases (games released most recently) |
| `GET /api/romm/recent?limit=` | Discover: Recently Added to the Library |
| `GET /api/games/{igdb id}` | A game's page: screenshots and who made it |
| `GET /api/request?limit=` | Your Requests and My Requests |
| `POST /api/request` | Sending a request. A 409 means someone already asked for that game. |
| `GET /api/images/proxy?url=` | Covers and screenshots. IGDB pictures go through it. |

Games carry `cover_url`, `summary`, `genres`, `platforms`, `release_date` and `rating`. Only the
single-game endpoint adds `screenshots`, `companies` and `game_modes`. The request list has no
IGDB id or cover, so RomBox finds each requested game by searching its exact name, three at a time.
A request sent from RomBox includes the game's details in `game_data`, which fills the server's
own game list.

Pictures are kept in `assets/requests/` (at most 600 files, the oldest go first). Pictures on any
site other than the request server and IGDB are skipped. A Recently Added game whose cover lives
on another site shows the cover RomBox already has for it, when the library comes from RomM.

GG Requestz has no list of upcoming games, so there is no "Coming Soon" row.

For screenshots: `--ui-capture-view=requests`, `my-requests`, `requests-search`, `requests-detail`
and `requests-platform`, with `--ui-capture-query=<words>` for the search. `--ui-capture-presses=
ui_down,ui_accept` presses input actions after the view opens and logs where focus went.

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
