# Shaffuru
### シャッフル | Shuffle in Japanese

Endless Mode evolved. You pick a duration to play for and it keeps feeding you songs that you have downloaded in a random order.

### But there is more!

- You can filter the songs that should be in the map pool in various ways (Using a Playlist, Using NPS / NJS Limits and more!)
- You can make songs start and end at a random point instead of playing through its entirety! This was formerly called CHAOSMOD and is what this mod started out as
- You can skip songs you fail instead of ending the session (Map Transition settings) - the next song is played seamlessly, the session only ends if there is no song available to switch to
- The session always lets the currently playing song finish, even if your picked duration runs out mid-song
- Song selection keeps track length in mind near the end of a session (Queue settings) - a song that would make the session run more than the configured overtime past its timer is not started, so the last song never overruns by a lot
- You can order the song selection by your performance (Queue settings) - every song tracks its completion rate across sessions: songs you clear get replayed earlier, songs you failed are only replayed after every other song was played until you clear them again (the "Clear queue" button resets all performance data)
- For testing you can turn performance recording off (Queue settings) - failed and cleared songs are then not recorded, so test plays dont touch your completion rates or failed songs
- You can inspect and edit the per-song pick weights in the menu (Queue settings - "View / edit song weights") - browse all your songs with their recorded clears/fails and completion-rate weight, search for a song, and set manual weight overrides (e.g. 2 = twice as likely, 0.5 = half as likely, 0 = never picked) that replace the completion-rate weight while performance ordering is on
- You can show a floating session info panel under the score multiplier gauge during a session (Misc settings) - current song with its timer and stats, session timer, approximate end time and played/queued counts
- You can show a brief title splash in front of your player whenever a new song switches in (Misc settings) - song name, author and difficulty
- You can enable Final Boss mode (Misc settings) - when the session timer runs out and the last song finished, a BOSS BATTLE splash announces one of your failed songs as a final boss battle instead of ending the session. Beat it and the session ends, fail it and you are done for (if you have no failed songs, the session ends as usual)
- You can accept requests from Twitch chat for songs to be played, and if you want to, even allow a specific difficulty (And Start time) to be requested - The request still has to match your configured filters.
- Compatible with JDFixer / NJSFixer preferences. Ideally you should set those up so you dont play with the same JD on slow and fast songs
- People can request maps that you don't have downloaded ***and they will be downloaded and queued while you are playing!***
- Multiplayer support via BeatTogher + MultiplayerCore!

## Install

For now - **Make sure to not use any mods that disable score submission** as that will softlock you once the level ends. I am not sure why yet. One of those mods would be "PlayFirst".

#### You can always find the latest Download in [the releases](https://github.com/kinsi55/BeatSaber_Shaffuru/releases)

### Requirements (All Availalbe in ModAssistant)

- **SongCore**
- **SiraUtil**
- **BeatSaberMarkupLanguage**
- **SongDetailsCache**
- **ChatCore** or **BS+ / ChatPlex** (Optional, only needed if you want Chat requests to work)
- **BeatSaberPlaylistsLib** (Optional, only needed for playlist filtering)

## How to Play

Click the Shaffuru Mod Button in the Main Menu, configure the Settings as you please and then click the Play button at the bottom. It will tell you how many maps you have that fit your configured options, give you an option to pick how long you want to play and off you go.

#### Chat Requests

As mentioned before, this can be used completely offline, but if you are streaming and want to take song requests from chat theres a builtin queue.
Songs can be requested with `!sr [bsr id] ([Difficulty]) ([Time])`. Difficulty and Time are both optional and are ignored if not permitted to be picked, so examples on how to queue a Song would be `!sr 25f ExpertPlus 4:20`, `!sr 25f 3:20` or just `!sr 25f`. Depending on the settings, difficulty and start time are automatically / randomly picked if not explicity given.

For these to work, as mentioned before, you need to have ChatCore installed and setup. Additionally, songs that are requested must currently already be downloaded.

## Multiplayer

To play Shaffuru in Multiplayer there is a couple of prerequisites for you as well as everyone else playing:

- You need the [BeatTogether](https://github.com/BeatTogether/BeatTogether#requirements) and [MultiplayerCore](https://github.com/Goobwabber/MultiplayerCore#installation) plugins
- You need the seperate Shaffuru.Multiplayer plugin from the [Releases](#Install) (**Additionally** to the normal Shaffuru)
- The person hosting the Multiplayer Lobby [must be a supporter of mine](https://github.com/sponsors/kinsi55)
	- Getting whitelisted of Shaffuru is currently a manual process - Join the Discord linked on the Sponsors page and let me know if you have sponsored me 😀👍
- Chat-Requests made in non-host players of the lobby are only respected if they themselves are also a supporter of mine

Other than that, the Multiplayer experience is supposed to be exactly the same as Solo, song filtering, requests, downloads, you name it, everything is there!

## Limitations

- If a map has any requirement *other than Mapping Extensions* it cannot be played with the exception of Chroma - Maps that require Chroma can be loaded but Chroma doesnt actually function.
- Score submission obviously isnt gonna happen
- Some Counters / Mods dont like this like the "Notes left" and "PB" display, they'll just display garbage
