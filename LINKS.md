# Bestie links

## Run it
- Start: double-click `C:\Users\elija\Downloads\Bestie\Bestie.exe`
- Build: `cmd /c "C:\Users\elija\Downloads\Bestie\build.cmd"` (asks a running Bestie to step out first)

## On the PC
- Second brain (dashboard): http://127.0.0.1:47830/brain (or right-click Mothball → second brain…)
- Phone app pairing code: http://127.0.0.1:47830/pair

## On the phone (Tailscale)
- Phone app: https://elijahman.taileb0bc0.ts.net:8445/
- Second brain: https://elijahman.taileb0bc0.ts.net:8445/brain
- Locked In screen (timer, Mothball, song on the PC): opens inside the Bestie phone app from the "LOCK IN MODE ACTIVATED" notification, or by opening the app within 90 s of a tap. Direct: https://elijahman.taileb0bc0.ts.net:8445/lockin?go=1 (needs the app's key; in Safari add `&k=<pairing key>`). Sound: /lockin.wav
- Locked In (NFC tag Shortcut): POST https://elijahman.taileb0bc0.ts.net:8445/api/control, header `X-Bestie-Key: <pairing key>`, body `{"action":"lockin"}` (`"value":"off"` stops the block, `"preview"` only says what it would do)

## Claude (since Oct 30, 2026)
- Thinks with Claude Haiku 5.5; visual explainers (the whiteboard) by Claude Haiku 5.5 too. Key: `ANTHROPIC_API_KEY` in `C:\Users\elija\Downloads\Coding Projects\learning-hub\apps\synaptic\.env`
- Whiteboard (since Nov 21, 2026): objects own boxes and every label gets a free spot (`src\VisualLayout.cs`); after explaining it asks 2-3 quick checks you answer by clicking the drawing, picking a chip, or typing in the chat (`src\VisualQuiz.cs`). Skip/close always on the board; right-click closes. Ledger features: `visual`, `visual-check` (only when a typed answer needs grading).
- Check the counted-move poses (pushups, squats, jumping jacks, bow) without running the creature: `C:\Users\elija\Downloads\Bestie\Bestie.exe --movesheet <out.png>`
- Check a saved whiteboard for overlaps without a model call: `C:\Users\elija\Downloads\Bestie\Bestie.exe --visualpng <program.jsonl> <out.png> [explain | quiz:0:ask]` (writes `<out.png>.txt` with an overlap report)
- Computer control (driving the mouse and keyboard) runs on Claude Sonnet 5.5 with the computer toolset (`src\ComputerAgent.cs`); ledger feature `computer`; each action is logged as `computer: <action>` in `C:\Users\elija\OneDrive\Documents\Bestie\.state\debug.log`.
- Try one computer task on its own (small budget, Esc stops it): `C:\Users\elija\Downloads\Bestie\Bestie.exe --computertest "<task>" <result.txt>`
- Spend ledger (every call, process `bestie`): `C:\Users\elija\Synaptic\anthropic-spend.jsonl`
- Usage page: http://localhost:3000/claude-usage.html (Synaptic must be running)
- Visual programs kept: `C:\Users\elija\OneDrive\Documents\Bestie\.state\visuals\`

## Messaging the Claude desktop app (since Nov 21, 2026)
- Say "tell claude desktop ..." / "send this to the claude app": Mothball's `message_claude_app` tool (`src\ClaudeApp.cs`).
- Sent: runs `claude -p --session-id <id>` on the Claude subscription (normal permissions: reads and answers, anything needing a yes waits in the app), then opens `claude://resume?session=<id>`, which imports the conversation into the app's Code tab. Mothball says the answer.
- Typed (fallback when the CLI is signed out): opens `claude://code/new?q=<message>&folder=<dir>`, a new Code session with the message typed in; press Enter.
- The CLI sign-in is what makes it send by itself (same one the agent office uses): `claude auth login`

## PadCode (iPad code editor)
- PadCode's Bestie tab asks Bestie here as a coding tutor: https://elijahman.taileb0bc0.ts.net:8520 (project: `C:\Users\elija\Downloads\Coding Projects\padcode`)
- It calls `POST /api/ask` with `source: "padcode"` and a `context` (open file, last run) → `Assistant.SubmitFromPadCode`. Ledger feature: `chat (padcode)`.

## LED panel (since Nov 2, 2026)
- Calendar for other apps: `GET http://127.0.0.1:47830/api/calendar?days=2` (needs `X-Bestie-Key`; 502 when the calendar can't be read)
- Mothball's `led_panel` tool (`src\LedTool.cs`) puts messages and pixel art on the LED panel through the LED Control Center: http://localhost:47952 (project: `C:\Users\elija\Downloads\Coding Projects\led-calendar`)

## Momentum focus app (since Nov 11, 2026)
- `GET http://127.0.0.1:47823/focus` (bridge port) tells Momentum what's in front of you: `front` (app), `site`, `title`, `cat` (video, social, games, school, coding...), `fresh` (false = away), `idle`, `browser` (extension connected). Only these origins get an answer, everyone else gets 403: Momentum on `localhost`/`127.0.0.1`/`[::1]` ports 5173 and 4173, and `https://elijahman.taileb0bc0.ts.net:5173`. List: `FocusPages` in `src\Bridge.cs`; data: `Behavior.Now()`.
- `POST /judge` `{goal, app, site, title, deep}` → `{ok, onTask, why, looked}`: one Claude Haiku question ("does this count as work toward the goal?"), same origin list. With `deep` it also sends the start and end of the focused tab's text (browser extension) and a 1200 px screenshot of just the front window (browser tabs and other apps); never for banking/sign-in/payment/password/health-looking pages or private windows. Answers are cached 10 minutes. `src\MomentumJudge.cs`: answers cached an hour, 20 s between calls, 40 an hour, 300 a day, plus the monthly credit cap; ledger feature `momentum` (process `bestie`).
- Momentum project: `C:\Users\elija\abbytro\momentum` (its `LINKS.md` has the rest)

## YouTube ban (since Nov 26, 2026)
- **Weekdays only (since Dec 12, 2026):** all Saturday and Sunday (this PC's clock) YouTube is open, no pass. Both sides check the day: `weekendEnd()` in `extension\background.js` (holds with Bestie closed) and `YouTubeBan.WeekendUntil` in `src\YouTubeBan.cs`. It shuts again Monday 12:00 am.
- The Bestie bridge extension (1.5.2, `C:\Users\elija\Downloads\Bestie\extension`) sends every youtube.com / youtu.be / youtube-nocookie / youtubekids page to its "YouTube is off" page (`blocked.html`). It works even when Bestie is closed.
- Never blocked (since Dec 14, 2026): `accounts.youtube.com`, the hop every Google sign-in makes to set its cookie (`/accounts/SetSID`). Blocking it broke Google sign-in. One list on each side: `YT_NEVER_BANNED` in `extension\background.js` (plus `excludedRequestDomains` in `extension\youtube_rules.json`) and `YouTubeBan.NeverBanned` (also used by lock-in and the YouTube callout).
- After editing the extension, reload it in Chrome (chrome://extensions → Bestie bridge → reload). `.state\debug.log` then shows `hello from Chrome … (extension <new version>)`.
- The only way in: right-click Bestie → settings → youtube → "ask for a pass" with an academic reason. Claude Haiku decides (`src\YouTubeBan.cs`, ledger feature `youtube-pass`). A yes opens YouTube for 5-120 min; the blocked tab jumps to the video by itself. Limits: 5 asks a day, 3 min wait after a no, 180 min a day.
- By voice or chat (since Dec 9, 2026): "hey bestie, open youtube, i need it for <class/topic/video>". Mothball's `youtube_pass` tool sends your words to the same judge and limits, then opens it on a yes. With no pass, `open_url` (and the phone's "open on PC") says YouTube is shut instead of pretending it opened.
- State and every ask: `C:\Users\elija\OneDrive\Documents\Bestie\.state\youtube.json`. Bestie sends the pass to the extension on every poll (`youtube.passUntil`).
- Private windows are only covered when "Allow in Incognito" is on for Bestie bridge.

## Starts with Windows
- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `Bestie`. Started from a Claude shell, Bestie's own "live here" toggle writes into Claude's sandboxed registry and Windows never sees it, so launch it with `Start-Process explorer.exe C:\Users\elija\Downloads\Bestie\Bestie.exe`.

## Code
- Repo: https://github.com/elijahmanlockedin112/bestie
