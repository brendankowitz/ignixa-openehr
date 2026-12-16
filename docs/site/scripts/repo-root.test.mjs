import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, realpathSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { after, describe, it } from 'node:test';
import { assertRepoRoot, topLevelFromGitOutput } from './repo-root.mjs';

const scratch = mkdtempSync(path.join(tmpdir(), 'repo-root-'));
after(() => rmSync(scratch, { recursive: true, force: true }));

// The local git ends the path with LF; a git that writes CRLF must give the same path, and whitespace that belongs to
// the directory name must survive.
describe('topLevelFromGitOutput', () => {
  for (const [label, stdout, expected] of [
    ['an LF', 'C:/src/repo\n', 'C:/src/repo'],
    ['a CRLF', 'C:/src/repo\r\n', 'C:/src/repo'],
    ['a space before an LF', '/src/repo \n', '/src/repo '],
    ['a space before a CRLF', '/src/repo \r\n', '/src/repo '],
    ['a no-break space before an LF', 'C:/src/repo\u00a0\n', 'C:/src/repo\u00a0'],
    ['a no-break space before a CRLF', 'C:/src/repo\u00a0\r\n', 'C:/src/repo\u00a0'],
    ['two LFs', '/src/repo\n\n', '/src/repo\n'],
    ['two CRLFs', '/src/repo\r\n\r\n', '/src/repo\r\n'],
  ]) {
    it(`removes exactly one line ending from a path followed by ${label}`, () => {
      assert.equal(topLevelFromGitOutput(stdout), expected);
    });
  }
});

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

  // git ends --show-toplevel with one line feed; trimming more would cut whitespace that belongs to the directory name
  // and compare another path. Windows refuses a trailing space in a name, but not a trailing no-break space.
  for (const [label, suffix] of [['a no-break space', '\u00a0'], ...(process.platform === 'win32' ? [] : [['a space', ' '], ['a tab', '\t']])]) {
    it(`accepts a work tree whose directory name ends in ${label}`, () => {
      const repo = gitRepo(`ends-in-${label.replace(/\W/g, '-')}${suffix}`);
      assert.doesNotThrow(() => assertRepoRoot(repo));
    });
  }
});
