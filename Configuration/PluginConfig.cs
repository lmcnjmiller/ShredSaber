using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using IPA.Config.Stores;
using IPA.Config.Stores.Attributes;
using IPA.Utilities;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProtoBuf;
using Zenject;

namespace ShredSaber {
	[ProtoContract(SkipConstructor = true)]
	class SongFilteringConfig {
		[ProtoMember(1)] public int minSeconds = 15;

		[ProtoMember(2)] public bool allowME = true;

		[ProtoMember(3)] public bool enableAdvancedFilters = false;
		[ProtoMember(4)] public float advanced_njs_min = 0f;
		[ProtoMember(5)] public float advanced_njs_max = 30f;
		[ProtoMember(6)] public float advanced_nps_min = 0f;
		[ProtoMember(7)] public float advanced_nps_max = 30f;
		[ProtoMember(8)] public int advanced_bpm_min = 0;
		[ProtoMember(9)] public bool advanced_only_ranked = false;
		[ProtoMember(10)] public int advanced_uploadDate_min = 0;

		public SongFilteringConfig Copy() {
			return (SongFilteringConfig)MemberwiseClone();
		}
	}

	[ProtoContract(SkipConstructor = true)]
	class SongPerformanceStats {
		[ProtoMember(1)] public int clears = 0;
		[ProtoMember(2)] public int fails = 0;
	}

	class Config {
		public static Config Instance;

		public static readonly List<DateTime> hideOlderThanOptions = BuilDateTimeList();
		static List<DateTime> BuilDateTimeList() {
			var hideOlderThanOptions = new List<DateTime>();

			for(var x = new DateTime(2018, 5, 1); x < DateTime.Now; x = x.AddMonths(1))
				hideOlderThanOptions.Add(x);

			return hideOlderThanOptions;
		}


		public int queue_requeueLimit = 32;
		public bool performance_ordering_enabled = false;
		// Persisted across sessions - songs that were failed stay deprioritized until cleared again
		public List<string> failed_songs = new List<string>();
		// Per-song completion stats (keyed by normalized level id), persisted across sessions
		public Dictionary<string, SongPerformanceStats> song_performance = new Dictionary<string, SongPerformanceStats>();
		// Manual per-song pick-weight overrides (keyed by normalized level id), edited via the
		// "Song Weights" menu panel. While performance ordering is on, a song with an override
		// is weighted by this value instead of its completion rate; absent = derived weight
		// (completion rate, neutral 1.0 with no recorded outcomes)
		public Dictionary<string, float> song_weight_overrides = new Dictionary<string, float>();
		// Testing toggle: turning it off stops recording song outcomes - fails and clears no
		// longer touch the failed-songs tier or the completion stats above (existing data is
		// left alone, session logic like fail-skipping is unaffected). Defaults to on so the
		// current behavior is preserved
		public bool record_performance = true;

		public SongFilteringConfig songFilteringConfig = new SongFilteringConfig();

		public const string filter_playlist_default = "None (All Songs)";
		public string filter_playlist = filter_playlist_default;
		public bool filter_playlist_onlyHighlighted = true;

		public bool jumpcut_enabled = false;
		// Maybe at some point. I feel like this would be a massive pain
		//public bool jumpcut_tryKeepParity = false;f
		public float transition_reactionTime = 0.5f;
		public float transition_gracePeriod = 0.4f;
		public bool skip_failed_song = false;
		public int jumpcut_minSeconds = 10;
		public int jumpcut_maxSeconds = 30;

		public bool random_prefer_top_diff = false;

		// How songs are picked during a session - one of SelectionModes, steered by the
		// SongDifficultyIndex intensity scores (see SongQueueManager for what each mode does).
		// "Random" preserves the classic shuffle; validated in Sanitize
		public string selection_mode = "Random";

		public static readonly string[] SelectionModes = { "Random", "Progressive", "Descending", "Interval", "Balanced" };

		// Workout length in minutes - the "Workout length" slider at the bottom of the setup
		// menu. Persisted so the chosen length is remembered between sessions (slider range
		// 3-120, enforced by Sanitize; the fake beatmap builder rejects > 120 minutes)
		public int workout_length_minutes = 30;

		// Floating in-game info panel to the right of the player during a session
		public bool show_session_info = false;
		// Brief title splash in front of the player when a new song switches in
		public bool show_song_splash = false;
		// Final Boss mode: when the session timer runs out, play one of the failed songs
		// as a final boss battle instead of ending the session
		public bool final_boss_mode = false;
		// How far the last song of a session may run past the session timer (seconds). Song
		// selection skips tracks that would push the session end further out than this, so a
		// song started near the end cannot make the session overrun by a lot. 0 = the last
		// song has to fit entirely into the remaining time
		public int max_session_overtime = 180;


		void Sanitize() {
			if(song_weight_overrides != null) {
				// Drop entries with values the selection can not use (negative / NaN)
				List<string> invalidOverrides = null;

				foreach(var kv in song_weight_overrides) {
					if(float.IsNaN(kv.Value) || kv.Value < 0f)
						(invalidOverrides ??= new List<string>()).Add(kv.Key);
				}

				if(invalidOverrides != null) {
					foreach(var id in invalidOverrides)
						song_weight_overrides.Remove(id);
				}
			}

			if(songFilteringConfig.minSeconds < 15)
				songFilteringConfig.minSeconds = 15;

			if(jumpcut_minSeconds < 5)
				jumpcut_minSeconds = 5;

			if(transition_gracePeriod > 1.2f)
				transition_gracePeriod = 1.2f;

			if(transition_reactionTime > 10f)
				transition_reactionTime = 10f;
			else if(transition_reactionTime < 0.3f)
				transition_reactionTime = 0.3f;

			if(max_session_overtime > 600)
				max_session_overtime = 600;
			else if(max_session_overtime < 0)
				max_session_overtime = 0;

			if(workout_length_minutes > 120)
				workout_length_minutes = 120;
			else if(workout_length_minutes < 3)
				workout_length_minutes = 3;

			// Unknown / missing mode values fall back to the classic shuffle
			if(string.IsNullOrEmpty(selection_mode) || Array.IndexOf(SelectionModes, selection_mode) < 0)
				selection_mode = "Random";
		}

		static readonly string configPath = Path.Combine(UnityGame.UserDataPath, $"{typeof(Config).Namespace}.json");
		// Pre-rebrand config file (Shaffuru/Nicks Mod era). On first launch of ShredSaber, user-facing
		// settings are migrated from it - performance data (failed songs, completion stats, weight
		// overrides) is deliberately NOT carried over.
		static readonly string legacyConfigPath = Path.Combine(UnityGame.UserDataPath, "Shaffuru.json");
		static readonly string[] migrationExcludedFields = { nameof(failed_songs), nameof(song_performance), nameof(song_weight_overrides) };

		void MigrateSettingsFromLegacy() {
			if(!File.Exists(legacyConfigPath))
				return;

			try {
				var legacy = JsonConvert.DeserializeObject<Dictionary<string, JToken>>(File.ReadAllText(legacyConfigPath));
				if(legacy == null)
					return;

				int migrated = 0;
				foreach(var field in typeof(Config).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) {
					if(migrationExcludedFields.Contains(field.Name))
						continue;

					if(legacy.TryGetValue(field.Name, out var token) && token.Type != JTokenType.Null) {
						field.SetValue(this, token.ToObject(field.FieldType));
						migrated++;
					}
				}

				Plugin.Log.Info($"Migrated {migrated} settings from legacy Shaffuru.json (performance / failed-songs / weight data not carried over)");
			} catch (Exception ex) {
				Plugin.Log.Warn("Failed to migrate legacy Shaffuru.json settings: " + ex.Message);
			}
		}

		static readonly JsonSerializerSettings leanDeserializeSettings = new JsonSerializerSettings {
			NullValueHandling = NullValueHandling.Ignore,
			Error = (se, ev) => {
#if DEBUG
				Plugin.Log.Warn("Failed JSON deserialize:");
				Plugin.Log.Warn(ev.ErrorContext.Error);
#endif
				ev.ErrorContext.Handled = true;
			}
		};

		public void Load() {
			if(File.Exists(configPath)) {
				try {
					JsonConvert.PopulateObject(File.ReadAllText(configPath), this, leanDeserializeSettings);
				} catch (Exception ex) {
					Plugin.Log.Error("Failed to load Config - Resetting to default:");
					Plugin.Log.Error(ex);
				}

				songFilteringConfig ??= new SongFilteringConfig();
				song_weight_overrides ??= new Dictionary<string, float>();

				Sanitize();
			} else {
				songFilteringConfig ??= new SongFilteringConfig();
				MigrateSettingsFromLegacy();
				Save();
			}
		}

		public void Save() {
			File.WriteAllText(configPath, JsonConvert.SerializeObject(this, Formatting.Indented));
		}

		public Config() {
			Instance = this;
			Load();
		}
	}
}
