# Goblin GPT chat and threads

Give Goblin GPT a chat view inspired by T3 Code. Keep the controls focused on conversations so people can find and manage their threads easily.

## In scope

- Use the T3 Code layout and subtle Warcraft-inspired theme from the approved mockup, with dark panels, gold accents, and goblin green highlights.
- Show only the selected character's Active, Settled, and archived threads. Switch all three lists together when the character changes.
- Keep AI memory separate for each thread and preserve it across app restarts.
- Give the assistant recent messages, summaries of older exchanges, and a way to search the full history of the current thread for exact details.
- Move settled threads out of the active list into a collapsible Settled section.
- Keep a thread settled when someone reads it. Move it back to Active when they send a new message.
- Let users read archived threads. Require an explicit Restore action before they can send another message.
- Restore each thread to the section it occupied before archiving, either Active or Settled.
- Keep the thread sidebar, conversation, and message box in the main view.
- Move inventory, crafting, market settings, character selection, sign-in, and window preferences into a menu or secondary panel.

## Starting point

The original Windows companion showed the latest 30 messages per character. The active app uses [WPF](./Desktop/MainWindow.xaml), [SQLite](./Desktop/Store.cs), and the [Codex app server](./Desktop/Advisor.cs).

## Approved visual direction

Use the [interactive chat mockup](./goblin-chat-mockup.html) as the visual reference. Sample conversations and Reset demo belong only to the mockup.

Use muted gold for section headings and thin borders, goblin green for the selected thread and Send button, and warm white for conversation text. Keep decorative details around the edges so long replies remain easy to read.

Place New Chat above the active list and a link to Archive below Settled. Let users collapse the sidebar in narrow windows. Put Settle and Archive in each thread's menu.

## Storage and memory

Preserve existing history in message order as one conversation per character or demo.

### Conversation memory

Store full transcripts and summaries locally in SQLite. Bind each request, history search, and reply to the character and thread selected at send time. Use the latest inventory snapshot for current quantities.

## Verification

- Check the chat at the original 465 × 655 window size and at a wider size. Confirm that the message box stays accessible and the secondary tools remain reachable.
- Upgrade a copy of an existing database twice. Check for missing, duplicated, or reordered messages.
- Record different margins for the same item in two threads and on another character. After a restart, ask for an older margin omitted from the summary. Verify that search returns only the original thread's messages.
- Settle, archive, and restore a thread. Verify that reading leaves it settled and sending returns it to Active.
- Switch threads while waiting for a reply. Verify that the answer appears only in the original thread.
