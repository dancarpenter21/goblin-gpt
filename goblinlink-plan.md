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

- Keep strip 1 for bags, bank, names and gold. On strip 2 send owned auction snapshots and a bounded replay of auction events from Economy.lua. Start with a desktop comparison report before enabling ledger writes.
- Include character, realm, house, capture time, auction ID, item, quantity, status, deposit and price basis. Preserve posting terms, event sequence and invoice references. Use the existing history import keys so a later disk sync cannot double-count observations. Keep ambiguous receipts unresolved.
- Replace active listings only for complete, newer snapshots of the matching character and house. A missing auction alone never proves a sale. Keep the previous snapshot during partial reads. Repeat bursts on a timer, then hide the strip. Offer manual replay for late receivers. The addon has no acknowledgment channel.
- Test empty and partial results, posting, cancellation, expiry, identical invoices, collection, interrupted capture, character and house switches, and replay after /reload. Compare live and disk reports for counts, copper totals and experiment labels.

## Implemented full scans

The third strip now sends complete grouped buyouts independently of the personal auction stream. Kinds 4 and 5 carry data and recovery pages. Inventory kinds 1 to 3 set their high bit to advertise a market stream so edge searches can stay idle at other times. The market receiver uses a separate bounded assembly up to 65,536 pages of 78 bytes. Every page and the full payload must pass checksums. Two passes allow partial reception across interruptions. Other phase 2 ideas below remain proposals.

To test against an actual recent journal, save the exact unquoted J row as build/scan.txt. Run `lua test_link.lua build/bags.bin build/bars.bin build/scan`, then `dotnet build/edge-release/GoblinGPT.dll --test-market build/scan` after publishing to build/edge-release. This compares every grouped offer with the original and exercises a temporary history database.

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
