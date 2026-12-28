using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using TMPro;

namespace ShredSaber.GameLogic {
	/// <summary>
	/// BSML view for the session info panel - displayed on a FloatingScreen the same way the
	/// Enhancements mod shows its clock/timer panels. Single text block bound to ~info-text,
	/// fed by SessionInfoPanel. Created and attached by the panel, not via Zenject.
	/// </summary>
	[HotReload(RelativePathToLayout = @"Views/session-info.bsml")]
	[ViewDefinition("ShredSaber.GameLogic.Views.session-info.bsml")]
	class SessionInfoView : BSMLAutomaticViewController {
		[UIComponent("info-text")] readonly TextMeshProUGUI infoText = null;
		[UIComponent("song-label")] readonly TextMeshProUGUI songLabel = null;
		[UIComponent("session-label")] readonly TextMeshProUGUI sessionLabel = null;

		string _infoText = string.Empty;

		[UIValue("info-text")]
		internal string InfoText {
			get => _infoText;
			set {
				_infoText = value;
				NotifyPropertyChanged();
			}
		}

		float _fontSize = 2.5f;

		[UIValue("font-size")]
		internal float FontSize {
			get => _fontSize;
			set {
				_fontSize = value;
				NotifyPropertyChanged();
			}
		}

		// Progress-bar fill strings (N underscores covering the track text's first N
		// characters - same char/size/position in session-info.bsml so they overlay
		// exactly). Bound to the fill texts' text attribute. Empty = bar empty.
		string _songBarText = string.Empty;

		[UIValue("song-bar-text")]
		internal string SongBarText {
			get => _songBarText;
			set {
				_songBarText = value;
				NotifyPropertyChanged();
			}
		}

		string _sessionBarText = string.Empty;

		[UIValue("session-bar-text")]
		internal string SessionBarText {
			get => _sessionBarText;
			set {
				_sessionBarText = value;
				NotifyPropertyChanged();
			}
		}

		/// <summary>Font applied after parsing - BSML text elements have no font attribute.</summary>
		internal TMP_FontAsset Font { get; set; }

		[UIAction("#post-parse")]
		void Parsed() {
			if(Font == null)
				return;

			if(infoText != null)
				infoText.font = Font;

			if(songLabel != null)
				songLabel.font = Font;

			if(sessionLabel != null)
				sessionLabel.font = Font;
		}
	}
}