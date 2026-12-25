using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage.FloatingScreen;
using HMUI;
using Shaffuru.AppLogic;
using Shaffuru.Util;
using TMPro;
using UnityEngine;
using Zenject;

namespace Shaffuru.GameLogic {
	/// <summary>
	/// In-game info display: a floating panel 90 degrees to the right of the player
	/// (outside the normal playing view) showing the current song, song/session timers, an
	/// approximate end time, the pick-weight ranking and recently played songs.
	/// Rendered like the Enhancements mod's in-game panels: a BSML FloatingScreen hosting
	/// a BSML view (SessionInfoView) instead of a hand-built canvas.
	/// Bound per session in GameInstaller.IngameInstaller and destroyed with the scene.
	/// </summary>
	class SessionInfoPanel : ITickable, IDisposable {
		// Panel size in BSML floating-screen units - the screen scales at 0.02, so one unit
		// is ~2 cm. 45 x 67.5 units = ~0.9 x 1.35 m, the footprint of the old 100 x 150
		// canvas at 0.009 scale.
		const float ScreenWidth = 45f;
		const float ScreenHeight = 67.5f;
		// Glyph size in the same units (~5 cm) - applied to the view before it gets parsed
		const float FontSize = 2.5f;
		// Distance to the right of the player where the panel floats
		const float SideDistance = 1.8f;
		// Height relative to the player's camera (positive = above eye level)
		const float HeightOffset = 0.95f;
		const float RefreshInterval = 0.4f;
		const int MaxRankedSongs = 5;
		const int MaxPlayedShown = 5;

		const byte OutcomePlaying = 0;
		const byte OutcomeCleared = 1;
		const byte OutcomeFailed = 2;

		struct PanelEntry {
			public string levelId;
			public string name;
			public string author;
			public string diff;
			public float length;
			public byte outcome;
		}

		readonly QueueProcessor queueProcessor;
		readonly PlayedSongList playedSongList;
		readonly MapPool mapPool;
		readonly SongQueue songQueue;
		readonly AudioTimeWrapper audioTimeWrapper;

		readonly List<PanelEntry> _history = new List<PanelEntry>(64);
		readonly List<(string name, float weight)> _candidates = new List<(string, float)>(256);
		readonly StringBuilder _sb = new StringBuilder(1024);

		FloatingScreen _screen;
		SessionInfoView _view;
		TMP_FontAsset _font;
		float _lastRefresh = -999f;
		float _nextFontRetry;
		int _fontResolveAttempts;
		bool _giveUpOnFont;

		public SessionInfoPanel(
			QueueProcessor queueProcessor,
			PlayedSongList playedSongList,
			MapPool mapPool,
			SongQueue songQueue,
			AudioTimeWrapper audioTimeWrapper
		) {
			this.queueProcessor = queueProcessor;
			this.playedSongList = playedSongList;
			this.mapPool = mapPool;
			this.songQueue = songQueue;
			this.audioTimeWrapper = audioTimeWrapper;

			queueProcessor.switchedToNewSong += OnSwitched;
		}

		public void Tick() {
			if(!Config.Instance.show_session_info) {
				if(_screen != null && _screen.gameObject.activeSelf)
					_screen.gameObject.SetActive(false);
				return;
			}

			if(_screen == null) {
				EnsureFont();

				if(_font == null)
					return; // font not resolved yet - retry next tick

				if(!TryBuildAndPlace())
					return; // camera not found yet - retry next tick
			} else if(!_screen.gameObject.activeSelf) {
				_screen.gameObject.SetActive(true);
			}

			if(Time.time - _lastRefresh < RefreshInterval)
				return;

			_lastRefresh = Time.time;
			RebuildText();
		}

		void OnSwitched(ShaffuruSong song, LoadedDifficultyBeatmap beatmap, IReadonlyBeatmapData beatmapData) {
			// The previous song is done now: it either played out (= cleared) or was the one that failed.
			// At this point the failed mark has already been resolved by QueueProcessor, so IsFailed is reliable.
			if(_history.Count > 0) {
				var prev = _history[_history.Count - 1];
				prev.outcome = playedSongList.IsFailed(prev.levelId) ? OutcomeFailed : OutcomeCleared;
				_history[_history.Count - 1] = prev;
			}

			_history.Add(new PanelEntry {
				levelId = song.levelId,
				name = beatmap?.level != null ? beatmap.level.songName : song.levelId,
				author = beatmap?.level != null ? beatmap.level.songAuthorName : string.Empty,
				diff = beatmap != null ? beatmap.difficulty.ToString() : string.Empty,
				length = song.length ?? 0f,
				outcome = OutcomePlaying
			});
		}

		void EnsureFont() {
			if(_giveUpOnFont)
				return;

			// Font resolution can fail while the scene is still settling - throttle the retries
			if(Time.time < _nextFontRetry)
				return;

			var font = ResolveFont();

			if(font == null) {
				_nextFontRetry = Time.time + 2f;

				if(++_fontResolveAttempts >= 10) {
					_giveUpOnFont = true;
					Plugin.Log.Warn("Session info panel: no UI font found - panel disabled for this session");
				}

				return;
			}

			_font = font;
		}

		bool TryBuildAndPlace() {
			var camT = FindPlayerCamera();

			if(camT == null)
				return false;

			var pos = camT.position + camT.right * SideDistance;
			pos.y = camT.position.y + HeightOffset;

			// A world-space screen reads correctly from its local -Z side, so point +Z
			// away from the player (flattened so the panel stays upright)
			var away = pos - camT.position;
			away.y = 0f;

			var rot = away.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(away) : Quaternion.identity;

			// Enhancements-style display: a BSML FloatingScreen hosting a BSML view
			_screen = FloatingScreen.CreateFloatingScreen(new Vector2(ScreenWidth, ScreenHeight), false, pos, rot);
			_screen.gameObject.name = "Nicks Mod Session Info";

			// BeatSaberUI.CreateViewController adds what a ViewController requires on its
			// GameObject first (RectTransform, Canvas, and a concrete VRGraphicRaycaster -
			// HMUI.ViewController has [RequireComponent(typeof(BaseRaycaster))], which is
			// abstract, so a plain AddComponent would be refused). Returns it inactive;
			// SetRootViewController activates and parents it to the screen.
			_view = BeatSaberMarkupLanguage.BeatSaberUI.CreateViewController<SessionInfoView>();
			_view.Font = _font;
			_view.FontSize = FontSize;
			// Parsing (including the #post-parse font apply) happens synchronously inside
			// SetRootViewController; the view gets parented to the screen and is destroyed
			// with it
			_screen.SetRootViewController(_view, ViewController.AnimationType.None);
			return true;
		}

		static Transform FindPlayerCamera() {
			var main = Camera.main;

			if(main != null)
				return main.transform;

			// Fallbacks - the gameplay camera should be tagged MainCamera, but don't rely on it
			var eye = GameObject.Find("Camera (eye)");

			if(eye != null) {
				foreach(var c in eye.GetComponentsInChildren<Camera>(true))
					return c.transform;
			}

			foreach(var c in GameObject.FindObjectsOfType<Camera>())
				if(c.isActiveAndEnabled)
					return c.transform;

			return null;
		}

		static TMP_FontAsset ResolveFont() {
			// The game's main UI font - BSML caches it once any BSML view was parsed (i.e. in the menu)
			try {
				var f = BeatSaberMarkupLanguage.BeatSaberUI.MainTextFont;

				if(f != null)
					return f;
			} catch { }

			try {
				var defaultFont = TMP_Settings.defaultFontAsset;

				if(defaultFont != null)
					return defaultFont;
			} catch { }

			try {
				return Resources.FindObjectsOfTypeAll<TMP_FontAsset>().FirstOrDefault(x => x != null);
			} catch {
				return null;
			}
		}

		void RebuildText() {
			if(_view == null)
				return;

			var sb = _sb.Clear();
			var played = _history;
			var sessionTime = audioTimeWrapper.songTime;
			var sessionLength = audioTimeWrapper.songLength;

			sb.Append("- Nicks Mod -\n");

			if(played.Count > 0) {
				var cur = played[played.Count - 1];

				sb.Append("> ").Append(Truncate(cur.name, 42)).Append('\n');
				sb.Append("  ");

				if(!string.IsNullOrEmpty(cur.author))
					sb.Append(Truncate(cur.author, 30));

				if(!string.IsNullOrEmpty(cur.diff)) {
					if(!string.IsNullOrEmpty(cur.author))
						sb.Append(" - ");
					sb.Append(cur.diff);
				}

				sb.Append('\n');

				// Current song timer (session-relative)
				if(cur.length > 0f) {
					var songEnd = queueProcessor.switchToNextBeatmapAt;
					var elapsed = Mathf.Clamp(sessionTime - (songEnd - cur.length), 0f, cur.length);
					sb.Append("Song ").Append(FormatTime(elapsed)).Append(" / ").Append(FormatTime(cur.length)).Append('\n');
				}

				// Performance info of the current song
				var rate = playedSongList.GetCompletionRate(cur.levelId);

				if(rate >= 0f) {
					sb.Append("This song: ").Append((int)(rate * 100f + 0.5f)).Append("%");

					if(Config.Instance.song_performance.TryGetValue(MapUtil.GetLevelIdWithoutUniquenessAddition(cur.levelId), out var stats))
						sb.Append(" (").Append(stats.clears).Append("C / ").Append(stats.fails).Append("F)");

					sb.Append('\n');

					if(playedSongList.IsFailed(cur.levelId))
						sb.Append("  [in failed-last tier]\n");
				} else {
					sb.Append("This song: no stats yet\n");
				}
			} else {
				sb.Append("Waiting for the first song...\n");
			}

			// Session timer + approximate end time (wall clock). Past the session end the elapsed
			// time keeps counting - the session is in overtime, letting the current song finish
			sb.Append("Session ").Append(FormatTime(sessionTime))
			  .Append(" / ").Append(FormatTime(sessionLength)).Append('\n');

			// Normally the session ends with the timer; if the timer ran out while a song was still
			// playing, it ends when that song finishes instead
			var remaining = sessionTime < sessionLength
				? sessionLength - sessionTime
				: Mathf.Max(0f, queueProcessor.switchToNextBeatmapAt - sessionTime);

			sb.Append("Ends ~").Append(DateTime.Now.AddSeconds(remaining).ToString("HH:mm")).Append('\n');

			sb.Append(played.Count).Append(" songs played");

			var queued = songQueue.queue?.Count ?? 0;

			if(queued > 0)
				sb.Append(" - ").Append(queued).Append(" queued");

			sb.Append('\n');

			// Pick-weight ranking
			if(Config.Instance.performance_ordering_enabled)
				AppendWeightRanking(sb);
			else
				sb.Append("-- Up next --\nuniform picks (ordering off)\n");

			// Recently played songs (newest first, current one omitted - shown above)
			sb.Append("-- Played --\n");
			var shown = 0;

			for(var i = played.Count - 2; i >= 0 && shown < MaxPlayedShown; i--, shown++) {
				var e = played[i];
				sb.Append(e.outcome == OutcomeFailed ? "x " : "+ ").Append(Truncate(e.name, 38)).Append('\n');
			}

			if(played.Count - 1 - shown > 0)
				sb.Append("... ").Append(played.Count - 1 - shown).Append(" more\n");

			_view.InfoText = sb.ToString();
		}

		void AppendWeightRanking(StringBuilder sb) {
			var cands = _candidates;
			cands.Clear();

			var filtered = mapPool.filteredLevels;

			// filteredLevels can be mutated by a background download completing mid-enumeration
			// (same race upstream has at song boundaries - here we just refresh more often)
			try {
				if(filtered != null) {
					var allFailed = false;

					foreach(var fl in filtered) {
						if(songQueue.IsInHistory(fl.level.levelID))
							continue;

						if(playedSongList.IsFailed(fl.level.levelID)) {
							allFailed = true;
							continue;
						}

						var rate = playedSongList.GetCompletionRate(fl.level.levelID);
						cands.Add((fl.level.songName, rate < 0f ? 1f : rate));
					}

					// Mirror PickRandomValidSong: if everything eligible sits in the failed tier, those get played too
					if(cands.Count == 0 && allFailed) {
						foreach(var fl in filtered) {
							if(songQueue.IsInHistory(fl.level.levelID))
								continue;

							cands.Add((fl.level.songName, 1f));
						}
					}
				}
			} catch(InvalidOperationException) {
				// Pool changed underneath us - skip this refresh, the next one will pick it up
				sb.Append("-- Up next --\n... \n");
				return;
			}

			cands.Sort((a, b) => b.weight.CompareTo(a.weight));

			sb.Append("-- Up next (weight) --\n");

			if(cands.Count == 0) {
				sb.Append("no candidates left\n");
				return;
			}

			var shown = Math.Min(cands.Count, MaxRankedSongs);

			for(var i = 0; i < shown; i++)
				sb.Append(i + 1).Append(". ").Append(Truncate(cands[i].name, 32)).Append(" (").Append(cands[i].weight.ToString("0.00")).Append(")\n");

			if(cands.Count > shown)
				sb.Append("... +").Append(cands.Count - shown).Append(" more\n");
		}

		static string FormatTime(float seconds) {
			if(seconds < 0f)
				seconds = 0f;

			var ts = TimeSpan.FromSeconds(seconds);

			return ts.TotalHours >= 1f
				? string.Format("{0}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds)
				: string.Format("{0}:{1:00}", ts.Minutes, ts.Seconds);
		}

		static string Truncate(string s, int max) {
			return string.IsNullOrEmpty(s) || s.Length <= max ? s : s.Substring(0, max - 3) + "...";
		}

		public void Dispose() {
			queueProcessor.switchedToNewSong -= OnSwitched;

			// The view is parented under the screen and gets destroyed with it
			if(_screen != null)
				GameObject.Destroy(_screen.gameObject);

			_screen = null;
			_view = null;
		}
	}
}