#if DEBUG
using System;
using System.Reflection;
using Game.Simulation;

namespace Greenfield.Reflection;

/// <summary>
/// The game's simulation system, which ends a load on its first update after the load returned.
/// </summary>
internal static class SimulationSystemAccessor {
  private static readonly FieldInfo IsLoadingField =
    typeof(SimulationSystem).GetField(
      "m_IsLoading",
      BindingFlags.Instance | BindingFlags.NonPublic
    ) ??
    throw new MissingFieldException(nameof(SimulationSystem), "m_IsLoading");

  extension(SimulationSystem simulation) {
    /// <summary>
    /// Whether a load is still ending: it is from the load's start until the update that sets the
    /// simulation's speed from the player's paused-after-loading setting.
    /// </summary>
    internal bool IsLoading => (bool) SimulationSystemAccessor.IsLoadingField.GetValue(simulation);
  }
}
#endif
