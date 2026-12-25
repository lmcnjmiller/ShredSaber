using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Shaffuru.AppLogic;
using Shaffuru.Util;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Zenject;

namespace Shaffuru.GameLogic {
	/// <summary>
	/// In-game info display: a floating world-space panel 90 degrees to the right of the player
	/// (outside the normal playing view) showing the current song, song/session timers, an
	/// approximate end time, the pick-weight ranking and recently played songs.
	/// Bound per session in GameInstaller.IngameInstaller and destroyed with the scene.
	/// </summary>
	class SessionInfoPanel : ITickable, IDisposable {
		// Panel layout in canvas units; PanelScale converts them to meters
		const float PanelWidth = 100f;
		const float PanelHeight = 150f;
		const float PanelScale = 0.009f;
		const float FontSize = 5.5f;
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

		GameObject _root;
		TextMeshProUGUI _text;
		bool _positioned;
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
				if(_root != null && _root.activeSelf)
					_root.SetActive(false);
				return;
			}

			if(_root == null)
				EnsureConstructed();

			if(_root == null)
				return;

			if(!_positioned) {
				if(!TryPlace()) {
					_root.SetActive(false);
					return;
				}
			} else if(!_root.activeSelf) {
				_root.SetActive(true);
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

		bool TryPlace() {
			var camT = FindPlayerCamera();

			if(camT == null)
				return false;
			var pos = camT.position + camT.right * SideDistance;
			pos.y = camT.position.y + HeightOffset;

			_root.transform.position = pos;

			// A world-space canvas reads correctly from its local -Z side, so point +Z
			// away from the player (flattened so the panel stays upright)
			var away = pos - camT.position;
			away.y = 0f;

			if(away.sqrMagnitude > 0.0001f)
				_root.transform.rotation = Quaternion.LookRotation(away);

			_positioned = true;
			_root.SetActive(true);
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

		void EnsureConstructed() {
			if(_root != null || _giveUpOnFont)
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

			_root = new GameObject("Nicks Mod Session Info");

			var canvas = _root.AddComponent<Canvas>();
			canvas.renderMode = RenderMode.WorldSpace;

			var rootRt = _root.GetComponent<RectTransform>();
			rootRt.sizeDelta = new Vector2(PanelWidth, PanelHeight);
			_root.transform.localScale = Vector3.one * PanelScale;

			var bg = new GameObject("Background");
			bg.transform.SetParent(_root.transform, false);

			var bgRt = bg.AddComponent<RectTransform>();
			bgRt.anchorMin = Vector2.zero;
			bgRt.anchorMax = Vector2.one;
			bgRt.offsetMin = Vector2.zero;
			bgRt.offsetMax = Vector2.zero;

			bg.AddComponent<Image>().color = new Color(0.05f, 0.05f, 0.09f, 0.72f);

			var textGo = new GameObject("Text");
			textGo.transform.SetParent(_root.transform, false);

			_text = textGo.AddComponent<TextMeshProUGUI>();
			_text.font = font;
			_text.fontSize = FontSize;
			_text.alignment = TextAlignmentOptions.TopLeft;
			_text.enableWordWrapping = true;
			_text.overflowMode = TextOverflowModes.Ellipsis;
			// Song names may contain angle brackets - keep rich text off so they render literally
			_text.richText = false;
			_text.color = Color.white;

			var textRt = _text.rectTransform;
			textRt.anchorMin = Vector2.zero;
			textRt.anchorMax = Vector2.one;
			textRt.offsetMin = new Vector2(4f, 4f);
			textRt.offsetMax = new Vector2(-4f, -4f);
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
			if(_text == null)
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

			_text.text = sb.ToString();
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

			if(_root != null)
				GameObject.Destroy(_root);

			_root = null;
			_text = null;
		}
	}
}