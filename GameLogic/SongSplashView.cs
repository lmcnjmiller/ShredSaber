using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using TMPro;

namespace Shaffuru.GameLogic {
	/// <summary>
	/// BSML view for the next-song title splash - displayed on a FloatingScreen in front of
	/// the player the same way the Enhancements mod shows its clock/timer panels and the
	/// SessionInfoView shows the session info. Fed by SongSplash. Created and attached by
	/// it, not via Zenject.
	/// </summary>
	[HotReload(RelativePathToLayout = @"Views/song-splash.bsml")]
	[ViewDefinition("Shaffuru.GameLogic.Views.song-splash.bsml")]
	class SongSplashView : BSMLAutomaticViewController {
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
	}
}