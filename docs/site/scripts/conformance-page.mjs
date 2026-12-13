// Reads the built Conformance page for the post-build assertion in check-build.mjs.
import { fromHtml } from 'hast-util-from-html';

const isElement = (node, tagName) => node.type === 'element' && (tagName === undefined || node.tagName === tagName);
const textOf = (node) => (node.type === 'text' ? node.value : (node.children ?? []).map(textOf).join(''));

/** The element with `id`, with its parent; undefined if absent. */
function findById(node, id, parent = undefined) {
  if (isElement(node) && node.properties?.id === id) return { node, parent };
  for (const child of node.children ?? []) {
    const found = findById(child, id, node);
    if (found !== undefined) return found;
  }
  return undefined;
}

/**
 * The check ids in the primary run's runner-check table: the body rows of the table that directly follows the
 * "Runner checks" heading (`#runner-checks`), first cell of each row, in order. Variant runs render their own check
 * tables with the same ids further down the page, so a page-wide search would miss a primary row that went missing.
 * @param {string} html the built dist/conformance/index.html
 * @returns {string[]} empty when the heading is missing or not directly followed by a table
 */
export function primaryRunnerCheckIds(html) {
  const heading = findById(fromHtml(html), 'runner-checks');
  if (heading === undefined || heading.parent === undefined) return [];
  const siblings = heading.parent.children.filter((child) => isElement(child));
  const table = siblings[siblings.indexOf(heading.node) + 1];
  if (table === undefined || !isElement(table, 'table')) return [];
  return table.children
    .filter((child) => isElement(child, 'tbody'))
    .flatMap((tbody) => tbody.children.filter((child) => isElement(child, 'tr')))
    .map((tr) => {
      const firstCell = tr.children.find((cell) => isElement(cell, 'td') || isElement(cell, 'th'));
      return firstCell === undefined ? '' : textOf(firstCell).trim();
    });
}
