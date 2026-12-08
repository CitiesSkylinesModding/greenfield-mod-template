#if DEBUG
using Unity.Entities;

namespace Greenfield.Systems {
  internal sealed partial class EntityCounterUISystem {
    /// <summary>
    /// Whether the UI subscribes to the <c>entityCount</c> binding, which the entity counter panel
    /// does while it is open.
    /// Debug entry point for the unity eval, e.g.
    /// <c>Greenfield.Systems.EntityCounterUISystem.DebugIsEntityCountSubscribed</c>.
    /// </summary>
    internal static bool DebugIsEntityCountSubscribed =>
      World.DefaultGameObjectInjectionWorld
        .GetExistingSystemManaged<EntityCounterUISystem>()
        .entityCountBinding.active;
  }
}
#endif
