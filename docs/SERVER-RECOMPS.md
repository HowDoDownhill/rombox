# Recomps from your own server

A RomM server can offer recomps to its signed-in users. GillCube asks for them by itself: there is nothing to set up in the app. It adds them to its public list.

GillCube shows recomps only while it is signed in to a server that offers them (`ServerRecomps.AreOffered`). Everyone else, and anyone with a local library, sees no trace of them: no badges, menu entries, settings or messages. The last list read counts, so they stay while the server is offline. A recomp already installed keeps its files and saves, and shows again once the player is back on a server that offers recomps.

## What GillCube reads

`<RomM address>/rombox-recomps/recomps.json`, once an hour, with the RomM login it already has. The file holds:

- `apps`: list entries in the form of the public list. Each takes the place of the public entry with the same id.
- `recomps` and `families`: setup in the form of `web/recomps/recipes` and `web/recomps/families`.

A file's `url` in `apps` is relative to `/rombox-recomps/`, such as `files/<id>/<name>.zip`. GillCube sends its login to the RomM address alone, and it checks every file against the list's SHA-256 before it unpacks it. A server without this folder offers no recomps of its own.

## Writing the folder

`python -I tools/recomps/server_list.py --source DIR --out DIR` builds it from one folder per recomp. The script's own text says what each folder holds. It refuses a file without a clean virus check on record.

## Serving it

The web server in front of RomM has to serve the folder and refuse everyone who isn't signed in. With Caddy, inside RomM's site:

```
handle_path /rombox-recomps/* {
	forward_auth romm:8080 {
		uri /api/platforms
	}
	root * /data/sites/rombox-recomps
	header Cache-Control "private, no-cache"
	file_server
}
```

Caddy asks RomM about each request with the login that came with it, and serves the file when RomM accepts it. Check it without a login: `curl -i https://<RomM address>/rombox-recomps/recomps.json` has to answer 401.
