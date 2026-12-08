#if DEBUG
using System;
using System.Reflection;
using Colossal.TestFramework;

namespace Greenfield.Reflection;

/// <summary>
/// The game's automation client, which runs a run's scenarios.
/// </summary>
internal static class AutomationClientSystemAccessor {
  private static readonly FieldInfo CategoryFilterField =
    typeof(AutomationClientSystem).GetField(
      "m_CategoryFilter",
      BindingFlags.Instance | BindingFlags.NonPublic
    ) ??
    throw new MissingFieldException(nameof(AutomationClientSystem), "m_CategoryFilter");

  /// <summary>
  /// The category filter of the run, none where the game runs no scenario of its own accord.
  /// </summary>
  internal static Category CategoryFilter =>
    (Category) AutomationClientSystemAccessor.CategoryFilterField.GetValue(
      AutomationClientSystem.instance
    );
}
#endif
