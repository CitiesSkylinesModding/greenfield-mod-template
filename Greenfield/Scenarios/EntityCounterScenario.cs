using System;
using System.Threading.Tasks;
using Colossal.Serialization.Entities;
using Colossal.TestFramework;
using Game;
using Game.Simulation;
using Greenfield.Systems;
using JetBrains.Annotations;

namespace Greenfield.Scenarios;

/// <summary>
/// Starts a new city on Archipelago and checks what <see cref="EntityCounterSystem"/> computes: the
/// count of each kind of entity, against the count of the same query on the main thread, and the
/// simulation date, against the starting year the scenario sets; then counts again in the city
/// saved and loaded back.
/// Also opens and closes the panel through its UI Debug entry point, and checks that the UI
/// subscribes to the count only while it is open.
/// </summary>
[TestDescriptor(
  $"{nameof(Greenfield)}: Entity counter",
  ScenarioRegistry.ScenarioCategory
)]
[UsedImplicitly]
internal sealed class EntityCounterScenario : ModTestScenario {
  /// <summary>
  /// A year no map starts in, so the date check cannot pass on the map's own starting year.
  /// </summary>
  private const int StartingYear = 2042;

  /// <summary>
  /// The most frames the UI takes to subscribe to a binding or let it go once the panel opened or
  /// closed.
  /// </summary>
  private const int MostPanelFrames = 30;

  // Set in OnPrepare, which the runner awaits before any test: hence mutable, and null! until then.
  private EntityCounterSystem entityCounterSystem = null!;

  /// <summary>
  /// The counted entity kind the user set, put back when the scenario ends.
  /// Null until the preparation changes it.
  /// </summary>
  private Settings.EntityKind? savedCountedEntity;

  protected override async Task OnPrepare() {
    this.entityCounterSystem = this.World.GetExistingSystemManaged<EntityCounterSystem>();
    this.savedCountedEntity = Mod.Settings.CountedEntity;

    await this.StartNewCity(
      ModTestScenario.Archipelago,
      nameof(EntityCounterScenario),
      EntityCounterScenario.StartingYear
    );

    this.Pause();
  }

  protected override Task OnCleanup() {
    if (this.savedCountedEntity is {} countedEntity) {
      Mod.Settings.CountedEntity = countedEntity;
    }

    return base.OnCleanup();
  }

  [Test]
  [UsedImplicitly]
  private async Task CountsEachKindOfEntity() {
    await this.CheckEachKind();
    await this.Finish();
  }

  [Test]
  [UsedImplicitly]
  private Task ReadsTheSimulationDate() {
    var year = this.entityCounterSystem.Date.Year;

    this.Check(
      year is EntityCounterScenario.StartingYear,
      $"year {year}, the city started in {EntityCounterScenario.StartingYear}"
    );

    return this.Finish();
  }

  [Test]
  [UsedImplicitly]
  private async Task CountsAgainInTheCitySavedAndLoaded() {
    var city = await this.SaveCity();

    await this.Load(GameMode.Game, Purpose.LoadGame, city.id);

    this.Pause();

    await this.CheckEachKind();
    await this.Finish();
  }

  [Test]
  [UsedImplicitly]
  private async Task SubscribesToTheCountWhileThePanelIsOpen() {
    // A scenario started in a running game can find the panel left open.
    await this.SetPanelOpen(false);

    this.Check(
      !EntityCounterUISystem.DebugIsEntityCountSubscribed,
      "panel closed: no UI subscriber to entityCount"
    );

    await this.SetPanelOpen(true);

    this.Check(
      EntityCounterUISystem.DebugIsEntityCountSubscribed,
      "panel opened: a UI subscriber to entityCount (none: is the UI bundle a Debug one, and " +
      "greenfieldDebug.setEntityCounterPanelOpen defined?)"
    );

    await this.SetPanelOpen(false);

    this.Check(
      !EntityCounterUISystem.DebugIsEntityCountSubscribed,
      "panel closed again: no UI subscriber to entityCount"
    );

    await this.Finish();
  }

  /// <summary>
  /// Opens or closes the entity counter panel through its UI Debug entry point, then waits for the
  /// UI to subscribe to the count or let it go.
  /// </summary>
  private async Task SetPanelOpen(bool isOpen) {
    await this.RunScript(
      $"greenfieldDebug.setEntityCounterPanelOpen({(isOpen ? "true" : "false")});"
    );

    await this.WaitUntil(
      () => EntityCounterUISystem.DebugIsEntityCountSubscribed == isOpen,
      EntityCounterScenario.MostPanelFrames
    );
  }

  /// <summary>
  /// Pauses the simulation, so that no entity comes or goes between the system's count and the
  /// check's.
  /// </summary>
  private void Pause() =>
    this.World.GetExistingSystemManaged<SimulationSystem>().selectedSpeed = 0f;

  private async Task CheckEachKind() {
    foreach (Settings.EntityKind kind in Enum.GetValues(typeof(Settings.EntityKind))) {
      Mod.Settings.CountedEntity = kind;

      // The system shows the count of the job it scheduled the frame before.
      await this.WaitFrames(3);

      var counted = this.entityCounterSystem.Count;
      var expected = this.entityCounterSystem.GetQuery(kind).CalculateEntityCount();

      this.Check(counted == expected, $"{kind}: counted {counted}, the query holds {expected}");
    }
  }
}
