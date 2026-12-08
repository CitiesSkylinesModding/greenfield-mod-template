using System;
using System.Linq;
using System.Threading.Tasks;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Serialization.Entities;
using Colossal.TestFramework;
using Game;
using Game.Assets;
using Game.City;
using Game.PSI.PdxSdk;
using Game.SceneFlow;
using Game.Simulation;
using Game.UI;
using Game.UI.Editor;
using Game.UI.Menu;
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
  /// The frames <see cref="RunScript"/> waits for the view to run a script and the game to read
  /// what it changed.
  /// </summary>
  private const int ScriptFrames = 5;

  /// <summary>
  /// The most frames <see cref="EndLoad"/> waits for a load to end after it returned.
  /// </summary>
  private const int MostLoadEndFrames = 60;

  /// <summary>
  /// The most frames a scenario waits for a save to be written.
  /// </summary>
  private const int MostSaveFrames = 1200;

  /// <summary>
  /// The name of the map and of the city a scenario saves, deleted once it ends.
  /// </summary>
  private const string SaveName = $"{nameof(Greenfield)} scenario";

  // Counted by Check, reset before each test by ResetChecks.
  private int failedChecks;

  // Set by the scenario's first save, for OnCleanup to put the main menu's Continue back and delete
  // the saves.
  private bool hasSaved;

  // The save the main menu's Continue loaded before the scenario's first save took it over.
  private SaveGameMetadata? userLastSave;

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
  /// After a scenario that saved, also points the main menu's Continue back at the player's own
  /// last save, and deletes the scenario's saves.
  /// </summary>
  protected override async Task OnCleanup() {
    if (this.hasSaved) {
      var userState = GameManager.instance.settings.userState;

      userState.lastSaveGameMetadata = this.userLastSave;
      userState.ApplyAndSave();

      // The launcher's own Continue, which every city save rewrites.
      if (this.userLastSave?.target is {} info) {
        Launcher.SaveLastSaveMetadata(info);
      }
      else {
        Launcher.DeleteLastSaveMetadata();
      }
    }

    if (GameManager.instance.gameMode.IsGameOrEditor() && this.IsFollowed()) {
      await GameManager.instance.MainMenu();
    }

    // Once the main menu let go of the city loaded from them; the run's last scenario keeps its
    // city open, which loses nothing, as when the game deletes a save it overwrites.
    if (this.hasSaved) {
      ModTestScenario.DeleteSaves();
    }
  }

  /// <summary>
  /// Starts a new city on a map, with the options a new game takes from the new game screen, as the
  /// game's own scenarios set them, and returns once its load has ended.
  /// The city starts in <paramref name="startingYear"/>, the current year by default.
  /// </summary>
  protected async Task StartNewCity(Hash128 map, string cityName, int? startingYear = null) {
    // The new game screen sets the starting year, which a scenario's load does not: left at zero,
    // reading the city's date throws, for the game and every mod reading it.
    this.World.GetExistingSystemManaged<TimeSystem>().startingYear =
      startingYear ?? DateTime.Now.Year;

    var cityConfiguration = this.World.GetExistingSystemManaged<CityConfigurationSystem>();

    cityConfiguration.overrideLoadedOptions = true;
    cityConfiguration.overrideCityName = cityName;
    cityConfiguration.overrideThemeName = "European";
    cityConfiguration.overrideLeftHandTraffic = false;

    await this.Load(GameMode.Game, Purpose.NewGame, map);
  }

  /// <summary>
  /// Loads a map or a city, in the editor or in the game, and returns once its load has ended.
  /// </summary>
  protected async Task Load(GameMode mode, Purpose purpose, Hash128 asset) {
    // The load must start from the game's own loop: a load started from the caller of the scenario,
    // the unity eval for one, holds the main thread the load needs.
    await this.WaitFrames(2);

    if (!await GameManager.instance.Load(mode, purpose, asset)) {
      throw new TestScenarioException($"{asset} did not load in {mode} mode for {purpose}.");
    }

    await this.EndLoad();
  }

  /// <summary>
  /// Saves the map open in the editor, as its map panel saves a new one, and returns it.
  /// </summary>
  protected async Task<MapMetadata> SaveMap() {
    this.RecordSave();

    var map = new TaskCompletionSource<MapMetadata>();
    var panel = this.World.GetExistingSystemManaged<MapPanelSystem>();

    // The map panel brings the map's name and its settings up to date before it saves.
    this.World.GetExistingSystemManaged<MapMetadataSystem>().Update();

    // Awaited through the completion source, which the save calls back once it wrote the map.
    _ = TaskManager.instance.EnqueueTask(
      SaveHelpers.kSaveLoadTaskName,
      () => panel.SaveMap(
        ModTestScenario.SaveName,
        Hash128.Empty,
        null,
        AssetDatabase.user,
        SaveHelpers.GetAssetDataPath<MapMetadata>(AssetDatabase.user, ModTestScenario.SaveName),
        true,
        map.SetResult
      ),
      1
    );

    return await this.Within(map.Task, "The map is not saved.");
  }

  /// <summary>
  /// Saves the city as the game's exit backup does, with no preview, and returns it.
  /// </summary>
  protected async Task<SaveGameMetadata> SaveCity() {
    this.RecordSave();

    var saved = new TaskCompletionSource<bool>();
    var info = this.World.GetExistingSystemManaged<MenuUISystem>().GetSaveInfo(false);

    // Awaited through the completion source, which the save's own task sets.
    _ = TaskManager.instance.EnqueueTask(
      SaveHelpers.kSaveLoadTaskName,
      async () => saved.SetResult(
        await GameManager.instance.Save(
          ModTestScenario.SaveName,
          info,
          AssetDatabase.user,
          (ScreenCaptureHelper.AsyncRequest?) null
        )
      ),
      1
    );

    if (!await this.Within(saved.Task, "The city save did not end.")) {
      throw new TestScenarioException("The city save failed.");
    }

    return AssetDatabase.user.GetAssets(default(SearchFilter<SaveGameMetadata>))
        .FirstOrDefault(static save => save.name == ModTestScenario.SaveName) ??
      throw new TestScenarioException("The saved city is not found.");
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
  /// Runs a script in the UI's view, a UI Debug entry point's call for one, then waits for it to
  /// take effect.
  /// </summary>
  protected async Task RunScript(string script) {
    GameManager.instance.userInterface.view.View.ExecuteScript(script);

    await this.WaitFrames(ModTestScenario.ScriptFrames);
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
  /// Records, at the scenario's first save, the save the main menu's Continue loads, which a city
  /// save takes over.
  /// </summary>
  private void RecordSave() {
    if (this.hasSaved) {
      return;
    }

    this.hasSaved = true;
    this.userLastSave = GameManager.instance.settings.userState.lastSaveGameMetadata;
  }

  /// <summary>
  /// Deletes the map and the city the scenario saved, as the game deletes a save it overwrites.
  /// </summary>
  private static void DeleteSaves() {
    foreach (var path in (AssetDataPath[]) [
        SaveHelpers.GetAssetDataPath<MapMetadata>(AssetDatabase.user, ModTestScenario.SaveName),
        SaveHelpers.GetAssetDataPath<SaveGameMetadata>(AssetDatabase.user, ModTestScenario.SaveName)
      ]) {
      if (AssetDatabase.user.Exists<PackageAsset>(path, out var package)) {
        AssetDatabase.user.DeleteAsset(package);
      }
    }
  }

  /// <summary>
  /// A task's result, or the test's end when the task takes longer than a save may.
  /// </summary>
  private async Task<T> Within<T>(Task<T> task, string failure) {
    await this.WaitUntil(() => task.IsCompleted, ModTestScenario.MostSaveFrames);

    return task.IsCompleted ? await task : throw new TestScenarioException(failure);
  }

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
