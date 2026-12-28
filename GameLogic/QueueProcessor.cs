using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using ShredSaber.AppLogic;
using ShredSaber.MenuLogic;
using ShredSaber.Util;
using SiraUtil.Zenject;
using UnityEngine;
using Zenject;

namespace ShredSaber.GameLogic {
	class QueueProcessor : ITickable {
		readonly MapPool mapPool;
		readonly BeatmapLoader beatmapLoader;
		readonly ISongQueueManager songQueueManager;
		readonly BeatmapSwitcher beatmapSwitcher;
		readonly UBinder<Plugin, System.Random> rngSource;

		readonly AudioTimeWrapper audioTimeSyncControllerWrapper;


		static readonly FieldInfo FIELD_PauseMenuManager_InitData_beatmapLevel = AccessTools.Field(typeof(PauseMenuManager.InitData), nameof(PauseMenuManager.InitData.beatmapLevel));
		static readonly FieldInfo FIELD_PauseMenuManager_InitData_beatmapKey = AccessTools.Field(typeof(PauseMenuManager.InitData), nameof(PauseMenuManager.InitData.beatmapKey));
		readonly PauseMenuManager.InitData pauseMenuManager_InitData;


		readonly PlayedSongList playedSongList;

		public QueueProcessor(
			MapPool mapPool,
			BeatmapLoader beatmapLoader,
			ISongQueueManager songQueueManager,
			BeatmapSwitcher beatmapSwitcher,
			AudioTimeWrapper audioTimeSyncControllerWrapper,
			[InjectOptional] PauseMenuManager.InitData pauseMenuManager_InitData,
			PlayedSongList playedSongList,
			UBinder<Plugin, System.Random> rngSource
		) {
			this.mapPool = mapPool;
			this.beatmapLoader = beatmapLoader;
			this.songQueueManager = songQueueManager;
			this.beatmapSwitcher = beatmapSwitcher;
			this.audioTimeSyncControllerWrapper = audioTimeSyncControllerWrapper;
			this.pauseMenuManager_InitData = pauseMenuManager_InitData;
			this.playedSongList = playedSongList;
			this.rngSource = rngSource;

			//songQueueManager.EnqueueSong("custom_level_F402008042EFACA4291A6633EBB6B562E4ADCD87", BeatmapDifficulty.ExpertPlus, 5, 5);
		}

		public float switchToNextBeatmapAt = 1.3f;
		bool isExecutingSwitch = false;
		// Read by LetCurrentSongFinish to not record a clear when a fail raced with the song ending
		internal bool currentSongFailed = false;

		// Length of the silence gap after a failed song (seconds): the failed song's music is
		// stopped at the moment of the fail and the next song only starts loading after this
		// pause - user request ("put 10s gap after failed song")
		const float FailGapSeconds = 10f;

		// Final boss mode (see TryStartFinalBoss): set while the boss switch is initiating /
		// loading - LetCurrentSongFinish keeps deferring the session end until the boss song is
		// scheduled, or the load failed and the session ends as usual
		public volatile bool isBossSwitchPending;
		// True while the switch that is about to fire switchedToNewSong is the final boss switch -
		// read by SongSplash (the event can fire off the main thread). Cleared whenever a normal
		// switch is initiated.
		public volatile bool isBossSwitch;

		public event Action<ShredSaberSong, LoadedDifficultyBeatmap, IReadonlyBeatmapData> switchedToNewSong;

		public async void Tick() {
			// Dont start a new switch while the previous transition is still running - with long
			// transition times a transition can outlast the next songs scheduled end (short jumpcut songs)
			if(isExecutingSwitch || beatmapSwitcher.isSwitching || audioTimeSyncControllerWrapper.songTime < switchToNextBeatmapAt)
				return;

			// Dont queue a new song in the last 5 seconds... Kinda pointless
			if(audioTimeSyncControllerWrapper.songLength - audioTimeSyncControllerWrapper.songTime <= 5f)
				return;

			isExecutingSwitch = true;
			isBossSwitch = false;

			var queuedSong = songQueueManager.GetNextSong(MaxSongDuration());

			if(queuedSong != null)
				await SwitchToNewSong(queuedSong);

			isExecutingSwitch = false;
		}

		/// <summary>
		/// Track-length budget for the next song: whatever is left of the session timer plus the
		/// configured overtime allowance (Config.max_session_overtime). Songs longer than this are
		/// not picked near the end of a session, so the last song cannot run too far past the
		/// session timer - if nothing fits, the session ends after the current song instead.
		/// </summary>
		float MaxSongDuration() => audioTimeSyncControllerWrapper.songLength - audioTimeSyncControllerWrapper.songTime + Config.Instance.max_session_overtime;

		/// <summary>
		/// Called when the player failed (energy reached 0) and skipping failed songs is enabled.
		/// Returns whether a switch to the next song was initiated (or is already in progress), in which case
		/// the fail should not end the session. Returns false if there is nothing to switch to.
		/// </summary>
		public bool TrySkipCurrentSong() {
			// Record the fail first - even when a switch is already in progress: the fail still
			// counts for the performance data, the in-progress switch just takes over the session
			RecordCurrentSongFailed();

			// A switch is already being loaded, it will take over anyway
			if(isExecutingSwitch)
				return true;

			// Dont skip in the last 5 seconds... The session is about to end anyway
			if(audioTimeSyncControllerWrapper.songLength - audioTimeSyncControllerWrapper.songTime <= 5f)
				return false;

			ShredSaberSong queuedSong;
			try {
				queuedSong = songQueueManager.GetNextSong(MaxSongDuration());
			} catch (Exception ex) {
				Plugin.Log.Error("Tried to skip to the next song after a fail but failed to get one:");
				Plugin.Log.Error(ex);
				return false;
			}

			// Nothing to skip to - let the game fail and end the session
			if(queuedSong == null)
				return false;

			isExecutingSwitch = true;
			isBossSwitch = false;

			// Real gap: stop the failed song's music right now - it would otherwise keep playing
			// through the pause until the next song's transition swaps the clip in
			beatmapSwitcher.customAudioSource.SetClip(null);

			_ = SwitchAfterFail(queuedSong, FailGapSeconds);
			return true;
		}

		async Task SwitchAfterFail(ShredSaberSong song, float pauseSeconds) {
			try {
				// Dissolve whatever is still in flight, then pause before the next song starts
				// loading - the fail-skip passes the fixed FailGapSeconds (with the failed song's
				// music already stopped), the final boss the configured transition duration
				var reactionTime = Config.Instance.transition_reactionTime;

				if(reactionTime > 0f)
					BeatmapObjectDissolver.DissolveAllAndEverything(reactionTime);

				if(pauseSeconds > 0f)
					await Task.Delay((int)(pauseSeconds * 1000));

				await SwitchToNewSong(song);
			} catch (Exception ex) {
				Plugin.Log.Error("Failed to switch to the next song:");
				Plugin.Log.Error(ex);
			} finally {
				isExecutingSwitch = false;
				isBossSwitchPending = false;
			}
		}

		/// <summary>
		/// Final boss mode: initiate a switch to one of the players failed songs as the final boss -
		/// called by LetCurrentSongFinish at the moment the session would otherwise end (timer ran
		/// out, last song finished). Returns whether the boss switch was initiated; false when no
		/// failed song is available, in which case the session ends as usual.
		/// </summary>
		public bool TryStartFinalBoss() {
			if(isExecutingSwitch || beatmapSwitcher.isSwitching)
				return false;

			var bossSong = PickFinalBossSong();

			if(bossSong == null)
				return false;

			Plugin.Log.Info(string.Format("Final boss: playing {0} ({1}) as the final boss", bossSong.levelId, (BeatmapDifficulty)bossSong.diffIndex));

			isExecutingSwitch = true;
			isBossSwitchPending = true;
			isBossSwitch = true;

			// Same wrapper as fail-skip: dissolve whatever is left in flight, pause for the
			// transition duration, then load and switch to the boss song (the boss keeps the
			// configured transition pause - the fixed FailGapSeconds is for fail-skips only).
			// If the boss song fails to load, the wrapper's finally clears isBossSwitchPending
			// and the session ends as usual (the failed song stays failed)
			_ = SwitchAfterFail(bossSong, Config.Instance.transition_reactionTime);
			return true;
		}

		/// <summary>
		/// Picks one of the failed songs (persisted failed tier) that is still in the current map
		/// pool at random - the final boss candidate. Null when there is none.
		/// </summary>
		ShredSaberSong PickFinalBossSong() {
			if(mapPool.filteredLevels == null)
				return null;

			List<MapPool.ValidSong> candidates = null;

			try {
				foreach(var fl in mapPool.filteredLevels) {
					if(!playedSongList.IsFailed(fl.level.levelID))
						continue;

					candidates ??= new List<MapPool.ValidSong>();
					candidates.Add(fl);
				}
			} catch(InvalidOperationException) {
				// A background download job completed mid-enumeration and mutated the list -
				// same race as everywhere else that iterates filteredLevels
				return null;
			}

			if(candidates == null || candidates.Count == 0)
				return null;

			var l = candidates[rngSource.Value.Next(candidates.Count)];
			return new ShredSaberSong(l.level.levelID, l.GetRandomValidDiff());
		}

		/// <summary>
		/// Records the currently playing song as failed - for the failed tier AND the persisted completion stats.
		/// Called even when skipping is disabled (the fail then just ends the session) so the rates stay honest.
		/// </summary>
		public void RecordCurrentSongFailed() {
			// Only record once per song - the flag is reset when the next song switches in.
			// A second fail while a skip is already in progress (e.g. during the transition delay)
			// is the same song and must not be counted twice
			if(currentSongFailed)
				return;

			// Whatever is playing right now is what got failed
			if(playedSongList.list.Count > 0)
				playedSongList.MarkFailed(playedSongList.list[playedSongList.list.Count - 1].levelId);

			currentSongFailed = true;
		}

		public async Task SwitchToNewSong(ShredSaberSong song) {
			LoadedDifficultyBeatmap outDiff = null;
			IReadonlyBeatmapData outBeatmap = null;
			LoadBeatmapLevelDataResult loadedBeatmap = default;

			await Task.Run(async () => {
				var diffIndex = song.diffIndex;

				if(diffIndex == -1) {
					var h = MapUtil.GetHashOfLevelid(song.levelId);

					if(h == null)
						return;

					if(!mapPool.requestableLevels.TryGetValue(h, out var theMappe))
						return;

					diffIndex = (int)mapPool.filteredLevels[theMappe].GetRandomValidDiff();
				}

				try {
					/*
					 * TODO: Maybe in the future go through the pain that would be manually loading just the specific
					 * difficulty that we need in a less memory demanding fashion than basegame
					 */
					loadedBeatmap = await beatmapLoader.LoadBeatmap(song.levelId);

					if(loadedBeatmap.isError)
						throw new Exception("isError");
				} catch(Exception ex) {
					Plugin.Log.Error(string.Format("Tried to queue {0} but failed to load it: {1}", song.levelId, ex));
					return;
				}

				outDiff = beatmapLoader.GetDifficulty(song.levelId, (BeatmapDifficulty)diffIndex, loadedBeatmap.beatmapLevelData);

				if(outDiff == null) {
					Plugin.Log.Error(string.Format("Tried to queue {0} but failed to find diff with index {1} and Standard characteristic", song.levelId, diffIndex));
					return;
				}

				try {
					outBeatmap = await beatmapLoader.TransformDifficulty(outDiff);
				} catch(Exception ex) {
					Plugin.Log.Error(string.Format("Tried to queue {0} but failed to transform beatmap: {1}", song.levelId, ex));
					return;
				}
			});

			if(outBeatmap == null)
				return;

			var songLength = outDiff.audioClip.length - outDiff.level.songTimeOffset;
			var startTime = song.startTime ?? 0f;
			var length = song.length ?? songLength;

			// TODO: If / when I should ever set song.length somewhere I need to handle this in a better way
			if(Config.Instance.jumpcut_enabled && song.length == null) {
				if(song.length > 0) {
					length = Mathf.Clamp(song.length ?? 0, Config.Instance.jumpcut_minSeconds, Config.Instance.jumpcut_maxSeconds);
				} else if(Config.Instance.jumpcut_maxSeconds > Config.Instance.jumpcut_minSeconds) {
					length = Config.Instance.jumpcut_minSeconds + (float)(rngSource.Value.NextDouble() * (Config.Instance.jumpcut_maxSeconds - Config.Instance.jumpcut_minSeconds));
				} else {
					length = Config.Instance.jumpcut_maxSeconds;
				}

				if(song.startTime == null) {
					var min = songLength * .1f;
					var max = (songLength - length) * .9f;

					startTime = min + (float)(rngSource.Value.NextDouble() * (max - min));
				}

				length = Mathf.Clamp(length, Math.Min(1, songLength), songLength);

				startTime = Mathf.Clamp(startTime, 0, songLength - length);
			}

			// The transition lays the new songs notes out ~reactionTime/2 into itself (the dissolve
			// wait advances the clock before the notes are placed), so the next switch must not come
			// before then either - otherwise long transitions cut the end of this song off
			switchToNextBeatmapAt = audioTimeSyncControllerWrapper.songTime + length + Config.Instance.transition_reactionTime * 0.5f;

			// Length + 0.5 for cases where loading the map takes a bit longer for some reason
			var playedSong = new ShredSaberSong(song.levelId, outDiff.difficulty, startTime, length + 0.5f, song.source);

			// If the previous song wasnt the one that got failed, it played to completion = cleared:
			// record it for the completion rate and drop any failed mark it carried from earlier
			if(playedSongList.list.Count > 0 && !currentSongFailed)
				playedSongList.RecordCleared(playedSongList.list[playedSongList.list.Count - 1].levelId);

			currentSongFailed = false;

			playedSongList.Add(playedSong);

			if(pauseMenuManager_InitData != null) {
				FIELD_PauseMenuManager_InitData_beatmapLevel.SetValue(pauseMenuManager_InitData, outDiff.level);
				FIELD_PauseMenuManager_InitData_beatmapKey.SetValue(pauseMenuManager_InitData, outDiff.beatmapKey);
			}

			switchedToNewSong?.Invoke(playedSong, outDiff, outBeatmap);
		}
	}
}
