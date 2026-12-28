using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using BeatSaberMarkupLanguage.FloatingScreen;
using HMUI;
using ShredSaber.AppLogic;
using ShredSaber.Util;
using TMPro;
using UnityEngine;
using Zenject;

namespace ShredSaber.GameLogic {
	/// <summary>
	/// In-game info display: a floating panel placed under the score multiplier gauge (in
	/// front of the player) showing the current song with its timer and stats, the session
	/// timer, an approximate end time and played/queued counts.
	/// Rendered like the Enhancements mod's in-game panels: a BSML FloatingScreen hosting
	/// a BSML view (SessionInfoView) instead of a hand-built canvas.
	/// Bound per session in GameInstaller.IngameInstaller and destroyed with the scene.
	/// </summary>
	class SessionInfoPanel : ITickable, IDisposable {
		// Panel size in BSML floating-screen units - the screen scales at 0.02, so one unit
		// is ~2 cm. 135 x 120 units = ~2.7 x 2.4 m.
		const float ScreenWidth = 135f;
		const float ScreenHeight = 120f;
		// Glyph size in the same units (~15 cm) - applied to the view before it gets parsed.
		// Scales with the screen so the text/panel ratio (and wrapping) stays the same
		const float FontSize = 7.5f;
		// How far below the multiplier gauge's transform the panel center sits (meters).
		// The gauge origin isn't necessarily its visual bottom - tune in-game if the gap
		// or overlap looks off
		const float GaugeDrop = 2.1f;
		// How far to the player's right the panel hangs from the gauge's center line (meters)
		const float RightShift = 0.8f;
		// Fallback placement (meters relative to the player camera) when the gauge can't
		// be found: in front of the player, at eye level
		const float FallbackForwardDistance = 2f;
		const float FallbackHeightOffset = 0f;
		// Keep looking for the gauge for this long (seconds since session start) before
		// falling back to the fixed placement
		const float GaugeSearchTimeout = 4f;
		const float RefreshInterval = 0.4f;
		// Progress bars are text overlays (see session-info.bsml): the fill string is N
		// '=' characters covering the track text's first N characters. This must match
		// the character count in the track texts in the .bsml.
		const int BarSegments = 18;

		struct PanelEntry {
			public string levelId;
			public string name;
			public string author;
			public float length;
			public string diff;
		}

		readonly QueueProcessor queueProcessor;
		readonly PlayedSongList playedSongList;
		readonly SongQueue songQueue;
		readonly AudioTimeWrapper audioTimeWrapper;

		readonly List<PanelEntry> _history = new List<PanelEntry>(64);
		readonly StringBuilder _sb = new StringBuilder(1024);

		FloatingScreen _screen;
		SessionInfoView _view;
		TMP_FontAsset _font;
		Transform _gauge;
		bool _gaugeSearchDone;
		float _sessionStart = -1f;
		float _lastRefresh = -999f;
		float _nextFontRetry;
		int _fontResolveAttempts;
		bool _giveUpOnFont;
		int _lastSongSegments = -1;
		int _lastSessionSegments = -1;

		public SessionInfoPanel(
			QueueProcessor queueProcessor,
			PlayedSongList playedSongList,
			SongQueue songQueue,
			AudioTimeWrapper audioTimeWrapper
		) {
			this.queueProcessor = queueProcessor;
			this.playedSongList = playedSongList;
			this.songQueue = songQueue;
			this.audioTimeWrapper = audioTimeWrapper;

			queueProcessor.switchedToNewSong += OnSwitched;
		}

		public void Tick() {
			if(_sessionStart < 0f)
				_sessionStart = Time.time;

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

			// Bars move smoothly every frame; the text block only rebuilds on the throttle below
			UpdateBars();

			if(Time.time - _lastRefresh < RefreshInterval)
				return;

			_lastRefresh = Time.time;
			RebuildText();
		}

		void OnSwitched(ShredSaberSong song, LoadedDifficultyBeatmap beatmap, IReadonlyBeatmapData beatmapData) {
			// The panel shows the current song (last entry) and the total played count, so the
			// list just grows - nothing to resolve or prune anymore (the outcome/history
			// display was removed)
			_history.Add(new PanelEntry {
				levelId = song.levelId,
				name = beatmap?.level != null ? beatmap.level.songName : song.levelId,
				author = beatmap?.level != null ? beatmap.level.songAuthorName : string.Empty,
				diff = beatmap != null ? beatmap.difficulty.ToString() : string.Empty,
				length = song.length ?? 0f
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

			if(!_gaugeSearchDone) {
				// The multiplier gauge is part of the gameplay HUD, which might not be set
				// up on the very first frames - keep looking for a bit before giving up
				_gauge = FindMultiplierGauge();

				if(_gauge != null) {
					_gaugeSearchDone = true;
				} else if(Time.time - _sessionStart < GaugeSearchTimeout) {
					return false; // retry next tick
				} else {
					_gaugeSearchDone = true; // give up - use the fallback placement
				}
			}

			// Shift right (player's right) so the panel hangs to the right of the gauge's
			// center line instead of centered under it
			var rightShift = camT.right * RightShift;

			Vector3 pos;
			Vector3 face;

			if(_gauge != null) {
				// Hang the panel under the multiplier gauge, facing the player's head
				pos = _gauge.position - Vector3.up * GaugeDrop + rightShift;
				face = pos - camT.position;
			} else {
				// Fallback: fixed spot in front of the player, at camera height
				pos = camT.position + camT.forward * FallbackForwardDistance + rightShift;
				face = pos - camT.position;
				face.y = 0f;
			}

			// A world-space screen reads correctly from its local -Z side, so point +Z
			// away from the player
			var rot = face.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(face) : Quaternion.identity;

			// Enhancements-style display: a BSML FloatingScreen hosting a BSML view
			_screen = FloatingScreen.CreateFloatingScreen(new Vector2(ScreenWidth, ScreenHeight), false, pos, rot);
			_screen.gameObject.name = "ShredSaber Session Info";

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

		static Transform FindMultiplierGauge() {
			// The base game's score multiplier gauge (ScoreMultiplierUIController - the
			// multiplier texts + progress bar). FindObjectsOfTypeAll also returns prefab
			// assets and inactive objects; prefab assets belong to no loaded scene, so the
			// scene check filters those out
			foreach(var c in Resources.FindObjectsOfTypeAll<ScoreMultiplierUIController>()) {
				if(c != null && c.gameObject.scene.IsValid())
					return c.transform;
			}

			return null;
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

			sb.Append("Ends ~ ").Append(DateTime.Now.AddSeconds(remaining).ToString("h:mm tt", CultureInfo.InvariantCulture)).Append('\n');

			sb.Append(played.Count).Append(" songs played");

			var queued = songQueue.queue?.Count ?? 0;

			if(queued > 0)
				sb.Append(" - ").Append(queued).Append(" queued");

			sb.Append('\n');

			_view.InfoText = sb.ToString();
		}

		/// <summary>
		/// Sets the song/session progress-bar fill strings (called every tick). Each fill is
		/// N '=' characters covering the track text's first N characters (N =
		/// round(progress * BarSegments)), so the bright fill overlays the dark track exactly.
		/// Only pushes to the view when the segment count changes.
		/// </summary>
		void UpdateBars() {
			if(_view == null)
				return;

			var sessionTime = audioTimeWrapper.songTime;
			var sessionLength = audioTimeWrapper.songLength;

			// Session progress - fills toward the timer, stays full during overtime
			var sessionProgress = sessionLength > 0f ? Mathf.Clamp01(sessionTime / sessionLength) : 0f;

			// Current-song progress - the song started at switchToNextBeatmapAt - length
			var songProgress = 0f;

			if(_history.Count > 0) {
				var cur = _history[_history.Count - 1];

				if(cur.length > 0f) {
					var elapsed = Mathf.Clamp(sessionTime - (queueProcessor.switchToNextBeatmapAt - cur.length), 0f, cur.length);
					songProgress = elapsed / cur.length;
				}
			}

			var songSegments = Mathf.RoundToInt(songProgress * BarSegments);
			var sessionSegments = Mathf.RoundToInt(sessionProgress * BarSegments);

			if(songSegments != _lastSongSegments) {
				_lastSongSegments = songSegments;
				_view.SongBarText = new string('=', songSegments);
			}

			if(sessionSegments != _lastSessionSegments) {
				_lastSessionSegments = sessionSegments;
				_view.SessionBarText = new string('=', sessionSegments);
			}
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