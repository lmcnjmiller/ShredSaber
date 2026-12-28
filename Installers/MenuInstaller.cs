using ShredSaber.MenuLogic;
using ShredSaber.MenuLogic.UI;
using Zenject;

namespace ShredSaber.Installers {
	class MenuInstaller : MonoInstaller {
		public override void InstallBindings() {
			Container.Bind<Anlasser>().AsSingle().NonLazy();
			Container.Bind<SetupUI>().FromNewComponentAsViewController().AsSingle();
			Container.Bind<ResultUI>().FromNewComponentAsViewController().AsSingle();
			Container.Bind<SongWeightsUI>().FromNewComponentAsViewController().AsSingle();
			Container.BindInterfacesAndSelfTo<ShredSaberFlowCoordinator>().FromNewComponentOnNewGameObject().AsSingle();
			//Container.Bind<FlowCoordinatorCoordinatorIHateBSUI>().AsSingle().NonLazy();
		}
	}
}
