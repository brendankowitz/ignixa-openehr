import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { primaryRunnerCheckTable } from './conformance-page.mjs';

const ids = (html) => primaryRunnerCheckTable(html)?.ids;

const row = (id) => `<tr><td><code>${id}</code></td><td><span class="sl-badge success small">PASS</span></td><td>detail</td></tr>`;
const checksTable = (...ids) => `<table><thead><tr><th>Check</th><th>Status</th><th>Detail</th></tr></thead><tbody>${ids.map(row).join('')}</tbody></table>`;
const page = (primary, variant = checksTable('tenant-zero-unreachable', 'tenant-isolation')) =>
  `<main><h3 id="results">Results</h3><table><tbody><tr><td>x</td></tr></tbody></table>` +
  `<h3 id="runner-checks">Runner checks</h3>${primary}` +
  `<h3 id="variant-runs">Variant runs</h3><section><h4>SqlServer, AQL on</h4>${variant}</section></main>`;

describe('primaryRunnerCheckTable', () => {
  it('lists the check ids of the table under the "Runner checks" heading, in row order', () => {
    assert.deepEqual(ids(page(checksTable('tenant-zero-unreachable', 'tenant-isolation'))), ['tenant-zero-unreachable', 'tenant-isolation']);
  });

  it('does not count the rows of a variant run, so a primary row removed is visible', () => {
    assert.deepEqual(ids(page(checksTable('tenant-isolation'))), ['tenant-isolation']);
  });

  it('keeps a repeated row, so the caller can require exactly one per id', () => {
    assert.deepEqual(ids(page(checksTable('tenant-isolation', 'tenant-isolation'))), ['tenant-isolation', 'tenant-isolation']);
  });

  it('finds no table when the heading is missing or not directly followed by a table', () => {
    assert.equal(primaryRunnerCheckTable(checksTable('tenant-zero-unreachable', 'tenant-isolation')), undefined);
    assert.equal(primaryRunnerCheckTable(page('<p>No checks.</p>')), undefined);
  });

  // check-build reports a mismatch by this position, never by the cell text.
  it('gives the line and column where the table starts', () => {
    const { line, column } = primaryRunnerCheckTable(`<h3 id="runner-checks">Runner checks</h3>\n\n   ${checksTable('tenant-isolation')}`);
    assert.deepEqual({ line, column }, { line: 3, column: 4 });
  });
});
