# BioShock live tracking — Steam build 27327739

## Implemented

The desktop BioShock window polls read-only process memory every two seconds. While
`BioshockHD` is running it does **not** fall back to the newest save: an unsupported
build or unstable world publishes an empty Unavailable/Loading snapshot. Once the
game is closed, the existing explicitly labelled offline save reader is used.

Profile is restricted to executable SHA-256
`18D4543E888DFAC47413B3D78E389D3D52281CD72E98E9FD733B4364B77EE14D`
and module size 28,917,760. No injection, memory writes, suspension or debug
privileges. ASL addresses for older BioShock builds are not used.

## Verified structures

- GEngine RVA `0x1885DE4`; GNames header `0x1897F14`; GObjects header `0x1897E5C`.
- Current-player chain: engine `+0x4C` → WindowsClient `+0xCC` → WindowsViewport
  `+0x48` → ShockPlayerController `+0x450` → ShockPlayer.
- UObject index `+4`, outer/package `+0x1C`, name `+0x28`, name instance `+0x2C`,
  class `+0x30`. `+0x0C` is **not** the package pointer.
- Actor world `+0xFC`; player/controller reciprocal possession `+0x450`.
  Engine world `+0x118`; actor `bDeleteMe`: word `+0xCC`, mask `0x200`.
- Player journal TArray `+0xB40`, eight-byte entries: LogClass pointer followed by
  Played. Collection is journal membership, independent of Played.
- QuestManager `player+0x94C`, owner `manager+0x4C`, active quest `+0x74`.
  Native name/object map TArray `+0x80`, 16-byte elements: link, FName index,
  FName instance, Quest pointer. `+0x50` instead contains FNames, not pointers.
- Quest Completed word `+0x104`, mask `2`; Active word `+0x10C`, mask `2`.
  Other bits are not interpreted as completion/activity.

Pointers must be registered in GObjects and have the expected class. The current
world/package and reciprocal possession must agree. Array bounds, map identities,
active quest state, read lengths and before/after roots/journal/map/flags are
checked. A new world identity needs a second consecutive successful poll before
publishing progress. Snapshots replace previous state; they never union progress.

## Verification (2026-12-14)

Build: `dotnet build GameStatsTracker.slnx -p:OutputPath=bin/BioShockVerification/`
— zero warnings/errors.

Checks: `dotnet GameStatsTracker.Tests/bin/BioShockVerification/GameStatsTracker.Tests.dll --bioshock-local --bioshock-live`
— 935 passed, including synthetic journal collection/rollback, stale world,
possession, deleted actors, malformed arrays, unregistered pointers, mid-read world
replacement and quest bit masks.

Actual running game: `1-Medical`, 21 journal entries, 3 catalog diaries
(`Med_Cf_WishUWereHere`, `Med_Sb_BathroomWall`, `Med_Cf_ReleasedToday`),
138 quest records, active `LiftQuarantineA`. Quest states match the latest save;
journal contents differ, demonstrating why latest-write save tracking is not live.

## Remaining manual verification / limits

- No dedicated loading-screen flag has been verified for this executable.
  Guards detect missing/replaced/inconsistent worlds, but a loading screen that
  temporarily retains a fully valid old world can still show its snapshot until
  the world changes. Do not claim complete loading-screen detection.
- Actual older-save loading, collection without saving, main-menu exit and
  later-level transitions need user gameplay verification. Rollback is verified
  synthetically, not yet by controlling the running game.
- Missing diary entries are Available only on `1-Welcome`. Later-level absence
  remains Unknown until retention is verified. This may yield Unknown rather than
  gray after an older-save rollback on a later level, deliberately avoiding false
  certainty.
- An unsupported quest structure does not invalidate a valid journal. Unknown
  or ambiguous individual quest identities are omitted, not marked inactive.
- The bundled user map and its unbound marker were not edited. Automatic colors
  require an explicit `audio-diary` binding to a `diary-001`–`diary-122` identity.

Verification applications:
`GameStatsTracker.Desktop/bin/BioShockVerification/GameStatsTracker.Desktop.exe`
and `GameStatsTracker.DevTools/bin/BioShockVerification/GameStatsTracker.DevTools.exe`.
