using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.Components.Settings;
using BeatSaberMarkupLanguage.Parser;
using BeatSaberMarkupLanguage.ViewControllers;
using HMUI;
using ShredSaber.AppLogic;
using TMPro;
using UnityEngine;
using Zenject;

namespace ShredSaber.MenuLogic.UI {
	[HotReload(RelativePathToLayout = @"Views/setup.bsml")]
	[ViewDefinition("ShredSaber.MenuLogic.UI.Views.setup.bsml")]
	class SetupUI : BSMLAutomaticViewController {
		static Config config => Config.Instance;
		static SongFilteringConfig songFilterConfig => Config.Instance.songFilteringConfig;

		[Inject] readonly MapPool mapPool = null;
		[Inject] readonly SongQueue songQueue = null;
		[Inject] readonly PlayedSongList playedSongList = null;
		[Inject] readonly Anlasser anlasser = null;

		[UIParams] readonly BSMLParserParams parserParams = null;

		string filter_playlist { get => Config.Instance.filter_playlist; set => Config.Instance.filter_playlist = value; }
		[UIValue("playlists")] List<object> playlists = null;
		[UIComponent("dropdown_playlist")] readonly DropDownListSetting playlistDropdown = null;

		// "Session mode" dropdown (Workout tab). Proxies Config.selection_mode - the picker
		// (SongQueueManager) steers song selection by it
		string selection_mode { get => Config.Instance.selection_mode; set => Config.Instance.selection_mode = value; }
		[UIValue("selectionModes")] readonly List<object> selectionModes = new List<object>(Config.SelectionModes);


		[UIValue("hideOlderThanOptions")] static List<DateTime> hideOlderThanOptions => Config.hideOlderThanOptions;
		static int hideOlderThanOptionsCount => Config.hideOlderThanOptions.Count - 1;

		[UIAction("DateTimeToStr")] static string DateTimeToStr(int d) => hideOlderThanOptions[d].ToString("MMM yyyy", new CultureInfo("en-US"));
		internal int _hideOlderThan {
			get => Mathf.Clamp(config.songFilteringConfig.advanced_uploadDate_min, 0, hideOlderThanOptions.Count - 1);
			set => config.songFilteringConfig.advanced_uploadDate_min = Mathf.Clamp(value, 0, hideOlderThanOptions.Count - 1);
		}

		[UIAction("#post-parse")] void Parsed() => PreparePlaylistStuff(false);

		public void OnEnable() => PreparePlaylistStuff();

		void PreparePlaylistStuff(bool rebuild = true) {
			var hasLib = IPA.Loader.PluginManager.GetPluginFromId("BeatSaberPlaylistsLib") != null;
			if(playlistDropdown != null)
				playlistDropdown.Interactable = hasLib;

			if(!rebuild)
				return;

			// The dropdown keeps a reference to this exact list, so it has to be updated in place after parsing
			playlists ??= new List<object>() { Config.filter_playlist_default };

			if(hasLib)
				Task.Run(LoadPlaylistsList);
		}

		void LoadPlaylistsList() {
			var names = BeatSaberPlaylistsLib.PlaylistManager.DefaultManager.GetAllPlaylists(true).Select(x => x.Title).Distinct().ToList();

			_ = IPA.Utilities.Async.UnityMainThreadTaskScheduler.Factory.StartNew(() => {
				playlists.RemoveRange(1, playlists.Count - 1);
				playlists.AddRange(names);

				if(playlistDropdown != null) {
					playlistDropdown.UpdateChoices();
					playlistDropdown.ReceiveValue();
				}
			});
		}

		[UIComponent("button_advancedFiltersConfig")] readonly NoTransitionsButton advancedFiltersConfigButton = null;

		bool filter_enableAdvancedFilters {
			get => config.songFilteringConfig.enableAdvancedFilters;
			set {
				if(advancedFiltersConfigButton != null)
					advancedFiltersConfigButton.interactable = value;
				config.songFilteringConfig.enableAdvancedFilters = value;
			}
		}

		[UIAction("ClearData")]
		void ClearData() {
			songQueue.Clear();
			playedSongList.ResetPerformanceData();
		}

		[UIComponent("label_songCount")] readonly TextMeshProUGUI filteredSongsLabel = null;
		[UIComponent("button_startLevel")] readonly NoTransitionsButton startLevelButton = null;


		[UIAction("StartWorkout")]
		async void StartWorkout() {
			startLevelButton.interactable = false;
			filteredSongsLabel.text = $"Filtering songs...";
			parserParams.EmitEvent("OpenStartModal");
			var playable = 0;
			try {
				mapPool.SetFilterConfig(Config.Instance.songFilteringConfig);
				await Task.Run(() => mapPool.ProcessBeatmapPool());
				playable = (mapPool?.filteredLevels?.Count ?? 0);
				filteredSongsLabel.text = $"{playable} songs ready";
			} catch(Exception ex) {
				filteredSongsLabel.text = $"Failed to build the song pool";
				Plugin.Log.Error("Failed to build song pool:");
				Plugin.Log.Error(ex);
				return;
			}

			startLevelButton.interactable = playable > 0;

			if(playable > 0) {
				// We cannot require 2 songs to be played if there is only one..
				songQueue.SetRequeueBlockListSize(Math.Min(playable - 1, Config.Instance.queue_requeueLimit));
			}
		}

		// "Workout length" slider (bottom of the setup menu). Proxies Config.workout_length_minutes
		// so the chosen length is written to the config and remembered between sessions
		[UIValue("playDuration")] int playDuration {
			get => config.workout_length_minutes;
			set => config.workout_length_minutes = Mathf.Clamp(value, 3, 120);
		}
		string PlayTimeFormatter(int mins) => mins == 69 ? "69 Nice!" : mins == 96 ? "96.41 的笑容都没你的" : $"{mins} Minutes";

		[UIAction("StartGame")]
		void StartGame() {
			anlasser.Start(60 * playDuration);
		}


		readonly string version = $"Version {Assembly.GetExecutingAssembly().GetName().Version.ToString(3)} by lmcnjmiller";

		[UIAction("OpenWeightsClicked")]
		void OpenWeightsClicked() => ShredSaberFlowCoordinator.ShowWeights();
	}
}
