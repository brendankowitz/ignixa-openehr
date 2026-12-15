import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { primaryRunnerCheckIds } from './conformance-page.mjs';

const row = (id) => `<tr><td><code>${id}</code></td><td><span class="sl-badge success small">PASS</span></td><td>detail</td></tr>`;
const checksTable = (...ids) => `<table><thead><tr><th>Check</th><th>Status</th><th>Detail</th></tr></thead><tbody>${ids.map(row).join('')}</tbody></table>`;
const page = (primary, variant = checksTable('tenant-zero-unreachable', 'tenant-isolation')) =>
  `<main><h3 id="results">Results</h3><table><tbody><tr><td>x</td></tr></tbody></table>` +
  `<h3 id="runner-checks">Runner checks</h3>${primary}` +
  `<h3 id="variant-runs">Variant runs</h3><section><h4>SqlServer, AQL on</h4>${variant}</section></main>`;

describe('primaryRunnerCheckIds', () => {
  it('lists the check ids of the table under the "Runner checks" heading, in row order', () => {
    assert.deepEqual(primaryRunnerCheckIds(page(checksTable('tenant-zero-unreachable', 'tenant-isolation'))), ['tenant-zero-unreachable', 'tenant-isolation']);
  });

  it('does not count the rows of a variant run, so a primary row removed is visible', () => {
    assert.deepEqual(primaryRunnerCheckIds(page(checksTable('tenant-isolation'))), ['tenant-isolation']);
  });

  it('keeps a repeated row, so the caller can require exactly one per id', () => {
    assert.deepEqual(primaryRunnerCheckIds(page(checksTable('tenant-isolation', 'tenant-isolation'))), ['tenant-isolation', 'tenant-isolation']);
  });

  it('finds nothing when the heading is missing or not directly followed by a table', () => {
    assert.deepEqual(primaryRunnerCheckIds(checksTable('tenant-zero-unreachable', 'tenant-isolation')), []);
    assert.deepEqual(primaryRunnerCheckIds(page('<p>No checks.</p>')), []);
  });
});
