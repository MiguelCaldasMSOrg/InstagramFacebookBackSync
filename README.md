# InstagramFacebookBackSync

Software-only bootstrap for selectively backfilling older Instagram posts onto a
Facebook Page. Existing automatic sharing of new Instagram posts must remain
untouched.

**Not an operational backfill application.** Implemented today: a .NET 10 solution,
a CLI that validates a cutoff date, and focused CLI tests. No Meta authentication,
inventory, reconciliation, SQLite storage, media transfer, or publishing is
implemented. Account eligibility and API access are unverified; do not assume the
Instagram account is a Business account.

## Run locally

Requires the .NET 10 SDK (10.0.4xx; see `global.json`). Open
`InstagramFacebookBackSync.slnx` in Visual Studio 2026 or use:

```powershell
dotnet build
dotnet test
dotnet run --project src\InstagramFacebookBackSync.Cli -- --help
dotnet run --project src\InstagramFacebookBackSync.Cli -- check --since 2024-01-01
```

`check` only validates configuration. It does not perform an inventory or dry run,
contact accounts, create a database, or publish anything. Exit codes: `0` for
help/valid configuration; `2` for invalid arguments or dates.

The cutoff is an invariant `YYYY-MM-DD` date interpreted as midnight UTC.
Planned inventory includes source timestamps **strictly after** that instant,
not posts at or before it. This is a selection boundary, not a promise to restore
original Facebook publication dates.

## Intended workflow (not yet implemented)

1. **Verify access first.** Use only the official
   [Instagram Platform](https://developers.facebook.com/docs/instagram-platform/)
   and [Facebook Pages API](https://developers.facebook.com/docs/pages-api/).
   Confirm the actual Instagram account type, supported authentication path,
   Page relationship/roles, required permissions, and any app-review requirements
   before building authentication or publishing. Do not scrape, collect account
   passwords, or change account settings or automatic-sharing behavior.
2. **Inventory after the cutoff.** Read all relevant pages of Instagram media and
   existing Facebook Page posts/attachments. Keep source IDs and UTC timestamps.
   Partial pagination, permission errors, or inaccessible history must block an
   absence decision rather than imply that no matching post exists.
3. **Reconcile conservatively.** Use confirmed source/destination ID mappings and
   reliable provenance where available. Dates, captions, and media similarities
   alone cannot prove identity or absence. Ambiguous matches require review and
   must not become publish candidates automatically.
4. **Produce a dry-run plan.** Report already present, candidate, ambiguous, and
   unsupported items with evidence. Require explicit human approval of the
   reviewed plan before any future publish command. There is no publish command
   in this scaffold.
5. **Persist progress in SQLite.** The planned local database stores source media
   IDs, destination post/photo IDs, reconciliation decisions, approval references,
   and a durable attempt journal. Record intent before network writes and outcomes
   after them; enforce source-mapping uniqueness transactionally.
6. **Resolve uncertain outcomes before retrying.** A timeout or crash after a
   request may mean Facebook accepted it. Persist an uncertain state, reconcile
   against Facebook, and require review if still unresolved. Never blindly retry
   publishing or assume the API guarantees idempotency. Track partial carousel
   uploads separately so a retry cannot silently duplicate posts.

Photos and all-photo carousels are the intended first supported media types.
Videos, Reels, Stories, mixed-media carousels, and other types must be reported as
unsupported until implemented and verified. **No media type is supported yet.**

## Local data and public-repository safety

Keep tokens in a local secret store or environment variables, never in source,
command-line arguments, logs, or examples. Use `.local/` for personal settings,
`data/` for SQLite databases, and `media-cache/` for downloaded content; these paths
and common token/configuration/database files are ignored. Ignore rules are not a
security boundary: review staged files before every commit. Do not commit real
social content, account identifiers, credentials, or personal settings.

The next development gate is verified Meta API feasibility. Until then, this
repository intentionally contains no authentication or publishing implementation.
