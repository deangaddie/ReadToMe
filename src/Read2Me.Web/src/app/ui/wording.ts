/**
 * Noun-suffix pluralisation, the idiom the app's wording is written in:
 * `${n} item${plural(n)}`.
 */
export function plural(n: number): string {
  return n === 1 ? '' : 's';
}

/** A number with its noun: `1 line`, `2 lines`; `many` for a plural that takes no plain "s". */
export function counted(n: number, one: string, many = `${one}s`): string {
  return `${n} ${n === 1 ? one : many}`;
}
