# Putting the Social Splat gateway on Railway

The mobile viewer does not need this server to log in — it goes straight to Linden Lab.
The gateway adds three things: a login token, a texture proxy so phones fetch small images
instead of full-size ones, and the "who is online" bookkeeping the web HUD reads.

**The policy stays intact.** Second Life usernames and passwords never touch this server.
The phone sends them to Linden Lab directly, and this service only ever sees a device id
and an avatar name.

---

## 1. Put the repo on GitHub

Railway deploys from a repository. The viewer repo is already public:

```
https://github.com/ilabet/splat-viewer
```

The files Railway needs are at its root:

| File | What it does |
|---|---|
| `Dockerfile` | builds `api/Server.csproj` on .NET 8 and runs it |
| `.dockerignore` | keeps `client/`, `bin/`, `obj/` and the APKs out of the image |
| `railway.json` | tells Railway to use the Dockerfile and to health-check `/health` |

Commit and push those three if they are not on the branch you deploy:

```sh
git add Dockerfile .dockerignore railway.json
git commit -m "Package the gateway for Railway"
git push origin main
```

## 2. Create the service

1. Go to <https://railway.app/new> and choose **Deploy from GitHub repo**.
2. Pick `ilabet/splat-viewer`. Railway reads `railway.json` and starts a Docker build.
3. Open the service → **Settings → Networking → Generate Domain**.
   You get something like `social-splat-viewer.up.railway.app`.

## 3. Tell it about the grid (optional)

Under **Variables**, these are read from the `SecondLife` section:

| Variable | Default | Meaning |
|---|---|---|
| `SecondLife__ViewerChannel` | `Social Splat Viewer Gateway` | the channel reported to the grid |
| `SecondLife__ViewerVersion` | `v1.0.0.0 (splat-viewer)` | must change every release (Policy 1.b) |
| `SecondLife__ViewerId` | `splatviewer-gw-0001` | a unique viewer identifier per release |
| `SecondLife__LoginUri` | `https://login.agni.lindenlab.com/cgi-bin/login.cgi` | the main grid |
| `SecondLife__TokenTtl` | `00:30:00` | how long a login token lives |

Note the double underscore: ASP.NET Core maps `Section__Key` onto `Section:Key`.

`PORT` is set by Railway itself and the app reads it; you do not need to set it.

## 4. Check it

```sh
curl https://YOUR-DOMAIN/health
curl -X POST "https://YOUR-DOMAIN/login/ticket?grid=agni" -H "X-Device: test123"
curl https://YOUR-DOMAIN/tex/formats
```

- `/health` → `{"ok":true,...}`
- `/login/ticket` → `{"token":"...","token_type":"agni","login_uri":"https://login.agni..."}`
- `/tex/formats` → the texture formats the proxy will return

All three were confirmed working locally before this was written.

## 5. Point the phone at it

The login screen has a **GATEWAY** field under the beta-grid switch. Type your Railway
domain there (with `https://`) and it is saved on the device — no rebuild needed. Leave it
empty and the app logs in to Linden Lab directly.

The default baked into the app is `https://social-splat-viewer.up.railway.app`; if your
Railway domain differs, just type yours into the field once.

## What the phone uses it for

| Endpoint | Used by |
|---|---|
| `POST /login/ticket` | login (a token for the grid's own login request) |
| `POST /login/open` | records the avatar as online for the web HUD |
| `POST /session/{id}/beat` | keeps that record alive |
| `GET /tex?url=…&w=512` | textures, downscaled to the width the LOD ring asks for |
| `GET /tex/asset/{id}?w=N` | the same, by Second Life asset id |
| `GET /viewer` | what this build reports to the grid |

## Free-tier note

Railway's free allowance sleeps an idle service. A sleeping gateway just means the phone
falls back to a direct login after one second, and textures load unbidden — nothing breaks.
If you want it always awake, add a monitor that hits `/health` every five minutes, or move
to a paid plan.

## Sizing

The image is small (the .NET 8 runtime plus ImageSharp). 512 MB of memory is enough;
the texture proxy is the only part that uses real memory, and it caches per request.
