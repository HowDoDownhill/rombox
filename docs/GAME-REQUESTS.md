# Game requests (trial, 2026-12-18)

Players ask for games the library doesn't have. RomBox sends the request to **GG Requestz**, a
request server with its own accounts and approvals. An approved request goes from GG Requestz to
**ROMarr**, which searches Prowlarr, downloads with qBittorrent or SABnzbd, and imports the game.
RomBox never talks to ROMarr: ROMarr's key gives full control of it.

## In RomBox

- **Nothing to type.** With a RomM library, RomBox finds the request server and signs in by
  itself. See "Setting itself up" below.
- **Settings > Game Requests:** the request server's address and the player's account on it. All
  three boxes can stay empty. Anything typed is saved in `config.cfg` under `[Requests]` and is
  used as typed.
- **Request a Game** (start menu, Library group) shows once RomBox has an address and a login,
  typed or found. It opens a full-screen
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
- Only consoles RomBox can play are offered. A console counts when the emulator map names an
  emulator for it that installs on this computer (and, for RetroArch, has a core for it). The
  request box lists only those consoles. A game with none of them still shows in Search, dimmed
  and tagged "Can't play yet", and its page says RomBox can't play it on any of its consoles yet,
  with no Request button. Popular and New Releases leave such games out.
- The request server names consoles the way IGDB does. `scripts/backends/RequestConsoles.cs` turns
  those names into RomM slugs, for every console in the emulator map, and holds the name each
  console is sent under. "Nintendo 3DS" and "New Nintendo 3DS" both count as RomBox's
  `new-nintendo-3ds`. "TurboGrafx-16/PC Engine" is sent as "TurboGrafx-16", the name ROMarr knows.
  The consoles RetroArch gained later (Famicom Disk System, PC Engine CD, SuperGrafx, Neo Geo CD,
  CD-i, Amiga CD32, Odyssey 2, Videopac G7400, MS-DOS and the home computers) are sent under
  IGDB's own name for each. Commodore 128 games come from IGDB as "Commodore C64/128/MAX" and are
  requested as Commodore 64 games.
- Status badges: green for "In your library" and "Added to the library", yellow for "Waiting for
  approval", indigo for "Approved, being found", red for "Turned down", grey for "Cancelled". A
  game shows "In your library" when the library has a game with the same IGDB id, or when the
  request server lists it from RomM.
- Controller: the D-pad moves, A picks, B steps back a page and then closes, LB and RB step
  through the sidebar's pages, Y opens or clears the search, X deletes a letter while searching.
- Code: `scripts/backends/GameRequestsClient.cs`, `scripts/ui/GameRequestPanel.cs` and the screens
  in `scripts/ui/requests/`.

### Setting itself up

Both steps apply to a library that comes from RomM. A local library uses what is typed in Settings.

**The address.** When the Request Server box is empty, RomBox asks the RomM server:

```
GET <RomM address>/.well-known/rombox.json
```

The server admin puts this file beside RomM, served at exactly that path:

```json
{"requests_url": "https://romm-requests.example.com"}
```

- `requests_url` is the request server's full address, starting with `http://` or `https://`.
- RomBox asks when the main screen opens, when the start menu opens and when Settings > Game
  Requests opens. An answer is kept until RomBox closes and is never written to `config.cfg`.
- A typed address always wins, and RomBox then skips the question.
- When the file is missing, is something other than that JSON, or the server can't be reached,
  game requests stay "Not set up" and Request a Game stays hidden. RomBox asks again the next time
  one of those screens opens, at most once every 30 seconds. A RomM server answers an unknown path
  with its own web page; RomBox reads that as "no file".
- With Caddy in front of RomM, one way to serve it:

  ```
  romm.example.com {
      handle /.well-known/rombox.json {
          header Content-Type application/json
          respond `{"requests_url": "https://romm-requests.example.com"}`
      }
      handle {
          reverse_proxy romm:8080
      }
  }
  ```

**The login.** When the Username and Password boxes are both empty, RomBox signs in to the request
server with the RomM username and password it already has (`[RomM] Username` and `Password`). This
needs the request server to hold the same accounts as RomM.

- A typed username or password always wins. With either box filled in, RomBox uses the two boxes
  as typed.
- RomBox's RomM sign-in always stores a username and password next to the API key. A `config.cfg`
  holding only an API key has no password to offer, so the player types a login in Settings.
- When the request server turns the RomM login down, the message asks the player to type their
  request account in Settings.

Code: `GameRequestsClient.DiscoverAsync`, `HostFor`, `LoginFor` and `IsConfigured`.

### What the client reads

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

### Keeping the server to RomBox's consoles

RomBox only offers its own consoles, but GG Requestz's website lets anyone request any console,
and ROMarr downloads whatever it is sent:

- GG Requestz has no console list. A request's `platforms` is stored as sent. The only gate is
  approval: with `request.auto_approve` off (and no user holding the auto-approve permission), an
  admin approves each request before it reaches ROMarr.
- ROMarr's webhook (`/api/v1/webhook/ggrequestz`) takes the first console in `data.platforms`. A
  name it doesn't know is recorded as a failed request. Any console it knows is searched and
  downloaded, and its folder is created if missing. ROMarr has no setting to accept only some
  consoles.
- ROMarr files both "Nintendo 3DS" and "New Nintendo 3DS" under `3ds`. A RomM library that keeps
  3DS games in `new-nintendo-3ds` needs ROMarr's platform folder override `3ds = new-nintendo-3ds`
  (Settings, Media Management, the Advanced section).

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
