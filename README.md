# ShredSaber

### Endless workout mode for Beat Saber

Pick a duration and ShredSaber keeps feeding you songs from your downloaded library — shuffle-style, with workout-friendly quality of life: failures don't end your session, song selection keeps track of your performance, and the session always lets your current song finish.

> ShredSaber is built on [Shaffuru](https://github.com/kinsi55/BeatSaber_Shaffuru) by Kinsi55 (MIT License) — huge thanks to the original author. This is a modified fork with its own identity and feature set; the donate button in the setup menu supports Kinsi55.

### Features

- Filter the song pool in various ways (playlists, NPS / NJS / BPM limits, upload date, ranked only)
- Jumpcut: songs can start and end at a random point instead of playing in their entirety
- **Skip failed songs** instead of ending the session (Map Transition settings) — after a fail the current music stops, notes dissolve, and there is a ~10 second breather before the next song starts. The session only ends if there is no song available to switch to
- The session always lets the currently playing song finish, even if your picked duration runs out mid-song
- Song selection keeps track length in mind near the end of a session (Queue settings) — a song that would make the session run more than the configured overtime past its timer is not started
- **Performance-ordered song selection** (Queue settings) — every song tracks its completion rate across sessions: songs you clear get replayed earlier, songs you failed are deprioritized until you clear them again
- Inspect and edit per-song pick weights in the menu (Queue settings — "View / edit song weights") — manual overrides (e.g. 2 = twice as likely, 0.5 = half as likely, 0 = never picked) replace the completion-rate weight while performance ordering is on
- Testing toggle to turn performance recording off (Queue settings) — test plays don't touch your completion rates
- **Floating session info panel** under the score multiplier gauge (Misc settings) — current song with timer and stats, session timer, approximate end time, played/queued counts, and progress bars
- **Next-song title splash** in front of the player whenever a new song switches in (Misc settings) — song name, author and difficulty
- **Final Boss mode** (Misc settings) — when the session timer runs out and the last song finished, a BOSS BATTLE splash announces one of your failed songs as a final boss battle instead of ending the session. Beat it and the session ends, fail it and you are done for (with no failed songs available, the session ends as usual)
- Chat requests (ChatPlex / ChatCore): viewers can request songs with `!sr [bsr id] ([Difficulty]) ([Time])` — requests must still match your configured filters, and missing songs can be downloaded on the fly
- Compatible with JDFixer / NJSFixer preferences

## Install

1. Grab the latest `ShredSaber-*.zip` from [Releases](https://github.com/lmcnjmiller/ShredSaber/releases)
2. Extract `ShredSaber.dll` into your Beat Saber `Plugins` folder (remove any older `Shaffuru.dll` / "Nicks Mod" install first — they are the same mod under an old identity)

**Make sure to not use any mods that disable score submission** (e.g. "PlayFirst") as that can softlock the session at level end.

### Requirements (all available in ModAssistant)

- **SongCore**
- **SiraUtil**
- **BeatSaberMarkupLanguage**
- **SongDetailsCache**
- **ChatPlex** or **ChatCore** (optional — only needed for chat requests)
- **BeatSaberPlaylistsLib** (optional — only needed for playlist filtering)

## How to Play

Click the **ShredSaber** button in the Main Menu, configure the settings as you please and hit Play. It tells you how many maps fit your filters, lets you pick a session length, and off you go.

On first launch after upgrading from the old "Nicks Mod"/Shaffuru build, your settings are migrated automatically (performance data starts fresh).

## Limitations

- If a map has any requirement *other than Mapping Extensions* it cannot be played, with the exception of Chroma — Chroma maps load but Chroma doesn't function
- Score submission doesn't happen (it's a workout, not a leaderboard)
- Some counters / mods don't like this (e.g. "Notes left" and "PB" displays will show garbage)

## Credits & License

MIT License — Copyright (c) 2021 Kinsi (original Shaffuru). See [LICENSE](LICENSE).
ShredSaber modifications copyright (c) 2026 lmcnjmiller.