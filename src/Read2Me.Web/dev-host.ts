/** Loopback names, as `Host` spells them. Any other name on this port is a domain pointed at 127.0.0.1. */
const LOOPBACK_HOSTS = ['localhost', '127.0.0.1', '[::1]'];

/**
 * Whether a request to the dev server names this machine. The proxy sends the host its own `Host`,
 * so the host's check (`HostCheck.cs`) can't see the browser's: this is that check for port 4300.
 */
export function isLoopbackHost(host: string | null): boolean {
  return host !== null && LOOPBACK_HOSTS.includes(host.replace(/:\d+$/, '').toLowerCase());
}
