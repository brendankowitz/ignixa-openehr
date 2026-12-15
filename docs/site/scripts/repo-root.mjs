// Checks that a directory is the top level of a git work tree. The site lists tracked files with `git -C <root>`, and git
// searches upwards from a directory that is not a work-tree top level, so a wrong root would silently list another tree.
import { execFileSync } from 'node:child_process';
import { realpathSync } from 'node:fs';

const real = (directory) => realpathSync.native(directory);

/**
 * The work-tree top level from the output of `git rev-parse --show-toplevel`: the path git prints, then one line ending
 * (LF, or CRLF from a git that writes one) that is not part of it. Any other whitespace, a space or no-break space
 * included, belongs to the directory name, so nothing else is trimmed.
 * @param {string} stdout git's standard output
 */
export const topLevelFromGitOutput = (stdout) => stdout.replace(/\r?\n$/, '');

/**
 * @param {string} root the directory the site believes is the repository root
 * @throws {Error} unless git reports `root` itself, compared by real path, as the top level of its work tree
 */
export function assertRepoRoot(root) {
  let expected;
  try {
    expected = real(root);
  } catch {
    throw new Error(`The repository root ${root} does not exist; it is derived from the location of astro.config.mjs, so the docs/site folder has moved.`);
  }
  let toplevel;
  try {
    toplevel = topLevelFromGitOutput(execFileSync('git', ['-C', expected, 'rev-parse', '--show-toplevel'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }));
  } catch (error) {
    const detail = error.code === 'ENOENT' ? 'git was not found on PATH' : error.stderr?.trim() || error.message;
    throw new Error(`The repository root ${root} is not in a git work tree (${detail}); the site needs git to decide which references link to GitHub.`);
  }
  if (real(toplevel) !== expected) {
    throw new Error(`The repository root ${root} is not the top level of its git work tree (git reports ${toplevel}); refusing to list tracked files from another tree.`);
  }
}
