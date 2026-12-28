using System;
using System.Collections.Generic;
using System.Linq;
using ShredSaber.AppLogic;
using ShredSaber.Util;
using SiraUtil.Zenject;
using UnityEngine;
using Zenject;

namespace ShredSaber.GameLogic {
	class SongQueueManager : ISongQueueManager {
		[Inject] protected readonly SongQueue songQueue;
		[Inject] protected readonly PlayedSongList playedSongList;
		[Inject] protected readonly UBinder<Plugin, System.Random> rngSource;
		[Inject] readonly MapPool mapPool = null;
		// Session clock - Progressive / Descending ramp their difficulty target with the elapsed
		// fraction of the workout (songTime / songLength of the session wrapper)
		[Inject] readonly AudioTimeWrapper audioTimeWrapper = null;

		// One-shot log for "nothing to play next" - Tick retries every frame while the pick
		// returns null, so the log must not repeat
		bool _loggedNothingPlayable;

		// One-shot log of the active selection mode - makes the chosen mode verifiable in the game log
		bool _loggedMode;

		// Interval mode alternation: whether the next pick should be a rest (easy) song. The
		// session opens with rest - an easy warm-up before the first work block
		bool _intervalNextIsRest = true;

		// Balanced mode: whether the last pick played a top-tier (brutal) difficulty - the next
		// pick then avoids top-tier songs so two brutal songs never follow each other
		bool _lastPickTopTier;

		// How the difficulty of the finally picked song is resolved
		enum DifficultyPick {
			Default,         // classic random / prefer-top-diff
			ClosestToTarget, // Progressive / Descending: the difficulty closest to the ramp target
			BandRest,        // Interval rest phase: a difficulty on the easy side of the median
			BandWork,        // Interval work phase: a difficulty on the hard side of the median
			NonTop           // Balanced after a brutal song: a non-brutal difficulty if it has one
		}

		public virtual ShredSaberSong PickRandomValidSong(float maxSongDuration) {
			// When performance ordering is enabled, songs that were failed only get
			// replayed after every other eligible song was played, and the remaining
			// candidates are weighted by their completion rate
			var orderFailedLast = Config.Instance.performance_ordering_enabled;
			var mode = Config.Instance.selection_mode;
			var difficultyIndex = mapPool.DifficultyIndex;

			// Modes steer which songs and difficulties get picked by their intensity score;
			// without a built difficulty index there is nothing to steer with - plain random
			var modeActive = difficultyIndex != null && !string.IsNullOrEmpty(mode) && mode != "Random";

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

			// === Selection mode narrowing ===
			// The mode decides which candidates stay eligible and how the picked songs difficulty
			// is chosen; "Random" (and a missing difficulty index) leaves everything untouched
			var diffPick = DifficultyPick.Default;
			var rampTarget = 0f;

			if(modeActive) {
				if(!_loggedMode) {
					_loggedMode = true;
					Plugin.Log.Info($"Selection mode: {mode}");
				}

				switch(mode) {
					case "Progressive":
					case "Descending": {
						// The ramp: the target intensity moves across the difficulty spectrum with
						// the session - Progressive warms up easy and peaks hard near the end,
						// Descending is the mirror (hardest first, cooldown last)
						rampTarget = mode == "Progressive" ? SessionProgress() : 1f - SessionProgress();

						// Songs whose closest difficulty sits within the window of the target are
						// eligible - a quarter of the spectrum on either side
						const float window = 0.25f;
						var nearest = -1;
						var nearestDist = float.MaxValue;
						var keep = new List<int>();

						for(var i = 0; i < candidates.Count; i++) {
							var dist = BestDiffDistance(candidates[i], difficultyIndex, rampTarget);

							if(dist <= window)
								keep.Add(i);

							if(dist < nearestDist) {
								nearestDist = dist;
								nearest = i;
							}
						}

						if(keep.Count == 0)
							// Nothing sits inside the ramp window (small pool, or the duration
							// filter left little to choose from) - the nearest song still plays
							keep.Add(nearest);

						Compact(candidates, weights, keep);
						diffPick = DifficultyPick.ClosestToTarget;
						break;
					}
					case "Interval": {
						// Alternate work / rest phases at the pool median: rest picks songs whose
						// intensity is at or below the median and plays an easy difficulty of
						// them, work picks the hard side. Songs without map data count as rest -
						// their intensity is unknown and the recovery side is the safer default
						var wantRest = _intervalNextIsRest;
						diffPick = wantRest ? DifficultyPick.BandRest : DifficultyPick.BandWork;

						var keep = new List<int>();
						for(var i = 0; i < candidates.Count; i++) {
							if(HasDiffInBand(candidates[i], difficultyIndex, wantRest))
								keep.Add(i);
						}

						if(keep.Count > 0)
							Compact(candidates, weights, keep);

						// Empty band (every eligible song sits on the other side) - all candidates
						// stay eligible; the difficulty resolution below falls back to the songs
						// default pick when it has no difficulty inside the band
						break;
					}
					case "Balanced": {
						if(_lastPickTopTier) {
							// The last song was brutal - only songs that have a non-brutal version
							// stay eligible, and the pick will play one of those so two brutal
							// songs never follow each other
							var keep = new List<int>();
							for(var i = 0; i < candidates.Count; i++) {
								if(HasDiffBelowTopTier(candidates[i], difficultyIndex))
									keep.Add(i);
							}

							if(keep.Count > 0) {
								Compact(candidates, weights, keep);
								diffPick = DifficultyPick.NonTop;
							}

							// If every remaining song is brutal the rule cant be honored - the
							// workout continues with whatever fits
						}
						break;
					}
				}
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

			var pickedDiff = ResolveDifficulty(l, diffPick, rampTarget, difficultyIndex);

			// Session mode state - only touched once a song was actually picked
			if(modeActive) {
				if(mode == "Interval")
					// Flip the alternation: after a rest song comes work, after work comes rest
					_intervalNextIsRest = diffPick != DifficultyPick.BandRest;
				else if(mode == "Balanced")
					_lastPickTopTier = SongDifficultyIndex.IsTopTier(difficultyIndex.GetScore(l.level.levelID, pickedDiff));
			}

			return new ShredSaberSong(l.level.levelID, pickedDiff);
		}

		public virtual ShredSaberSong GetNextSong(float maxSongDuration) {
			// If the requeueBlockList contains as many levels as we have filtered ones, clear it, because every playable level has already been played
			if(mapPool.filteredLevels.Count == songQueue.requeueBlockList.Count)
				songQueue.requeueBlockList.Clear();

			var x = PickRandomValidSong(maxSongDuration);

			// The pick can return null (pool exhausted, or nothing fits within maxSongDuration
			// near the end of the session) - the session then simply ends after the current song
			if(x != null)
				songQueue.AddToHistory(x.levelId);

			return x;
		}

		// Elapsed fraction of the workout (0 = start, 1 = end) - the ramp target basis of the
		// Progressive / Descending modes
		float SessionProgress() {
			if(audioTimeWrapper == null || audioTimeWrapper.songLength <= 0f)
				return 0f;

			return Mathf.Clamp01(audioTimeWrapper.songTime / audioTimeWrapper.songLength);
		}

		// Resolves the difficulty of the finally picked song according to the modes decision
		BeatmapDifficulty ResolveDifficulty(MapPool.ValidSong song, DifficultyPick pick, float target, SongDifficultyIndex index) {
			switch(pick) {
				case DifficultyPick.ClosestToTarget:
					return DiffClosestToScore(song, index, target);
				case DifficultyPick.BandRest:
				case DifficultyPick.BandWork: {
					var diff = RandomDiffInBand(song, index, pick == DifficultyPick.BandRest);
					return diff < 0 ? song.GetRandomValidDiff() : (BeatmapDifficulty)diff;
				}
				case DifficultyPick.NonTop: {
					var diff = RandomNonTopDiff(song, index);
					return diff < 0 ? song.GetRandomValidDiff() : (BeatmapDifficulty)diff;
				}
				default:
					return song.GetRandomValidDiff();
			}
		}

		// The valid difficulty whose intensity score sits closest to the ramp target
		static BeatmapDifficulty DiffClosestToScore(MapPool.ValidSong song, SongDifficultyIndex index, float target) {
			var best = BeatmapDifficulty.Easy;
			var bestDist = float.MaxValue;

			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				var dist = Mathf.Abs(index.GetScore(song.level.levelID, diff) - target);
				if(dist < bestDist) {
					bestDist = dist;
					best = diff;
				}
			}

			return best;
		}

		// Random valid difficulty on the requested side of the median (rest: score at or below
		// the neutral score, work: above) - -1 when the song has none inside the band
		int RandomDiffInBand(MapPool.ValidSong song, SongDifficultyIndex index, bool rest) {
			List<int> inBand = null;

			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				if((index.GetScore(song.level.levelID, diff) <= SongDifficultyIndex.NeutralScore) == rest)
					(inBand ??= new List<int>(3)).Add(d);
			}

			if(inBand == null || inBand.Count == 0)
				return -1;

			return inBand[rngSource.Value.Next(inBand.Count)];
		}

		// Random valid difficulty that is NOT top-tier - -1 when every version of the song is brutal
		int RandomNonTopDiff(MapPool.ValidSong song, SongDifficultyIndex index) {
			List<int> nonTop = null;

			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				if(!SongDifficultyIndex.IsTopTier(index.GetScore(song.level.levelID, diff)))
					(nonTop ??= new List<int>(3)).Add(d);
			}

			if(nonTop == null || nonTop.Count == 0)
				return -1;

			return nonTop[rngSource.Value.Next(nonTop.Count)];
		}

		// Distance of the songs closest difficulty to the ramp target
		static float BestDiffDistance(MapPool.ValidSong song, SongDifficultyIndex index, float target) {
			var best = float.MaxValue;

			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				var dist = Mathf.Abs(index.GetScore(song.level.levelID, diff) - target);
				if(dist < best)
					best = dist;
			}

			return best;
		}

		static bool HasDiffInBand(MapPool.ValidSong song, SongDifficultyIndex index, bool rest) {
			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				if((index.GetScore(song.level.levelID, diff) <= SongDifficultyIndex.NeutralScore) == rest)
					return true;
			}

			return false;
		}

		static bool HasDiffBelowTopTier(MapPool.ValidSong song, SongDifficultyIndex index) {
			for(var d = 0; d <= (int)BeatmapDifficulty.ExpertPlus; d++) {
				var diff = (BeatmapDifficulty)d;
				if(!song.IsDiffValid(diff))
					continue;

				if(!SongDifficultyIndex.IsTopTier(index.GetScore(song.level.levelID, diff)))
					return true;
			}

			return false;
		}

		// Keeps only the indexed candidates, compacting the candidates and the parallel weights
		// list in place
		static void Compact(List<MapPool.ValidSong> candidates, List<float> weights, List<int> keep) {
			if(keep.Count >= candidates.Count)
				return;

			var mask = new bool[candidates.Count];
			foreach(var i in keep)
				mask[i] = true;

			var w = 0;
			for(var r = 0; r < candidates.Count; r++) {
				if(!mask[r])
					continue;

				candidates[w] = candidates[r];

				if(weights != null)
					weights[w] = weights[r];

				w++;
			}

			if(candidates.Count != w) {
				candidates.RemoveRange(w, candidates.Count - w);
				weights?.RemoveRange(w, weights.Count - w);
			}
		}
	}

	internal interface ISongQueueManager {
		ShredSaberSong GetNextSong(float maxSongDuration);
		ShredSaberSong PickRandomValidSong(float maxSongDuration);
	}
}