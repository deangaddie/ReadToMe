/** An element's own text, without its children's (a tip's visually hidden description, say). */
export const ownText = (el: Element): string =>
  Array.from(el.childNodes)
    .filter((n) => n.nodeType === Node.TEXT_NODE)
    .map((n) => n.textContent)
    .join('')
    .trim();
