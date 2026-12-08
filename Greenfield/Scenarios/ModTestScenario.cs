using System;
using System.Linq;
using System.Threading.Tasks;
using Colossal;
using Colossal.Serialization.Entities;
using Colossal.TestFramework;
using Game;
using Game.City;
using Game.SceneFlow;
using Game.Simulation;
using Greenfield.Reflection;
using JetBrains.Annotations;

namespace Greenfield.Scenarios;

/// <summary>
/// Base class of the mod's in-game test scenarios.
/// A scenario fails on any error logged while it runs, by any logger, as the game's runner rules.
/// The runner also aborts a scenario, before it runs a single test and while still reporting it a
/// success, when an error was logged since the previous one ended: at boot, any of the game's or
/// another mod's.
/// The runner constructs a scenario right before it runs it, so the constructor dismisses those
/// earlier errors, and logs how many it dismissed.
/// The cs2-dev <c>test</c> tool still fails the run on an error of the mod's, in its own log or in
/// another log that names it.
/// </summary>
internal abstract class ModTestScenario : TestScenario {
  /// <summary>
  /// The Archipelago map, which the base game ships.
  /// </summary>
  protected static readonly Hash128 Archipelago = Hash128.Parse("bf8036b291428535b986c757fda3e627");

  /// <summary>
  /// The frames a scenario waits once a load took, for the systems that update every frame, the
  /// mod's among them, to update on it several times before a test reads what they made of it.
  /// </summary>
  protected const int SettleFrames = 10;

  /// <summary>
  /// The most frames <see cref="EndLoad"/> waits for a load to end after it returned.
  /// </summary>
  private const int MostLoadEndFrames = 60;

  // Counted by Check, reset before each test by ResetChecks.
  private int failedChecks;

  protected ModTestScenario() {
    var dismissed = TestScenarioSystem.ConsumeErrorCount();

    if (dismissed > 0) {
      TestScenario.log.Warn(
        $"Dismissed {dismissed} errors logged before the scenario started, by the game or a " +
        "mod: see Player.log and the mods' logs."
      );
    }
  }

  /// <summary>
  /// Returns to the main menu after a scenario that loaded a city or a map, for the next scenario
  /// to start from; the run's last scenario leaves its scene, to look at once the run ends.
  /// </summary>
  protected override async Task OnCleanup() {
    if (GameManager.instance.gameMode.IsGameOrEditor() && this.IsFollowed()) {
      await GameManager.instance.MainMenu();
    }
  }

  /// <summary>
  /// Starts a new city on a map, with the options a new game takes from the new game screen, as the
  /// game's own scenarios set them, and returns once its load has ended.
  /// The city starts in <paramref name="startingYear"/>, the current year by default.
  /// </summary>
  protected async Task StartNewCity(Hash128 map, string cityName, int? startingYear = null) {
    // The load must start from the game's own loop: a load started from the caller of the scenario,
    // the unity eval for one, holds the main thread the load needs.
    await this.WaitFrames(2);

    // The new game screen sets the starting year, which a scenario's load does not: left at zero,
    // reading the city's date throws, for the game and every mod reading it.
    this.World.GetExistingSystemManaged<TimeSystem>().startingYear =
      startingYear ?? DateTime.Now.Year;

    var cityConfiguration = this.World.GetExistingSystemManaged<CityConfigurationSystem>();

    cityConfiguration.overrideLoadedOptions = true;
    cityConfiguration.overrideCityName = cityName;
    cityConfiguration.overrideThemeName = "European";
    cityConfiguration.overrideLeftHandTraffic = false;

    if (!await GameManager.instance.Load(GameMode.Game, Purpose.NewGame, map)) {
      throw new TestScenarioException($"The new city on map {map} did not load.");
    }

    await this.EndLoad();
  }

  /// <summary>
  /// Waits for a load that returned to end, then for the systems to update a few times on what it
  /// loaded, before a test reads it.
  /// The load ends a few frames after it returns: the overlay goes, and the simulation takes its
  /// speed from the player's paused-after-loading setting, over any speed set before.
  /// </summary>
  protected async Task EndLoad() {
    var simulation = this.World.GetExistingSystemManaged<SimulationSystem>();

    await this.WaitUntil(
      () => !GameManager.instance.isGameLoading && !simulation.IsLoading,
      ModTestScenario.MostLoadEndFrames
    );

    await this.WaitFrames(ModTestScenario.SettleFrames);
  }

  /// <summary>
  /// Waits until a condition holds, checked once a frame, for at most some frames: a wait that ends
  /// as soon as what it waits for shows, where a wait of fixed frames always takes its longest.
  /// Only a change awaited ends one early: a check that nothing happened keeps its whole wait.
  /// </summary>
  protected async Task WaitUntil(Func<bool> condition, int mostFrames) {
    for (var frames = 0; frames < mostFrames && !condition(); frames++) {
      await this.WaitFrames(1);
    }
  }

  /// <summary>
  /// Runs before each test, so that each test counts its own failed checks.
  /// The runner takes one <see cref="TestPrepareAttribute"/> method per scenario, and fails a
  /// scenario that declares a second: what a test needs first goes at the start of the test.
  /// </summary>
  [TestPrepare]
  [UsedImplicitly]
  protected void ResetChecks() => this.failedChecks = 0;

  /// <summary>
  /// Logs a check as passed or failed, so that a test reports every check and not only the first
  /// failed one.
  /// </summary>
  protected void Check(bool passed, string text) {
    TestScenario.log.Info($"  [{(passed ? "PASSED" : "FAILED")}] {text}");

    this.failedChecks += passed ? 0 : 1;
  }

  /// <summary>
  /// Fails the test when one of its checks failed: a test ends on it.
  /// The runner awaits a test returning a task, and reports the exception the task holds.
  /// </summary>
  protected Task Finish() =>
    this.failedChecks is 0
      ? Task.CompletedTask
      : Task.FromException(
        new TestScenarioException($"{this.failedChecks} checks failed, see the lines above.")
      );

  /// <summary>
  /// Whether the run goes on to another scenario after this one: the runner runs, in the order of
  /// its list, each scenario but the Debug ones whose category its filter holds, and none without a
  /// filter.
  /// </summary>
  private bool IsFollowed() {
    var filter = AutomationClientSystemAccessor.CategoryFilter;
    var type = this.GetType();

    return filter is not Category.None &&
      TestScenarioSystem.instance.scenarios.Values
        .SkipWhile(scenario => scenario.test != type)
        .Skip(1)
        .Any(scenario =>
          scenario.category is not Category.Debug &&
          (scenario.category & filter) == scenario.category
        );
  }
}
