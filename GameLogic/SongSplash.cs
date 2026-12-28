using System;
using System.Linq;
using BeatSaberMarkupLanguage.FloatingScreen;
using HMUI;
using ShredSaber.AppLogic;
using TMPro;
using UnityEngine;
using Zenject;

namespace ShredSaber.GameLogic {
	/// <summary>
	/// Next-song title splash: when a new song switches in (normal transition or fail-skip),
	/// briefly shows the song's title on a floating screen in front of the player.
	/// Rendered like the session info panel (Enhancements-style FloatingScreen + BSML view,
	/// SongSplashView), just placed in front instead of to the right.
	/// Also carries the Final Boss mode announcement: the boss switch shows "BOSS BATTLE"
	/// (plus the failed song the player is about to face) instead of the normal title - that
	/// splash belongs to final_boss_mode and is shown regardless of the title splash toggle.
	/// The boss announcement gets extra fanfare: deep-red theme with a glowing title, a
	/// breathing scale pulse and a low procedural sting.
	/// Bound per session in GameInstaller.IngameInstaller and destroyed with the scene.
	/// </summary>
	class SongSplash : ITickable, IDisposable {
		// Screen size in BSML floating-screen units - the screen scales at 0.02, so one unit
		// is ~2 cm. 84 x 24 units = ~1.68 x 0.48 m.
		const float ScreenWidth = 84f;
		const float ScreenHeight = 24f;
		// Glyph sizes in the same units - applied to the view before it gets parsed
		const float TitleFontSize = 5.2f;
		const float SubtitleFontSize = 3.6f;
		// Distance in front of the player where the splash floats
		const float ForwardDistance = 2.2f;
		// Height relative to the player's camera (0 = eye level - the splash sits centered
		// in the player's view)
		const float HeightOffset = 0f;
		// How long the splash stays up after a song switched in
		const float ShowDuration = 4f;
		// The boss announcement gets a bigger title and stays up until the boss song is under
		// way - the transition places the first notes ~reactionTime/2 into itself
		const float BossTitleFontSize = 6.8f;
		// Boss fanfare: the screen breathes (scale pulse) while the announcement is up, and
		// a low sting plays when it appears
		const float BossPulseSpeed = 6f;
		const float BossPulseAmount = 0.07f;
		const float BossStingVolume = 0.55f;
		const int MaxTitleLength = 42;
		const int MaxSubtitleLength = 60;

		sealed class SplashContent {
			public readonly string title;
			public readonly string subtitle;
			public readonly bool isBoss;

			public SplashContent(string title, string subtitle, bool isBoss = false) {
				this.title = title;
				this.subtitle = subtitle;
				this.isBoss = isBoss;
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
		bool _bossSplashShowing;
		// FloatingScreen scales its root at 0.02 - captured so the boss pulse can
		// modulate it without drifting, and restored when the splash is re-shown/hidden
		Vector3 _baseScreenScale = Vector3.one;
		AudioSource _audioSource;
		AudioClip _bossSting;

		public SongSplash(QueueProcessor queueProcessor) {
			this.queueProcessor = queueProcessor;
			queueProcessor.switchedToNewSong += OnSwitched;
		}

		void OnSwitched(ShredSaberSong song, LoadedDifficultyBeatmap beatmap, IReadonlyBeatmapData beatmapData) {
			var level = beatmap?.level;
			var isBoss = queueProcessor.isBossSwitch;

			string title;
			string subtitle;

			if(isBoss) {
				// Final boss: the BOSS BATTLE announcement replaces the normal title splash and
				// names the failed song the player is about to face
				title = "BOSS BATTLE";
				var songName = level != null ? level.songName : song.levelId;

				subtitle = level != null && !string.IsNullOrEmpty(level.songAuthorName)
					? songName + " - " + level.songAuthorName + " - " + beatmap.difficulty
					: songName;
			} else {
				title = level != null ? level.songName : song.levelId;
				subtitle = level != null && !string.IsNullOrEmpty(level.songAuthorName)
					? level.songAuthorName + " - " + beatmap.difficulty
					: beatmap?.difficulty.ToString() ?? string.Empty;
			}

			_pendingSplash = new SplashContent(title, subtitle, isBoss);
		}

		public void Tick() {
			var toggleOn = Config.Instance.show_song_splash;
			var pending = _pendingSplash;

			if(!toggleOn) {
				// The optional title splash is off - discard normal pending splashes. The boss
				// announcement belongs to Final Boss mode and is shown regardless of this toggle.
				if(pending != null && !pending.isBoss)
					_pendingSplash = null;

				pending = _pendingSplash;

				if(pending == null && !_bossSplashShowing) {
					_showUntil = -1f;

					if(_screen != null && _screen.gameObject.activeSelf)
						_screen.gameObject.SetActive(false);

					return;
				}
			}

			var pendingBoss = pending != null && pending.isBoss;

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
							_bossSplashShowing = pendingBoss;
							_view.Title = Truncate(pending.title, MaxTitleLength);
							_view.Subtitle = Truncate(pending.subtitle, MaxSubtitleLength);
							// The font size is a UIValue binding - setting it re-scales the title
							_view.TitleSize = pendingBoss ? BossTitleFontSize : TitleFontSize;
							// Boss fanfare: red glow theme vs. the normal dark theme
							_view.ApplyStyle(pendingBoss);
							// Undo any pulse left over from a previous boss announcement
							_screen.transform.localScale = _baseScreenScale;
							_screen.gameObject.SetActive(true);

							if(pendingBoss)
								PlayBossSting();

							// The boss splash stays up until the boss song is under way - the
							// transition places the first notes ~reactionTime/2 into itself
							_showUntil = Time.time + (pendingBoss
								? Mathf.Max(ShowDuration, Config.Instance.transition_reactionTime * 0.5f + 2f)
								: ShowDuration);
						}
					}

					// Font not resolved yet: stay pending, EnsureFont throttles the retries
				}
			} else if(_showUntil > 0f && Time.time >= _showUntil) {
				_showUntil = -1f;
				_bossSplashShowing = false;

				if(_screen != null && _screen.gameObject.activeSelf) {
					// Undo the pulse so the hidden screen doesn't keep a scaled transform
					_screen.transform.localScale = _baseScreenScale;
					_screen.gameObject.SetActive(false);
				}
			}

			// Boss fanfare: the announcement breathes while it is up
			if(_bossSplashShowing && _screen != null && _screen.gameObject.activeSelf)
				_screen.transform.localScale = _baseScreenScale
					* (1f + BossPulseAmount * Mathf.Sin(Time.time * BossPulseSpeed));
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

			// Centered in front of the player, at eye level
			var pos = camT.position + camT.forward * ForwardDistance;
			pos.y = camT.position.y + HeightOffset;

			// A world-space screen reads correctly from its local -Z side, so point +Z away
			// from the player's head (the splash tilts slightly down towards them)
			var rot = Quaternion.LookRotation(pos - camT.position);

			// Enhancements-style display: a BSML FloatingScreen hosting a BSML view
			_screen = FloatingScreen.CreateFloatingScreen(new Vector2(ScreenWidth, ScreenHeight), false, pos, rot);
			_screen.gameObject.name = "ShredSaber Song Splash";
			_baseScreenScale = _screen.transform.localScale;

			// 2D source for the boss sting - constant volume, plays in both ears regardless
			// of where the screen is
			_audioSource = _screen.gameObject.AddComponent<AudioSource>();
			_audioSource.playOnAwake = false;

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

		void PlayBossSting() {
			if(_audioSource == null)
				return;

			if(_bossSting == null)
				_bossSting = MakeBossSting();

			_audioSource.PlayOneShot(_bossSting, BossStingVolume);
		}

		// Procedural boss sting: a low power-chord "braam" (C2/G2/C3/G3 with a sawtooth-ish
		// harmonic stack, slight vibrato and a swell envelope) - generated in code so no
		// audio asset is needed. ~2 s, moderate peak level
		static AudioClip MakeBossSting() {
			const int rate = 44100;
			const float duration = 2f;
			int samples = (int)(rate * duration);
			var data = new float[samples];

			var freqs = new[] { 65.41f, 98f, 130.81f, 196f };
			var amps = new[] { 1f, 0.7f, 0.6f, 0.45f };

			for(int i = 0; i < samples; i++) {
				float t = (float)i / rate;

				// Envelope: quick swell, hold, release over the last 0.6 s
				float env = Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((duration - t) / 0.6f);
				float sample = 0f;

				for(int n = 0; n < freqs.Length; n++) {
					// Slight vibrato so it doesn't sound like a test tone
					float f = freqs[n] * (1f + 0.004f * Mathf.Sin(2f * Mathf.PI * 5.5f * t));
					float phase = 2f * Mathf.PI * f * t;

					// Sawtooth-ish stack: harmonics 1-4 at 1/k amplitude
					for(int k = 1; k <= 4; k++)
						sample += Mathf.Sin(k * phase) / k;

					sample *= amps[n];
				}

				data[i] = sample * env * 0.12f;
			}

			var clip = AudioClip.Create("ShredSaber Boss Sting", samples, 1, rate, false);
			clip.SetData(data, 0);
			return clip;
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