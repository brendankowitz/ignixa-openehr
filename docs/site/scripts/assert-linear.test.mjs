import assert from 'node:assert/strict';
import { syncBuiltinESMExports } from 'node:module';
import process from 'node:process';
import { it } from 'node:test';
import { assertLinear } from './assert-linear.mjs';

it('rejects a regression without measuring the rest of an already failing long sample', (context) => {
  let cpu = 0;
  let longCalls = 0;
  context.mock.method(process, 'threadCpuUsage', (start) => ({ user: cpu - (start?.user ?? 0), system: 0 }));
  syncBuiltinESMExports();
  try {
    assert.throws(() => assertLinear((size) => () => {
      if (size === 4) longCalls += 1;
      cpu += size ** 2 * 20_000;
    }, 4, 'quadratic scan'), /quadratic scan: equal-volume CPU ratio .*expected at most 2.5/);
    assert.equal(longCalls, 5, 'one warm-up and two calls in each of the two failed samples');
  } finally {
    context.mock.restoreAll();
    syncBuiltinESMExports();
  }
});
