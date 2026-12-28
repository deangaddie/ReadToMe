/**
 * Runs `body` with `localStorage` broken as a browser that blocks storage breaks it: reading the
 * global throws, or (`'write'`) every write does. happy-dom's Storage ignores method spies.
 */
export function withBrokenStorage<T>(broken: 'read' | 'write', body: () => T): T {
  const real = localStorage;
  const descriptor = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
  const fail = () => {
    throw new DOMException('storage blocked', 'SecurityError');
  };
  Object.defineProperty(globalThis, 'localStorage', {
    configurable: true,
    get:
      broken === 'read'
        ? fail
        : () => ({ getItem: (key: string) => real.getItem(key), setItem: fail }),
  });
  try {
    return body();
  } finally {
    if (descriptor) Object.defineProperty(globalThis, 'localStorage', descriptor);
  }
}
