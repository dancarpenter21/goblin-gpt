# GoblinGPT

A Windows auction advisor for WoW Forever 16001. The addon collects scans and economic activity for each character. The desktop window calculates options locally and can discuss them through ChatGPT using the installed Codex app server. No API key, separate Codex window or local model required. Chat uses your Codex allowance.

**Upgrade notice** — The image preview update preserves conversations and archives from the 60-day history version. Upgrading directly from an older, pre-history database still resets conversations, archives and summaries while keeping character information and usable scans from the last 60 days. Close older desktop versions before upgrading. Do not run two desktop versions against the same database.

## First visit

1. Open GoblinGPT. Try **Plan** on the fictional demo, or ask about Firefin Snappers. Try “What if I spend nothing?” as a follow-up.
2. Enable GoblinGPT in the WoW character screen. Restart the client if it was already running when installed and the addon isn't listed.
3. Open each crafting profession and wait for its recipes to load. Visit the auction house, click **Scan AH** or type `/goblin scan`, and keep it open. Look for “Scan complete” in chat or the addon panel, then type `/reload` in chat.
4. The in-game panel shows your current character and realm. The desktop defaults to **Auto · last synced** and follows the newest saved snapshot. With the strip visible, Auto can follow a previously synced character when a full bag update arrives. For a new character use `/reload` once to create the first snapshot. Choose a character manually to stay on that character until you select Auto. Chat receives the selected character and realm. Check a known stack against its in-game price. Stack buyout assumes the API returns the whole stack price. Unit buyout assumes the API returns a per-item price. Check the fee setting too. Treat these as estimates until verified.
5. Ask as many follow-ups as you like within your subscription limits. To update bags and equipped gear without scanning again, use `/goblin sync`. Normal logout also saves data. Use `/goblin reset` after dropping a profession, then reopen the professions you kept.

Chat can look up your class, level, equipped slots, item IDs and available stats with `gear`. Worn items stay separate from bag counts. Open each profession and type `/reload` to refresh ranks and learned recipe colors. The model can query `status` and filter recipes by profession or difficulty, for example `recipes Leatherworking`, `recipes Tailoring`, `recipes Blacksmithing` or `recipes yellow`.

## Live inventory strip

Use `/goblin link` to toggle the strip, `/goblin link on` to start a fresh transmission or `/goblin link off` to hide it and stop encoding. Check the setting with `/goblin link status`. It defaults to on and is saved per character on logout or UI reload. Opening or closing bags does not change this setting. Turning it off preserves ordinary inventory snapshots and auction history. The desktop retains its last received counts. Reopen the bank with the link on to refresh stored items.

If WoW reports a blocked action, `/goblin link status` also shows the latest action WoW attributed to GoblinGPT on this character, including the time, function and link setting at the time of the warning.

Install the updated desktop and addon together. Load the addon with `/reload` once, or restart WoW if it has not picked up the new Lua file. Keep the inventory strip visible. It defaults to the top left. It follows the window across monitors, scales independently of UI scale and ignores mouse input. The GoblinGPT panel can stay closed. No chat logging or other inventory addon is needed.

Use `/goblin link layout` to choose the edge, position and length of the inventory and auction activity bars independently. Top and bottom bars run horizontally. Left and right bars run vertically. Choose Compact, 25%, 50%, 75% or Full edge. Every bar stays six physical pixels thick. The addon rounds down to whole 384-pixel segments (minimum one, maximum 16), shortens bars to fit other bars, then stacks inward when needed. The panel lists the fitted pixel lengths in row order. Settings apply immediately and save per character on logout or reload. New characters and **Reset layout** use compact inventory at the top left, full-length auction activity down the left edge starting near the top, and full-width market data along the bottom. Existing custom layouts are preserved.

**Keep the bottom six pixels of the WoW window and the inventory bar clear during AH transfers.** Market data always spans the full bottom edge, overriding older placement settings. Other GoblinLink bars fit above it even when the market is idle. Any space after the last complete 384-pixel segment is black padding during transmission. Move overlapping UI or overlays away, then use `/goblin link market` to retry an incomplete transfer.

Choose **Preview 30s** or type `/goblin link test` with the link enabled. Preview pauses both auction streams and displays synthetic patterns on the two extra bars. Inventory keeps sending real updates. Use `/goblin link off` to stop all bars.

The companion samples small rectangles along the client edges locally until it finds a valid inventory frame, then follows the full configured strip and, during a transmission, the active auction and market strips. Moving the strip or covering the game can trigger another search. It never saves the pixels or sends them to a model. Anyone viewing a recording or stream could decode the strip. Complete checksummed updates replace bag counts, binding state and gold in memory. Bank updates reflect the last successful read while the character bank was open. Names arrive separately. Ask chat for `slots` or `bank slots` to see positions, including empty slots. Counts use base item IDs and do not distinguish variants with the same ID.

**Live bags** indicates recent reception. **Link paused** retains the last data. A minimized or covered game, hidden UI or unsupported capture mode can interrupt reception. Try windowed or borderless mode. Adjust pauses live updates until reset or a new snapshot. Actions in progress finish with their original data. SavedVariables remain the fallback and still supply gear, recipes, item names, vendor values, deposits, personal auctions and mail.

Run `dotnet dist/Desktop/GoblinGPT.dll --check-link` with WoW visible to check capture. For an offline test run `lua test_link.lua build/link.bin` and then `dotnet dist/Desktop/GoblinGPT.dll --test --link build/link.bin`.

## My auctions (read-only preview)

With matching addon and desktop builds, open your auctions at the AH. Keep the inventory and auction activity bars visible. Select **My Faction auctions** or **My Neutral auctions** on the desktop to inspect the list at the displayed capture time. Reopen the list to see a later capture. Use the matching character and house. If you have no market scan yet, the latest house for that character is shown.

The addon requests a refresh after posting or cancelling when the AH is available. A partial list leaves the last complete list intact. A confirmed empty list clears it. At the AH, use `/goblin link auctions` to read the current list and retry if results are incomplete. Away from the AH it replays the most recent complete list until reload or logout.

The button counts distinct auction IDs. The table preserves every row, including multiple portions of one auction. The desktop keeps this preview in memory. Chat analytics, auction history, sales and mail still use the normal disk sync. A missing listing does not confirm a sale.

## Crafting cooldowns

Open each profession on the character you want to check, wait for its recipes to load, then type `/reload`. Ask “Which crafting cooldowns are up?” or search **Recipes** for an individual craft. Repeat after crafting to refresh the desktop. GoblinLink does not stream cooldown changes.

Plans skip locked recipes and limit crafts to reported charges. When a timer expires, the planner estimates one recovered use. Check shared cooldowns in game before committing materials. A recipe that has never shown a timer or charge limit may have an undetected limit. Older snapshots and clients without cooldown data show unknown availability.

## Live market scans

For a character already synced once, keep the updated desktop running and GoblinLink on. Run `/goblin scan` at the AH as usual. Wait for scan completion before leaving the AH. Keep the inventory and market bars uncovered until the desktop confirms receipt. You can keep playing. Reloading, logging out or disabling the link ends transmission. Use `/reload` for an immediate disk sync instead.

During a transfer, the desktop shows a progress bar and the percentage received below the scan age. It keeps previous prices until it has verified the entire scan and listing count. **Auto** follows the received house. A pinned character or house stays selected. Duplicate scans from disk or replay do not add duplicate history. Transfers send grouped offers, including exact buyouts, stack sizes and copies. New item names and vendor metadata may still require a disk sync.

- `/goblin link market` replays the current house's saved scan, or the latest scan outside the AH. It never requests another scan.
- `/goblin link status` shows sender progress. Each pass includes recovery pages. A second pass sends automatically because WoW cannot see the receipt. A 3840-pixel-wide window sends ten pages per update. The second pass shifts pages along the bar to tolerate a covered segment. Actual times depend on scan size, frame rate and dropped pages. The maximum encoded size is 5,111,808 bytes.
- `/goblin link stop` ends the market transmission and leaves inventory running. Use it after desktop confirmation to skip the remaining repeat.

## Auction experiments in desktop chat

Post normally in WoW. After the addon saves with `/reload` or logout, tell GoblinGPT ?I posted five Tin Ore for 2g total as an experiment. Call it Five Ore.? You can also start the message with `/experiment`. If several auctions fit, pick one from the candidates. If the post is missing, check your Auctions tab, save again and ask in the same chat.

Type `/experiment` alone for a local report. To tag a specific listing directly, use `/experiment #123456 Five Ore` with its actual auction ID. Repeat the label on later attempts to group them. Use `/experiment #123456 -` to remove a tag. These commands affect only the local database. Tags follow the character across chats and houses for the retained 60-day history.

Ask ?How did Five Ore do?? or ?Compare Five Ore with my single stacks.? The report includes observed posting terms, the latest available pre-posting price and supply for the same house, and subsequent evidence. Visit the Auction House and mailbox normally and save again to update results. A missing listing stays unresolved. Mail without an auction ID can suggest a match, and ambiguous receipts stay separate. Collection amounts can include deposit refunds. Net invoices exclude lost deposits and material costs.

## Waylaid Crates

GoblinGPT includes Crationeer's 30 crate definitions and live auction lookups. Disable standalone Crationeer in the character's AddOns list and reload to use the integrated tooltip. When both load, Crationeer handles tooltips to avoid duplicate auction queries.

Hover over a supported crate to check bag shortages. At the auction house, each row quotes the entire requirement. **Remaining cost** prices only missing units, accounting for whole stacks and available commodity tiers. Live quotes are cached for the current auction house visit. Use `/goblin crates` to check pending lookups.

The desktop **Crates** report uses the last synced auction scan. It lists held crates first, then orders by the cost of completing one crate. Ask “Which crates use Mountain Silversage?” or “What should I buy for crate 248696?” Each estimate uses the same inventory independently. Scan listings may include your own auctions. The calculation excludes crate purchase costs and turn-in rewards.

## Screenshots

Drag one PNG, JPEG, BMP, GIF or TIFF file onto the message box. Only the first frame is sent. Alternatively, copy an image or capture part of the screen with **Win+Shift+S**. Press **Ctrl+V** in the message box or click the paste-image button. Review the thumbnail, add an optional question and press Enter. A second image replaces the first. Use **Remove** to discard it before sending.

Click a draft thumbnail to inspect the original before sending. Sending shares the full-resolution image with ChatGPT. Crop out private information first. Unsent images stay in memory per chat.

GoblinGPT saves a JPEG preview locally with each new image message (quality 85, longest edge up to 1280 pixels). Click the thumbnail in chat to enlarge it and press Esc to close. Previews expire with their messages after 60 days, including in archived chats. Older messages with only an attachment marker have no saved image. Follow-ups use text history only. Paste the image again if you need the model to inspect it on a later turn.

## Controls and privacy

Opening the auction house prompts you only when the cooldown has expired. After WoW reports a blocked SetPreferredGamepadInteractTarget action, GoblinGPT switches that character to chat prompts and stops automatically opening and closing the scan panel. Use `/goblin scan` directly or `/goblin status` to open the panel. Scan completion and sync reminders appear in chat. Type `/goblin status` for the movable panel. **Scan AH** waits for the server, then shows progress while reading listings. Typing `/reload` in chat saves the current snapshot for the desktop. Bag changes update the in-game snapshot automatically.

When the full panel is closed, a small click-through window shows the wait for auction data, then the percentage and number of listings read. The result stays visible for five seconds. Open `/goblin status` during a scan to switch to the full panel.

The addon panel and desktop chat header show the age of the last successful AH scan, updated every second. Scans are marked stale after an hour. The addon shows the current house while the AH is open and the most recently scanned house elsewhere. The desktop shows the last saved scan for the selected character and house, so its age can differ until the transfer finishes or you sync from disk.

**Inventory** lists tradable and bound items separately. **Recipes** searches learned crafts by output or ingredient. Leave the search blank for all recipes. **Prices** shows available stacks and an exact item lookup includes lowest asking prices from up to 20 recent scans and an expandable price history. **Invest** takes a budget in gold. Choose Yes to include owned materials or No to buy every ingredient at auction. Chat can also answer questions like “What can I craft with 100g using only purchased materials?”

**Pin** keeps the window on top. **Plan** uses the selected item or All materials. **Adjust** changes a working bag count, or the gold budget in copper with All materials selected. Reset, fee or price mode changes, switching characters and a new snapshot discard edits. Chat alone does not apply transactions.

Use **New chat** to start a conversation. Open the thread menu to settle or archive it. Reading keeps a settled chat in place. Sending returns it to Active. Archived threads are read-only until you restore them to their previous section. Use the gear for character selection, sign-in, reports, crafting and settings. The sidebar folds away in narrow windows.

While WoW Forever runs, the sidebar shows the selected character. Close the game to browse all characters. Opening a different character’s chat offline leaves the gameplay selection intact. Hover over a thread’s age or focus it with the keyboard to settle it. Replying reopens it.

## Analytics

- Ask “Should I stock up on Firefin Snapper?”, “Show my recent sales”, “Which of my recipes have been profitable?” or “Find short-term flips.” Expand a price result for a chart and sortable scan table. Compare a newer import without changing the original reply.
- Keep the desktop open at the AH. Full scans require your approval each time. The [replication API](https://warcraft.wiki.gg/wiki/API_C_AuctionHouse.ReplicateItems) has a 15-minute account-wide cooldown. GoblinGPT counts from each observed request, including requests from other addons and attempts that time out. It never retries automatically. Empty or interrupted scans retain the previous market. Complete markets reach the desktop via GoblinLink or on reload or logout. The addon keeps the current and previous batch of scans. Missing more saves can leave gaps.
- The local SQLite database in %LOCALAPPDATA%\GoblinGPT\ledger.sqlite retains 60 days of per-character economic data and chats. Price settings apply to the full available history. Verify stack vs unit prices and the AH cut. Existing scans may include your auctions.
- Valuation uses hourly median asks. It requires at least a day of observations. The 1, 7 and 30 day medians have weights of 3, 2 and 1. The first weight rises to 6 when prices are falling, supply spikes or prices vary widely. Personal receipt prices contribute only to legacy untagged valuations. These are heuristics. Flip quantities use affordable whole stacks, cheapest per unit first, with known short deposits reserved. Supply drops are weak evidence of demand.
- Mail invoices are recorded on observation. Identical invoices may be ambiguous. FIFO estimates match earlier purchases to later sales in order. A bag or money change near a vendor, mailbox, loot or trade is contextual evidence. It cannot establish the source on its own. Craft reports distinguish standard recipe quantities from recorded output. A later sale of the same item does not identify a particular craft.
- Chat uses ephemeral Codex sessions with recent messages and thread highlights. ChatGPT receives prompts, images, context, and requested results. The built-in web search remains disabled. A custom web_search tool fetches recent staff posts from Blizzard’s US Forever hotfix thread and announcements from Kaivax in the Forever forum. It searches locally and returns links. Coverage is partial. A missing result cannot rule out a change.

Plan and Invest use unbound items in your bags and last recorded character bank by default. Clear **Include bank in Plan and Invest** to exclude stored materials. Both use supported learned recipes. Minimum yield is assumed. Missing buyout prices exclude recipes. **Plan** starts from owned materials. **Invest** also considers crafts funded entirely by auction purchases. Both buy complete stacks and cap each recipe at 10,000 crafts. Large markets can hit the solver time limit. In that case Invest compares the available solution with single-recipe plans and labels the result. Profit assumes every output sells at the lowest observed ask after the selected cut. Vendor prices, cooldowns, quality choices and future demand are outside the calculation. Check availability and prices before spending gold.

## Neutral and faction auction houses

Check the house shown in the addon when you open the AH. The addon recognizes the classic capital maps and the zones containing Booty Bay, Gadgetzan and Everlook. At an unknown location, choose `/goblin neutral` or `/goblin faction`. These commands also override detection for the current visit before a scan starts. The 15-minute full scan cooldown is shared. After scanning each house, wait for desktop confirmation or use `/reload`.

Select the house and character together in the desktop dropdown. Each house has its own latest listings, history and chats. Both use your current bags, gold and recipes. Earlier untagged scans stay under **Unknown**. Mail outcomes are character-wide. Receipt prices stay out of house-specific valuations. Ask for an exact item's prices to compare the latest asks.

The 5% faction and 15% neutral sale cuts are editable defaults remembered separately. Ask for inventory or prices to see the game's short, medium and long deposit quotes for one tradable bag item when available at scan time. Check the posting window for the actual stack deposit. Plans reserve known upfront deposits on additional output. Unknown deposits and unobserved losses are excluded, so verify cash before buying.

### Sell-through and deposit risk

Open the mailbox before collecting auction mail, then use `/reload`. Choose **Market tools → Sell-through** for the 20 items with the most observed outcomes or ask for an item by name. The 60-day estimate divides sold units by sold plus expired units for this character across both houses. Cancellations are shown separately. Open auctions, missing mail, unrecognized mail subjects and unmatched items can bias the estimate. A disappearing listing never counts as a sale.

After five sale or expiry records for an item, estimates deduct the selected house's short deposit times expired units divided by sold units, rounded up to a copper per sale. The model assumes individual short listings and eventual sale. A successful listing returns its deposit. Five or more outcomes with no sales exclude that item from flip and craft output recommendations. With limited data, compare the one-expiry scenario in the flip report before investing.

The selected house is the default for plans and flips. For an optional trip, ask “Find cross-house trades from this AH.” This compares one whole stack per item against the opposite house's ask, cut and available deposit quote. Both scans must be less than an hour old. Estimates exclude travel costs and time.

## Character bank

Open your character bank and wait for the strip to transmit it. For a disk backup, type `/goblin sync` while it is open and `/reload` to save. Ask “How much leather is in my bank?” The model can use `bank`, `bank leather` or `bank 2318` to see the last recorded counts and capture time. Bound items are listed separately. Plans use carried items first and list what to withdraw. Refresh the bank after moving items. For crafts using only carried materials without purchases, ask ?What can I craft with what I have right now?? Chat uses `now all` for that request and `carried combined` when auction purchases are allowed but bank access is unavailable. Guild and account storage are excluded.

## Auction house to vendor

Ask “Which stacks can I buy below vendor value?” or “What does a vendor pay for Copper Ore?” The `vendor` tool looks up an exact name or item ID. An empty search ranks profitable stacks at the selected house by gain per stack. NPC sales have no auction cut.

Run a fresh AH scan with the updated addon and type `/reload`. The addon reads NPC sell values for auction and bag items from the game. Missing values are excluded and counted separately from known zeroes. Listings can disappear or belong to you. Check the stack price, item variant and vendor payout in game before buying.

## Windows build

The active companion is C# with WPF, HiGHS and Microsoft.Data.Sqlite. Install the x64 .NET 10 Desktop Runtime and Codex for Windows. Keep the entire published folder together. Python is unnecessary for building or running this version. The original Python sources are retained as a reference.

To build, use the .NET 10 SDK. The private development SDK on the original PC is in %LOCALAPPDATA%\GoblinGPT-Dev\dotnet. Copy the GoblinGPT addon folder to _forever_\Interface\AddOns. The desktop app watches the standard WoW Forever folder under Program Files (x86).

```powershell
dotnet publish Desktop -c Release -o dist\Desktop
dotnet dist\Desktop\GoblinGPT.dll --test
.\dist\Desktop\GoblinGPT.exe
```

The offline tests use temporary snapshots and a separate database. Add `--live` after `--test` to send two sample questions through your signed-in Codex account. This uses your Codex allowance. The optional `--preview preview.png` command renders a fictional demo window.

The upgrade migrates the existing ledger.sqlite database once. Close the old companion before launching the new one. The shortcut should target %LOCALAPPDATA%\GoblinGPT\App\GoblinGPT.exe.

## Release checks

Run `--test` for isolated migration, retention, import and valuation tests. Use `--test --benchmark <saved-file>` to import an export into a temporary database and replay a one-item 60-day fixture. Use `--test --research` to check the public Blizzard feeds and `--test --tools` to check Codex tool registration without sending a question. Run `test_economy.lua` from the repository root in Lua 5.1 for mocked addon tests. Set Lua global `exportFile` to a temporary filename before loading the test to save its fixture, then run `--test --journal <fixture>` to verify desktop import.

Before relying on recommendations, compare one known stack with the game, verify scan cooldowns, and review a known buy and sale against their invoices after two mailbox visits. Check partial stacks, cancellations, fees, expired listings, a craft and a gathering session against the corresponding reports. Some events vary by client and may be unavailable.
