using System;
using ShredSaber.AppLogic;
using ShredSaber.GameLogic;
using SiraUtil.Zenject;
using Zenject;

namespace ShredSaber.Installers {
	class AppInstaller : MonoInstaller {
		public override void InstallBindings() {
			Container.BindInstance(new UBinder<Plugin, Random>(new Random())).AsSingle();
			Container.Bind<Config>().FromInstance(Config.Instance ??= new Config()).AsSingle();

			Container.Bind<RamCleaner>().FromInstance(RamCleaner.instance).AsSingle();
			Container.Bind<PlayedSongList>().FromInstance(new PlayedSongList()).AsSingle();

			Container.BindInterfacesAndSelfTo<MapPool>().AsSingle();
			Container.Bind<SongQueue>().AsSingle();
		}
	}
}
