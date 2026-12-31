# GoblinLink three-bar test and rollout

## Edge length test

Use matching desktop and addon builds. Restart the desktop before reloading WoW. In `/goblin link layout`, select a clear edge for the market, choose Full edge and check the fitted length. At 3840 pixels the market can send ten 384-pixel pages per update. Preview the placement, then use `/goblin link market` to replay the saved market outside the AH. No new scan is needed. Time the first receipt separately from the two-pass auto-hide. Compare with Compact, and try changing orientation during a transfer. Confirm the listing count and house match the original, inventory stays live and the desktop retains only one scan.

Each inventory or market page describes the bar in byte 11 (zero-based), previously the high byte of the little-endian payload size. The high nibble holds segment count minus one and the low nibble holds the segment index. Zero is the original compact format. The desktop expands a validated segment into one bounded screen capture and normalizes each segment separately. Data and recovery pages retain individual checksums. The second pass shifts market pages by half the bar length.

## First test — can we read three bars comfortably?

The opt-in probe keeps the existing inventory stream and adds two independent strips for 30 seconds. The diagnostic reader locates all three by frame type. The normal desktop follows inventory and active market transfers. Kinds 241 and 242 carry synthetic sequence numbers and patterns. They cannot enter the ledger. No AH visit, posting, scan, or mail collection is needed.

1. With WoW closed, back up the installed GoblinGPT addon folder outside AddOns. Copy Link.lua and GoblinGPT.lua from the project’s GoblinGPT folder into the existing _forever_\Interface\AddOns\GoblinGPT folder. Use the matching desktop build for independent placement.
2. Log in, use windowed or borderless mode, and keep the selected edges unobstructed. Use /goblin link layout and try a horizontal inventory bar, right-edge auction bar and bottom market bar. Use /goblin link on if disabled.
3. From the project root run `dotnet build/edge-release/GoblinGPT.dll --check-bars` and switch back to WoW. Type /goblin link test within 10 seconds. Leave WoW visible for 30 seconds. The checker waits up to 45 seconds. It reads pixels only and does not open the database.
4. Look for a complete inventory and at least 120 distinct frames per extra strip with at least 95% coverage between each strip's first and last observed sequence numbers. This provisional threshold checks continuity, not end-to-end delivery. Record the counts, gaps, resolution, UI scale, FPS and any distracting flicker or covered UI. Confirm both extra strips disappear after 30 seconds even if the checker exits early.
5. Repeat with bags open and move an item. Verify the normal desktop reflects the change. Try the AH window open and a second UI scale. In a separate run, turn the link off mid-test and confirm all bars vanish. Turn it back on and expect only the original strip. To revert the test code restore both backed-up files with WoW closed.

## Phase 1 — personal auctions

**Read-only preview implemented.** Kind 6 carries owned snapshots. Inventory flag 64 advertises this transfer alongside market flag 128. The desktop displays verified snapshots in memory. Event replay, comparison reports and ledger writes remain planned. The first live check is to post an auction and see it on the desktop before reloading. Then cover the full lifecycle through mail collection. Keep the existing inventory and full market transfers independent.

### 1. Capture two kinds of evidence

- [x] In `Economy.lua`, capture the complete owned list during `owned()` before the 15-minute suppression of unchanged journal entries. Include auction ID, item, quantity, status, price and basis, deposit and time remaining when known. Preserve unknown values. Keep posting terms in their original events.
- [x] Require full results, a known house and valid rows before publishing a replacement. Preserve split rows for the same auction ID and item. Reject conflicting items under one ID. A verified empty list clears that house. A partial or unavailable result leaves the last complete list in place. A disappearance alone has no sale value.
- [ ] Reuse the original `E` rows for posts, listing observations, AH status changes, missing listings and cancellations. Add auction invoices, expirations, cancellations by mail, collections and returns in the next milestone. Preserve receipt references. Exclude unrelated mail, bag, gold and crafting events. Filtered sequence numbers can have gaps.
- [ ] Keep snapshots separate from historical events. Never manufacture a new listing event on replay. Mail without a known house stays scoped to the character. Never infer its house from the last market scan.

### 2. Send short bursts on bar two

- [ ] Add distinct frame kinds in `Link.lua` and the desktop decoder. Advertise auction activity independently of the market. Include protocol version, character, realm, capture time, session and transfer IDs, payload kind, house where applicable, row count, page index and total, sizes and checksums. Bound decoded sizes before allocation.
- [ ] Batch rapid updates and freeze each payload during transmission. Queue new events and coalesce pending snapshots per house. Start with two passes, then hide the bar. Measure before tuning. Keep the latest complete snapshot per house and a bounded recent event replay. Include referenced receipts when available. Mark incomplete history explicitly and retain disk sync for backfill.
- [ ] Add `/goblin link auctions` to replay cached evidence without another scan. Report capture age and unavailable data. Respect link off and preview mode. Resume pending real data after preview. The addon can report sending only. The desktop confirms receipt.

### 3. Compare before enabling writes

- [ ] Start with an opt-in desktop diagnostic using `LinkCapture.cs` and a temporary database. Resolve the same character file as disk sync. Require an initial disk sync for unknown or ambiguous characters. Never route by the selected chat or pinned market.
- [ ] Stage pages by sender and transfer. Accept reordered and duplicate pages, expire incomplete transfers and reject conflicting pages, malformed rows or checksum failures. Apply only newer complete snapshots per character and house. Use capture order for same-second updates and reject ambiguous replacements.
- [ ] Compare live event fields against the same filtered disk journal after `/reload`. Compare the snapshot against the in-game owned list at capture time. Disk events suppress unchanged rows, so their count cannot validate a snapshot. Report missing, extra and differing records separately.

### 4. Enable ledger updates and advice

- [ ] Share the event importer in `History.cs`. Commit validated batches atomically using the existing character file, timestamp and sequence key. Ignore exact duplicates, flag conflicting records and preserve the 60-day cutoff and auction test labels. Verify live-first and disk-first imports.
- [ ] Use complete snapshots for the current owned list and the existing `Auctions.cs` logic for lifecycle evidence. Reconcile newer events with older snapshots so a cancelled listing cannot reappear on replay. Show last confirmed time and stale or partial state independently of inventory and market freshness.
- [ ] Keep sale proceeds, deposit refunds and money collected distinct. Never count collection as another sale. Leave uncertain invoice matches unresolved. Compare personal asks with the latest matching house scan, showing both timestamps. Keep confirmed personal outcomes separate from market asking prices.

### Release checks

| Test | Pass condition |
|---|---|
| Offline Lua encoder to C# decoder | Exact round trip for empty, large and multi-page lists. Dropped, corrupt or mixed transfers leave prior state intact. Diagnostic frames never write. |
| Post, refresh, cancel, expire and return | Correct IDs, terms, stack counts and states before reload. Partial results cannot clear the list. Missing alone never becomes sold. |
| Sale, identical invoices, purchase and collection | Each receipt counted once. Unmatched evidence stays visible. Copper totals and experiment labels match disk after reload and replay. |
| Late desktop start, link toggle, character and house switches | Replay restores available evidence without cross-character or cross-house changes. Older data cannot overwrite newer observations. |
| Simultaneous full market scan and bag changes | Market counts still match disk. Inventory stays within its five-second live window. Record auction receipt latency, bar visibility and dropped pages at normal and low FPS. |

Enable live writes by default only after these checks pass. Keep a receiver switch to disable auction writes independently and preserve ordinary `/reload` import. Defer automatic pricing recommendations until the underlying reports agree.

## Implemented full scans

The third strip now sends complete grouped buyouts independently of the personal auction stream. Kinds 4 and 5 carry data and recovery pages. Inventory kinds 1 to 3 set their high bit to advertise a market stream so edge searches can stay idle at other times. The market receiver uses a separate bounded assembly up to 65,536 pages of 78 bytes. Every page and the full payload must pass checksums. Two passes allow partial reception across interruptions. Other phase 2 ideas below remain proposals.

To test against an actual recent journal, save the exact unquoted J row as build/scan.txt. Run `lua test_link.lua build/bags.bin build/bars.bin build/scan build/owned.bin
dotnet build/edge-release/GoblinGPT.dll --test-owned build/owned.bin`, then `dotnet build/edge-release/GoblinGPT.dll --test-market build/scan` after publishing to build/edge-release. This compares every grouped offer with the original and exercises a temporary history database.

## Phase 2 — market data

- Start with selected-item quotes on strip 3. Keep quote timestamps separate from complete scans. Reuse user-initiated scans and existing cooldown handling. Group identical stacks by item, quantity and buyout with a multiplicity. Preserve stack prices and separate houses.
- Split large scans into checksummed chunks below the current 1 MiB decoder limit. Identify scan, house, character, chunk index and total. Stage out of order, deduplicate and validate the complete manifest and listing count before replacing a market. Keep disk fallback and expire incomplete assemblies.
- Compare reconstructed rows and price reports with the saved scan. Measure time to completion and bag latency at normal and low FPS, including dropped pages and reopening the desktop mid-transfer. Test a scan larger than 1 MiB.
- Only then try borrowing idle strips for distinct market pages. Give new inventory and personal events priority on the next tick. Preserve bag heartbeats for the desktop's five-second status window. Compare against a single market strip before enabling borrowing. At 78 payload bytes per 80 ms the ideal ceiling is 975 bytes/s per strip. Rendering, retries and other traffic reduce it.

## Offline reproduction

From the repository root with Lua 5.1 and the .NET 10 SDK run

~~~powershell
dotnet publish Desktop -c Release -o build/edge-release
lua test_link.lua build/bags.bin build/bars.bin
dotnet build/edge-release/GoblinGPT.dll --test-bars build/bars.bin
dotnet build/edge-release/GoblinGPT.dll --test --link build/bags.bin
lua test_economy.lua
~~~

The replay uses the actual Lua encoder and C# decoder with simulated RGB samples. It checks damaged frames, automatic hiding and disabling. Only the live test covers physical alignment, capture timing and visual comfort.
