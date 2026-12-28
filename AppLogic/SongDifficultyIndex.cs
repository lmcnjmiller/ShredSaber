using System;
using System.Collections.Generic;
using ShredSaber.Util;

namespace ShredSaber.AppLogic {
	/// <summary>
	/// Per-(song, difficulty) workout intensity score in 0..1, built from the map metrics the
	/// difficulty study found to predict fails: note density (notes per second - the strongest
	/// predictor, r = -0.81 against completion rate) and obstacle density (obstacles per minute,
	/// r = -0.73). Bomb density is deliberately ignored - it showed no correlation with fails.
	/// Both metrics become percentile ranks across the whole pool (robust against the pools
	/// outliers - one 4.44 NPS map would squash everything else with min-max), blended into a
	/// single score: 0 = easiest, 0.5 = pool median, 1 = hardest.
	/// Songs without online map data (vanilla levels, maps without a hash) get the neutral mid
	/// score - their intensity is unknown and treated as median.
	/// </summary>
	class SongDifficultyIndex {
		// Blend weights: note density dominates, obstacle density breaks ties (difficulty-findings.md)
		const float NpsWeight = 0.7f;
		const float ObsWeight = 0.3f;

		// Score for songs / difficulties without map data - treated as the pool median
		public const float NeutralScore = 0.5f;

		// Scores at or above this are "top tier" - the brutal songs the Balanced mode spaces out
		public const float TopTierThreshold = 0.75f;

		// Normalized level id -> per-difficulty score (index = (int)BeatmapDifficulty; slots the
		// song has no data for keep the neutral score)
		readonly Dictionary<string, float[]> _scores;

		SongDifficultyIndex(Dictionary<string, float[]> scores) => _scores = scores;

		public static SongDifficultyIndex Build(List<MapPool.ValidSong> levels) {
			var scores = new Dictionary<string, float[]>();

			// Without SongDetails there is nothing to rank by - everything stays neutral
			if(levels == null || levels.Count == 0 || SongDetailsUtil.instance == null)
				return new SongDifficultyIndex(scores);

			// Pass 1 - raw metrics per (song, difficulty) pair that has online map data
			var pairs = new List<(string levelId, int diffIndex, float nps, float obsPerMin)>();

			foreach(var fl in levels) {
				var hash = MapUtil.GetHashOfLevelid(fl.level.levelID);

				// Vanilla levels have no hash (and no beatmap data on disk) - neutral score
				if(hash == null)
					continue;

				if(!SongDetailsUtil.instance.songs.FindByHash(hash, out var song))
					continue;

				var duration = song.songDurationSeconds;
				if(duration == 0)
					continue;

				foreach(var sd in song.difficulties) {
					// Standard characteristic only - the same restriction the pool filter applies
					if(sd.characteristic != SongDetailsCache.Structs.MapCharacteristic.Standard)
						continue;

					var diff = (BeatmapDifficulty)sd.difficulty;
					if(!fl.IsDiffValid(diff))
						continue;

					pairs.Add((fl.level.levelID, (int)diff, sd.notes / (float)duration, sd.obstacles * 60f / duration));
				}
			}

			if(pairs.Count == 0)
				return new SongDifficultyIndex(scores);

			// Pass 2 - percentile rank each metric across all pairs, then blend
			var npsValues = new float[pairs.Count];
			var obsValues = new float[pairs.Count];

			for(var i = 0; i < pairs.Count; i++) {
				npsValues[i] = pairs[i].nps;
				obsValues[i] = pairs[i].obsPerMin;
			}

			var npsRanks = PercentileRanks(npsValues);
			var obsRanks = PercentileRanks(obsValues);

			// Pass 3 - store per song, keyed like the performance stats (uniqueness suffix stripped)
			for(var i = 0; i < pairs.Count; i++) {
				var score = NpsWeight * npsRanks[i] + ObsWeight * obsRanks[i];
				var id = MapUtil.GetLevelIdWithoutUniquenessAddition(pairs[i].levelId);

				if(!scores.TryGetValue(id, out var arr)) {
					arr = new float[(int)BeatmapDifficulty.ExpertPlus + 1];
					for(var d = 0; d < arr.Length; d++)
						arr[d] = NeutralScore;
					scores[id] = arr;
				}

				arr[pairs[i].diffIndex] = score;
			}

			return new SongDifficultyIndex(scores);
		}

		/// <summary>
		/// Intensity score (0..1) of a songs difficulty - the neutral mid score for songs and
		/// difficulties without map data
		/// </summary>
		public float GetScore(string levelId, BeatmapDifficulty diff) {
			if(_scores.TryGetValue(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId), out var arr))
				return arr[(int)diff];
			return NeutralScore;
		}

		public static bool IsTopTier(float score) => score >= TopTierThreshold;

		// Percentile rank (0..1) of each value against the others - how many values sit strictly
		// below it; equal values share the lowest rank they occur at
		static float[] PercentileRanks(float[] values) {
			var ranks = new float[values.Length];

			if(values.Length == 1) {
				ranks[0] = 0.5f;
				return ranks;
			}

			var sorted = (float[])values.Clone();
			Array.Sort(sorted);

			for(var i = 0; i < values.Length; i++) {
				var lo = 0;
				var hi = sorted.Length;

				while(lo < hi) {
					var mid = (lo + hi) / 2;
					if(sorted[mid] < values[i])
						lo = mid + 1;
					else
						hi = mid;
				}

				ranks[i] = (float)lo / (sorted.Length - 1);
			}

			return ranks;
		}
	}
}