using BeatSaberMarkupLanguage.Attributes;
using BeatSaberMarkupLanguage.ViewControllers;
using TMPro;

namespace Shaffuru.GameLogic {
	/// <summary>
	/// BSML view for the session info panel - displayed on a FloatingScreen the same way the
	/// Enhancements mod shows its clock/timer panels. Single text block bound to ~info-text,
	/// fed by SessionInfoPanel. Created and attached by the panel, not via Zenject.
	/// </summary>
	[HotReload(RelativePathToLayout = @"Views/session-info.bsml")]
	[ViewDefinition("Shaffuru.GameLogic.Views.session-info.bsml")]
	class SessionInfoView : BSMLAutomaticViewController {
		[UIComponent("info-text")] readonly TextMeshProUGUI infoText = null;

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

		/// <summary>Font applied after parsing - BSML text elements have no font attribute.</summary>
		internal TMP_FontAsset Font { get; set; }

		[UIAction("#post-parse")]
		void Parsed() {
			if(Font != null && infoText != null)
				infoText.font = Font;
		}
	}
}