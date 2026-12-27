import assert from 'node:assert/strict';
import { threadCpuUsage } from 'node:process';

const MAX_RATIO = 2.5;

// Compare equal input volume: four short scans versus one scan four times as large.
// Thread CPU excludes time spent waiting to be scheduled and background V8 work.
export function assertLinear(makeScan, size, label) {
  const short = makeScan(Math.floor(size / 4));
  const long = makeScan(size);
  const measure = (scan, calls) => {
    const start = threadCpuUsage();
    for (let i = 0; i < calls; i += 1) scan();
    const { user, system } = threadCpuUsage(start);
    return user + system;
  };

  short();
  long();
  let calls = 1;
  // Some Windows hosts account for CPU in coarse ticks; accumulate several ticks
  // rather than using a minimum sample, which may be zero.
  while (measure(short, calls * 4) < 62_000) calls *= 2;
  const sample = () => {
    let small = 0;
    let large = 0;
    for (let i = 0; i < 3; i += 1) {
      small += measure(short, calls * 4);
      // Once the denominator is complete, another long batch cannot rescue a ratio already over budget.
      if (i === 2 && large > small * MAX_RATIO) {
        return { small, large, ratio: small > 0 ? large / small : Infinity, truncated: true };
      }
      large += measure(long, calls);
    }
    return { small, large, ratio: small > 0 ? large / small : Infinity };
  };
  // A collection during the long batch can inflate a single ratio.
  const first = sample();
  if (first.ratio <= MAX_RATIO) return;
  const second = sample();
  const { small, large, ratio, truncated } = first.ratio <= second.ratio ? first : second;
  assert.ok(ratio <= MAX_RATIO, `${label}: equal-volume CPU ratio ${truncated ? 'at least ' : ''}${ratio.toFixed(2)} (${large}/${small} us), expected at most ${MAX_RATIO}`);
}
