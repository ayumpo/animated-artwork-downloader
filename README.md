# Animated Artwork Downloader (with animated artist artwork)

> [!NOTE]
> This is a modified version of [m8tec/animated-artwork-downloader](https://github.com/m8tec/animated-artwork-downloader).
> All credit for the original tool and for the [Apple Music Animated Artworks](https://github.com/m8tec/apple-music-animated-artworks)
> API goes to [m8tec](https://github.com/m8tec). The original commit history is kept here.
> This version adds **animated artist artwork** (`artist.webp`) and a few encoding options.

Automated downloader for Apple Music animated artwork in your local music library.
The tool regularly scans your music folder and saves animated WebP images that music servers such as Navidrome can show:

- **Albums**: `cover.webp` (square) and/or `cover-tall.webp` (tall) in each album folder, using the
  [Apple Music Animated Artworks](https://github.com/m8tec/apple-music-animated-artworks) API.
- **Artists**: `artist.webp` in each artist folder, from the artist's motion artwork on Apple Music.

> [!IMPORTANT]
> Artwork is fetched from Apple Music's public web catalog, the same way the Apple Music website does it.
> This is unofficial: it can stop working if Apple changes its website, and it is meant for personal use with your own music library.

## Features
- Animated album covers (square and tall variants)
- Animated artist pictures (`artist.webp`), centre-cropped square
- MP4 to WebP conversion using ffmpeg
- Works with Navidrome (which serves animated WebP as-is)
- Configurable resolution, quality, frame rate and compression
- Periodic rescans, so new albums and artists are picked up automatically
- Remembers albums/artists without animated artwork so they aren't looked up on every scan

## Install on a Synology NAS (Container Manager)

Requirements: DSM 7.2+ with **Container Manager**, and an **Intel/AMD (x86-64)** Synology (most "+" models).
The artwork API image is only built for x86-64, so ARM-based models won't work.

1. **Create a folder.** In File Station, create `docker/animated-artwork-downloader`
   (full path usually `/volume1/docker/animated-artwork-downloader`).
2. **Find your music folder's path**, e.g. `/volume1/music`. Right-click the folder in File Station →
   *Properties* shows the location. The music should be organised as `Artist/Album/tracks`.
3. **Create the project.** Container Manager → *Project* → *Create*:
   - *Project name*: `animated-artwork`
   - *Path*: the folder from step 1
   - *Source*: **Create docker-compose.yml**, and paste this (change the music path on the marked line):

   ```yaml
   services:
     animated-artworks:
       container_name: apple-music-animated-artworks
       image: ghcr.io/m8tec/apple-music-animated-artworks:latest
       platform: linux/amd64
       volumes:
         - ./data:/app/data
       environment:
         ASPNETCORE_ENVIRONMENT: Production
         CACHE_FILE_PATH: /app/data/cache_database.json
       restart: always

     animated-artwork-downloader:
       container_name: animated-artwork-downloader
       image: ghcr.io/ayumpo/animated-artwork-downloader:latest
       depends_on:
         - animated-artworks
       environment:
         SyncConfig__LibraryPath: /music
         SyncConfig__ArtworkApiUrl: http://animated-artworks:8080
         SyncConfig__RescanIntervalMinutes: 1440
         SyncConfig__ArtistArtworkEnabled: "true"
       volumes:
         - /volume1/music:/music        # <-- change /volume1/music to YOUR music folder
         - ./data:/data
       restart: unless-stopped
   ```

4. Click *Next* and *Done*. Container Manager downloads the images and starts both containers.
5. **Watch it work.** Container Manager → *Container* → `animated-artwork-downloader` → *Log*.
   You'll see albums first (`Animated cover created at ...`), then artists
   (`Found motionArtistSquare1x1 for ...`, `Animated artist artwork created at .../artist.webp`).
6. **Navidrome**: run a library scan afterwards so it notices the new files.

The first run can take a while: converting one animation takes a minute or two on a typical NAS.
After that, only new albums and artists are processed, once a day.

Any setting from the table below can be added under `environment:` as `SyncConfig__<Name>: <value>`
(for example `SyncConfig__ArtistMaxSize: 480`).

## Getting Started (any Docker host)

```bash
git clone https://github.com/ayumpo/animated-artwork-downloader.git
cd animated-artwork-downloader

cp .env.example .env
nano .env  # set MUSIC_LIBRARY_PATH and anything else you want to change

docker compose up -d
docker compose logs -f
```

This starts two containers: the downloader and the [Apple Music Animated Artworks API](https://github.com/m8tec/apple-music-animated-artworks),
which the downloader uses for album artwork. The API is also reachable at `http://localhost:8080` for manual searches.

To build the image yourself instead of pulling it, add `build: { context: ., dockerfile: AnimatedArtworkDownloader/Dockerfile }`
to the `animated-artwork-downloader` service and run `docker compose up -d --build`.

## Configuration

| `.env` variable | Setting (`SyncConfig__...`) | Default | Description |
|---|---|---|---|
| `MUSIC_LIBRARY_PATH` | – | – | Path of your music folder on the host. |
| `RESCAN_INTERVAL_MINUTES` | `RescanIntervalMinutes` | `1440` | Minutes between library scans. `0` = scan once at start-up only. |
| `ARTWORK_VARIANTS` | `ArtworkVariants` | `Square` | Album artwork to download: `Square`, `Tall` or `Square,Tall`. |
| `MIN_VARIANT_RESOLUTION` | `MinVariantResolution` | `1000` | Album covers: smallest source resolution to download. Lower = smaller files. |
| `WEBP_QUALITY` | `WebpQuality` | `50` | WebP quality 0–100. Lower = smaller files. |
| `STRICT_ALBUM_MATCH` | `StrictAlbumMatch` | `true` | Reject a name match when the edition (Deluxe, Live, Remastered, Acoustic, ...) or the artist differs from your album. See *Precise album matching* below. |
| `MAX_FPS` | `MaxFps` | `0` | Frame-rate cap for album covers (`0` = keep the source rate, e.g. `30`). |
| `WEBP_COMPRESSION_LEVEL` | `WebpCompressionLevel` | `6` | libwebp effort 0–6. Lower = much faster encoding, slightly larger files. `4` is a good choice on slow NAS CPUs. |
| `OUTPUT_FILE_NAME` | `OutputFileName` | `cover.webp` | File name of the square album cover. Albums that already have it are skipped. |
| `TALL_OUTPUT_FILE_NAME` | `TallOutputFileName` | `cover-tall.webp` | File name of the tall album cover. |
| `ARTIST_ARTWORK_ENABLED` | `ArtistArtworkEnabled` | `true` | Download animated artist artwork (`artist.webp`). |
| `ARTIST_STOREFRONT` | `ArtistStorefront` | `us` | Apple Music country used for artist lookups. |
| `ARTIST_MAX_SIZE` | `ArtistMaxSize` | `720` | Artist animations are scaled down to at most this many pixels (`0` = no limit). |
| `ARTIST_MAX_FPS` | `ArtistMaxFps` | `30` | Frame-rate cap for artist animations (`0` = keep source). |
| `ARTIST_NEGATIVE_CACHE_DAYS` | `ArtistNegativeCacheDays` | `30` | Days before an artist without animated artwork is checked again. |

## How It Works

### Albums
1. The downloader scans the music folder for album folders missing the configured artwork file(s).
2. It reads the artist and album name from the tags of a music file.
3. It asks the artwork API for a matching animated cover.
4. If one exists, it downloads the video and converts it to an animated WebP with ffmpeg.

### Precise album matching
A name search can find the wrong release: *Slippery When Wet (Deluxe Edition)* and *Slippery When Wet* are separate
Apple Music albums, and often only one of them has animated artwork. To avoid covers from the wrong release:

1. **Apple Music album id (exact).** If your files carry the album's Apple Music id, that exact release is used.
   Recognised: the iTunes `plID` atom in `.m4a` files (files from Apple Music), a custom tag named
   `ITUNESALBUMID`, `ITUNES_ALBUM_ID` or `APPLE_MUSIC_ALBUM_ID`, or a `music.apple.com/.../album/...` link in the comment.
2. **Otherwise, name search with checks** (`STRICT_ALBUM_MATCH=true`): the match is rejected when its edition words differ
   (e.g. *Deluxe* on one side only; *Deluxe Edition* and *Deluxe Version* count as the same) or when it is by a different artist.
   The log says why: `No Square animated cover for ... (Apple match "Slippery When Wet" is a different edition than "Slippery When Wet (Deluxe Edition)")`.

### Artists
1. It reads the album artist of every album folder and groups the folders by artist
   (`Various Artists` and similar compilations are skipped).
2. It finds the artist's own folder: a folder named after the artist (small typos are tolerated, e.g.
   `Rene Gonzales` for *René González*). Artists without such a folder are skipped.
3. It looks the artist up with the iTunes Search API (exact name match only) and asks the Apple Music catalog for
   the artist's motion artwork. The square video is preferred; a wide one is centre-cropped.
4. It converts the video to a square `artist.webp` in the artist folder.

**Navidrome note:** Navidrome looks for `artist.*` in the common parent folder of all of an artist's albums.
If one of an artist's albums sits in another folder (e.g. a collaboration filed under another artist),
that common parent is the library root. For those artists a copy of `artist.webp` is also placed in one of
their album folders, which Navidrome finds through its default `album/artist.*` rule. No Navidrome setting changes are needed.

Albums and artists without animated artwork are remembered in `.animatedartworkdownloader/` inside the music folder.
Delete an entry (or the file) to force a new lookup.

## Development

For local development with source builds, use the dev override:

```bash
docker compose -f docker-compose.yml -f docker-compose.dev.yml up --build
```

That setup expects the API repository to be cloned next to this one as `../apple-music-animated-artworks`.

The default compose expects the API service to be reachable as `http://animated-artworks:8080` inside the Docker network.
