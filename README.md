# Radarr custom build

`ghcr.io/chodeus/radarr:custom` is Radarr's `develop` branch with the changes below merged in, on the [chodeus base image](https://github.com/chodeus/base).

## What it adds to Radarr develop

- **The same release isn't grabbed twice** — branch [`fix/same-release-regrab`](https://github.com/chodeus/Radarr/tree/fix/same-release-regrab)
  - A queued download is scored from its torrent name. When that name lacks what the grabbed title had, such as Atmos or HDR10+, the same release from another feed used to pass as an upgrade and be grabbed again while the first was still downloading.
  - A release is now refused while a download with the same torrent hash, or the same title as its torrent name or grabbed title, is in the queue. Case, separators and a file extension are ignored. Scores are unchanged.
  - A release is also refused when the movie's current file was imported from it. Deleting that file, or losing it from disk, allows it again. Renaming or converting it outside Radarr doesn't.
- **qBittorrent names match the grab** — branch [`feat/rename-to-release-title`](https://github.com/chodeus/Radarr/tree/feat/rename-to-release-title), built on `fix/same-release-regrab`
  - Rename to Release Title, a qBittorrent setting that is off by default. While a torrent downloads or its import is blocked, it is renamed to the grabbed release title when that title has a higher quality or custom format score than the torrent's name, or when only that title can be read.
  - The queue and the import then score the name the release was grabbed for, such as one with IMAX or TrueHD in it. Scores stay those of one real name, never the higher of two.
  - A torrent isn't renamed when it has no movie, or when the grabbed title alone doesn't lead to the same one. Files keep their names. It needs qBittorrent 4.1.0 or newer.

## Running it

- Port 7878, settings and database in `/config`. `PUID`, `PGID`, `UMASK` and `TZ` work as in the base image.
- It opens an existing Radarr `develop` database: none of the changes adds a migration.
- The version is Radarr's own, such as `7.2.0`, followed by this repository's build number. Radarr's own builds count higher, so an image older than 14 days can show an "update available" warning.
- Analytics are off (`Radarr__Log__AnalyticsEnabled=false`), so errors in this build aren't sent to Radarr's developers.

## How the build works

- Each change is its own branch off `develop` in [chodeus/Radarr](https://github.com/chodeus/Radarr), or off the branch it builds on, listed after it. A branch holds only its change, with no review rounds or fork-only files.
- `meta.json` lists them in `pr_branches`, each at the commit in `pr_shas`. The `update` workflow, every 6 hours, follows Radarr's `develop` and the base image, and a change to either triggers a build. It never moves `pr_shas`, so a branch can be pushed for review without reaching the image.
- `build.sh source` merges the branches into `develop` in the listed order. If one no longer merges, the build fails and names it; rebase that branch onto `develop`.
- `build.sh compile` runs Radarr's own `build.sh`. NuGet advisories are logged rather than fatal, because a new one would otherwise stop every image update.
- Once a branch's review is clean, `./build.sh pin <branch>` records its head in `pr_shas` (adding the branch if it's new) and the push builds the image. To drop a change, remove it from both `pr_branches` and `pr_shas`.
- Build-only migrations are numbered from 900 so Radarr's own numbers can't collide.
