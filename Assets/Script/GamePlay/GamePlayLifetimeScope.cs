using Assets.Script.GamePlay;
using VContainer;
using VContainer.Unity;

public class GamePlayLifetimeScope : LifetimeScope {
    protected override void Configure( IContainerBuilder builder ) {

        builder.RegisterComponentInHierarchy<GamePlayController>();
    }
}
