using System;
using System.Linq;
using BeatSaberMarkupLanguage.FloatingScreen;
using HMUI;
using Shaffuru.AppLogic;
using TMPro;
using UnityEngine;
using Zenject;

namespace Shaffuru.GameLogic {
	/// <summary>
	/// Next-song title splash: when a new song switches in (normal transition or fail-skip),
	/// briefly shows the song's title on a floating screen in front of the player.
	/// Rendered like the session info panel (Enhancements-style FloatingScreen + BSML view,
	/// SongSplashView), just placed in front instead of to the right.
	/// Bound per session in GameInstaller.IngameInstaller and destroyed with the scene.
	/// </summary>
	class SongSplash : ITickable, IDisposable {
		// Screen size in BSML floating-screen units - the screen scales at 0.02, so one unit
		// is ~2 cm. 56 x 16 units = ~1.12 x 0.32 m.
		const float ScreenWidth = 56f;
		const float ScreenHeight = 16f;
		// Glyph sizes in the same units - applied to the view before it gets parsed
		const float TitleFontSize = 3.5f;
		const float SubtitleFontSize = 2.4f;
		// Distance in front of the player where the splash floats
		const float ForwardDistance = 2.2f;
		// Height relative to the player's camera (positive = above eye level)
		const float HeightOffset = 0.9f;
		// How long the splash stays up after a song switched in
		const float ShowDuration = 4f;
		const int MaxTitleLength = 42;
		const int MaxSubtitleLength = 60;

		sealed class SplashContent {
			public readonly string title;
			public readonly string subtitle;

			public SplashContent(string title, string subtitle) {
				this.title = title;
				this.subtitle = subtitle;
			}
		}

		readonly QueueProcessor queueProcessor;

		// Written by the switchedToNewSong event - which can fire from an async continuation
		// off the main thread - and consumed/cleared by Tick on the main thread. A single
		// immutable snapshot reference keeps that race harmless.
		volatile SplashContent _pendingSplash;

		FloatingScreen _screen;
		SongSplashView _view;
		TMP_FontAsset _font;
		float _showUntil = -1f;
		float _nextFontRetry;
		int _fontResolveAttempts;
		bool _giveUpOnFont;

		public SongSplash(QueueProcessor queueProcessor) {
			this.queueProcessor = queueProcessor;
			queueProcessor.switchedToNewSong += OnSwitched;
		}

		void OnSwitched(ShaffuruSong song, LoadedDifficultyBeatmap beatmap, IReadonlyBeatmapData beatmapData) {
			var level = beatmap?.level;
			var title = level != null ? level.songName : song.levelId;
			var subtitle = level != null && !string.IsNullOrEmpty(level.songAuthorName)
				? level.songAuthorName + " - " + beatmap.difficulty
				: beatmap?.difficulty.ToString() ?? string.Empty;

			_pendingSplash = new SplashContent(title, subtitle);
		}

		public void Tick() {
			if(!Config.Instance.show_song_splash) {
				_pendingSplash = null;
				_showUntil = -1f;

				if(_screen != null && _screen.gameObject.activeSelf)
					_screen.gameObject.SetActive(false);

				return;
			}

			var pending = _pendingSplash;

			if(pending != null) {
				if(_giveUpOnFont) {
					_pendingSplash = null;
				} else {
					EnsureFont();

					if(_font != null) {
						if(_screen == null && !TryBuildAndPlace()) {
							// Camera not found yet - keep the splash pending, retry next tick
						} else {
							_pendingSplash = null;
							_view.Title = Truncate(pending.title, MaxTitleLength);
							_view.Subtitle = Truncate(pending.subtitle, MaxSubtitleLength);
							_screen.gameObject.SetActive(true);
							_showUntil = Time.time + ShowDuration;
						}
					}

					// Font not resolved yet: stay pending, EnsureFont throttles the retries
				}
			} else if(_showUntil > 0f && Time.time >= _showUntil) {
				_showUntil = -1f;

				if(_screen != null && _screen.gameObject.activeSelf)
					_screen.gameObject.SetActive(false);
			}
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
					Plugin.Log.Warn("Song splash: no UI font found - splash disabled for this session");
				}

				return;
			}

			_font = font;
		}

		bool TryBuildAndPlace() {
			var camT = FindPlayerCamera();

			if(camT == null)
				return false;

			// In front of the player, above the note highway
			var pos = camT.position + camT.forward * ForwardDistance;
			pos.y = camT.position.y + HeightOffset;

			// A world-space screen reads correctly from its local -Z side, so point +Z away
			// from the player's head (the splash tilts slightly down towards them)
			var rot = Quaternion.LookRotation(pos - camT.position);

			// Enhancements-style display: a BSML FloatingScreen hosting a BSML view
			_screen = FloatingScreen.CreateFloatingScreen(new Vector2(ScreenWidth, ScreenHeight), false, pos, rot);
			_screen.gameObject.name = "Nicks Mod Song Splash";

			// BeatSaberUI.CreateViewController adds what a ViewController requires on its
			// GameObject first (RectTransform, Canvas, and a concrete VRGraphicRaycaster -
			// HMUI.ViewController has [RequireComponent(typeof(BaseRaycaster))], which is
			// abstract, so a plain AddComponent would be refused). Returns it inactive;
			// SetRootViewController activates and parents it to the screen.
			_view = BeatSaberMarkupLanguage.BeatSaberUI.CreateViewController<SongSplashView>();
			_view.Font = _font;
			_view.TitleSize = TitleFontSize;
			_view.SubtitleSize = SubtitleFontSize;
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