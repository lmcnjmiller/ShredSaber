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
	 */
	class LetCurrentSongFinish : IAffinity {
		[Inject] readonly AudioTimeWrapper audioTimeWrapper = null;
		[Inject] readonly QueueProcessor queueProcessor = null;
		[Inject] readonly PlayedSongList playedSongList = null;

		[AffinityPatch(typeof(GameSongController), nameof(GameSongController.LateUpdate))]
		[AffinityPrefix]
		bool PrefixSongEnd() {
			// Defer the session end while the current song is scheduled to end past the session end
			// and hasn't finished yet. Once it has, the base game's own check passes again and the
			// session ends as usual - no new song is queued in the meantime (QueueProcessor's end guard)
			var songEnd = queueProcessor.switchToNextBeatmapAt;

			return !(songEnd > audioTimeWrapper.songLength && audioTimeWrapper.songTime < songEnd);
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