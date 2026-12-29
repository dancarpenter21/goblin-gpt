# GoblinGPT auction analytics

Build enough history for GoblinGPT to advise on the full range of gold-making decisions, including when to stock up on materials. Keep collecting data during ordinary sessions even when the player only wants quick advice about their bags.

Today the player gathers materials during a session, then asks GoblinGPT how to maximize profit from what is in their bags. That works well without history. The player wants to spot opportunities beyond the materials they happened to gather.

## In scope

### Chat and character selection

- Preserve the simple chat interface. Keep routine bag advice concise and show interactive charts and tables within relevant answers. Use conversational follow-ups and avoid new persistent controls.
- Use compact thread cards in the left sidebar, following the supplied T3 Code examples. Show the character name at upper left and relative time since the last message at upper right (for example, `1m`). Put the conversation title in bold below and truncate long titles with an ellipsis.
- While WoW runs, show only threads for the [currently selected character](./Desktop/MainWindow.cs#L92), including the existing Auto selection based on the last sync. When WoW closes, show threads across characters by recent activity for browsing and demos. Switch automatically without adding a toggle. Each thread stays tied to its own character.
- Keep offline browsing separate from the saved gameplay selection. When WoW starts, restore the manually selected character or resume Auto with the latest sync. Never carry a thread into another character’s context.
- On hover over the timestamp or keyboard focus, reveal **✓ Settle** in the same space with a “Settle thread” tooltip. Keep the title stationary. Move only that thread to Settled and preserve the [existing behavior](./Desktop/Store.cs#L134) that reopens it on reply.
- Collect silently without reminders. Keep the [existing Sync button](./GoblinGPT/GoblinGPT.lua#L43), reload, and logout workflow. Mention stale data in an answer only when it affects the decision.
- Preserve the original recommendation and scan time when newer data arrives. Flag the update and offer Refresh and Compare without overwriting the earlier result. Apply the 60-day limit to supporting analytics.
- Keep every character independent, even on the same realm. Use only the selected character’s scans, inventory, professions, gold, and ledger for analytics and advice. Never suggest transfers between characters.

### Collection and retention

- Apply a strict rolling 60-day window to all analytics and economic records, including scans, summaries, patch history, transactions, crafting, and gathering. Expire records by event time and exclude expired data from calculations and reimports.
- Apply the same 60-day cutoff to chat messages and recommendations. Rebuild summaries from retained messages so recall cannot recover expired content. Keep recent messages in ongoing conversations.
- Prompt on Auction House open only when the 15-minute account cooldown has expired. Require an explicit request for every full scan. Save each completed scan to track price trends and spot opportunities to stock up.
- Restrict GoblinGPT’s `web_search` tool to WoW Forever sources. If those sources do not cover a question, say what remains unverified. Do not fill gaps with information from other versions or servers.
- Keep a full economic ledger wherever the game exposes the activity. Record AH purchases, listings, sales, expirations, cancellations, deposits, and fees to measure actual returns.
- Record vendor transactions, player trades, and mail transfers wherever observable.
- Passively record gathered items, quantities, timestamps, and locations where available. Leave farming timers and gold-per-hour estimates out of this release.
- Record each observed craft, materials consumed, actual output, ingredient costs, and market values at the time. Link subsequent sales where the evidence supports it.

### Profitability and buying decisions

- Estimate historical margins for every known recipe, including those never crafted. Keep these estimates separate from realized earnings.
- Show actual gold earned after expenses separately from the estimated gain over selling gathered materials raw. Recommend crafting for profit only when expected net proceeds after extra costs and fees beat the raw sale.
- Collect data to support decisions about gathering, crafting, selling, holding, and flipping. The player can request a broader analysis when needed.
- Show all identified opportunities, from conservative purchases to speculative flips. Rank them by risk and explain the evidence and uncertainty so the player can decide.
- Prioritize opportunities likely to return gold within a few days. Keep longer holds visible at lower priority.
- Estimate how readily an item might sell from supply changes across scans, price recoveries, and confirmed personal sales. Keep speculative opportunities visible with a warning when demand is uncertain. Never count a vanished listing as a confirmed sale.
- Show the estimated profitable quantity and buy price ceiling for each opportunity. Leave total spending and allocation across opportunities to the player.
- Estimate fair value using historical medians, recent trends, supply, volatility, and confirmed personal sales. Explain confidence and show each underlying benchmark separately so the player can check the estimate.
- Flag patch days and relevant hotfixes when assessing prices. Explain which changes could affect supply or demand and distinguish possible effects from observed market shifts.

## Patch-aware analysis

Use confirmed effective dates from WoW Forever announcements. The [team’s December update](https://us.forums.blizzard.com/en/wow/t/a-letter-from-the-wow-forever-team/2455660/1) gives no fixed two-month schedule. [Cooking hotfixes](https://us.forums.blizzard.com/en/wow/t/wow-forever-hotfixes-december-18-2026/2403040/15) illustrate how item demand could change between major releases.

For affected items and ingredients, show prices before and after the change separately. Give recent observations more weight and lower confidence until enough new scans arrive. Treat announced changes as scenarios until they go live.

## What the data can tell us today

The [desktop price history](./Desktop/Store.cs#L57) uses the last ten exports per source. Bag updates can crowd out older scans. It shows the lowest asking price, even when only a few units are available at that price.

The [addon](./GoblinGPT/GoblinGPT.lua#L133) records stack sizes and buyouts, so we can estimate what a whole batch would cost. A listing can disappear because it sold, expired, or was canceled.

The [crate lookup](./GoblinGPT/Crates.lua#L83) waits during a full scan. Verify the full scan cooldown on WoW Forever and check that repeated scans leave time for player searches.

## Open task — Check personal auction results during AH scans

The harness should answer “What sold, what came back, and how much did I earn?” for the selected character. The [addon](./GoblinGPT/Economy.lua) already reads observed auction mail, and the [advisor](./Desktop/Advisor.cs) exposes individual ledger entries through `events` and aggregate counts through `sellthrough`. Coverage on WoW Forever still needs verification.

Prefer the AH as the primary source if WoW Forever exposes completed auctions. The [market scan](./GoblinGPT/GoblinGPT.lua#L306) reads listings. A listing disappearing between scans cannot establish what happened to it.

- [ ] Test a known sale, expiry and cancellation. Check which explicit results the AH exposes before opening mail, after collecting it and on a later scan. Record how long results remain visible and whether stable auction IDs, quantities, fees and proceeds are available.
- [ ] During each user-requested scan, read available personal results alongside market listings. Preserve the existing scan cooldown and save valid market data even if personal results are unavailable.
- [ ] Use mail to fill gaps or verify AH results. Reconcile overlapping evidence without counting proceeds twice or merging distinct identical sales.
- [ ] Verify that the harness reports item, quantity, outcome and net proceeds where known, identifies the evidence, and marks missing or ambiguous results unknown. Keep mail without a house identifier character-wide.

**Pass when** after a scan and sync, the harness reports every outcome confirmed by the AH without requiring a mailbox visit. Repeating the scan, collecting mail and reimporting the data leave each confirmed result counted once. A listing that disappears without confirmation stays unresolved.

## Storage and recovery

GoblinGPT will be open during AH visits. Keep scans since the last save plus the previous saved batch in the addon. The desktop imports at startup and after saves, deduplicates repeated records, and keeps 60 days in the [existing SQLite database](./Desktop/Store.cs#L10). No separate service is required.

The addon cannot confirm desktop receipt. Verify that skipping one import and reading the next save recovers both batches exactly once. Several missed saves can leave gaps. Detect missing sequences and disclose gaps when relevant. Size the smaller non-AH event buffer separately.

## Expected flow for a stock-up question

1. The addon queues each completed scan and economic event until the next save. The desktop imports each record once, even if later saves repeat it.
2. For “Should I stock up on Iron Ore?”, the desktop calculates the cost of available stacks, compares recent prices and sales, and reports scan age and gaps. The advisor checks relevant WoW Forever changes and explains the buy ceiling and risk.
3. If a later scan puts ore above that ceiling, “Is this still worth it?” compares the two results and explains what changed. Once supporting data expires, a fresh analysis uses only retained records.

## Implementation roadmap

### 1. Prove that multiple scans survive one save

Start with two manual scans and a bag update before one reload. The [addon](./GoblinGPT/GoblinGPT.lua#L154) currently replaces the first scan. Keep the latest snapshot for existing bag advice and add a versioned journal to [per-character SavedVariables](./GoblinGPT/GoblinGPT.toc#L7). Give each record a stable ID, event time, type, and payload. Keep identical scans taken at different times distinct.

Extend [Store.Import](./Desktop/Store.cs#L57) to validate the whole export and commit it in one SQLite transaction. Key records by character and record ID. Keep scan metadata, price levels with stack sizes and counts, and economic events separate. Preserve raw buyouts and the verified pricing convention. Retain distinct usable legacy scans with known dates. Avoid storing repeated copies of the journal in snapshot history.

**Pass when** replaying the export twice still gives exactly two scans and one current bag state. A partial write leaves the last good import intact. Two characters with matching item IDs stay isolated. Test the 60-day boundary on startup, import, and during a running session. Expired records cannot return through a later save.

### 2. Automate collection and verify the ledger

Use one scan at a time. Respect the cooldown, yield to player and crate searches, and cancel on close. Never retry automatically. Distinguish incomplete scans from verified empty markets.

Verify what client build 16001 exposes using controlled purchases, postings, cancellations, expirations, sold mail, vendor trades, gathering, and crafts. Record evidence and link related events. Count a sale and its proceeds once. Leave missing costs or uncertain sources unknown.

**Pass when** a repeated mailbox visit creates no duplicate income, interrupted scans leave prices intact, and real stack prices match the game. Measure save size, reload time, and missing records with the desktop closed. Flag gaps affecting advice.

### 3. Calculate opportunities locally

Extend the [desktop ledger](./Desktop/Ledger.cs#L97) with per-character, time-bounded queries. Calculate in copper using whole available stacks, fees, and observed supply. Group observations by time before computing benchmarks so bursts of scans do not dominate. Keep confirmed returns separate from estimated margins. Use historical recipe versions where known.

**Pass when** a cheap single unit cannot make a costly batch look profitable, a missing sale price stays unknown, and a patch affecting one ingredient reduces confidence only in related estimates. Replay historical decisions using only information available at the time. Check estimated price recovery separately from actual sales.

### 4. Connect chat and research

Give the [advisor](./Desktop/Advisor.cs#L39) read-only tools for history, opportunities, and WoW Forever research. Bind each request to the thread’s character and scan time. Return quantities, ceilings, evidence, uncertainty, and source dates. Enforce source restrictions before returning search results. Keep character data out of web queries.

**Pass when** chat totals match the ledger, unsupported patch claims stay unverified, and local analysis still works if search fails. Test switching characters during an answer.

### 5. Integrate answers and sidebar

Render structured results in the existing desktop chat. Keep the original answer and compare later imports on request. Store the gameplay selection separately from offline browsing. See the sidebar checks below.

**Pass when** the existing [desktop tests](./Desktop/Program.cs#L13) and new replay tests pass, ordinary bag advice remains concise, and expired messages disappear from recall, summaries, and interactive results. Benchmark a simulated 60-day history and check the full workflow in game before release.

## First upgrade

Clear all existing GoblinGPT conversations, including archived threads, [legacy history and cached summaries](./Desktop/Store.cs#L21), once during the upgrade. Preserve settings, character information, and usable market snapshots within the 60-day window. Timestamp new messages.

Test migration on a fixture. Apply the change and schema version together in one transaction. Verify that restarting preserves new conversations and cannot restore old ones.

## Sidebar acceptance checks

- Select character A during play, close WoW, open B’s chat, then launch WoW again. Only A’s threads appear. B’s conversation stays with B.
- Repeat with Auto selected. Opening B’s chat offline leaves Auto enabled. A later sync switches to the newly synced character.
