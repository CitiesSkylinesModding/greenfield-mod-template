import { type DependencyList, useEffect } from 'react';

declare global {
  /**
   * Debug entry points for the UI side. Each is defined while the component behind it is mounted,
   * in a Debug bundle only.
   */
  var greenfieldDebug: GreenfieldDebug | undefined;

  /**
   * The Debug entry points. The component defining one declares it beside itself, merged into this
   * interface: optional, and documented with when it is defined.
   */
  // oxlint-disable-next-line typescript/no-empty-interface, typescript/no-empty-object-type - features add the entries.
  interface GreenfieldDebug {}
}

/**
 * Defines the Debug entry points `define` returns on `globalThis.greenfieldDebug`, and removes them
 * when the component unmounts or `deps` change; a Release bundle defines none.
 */
export function useDebugEntryPoints(define: () => GreenfieldDebug, deps: DependencyList): void {
  // oxlint-disable-next-line react-hooks/exhaustive-deps - `deps` are the caller's, as for useEffect.
  useEffect(() => (DEBUG ? defineEntryPoints(define()) : undefined), deps);
}

/**
 * Defines the entry points, and gives the function that removes them.
 */
function defineEntryPoints(entries: GreenfieldDebug): () => void {
  globalThis.greenfieldDebug = { ...globalThis.greenfieldDebug, ...entries };

  return () => {
    globalThis.greenfieldDebug = Object.fromEntries(
      Object.entries(globalThis.greenfieldDebug ?? {}).filter(([name]) => !(name in entries))
    );
  };
}
