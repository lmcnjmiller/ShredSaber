using System;
using System.Collections.Generic;
using System.Linq;
using ShredSaber.AppLogic;
using ShredSaber.Util;
using SiraUtil.Zenject;
using Zenject;

namespace ShredSaber.GameLogic {
	class SongQueueManager : ISongQueueManager {
		[Inject] protected readonly SongQueue songQueue;
		[Inject] protected readonly PlayedSongList playedSongList;
		[Inject] protected readonly UBinder<Plugin, System.Random> rngSource;
		[Inject] readonly MapPool mapPool = null;

		public virtual bool EnqueueSong(ShredSaberSong queuedSong) {
			return songQueue.EnqueueSong(queuedSong);
		}

		// One-shot log for "nothing to play next" - Tick retries every frame while the pick
		// returns null, so the log must not repeat
		bool _loggedNothingPlayable;

		public virtual ShredSaberSong PickRandomValidSong(float maxSongDuration) {
			// When performance ordering is enabled, songs that were failed only get
			// replayed after every other eligible song was played, and the remaining
			// candidates are weighted by their completion rate
			var orderFailedLast = Config.Instance.performance_ordering_enabled;

			List<MapPool.ValidSong> candidates = null;
			List<float> weights = null;

			foreach(var fl in mapPool.filteredLevels) {
				if(songQueue.IsInHistory(fl.level.levelID))
					continue;

				// Near the end of the session only tracks that fit are eligible: one longer than
				// the remaining session time + the allowed overtime would make the session run too
				// far past its timer (Config.max_session_overtime). The session then ends after the
				// current song instead of starting a song that overruns by too much
				if(fl.MaxPlayableDuration > maxSongDuration)
					continue;

				if(orderFailedLast && playedSongList.IsFailed(fl.level.levelID))
					continue;

				candidates ??= new List<MapPool.ValidSong>(mapPool.filteredLevels.Count);
				candidates.Add(fl);

				if(orderFailedLast) {
					// Weight = manual override (set via the "Song Weights" menu panel) if present,
					// else the completion rate - neutral 1.0 with no recorded outcomes
					weights ??= new List<float>(mapPool.filteredLevels.Count);
					weights.Add(playedSongList.GetPickWeight(fl.level.levelID));
				}
			}

			if((candidates == null || candidates.Count == 0) && orderFailedLast) {
				// Everything eligible was failed - they still get played, just last
				candidates = new List<MapPool.ValidSong>(mapPool.filteredLevels.Count);

				foreach(var fl in mapPool.filteredLevels) {
					if(songQueue.IsInHistory(fl.level.levelID))
						continue;

					if(fl.MaxPlayableDuration > maxSongDuration)
						continue;

					candidates.Add(fl);
				}
			}

			// Shouldnt ever be the case, failsafe
			if(candidates == null || candidates.Count == 0) {
				if(!_loggedNothingPlayable) {
					_loggedNothingPlayable = true;
					Plugin.Log.Info("Nothing left to play next - the session will end after the current song. Near the end of a session this usually means no track fits within the remaining time + the max overtime allowance");
				}

				return null;
			}

			var l = candidates[rngSource.Value.Next(candidates.Count)];

			if(weights != null) {
				var totalWeight = 0f;
				for(var i = 0; i < weights.Count; i++)
					totalWeight += weights[i];

				if(totalWeight > 0f) {
					var r = (float)(rngSource.Value.NextDouble() * totalWeight);
					var acc = 0f;

					for(var i = 0; i < weights.Count; i++) {
						acc += weights[i];

						if(r < acc) {
							l = candidates[i];
							break;
						}
					}
				}
			}

			return new ShredSaberSong(l.level.levelID, l.GetRandomValidDiff());
		}

		public virtual ShredSaberSong GetNextSong(float maxSongDuration) {
			ShredSaberSong x;

			if(songQueue.IsEmpty()) {
				// If the requeueBlockList contains as many levels as we have filtered ones, clear it, because every playable level has already been played
				if(mapPool.filteredLevels.Count == songQueue.requeueBlockList.Count)
					songQueue.requeueBlockList.Clear();

				x = PickRandomValidSong(maxSongDuration);
			} else {
				x = songQueue.DequeueSong(false);
			}

			// The pick can return null (pool exhausted, or nothing fits within maxSongDuration
			// near the end of the session) - the session then simply ends after the current song
			if(x != null)
				songQueue.AddToHistory(x.levelId);

			return x;
		}
	}

	internal interface ISongQueueManager {
		public bool EnqueueSong(ShredSaberSong queuedSong);
		ShredSaberSong GetNextSong(float maxSongDuration);
		ShredSaberSong PickRandomValidSong(float maxSongDuration);
	}
}
