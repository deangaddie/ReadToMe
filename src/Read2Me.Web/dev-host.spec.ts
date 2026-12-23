import { describe, expect, it } from 'bun:test';
import { isLoopbackHost } from './dev-host';

describe('isLoopbackHost', () => {
  it.each(['localhost:4300', 'LOCALHOST', '127.0.0.1:4300', '[::1]:4300', '[::1]'])(
    'takes %s',
    (host) => expect(isLoopbackHost(host)).toBe(true),
  );

  it.each([
    null,
    '',
    'evil.test:4300',
    'localhost.evil.test:4300',
    '127.0.0.1.evil.test',
    '0.0.0.0:4300',
  ])('refuses %s', (host) => expect(isLoopbackHost(host)).toBe(false));
});
