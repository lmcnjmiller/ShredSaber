using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components;
using BeatSaberMarkupLanguage.Components.Settings;
using BeatSaberMarkupLanguage.ViewControllers;
using HMUI;
using ShredSaber.AppLogic;
using ShredSaber.Util;
using TMPro;
using UnityEngine;
using Zenject;

namespace ShredSaber.MenuLogic.UI {
	// Full-screen "Song Weights" view (same layout pattern as ResultUI: expanding list
	// column + fixed-width details column) - opened from the Progress tab of the setup UI
	[HotReload(RelativePathToLayout = @"Views/song-weights.bsml")]
	[ViewDefinition("ShredSaber.MenuLogic.UI.Views.song-weights.bsml")]
	class SongWeightsUI : BSMLAutomaticViewController {
		public event Action closed;

		[Inject] readonly PlayedSongList playedSongList = null;

		[UIComponent("weightList")] public CustomCellListTableData weightList = null;

		[UIComponent("weightDetailName")] readonly TextMeshProUGUI weightDetailName = null;
		[UIComponent("weightDetailAuthor")] readonly TextMeshProUGUI weightDetailAuthor = null;
		[UIComponent("weightDetailStats")] readonly TextMeshProUGUI weightDetailStats = null;
		[UIComponent("weightDetailTier")] readonly TextMeshProUGUI weightDetailTier = null;
		[UIComponent("weightDetailWeight")] readonly TextMeshProUGUI weightDetailWeight = null;
		[UIComponent("weightOverrideSlider")] readonly SliderSetting weightOverrideSlider = null;

		[UIAction("BackToSetupClicked")]
		void BackToSetup() => closed?.Invoke();

		WeightSongRow _selectedWeightRow;

		string _weightSearch = string.Empty;

		[UIValue("weight-search")]
		internal string WeightSearch {
			get => _weightSearch;
			set {
				_weightSearch = value?.Trim() ?? string.Empty;
				RebuildWeightList();
			}
		}

		[UIValue("has-weight-selection")]
		internal bool HasWeightSelection => _selectedWeightRow != null;

		[UIValue("has-weight-override")]
		internal bool HasWeightOverride => _selectedWeightRow != null && playedSongList.HasWeightOverride(_selectedWeightRow.levelId);

		float _weightOverrideValue = 1f;

		[UIValue("weight-override")]
		internal float WeightOverrideValue {
			get => _weightOverrideValue;
			set {
				_weightOverrideValue = value;

				if(_selectedWeightRow == null)
					return;

				// The slider applies on change - every step updates the songs override
				playedSongList.SetWeightOverride(_selectedWeightRow.levelId, value);
				_selectedWeightRow.RefreshDisplay(playedSongList);
				RefreshWeightDetails();
				NotifyPropertyChanged(nameof(HasWeightOverride));
			}
		}

		void WeightSongSelected(TableView _, WeightSongRow row) {
			_selectedWeightRow = row;

			// The slider starts at the songs current effective weight (override if set)
			_weightOverrideValue = playedSongList.GetPickWeight(row.levelId);
			SyncWeightOverrideSlider();
			NotifyPropertyChanged(nameof(HasWeightSelection));
			NotifyPropertyChanged(nameof(HasWeightOverride));
			RefreshWeightDetails();
		}

		[UIAction("RemoveWeightOverrideClicked")]
		void RemoveWeightOverrideClicked() {
			if(_selectedWeightRow == null)
				return;

			playedSongList.SetWeightOverride(_selectedWeightRow.levelId, null);
			RefreshWeightSelection();
		}

		[UIAction("ResetSongStatsClicked")]
		void ResetSongStatsClicked() {
			if(_selectedWeightRow == null)
				return;

			playedSongList.ResetSongStats(_selectedWeightRow.levelId);
			RefreshWeightSelection();
		}

		[UIAction("ClearAllOverridesClicked")]
		void ClearAllOverridesClicked() {
			if(Config.Instance == null || Config.Instance.song_weight_overrides.Count == 0)
				return;

			Config.Instance.song_weight_overrides.Clear();
			Config.Instance.Save();
			RebuildWeightList();
		}

		// Puts the slider back to the songs effective weight and refreshes row/details/interactables
		void RefreshWeightSelection() {
			if(_selectedWeightRow == null)
				return;

			_selectedWeightRow.RefreshDisplay(playedSongList);
			_weightOverrideValue = playedSongList.GetPickWeight(_selectedWeightRow.levelId);
			SyncWeightOverrideSlider();
			NotifyPropertyChanged(nameof(HasWeightOverride));
			RefreshWeightDetails();
		}

		// Moves the override slider to the current _weightOverrideValue. The value binding is
		// plain-named (settings only accept a value NAME, not a ~binding - and a ~bound value
		// resolves to the current value string before the handler runs), so there is no host->
		// view updater; the slider is synced manually. UpdateOnChange is disabled around
		// ReceiveValue because the slider's value-changed event fires for programmatic sets too
		// and would otherwise write back an override for the selected song
		void SyncWeightOverrideSlider() {
			if(weightOverrideSlider == null)
				return;

			var wasApplyingOnChange = weightOverrideSlider.UpdateOnChange;
			weightOverrideSlider.UpdateOnChange = false;
			weightOverrideSlider.ReceiveValue();
			weightOverrideSlider.UpdateOnChange = wasApplyingOnChange;
		}

		void RefreshWeightDetails() {
			if(weightDetailName == null)
				return;

			if(_selectedWeightRow == null) {
				weightDetailName.text = "Select a song";
				weightDetailAuthor.text = "";
				weightDetailStats.text = "";
				weightDetailTier.text = "";
				weightDetailWeight.text = "";
				return;
			}

			var row = _selectedWeightRow;

			weightDetailName.text = row.songName;
			weightDetailAuthor.text = row.authorName;

			SongPerformanceStats stats = null;

			if(Config.Instance != null)
				Config.Instance.song_performance.TryGetValue(row.levelId, out stats);

			var total = stats == null ? 0 : stats.clears + stats.fails;
			var hasOutcomes = total > 0;

			weightDetailStats.text = hasOutcomes
				? $"Clears: {stats.clears}    Fails: {stats.fails}    Completion rate: {100f * stats.clears / total:0.#}%"
				: "No recorded outcomes yet";

			weightDetailTier.text = playedSongList.IsFailed(row.levelId)
				? "In the failed tier - played after all other songs until cleared"
				: "";

			var weight = playedSongList.GetPickWeight(row.levelId);

			weightDetailWeight.text = playedSongList.HasWeightOverride(row.levelId)
				? $"Current weight: {weight:0.##} (manual override)"
				: $"Current weight: {weight:0.##}" + (hasOutcomes ? " (from completion rate)" : " (neutral)");
		}

		// Rebuilds the row list from all installed custom songs (filtered by the search text).
		// Duplicate songs (SongCore uniqueness suffixes) map onto one row via the normalized id
		void RebuildWeightList() {
			if(weightList == null)
				return;

			var query = _weightSearch;
			var rows = new List<WeightSongRow>();
			var seenIds = new HashSet<string>();
			var skippedNoName = 0;
			var skippedDup = 0;
			var skippedSearch = 0;

			foreach(var kv in SongCore.Loader.CustomLevels) {
				var level = kv.Value;

				if(level == null || string.IsNullOrEmpty(level.songName)) {
					skippedNoName++;
					continue;
				}

				// NOTE: CustomLevels is keyed by the song's FOLDER PATH (SongCore Loader.cs), not
				// by the level id - the id (what the persisted stats/overrides are keyed by) lives
				// on the BeatmapLevel itself. Folder paths are >53 chars and share their prefix,
				// so normalizing kv.Key would collapse every song onto one id
				var id = MapUtil.GetLevelIdWithoutUniquenessAddition(level.levelID);

				if(!seenIds.Add(id)) {
					skippedDup++;
					continue;
				}

				if(query.Length > 0 &&
					level.songName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
					(level.songAuthorName == null || level.songAuthorName.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)) {
					skippedSearch++;
					continue;
				}

				var row = new WeightSongRow(id, level);
				row.RefreshDisplay(playedSongList);
				rows.Add(row);
			}

			rows.Sort((a, b) => string.Compare(a.songName, b.songName, StringComparison.OrdinalIgnoreCase));

			var sample = SongCore.Loader.CustomLevels.Values.Take(3).Select(l => l == null ? "<null>" : $"'{l.songName}'").ToArray();
			Plugin.Log.Info($"SongWeights: rebuild - CustomLevels={SongCore.Loader.CustomLevels.Count}, rows={rows.Count}, skipped(noName={skippedNoName}, dup={skippedDup}, search={skippedSearch}), query='{query}', sample={string.Join(" ", sample)}");

			_selectedWeightRow = null;
			_weightOverrideValue = 1f;
			SyncWeightOverrideSlider();
			weightList.Data = rows;
			weightList.TableView.ReloadData();

			NotifyPropertyChanged(nameof(HasWeightSelection));
			NotifyPropertyChanged(nameof(HasWeightOverride));
			RefreshWeightDetails();
		}

		[UIAction("#post-parse")]
		void Parsed() {
			// The list needs the songs - if SongCore is still loading, rebuild once done
			if(SongCore.Loader.AreSongsLoading)
				SongCore.Loader.SongsLoadedEvent += SongsLoadedForWeights;

			RebuildWeightList();
		}

		public void OnEnable() => RebuildWeightList();

		void SongsLoadedForWeights(SongCore.Loader _, ConcurrentDictionary<string, BeatmapLevel> _2) {
			SongCore.Loader.SongsLoadedEvent -= SongsLoadedForWeights;
			RebuildWeightList();
		}

		// One song row in the weights list - parsed as its own BSML host, so the row templates
		// ~songName / ~stats-line / ~weight-line bindings resolve against it. The two lines are
		// live-updatable (INotifyPropertyChanged), so editing the selected songs override updates
		// its row without rebuilding the list
		class WeightSongRow : INotifyPropertyChanged {
			public event PropertyChangedEventHandler PropertyChanged;

			internal readonly string levelId;
			internal readonly string songName;
			internal readonly string authorName;

			string _statsLine = string.Empty;
			string _weightLine = string.Empty;
			bool _hasOverride;

			[UIValue("stats-line")]
			internal string StatsLine {
				get => _statsLine;
				private set {
					_statsLine = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatsLine)));
				}
			}

			[UIValue("weight-line")]
			internal string WeightLine {
				get => _weightLine;
				private set {
					_weightLine = value;
					PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(WeightLine)));
				}
			}

			[UIComponent("rowBg")] readonly ImageView rowBg = null;
			[UIComponent("rowWeight")] readonly TextMeshProUGUI weightText = null;

			internal WeightSongRow(string levelId, BeatmapLevel level) {
				this.levelId = levelId;
				songName = level.songName;
				authorName = level.songAuthorName;
			}

			// Recomputes both display lines from the current persisted state
			internal void RefreshDisplay(PlayedSongList playedSongList) {
				SongPerformanceStats stats = null;

				if(Config.Instance != null)
					Config.Instance.song_performance.TryGetValue(levelId, out stats);

				var total = stats == null ? 0 : stats.clears + stats.fails;

				StatsLine = total > 0
					? $"{stats.clears}C / {stats.fails}F - {100f * stats.clears / total:0.#}%"
					: "no recorded outcomes";

				_hasOverride = playedSongList.HasWeightOverride(levelId);
				WeightLine = _hasOverride
					? $"weight {playedSongList.GetPickWeight(levelId):0.##} (override)"
					: $"weight {playedSongList.GetPickWeight(levelId):0.##}";

				ApplyWeightColor();
			}

			void ApplyWeightColor() {
				if(weightText != null)
					weightText.color = _hasOverride ? new Color(0f, 0.85f, 1f) : Color.white;
			}

			[UIAction("#post-parse")]
			void Parsed() {
				rowBg.color = new Color(0f, 0f, 0f, 0.55f);
				ApplyWeightColor();
			}

			[UIAction("refresh-visuals")]
			void RefreshVisuals(bool selected, bool highlighted) {
				if(rowBg != null)
					rowBg.color = new Color(0f, 0f, 0f, selected ? 0.9f : highlighted ? 0.8f : 0.55f);
			}
		}
	}
}