using Shaffuru.AppLogic;
using Shaffuru.GameLogic;
using SiraUtil.Affinity;
using Zenject;

namespace Shaffuru.HarmonyPatches {
	/*
	 * The session ends when the fake level's silent audio clip finishes - which can cut the currently
	 * playing song off mid-way. These patches let the current song finish first:
	 *
	 * - GameSongController.LateUpdate fires the song-end (session-end) event once songTime reaches the
	 *   end of the clip. While the current song is still playing past the session end, that's deferred.
	 * - UnifiedATSC loops the silent clip so the audio clock keeps running past the clip's end.
	 * - A song that plays out past the session end counts as cleared and gets recorded - normally the
	 *   last song of a session never is, because RecordCleared only runs when the next song switches in.
	 * - Final boss mode: at the moment the session would end, one of the failed songs is played as a
	 *   final boss battle instead (QueueProcessor.TryStartFinalBoss) - the session then ends after
	 *   the boss song played out, exactly like the deferred end above.
	 */
	class LetCurrentSongFinish : IAffinity {
		[Inject] readonly AudioTimeWrapper audioTimeWrapper = null;
		[Inject] readonly QueueProcessor queueProcessor = null;
		[Inject] readonly PlayedSongList playedSongList = null;

		// Final boss mode: latched once the boss moment has been resolved for this session - the
		// boss switch was initiated or no failed song was available. Dont re-check every frame.
		bool _finalBossResolved;

		[AffinityPatch(typeof(GameSongController), nameof(GameSongController.LateUpdate))]
		[AffinityPrefix]
		bool PrefixSongEnd() {
			// Defer the session end while the current song is scheduled to end past the session end
			// and hasn't finished yet. Once it has, the base game's own check passes again and the
			// session ends as usual - no new song is queued in the meantime (QueueProcessor's end guard)
			var songEnd = queueProcessor.switchToNextBeatmapAt;

			if(songEnd > audioTimeWrapper.songLength && audioTimeWrapper.songTime < songEnd)
				return false;

			// Final boss mode: instead of ending, play one of the failed songs as the final boss.
			// The switch defers the end until the boss song is scheduled - after that the check
			// above takes over again and the session ends once the boss song played out.
			if(Config.Instance.final_boss_mode && !_finalBossResolved) {
				if(queueProcessor.isBossSwitchPending)
					return false; // the boss song is still loading

				if(queueProcessor.TryStartFinalBoss()) {
					_finalBossResolved = true;
					return false;
				}

				// No failed song available - the session ends as usual
				_finalBossResolved = true;
			}

			return true;
		}

		[AffinityPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleSongDidFinish))]
		[AffinityPostfix]
		void PostfixSongEnd() {
			// The session ended because the song ended. If that happened past the session end, the
			// current song played out completely = cleared. A fail never reaches here, and if a fail
			// raced with the song ending, currentSongFailed keeps us from recording a clear
			if(queueProcessor.switchToNextBeatmapAt > audioTimeWrapper.songLength &&
				!queueProcessor.currentSongFailed &&
				playedSongList.list.Count > 0)
				playedSongList.RecordCleared(playedSongList.list[playedSongList.list.Count - 1].levelId);
		}
	}
}