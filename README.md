# GoblinGPT

A Windows auction advisor for WoW Forever 16001. The tiny addon collects a snapshot. The desktop window calculates options locally and can discuss them through ChatGPT using the installed Codex app server. No API key, separate Codex window or local model required. Chat uses your Codex allowance.

## First visit

1. Open GoblinGPT. Try **Plan** on the fictional demo, or ask about Firefin Snappers. Try “What if I spend nothing?” as a follow-up.
2. Enable GoblinGPT in the WoW character screen. Restart the client if it was already running when installed and the addon isn't listed.
3. Open each crafting profession and wait for its recipes to load. Visit the auction house and type `/goblin scan`. Keep the auction house open until the confirmation appears. Type `/reload` in chat.
4. The in-game panel shows your current character and realm. The desktop defaults to **Auto · last synced** and follows the newest saved snapshot. After switching characters, type `/reload` on the new character. Until then the desktop may still show the character you logged out of. Choose a character manually to stay on that character until you select Auto or restart. Chat receives the selected character and realm. Check a known stack against its in-game price. Stack buyout assumes the API returns the whole stack price. Unit buyout assumes the API returns a per-item price. Check the fee setting too. Treat these as estimates until verified.
5. Ask as many follow-ups as you like within your subscription limits. To update bags without scanning again, use `/goblin sync`. Normal logout also saves data. Use `/goblin reset` after dropping a profession, then reopen the professions you kept.

## Waylaid Crates

GoblinGPT includes Crationeer's 30 crate definitions and live auction lookups. Disable standalone Crationeer in the character's AddOns list and reload to use the integrated tooltip. When both load, Crationeer handles tooltips to avoid duplicate auction queries.

Hover over a supported crate to check bag shortages. At the auction house, each row quotes the entire requirement. **Remaining cost** prices only missing units, accounting for whole stacks and available commodity tiers. Live quotes are cached for the current auction house visit. Use `/goblin crates` to inspect the lookup log.

The desktop **Crates** report uses the last synced auction scan. It lists held crates first, then orders by the cost of completing one crate. Ask “Which crates use Mountain Silversage?” or “What should I buy for crate 248696?” Each estimate uses the same inventory independently. Scan listings may include your own auctions. The calculation excludes crate purchase costs and turn-in rewards.

## Screenshots

Drag one PNG, JPEG, BMP, GIF or TIFF file onto the message box. Only the first frame is sent. Alternatively, copy an image or capture part of the screen with **Win+Shift+S**. Press **Ctrl+V** in the message box or click the paste-image button. Review the thumbnail, add an optional question and press Enter. A second image replaces the first. Use **Remove** to discard it before sending.

Sending shares the image with ChatGPT. Crop out private information first. GoblinGPT keeps unsent images in memory per chat and stores only an attachment marker alongside the message in its local transcript. Paste the image again if you need the model to inspect it on a later turn.

## Controls and privacy

Open the auction house or type `/goblin status` for the movable panel. **Scan AH** waits for the server, then shows progress while reading listings. Typing `/reload` in chat saves the current snapshot for the desktop. Bag changes update the in-game snapshot automatically.

**Inventory** lists tradable and bound items separately. **Recipes** searches learned crafts by output or ingredient. Leave the search blank for all recipes. **Prices** shows available stacks and an exact item lookup includes lowest asking prices across distinct scans in the last ten saved snapshots. **Invest** takes a budget in gold. Choose Yes to include bags or No to buy every ingredient at auction. Chat can also answer questions like “What can I craft with 100g using only purchased materials?”

**Pin** keeps the window on top. **Plan** uses the selected item or All bags. **Adjust** changes a working bag count, or the gold budget in copper with All bags selected. Reset, fee or price mode changes, switching characters and a new snapshot discard edits. Chat alone does not apply transactions.

Use **New chat** to start a conversation. Open the thread menu to settle or archive it. Reading keeps a settled chat in place. Sending returns it to Active. Archived threads are read-only until you restore them to their previous section. Use the gear for character selection, sign-in, reports, crafting and settings. The sidebar folds away in narrow windows.

Each character has separate threads. Earlier history appears in one conversation per character. Goblin GPT keeps full transcripts, short local extracts from older messages and up to ten game exports per character in %LOCALAPPDATA%\GoblinGPT\ledger.sqlite. Each question starts an ephemeral Codex session with recent messages and older highlights. ChatGPT can request past messages by keyword within the selected thread and query game data. These requests share the matching data with OpenAI. Sign-in is managed by Codex. Close the companion before removing local history.

Plans use unbound bag items and supported learned recipes. Minimum yield is assumed. Missing buyout prices exclude recipes. **Plan** starts from bag materials. **Invest** also considers crafts funded entirely by auction purchases. Both buy complete stacks and cap each recipe at 10,000 crafts. Large markets can hit the solver time limit. In that case Invest compares the available solution with single-recipe plans and labels the result. Profit assumes every output sells at the lowest observed ask after the selected cut. Bank stock, vendor prices, cooldowns, quality choices, deposits and demand are outside the calculation. Check availability and prices before spending gold.

## Windows build

The active companion is C# with WPF, HiGHS and Microsoft.Data.Sqlite. Install the x64 .NET 10 Desktop Runtime and Codex for Windows. Keep the entire published folder together. Python is unnecessary for building or running this version. The original Python sources are retained as a reference.

To build, use the .NET 10 SDK. The private development SDK on the original PC is in %LOCALAPPDATA%\GoblinGPT-Dev\dotnet. Copy the GoblinGPT addon folder to _forever_\Interface\AddOns. The desktop app watches the standard WoW Forever folder under Program Files (x86).

```powershell
dotnet publish Desktop -c Release -o dist\Desktop
dotnet dist\Desktop\GoblinGPT.dll --test
.\dist\Desktop\GoblinGPT.exe
```

The offline tests use temporary snapshots and a separate database. Add `--live` after `--test` to send two sample questions through your signed-in Codex account. This uses your Codex allowance. The optional `--preview preview.png` command renders a fictional demo window.

The replacement uses the existing ledger.sqlite schema. Close the old companion before launching the new one. The shortcut should target %LOCALAPPDATA%\GoblinGPT\App\GoblinGPT.exe.
