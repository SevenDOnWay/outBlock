using VContainer;
using VContainer.Unity;

namespace Assets.Script {
    class RootLifeTimeScope : LifetimeScope {

        protected override void Configure( IContainerBuilder builder ) {
            // RegisterEntryPoint only registers the interfaces (IInitializable), so AsSelf()
            // is needed for other classes to [Inject] PlayerData itself.
            builder.RegisterEntryPoint<PlayerData>(Lifetime.Singleton).AsSelf();
        }
    }
}
