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
 * The primary run's runner-check table: the table that directly follows the "Runner checks" heading (`#runner-checks`),
 * with the first cell of each body row, in order. Variant runs render their own check tables with the same ids further
 * down the page, so a page-wide search would miss a primary row that went missing.
 * @param {string} html the built dist/conformance/index.html
 * @returns {{ ids: string[], line: number | undefined, column: number | undefined } | undefined} the ids and where the
 *   table starts in `html` (check-build reports a mismatch by this position, never by the cell text); undefined when the
 *   heading is missing or not directly followed by a table
 * @throws whatever the HTML parser throws, with its own message, which can quote the page: check-build reports a fixed
 *   reason instead
 */
export function primaryRunnerCheckTable(html) {
  const heading = findById(fromHtml(html), 'runner-checks');
  if (heading === undefined || heading.parent === undefined) return undefined;
  const siblings = heading.parent.children.filter((child) => isElement(child));
  const table = siblings[siblings.indexOf(heading.node) + 1];
  if (table === undefined || !isElement(table, 'table')) return undefined;
  const ids = table.children
    .filter((child) => isElement(child, 'tbody'))
    .flatMap((tbody) => tbody.children.filter((child) => isElement(child, 'tr')))
    .map((tr) => {
      const firstCell = tr.children.find((cell) => isElement(cell, 'td') || isElement(cell, 'th'));
      return firstCell === undefined ? '' : textOf(firstCell).trim();
    });
  return { ids, line: table.position?.start.line, column: table.position?.start.column };
}
