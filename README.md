# InstagramFacebookBackSync

Read-only duplicate checking for selectively backfilling older Instagram posts
onto a Facebook Page. Existing automatic sharing of new Instagram posts must
remain untouched.

**Not an operational backfill application.** Implemented: a .NET 10 CLI with an
offline `check` and a permanent, explicitly read-only `dry-run` command.
No publishing, media downloads, account changes, SQLite storage, or journal
writes are implemented. Photos and all-photo carousels are supported for
reconciliation; videos, Reels, Stories, mixed carousels, and unknown types are
reported as unsupported.

## Run locally

Requires the .NET 10 SDK (10.0.4xx; see `global.json`). Open
`InstagramFacebookBackSync.slnx` in Visual Studio 2026 or use:

```powershell
dotnet build
dotnet test
dotnet run --project src\InstagramFacebookBackSync.Cli -- --help
dotnet run --project src\InstagramFacebookBackSync.Cli -- check --since 2024-01-01 --until 2024-02-29
```

`check` only validates dates, entirely offline. It does not read tokens, contact
accounts, inventory posts, create files, or publish anything.

Dates must be invariant `YYYY-MM-DD` calendar dates:

- `--since` selects Instagram timestamps **strictly after midnight UTC** on that
  date. Exactly midnight is excluded; later times that day are included.
- Optional `--until` includes the **full UTC end date**, including its final
  fractional second. Midnight of the following day is excluded.
- Omitting `--until` preserves open-ended selection. Equal start/end dates are
  valid; end dates before the start date are rejected.

These are **Instagram source** selection boundaries, not promises to restore
original Facebook publication dates. The Facebook Page inventory is never
filtered by these dates: a copy made outside the source range can still match.

## Read-only duplicate dry run

Read-only feasibility was verified with Graph API v27.0 for an Instagram
Business account's `/media` endpoint (including historical carousel children)
and a linked Facebook Page's `/posts` endpoint (including attachments).
The Facebook read required a **Page token**, not merely a User token.
This does not establish access for every account. Verify your actual account
type, Page relationship/roles, supported authentication path, required
permissions, and any app-review requirements using only the official
[Instagram Platform](https://developers.facebook.com/docs/instagram-platform/)
and [Facebook Pages API](https://developers.facebook.com/docs/pages-api/).

Supply separate IDs and tokens through these local environment variables,
populated privately from your secret store or a secure local prompt:

| Variable | Value |
|---|---|
| `BACKSYNC_INSTAGRAM_ACCOUNT_ID` | Numeric Instagram Business account ID |
| `BACKSYNC_FACEBOOK_PAGE_ID` | Numeric target Facebook Page ID |
| `BACKSYNC_INSTAGRAM_TOKEN` | Token authorized to read that Instagram account |
| `BACKSYNC_FACEBOOK_PAGE_TOKEN` | Page token authorized to read the target Page |

Never put tokens in CLI arguments, source, shell history, screenshots, logs, or
examples. The CLI does not echo these variables or raw API errors.
With the variables already set locally:

```powershell
dotnet run --project src\InstagramFacebookBackSync.Cli -- dry-run --since 2024-01-01 --until 2024-02-29
```

The command issues only official HTTPS Graph **GET** requests: Instagram media
and selected carousel children, and the complete accessible Facebook Page posts
and their attachments/subattachments. It follows pagination for each edge,
including nested attachment pages, validates pagination against the trusted
`graph.facebook.com` host, refuses redirects, and uses the appropriate token
for each inventory. It neither downloads media URLs nor follows post links.
Failed or incomplete reads, malformed responses, pagination loops, and
authentication/API/network errors abort the entire report: no partial list of
candidates is emitted. Graph visibility is permission-dependent; even a
successfully paginated accessible inventory cannot prove absence from Facebook.

Each selected source receives a status and evidence:

| Status | Meaning |
|---|---|
| already present | An optional **user-confirmed ID pair** connects this source to a post in the fetched target Page inventory. This trusts your confirmation; it does not independently verify copied media. |
| candidate | **No credible match found**, not proved absent and not approved to publish. |
| ambiguous | Weak metadata evidence, missing source permalinks/photo URLs, opaque target attachments, or a stale/conflicting confirmed pair requires review. |
| unsupported | Media is not a photo or a nonempty all-photo carousel. |

Instagram permalink references (possibly mere link shares), normalized matching
captions, identical media URL strings, and exactly equal publication instants
are **weak signals only**. Even combined they do not prove copied identity or
that every carousel photo is present. No image-similarity or media-byte
verification is performed. Unknown or unreadable Facebook attachment types
block unmatched candidate decisions conservatively. Source IDs, relevant
Facebook post IDs, their actual publication date/time, and evidence are written
to local stdout. Each inventory-backed Facebook counterpart is labeled with
`created_time local` in invariant ISO 8601 with an explicit UTC offset, for example
`Facebook post 222_333 (created_time local: 2025-06-15T14:34:56.0000000+02:00)`.
The CLI uses the machine's local time zone (Windows time-zone settings here),
applying the offset and daylight-saving rules for each post's date. This is the
default time zone used by a Facebook browser view on the same machine, not a zone
inferred from the Page; browser time-zone overrides may display a different time.
This includes confirmed pairs, every displayed possible match in an ambiguous
result, and mapping warnings that reference a fetched Facebook post. The time
comes from that Facebook post's `created_time`, **not** the Instagram timestamp.
Only display changes: source date boundaries and instant comparisons remain UTC.
Unmatched sources and stale/unavailable Facebook IDs have no Facebook date/time
invented for them. Captions, tokens, and media URLs are not printed. Treat the
report as private account data.

Exit codes: `0` for help, valid offline configuration, or a complete dry-run
report (which can include warnings/ambiguous items); `2` for invalid arguments,
dates, runtime inputs, or an invalid/unreadable confirmed-pairs file; `3` for
failed/incomplete Graph reads. Neither success nor a candidate authorizes copying.

### Optional user-confirmed pairs

The first run needs no mapping file. To recognize copies you have independently
verified, provide a local JSON file containing explicit source/destination ID
pairs. The CLI only reads it; it never creates, updates, or journals mappings.
Synthetic schema example (not real account IDs):

```json
[
  { "instagramMediaId": "111", "facebookPostId": "222_333" }
]
```

```powershell
dotnet run --project src\InstagramFacebookBackSync.Cli -- dry-run --since 2024-01-01 --until 2024-02-29 --confirmed-pairs .local\confirmed-pairs.json
```

Confirm each **entire** post/carousel before adding its pair. The destination
must be in the fetched Page inventory. Missing destinations (stale, inaccessible,
or wrong Page), duplicate entries, and sources/destinations mapped more than once
are explicitly warned and make the affected selected source ambiguous, never
already present or a safe candidate. Sources not selected by the date range are
warned and not applied. Invalid schema, IDs, extra fields, or unreadable files
abort without decisions. Confirmed pairs do not enable unsupported media types.

## Future backfill safeguards (not implemented)

Any future publishing command must require explicit human approval of a reviewed
plan. It must persist source/destination mappings, reconciliation decisions,
approval references, intent before writes, and outcomes afterward in a local
SQLite journal, with transactional uniqueness. A timeout/crash may mean Facebook
accepted a write: record uncertain outcomes, reconcile before retrying, and track
partial carousel uploads so retries cannot silently duplicate posts. Never assume
the API guarantees idempotency.

## Local data and public-repository safety

Keep tokens in a local secret store or environment variables, never in source,
command-line arguments, logs, or examples. Use `.local/` for private confirmed
pairs/settings, `data/` for future SQLite databases, and `media-cache/` for future
downloads; these paths and common token/configuration/database files are ignored.
Ignore rules are not a security boundary: review staged files before every
commit. Do not commit real social content, account identifiers, credentials,
personal settings, or reports.

Validation in this repository uses focused **synthetic** fixtures for dates,
reconciliation, confirmed pairs, pagination, and failures. No live account run
is part of the implementation tests.
