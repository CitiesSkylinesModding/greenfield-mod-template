using System;
using System.Linq;
using Colossal.Reflection;
using Colossal.TestFramework;
using Game.SceneFlow;

namespace Greenfield.Scenarios;

/// <summary>
/// Adds the mod's in-game test scenarios to the game's test framework, in Debug builds only (the
/// csproj compiles this folder in Debug alone).
/// The game collects its scenarios before mods load, so the mod adds its own to the same
/// dictionary.
/// A run started with <c>--scenarioMod=&lt;assembly&gt;</c> gets no scenario from any other mod
/// made from the template.
/// </summary>
internal static class ScenarioRegistry {
  /// <summary>
  /// The category every scenario of the mod carries.
  /// The game runs, five seconds after its first main menu, every scenario whose category bits all
  /// lie in its <c>--categoryFilter=</c> option, which also takes a number: a bit no category of
  /// the game's uses leaves the game's scenarios and other mods' <see cref="Category.QA"/> ones out
  /// of the run.
  /// The cs2-dev <c>test</c> tool passes the same number unless given another <c>category</c>.
  /// Every mod made from the template shares the bit, and <see cref="ScenarioModOption"/> tells
  /// them apart: a random bit for each mod, of the twenty free, would clash more often than not
  /// among half a dozen installed mods.
  /// </summary>
  internal const Category ScenarioCategory = (Category) (1 << 20);

  /// <summary>
  /// The option that names, by its assembly name, the one mod a run tests, as the cs2-dev
  /// <c>test</c> tool passes it.
  /// The game ignores an option it does not know, and merges <c>runOnce.txt</c>, where the cs2-dev
  /// tools write theirs, into <see cref="GameManager.cmdLine"/>.
  /// </summary>
  private const string ScenarioModOption = "--scenarioMod=";

  internal static void Register() {
    var testedMod = GameManager.instance.cmdLine
      .LastOrDefault(static arg => arg.StartsWith(
          ScenarioRegistry.ScenarioModOption,
          StringComparison.Ordinal
        )
      )
      ?[ScenarioRegistry.ScenarioModOption.Length..];

    if (testedMod is not null && testedMod != typeof(ScenarioRegistry).Assembly.GetName().Name) {
      Mod.Log.Verbose($"{nameof(ScenarioRegistry)}: Added no scenario, the run tests {testedMod}.");

      return;
    }

    var scenarios = TestScenarioSystem.instance.scenarios;

    var scenarioTypes = typeof(ScenarioRegistry).Assembly
      .GetTypes()
      .Where(static type => typeof(TestScenario).IsAssignableFrom(type) && !type.IsAbstract);

    foreach (var type in scenarioTypes) {
      if (!type.TryGetAttribute(out TestDescriptorAttribute descriptor)) {
        continue;
      }

      scenarios[descriptor.description] = new TestScenarioSystem.Scenario {
        category = descriptor.category,
        testPhase = descriptor.testPhase,
        test = type,
        disabled = descriptor.disabled
      };

      Mod.Log.Verbose($"{nameof(ScenarioRegistry)}: Added \"{descriptor.description}\".");
    }
  }
}
