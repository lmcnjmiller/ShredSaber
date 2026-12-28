using IPA.Utilities;
using ShredSaber.AppLogic;
using ShredSaber.GameLogic;
using SiraUtil.Affinity;
using Zenject;

namespace ShredSaber.HarmonyPatches {
	/*
	 * The session ends when the fake level's silent audio clip finishes - which can cut the currently
	 * playing song off mid-way. These patches let the current song finish first:
	 *
	 * - GameSongController.LateUpdate fires the song-end (session-end) event once songTime reaches the
	 *   end of the clip. While the current song is still playing past the session end, that's deferred.
	 * - UnifiedATSC loops the silent clip so the audio clock keeps running past the clip's end.
	 * - A song that plays out at the end of a session (past the session end, or just before it when
	 *   no next song fits) counts as cleared and gets recorded - normally the last song of a session
	 *   never is, because RecordCleared only runs when the next song switches in.
	 * - Final boss mode: at the moment the session would end, one of the failed songs is played as a
	 *   final boss battle instead (QueueProcessor.TryStartFinalBoss) - the session then ends after
	 *   the boss song played out, exactly like the deferred end above.
	 */
	class LetCurrentSongFinish : IAffinity {
		// GameSongController._audioTimeSyncController is private; its songEndTime (public) is what
		// the base games end check compares songTime against - see PrefixSongEnd
		static readonly FieldAccessor<GameSongController, AudioTimeSyncController>.Accessor GETTER_audioTimeSyncController =
			FieldAccessor<GameSongController, AudioTimeSyncController>.GetAccessor("_audioTimeSyncController");

		[Inject] readonly AudioTimeWrapper audioTimeWrapper = null;
		[Inject] readonly QueueProcessor queueProcessor = null;
		[Inject] readonly PlayedSongList playedSongList = null;

		// Final boss mode: latched once the boss moment has been resolved for this session - the
		// boss switch was initiated or no failed song was available. Dont re-check every frame.
		// If the boss switch fails to load, the session simply ends as usual (the failed song
		// stays failed) - there is no retry.
		bool _finalBossResolved;

		[AffinityPatch(typeof(GameSongController), nameof(GameSongController.LateUpdate))]
		[AffinityPrefix]
		bool PrefixSongEnd(GameSongController __instance) {
			// Defer the session end while the current song is scheduled to end past the session end
			// and hasn't finished yet. Once it has, the base game's own check passes again and the
			// session ends as usual - no new song is queued in the meantime (QueueProcessor's end guard)
			var songEnd = queueProcessor.switchToNextBeatmapAt;

			if(songEnd > audioTimeWrapper.songLength && audioTimeWrapper.songTime < songEnd)
				return false;

			// Final boss mode: instead of ending, play one of the failed songs as the final boss.
			// The switch defers the end until the boss song is scheduled - after that the check
			// above takes over again and the session ends once the boss song played out.
			// isBossSwitchPending is checked UNCONDITIONALLY (not behind the latch): it is set the
			// moment the boss switch starts and only cleared when the switch completes or fails -
			// behind the latch it would be dead code, because the latch is set in the same frame
			// the switch starts, and the session would end mid-transition before the boss plays.
			if(queueProcessor.isBossSwitchPending)
				return false;

			if(Config.Instance.final_boss_mode && !_finalBossResolved) {
				// Only consider the boss at the moment the session would ACTUALLY end: the base
				// games end check (this very LateUpdate) fires once songTime reaches
				// songEndTime - 0.2. Gating on that keeps the boss from triggering seconds into
				// the session (when switchToNextBeatmapAt is still ~1.3 and below songLength)
				var ats = GETTER_audioTimeSyncController(ref __instance);

				if(ats != null && audioTimeWrapper.songTime >= ats.songEndTime - 0.2f) {
					if(queueProcessor.TryStartFinalBoss()) {
						_finalBossResolved = true;
						return false;
					}

					// No failed song available - the session ends as usual
					_finalBossResolved = true;
				}
			}

			return true;
		}

		[AffinityPatch(typeof(StandardLevelGameplayManager), nameof(StandardLevelGameplayManager.HandleSongDidFinish))]
		[AffinityPostfix]
		void PostfixSongEnd() {
			// The session ended because the song ended - which means the last song played out
			// completely: either past the session end (the deferral above held the end back for it)
			// or just before it (no next song was started - pool exhausted or nothing fit within
			// the remaining time + max overtime, see Config.max_session_overtime). Either way it
			// counts as cleared. A fail never reaches here, and if a fail raced with the song
			// ending, currentSongFailed keeps us from recording a clear
			if(!queueProcessor.currentSongFailed &&
				playedSongList.list.Count > 0)
				playedSongList.RecordCleared(playedSongList.list[playedSongList.list.Count - 1].levelId);
		}
	}
}