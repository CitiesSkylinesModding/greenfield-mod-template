import { getTriggers } from './game-setup';

/**
 * A callback a test passes where the component needs one, but the test does not look at its calls.
 */
export function noop(): void {
  // Deliberately empty.
}

/**
 * Counts the errors {@link makeError} made, giving each frames of its own.
 */
let madeErrorCount = 0;

/**
 * An error whose stack names the file it was thrown from, as the game's would: the mod's bundle or
 * the game's own UI. A test error's real stack names source files instead.
 * Its frames are unique to it, as `logError` drops a repeat of the same frames for the whole run.
 */
export function makeError(thrownFrom: 'mod' | 'vanilla', message = `Boom.`): Error {
  const url = thrownFrom == 'mod' ? 'coui://ui-mods/Greenfield.mjs' : 'coui://GameUI/index.js';

  madeErrorCount++;

  const error = new Error(message);

  error.stack = `Error: ${message}\n    at a (${url}:1:${madeErrorCount})\n    at b (${url}:1:1)`;

  return error;
}

/**
 * The errors the UI sent C# through `logJavaScriptError` since the last binding reset, as their
 * `[fatal, error string]` arguments.
 */
export function getLoggedErrors(): Array<readonly unknown[]> {
  return getTriggers()
    .filter(({ event }) => event == 'greenfield.common.logJavaScriptError')
    .map(({ args }) => args);
}
