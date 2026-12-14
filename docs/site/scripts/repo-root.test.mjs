import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, realpathSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, describe, it } from 'node:test';
import { assertRepoRoot } from './repo-root.mjs';

const scratch = mkdtempSync(path.join(tmpdir(), 'repo-root-'));
after(() => rmSync(scratch, { recursive: true, force: true }));

const gitRepo = (name) => {
  const dir = path.join(scratch, name);
  mkdirSync(dir);
  execFileSync('git', ['init', '--quiet', dir]);
  return dir;
};

describe('assertRepoRoot', () => {
  it('accepts the top level of a git work tree, however the path is spelled', () => {
    const repo = gitRepo('top');
    assert.doesNotThrow(() => assertRepoRoot(repo));
    assert.doesNotThrow(() => assertRepoRoot(`${repo}${path.sep}.${path.sep}`));
    assert.doesNotThrow(() => assertRepoRoot(path.join(repo, 'nested', '..')));
  });

  it('rejects a directory inside a work tree that is not its top level, naming both', () => {
    const repo = gitRepo('outer');
    const inner = path.join(repo, 'docs', 'site');
    mkdirSync(inner, { recursive: true });
    assert.throws(
      () => assertRepoRoot(inner),
      (error) => error.message.includes(inner) && error.message.includes(realpathSync.native(repo)) && /not the top level/.test(error.message),
    );
  });

  it('rejects a directory that is in no git work tree', () => {
    const plain = path.join(scratch, 'plain');
    mkdirSync(plain);
    // Git may search upwards from a temp dir; either way the directory is not a work-tree top level.
    assert.throws(() => assertRepoRoot(plain), new RegExp(`${plain.replaceAll('\\', '\\\\')}.*(not the top level|not in a git work tree)`));
  });

  it('rejects a directory that does not exist', () => {
    assert.throws(() => assertRepoRoot(path.join(scratch, 'missing')), /does not exist/);
  });
});
