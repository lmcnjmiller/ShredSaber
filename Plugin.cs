using IPA;
using SiraUtil.Zenject;
using IPALogger = IPA.Logging.Logger;

namespace ShredSaber {
	[Plugin(RuntimeOptions.SingleStartInit)]
	public class Plugin {
		internal static Plugin Instance { get; private set; }
		internal static IPALogger Log { get; private set; }

		[Init]
		public Plugin(IPALogger logger, Zenjector zenjector) {
			Instance = this;
			Log = logger;

			zenjector.Install<Installers.AppInstaller>(Location.App);
			zenjector.Install<Installers.MenuInstaller>(Location.Menu);
			zenjector.Install<Installers.GameInstaller>(Location.StandardPlayer);
		}

		[OnExit]
		public void OnExit() {
			Config.Instance?.Save();
		}
	}
}