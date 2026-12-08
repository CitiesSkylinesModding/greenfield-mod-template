#if DEBUG
using Unity.Collections;
using Unity.Entities;

namespace Greenfield.Systems {
  internal sealed partial class EntityCounterSystem {
    /// <summary>
    /// Counts the given entities now, on the main thread, with the same job as the panel's count.
    /// Debug entry point for the unity eval, e.g.
    /// <c>Greenfield.Systems.EntityCounterSystem.DebugCount(Greenfield.Settings.EntityKind.Citizens)</c>.
    /// </summary>
    internal static int DebugCount(Settings.EntityKind kind) {
      var system = World.DefaultGameObjectInjectionWorld
        .GetExistingSystemManaged<EntityCounterSystem>();

      using var count = new NativeReference<int>(Allocator.TempJob);

      new CountEntitiesJob {
        count = count
      }.Run(system.GetQuery(kind));

      return count.Value;
    }
  }
}
#endif
