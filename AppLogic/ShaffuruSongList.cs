using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Shaffuru.Util;

namespace Shaffuru.AppLogic {
	[ProtoContract(SkipConstructor = true)]
	class ShaffuruSong {
		[ProtoMember(1)]
		public string levelId { get; protected set; }
		[ProtoMember(2)]
		public int diffIndex { get; protected set; } = -1;
		[ProtoMember(3)]
		public float? startTime { get; protected set; } = null;
		[ProtoMember(4)]
		public float? length { get; protected set; } = null;
		[ProtoMember(5)]
		public string source { get; protected set; } = null;

		public ShaffuruSong(string levelId, int diffIndex, float? startTime = null, float? length = null, string source = null) {
			this.levelId = levelId;
			this.diffIndex = diffIndex;
			this.startTime = startTime;
			this.length = length;
			this.source = source;
		}

		public ShaffuruSong(string levelId, BeatmapDifficulty diff, float? startTime = null, float? length = null, string source = null) :
			this(levelId, (int)diff, startTime, length, source) { }
	}

	class ShaffuruSongList {
		protected readonly List<ShaffuruSong> _list;

		public IReadOnlyList<ShaffuruSong> list => _list;

		public ShaffuruSongList(ShaffuruSong[] songs = null) {
			_list = songs?.ToList() ?? new List<ShaffuruSong>(69);
		}
	}

	class PlayedSongList : ShaffuruSongList {
		// Mirrors Config.failed_songs - persists across sessions until a song gets cleared again
		// or the performance data is reset via the "Clear queue" button
		readonly HashSet<string> _failedLevelIds = new HashSet<string>(Config.Instance?.failed_songs ?? Enumerable.Empty<string>());

		public void Clear() => _list.Clear();

		public void Add(ShaffuruSong song) => _list.Add(song);

		// The "Record performance data" testing toggle (Config.record_performance, default on):
		// when it is off, outcomes are not recorded at all - neither the failed tier nor the
		// persisted completion stats are touched. A null Config.Instance counts as enabled so
		// the pre-toggle behavior is preserved
		bool RecordingEnabled => Config.Instance == null || Config.Instance.record_performance;

		internal void MarkFailed(string levelId) {
			if(!RecordingEnabled)
				return;

			_failedLevelIds.Add(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId));
			BumpStat(levelId, true);
		}

		internal void RecordCleared(string levelId) {
			if(!RecordingEnabled)
				return;

			_failedLevelIds.Remove(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId));
			BumpStat(levelId, false);
		}

		internal bool IsFailed(string levelId) => _failedLevelIds.Contains(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId));

		/// <summary>
		/// Completion rate (clears / (clears + fails)) across sessions, or -1f if the song has no recorded outcomes yet
		/// </summary>
		internal float GetCompletionRate(string levelId) {
			if(Config.Instance == null)
				return -1f;

			if(!Config.Instance.song_performance.TryGetValue(MapUtil.GetLevelIdWithoutUniquenessAddition(levelId), out var stats))
				return -1f;

			var total = stats.clears + stats.fails;
			return total == 0 ? -1f : (float)stats.clears / total;
		}

		public void ResetPerformanceData() {
			_failedLevelIds.Clear();

			if(Config.Instance != null)
				Config.Instance.song_performance.Clear();

			SaveFailed();
		}

		void BumpStat(string levelId, bool failed) {
			if(Config.Instance == null)
				return;

			var id = MapUtil.GetLevelIdWithoutUniquenessAddition(levelId);

			if(!Config.Instance.song_performance.TryGetValue(id, out var stats)) {
				stats = new SongPerformanceStats();
				Config.Instance.song_performance[id] = stats;
			}

			if(failed)
				stats.fails++;
			else
				stats.clears++;

			Config.Instance.failed_songs = _failedLevelIds.ToList();
			Config.Instance.Save();
		}

		void SaveFailed() {
			if(Config.Instance == null)
				return;

			Config.Instance.failed_songs = _failedLevelIds.ToList();
			Config.Instance.Save();
		}
	}
}
