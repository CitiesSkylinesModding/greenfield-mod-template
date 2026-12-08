import type { ModRegistrar } from 'cs2/modding';
import { ModErrorBoundary } from '../components/mod-error-boundary';
import { EntityCounterButton } from './entity-counter-button';
import { EntityCounterPanel } from './entity-counter-panel';

/**
 * Each appended component sits in an error boundary, and disappears on a crash instead of taking
 * the game's whole UI down with it.
 */
export const register: ModRegistrar = moduleRegistry => {
  // Appending here is what makes the game show its mods menu button, see the cs2-modding-ui skill.
  // Functions rather than the components themselves: `append` takes any other value for a module
  // name, and throws on finding no module by that name.
  moduleRegistry.append('UniversalModMenu', () => (
    <ModErrorBoundary>
      <EntityCounterButton />
    </ModErrorBoundary>
  ));

  // The free overlay of the game screen, where the panel stays mounted, and its key binding
  // subscribed, for the whole game.
  moduleRegistry.append('Game', () => (
    <ModErrorBoundary>
      <EntityCounterPanel />
    </ModErrorBoundary>
  ));
};
