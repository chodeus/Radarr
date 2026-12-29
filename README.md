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
- **Hearing impaired subtitles keep their language** — branch [`fix/hearing-impaired-subtitles`](https://github.com/chodeus/Radarr/tree/fix/hearing-impaired-subtitles)
  - A subtitle named `Movie.en.hi.srt` (English, hearing impaired) was read as Hindi and renamed to `.hi.srt`. It is now read as English, and a rename keeps `.en.hi`.
  - `hi` counts as hearing impaired only straight after a language code with the same separator. `Movie.hi.srt` is still Hindi, and so is `hi` straight after the video's own name, also when the subtitle shortens that name.
  - A tag such as `cc` or `forced` is left out only when the video's own name holds it as a word. It used to be left out for any matching letters, so *Accused* lost `cc`.
  - Files already renamed to `.hi.srt` keep that name.
- **A release that names two editions keeps both** — branch [`fix/several-editions`](https://github.com/chodeus/Radarr/tree/fix/several-editions)
  - "Unrated Director's Cut" was read as "Unrated" only. File names and custom formats that match an edition now see all of it.
  - Only editions that follow each other are joined. A second one further along the name is still ignored.
  - When the edition stands before the year, no part of it stays in the movie title.
- **A crashed import is tried again** — branch [`fix/crashed-import-retry`](https://github.com/chodeus/Radarr/tree/fix/crashed-import-retry)
  - An import that failed with an unexpected error left its download on "Importing" until a restart, with only a debug line in the log.
  - The download now goes back to waiting for import, the queue shows the error, and the import is tried again at the next check.
  - The error is logged once as an error; the same one on later tries is a debug line.
- **Deleting several movies deletes all their files** — branch [`fix/delete-several-movies`](https://github.com/chodeus/Radarr/tree/fix/delete-several-movies)
  - Deleting several movies with their files stopped at the first folder that couldn't be deleted. The movies after it left the library, but their files stayed on disk.
  - Each folder is now handled on its own. One that holds another movie, or that can't be deleted, is logged and skipped.
- **An import finishes when its download folder can't be deleted** — branch [`fix/import-folder-delete`](https://github.com/chodeus/Radarr/tree/fix/import-folder-delete)
  - When the download folder couldn't be deleted after an import (no permission), the error ended the import. The file was in place, but the download wasn't marked as imported.
  - The import now finishes, and a warning in the log names the folder that stayed behind. This holds for automatic and manual imports.
- **A disk scan finishes when an empty folder can't be deleted** — branch [`fix/scan-ends-when-folder-delete-fails`](https://github.com/chodeus/Radarr/tree/fix/scan-ends-when-folder-delete-fails)
  - With "Delete empty folders" on, a scan that couldn't delete an empty movie folder (no permission) ended there with an error, so the steps that wait for the end of a scan never ran for that movie.
  - The scan now finishes, and a warning in the log names the folder.
- **A torrent qBittorrent already has isn't retried every sync** — branch [`fix/qbit-duplicate-reject`](https://github.com/chodeus/Radarr/tree/fix/qbit-duplicate-reject)
  - When qBittorrent refuses a torrent it already holds, such as one a cross-seed tool added, the release used to be grabbed and refused again on every RSS sync. It is now rejected with "<client> already has this release".
  - It is rejected only when every client the grab could go to has the torrent. Older qBittorrent versions answer with "Fails." instead of a conflict; that counts as a duplicate only when qBittorrent has the torrent.
  - Nothing is blocklisted. The rejection lives in memory for 12 hours, and each sync first asks qBittorrent whether it still has the torrent, so deleting it there lets the next sync grab the release.
  - A delayed release rejected only for this reason stays pending, a pushed release is always sent, and a refused manual grab says why.
- **A refresh, import or rename keeps changes saved to the movie while it runs** — branch [`fix/refresh-keeps-concurrent-changes`](https://github.com/chodeus/Radarr/tree/fix/refresh-keeps-concurrent-changes)
  - Each of the three saved a copy of the movie it had read earlier, so a folder, monitoring or tag change made in between was undone. The refresh now reads the movie again after its lookup and before the tags and the scan; an import saves only the movie's file, and a rename no longer saves the movie.
  - Auto-tags are saved alone, keeping a tag edit made meanwhile. A tag that two rules give stays while one of them matches.
  - With "Unmonitor Deleted Movies" on, a movie whose file is missing from disk is unmonitored when its scan ends, and only if the scan found no replacement. Overriding a file in a manual import no longer unmonitors the movie.
  - A movie deleted during a refresh or rename of several is skipped, and the rest go on.
- **Every error answer leaves without the keys it can carry** — branch [`fix/error-answer-cleanse`](https://github.com/chodeus/Radarr/tree/fix/error-answer-cleanse)
  - An error answer carried the exception's message and stack trace as they came. A failed indexer test's message holds the request URL with its API key, and a failed download client test's holds the client's URL with its API key or password.
  - Every answer the error pipeline sends is now cleansed as the log is, and so are the validation answer and Test All's answer, which keep their other fields.
  - A validation answer no longer sends back the value a check refused when that value is text: it can be a stored password the UI shows as `********`, which no cleanse rule matches. A refused number is still sent, and the UI shows the message either way.
- **A bulk grab or remove tries every item and names each failure** — branch [`fix/bulk-queue-actions`](https://github.com/chodeus/Radarr/tree/fix/bulk-queue-actions), built on `fix/error-answer-cleanse`
  - Grab Selected and Remove Selected stopped at the first failure and left the items after it as they were, and a remove kept tracking the downloads it had already removed. Each item is now tried: the ones that work stay grabbed or removed, and the answer (409) names every failure with its reason, with one warning in the log.
  - Removing a download whose client is disabled, deleted or misconfigured names the client instead of answering "Sequence contains no matching element". Remove with blocklist, for a download Radarr has no record of grabbing, leaves it in its client and names it, where it used to remove it with nothing blocklisted. Ignoring a download Radarr can't match to a movie fails and keeps it tracked.
- **The queue page says why a grab or remove failed** — branch [`fix/queue-action-errors`](https://github.com/chodeus/Radarr/tree/fix/queue-action-errors), built on `fix/bulk-queue-actions`
  - The page showed nothing when Grab Selected, Remove Selected or the remove of one row failed. Every failed grab or remove now shows the server's answer above the queue, with a close button; one from a single row names the release.
  - Grab Selected sends only the selected pending releases, and is enabled for one waiting for its download client as well as a delayed one.
  - A row still being grabbed or removed is left out of Grab Selected and Remove Selected, so it isn't sent or removed twice, and keeps its spinner when the queue reloads.
  - The queue reloads after a grab of one row, and after a bulk action that failed for some items.
- **A category change the download client never made is no longer reported as made** — branch [`fix/post-import-category-failure`](https://github.com/chodeus/Radarr/tree/fix/post-import-category-failure), built on `fix/bulk-queue-actions`
  - After an import, Radarr moves a torrent to the client's post-import category. qBittorrent, Deluge, rTorrent and Transmission caught a failed move and logged a warning, so the queue's "Change category" action stopped tracking the download and reported success though the client never changed it.
  - "Change category" now answers with the client's error and keeps the download in the queue. After an automatic import, the failure is logged as an error with the client's message.
  - When qBittorrent refuses the category (409, for a category it doesn't have), the error says "Check that the category exists in qBittorrent." Its API v1 proxy falls back to `setLabel` only when `setCategory` doesn't exist (404).
  - rTorrent pushes its post-import view before the label, so a failed label doesn't skip the view. Transmission keeps the post-import label when it differs from the category only by case.
- **A category change that failed after import is tried again** — branch [`fix/post-import-category-retry`](https://github.com/chodeus/Radarr/tree/fix/post-import-category-retry), built on `fix/post-import-category-failure`
  - When the post-import category change fails after an automatic import, Radarr now logs a warning with the client's message and tries again as the download client answers later queue refreshes, up to 5 times. After the 5th failed retry it logs an error naming the download and the client, saying to set its post-import category or tags by hand.
  - A refresh the client doesn't answer neither retries nor uses up a retry. A download is dropped from the retries, with an Info line saying why, when the client no longer lists it, it was grabbed again, or the client no longer has a post-import category or tags.
  - The retries are kept in memory, so a restart forgets them.
- **Refreshing several movies goes on when one of them fails** — branch [`fix/refresh-several-movies`](https://github.com/chodeus/Radarr/tree/fix/refresh-several-movies), built on `fix/refresh-keeps-concurrent-changes`
  - Refreshing selected movies stopped at the first one whose lookup failed, and the movies after it were never refreshed. The refresh now goes on, logs each failure with its movie, and ends as failed with the number of movies it couldn't refresh.
  - An error while updating one movie's tags no longer stops the movies after it, in a full refresh too. It is logged, and the movie is still rescanned.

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
