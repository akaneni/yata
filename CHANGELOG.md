# Changelog

What changed in each version of Yata. The full notes (installing, checking the file and known limitations) are on [GitHub releases](https://github.com/akaneni/yata/releases), in Portuguese.

## 0.10.0 — 2027-01-01

- **Notch size.** In **Settings → General**, pick Small, Medium or Large. It scales the whole notch, text included, and the raven and the weather icon keep even pixels at every size.
- **Max width and height.** Just below, two caps on how big the notch gets on screen, in pixels. When open, it stays big enough for its pages, and a long notice ends in an ellipsis instead of being cut off. At the top of the range, the default, there's no limit.

Thanks to [flickzman](https://github.com/flickzman), who built the notch size and the caps.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.10.0)

## 0.9.0 — 2026-12-10

- **Month view in the Agenda.** The button next to ↻ switches between the list and a month grid, with a dot on the days that have events. Click a day to see its events, and use the arrows or the mouse wheel to change month. Yata remembers which view you picked.
- **More days in the list.** The Agenda now goes day by day to the end of next month, instead of only today and tomorrow. Other months are read only when you browse to them. Still read-only, and kept in memory only; the [privacy policy](https://getyata.app/privacy) has the details.
- **Quicker open and close.** The notch settles in about 60% of the time, still with a slight bounce.
- **Responsive hover.** For those who want it quicker still: the notch opens without waiting for the mouse to settle, and closes sooner. Off by default; turn it on in **Settings**, below "Open on hover after".
- **Lighter while asleep.** The sleeping Yata's "z" now rises with the raven's breathing, so the notch redraws less often while you're away.
- **Fixes:**
  - clicks just below the notch now reach the window underneath, such as a browser tab;
  - an all-day event on another day no longer shows up as if it were today;
  - with animations off, the notch opens without a frame of delay.

Thanks to [flickzman](https://github.com/flickzman), who suggested and built the month view and the quicker notch.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.9.0)

## 0.8.0 — 2026-11-05

- **Mute the microphone with Ctrl+Alt+M.** Mutes the microphone in Windows itself, so every app hears silence (Teams, Meet, Discord, game chat), even with the notch hidden. Off by default; turn it on in **Settings**, right below Ctrl+Alt+Y. Wherever the mute comes from (the shortcut, the keyboard key or Windows), Yata shows "Microphone muted" and the microphone dot turns hollow.
- **Switch players.** With Spotify and a YouTube tab open, for example, hover over the cover: **⇄** switches to the other player, which stays in the notch until another one starts playing, and **✕** takes the player out of the notch until it starts playing again. The app stays open.
- **Hide Yata.** A tray menu item takes the whole notch off the screen for a presentation or a recording; notices wait until it's back. Clicking it again, **Open Yata** or Ctrl+Alt+Y brings it back.
- **Fixes:**
  - untitled sound from a game, a notification or a clip on a page no longer hides the player that's paused;
  - dragging a file to the Shelf no longer closes the notch halfway there.

Thanks to [ShamilJafarov20](https://github.com/ShamilJafarov20), whose fork the ideas in this release came from.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.8.0)

## 0.7.1 — 2026-10-29

- **The microphone dot no longer gets stuck.** Windows sometimes doesn't say an app stopped using the microphone, and the orange dot stayed on with nobody recording. While an app is shown, Yata now checks again every few seconds.
- **The clock stays centered.** With the camera or microphone dot on, the clock moved a few pixels to the right; the notch now grows evenly on both sides.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.7.1)

## 0.7.0 — 2026-10-28

- **You can tell which agent it is.** Claude, Cursor and Codex show up with their own logo in the notch alert, the bubble and the activity list.
- **A status badge.** Done, failed and needs you now show as a small badge (✓, ✗, !) in the corner of the icon, instead of replacing it.
- **The bubble is a pill.** The source icon on one end and the ring, minutes or badge on the other, for meetings and focus too.
- **A clearer title.** An agent's activity is named after the program and the project, like `Orca · yata`.
- **AI in the privacy policy.** A new section says it plainly: Yata uses no AI model or service, and data from Google never goes to one.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.7.0)

## 0.6.0 — 2026-10-28

- **Smoother.** The notch opens, switches tabs and closes at your screen's refresh rate: on a 120 Hz monitor, opening went from about 36 to 115 frames per second, with the same memory. Closing is quicker than opening, and the notch no longer goes blank halfway through.
- **Calm motion.** **Settings → General → Calm motion** opens and closes the notch without the spring's bounce.
- **Same width on every tab.** Switching tabs only changes the height, and between tabs of the same height the notch holds still while the page slides. The lyrics moved under the player instead of widening the notch.
- **A fuller Focus tab.** Pick the task the session is for, from the Tasks tab, and tick it off right there. Beside it, today's focus against a daily goal (2 h by default, in **Settings → Focus**) and the last 7 days. The status line tells when the break comes and, with Google Calendar connected, how many sessions fit before the next meeting.
- **Polish.** Even spacing on every tab, buttons that fade in on hover and sink a little when clicked, and the Shelf in even columns.
- **Day to day:**
  - a time zone change on a trip moves the clock and the reminders right away;
  - a focus session pauses while the PC sleeps, instead of counting the sleep as focus;
  - the calendar and Google Tasks catch up when the PC wakes or the network comes back;
  - a microphone in use counts as you being there, so a call doesn't make Yata think you left;
  - a Shelf file on a drive or server that doesn't answer stays, dimmed, instead of disappearing;
  - a hand-edited or partly damaged `data.json` is fixed on load instead of keeping Yata from starting.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.6.0)

## 0.5.0 — 2026-10-28

- **Out of your calls.** Teams, Meet, Zoom, OBS and screenshots don't capture the notch, while you still see it: your next meeting, your tasks and your agent's project don't show up for others. On by default; it can be turned off in **Settings → General**.
- **The chime comes with the reminder.** A reminder that waited for a full-screen game chimes when it shows, not in the middle of the match. While your microphone is in use, or Windows asks not to be disturbed, reminders come without the chime. The chime can be turned off in **Settings → Notch notices**.
- **No late notices.** A reminder that waited and is no longer true, like "Standup in 5 min" after the meeting started, is dropped.
- **Welcome.** The first time, Settings open with what the notch can do and the choices that are yours. Water reminders now start off on new installs, and the tray menu has **Open Yata**.
- **Activities notch.** With the notch open, activities sit in a second notch beside it, each with a button to go to its window and one to dismiss it.
- **Ctrl+Alt+J** (off by default) goes to the window of what needs you and, pressed again, to the next one.
- **Safer updates.** Once Yata is code-signed, it only installs updates signed by the same publisher. The installer also checks Microsoft's signature before installing .NET.
- **Fixes:**
  - "ligar às 9h" (Portuguese for "call at 9") becomes a reminder;
  - **Join** recognizes Teams' new links and Outlook Safe Links;
  - a network hiccup no longer leaves a song without lyrics for 3 days;
  - the update button no longer gets stuck on "Downloading…";
  - an agent that works for a long time no longer drops out of the bubble.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.5.0)

## 0.4.0 — 2026-10-27

- **From the notch to the agent's terminal.** When Claude Code, Codex or a script needs you, a click on the bubble brings up the terminal or editor it runs in. You approve or deny in the tool itself: Yata never decides for the agent.
- **Settings → AI agents.** Turns the Claude Code, Cursor and Codex hooks on and off (WSL included) without editing files, backing up each config first.
- **Now, without waiting.** **Check now** looks for a new version, **↻** reads Google right away and **Update now** fetches the weather.
- The bubble no longer runs away from the mouse, and the notch opens when the mouse stops on it.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.4.0)

## 0.3.0 — 2026-10-27

- **A bubble beside the notch.** While music plays, the Pomodoro countdown and the next meeting move to a second, small notch, one thing at a time, by priority.
- **Activities from other programs.** `yata-cli` lets scripts, builds and downloads show their progress in the bubble.
- **AI agents in the notch.** Claude Code, Cursor and Codex show as working, waiting for you and done, one bubble per session. Only the state reaches the notch, never prompts, commands or answers.
- **Notices that aren't lost.** Reminders that come while the notch is open or in full screen wait and show one at a time.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.3.0)

## 0.2.1 — 2026-10-27

- **Update and restart.** With the new version notice on, updating takes one click: the installer comes from GitHub and is checked against its published SHA-256.
- **Google Tasks right away.** With the Tasks tab open, changes in Google Tasks show up within about 15 seconds.
- **Build provenance.** Each installer carries a record signed by GitHub that ties it to the code that built it.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.2.1)

## 0.2.0 — 2026-10-27

- **English and Portuguese**, following the Windows language or your choice.
- **Settings with a sidebar**, **Undo** when removing tasks or clearing the shelf, and choice menus.
- **Accessibility:** keyboard in Settings, names for screen readers, less motion when Windows asks for it, and more contrast.
- **A smaller installer:** from 6 MB to about 2.6 MB.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.2.0)

## 0.1.1 — 2026-10-26

- **Google Calendar and Google Tasks**, left out of 0.1.0.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.1.1)

## 0.1.0 — 2026-10-26

- First version: media from any player with synced lyrics, system notices, camera and microphone in use, Focus, Water, Tasks, Shelf, Weather, and Yata, the raven who brings your reminders.

[Full notes](https://github.com/akaneni/yata/releases/tag/v0.1.0)
