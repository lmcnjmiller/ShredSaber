using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ShredSaber.GameLogic {
	/// <summary>
	/// BSML view for the next-song title splash - displayed on a FloatingScreen in front of
	/// the player the same way the Enhancements mod shows its clock/timer panels and the
	/// SessionInfoView shows the session info. Fed by SongSplash. Created and attached by
	/// it, not via Zenject.
	/// </summary>
	[HotReload(RelativePathToLayout = @"Views/song-splash.bsml")]
	[ViewDefinition("ShredSaber.GameLogic.Views.song-splash.bsml")]
	class SongSplashView : BSMLAutomaticViewController {
		[UIComponent("splash-bg")] readonly Image backgroundImage = null;
		[UIComponent("splash-title")] readonly TextMeshProUGUI titleText = null;
		[UIComponent("splash-subtitle")] readonly TextMeshProUGUI subtitleText = null;

		string _title = string.Empty;
		string _subtitle = string.Empty;

		[UIValue("title")]
		internal string Title {
			get => _title;
			set {
				_title = value;
				NotifyPropertyChanged();
			}
		}

		[UIValue("subtitle")]
		internal string Subtitle {
			get => _subtitle;
			set {
				_subtitle = value;
				NotifyPropertyChanged();
			}
		}

		float _titleSize = 3.5f;
		float _subtitleSize = 2.4f;

		[UIValue("title-size")]
		internal float TitleSize {
			get => _titleSize;
			set {
				_titleSize = value;
				NotifyPropertyChanged();
			}
		}

		[UIValue("subtitle-size")]
		internal float SubtitleSize {
			get => _subtitleSize;
			set {
				_subtitleSize = value;
				NotifyPropertyChanged();
			}
		}

		/// <summary>Font applied after parsing - BSML text elements have no font attribute.</summary>
		internal TMP_FontAsset Font { get; set; }

		[UIAction("#post-parse")]
		void Parsed() {
			if(Font == null)
				return;

			if(titleText != null)
				titleText.font = Font;

			if(subtitleText != null)
				subtitleText.font = Font;
		}

		/// <summary>
		/// Applies the per-splash theme. The boss announcement gets the fanfare treatment:
		/// deep-red background, red title with a glow outline, warm-white subtitle. Colors
		/// are set directly on the components - BSML only re-applies the bound attributes
		/// (text, sizes), so these stick.
		/// </summary>
		internal void ApplyStyle(bool boss) {
			if(titleText != null) {
				titleText.color = boss ? new Color(1f, 0.28f, 0.22f) : Color.white;
				titleText.outlineWidth = boss ? 0.35f : 0f;
				titleText.outlineColor = boss ? new Color(1f, 0f, 0f, 0.9f) : Color.clear;
			}

			if(subtitleText != null)
				subtitleText.color = boss ? new Color(1f, 0.88f, 0.82f) : Color.white;

			if(backgroundImage != null)
				backgroundImage.color = boss
					? new Color(0.3f, 0.03f, 0.03f, 0.85f)     // deep red
					: new Color(0.051f, 0.051f, 0.09f, 0.72f); // #0D0D17B8, same as before
		}
	}
}