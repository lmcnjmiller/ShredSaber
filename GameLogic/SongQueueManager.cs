using System;
using System.Collections.Generic;
using System.Linq;
using Shaffuru.AppLogic;
using Shaffuru.Util;
using SiraUtil.Zenject;
using Zenject;

namespace Shaffuru.GameLogic {
	class SongQueueManager : ISongQueueManager {
		[Inject] protected readonly SongQueue songQueue;
		[Inject] protected readonly PlayedSongList playedSongList;
		[Inject] protected readonly UBinder<Plugin, System.Random> rngSource;
		[Inject] readonly MapPool mapPool = null;

		public virtual bool EnqueueSong(ShaffuruSong queuedSong) {
			return songQueue.EnqueueSong(queuedSong);
		}

		public virtual ShaffuruSong PickRandomValidSong() {
			// When performance ordering is enabled, songs that were failed only get
			// replayed after every other eligible song was played, and the remaining
			// candidates are weighted by their completion rate
			var orderFailedLast = Config.Instance.performance_ordering_enabled;

			List<MapPool.ValidSong> candidates = null;
			List<float> weights = null;

			foreach(var fl in mapPool.filteredLevels) {
				if(songQueue.IsInHistory(fl.level.levelID))
					continue;

				if(orderFailedLast && playedSongList.IsFailed(fl.level.levelID))
					continue;

				candidates ??= new List<MapPool.ValidSong>(mapPool.filteredLevels.Count);
				candidates.Add(fl);

				if(orderFailedLast) {
					var rate = playedSongList.GetCompletionRate(fl.level.levelID);

					// No recorded outcomes yet = neutral weight
					weights ??= new List<float>(mapPool.filteredLevels.Count);
					weights.Add(rate < 0f ? 1f : rate);
				}
			}

			if((candidates == null || candidates.Count == 0) && orderFailedLast) {
				// Everything eligible was failed - they still get played, just last
				candidates = new List<MapPool.ValidSong>(mapPool.filteredLevels.Count);

				foreach(var fl in mapPool.filteredLevels) {
					if(songQueue.IsInHistory(fl.level.levelID))
						continue;

					candidates.Add(fl);
				}
			}

			// Shouldnt ever be the case, failsafe
			if(candidates == null || candidates.Count == 0)
				return null;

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

			return new ShaffuruSong(l.level.levelID, l.GetRandomValidDiff());
		}

		public virtual ShaffuruSong GetNextSong() {
			ShaffuruSong x;

			if(songQueue.IsEmpty()) {
				// If the requeueBlockList contains as many levels as we have filtered ones, clear it, because every playable level has already been played
				if(mapPool.filteredLevels.Count == songQueue.requeueBlockList.Count)
					songQueue.requeueBlockList.Clear();

				x = PickRandomValidSong();
			} else {
				x = songQueue.DequeueSong(false);
			}

			songQueue.AddToHistory(x.levelId);

			return x;
		}
	}

	internal interface ISongQueueManager {
		public bool EnqueueSong(ShaffuruSong queuedSong);
		public ShaffuruSong GetNextSong();
		public ShaffuruSong PickRandomValidSong();
	}
}
