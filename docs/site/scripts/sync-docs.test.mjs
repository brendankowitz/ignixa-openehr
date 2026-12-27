import assert from 'node:assert/strict';
import { assertLinear } from './assert-linear.mjs';
import { execFileSync } from 'node:child_process';
import { mkdtemp, mkdir, readFile, rm, symlink, writeFile, readdir } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, it } from 'node:test';
import { fromMarkdown } from 'mdast-util-from-markdown';
import { buildAdrIndex, buildReferenceIndex, distPageFor, listSyncedSources as listSources, REFERENCE_READMES, refreshUrl, routeFor, srcsetUrls, syncDocs, transformMarkdown } from './sync-docs.mjs';

// The listSyncedSources tests are about docs and README discovery; their repositories hold no roadmap page, so they
// list none. syncDocs tests use fixture(), which holds the real one.
const listSyncedSources = (repoRoot, references) => listSources(repoRoot, references, []);

const REPO = 'https://github.com/brendankowitz/ignixa-openehr';
const synced = new Map(
  ['docs/adr/adr-1.md', 'docs/adr/adr-2.md', 'docs/guides/matrix.md', 'docs/guides/sub/index.md'].map((p) => [p, routeFor(p)]),
);
// Most tests are about rewriting, so every unsynced target exists, as a file, unless a test says otherwise.
const transform = (source, repoRelativePath = 'docs/adr/adr-1.md') =>
  transformMarkdown(source, { repoRelativePath, routes: synced, exists: () => true, isDirectory: () => false });
/**
 * Transforms `source` in a repository holding only the `existing` repo-relative files and the `directories` (plus
 * the synced docs).
 */
const transformIn = (existing, source, repoRelativePath = 'docs/guides/g.md', directories = []) =>
  transformMarkdown(source, {
    repoRelativePath,
    routes: synced,
    exists: (p) => existing.includes(p) || directories.includes(p),
    isDirectory: (p) => directories.includes(p),
  });

/** Every node of `type` in the parsed markdown, in document order; a generated page's frontmatter is dropped first. */
const parsedNodes = (markdown, type) => {
  const found = [];
  const walk = (node) => {
    if (node.type === type) {
      found.push(node);
    }
    node.children?.forEach(walk);
  };
  walk(fromMarkdown(markdown.replace(/^---\n[\s\S]*?\n---\n/, '')));
  return found;
};

const write = async (root, rel, text) => {
  const file = path.join(root, rel);
  await mkdir(path.dirname(file), { recursive: true });
  await writeFile(file, text);
};

const git = (root, ...args) =>
  execFileSync('git', ['-c', 'user.name=Sync Docs Test', '-c', 'user.email=sync-docs@example.invalid', '-c', 'init.defaultBranch=main', '-C', root, ...args], {
    stdio: ['ignore', 'pipe', 'pipe'],
  });

/** Writes `rel` and stages it: the sync publishes, and accepts links to, git-tracked files only. */
const writeTracked = async (root, rel, text) => {
  await write(root, rel, text);
  git(root, 'add', '--', rel);
};

/** A temporary git repository in which each of `rels` is a tracked `# x` file. */
const trackedRepo = async (rels) => {
  const repoRoot = await mkdtemp(path.join(tmpdir(), 'sync-docs-list-'));
  git(repoRoot, 'init', '-q');
  for (const rel of rels) {
    await writeTracked(repoRoot, rel, '# x\n');
  }
  return repoRoot;
};

// A 'junction' needs no elevation on Windows. Skip visibly only when the OS refuses to create it.
const tryLink = async (target, linkPath, t) => {
  try {
    await symlink(target, linkPath, 'junction');
    return true;
  } catch (error) {
    if (['EPERM', 'EACCES', 'ENOSYS', 'ENOTSUP'].includes(error.code)) {
      t.skip(`SKIPPED: cannot create a symlink/junction here (${error.code})`);
      return false;
    }
    throw error;
  }
};

/**
 * Replaces the directory of the tracked file `rel` with a link to a new directory outside the repository that holds a
 * file of the same name: git still lists `rel`, but the path now resolves outside the checkout. Returns the outside
 * directory, or undefined (the test skipped) if the OS refuses the link.
 */
const linkOutside = async (repoRoot, rel, t) => {
  const outside = await mkdtemp(path.join(tmpdir(), 'sync-docs-outside-'));
  await write(outside, path.posix.basename(rel), '# Outside\n');
  const dir = path.join(repoRoot, path.posix.dirname(rel));
  await rm(dir, { recursive: true, force: true });
  if (await tryLink(outside, dir, t)) {
    return outside;
  }
  await rm(outside, { recursive: true, force: true });
  return undefined;
};

describe('listSyncedSources', () => {
  it('enumerates every git-tracked markdown file under docs/adr and docs/guides, sorted, and nothing else', async () => {
    const repoRoot = await trackedRepo(['docs/adr/b.md', 'docs/adr/A.MD', 'docs/guides/sub/g.md', 'docs/guides/note.txt', 'docs/other/x.md', 'docs/adr/deep/d.md']);
    try {
      const sources = await listSyncedSources(repoRoot, []);
      assert.deepEqual(
        sources.map((s) => s.repoRelativePath),
        ['docs/adr/A.MD', 'docs/adr/b.md', 'docs/adr/deep/d.md', 'docs/guides/sub/g.md'],
      );
      assert.equal(sources[0].file, path.join(repoRoot, 'docs', 'adr', 'A.MD'));
      assert.equal(sources[0].route, '/ignixa-openehr/adr/a/');
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  // Untracked and gitignored files have no GitHub URL and would not be in a clean checkout, so they are not published.
  it('skips markdown under docs/adr and docs/guides that git does not track, untracked or ignored', async () => {
    const repoRoot = await trackedRepo(['docs/adr/a.md', 'docs/guides/g.md']);
    try {
      await writeTracked(repoRoot, '.gitignore', 'docs/guides/ignored.md\n');
      for (const rel of ['docs/guides/local.md', 'docs/adr/draft/d.md', 'docs/guides/ignored.md']) {
        await write(repoRoot, rel, '# Local\n');
      }
      const sources = await listSyncedSources(repoRoot, []);
      assert.deepEqual(sources.map((s) => s.repoRelativePath), ['docs/adr/a.md', 'docs/guides/g.md']);
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('adds each listed README with its fixed route, and fails naming a listed README git does not track', async () => {
    const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'src/A/README.md']);
    const references = [
      { source: 'src/B/README.md', route: 'reference/b' },
      { source: 'src/A/README.md', route: 'reference/a' },
    ];
    try {
      await write(repoRoot, 'src/B/README.md', '# B\n'); // on disk, but not tracked
      await assert.rejects(
        listSyncedSources(repoRoot, references),
        (error) => error.message.includes('src/B/README.md') && error.message.includes('reference/b') && /not tracked by git/.test(error.message),
      );
      git(repoRoot, 'add', '--', 'src/B/README.md');
      const sources = await listSyncedSources(repoRoot, references);
      assert.deepEqual(
        sources.map(({ repoRelativePath, route }) => [repoRelativePath, route]),
        [
          ['docs/adr/x.md', '/ignixa-openehr/adr/x/'],
          ['docs/guides/y.md', '/ignixa-openehr/guides/y/'],
          ['src/A/README.md', '/ignixa-openehr/reference/a/'],
          ['src/B/README.md', '/ignixa-openehr/reference/b/'],
        ],
      );
      assert.equal(sources[3].file, path.join(repoRoot, 'src', 'B', 'README.md'));
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  // deploy/README.md documents the reference deployment; it is the one README outside src/ the list may name.
  it('adds a listed deploy/README.md at its route, and fails naming it when git does not track it', async () => {
    const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md']);
    const references = [{ source: 'deploy/README.md', route: 'reference/deploy' }];
    try {
      await write(repoRoot, 'deploy/README.md', '# Deploy\n'); // on disk, but not tracked
      await assert.rejects(
        listSyncedSources(repoRoot, references),
        (error) => error.message.startsWith('deploy/README.md: ') && /not tracked by git/.test(error.message),
      );
      git(repoRoot, 'add', '--', 'deploy/README.md');
      const sources = await listSyncedSources(repoRoot, references);
      assert.deepEqual(
        sources.map(({ repoRelativePath, kind, route }) => [repoRelativePath, kind, route]),
        [
          ['deploy/README.md', 'reference', '/ignixa-openehr/reference/deploy/'],
          ['docs/adr/x.md', 'doc', '/ignixa-openehr/adr/x/'],
          ['docs/guides/y.md', 'doc', '/ignixa-openehr/guides/y/'],
        ],
      );
      assert.equal(sources[0].file, path.join(repoRoot, 'deploy', 'README.md'));
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('matches a listed README against the tracked path exactly, case included, whatever the file system', async () => {
    const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'src/A/README.md']);
    try {
      await assert.rejects(
        listSyncedSources(repoRoot, [{ source: 'src/a/README.md', route: 'reference/a' }]),
        (error) => error.message.includes('src/a/README.md') && /not tracked by git/.test(error.message),
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('fails naming a listed README that git tracks but the working tree lacks', async () => {
    const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'src/A/README.md']);
    try {
      await rm(path.join(repoRoot, 'src', 'A'), { recursive: true, force: true });
      await assert.rejects(
        listSyncedSources(repoRoot, [{ source: 'src/A/README.md', route: 'reference/a' }]),
        (error) => error.message.includes('src/A/README.md') && /does not exist/.test(error.message),
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  for (const [label, rel, references] of [
    ['a listed README', 'src/L/README.md', [{ source: 'src/L/README.md', route: 'reference/l' }]],
    ['a doc', 'docs/guides/sub/g.md', []],
  ]) {
    it(`rejects ${label} that git tracks but that resolves outside the repository through a linked directory`, async (t) => {
      const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', rel]);
      const outside = await linkOutside(repoRoot, rel, t);
      try {
        if (outside !== undefined) {
          await assert.rejects(
            listSyncedSources(repoRoot, references),
            (error) => error.message.startsWith(`${rel}: `) && error.message.includes(`"${path.posix.dirname(rel)}"`) && /symbolic link or junction/.test(error.message),
          );
        }
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
        if (outside !== undefined) {
          await rm(outside, { recursive: true, force: true });
        }
      }
    });
  }

  // Git records docs/guides/sub/x.md, but the working tree reaches it through a junction to an untracked directory
  // inside the checkout, so following the link would publish untracked content that stays inside the repository.
  it('rejects a tracked doc whose ancestor directory is a junction to an untracked directory inside the repository', async (t) => {
    const rel = 'docs/guides/sub/x.md';
    const repoRoot = await trackedRepo(['docs/adr/a.md', 'docs/guides/y.md', rel]);
    try {
      await write(repoRoot, 'drafts/sub/x.md', '# Untracked draft\n');
      await rm(path.join(repoRoot, 'docs', 'guides', 'sub'), { recursive: true, force: true });
      if (await tryLink(path.join(repoRoot, 'drafts', 'sub'), path.join(repoRoot, 'docs', 'guides', 'sub'), t)) {
        assert.ok(execFileSync('git', ['-C', repoRoot, 'ls-files', '--', rel], { encoding: 'utf8' }).includes(rel), 'git still lists the source');
        await assert.rejects(
          listSyncedSources(repoRoot, []),
          (error) => error.message.startsWith(`${rel}: `) && error.message.includes('"docs/guides/sub"') && /symbolic link or junction/.test(error.message),
        );
      }
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  // Only the components below the repository root are checked, so a checkout reached through a link still syncs.
  it('accepts a repository root that is itself reached through a junction', async (t) => {
    const repoRoot = await trackedRepo(['docs/adr/a.md', 'docs/guides/y.md']);
    const parent = await mkdtemp(path.join(tmpdir(), 'sync-docs-root-link-'));
    const linkedRoot = path.join(parent, 'repo');
    try {
      if (await tryLink(repoRoot, linkedRoot, t)) {
        const sources = await listSyncedSources(linkedRoot, []);
        assert.deepEqual(sources.map((s) => s.file), [path.join(linkedRoot, 'docs', 'adr', 'a.md'), path.join(linkedRoot, 'docs', 'guides', 'y.md')]);
      }
    } finally {
      await rm(parent, { recursive: true, force: true });
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  // A tracked symlink to an untracked draft would publish locally and fail in a clean checkout, so the source itself
  // must not be a link, even when its target is a file inside the repository.
  for (const [label, rel, references] of [
    ['a guide', 'docs/guides/linked.md', []],
    ['an ADR', 'docs/adr/linked.md', []],
    ['a listed README', 'src/L/README.md', [{ source: 'src/L/README.md', route: 'reference/l' }]],
    ['the listed deploy README', 'deploy/README.md', [{ source: 'deploy/README.md', route: 'reference/deploy' }]],
  ]) {
    it(`rejects ${label} that is itself a symbolic link to a file inside the repository`, async (t) => {
      const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md']);
      try {
        await write(repoRoot, 'drafts/draft.md', '# Untracked draft\n');
        await mkdir(path.dirname(path.join(repoRoot, rel)), { recursive: true });
        try {
          await symlink(path.join(repoRoot, 'drafts', 'draft.md'), path.join(repoRoot, rel), 'file');
        } catch (error) {
          if (error.code === 'EPERM') {
            t.skip(`SKIPPED: cannot create a file symlink here (${error.code})`);
            return;
          }
          throw error;
        }
        git(repoRoot, 'add', '--', rel);
        await assert.rejects(
          listSyncedSources(repoRoot, references),
          (error) => error.message.includes(rel) && /symbolic link/.test(error.message),
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  for (const [label, references, pattern] of [
    ['a route outside reference/', [{ source: 'src/A/README.md', route: 'guides/a' }], /src\/A\/README\.md.*"guides\/a".*reference\//s],
    ['a non-canonical route name', [{ source: 'src/A/README.md', route: 'reference/A.b' }], /src\/A\/README\.md.*"reference\/A\.b"/s],
    ['the same README listed twice', [{ source: 'src/A/README.md', route: 'reference/a' }, { source: 'src/A/README.md', route: 'reference/b' }], /src\/A\/README\.md.*more than once/s],
  ]) {
    it(`rejects ${label} in the README list`, async () => {
      const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'src/A/README.md']);
      try {
        await assert.rejects(listSyncedSources(repoRoot, references), pattern);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  // The path is used verbatim as the route map key and in the edit URL, so it must be the one canonical spelling.
  for (const [label, source] of [
    ['a ".." segment', 'src/B/../A/README.md'],
    ['a "." segment', 'src/./A/README.md'],
    ['a leading "./"', './src/A/README.md'],
    ['a leading "/"', '/src/A/README.md'],
    ['backslashes', 'src\\A\\README.md'],
    ['an empty segment', 'src//A/README.md'],
    ['a path outside src/', 'docs/A/README.md'],
    ['src/README.md itself', 'src/README.md'],
    ['a file not named exactly README.md', 'src/A/readme.md'],
    // deploy/README.md is allowed exactly; nothing else outside src/ is.
    ['the repository root README', 'README.md'],
    ['a README below deploy/', 'deploy/sub/README.md'],
    ['deploy/ in another case', 'Deploy/README.md'],
    ['a deploy README not named exactly README.md', 'deploy/readme.md'],
    ['a directory that only ends in deploy', 'xdeploy/README.md'],
    ['a deploy directory below another', 'docs/deploy/README.md'],
    ['a leading "./" before deploy/', './deploy/README.md'],
  ]) {
    it(`rejects a README path with ${label} (${source}) in the README list`, async () => {
      const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'src/A/README.md']);
      try {
        await assert.rejects(
          listSyncedSources(repoRoot, [{ source, route: 'reference/a' }]),
          (error) => error.message.startsWith(`${source}: `) && /not a canonical repository path/.test(error.message),
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  const roadmapRepo = () => trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'docs/roadmap/r.md']);

  for (const [label, route, pattern] of [
    ['a route outside roadmap/', 'guides/r', /docs\/roadmap\/r\.md.*"guides\/r".*roadmap\//s],
    ['a route in reference/', 'reference/r', /docs\/roadmap\/r\.md.*"reference\/r"/s],
    ['a non-canonical route name', 'roadmap/R.b', /docs\/roadmap\/r\.md.*"roadmap\/R\.b"/s],
    ['a nested route', 'roadmap/a/b', /docs\/roadmap\/r\.md.*"roadmap\/a\/b"/s],
  ]) {
    it(`rejects ${label} in the roadmap page list`, async () => {
      const repoRoot = await roadmapRepo();
      try {
        await assert.rejects(listSources(repoRoot, [], [{ source: 'docs/roadmap/r.md', route }]), pattern);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  it('rejects the same roadmap page listed twice, naming it', async () => {
    const repoRoot = await roadmapRepo();
    try {
      await assert.rejects(
        listSources(repoRoot, [], [{ source: 'docs/roadmap/r.md', route: 'roadmap/a' }, { source: 'docs/roadmap/r.md', route: 'roadmap/b' }]),
        /docs\/roadmap\/r\.md.*more than once/s,
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  // The path is used verbatim as the route map key and in the edit URL, so it must be the one canonical spelling.
  for (const [label, source] of [
    ['a ".." segment', 'docs/roadmap/../roadmap/r.md'],
    ['a "." segment', 'docs/roadmap/./r.md'],
    ['a leading "./"', './docs/roadmap/r.md'],
    ['a leading "/"', '/docs/roadmap/r.md'],
    ['backslashes', 'docs\\roadmap\\r.md'],
    ['a subdirectory', 'docs/roadmap/sub/r.md'],
    ['a file outside docs/roadmap/', 'docs/guides/y.md'],
    ['docs/roadmap/ in another case', 'docs/Roadmap/r.md'],
    ['a file that is not markdown', 'docs/roadmap/r.txt'],
    ['no file name', 'docs/roadmap/.md'],
  ]) {
    it(`rejects a roadmap page path with ${label} (${source}) in the roadmap page list`, async () => {
      const repoRoot = await roadmapRepo();
      try {
        await assert.rejects(
          listSources(repoRoot, [], [{ source, route: 'roadmap/r' }]),
          (error) => error.message.startsWith(`${source}: `) && /not a canonical repository path/.test(error.message),
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  it('accepts a dotted roadmap file name, which is why the page is listed with a fixed route', async () => {
    const repoRoot = await trackedRepo(['docs/adr/x.md', 'docs/guides/y.md', 'docs/roadmap/v0.1-follow-ups.md']);
    try {
      const sources = await listSources(repoRoot, [], [{ source: 'docs/roadmap/v0.1-follow-ups.md', route: 'roadmap/v0-1-follow-ups' }]);
      assert.deepEqual(sources.at(-1).route, '/ignixa-openehr/roadmap/v0-1-follow-ups/');
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });
});

describe('REFERENCE_READMES', () => {
  it('maps each project README to its fixed route under reference/, in index order', () => {
    assert.deepEqual(REFERENCE_READMES, [
      { source: 'src/Core/Ignixa.OpenEhr.Rm/README.md', route: 'reference/rm' },
      { source: 'src/Core/Ignixa.OpenEhr.Serialization/README.md', route: 'reference/serialization' },
      { source: 'src/Core/Ignixa.OpenEhr.Templates/README.md', route: 'reference/templates' },
      { source: 'src/Core/Ignixa.OpenEhr.Paths/README.md', route: 'reference/paths' },
      { source: 'src/Core/Ignixa.OpenEhr.Aql/README.md', route: 'reference/aql' },
      { source: 'src/Core/Ignixa.OpenEhr.Client/README.md', route: 'reference/client' },
      { source: 'src/Core/Ignixa.OpenEhr.Fhir.DataTypes/README.md', route: 'reference/fhir-data-types' },
      { source: 'src/Application/Ignixa.OpenEhr.Api/README.md', route: 'reference/api' },
      { source: 'src/Application/Ignixa.OpenEhr.Application/README.md', route: 'reference/application' },
      { source: 'src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/README.md', route: 'reference/sqlserver' },
      { source: 'deploy/README.md', route: 'reference/deploy' },
    ]);
    assert.ok(Object.isFrozen(REFERENCE_READMES) && REFERENCE_READMES.every(Object.isFrozen));
  });
});

describe('buildReferenceIndex', () => {
  it('is titled "Project reference", says where the pages come from and links each page in list order', () => {
    const out = buildReferenceIndex([
      { title: 'Zed [z]', route: '/ignixa-openehr/reference/z/' },
      { title: 'Alpha', route: '/ignixa-openehr/reference/a/' },
    ]);
    assert.match(out, /^---\ntitle: "Project reference"\n/);
    assert.match(out, /rendered from each project's README/);
    assert.ok(out.endsWith('- [Zed \\[z\\]](/ignixa-openehr/reference/z/)\n- [Alpha](/ignixa-openehr/reference/a/)\n'), out);
  });

  it('has no edit link, because the page is generated into a gitignored folder', () => {
    assert.match(buildReferenceIndex([]), /^---\n(?:.*\n)*?editUrl: false\n(?:.*\n)*?---\n/);
  });
});

// The URLs of an HTML `srcset`: a run of non-whitespace, trailing commas not part of it, then descriptors up to a comma.
describe('srcsetUrls', () => {
  // A URL that ends in commas has no descriptors, so what follows it starts the next candidate.
  it('strips the trailing commas of a URL and reads each candidate', () => {
    assert.deepEqual(srcsetUrls('a.png 1x, b.png 2x,c.png,d.png,, 3x'), ['a.png', 'b.png', 'c.png,d.png', '3x']);
    assert.deepEqual(srcsetUrls('a.png,, 1x, b.png'), ['a.png', '1x', 'b.png']);
  });

  // A trailing-run regex retries at every position of an interior comma run, which is quadratic in its length.
  it('reads a long interior comma run in linear time', () => {
    const srcset = (size) => `a${','.repeat(size)}b`;
    assert.deepEqual(srcsetUrls(srcset(100_000)), [srcset(100_000)]);
    assertLinear((size) => {
      const value = srcset(size);
      return () => srcsetUrls(value);
    }, 100_000, 'interior srcset commas');
  });

  it('reads a long trailing comma run in linear time', () => {
    const srcset = (size) => `a${','.repeat(size)} 1x`;
    const urls = srcsetUrls(srcset(100_000));
    assert.deepEqual(urls, ['a', '1x']);
    assertLinear((size) => {
      const value = srcset(size);
      return () => srcsetUrls(value);
    }, 100_000, 'trailing srcset commas');
  });
});

// The HTML standard's "shared declarative refresh steps": a time, then `;`, `,` or whitespace, then the URL, with or
// without `url=` (any case, spaces around `=`), cut at a matching closing quote if it opens with one.
describe('refreshUrl', () => {
  for (const [content, url] of [
    ['0; url=https://example.org/a', 'https://example.org/a'],
    ['5;URL = "https://example.org/b" trailing', 'https://example.org/b'],
    ["0, url='//example.org/c'x@y", '//example.org/c'],
    ['0; url="https://u@example.org/unclosed', 'https://u@example.org/unclosed'],
    ['  1.5 https://example.org/d ', 'https://example.org/d '],
    ['0;urlx', 'urlx'],
    ['0; url=', ''],
    ['.5;u', 'u'],
    // Letters of `url` without a whole `url =` jump to the spec's "Parse": the URL is the rest as written, its quotes kept.
    ["0; u'x'", "u'x'"],
    ['0; url"x"', 'url"x"'],
    ['0; URL "x"', 'URL "x"'],
  ]) {
    it(`reads ${JSON.stringify(content)} as ${JSON.stringify(url)}`, () => {
      assert.equal(refreshUrl(content), url);
    });
  }

  for (const content of ['', '0', '  30  ', 'x; url=a.md', '5x; url=a.md', ';url=a.md']) {
    it(`finds no URL in ${JSON.stringify(content)}`, () => {
      assert.equal(refreshUrl(content), undefined);
    });
  }
});

describe('distPageFor', () => {
  it('maps a site route to the page file the build writes', () => {
    assert.equal(distPageFor(routeFor('docs/adr/ADR-1-Name.md')), 'adr/adr-1-name/index.html');
    assert.equal(distPageFor(routeFor('docs/guides/sub/index.md')), 'guides/sub/index.html');
    assert.equal(distPageFor(routeFor('docs/guides/Matrix.md')), 'guides/matrix/index.html');
    assert.equal(distPageFor('/ignixa-openehr/reference/rm/'), 'reference/rm/index.html');
  });
});

describe('routeFor', () => {
  it('lower-cases the path and drops .md', () => {
    assert.equal(routeFor('docs/adr/ADR-2612-Name.md'), '/ignixa-openehr/adr/adr-2612-name/');
    assert.equal(routeFor('docs/guides/sub/Page.md'), '/ignixa-openehr/guides/sub/page/');
  });

  it('maps index.md to its directory', () => {
    assert.equal(routeFor('docs/guides/sub/index.md'), '/ignixa-openehr/guides/sub/');
  });
});

describe('transformMarkdown frontmatter', () => {
  it('extracts the title, adds editUrl and removes the H1', () => {
    const out = transform('# ADR 1: A "quoted" title  \n\nBody text.\n');
    assert.equal(
      out,
      [
        '---',
        'title: "ADR 1: A \\"quoted\\" title"',
        `editUrl: "${REPO}/edit/main/docs/adr/adr-1.md"`,
        '---',
        '',
        'Body text.',
        '',
      ].join('\n'),
    );
  });

  it('builds the editUrl from the repo-relative path for guides', () => {
    const out = transform('# T\n\nx\n', 'docs/guides/sub/index.md');
    assert.match(out, new RegExp(`editUrl: "${REPO}/edit/main/docs/guides/sub/index.md"`));
  });

  it('keeps later H1 lines and ignores a # line inside a code fence', () => {
    const out = transform('```sh\n# not a title\n```\n\n# Real title\n\ntext\n\n# Second\n');
    assert.match(out, /title: "Real title"/);
    assert.match(out, /# not a title/);
    assert.match(out, /^# Second$/m);
  });

  it('handles CRLF input', () => {
    const out = transform('# Title\r\n\r\nBody\r\n');
    assert.match(out, /title: "Title"/);
    assert.ok(!out.includes('\r'));
  });

  it('throws naming the file when there is no H1', () => {
    assert.throws(() => transform('## Only H2\n'), /docs\/adr\/adr-1\.md.*H1/s);
  });

  it('throws naming the file when frontmatter already exists', () => {
    assert.throws(() => transform('---\ntitle: x\n---\n# T\n'), /docs\/adr\/adr-1\.md.*frontmatter/s);
  });

  /** The frontmatter title, read back as the YAML loader sees it (a JSON string is a valid YAML double-quoted scalar). */
  const titleOf = (page) => JSON.parse(page.match(/^---\ntitle: (.*)\n/)[1]);

  it('takes the title from the heading text only, dropping inline HTML and Markdown syntax', () => {
    const out = transform('# ADR <code>x</code> *y* `z` <img src="https://e.com/i.png"> [w](adr-2.md)\n\nBody\n');
    assert.equal(titleOf(out), 'ADR x y z w');
    assert.ok(!out.includes('<code>') && !out.includes('<img'), out);
  });

  // A line break renders as a break on GitHub and the site, so the title keeps the words apart rather than joining them.
  it('turns a <br> in the heading into one space, whatever its case, slash or attributes', () => {
    assert.equal(titleOf(transform('# A<br>B\n')), 'A B');
    assert.equal(titleOf(transform('# A <BR/> B\n')), 'A B');
    assert.equal(titleOf(transform('# A<br class="x" />B\n')), 'A B');
    // The tag is read by an HTML parser, so a `>` inside a quoted attribute value does not end it.
    assert.equal(titleOf(transform('# A<br title=">">B\n')), 'A B');
    assert.equal(titleOf(transform('# A<bra>B\n')), 'AB');
  });

  it('quotes a title holding quotes, backslashes, brackets and asterisks so the YAML reads back the plain text', () => {
    const out = transform('# A "q" \\\\ [b] * &amp; c\n');
    assert.match(out, /^---\ntitle: "A \\"q\\" \\\\ \[b\] \* & c"\n/);
    assert.equal(titleOf(out), 'A "q" \\ [b] * & c');
  });

  it('throws naming the file when the H1 has no text, only HTML', () => {
    assert.throws(() => transform('# <img src="https://e.com/logo.png">\n\nBody\n'), /docs\/adr\/adr-1\.md: the H1 has no text/);
  });

  it('reports a relative URL in an H1 that holds only HTML, rather than only that the H1 has no text', () => {
    assert.throws(
      () => transform('# <img src="logo.png">\n\nBody\n'),
      (error) => /^docs\/adr\/adr-1\.md: raw HTML src attribute has a relative URL/.test(error.message),
    );
  });

  // The site and GitHub render GFM strikethrough, but the title is taken from a CommonMark parse that leaves tildes as
  // text, so the frontmatter title and both index labels would show them literally.
  const strikethrough = (error) =>
    /^docs\/adr\/adr-1\.md: /.test(error.message) && /the H1 must not use GFM strikethrough \(`~text~` or `~~text~~`\)/.test(error.message);

  it('throws naming the file when the H1 uses GFM strikethrough', () => {
    for (const source of ['# ~~Old~~ New\n\nBody\n', '# ~Old~ New\n\nBody\n', '# A ~~*b*~~ c\n\nBody\n', '# a~b~c\n']) {
      assert.throws(() => transform(source), strikethrough, source);
    }
  });

  // Only tildes the GFM strikethrough parser pairs fail; flanking (punctuation included), escapes and character
  // references follow GFM, as the site renderer does.
  it('accepts tildes GFM would not strike through, and double tildes inside inline code', () => {
    for (const [source, title] of [
      ['# Takes ~5 minutes\n', 'Takes ~5 minutes'],
      ['# 10 ~ 20\n', '10 ~ 20'],
      ['# a ~~~ b\n', 'a ~~~ b'],
      ['# ~~~Old~~~ New\n', '~~~Old~~~ New'],
      ['# From ~5 to ~10 minutes\n', 'From ~5 to ~10 minutes'],
      ['# a ~~b~ c\n', 'a ~~b~ c'],
      ['# The `~~` operator\n', 'The ~~ operator'],
      // The runs fail punctuation-aware flanking: the opener is followed by `(` and preceded by a letter.
      ['# a~(b)~c\n', 'a~(b)~c'],
      // Escaped tildes and tildes written as character references are text, never delimiters.
      ['# \\~old\\~\n', '~old~'],
      ['# &#126;old&#126;\n', '~old~'],
    ]) {
      assert.equal(titleOf(transform(source)), title, source);
    }
  });
});

describe('transformMarkdown links', () => {
  it('rewrites a link to another synced ADR to its site route', () => {
    const out = transform('# T\n\nSee [two](adr-2.md).\n');
    assert.match(out, /See \[two\]\(\/ignixa-openehr\/adr\/adr-2\/\)\./);
  });

  it('rewrites a cross-folder link to a synced guide and preserves the anchor', () => {
    const out = transform('# T\n\n[m](../guides/matrix.md#some-heading)\n');
    assert.match(out, /\[m\]\(\/ignixa-openehr\/guides\/matrix\/#some-heading\)/);
  });

  it('rewrites a link to a synced index.md to the directory route', () => {
    const out = transform('# T\n\n[s](../guides/sub/index.md)\n');
    assert.match(out, /\[s\]\(\/ignixa-openehr\/guides\/sub\/\)/);
  });

  it('rewrites a link to a non-synced file to a GitHub blob URL', () => {
    const out = transform('# T\n\n[src](../../src/Core/Foo.cs#L10)\n');
    assert.match(out, new RegExp(`\\[src\\]\\(${REPO}/blob/main/src/Core/Foo\\.cs#L10\\)`));
  });

  it('rewrites a link to an unsynced markdown file to a GitHub blob URL', () => {
    const out = transform('# T\n\n[a](../../AGENTS.md)\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/AGENTS\\.md\\)`));
  });

  it('leaves http(s), mailto and pure anchor links untouched', () => {
    const src = '# T\n\n[a](https://example.com/x.md) [b](http://e.com) [c](mailto:a@b.c) [d](#local)\n';
    const out = transform(src);
    assert.match(out, /\[a\]\(https:\/\/example\.com\/x\.md\) \[b\]\(http:\/\/e\.com\) \[c\]\(mailto:a@b\.c\) \[d\]\(#local\)/);
  });

  it('leaves a query-only destination unchanged, like a #fragment', () => {
    const out = transform('# T\n\n[q](?view=full#results) [r][q]\n\n[q]: ?tab=2\n', 'docs/guides/g.md');
    assert.ok(out.endsWith('[q](?view=full#results) [r][q]\n\n[q]: ?tab=2\n'), out);
  });

  it('leaves links inside fenced code blocks and inline code untouched', () => {
    const src = '# T\n\n```md\n[x](adr-2.md)\n```\n\n~~~\n[y](adr-2.md)\n~~~\n\nInline `[z](adr-2.md)` and [w](adr-2.md).\n';
    const out = transform(src);
    assert.match(out, /\n\[x\]\(adr-2\.md\)\n/);
    assert.match(out, /\n\[y\]\(adr-2\.md\)\n/);
    assert.match(out, /`\[z\]\(adr-2\.md\)`/);
    assert.match(out, /\[w\]\(\/ignixa-openehr\/adr\/adr-2\/\)/);
  });

  it('rewrites several links on one line and keeps link titles', () => {
    const out = transform('# T\n\n[a](adr-2.md) and [b](adr-2.md "Title")\n');
    assert.match(out, /\[a\]\(\/ignixa-openehr\/adr\/adr-2\/\) and \[b\]\(\/ignixa-openehr\/adr\/adr-2\/ "Title"\)/);
  });

  it('rewrites reference-style link definitions', () => {
    const out = transform('# T\n\n[ref]: adr-2.md\n');
    assert.match(out, /^\[ref\]: \/ignixa-openehr\/adr\/adr-2\/$/m);
  });

  it('rewrites a relative image of a non-synced file to a raw.githubusercontent.com URL', () => {
    const out = transform('# T\n\n![diagram](../../images/my%20pic.png "cap") and [page](../../images/x.png)\n');
    assert.match(out, /!\[diagram\]\(https:\/\/raw\.githubusercontent\.com\/brendankowitz\/ignixa-openehr\/main\/images\/my%20pic\.png "cap"\)/);
    assert.match(out, new RegExp(`\\[page\\]\\(${REPO}/blob/main/images/x\\.png\\)`));
  });

  it('keeps the query or anchor of a relative image', () => {
    const out = transform('# T\n\n![d](../../a.svg?sanitize=true)\n');
    assert.match(out, /!\[d\]\(https:\/\/raw\.githubusercontent\.com\/brendankowitz\/ignixa-openehr\/main\/a\.svg\?sanitize=true\)/);
  });

  describe('reference-style images', () => {
    const RAW = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';

    it('resolves a full reference image definition to the raw URL', () => {
      const out = transform('# T\n\n![diagram][pic]\n\n[pic]: ../../images/my%20pic.png "cap"\n');
      assert.match(out, /^!\[diagram\]\[pic\]$/m);
      assert.match(out, new RegExp(`^\\[pic\\]: ${RAW}/images/my%20pic\\.png "cap"$`, 'm'));
    });

    it('resolves a collapsed reference image definition to the raw URL', () => {
      const out = transform('# T\n\n![pic][]\n\n[pic]: ../../images/p.png\n');
      assert.match(out, new RegExp(`^\\[pic\\]: ${RAW}/images/p\\.png$`, 'm'));
    });

    it('resolves a shortcut reference image definition to the raw URL (label match is case-insensitive)', () => {
      const out = transform('# T\n\n![Pic]\n\n[pic]: ../../images/p.png\n');
      assert.match(out, new RegExp(`^\\[pic\\]: ${RAW}/images/p\\.png$`, 'm'));
    });

    it('resolves a definition that precedes its image use', () => {
      const out = transform('# T\n\n[pic]: ../../images/p.png\n\n![d][pic]\n');
      assert.match(out, new RegExp(`^\\[pic\\]: ${RAW}/images/p\\.png$`, 'm'));
    });

    it('keeps the blob URL for a definition used only by links', () => {
      const out = transform('# T\n\n[see][doc] and [doc][] and [doc]\n\n[doc]: ../../images/x.png\n');
      assert.match(out, new RegExp(`^\\[doc\\]: ${REPO}/blob/main/images/x\\.png$`, 'm'));
    });

    it('ignores a reference image inside a code span or fence', () => {
      const out = transform('# T\n\n`![d][pic]` [pic]\n\n```\n![d][pic]\n```\n\n[pic]: ../../images/p.png\n');
      assert.match(out, new RegExp(`^\\[pic\\]: ${REPO}/blob/main/images/p\\.png$`, 'm'));
    });

    for (const [form, imageUse, linkUse] of [
      ['full', '![diagram][pic]', '[page][pic]'],
      ['collapsed', '![pic][]', '[pic][]'],
      ['shortcut', '![pic]', '[pic]'],
    ]) {
      it(`rewrites the ${form} image use inline when its definition is shared with a link use`, () => {
        const out = transform(`# T\n\n${imageUse} and ${linkUse}\n\n[pic]: ../../images/p.png "cap"\n`);
        const alt = form === 'full' ? 'diagram' : 'pic';
        assert.ok(out.includes(`![${alt}](${RAW}/images/p.png "cap")`), out);
        assert.ok(out.includes(`${linkUse}`), out);
        assert.match(out, new RegExp(`^\\[pic\\]: ${REPO}/blob/main/images/p\\.png "cap"$`, 'm'));
      });
    }
  });

  describe('CommonMark edge cases', () => {
    const RAW = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';
    const ROUTE = '/ignixa-openehr/adr/adr-2/';

    it('treats an image reference whose alt has nested brackets as an image use', () => {
      const out = transform('# T\n\n![A [nested] caption][pic]\n\n[pic]: ../../images/p.png\n');
      assert.match(out, /^!\[A \[nested\] caption\]\[pic\]$/m);
      assert.ok(out.includes(`[pic]: ${RAW}/images/p.png\n`), out);
    });

    it('inlines a shared nested-bracket image use with its raw alt text', () => {
      const out = transform('# T\n\n![A [nested] *caption*][pic] and [page][pic]\n\n[pic]: ../../images/p.png "cap"\n');
      assert.ok(out.includes(`![A [nested] *caption*](${RAW}/images/p.png "cap") and [page][pic]`), out);
      assert.ok(out.includes(`[pic]: ${REPO}/blob/main/images/p.png "cap"\n`), out);
    });

    it('inlines a shared image use whose definition title spans lines as one image with the same title', () => {
      const source = '# T\n\n![d][pic] and [page][pic]\n\n[pic]: ../../images/p.png "line one\nline two&#10;# not a heading&#13;end"\n';
      const [definition] = parsedNodes(source, 'definition');
      const out = transform(source);
      const images = parsedNodes(out, 'image');
      assert.equal(images.length, 1, out);
      assert.equal(images[0].url, `${RAW}/images/p.png`, out);
      assert.equal(images[0].title, definition.title, out);
      assert.deepEqual(parsedNodes(out, 'heading'), [], out);
    });

    it('counts an escaped \\![pic] as a link use, so a shared definition keeps the blob URL', () => {
      const out = transform('# T\n\n\\![pic] and ![d][pic]\n\n[pic]: ../../images/p.png\n');
      assert.ok(out.includes(`\\![pic] and ![d](${RAW}/images/p.png)`), out);
      assert.ok(out.includes(`[pic]: ${REPO}/blob/main/images/p.png\n`), out);
    });

    it('ignores a definition inside an HTML comment and leaves the comment byte-identical', () => {
      const out = transform('# T\n\n<!--\n[pic]: ../../old.png\n[a](adr-2.md)\n-->\n\n![d][pic]\n\n[pic]: ../../images/p.png\n');
      assert.ok(out.includes('<!--\n[pic]: ../../old.png\n[a](adr-2.md)\n-->\n'), out);
      assert.ok(out.includes(`\n[pic]: ${RAW}/images/p.png\n`), out);
    });

    it('leaves reference-like text and links inside an indented code block unchanged', () => {
      const code = '    ![d][pic]\n    [a](adr-2.md)\n    [pic]: ../../x.png\n';
      const out = transform(`# T\n\nText\n\n${code}\n[see][pic]\n\n[pic]: ../../images/p.png\n`);
      assert.ok(out.includes(code), out);
      assert.ok(out.includes(`[pic]: ${REPO}/blob/main/images/p.png\n`), out);
    });

    it('does not replace reference-like text inside an inline link destination', () => {
      const out = transform('# T\n\n[ext](https://example.com/![pic]) ![pic] [pic]\n\n[pic]: ../../images/p.png\n');
      assert.ok(out.includes(`[ext](https://example.com/![pic]) ![pic](${RAW}/images/p.png) [pic]`), out);
    });

    it('rewrites a reference definition that spans several lines and keeps its title', () => {
      const out = transform('# T\n\n![d][pic] [r]\n\n[pic]:\n  ../../images/p.png\n  "cap"\n\n[r]:\n<adr-2.md>\n');
      assert.ok(out.includes(`[pic]:\n  ${RAW}/images/p.png\n  "cap"\n`), out);
      assert.ok(out.includes(`[r]:\n${ROUTE}\n`), out);
    });

    it('leaves a link inside a fence in a blockquote untouched', () => {
      const out = transform('# T\n\n> ```md\n> [x](adr-2.md)\n> ```\n');
      assert.ok(out.includes('> ```md\n> [x](adr-2.md)\n> ```\n'), out);
    });

    it('leaves a link inside inline code that spans lines untouched', () => {
      const out = transform('# T\n\nSee `code\n[x](adr-2.md)` and [y](adr-2.md).\n');
      assert.ok(out.includes(`See \`code\n[x](adr-2.md)\` and [y](${ROUTE}).`), out);
    });

    it('keeps a parenthesized link title', () => {
      const out = transform('# T\n\n[t](adr-2.md (the title))\n');
      assert.ok(out.includes(`[t](${ROUTE} (the title))`), out);
    });

    it('decodes escaped parentheses in a destination and encodes them once', () => {
      const out = transform('# T\n\n[a](../../src/Foo\\(Bar.cs) and [b](../../src/x\\).cs#L1)\n');
      assert.ok(out.includes(`[a](${REPO}/blob/main/src/Foo%28Bar.cs) and [b](${REPO}/blob/main/src/x%29.cs#L1)`), out);
    });

    it('keeps a rewritten query that was written with character references when the output is parsed again', () => {
      const source = '# T\n\n[t](a.md?x=1&amp;copy;) [u](<a.md?y=&amp;amp; z>) ![i](../../p.png?q=&amp;lt;)\n';
      const query = (node) => node.url.slice(node.url.indexOf('?'));
      const before = [...parsedNodes(source, 'link'), ...parsedNodes(source, 'image')].map(query);
      const out = transform(source);
      const after = [...parsedNodes(out, 'link'), ...parsedNodes(out, 'image')].map(query);
      assert.deepEqual(after, before, out);
      assert.deepEqual(before, ['?x=1&copy;', '?y=&amp; z', '?q=&lt;']);
    });

    it('wraps a rewritten destination whose anchor contains a space in angle brackets', () => {
      const out = transform('# T\n\n[a](<adr-2.md#a b>)\n');
      assert.ok(out.includes(`[a](<${ROUTE}#a b>)`), out);
    });

    it('rewrites an image nested in link text and the link around it', () => {
      const out = transform('# T\n\n[![badge](../../b.svg)](adr-2.md)\n');
      assert.ok(out.includes(`[![badge](${RAW}/b.svg)](${ROUTE})`), out);
    });

    it('leaves an empty destination and an autolink untouched', () => {
      const body = '[a]() [b](<>) <https://example.com/x.md>\n';
      assert.ok(transform(`# T\n\n${body}`).endsWith(body));
    });

    describe('raw HTML', () => {
      const RELATIVE = /has a relative URL, which the sync does not rewrite, so it would break on the site; use a Markdown link or image instead$/;
      const NO_HOST = /has an `http:`, `https:` or protocol-relative \(`\/\/`\) URL with no host/;
      const FRAGMENT_PING = /has a fragment-only URL, which pings the page's own path/;
      const UNICODE_SPACE = /has a URL that starts with a Unicode space/;
      const USERINFO = /has a URL with userinfo \(`@` before the host\); docs must not embed credentials/;
      const CONTROL = /has an `http:`, `https:` or protocol-relative \(`\/\/`\) URL with a control character \(such as U\+0085 NEL\)/;
      // The diagnostic names the file, the attribute and the reason, and never echoes the value, which can hold
      // credentials or tokens and is written to the build log.
      const rejected = (attribute, url, reason = RELATIVE) => (error) =>
        error.message.startsWith(`docs/adr/adr-1.md: raw HTML ${attribute} attribute has `) && reason.test(error.message) && !error.message.includes(url);

      it('rejects a relative href in inline HTML, whatever its case or quoting', () => {
        assert.throws(() => transform('# T\n\nSee <a href="adr-2.md">c</a>.\n'), rejected('href', 'adr-2.md'));
        assert.throws(() => transform('# T\n\nSee <A HREF=other.md>c</A>.\n'), rejected('href', 'other.md'));
      });

      it('rejects a relative img src in an HTML block', () => {
        assert.throws(() => transform('# T\n\n<p align="center">\n  <img alt="x" src=\'../../images/p.png\'>\n</p>\n'), rejected('src', '../../images/p.png'));
      });

      it('rejects a relative URL in srcset, and one that looks absolute only after a comma', () => {
        assert.throws(() => transform('# T\n\n<img src="https://e.com/a.png" srcset="https://e.com/a.png 1x, b.png 2x">\n'), rejected('srcset', 'b.png'));
        assert.throws(() => transform('# T\n\n<img srcset="c.png,https://e.com/d.png 2x">\n'), rejected('srcset', 'c.png'));
      });

      it('accepts absolute https, mailto, protocol-relative and data URLs, leaving the HTML byte-identical', () => {
        const body = [
          '<a href="https://example.com/x">x</a> <a href=\'mailto:a@b.c\'>m</a> <a href=HTTP://e.com>h</a>',
          '<img src="//cdn.example.com/i.png" srcset="data:image/png;base64,AA,BB 1x, https://e.com/b.png 2x">',
          '',
        ].join('\n');
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('rejects an entity-decoded https scheme without an explicit authority', () => {
        assert.throws(() => transform('# T\n\n<a href="https&#58;manual.md">x</a>\n'), rejected('href', 'manual.md', NO_HOST));
      });

      it('rejects an http scheme without an explicit authority', () => {
        assert.throws(() => transform('# T\n\n<a href="http:manual.md">x</a>\n'), rejected('href', 'http:manual.md', NO_HOST));
      });

      // [attribute, HTML, the URL with an empty authority]
      for (const [attribute, html, url] of [
        ['href', '<a href="https:///x">x</a>', 'https:///x'],
        ['href', '<a href="http://">x</a>', 'http://'],
        ['href', '<a href="https://?q">x</a>', 'https://?q'],
        ['href', '<a href="https://#f">x</a>', 'https://#f'],
        ['href', '<a href="https://\\x">x</a>', 'https://\\x'],
        // A first character after `//` is not enough: the URL must parse and name a host.
        ['href', '<a href="https://@/x">x</a>', 'https://@/x'],
        ['href', '<a href="https://:443/x">x</a>', 'https://:443/x'],
        ['src', '<img src="HTTPS:///i.png">', 'HTTPS:///i.png'],
        ['srcset', '<img srcset="https://e.com/a.png 1x, https:///b.png 2x">', 'https:///b.png'],
        ['ping', '<a href="https://e.com/" ping="https://e.com/p http://">x</a>', 'http://'],
      ]) {
        it(`rejects an http(s) URL with an empty authority in ${attribute} (${html})`, () => {
          assert.throws(() => transform(`# T\n\n${html}\n`), rejected(attribute, url, NO_HOST));
        });
      }

      // A ping URL is resolved against the page URL, so a fragment-only one pings the page's own path, which differs
      // between GitHub and the site; a fragment href stays on the rendered page in both.
      it('rejects a fragment-only ping URL, while a fragment href passes', () => {
        assert.throws(() => transform('# T\n\n<a href="#x" ping="#x">x</a>\n'), rejected('ping', '#x', FRAGMENT_PING));
        assert.throws(() => transform('# T\n\n<a href="https://e.com/" ping="https://e.com/p &#35;y">x</a>\n'), rejected('ping', '#y', FRAGMENT_PING));
      });

      // A browser strips only ASCII whitespace from a URL attribute and splits srcset only on it, so a no-break space
      // (or any other Unicode space) before an absolute URL makes it page-relative.
      for (const [attribute, html] of [
        ['imagesrcset', '<link rel="preload" as="image" imagesrcset="&nbsp;https://example.org/a.png 1x">'],
        ['srcset', '<img srcset="https://example.org/a.png 1x,&nbsp;https://example.org/b.png 2x">'],
        ['action', '<form action="&nbsp;https://example.org/a"></form>'],
        ['href', '<a href="&#x2003;https://example.org/x">x</a>'],
        ['ping', '<a href="https://example.org/" ping="&nbsp;https://example.org/p">x</a>'],
        ['ping', '<a href="https://example.org/" ping="https://example.org/p &nbsp;https://example.org/q">x</a>'],
      ]) {
        it(`rejects a Unicode space the browser keeps in ${attribute} (${html})`, () => {
          assert.throws(() => transform(`# T\n\n${html}\n`), rejected(attribute, 'example.org', UNICODE_SPACE));
        });
      }

      it('accepts ASCII whitespace around a URL and between srcset candidates', () => {
        const body = '<a href="&#9; https://example.org/x &#10;">x</a> <img srcset="&#12;https://e.com/a.png&#9;1x , https://e.com/b.png 2x">\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('accepts an uppercase https scheme with an explicit authority', () => {
        const body = '<a href="HTTPS://example.org/x">x</a>\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      // Repository docs have no reason to embed credentials, and a URL with userinfo is phishing-shaped: a browser
      // percent-encodes even a non-ASCII space there (`https://a&nbsp;b@example.org/x`), so it would pass as portable.
      // This reverses the earlier acceptance of `https://user@example.org/x`.
      for (const [attribute, html, url] of [
        ['href', '<a href="https://user@example.org/x">x</a>', 'https://user@example.org/x'],
        ['href', '<a href="https://a&nbsp;b@example.org/x">x</a>', 'https://a\u00a0b@example.org/x'],
        ['href', '<a href="HTTP://user:pw@example.org/">x</a>', 'HTTP://user:pw@example.org/'],
        ['href', '<a href="https://@example.org/x">x</a>', 'https://@example.org/x'],
        ['src', '<img src="https://u@e.com/i.png">', 'https://u@e.com/i.png'],
        ['srcset', '<img srcset="https://e.com/a.png 1x, https://u@e.com/b.png 2x">', 'https://u@e.com/b.png'],
        ['ping', '<a href="https://e.com/" ping="https://e.com/p https://u@e.com/q">x</a>', 'https://u@e.com/q'],
      ]) {
        it(`rejects an http(s) URL with userinfo in ${attribute} (${html})`, () => {
          assert.throws(() => transform(`# T\n\n${html}\n`), rejected(attribute, url, USERINFO));
        });
      }

        // A protocol-relative URL resolves against the page's scheme (https on GitHub and on the site), so it gets the same
        // authority checks as an https URL: a parsable, non-empty host and no userinfo.
        for (const [attribute, html, url] of [
          ['href', '<a href="//user@example.org/x">x</a>', '//user@example.org/x'],
          ['href', '<a href="//user:pw@example.org/">x</a>', '//user:pw@example.org/'],
          ['href', '<a href="//a&nbsp;b@example.org/x">x</a>', '//a\u00a0b@example.org/x'],
          ['href', '<a href="//@example.org/x">x</a>', '//@example.org/x'],
          ['src', '<img src="//u@e.com/i.png">', '//u@e.com/i.png'],
          ['srcset', '<img srcset="//e.com/a.png 1x, //u@e.com/b.png 2x">', '//u@e.com/b.png'],
          ['ping', '<a href="https://e.com/" ping="//e.com/p //u@e.com/q">x</a>', '//u@e.com/q'],
        ]) {
          it(`rejects a protocol-relative URL with userinfo in ${attribute} (${html})`, () => {
            assert.throws(() => transform(`# T\n\n${html}\n`), rejected(attribute, url, USERINFO));
          });
        }

        for (const [attribute, html, url] of [
          ['href', '<a href="///x">x</a>', '///x'],
          ['href', '<a href="//?q">x</a>', '//?q'],
          ['href', '<a href="//#f">x</a>', '//#f'],
          ['href', '<a href="//\\x">x</a>', '//\\x'],
          ['href', '<a href="//@/x">x</a>', '//@/x'],
          ['href', '<a href="//:443/x">x</a>', '//:443/x'],
          ['srcset', '<img srcset="//e.com/a.png 1x, ///b.png 2x">', '///b.png'],
        ]) {
          it(`rejects a protocol-relative URL with an empty authority in ${attribute} (${html})`, () => {
            assert.throws(() => transform(`# T\n\n${html}\n`), rejected(attribute, url, NO_HOST));
          });
        }

        it('does not echo a protocol-relative credential, path, query or fragment in the diagnostic', () => {
          assert.throws(
            () => transform('# T\n\n<a href="//MARKERUSER:MARKERPW@example.org/MARKERPATH?q=MARKERQ#MARKERF">x</a>\n'),
            (error) => USERINFO.test(error.message) && !/MARKER|example\.org/.test(error.message),
          );
        });

        // A browser reads userinfo after any run of `/` and `\` following an http(s) scheme, none included. These spell
        // no host right after `//`, so the host check refuses them before the userinfo check is reached.
        for (const [attribute, html, url] of [
          ['href', '<a href="https:///user@example.org/x">x</a>', 'https:///user@example.org/x'],
          ['href', '<a href="https:\\\\user@example.org/x">x</a>', 'https:\\\\user@example.org/x'],
          ['href', '<a href="https:user:pw@example.org/">x</a>', 'https:user:pw@example.org/'],
          ['src', '<img src="HTTP:/\\/@example.org/i.png">', 'HTTP:/\\/@example.org/i.png'],
          ['href', '<a href="///user@example.org/x">x</a>', '///user@example.org/x'],
        ]) {
          it(`rejects a non-canonical http(s) URL with userinfo in ${attribute} (${html})`, () => {
            assert.throws(() => transform(`# T\n\n${html}\n`), (error) => rejected(attribute, url, NO_HOST)(error) && !/example\.org|user[:@]/.test(error.message));
          });
        }

      // The diagnostic goes to the build log, so it must not repeat a credential or a query token from the value,
      // whatever the reason for the rejection.
      for (const [reason, html] of [
        [USERINFO, '<a href="https://user:s3cret@example.org/?token=abc123">x</a>'],
        [USERINFO, '<img srcset="https://e.com/a.png 1x, https://user:s3cret@example.org/b.png?token=abc123 2x">'],
        [RELATIVE, '<a href="page.md?token=abc123&amp;user=s3cret">x</a>'],
        [NO_HOST, '<a href="https:///x?token=abc123&amp;pw=s3cret">x</a>'],
        [UNICODE_SPACE, '<a href="&nbsp;https://user:s3cret@example.org/?token=abc123">x</a>'],
        [FRAGMENT_PING, '<a href="https://e.com/" ping="#token=abc123&amp;pw=s3cret">x</a>'],
      ]) {
        it(`does not echo a credential or token in the diagnostic (${html})`, () => {
          assert.throws(
            () => transform(`# T\n\n${html}\n`),
            (error) =>
              reason.test(error.message) &&
              !error.message.includes('s3cret') &&
              !error.message.includes('abc123') &&
              !error.message.includes('user:') &&
              !error.message.includes('example.org'),
          );
        });
      }

      // JS `\s` and trim() miss U+0085 (NEL), which Python's isspace() counts, and a browser's URL parser drops a tab or
      // line feed inside a URL and percent-encodes a C1 control, so an http(s) URL holding any Cc character is not
      // judged as written; it is refused. The characters are written raw: `&#133;` decodes to U+2026, not to NEL.
      for (const [attribute, html, marker] of [
        ['href', '<a href="https://example.org/MARKER\x85">x</a>', 'MARKER'],
        ['href', '<a href="https://example.org/\x80MARKER">x</a>', 'MARKER'],
        ['href', '<a href="https://exam\tple.org/MARKER">x</a>', 'MARKER'],
        ['href', '<a href="HTTP://example.org/MARKER#a\x9f">x</a>', 'MARKER'],
        ['src', '<img src="//example.org/MARKER\x85.png">', 'MARKER'],
        ['srcset', '<img srcset="https://e.com/a.png 1x, https://example.org/MARKER\x85.png 2x">', 'MARKER'],
        ['ping', '<a href="https://e.com/" ping="https://e.com/p https://example.org/MARKER\x85">x</a>', 'MARKER'],
      ]) {
        it(`rejects an http(s) URL with a control character in ${attribute} (${html.replace(/[\x00-\x1f\x7f-\x9f]/g, (c) => `\\x${c.charCodeAt(0).toString(16)}`)})`, () => {
          assert.throws(() => transform(`# T\n\n${html}\n`), (error) => rejected(attribute, marker, CONTROL)(error) && !error.message.includes('example.org'));
        });
      }

      it('accepts an @ after the host of an http(s) URL, and in a mailto: URL', () => {
        const body = '<a href="https://example.org/@user?by=a@b#c@d">x</a> <a href="mailto:a@b.c">m</a>\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('accepts a #fragment href', () => {
        const body = '<a href="#local">x</a>\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('accepts any URL with a scheme, and a fragment written as a character reference', () => {
        const body = '<a href="tel:+123456789">t</a> <a href="&#35;local">f</a> <a href="urn:isbn:0451450523">u</a> <img src="blob:https://e.com/1">\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('is not a security filter: javascript:, file: and drive-letter URLs pass, as the README says', () => {
        const body = '<a href="javascript:void(0)">j</a> <a href="file:///etc/hosts">f</a> <img src="C:/x.png"> <a href="https://e.com/" ping="file:///p">p</a>\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('rejects site-absolute, query-only and entity-encoded relative URLs', () => {
        assert.throws(() => transform('# T\n\n<a href="/ignixa-openehr/adr/">x</a>\n'), rejected('href', '/ignixa-openehr/adr/'));
        assert.throws(() => transform('# T\n\n<a href="?page=2">x</a>\n'), rejected('href', '?page=2'));
        assert.throws(() => transform('# T\n\n<a href="adr&#45;2.md">x</a>\n'), rejected('href', 'adr-2.md'));
      });

      it('ignores URLs inside HTML comments', () => {
        const body = '<!-- <a href="old.md">x</a> -->\n\n<div>\n<!-- <img src="x.png"> -->\n</div>\n\nText <!-- href=y.md --> here.\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('checks a real attribute even when another attribute value looks like a comment opener', () => {
        assert.throws(() => transform('# T\n\n<img alt="<!--" src="missing.png">\n'), rejected('src', 'missing.png'));
      });

      it('rejects a relative URL in raw HTML inside the H1, which the page drops but the indexes would not', () => {
        assert.throws(() => transform('# ADR <img src="adr-rel.png">\n\nBody\n'), rejected('src', 'adr-rel.png'));
        assert.throws(() => transform('# ADR <a href="adr-2.md">two</a>\n\nBody\n'), rejected('href', 'adr-2.md'));
      });

      it('rejects a relative URL inside a template', () => {
        assert.throws(() => transform('# T\n\n<template><a href="t.md">x</a></template>\n'), rejected('href', 't.md'));
      });

      // [attribute, HTML with a relative URL, the relative URL, the same HTML with portable URLs]
      for (const [attribute, relativeHtml, url, absoluteHtml] of [
        ['poster', '<video poster="p.png"></video>', 'p.png', '<video poster="https://e.com/p.png"></video>'],
        ['data', '<object data="d.svg"></object>', 'd.svg', '<object data="//cdn.e.com/d.svg"></object>'],
        ['action', '<form action="a.php"></form>', 'a.php', '<form action="https://e.com/a.php"></form>'],
        ['formaction', '<form><button formaction="f.php">b</button></form>', 'f.php', '<form><button formaction="#f">b</button></form>'],
        ['cite', '<blockquote cite="c.html">q</blockquote>', 'c.html', '<blockquote cite="urn:isbn:0451450523">q</blockquote>'],
        ['background', '<table background="b.png"><tr><td>x</td></tr></table>', 'b.png', '<table background="https://e.com/b.png"><tr><td>x</td></tr></table>'],
        ['longdesc', '<img alt="x" longdesc="l.html">', 'l.html', '<img alt="x" longdesc="https://e.com/l.html">'],
        ['imagesrcset', '<link rel="preload" as="image" imagesrcset="https://e.com/a.png 1x, b.png 2x">', 'b.png', '<link rel="preload" as="image" imagesrcset="https://e.com/a.png 1x, //e.com/b.png 2x">'],
        ['xlink:href', '<svg><a xlink:href="x.md">s</a></svg>', 'x.md', '<svg><a xlink:href="https://e.com/x.md">s</a></svg>'],
        ['xlink:href', '<svg>\n<use xlink:href="u.svg#a"/>\n</svg>', 'u.svg#a', '<svg>\n<use xlink:href="#a"/>\n</svg>'],
        ['href', '<svg>\n<image href="i.png"/>\n</svg>', 'i.png', '<svg>\n<image href="https://e.com/i.png"/>\n</svg>'],
        ['ping', '<a href="https://e.com/" ping="https://e.com/p p.php">x</a>', 'p.php', '<a href="https://e.com/" PING = \' https://e.com/p&#10;//e.com/q&#9;\'>x</a>'],
      ]) {
        it(`rejects a relative ${attribute} (${relativeHtml.split('\n').join(' ')}) and accepts a portable one`, () => {
          assert.throws(() => transform(`# T\n\n${relativeHtml}\n`), rejected(attribute, url));
          const body = `${absoluteHtml}\n`;
          assert.ok(transform(`# T\n\n${body}`).endsWith(body));
        });
      }

      it('does not treat a data attribute outside <object> as a URL', () => {
        const body = '<div data="not-a-url">x</div>\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      // A trailing-run regex retries at every position of an interior run, which is quadratic in its length.
      it('trims an attribute in linear time: a long interior whitespace run with nothing to trim is quick', () => {
        const body = (size) => `<a href="https://example.org/a${' '.repeat(size)}b">x</a>\n`;
        assert.ok(transform(`# T\n\n${body(100_000)}`).endsWith(body(100_000)));
        assertLinear((size) => {
          const markdown = `# T\n\n${body(size)}`;
          return () => transform(markdown);
        }, 100_000, 'interior Markdown href whitespace');
      });

      // A meta refresh navigates and a CSS url() loads, both resolved against the page like a URL attribute, so they get
      // the same checks and reasons, named `meta refresh URL` and `style URL` (for a style attribute or <style> text).
      const rejectedAs = (subject, url, reason) => (error) =>
        error.message.startsWith(`docs/adr/adr-1.md: raw HTML ${subject} has `) && reason.test(error.message) && !error.message.includes(url);
      for (const [subject, html, url, reason] of [
        ['meta refresh URL', '<meta http-equiv="refresh" content="0; url=other.md">', 'other.md', RELATIVE],
        ['meta refresh URL', '<meta HTTP-EQUIV="Refresh" content="5;URL=\'/ignixa-openehr/adr/\'">', '/ignixa-openehr/adr/', RELATIVE],
        ['meta refresh URL', '<meta http-equiv="refresh" content="0, next.md">', 'next.md', RELATIVE],
        ['meta refresh URL', '<meta http-equiv="refresh" content="0; url=https://MARKER@example.org/">', 'MARKER', USERINFO],
        ['style URL', '<p style="background: url(img.png)">x</p>', 'img.png', RELATIVE],
        ['style URL', '<p style="background: URL( \'../img.png\' )">x</p>', '../img.png', RELATIVE],
        ['style URL', '<style>\n.a { background: url("i.png") }\n</style>', 'i.png', RELATIVE],
        ['style URL', '<p style="background: url(//MARKER@example.org/a.png)">x</p>', 'MARKER', USERINFO],
        ['style URL', '<style>.a { background: url(https://MARKER\\40 example.org/a.png) }</style>', 'MARKER', USERINFO],
        ['style URL', '<template><p style="background: url(t.png)">x</p></template>', 't.png', RELATIVE],
        ['style URL', '<p style="background: \\75 rl(img.png)">x</p>', 'img.png', RELATIVE],
        ['style URL', '<style>.a { background: url("https://exa\\\fmple.org/i.png") url(\'MARKER.png\') }</style>', 'MARKER', RELATIVE],
        // mdast splits a <style> from its CSS: inline in a paragraph the tags are html nodes and the CSS a text node, and
        // a `<style/>` (an HTML block that a blank line ends) leaves the CSS in a paragraph and `</style>` in a later node.
        ['style URL', 'text <style>p{background:url(MARKER.png)}</style>', 'MARKER', RELATIVE],
        ['style URL', 'text <STYLE>p{background:url(https://MARKER@example.org/a.png)}</STYLE>', 'MARKER', USERINFO],
        ['style URL', '<style/>\n\np{background:url(MARKER.png)}\n\n</style>', 'MARKER', RELATIVE],
        ['style URL', '<style/>\n\np{background:url(//MARKER@example.org/a.png)}\n\n</style >', 'MARKER', USERINFO],
        ['style URL', '<style/>\n\np{background:url(MARKER.png)}', 'MARKER', RELATIVE],
        ['style URL', '> <style/>\n>\n> p{background:url(MARKER.png)}\n>\n> </style>', 'MARKER', RELATIVE],
        // Every CSS string is judged, failing closed: image-set(), -webkit-image-set(), src() and @import load a string.
        ['style URL', '<p style=\'background: image-set("https://MARKER:pw@example.org/a.png" 1x)\'>x</p>', 'MARKER', USERINFO],
        ['style URL', '<style>.a { background: image-set("https://MARKER:pw@example.org/a.png" 1x) }</style>', 'MARKER', USERINFO],
        ['style URL', '<p style=\'background: -webkit-image-set("//MARKER@example.org/a.png" 1x)\'>x</p>', 'MARKER', USERINFO],
        ['style URL', "<style>.a { background: -webkit-image-set('https://MARKER@example.org/a.png' 1x) }</style>", 'MARKER', USERINFO],
        ['style URL', '<p style=\'@import "https://MARKER:pw@example.org/x.css";\'>x</p>', 'MARKER', USERINFO],
        ['style URL', '<style>@import "https://MARKER:pw@example.org/x.css";</style>', 'MARKER', USERINFO],
        ['style URL', '<p style=\'src: src("https://MARKER@example.org/f.woff")\'>x</p>', 'MARKER', USERINFO],
        ['style URL', '<style>@font-face { src: src("https://MARKER@example.org/f.woff") }</style>', 'MARKER', USERINFO],
        ['style URL', '<style>.a { background: image-set("https:///MARKER.png" 1x) }</style>', 'MARKER', NO_HOST],
        ['style URL', '<style>.a { background: image-set("https://example.org/a\\85 MARKER.png" 1x) }</style>', 'MARKER', CONTROL],
        // @import loads the string after it, so it is judged as a url() is: a relative one fails.
        ['style URL', '<style>@import "MARKER.css";</style>', 'MARKER', RELATIVE],
        ['style URL', "<p style='@IMPORT /* c */ \"MARKER.css\"'>x</p>", 'MARKER', RELATIVE],
      ]) {
        it(`rejects a ${subject} that a URL attribute would fail for the same reason (${html.split('\n').join(' ')})`, () => {
          assert.throws(() => transform(`# T\n\n${html}\n`), (error) => rejectedAs(subject, url, reason)(error) && !error.message.includes('example.org'));
        });
      }

      // A CSS string that does not start with `http:`, `https:` or `//` still gets the userinfo rule (cssStringProblem's
      // last branch), read as a browser reads a URL: a tab in the scheme (`\9`), a leading C0 control (`\1 `) or `/\`.
      // Each is refused as a style URL by that rule, before the every-attribute scan would refuse the style attribute.
      // (A direct argument of image-set() is a URL, judged by the URL rules, so these strings are prose.)
      it('rejects a CSS string with userinfo that does not start with http(s): or //, by the CSS string rule', () => {
        for (const css of ['"ht\\9tps://MARKER:pw@example.org/a.png"', '"\\1 https://MARKER:pw@example.org/a.png"', '"/\\\\MARKER:pw@example.org/a.png"']) {
          assert.throws(() => transform(`# T\n\n<div style='background:${css}'></div>\n`), (error) => rejectedAs('style URL', 'MARKER', USERINFO)(error) && !error.message.includes('example.org'), css);
        }
      });

      it('accepts a portable meta refresh URL and CSS url(), one with no URL, and an @ after the host, leaving the HTML byte-identical', () => {
        const body = [
          '<meta http-equiv="refresh" content="0; url=https://example.org/a@b"> <meta http-equiv="refresh" content="30">',
          '<meta name="refresh" content="0; url=relative.md"> <meta http-equiv="content-type" content="text/html; url=x.md">',
          '<p style="background: url(data:image/png;base64,AA) url(\'#grad\') url(https://example.org/a@b.png)">x</p>',
          '<style>.a { background: url("data:image/svg+xml,%3Csvg%3E@%3C/svg%3E") } .b { mask: url(//cdn.example.org/m.svg) }</style>',
          '<p style=\'content: "url(img.png)"\'>x</p> <style>/* url(img.png) */ .c { background: url("https://example.org/i.png" /* note */) }</style>',
          '<style>.d { background: url("https://exa\\\fmple.org/i.png") }</style>',
          '',
        ].join('\n');
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      it('accepts a CSS string that is not a URL, and a portable @import or image-set() string, leaving the HTML byte-identical', () => {
        const body = [
          '<p style=\'font-family: "Segoe UI", sans-serif\'>x</p> <p style=\'content: "→"\'>y</p>',
          '<style>.a::before { content: "→" } .b { font-family: "Segoe UI" } .c::after { content: "line\\A next" } .d { quotes: "«" "»" }</style>',
          '<style>@import "https://example.org/x.css"; .e { background: image-set("https://example.org/a@b.png" 1x, \'data:image/png;base64,AA\' 2x) }</style>',
          '',
        ].join('\n');
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      // A string that is a direct argument of image-set(), -webkit-image-set() or src() is a URL the browser loads, so it
      // gets the relative-URL rule as a url() does; any other string may be prose.
      it('rejects a relative string in image-set(), -webkit-image-set() or src(), and accepts an absolute one', () => {
        for (const css of ['.a { background: image-set("MARKER.png" 1x) }', ".a { background: -webkit-image-set('MARKER.png' 1x) }", '@font-face { src: src("MARKER.woff") }', '.a { background: IMAGE-SET("https://example.org/a.png" 1x, "MARKER.png" 2x) }']) {
          assert.throws(() => transform(`# T\n\n<style>${css}</style>\n`), rejectedAs('style URL', 'MARKER', RELATIVE), css);
          assert.throws(() => transform(`# T\n\n<p style="${css.replace(/^[^{]*\{|\}$/g, '').replaceAll('"', '&quot;')}">x</p>\n`), rejectedAs('style URL', 'MARKER', RELATIVE), css);
        }
        const body = '<style>.a { background: image-set("https://example.org/img.png" 1x, "//cdn.example.org/i.png" 2x) } .b { src: src("https://example.org/f.woff") } .c { background: image-set("img.png" type("image/png")) }</style>\n';
        assert.throws(() => transform(`# T\n\n${body}`), rejectedAs('style URL', 'img.png', RELATIVE));
        const portable = body.replace('image-set("img.png"', 'image-set("data:image/png;base64,AA"');
        assert.ok(transform(`# T\n\n${portable}`).endsWith(portable));
      });

      it('accepts a split <style> with portable URLs, and url() text after its closing tag, leaving the source byte-identical', () => {
        const body = [
          'text <style>p{background:url(https://example.org/a.png)}</style> and url(img.png) as plain text',
          '',
          '<style/>',
          '',
          'p{background:url(data:image/png;base64,AA)}',
          '',
          '</style>',
          '',
          'url(other.png) outside any style',
          '',
        ].join('\n');
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      // Each unclosed <style> reads on to the next `</style`. A browser reads a later `<style>` before that end tag as CSS
      // of the first, so the first reads the CSS once; reading it again for every later one is quadratic.
      it('reads the CSS after many unclosed <style> nodes in linear time', () => {
        const body = 'x <style> y\n\n'.repeat(5_000);
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
        assert.throws(() => transform(`# T\n\n${body}p{background:url(MARKER.png)}\n`), rejectedAs('style URL', 'MARKER', RELATIVE));
        assertLinear((size) => {
          const markdown = `# T\n\n${'x <style> y\n\n'.repeat(size)}`;
          return () => transform(markdown);
        }, 5_000, 'unclosed style nodes');
      });

      it('reads on from the first unclosed <style> past later ones, and from an unclosed <style> after an end tag', () => {
        for (const html of [
          'a <style> b\n\nc <style> d\n\np{background:url(MARKER.png)}',
          'a <style> b </style> c <style> d\n\np{background:url(MARKER.png)}',
          'a <style> b </style> c\n\n<style/>\n\np{background:url(MARKER.png)}\n\n</style>',
        ]) {
          assert.throws(() => transform(`# T\n\n${html}\n`), rejectedAs('style URL', 'MARKER', RELATIVE), html);
        }
      });

      // The page drops the H1, so an unclosed <style> in it must not change what the body's <style> reads: the H1's HTML
      // is still checked, reading on only to the end of the H1, and the body reads on in the source without the H1.
      it('keeps the body verdict on an unclosed <style> the same whether or not the H1 has an unclosed <style>', () => {
        const rejected = 'x <style> y\n\np{background:url(MARKER.png)}\n';
        const accepted = 'url(other.png) outside any style\n';
        for (const h1 of ['# T\n\n', '# T <style> /*\n\n', '# T <style>\n\n']) {
          assert.throws(() => transform(`${h1}${rejected}`), rejectedAs('style URL', 'MARKER', RELATIVE), h1);
          assert.ok(transform(`${h1}${accepted}`).endsWith(accepted), h1);
        }
        // The body reads on past the dropped H1, which the published page does not have, and not up to an end tag in it.
        const around = 'x <style> y\n\n# T </style>\n\np{background:url(MARKER.png)}\n';
        assert.throws(() => transform(around), rejectedAs('style URL', 'MARKER', RELATIVE));
        // The H1's own CSS is still checked.
        assert.throws(() => transform('# T <style>p{background:url(MARKER.png)}\n\nBody\n'), rejectedAs('style URL', 'MARKER', RELATIVE));
      });

      it('accepts attribute-like text that is not an attribute', () => {
        const body = '<pre>example href="manual.md"</pre>\n\nInline <code>src=x.png</code> too.\n';
        assert.ok(transform(`# T\n\n${body}`).endsWith(body));
      });

      // The URL rules above judge the attributes known to hold a URL. A URL also loads from an attribute they do not
      // know, or from inside a data: URL, so every attribute value is scanned for userinfo as text, failing closed, with
      // each CSS url and string in it and each data: payload decoded. The reason is fixed and never quotes the value.
      describe('every attribute is scanned for userinfo, failing closed', () => {
        const URL = 'https://MARKER:pw@example.org/a.png';
        const b64 = (text) => Buffer.from(text, 'latin1').toString('base64');
        const refusedAs = (attribute, reason) => (error) => {
          assert.equal(error.message, `docs/adr/adr-1.md: raw HTML ${attribute} attribute ${reason}`);
          return true;
        };
        const HAS = 'has userinfo';
        const DATA = 'has a data: URL with userinfo';
        const BOUND = 'has a data: URL that decodes past the scan bounds (1 MiB decoded, 4 levels of nesting), so it is refused unscanned';
        // A data: URL `levels` deep, each level an HTML page whose iframe loads the next, the last an image of `src`.
        const nested = (levels, src) =>
          levels === 1 ? `data:text/html;base64,${b64(`<img src='${src}'>`)}` : `data:text/html;base64,${b64(`<iframe src="${nested(levels - 1, src)}"></iframe>`)}`;
        // `//MARKER@example.org/` in base64, split by a space at a 4-character boundary: one payload to a base64 decoder.
        const SPLIT_B64 = b64('//MARKER@example.org/').replace(/^(.{8})/, '$1 ');

        for (const [channel, html, attribute, reason] of [
          ['iframe srcdoc', `<iframe srcdoc="<img src='${URL}'>"></iframe>`, 'srcdoc', HAS],
          ['iframe srcdoc, entity-encoded', '<iframe srcdoc="&lt;img src=&apos;//MARKER&#64;example.org/a.png&apos;&gt;"></iframe>', 'srcdoc', HAS],
          // The srcdoc document's own character references are decoded when it is read as HTML.
          ['iframe srcdoc, references in the document', '<iframe srcdoc="&lt;img src=&apos;https:&amp;#47;&amp;#47;MARKER&amp;#64;example.org/a.png&apos;&gt;"></iframe>', 'srcdoc', HAS],
          ['object data data:text/html, a reference in the payload', '<object data="data:text/html,<img src=\'https://MARKER&amp;#64;example.org/a.png\'>"></object>', 'data', DATA],
          ['img src data: in a declared UTF-16 charset', `<img src="data:text/plain;charset=utf-16le;base64,${Buffer.from(URL, 'utf16le').toString('base64')}">`, 'src', DATA],
          ['link href data:text/css with @import', `<link rel="stylesheet" href="data:text/css,@import '${URL}';">`, 'href', HAS],
          // The CSS escape is read in the data: URL's payload, which is scanned a level down, plain as it is.
          ['link href data:text/css with @import, CSS-escaped', "<link rel=\"stylesheet\" href=\"data:text/css,@import 'https://MARKER\\40 example.org/x.css';\">", 'href', DATA],
          ['link href data:text/css with @import, percent-encoded', '<link rel="stylesheet" href="data:text/css,@import%20\'https://MARKER%3Apw%40example.org/x.css\';">', 'href', DATA],
          ['object data data:text/html', `<object data="data:text/html,<img src='${URL}'>"></object>`, 'data', HAS],
          ['object data data:text/html, base64', `<object data="data:text/html;base64,${b64(`<img src='${URL}'>`)}"></object>`, 'data', DATA],
          ['svg fill', `<svg><rect fill="url(${URL}#p)"/></svg>`, 'fill', HAS],
          ['svg fill, CSS-escaped', '<svg><rect fill="url(https://MARKER\\40 example.org/p.svg#p)"/></svg>', 'fill', HAS],
          ['svg mask', `<svg><rect mask="url(${URL}#m)"/></svg>`, 'mask', HAS],
          ['svg filter', `<svg><rect filter="url(${URL}#f)"/></svg>`, 'filter', HAS],
          ['svg clip-path', `<svg><rect clip-path="url(${URL}#c)"/></svg>`, 'clip-path', HAS],
          ['svg marker-start', `<svg><path marker-start="url(${URL}#m)"/></svg>`, 'marker-start', HAS],
          ['svg marker-mid', `<svg><path marker-mid="url(${URL}#m)"/></svg>`, 'marker-mid', HAS],
          ['svg marker-end', `<svg><path marker-end="url(${URL}#m)"/></svg>`, 'marker-end', HAS],
          ['svg cursor', `<svg><rect cursor="url(${URL}), auto"/></svg>`, 'cursor', HAS],
          ['html manifest', `<html manifest="${URL}"></html>`, 'manifest', HAS],
          ['body background, which only the document parse sees', `<body background="${URL}">`, 'background', HAS],
          ['an unknown attribute', `<div data-src="${URL}">x</div>`, 'data-src', HAS],
          // The parser's raw attributes are scanned, not hast's properties: hast splits a list attribute into tokens,
          // and maps `arialabel` and `aria-label` (in any case) to one property, keeping only the last.
          ['a class list', '<p class="a //MARKER@example.org b">x</p>', 'class', HAS],
          ['a class list holding a base64 payload across its tokens', `<p class="a data:;base64,${SPLIT_B64} b">x</p>`, 'class', DATA],
          ['an attribute hast drops for a later one it names alike', `<p ARIALABEL="${URL}" aria-label="clean">x</p>`, 'arialabel', HAS],
          ['an attribute of a <body> tag, which hast drops', `<body arialabel="${URL}" aria-label="clean">`, 'arialabel', HAS],
          ['a template', `<template><p title="${URL}">x</p></template>`, 'title', HAS],
          ['a data: URL nested in a data: URL', `<object data="${nested(2, URL)}"></object>`, 'data', DATA],
          ['a data: URL nested 4 deep', `<object data="${nested(4, URL)}"></object>`, 'data', DATA],
          ['a data: URL nested 5 deep, clean', `<object data="${nested(5, 'https://example.org/a.png')}"></object>`, 'data', BOUND],
          ['a data: URL over 1 MiB decoded, clean', `<img src="data:text/plain;base64,${'QUFB'.repeat(350_000)}">`, 'src', BOUND],
        ]) {
          it(`refuses userinfo in ${channel}, by attribute and a fixed reason`, () => {
            assert.throws(() => transform(`# T\n\n${html}\n`), refusedAs(attribute, reason));
          });
        }

        // Expressive Code's copy button stores a code block in `data-code`, its lines joined by U+007F (DEL), and only check-build
        // reads that split (the button exists only in built pages). Raw HTML in a Markdown source never holds Expressive
        // Code's output, so a hand-written `data-code` is any other attribute: not split, a DEL no boundary.
        describe('a hand-written data-code attribute, its lines joined by DEL', () => {
          const DEL = '\u007F';
          const codeBlock = (...lines) => `<div data-code="${lines.join(DEL).replaceAll('"', '&quot;')}">x</div>`;
          const SNIPPET = ['$body = @"', '{"system":"http://loinc.org","code":"1234-5"}', '"@', 'Invoke-RestMethod -Body $body'];
          // The shape of Expressive Code's copy button in dist/ (see check-build.test.mjs), written by hand.
          const copyButton = (...lines) =>
            `<div class="expressive-code"><figure class="frame"><div class="copy"><button data-code="${lines.join(DEL).replaceAll('"', '&quot;')}">c</button></div></figure></div>`;

          it('reads it as one value: a URL on one line and a `"@` on a later one is refused, in any markup', () => {
            assert.throws(() => transform(`# T\n\n${codeBlock(...SNIPPET)}\n`), refusedAs('data-code', HAS));
            assert.throws(() => transform(`# T\n\n${codeBlock('x http://x', '"@')}\n`), refusedAs('data-code', HAS));
            assert.throws(() => transform(`# T\n\n${copyButton(...SNIPPET)}\n`), refusedAs('data-code', HAS));
          });

          it('accepts a data-code with no URL before an @, leaving the HTML byte-identical', () => {
            const body = `${codeBlock('$body = @"', '{"code":"1234-5"}', '"@', 'see https://example.org/a@b')}\n`;
            assert.ok(transform(`# T\n\n${body}`).endsWith(body));
          });

          it('still refuses real userinfo on a single code line, alone or among DEL-joined lines', () => {
            assert.throws(() => transform(`# T\n\n${codeBlock('curl https://user:pw@host/')}\n`), refusedAs('data-code', HAS));
            const among = codeBlock(...SNIPPET.slice(0, 2), 'curl https://user:pw@host/', ...SNIPPET.slice(2));
            assert.throws(() => transform(`# T\n\n${among}\n`), refusedAs('data-code', HAS));
          });

          // A DEL or C0 control is no boundary of an authority: a browser percent-encodes it into userinfo, so the URL is
          // refused wherever it sits in a larger value of any attribute.
          it('refuses a DEL or a C0 control inside the userinfo of a URL, alone or embedded in a larger value', () => {
            for (const control of ['\u007F', '\u0001', '\u001F']) {
              assert.throws(() => transform(`# T\n\n<div data-src="https://u${control}:p@host/">x</div>\n`), refusedAs('data-src', HAS), JSON.stringify(control));
              assert.throws(() => transform(`# T\n\n<p title="x https://u${control}:p@host/">x</p>\n`), refusedAs('title', HAS), JSON.stringify(control));
            }
          });
        });

        it('scans a 200k adversarial attribute value in linear time', () => {
          const piece = "//a/ https:x/ http:/y ///z data:;base64,QQ== data:,%41 url(c\\41) 'd' \\\\e ";
          const attribute = (size) => piece.repeat(Math.ceil(size / piece.length)).slice(0, size);
          const body = `<p title="${attribute(200_000)}">x</p>\n`;
          assert.ok(transform(`# T\n\n${body}`).endsWith(body));
          assert.throws(() => transform(`# T\n\n<p title="${attribute(200_000)}//MARKER@example.org/">x</p>\n`), refusedAs('title', HAS));
          assertLinear((size) => {
            const markdown = `# T\n\n<p title="${attribute(size)}">x</p>\n`;
            return () => transform(markdown);
          }, 200_000, 'Markdown attribute scan');
        });

        it('accepts a clean page, an @ that is not in an authority, and clean data: URLs, leaving the HTML byte-identical', () => {
          const body = [
            '<p alt="Contact a@b" title="see https://example.org/a@b">x</p> <a href="mailto:a@b">m</a>',
            `<object data="${nested(4, 'https://example.org/a.png')}"></object>`,
            '<img src="data:image/svg+xml,%3Csvg xmlns=\'http://www.w3.org/2000/svg\'%3E%3C/svg%3E" alt="">',
            '<svg><rect fill="url(#p)" clip-path="url(https://example.org/c.svg#c)"/></svg>',
            '',
          ].join('\n');
          assert.ok(transform(`# T\n\n${body}`).endsWith(body));
        });
      });
    });

    it('takes the title from the first top-level H1, not one inside a blockquote or HTML block', () => {
      const out = transform('> # Quoted\n\n<div>\n# In html\n</div>\n\n# Real\n\n[a](adr-2.md)\n');
      assert.match(out, /title: "Real"/);
      assert.ok(out.includes('> # Quoted\n\n<div>\n# In html\n</div>\n\n\n[a](/ignixa-openehr/adr/adr-2/)\n'), out);
    });

    it('takes the title from a column-zero H1, not an earlier indented one, and keeps the indented heading', () => {
      const out = transform('   # Indented\n\n# Real\n\nText\n');
      assert.match(out, /title: "Real"/);
      assert.ok(out.endsWith('---\n\n   # Indented\n\n\nText\n'), out);
      assert.throws(() => transform('  # Only indented\n'), /docs\/adr\/adr-1\.md: no H1/);
    });
  });

  it('throws when a relative link escapes the repository', () => {
    assert.throws(() => transform('# T\n\n[x](../../../outside.md)\n'), /docs\/adr\/adr-1\.md.*outside/s);
  });

  // The build log is public: a destination's path, query or fragment can hold a token, so a link failure names only the
  // file, the node's line:column, its kind and a fixed reason. Nothing derived from the destination is printed, not
  // even the repository path it resolves to.
  describe('link failures never echo the destination or anything derived from it', () => {
    const MARKED = 'MARKERPATH.md?q=MARKERQ#MARKERF';
    const redacted = (expected) => (error) =>
      error.message === expected && !/MARKERPATH|MARKERQ|MARKERF/.test(error.message);
    const MISSING = 'target does not exist in the repository (git does not track it); fix the path';

    it('reports a missing link target by position and kind only', () => {
      assert.throws(() => transformIn([], `# T\n\nSee [x](docs/${MARKED}).\n`), redacted(`docs/guides/g.md:3:5: link ${MISSING}`));
    });

    it('reports a missing image or definition target by position and kind only', () => {
      assert.throws(() => transformIn([], `# T\n\n![i](${MARKED})\n`), redacted(`docs/guides/g.md:3:1: image ${MISSING}`));
      assert.throws(() => transformIn([], `# T\n\n[r]\n\n[r]: ../../${MARKED}\n`), redacted(`docs/guides/g.md:5:1: definition ${MISSING}`));
    });

    it('reports a target outside the repository by position and kind only', () => {
      assert.throws(
        () => transformIn([], `# T\n\n[x](../../../../${MARKED})\n`),
        redacted('docs/guides/g.md:3:1: link target points outside the repository'),
      );
    });

    it('reports a file written with a trailing slash by position and kind only', () => {
      assert.throws(
        () => transformIn(['docs/guides/MARKERPATH.md'], '# T\n\n[x](MARKERPATH.md/?q=MARKERQ#MARKERF)\n'),
        redacted('docs/guides/g.md:3:1: link target ends with a trailing slash, but it is a file, not a directory; remove the trailing slash'),
      );
    });

    it('reports an image of a directory by position and kind only', () => {
      assert.throws(
        () => transformIn([], '# T\n\n![d](MARKERPATH?q=MARKERQ#MARKERF)\n', 'docs/guides/g.md', ['docs/guides/MARKERPATH']),
        redacted('docs/guides/g.md:3:1: image target is a directory, not an image file; fix the path'),
      );
    });

    it('reports an invalid percent-escape by position and kind only', () => {
      assert.throws(
        () => transformIn([], '# T\n\n[x](MARKERPATH%zz.md?q=MARKERQ#MARKERF)\n'),
        redacted('docs/guides/g.md:3:1: link target has an invalid percent-escape in its path'),
      );
    });

    it('reports a path percent-encoding cannot write (a lone surrogate) by position and kind only', () => {
      assert.throws(
        () => transform('# T\n\n[x](MARKERPATH\uD800.md?q=MARKERQ#MARKERF)\n'),
        redacted('docs/adr/adr-1.md:3:1: link target has a lone surrogate in its path, which cannot be percent-encoded; fix the path'),
      );
    });
  });

  // A library's own message can quote its input, so a parser failure is reported by location and a fixed reason only.
  // Deep enough nesting makes the HTML parser throw. (The Markdown parser is iterative: no input found makes it throw.)
  describe('parser failures never echo the parser message', () => {
    const redacted = (expected) => (error) => error.message === expected && !/MARKER|call stack/.test(error.message);

    it('reports raw HTML the parser fails on by position and a fixed reason', () => {
      assert.throws(
        () => transform(`# T\n\n${'<div>'.repeat(10000)}MARKER\n`),
        redacted('docs/adr/adr-1.md:3:1: the HTML parser failed on this raw HTML (its message is not shown, as it can quote the source)'),
      );
    });
  });

  // An external Markdown URL is copied as written, and a browser drops a tab or line feed in it and percent-encodes a
  // C1 control (U+0085 NEL, which JS `\s` misses but Python counts as whitespace), so the link is not the URL written.
  describe('external Markdown URLs with a control character fail, by position and kind only', () => {
    const CONTROL = 'target is an `http:`, `https:` or protocol-relative (`//`) URL with a control character (such as U+0085 NEL), which a browser drops or percent-encodes, so the link is not the URL as written; remove it';
    const redacted = (expected) => (error) => error.message === expected && !/MARKER|example\.org/.test(error.message);

    for (const [label, markdown, where] of [
      ['a link', '[x](https://example.org/MARKER\x85)', '3:1: link'],
      ['a link with a C1 control in its fragment', 'See [x](HTTP://example.org/MARKER#\x9f)', '3:5: link'],
      ['an autolink', '<https://example.org/MARKER\x85>', '3:1: link'],
      ['a protocol-relative image', '![i](//example.org/MARKER\x80.png)', '3:1: image'],
      ['a definition with a tab', '[r]\n\n[r]: <https://exam\tple.org/MARKER>', '5:1: definition'],
    ]) {
      it(`rejects ${label}`, () => {
        assert.throws(() => transformIn([], `# T\n\n${markdown}\n`), redacted(`docs/guides/g.md:${where} ${CONTROL}`));
      });
    }

    it('accepts the same URLs percent-encoded, unchanged', () => {
      const body = '[x](https://example.org/a%C2%85b) ![i](//example.org/%09.png)\n';
      assert.ok(transformIn([], `# T\n\n${body}`).endsWith(body));
    });
  });

  // Raw HTML already refuses a URL with userinfo: docs have no reason to embed credentials, and such a URL is
  // phishing-shaped. A Markdown link is copied as written too, so it gets the same rule, by position and kind only.
  describe('external Markdown URLs with userinfo fail, by position and kind only', () => {
    const USERINFO = 'target is a URL with userinfo (`@` before the host); docs must not embed credentials, so remove the userinfo';
    const redacted = (expected) => (error) => error.message === expected && !/MARKER|example\.org/.test(error.message);

    for (const [label, markdown, where] of [
      ['a link with a user and password', 'See [x](https://MARKERUSER:MARKERPW@example.org/MARKER?q=MARKER#MARKER)', '3:5: link'],
      ['a link with an empty userinfo', '[x](https://@example.org/MARKER)', '3:1: link'],
      ['a link with an @ in the userinfo', '[x](HTTP://MARKER@b@example.org/)', '3:1: link'],
      ['a protocol-relative link', '[x](//MARKERUSER@example.org/MARKER)', '3:1: link'],
      ['an autolink', '<https://MARKERUSER:MARKERPW@example.org/>', '3:1: link'],
      ['an image', '![i](https://MARKERUSER@example.org/i.png)', '3:1: image'],
      ['a definition', '[r]\n\n[r]: <https://MARKERUSER@example.org/a b> "t"', '5:1: definition'],
      // The URL parser skips any run of `/` and `\` after an http(s) scheme, none included, and reads a reference that
      // starts with two of them as scheme-relative (https here), so each of these has userinfo in a browser.
      ['a link with three slashes', '[x](https:///MARKERUSER@example.org/MARKER)', '3:1: link'],
      ['a link with a backslash', '[x](https:\\\\MARKERUSER@example.org/MARKER)', '3:1: link'],
      ['a link with no slash', '[x](https:MARKERUSER:MARKERPW@example.org/)', '3:1: link'],
      ['a link with mixed slashes and an empty userinfo', '[x](HTTP:/\\\\@example.org/MARKER)', '3:1: link'],
      ['an autolink with three slashes', '<https:///MARKERUSER@example.org/>', '3:1: link'],
      ['a scheme-relative link with three slashes', '[x](///MARKERUSER@example.org/MARKER)', '3:1: link'],
      ['a scheme-relative image with a backslash', '![i](/\\MARKERUSER@example.org/i.png)', '3:1: image'],
      // Markdown turns `\\` into one backslash, so four in the source make a destination that starts with two: a
      // browser reads that as scheme-relative, so it has userinfo too, though it is not written as a URL.
      ['a destination starting with two backslashes', '[x](\\\\\\\\MARKERUSER@example.org/MARKER)', '3:1: link'],
    ]) {
      it(`rejects ${label}`, () => {
        assert.throws(() => transformIn([], `# T\n\n${markdown}\n`), redacted(`docs/guides/g.md:${where} ${USERINFO}`));
      });
    }

    it('rejects a destination starting with two backslashes and userinfo even when a tracked file has that name', () => {
      assert.throws(
        () => transformIn(['docs/guides/\\\\MARKERUSER@example.org/MARKER'], '# T\n\n[x](\\\\\\\\MARKERUSER@example.org/MARKER)\n'),
        redacted(`docs/guides/g.md:3:1: link ${USERINFO}`),
      );
    });

    // Two backslashes and no userinfo name no credentials, and nothing marks the destination as external, so it stays
    // what it was: a repository-relative path, which fails as a missing file if git does not track it, and is rewritten
    // to its blob URL if git does.
    it('keeps treating a destination of two backslashes and a host, without userinfo, as a repository-relative path', () => {
      assert.throws(() => transformIn([], '# T\n\n[x](\\\\\\\\host/x)\n'), (error) => error.message.startsWith('docs/guides/g.md:3:1: link target does not exist in the repository'));
      assert.ok(transformIn(['docs/guides/\\\\host/x'], '# T\n\n[x](\\\\\\\\host/x)\n').includes(`[x](${REPO}/blob/main/docs/guides/%5C%5Chost/x)`));
    });

    it('leaves a normal relative destination alone', () => {
      assert.ok(transformIn(['docs/guides/a.md'], '# T\n\n[x](a.md)\n').includes(`[x](${REPO}/blob/main/docs/guides/a.md)`));
    });
    it('accepts an @ after the host, a mailto: link and an email autolink, unchanged', () => {
      const body = '[x](https://example.org/@user?by=a@b#c@d) [m](mailto:a@b.c) <a@b.c> [y](//example.org/@x)\n';
      assert.ok(transformIn([], `# T\n\n${body}`).endsWith(body));
    });

    it('accepts an @ after a host written with extra slashes or a backslash, unchanged', () => {
      const body = '[x](https:///example.org/@x) [y](https:\\\\example.org\\\\@x)\n';
      assert.ok(transformIn([], `# T\n\n${body}`).endsWith(body));
    });
  });

  describe('targets that are not synced docs must exist', () => {
    // `where` is the source file, the node's line:column and its kind; the target itself is never named.
    const missing = (where) => (error) => error.message.startsWith(`${where} target does not exist in the repository`);

    it('throws naming the source position for a link to a missing file', () => {
      assert.throws(() => transformIn([], '# T\n\n[m](fhir-connect-feature-matix.md)\n'), missing('docs/guides/g.md:3:1: link'));
    });

    it('throws naming the source position for a missing image', () => {
      assert.throws(() => transformIn([], '# T\n\n![i](missing.png)\n'), missing('docs/guides/g.md:3:1: image'));
    });

    it('throws for a reference definition to a missing file, used by a link or an image', () => {
      assert.throws(() => transformIn([], '# T\n\n[r]\n\n[r]: ../../src/Nope.cs\n'), missing('docs/guides/g.md:5:1: definition'));
      assert.throws(() => transformIn([], '# T\n\n![r]\n\n[r]: gone.png\n'), missing('docs/guides/g.md:5:1: definition'));
    });

    it('still rewrites links and images whose decoded target exists', () => {
      const out = transformIn(['src/Core/Foo.cs', 'docs/guides/my pic.png'], '# T\n\n[s](../../src/Core/Foo.cs#L3) ![p](my%20pic.png)\n');
      assert.ok(out.includes(`[s](${REPO}/blob/main/src/Core/Foo.cs#L3) ![p](https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/guides/my%20pic.png)`), out);
    });

    it('does not ask about synced docs or absolute destinations', () => {
      const out = transformIn([], '# T\n\n[a](../adr/adr-2.md) [b](https://example.com/x.md)\n');
      assert.ok(out.includes('[a](/ignixa-openehr/adr/adr-2/) [b](https://example.com/x.md)'), out);
    });
  });

  describe('directory targets', () => {
    const dirs = ['src', 'src/Core', '.'];
    const isDirectoryError = (where) => (error) => error.message.startsWith(`${where} target is a directory, not an image file`);

    it('rewrites a link to a directory to a GitHub tree URL, keeping a trailing slash, anchor or query out of the path', () => {
      const out = transformIn([], '# T\n\n[a](../../src/Core) [b](../../src/Core/#readme) [c](<../../src/>)\n', 'docs/guides/g.md', dirs);
      assert.ok(out.includes(`[a](${REPO}/tree/main/src/Core) [b](${REPO}/tree/main/src/Core#readme) [c](${REPO}/tree/main/src)`), out);
    });

    it('rewrites a link to the repository root to the tree URL of the default branch', () => {
      const out = transformIn([], '# T\n\n[root](../../) [r2](../..#readme)\n', 'docs/guides/g.md', dirs);
      assert.ok(out.includes(`[root](${REPO}/tree/main) [r2](${REPO}/tree/main#readme)`), out);
    });

    it('rewrites a reference definition used only by links to the tree URL', () => {
      const out = transformIn([], '# T\n\n[core] and [c][core]\n\n[core]: ../../src/Core\n', 'docs/guides/g.md', dirs);
      assert.ok(out.endsWith(`[core]: ${REPO}/tree/main/src/Core\n`), out);
    });

    it('fails naming the source position for an image of a directory', () => {
      assert.throws(() => transformIn([], '# T\n\n![d](../../src/Core)\n', 'docs/guides/g.md', dirs), isDirectoryError('docs/guides/g.md:3:1: image'));
    });

    it('fails for a reference definition used by an image, alone or shared with a link', () => {
      const where = 'docs/guides/g.md:5:1: definition';
      assert.throws(() => transformIn([], '# T\n\n![d][core]\n\n[core]: ../../src\n', 'docs/guides/g.md', dirs), isDirectoryError(where));
      assert.throws(() => transformIn([], '# T\n\n![d][core] [core]\n\n[core]: ../../src\n', 'docs/guides/g.md', dirs), isDirectoryError(where));
    });

    // A trailing slash says "directory"; GitHub and the site would 404 on a file or page written as `file/`.
    const notADirectory = (where) => (error) => error.message.startsWith(`${where} target ends with a trailing slash, but it is a file, not a directory`);

    for (const [label, markdown, where] of [
      ['a link to a tracked file', '[x](../../src/x.cs/)', '3:1: link'],
      ['a link to a tracked file, with an anchor', '[x](../../src/x.cs/#L3)', '3:1: link'],
      ['an image of a tracked file', '![x](../../src/p.png/)', '3:1: image'],
      ['a reference definition to a tracked file', '[x]\n\n[x]: ../../src/x.cs/', '5:1: definition'],
      ['a link to a synced doc', '[x](../adr/adr-2.md/)', '3:1: link'],
      ['a link to a synced doc, with an anchor', '[x](../adr/adr-2.md/#a)', '3:1: link'],
      ['an image of a synced doc', '![x](../adr/adr-2.md/)', '3:1: image'],
    ]) {
      it(`fails for ${label} written with a trailing slash`, () => {
        const existing = ['src/x.cs', 'src/p.png', 'docs/adr/adr-2.md'];
        assert.throws(() => transformIn(existing, `# T\n\n${markdown}\n`, 'docs/guides/g.md', dirs), notADirectory(`docs/guides/g.md:${where}`));
      });
    }

    it('still fails a slash-terminated target that does not exist as missing', () => {
      assert.throws(
        () => transformIn([], '# T\n\n[x](../../src/nope/)\n', 'docs/guides/g.md', dirs),
        (error) => error.message.startsWith('docs/guides/g.md:3:1: link target does not exist in the repository'),
      );
    });
  });

  it('keeps a link whose path has balanced parentheses in one piece and encodes the parentheses', () => {
    const out = transform('# T\n\n[a](../../src/Foo(Bar).cs) after\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/src/Foo%28Bar%29\\.cs\\) after`));
  });

  it('supports balanced parentheses followed by an anchor and a title', () => {
    const out = transform('# T\n\n[a](../../src/Foo(Bar).cs#L3 "the title")\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/src/Foo%28Bar%29\\.cs#L3 "the title"\\)`));
  });

  it('supports angle-bracket destinations with spaces and encodes the spaces once', () => {
    const out = transform('# T\n\n[a](<../../docs/my file.md>) and [b](<adr-2.md> "T2")\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/docs/my%20file\\.md\\)`));
    assert.match(out, /\[b\]\(\/ignixa-openehr\/adr\/adr-2\/ "T2"\)/);
  });

  it('percent-decodes the path before resolving and does not double-encode', () => {
    const out = transform('# T\n\n[a](../../docs/my%20file.md#frag)\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/docs/my%20file\\.md#frag\\)`));
    assert.ok(!out.includes('%2520'));
  });

  it('percent-decodes a path to a synced file before matching it', () => {
    const out = transformMarkdown('# T\n\n[a](a%2Db.md)\n', {
      repoRelativePath: 'docs/adr/adr-1.md',
      routes: new Map([['docs/adr/a-b.md', routeFor('docs/adr/a-b.md')]]),
    });
    assert.match(out, /\[a\]\(\/ignixa-openehr\/adr\/a-b\/\)/);
  });

  it('links a synced file to the route it was given, which need not follow its path', () => {
    const routes = new Map([...synced, ['src/Core/X.Y/README.md', '/ignixa-openehr/reference/xy/']]);
    const out = transformMarkdown('# T\n\n[x](../../src/Core/X.Y/README.md#usage) ![x](../../src/Core/X.Y/README.md)\n', {
      repoRelativePath: 'docs/adr/adr-1.md',
      routes,
      exists: () => true,
      isDirectory: () => false,
    });
    assert.ok(out.includes('[x](/ignixa-openehr/reference/xy/#usage) ![x](https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/src/Core/X.Y/README.md)'), out);
  });

  it('keeps an encoded reserved character such as %23 encoded exactly once', () => {
    const out = transform('# T\n\n[a](../../docs/a%23b%25c.md)\n');
    assert.match(out, new RegExp(`\\[a\\]\\(${REPO}/blob/main/docs/a%23b%25c\\.md\\)`));
  });

  it('leaves an absolute destination written in angle brackets exactly as written', () => {
    const out = transform('# T\n\n[a](<https://example.com/a b>)\n');
    assert.match(out, /\[a\]\(<https:\/\/example\.com\/a b>\)/);
  });
});

describe('buildAdrIndex', () => {
  it('lists every ADR sorted by file name with title and site route', () => {
    const out = buildAdrIndex([
      { repoRelativePath: 'docs/adr/b.md', title: 'Second' },
      { repoRelativePath: 'docs/adr/a.md', title: 'First "one"' },
    ]);
    assert.match(out, /^---\ntitle: "Architecture Decision Records"\n/);
    const first = out.indexOf('[First "one"](/ignixa-openehr/adr/a/)');
    const second = out.indexOf('[Second](/ignixa-openehr/adr/b/)');
    assert.ok(first > 0 && second > first);
  });

  it('has no edit link, because the page is generated into a gitignored folder', () => {
    assert.match(buildAdrIndex([]), /^---\n(?:.*\n)*?editUrl: false\n(?:.*\n)*?---\n/);
  });

  it('escapes Markdown in a title so the link text reads back as the same plain text, with no HTML', () => {
    const title = 'Use [x] * 2 _y_ <b>z</b> `c` \\ &amp; ~~s~~';
    const out = buildAdrIndex([{ repoRelativePath: 'docs/adr/a.md', title }]);
    assert.ok(out.includes('- [Use \\[x\\] \\* 2 \\_y\\_ \\<b\\>z\\</b\\> \\`c\\` \\\\ \\&amp; \\~\\~s\\~\\~](/ignixa-openehr/adr/a/)\n'), out);
    const [link] = parsedNodes(out, 'link');
    assert.deepEqual(link.children.map((child) => [child.type, child.value]), [['text', title]]);
    assert.deepEqual(parsedNodes(out, 'html'), []);
  });
});

describe('syncDocs', () => {
  /**
   * A temporary git repository with two ADRs, a guide, the roadmap page and every listed project README: the files
   * are written, then `git add`ed, so every one of them is tracked.
   */
  const fixture = async () => {
    const repoRoot = await mkdtemp(path.join(tmpdir(), 'sync-docs-'));
    await write(repoRoot, 'docs/adr/b.md', '# Second\n\n[a](a.md)\n');
    await write(repoRoot, 'docs/adr/a.md', '# First\n\nbody\n');
    await write(repoRoot, 'docs/guides/.gitkeep', '');
    await write(repoRoot, 'docs/guides/sub/g.md', '# Guide\n\n[adr](../../adr/a.md) [src](../../../src/x.cs)\n');
    await write(repoRoot, 'docs/roadmap/v0.1-follow-ups.md', '# Follow-ups\n\nbody\n');
    await write(repoRoot, 'src/x.cs', '');
    for (const { source } of REFERENCE_READMES) {
      await write(repoRoot, source, `# ${path.posix.basename(path.posix.dirname(source))}\n\nAbout it.\n`);
    }
    git(repoRoot, 'init', '-q');
    git(repoRoot, 'add', '-A');
    return repoRoot;
  };

  it('mirrors docs/adr and docs/guides, generates the index and clears stale output', async () => {
    const repoRoot = await fixture();
    const siteRoot = path.join(repoRoot, 'docs', 'site');
    await write(siteRoot, 'src/content/docs/adr/stale.md', 'stale');
    try {
      const result = await syncDocs({ repoRoot, siteRoot });
      const out = path.join(siteRoot, 'src', 'content', 'docs');

      assert.deepEqual((await readdir(path.join(out, 'adr'))).sort(), ['a.md', 'b.md', 'index.md']);
      assert.deepEqual(await readdir(path.join(out, 'guides', 'sub')), ['g.md']);
      assert.deepEqual(await readdir(path.join(out, 'guides')), ['sub']);

      assert.match(await readFile(path.join(out, 'adr', 'b.md'), 'utf8'), /\[a\]\(\/ignixa-openehr\/adr\/a\/\)/);
      const guide = await readFile(path.join(out, 'guides', 'sub', 'g.md'), 'utf8');
      assert.match(guide, /\[adr\]\(\/ignixa-openehr\/adr\/a\/\)/);
      assert.match(guide, new RegExp(`\\[src\\]\\(${REPO}/blob/main/src/x\\.cs\\)`));
      const index = await readFile(path.join(out, 'adr', 'index.md'), 'utf8');
      assert.match(index, /\[First\]\(\/ignixa-openehr\/adr\/a\/\)/);
      assert.ok(!index.includes('Guide'));
      assert.equal(result.length, 4 + REFERENCE_READMES.length);
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('labels the ADR and reference indexes with the plain, escaped heading text, keeping no raw HTML', async () => {
    const repoRoot = await fixture();
    const siteRoot = path.join(repoRoot, 'docs', 'site');
    const RM = 'src/Core/Ignixa.OpenEhr.Rm/README.md';
    await writeTracked(repoRoot, 'docs/adr/a.md', '# ADR <code>x</code> [1] * 2 <img src="https://e.com/adr.png">\n\nbody\n');
    await writeTracked(repoRoot, RM, '# Rm <img src="//cdn.e.com/readme.png"> <b>[core]</b>\n\nAbout it.\n');
    try {
      await syncDocs({ repoRoot, siteRoot });
      const out = path.join(siteRoot, 'src', 'content', 'docs');
      for (const [index, label, plain] of [
        ['adr/index.md', 'ADR x \\[1\\] \\* 2', 'ADR x [1] * 2'],
        ['reference/index.md', 'Rm \\[core\\]', 'Rm [core]'],
      ]) {
        const page = await readFile(path.join(out, index), 'utf8');
        assert.ok(page.includes(`- [${label}](`), page);
        assert.ok(!/<(?:img|code|b)\b/.test(page), page);
        assert.ok(parsedNodes(page, 'link').some((link) => link.children.length === 1 && link.children[0].value === plain), page);
      }
      assert.match(await readFile(path.join(out, 'adr', 'a.md'), 'utf8'), /^---\ntitle: "ADR x \[1\] \* 2"\n/);
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('does not publish a markdown file under docs/guides that git does not track, and fails a link to one', async () => {
    const repoRoot = await fixture();
    const siteRoot = path.join(repoRoot, 'docs', 'site');
    await write(repoRoot, 'docs/guides/local.md', '# Local draft\n');
    try {
      const result = await syncDocs({ repoRoot, siteRoot });
      assert.ok(!result.some((s) => s.repoRelativePath === 'docs/guides/local.md'));
      assert.deepEqual(await readdir(path.join(siteRoot, 'src', 'content', 'docs', 'guides')), ['sub']);

      await writeTracked(repoRoot, 'docs/guides/to-local.md', '# To local\n\n[l](local.md)\n');
      await assert.rejects(
        syncDocs({ repoRoot, siteRoot }),
        (error) => error.message.startsWith('docs/guides/to-local.md:3:1: link target does not exist in the repository'),
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  describe('roadmap page', () => {
    const ROADMAP = 'docs/roadmap/v0.1-follow-ups.md';

    // Astro's slugger drops the dot of `v0.1`, so the page is generated under a dot-free name and linked by that route.
    it('publishes docs/roadmap/v0.1-follow-ups.md at roadmap/v0-1-follow-ups, links to and from it by site route, and clears stale output', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      const out = path.join(siteRoot, 'src', 'content', 'docs');
      await writeTracked(repoRoot, ROADMAP, '# v0.1 follow-ups\n\n[adr](../adr/a.md) [src](../../src/x.cs)\n');
      await writeTracked(repoRoot, 'docs/adr/a.md', '# First\n\n[plan](../roadmap/v0.1-follow-ups.md#m3)\n');
      await write(out, 'roadmap/stale.md', 'stale');
      try {
        const result = await syncDocs({ repoRoot, siteRoot });
        assert.deepEqual(await readdir(path.join(out, 'roadmap')), ['v0-1-follow-ups.md']);
        assert.equal(
          await readFile(path.join(out, 'roadmap', 'v0-1-follow-ups.md'), 'utf8'),
          `---\ntitle: "v0.1 follow-ups"\neditUrl: "${REPO}/edit/main/${ROADMAP}"\n---\n\n[adr](/ignixa-openehr/adr/a/) [src](${REPO}/blob/main/src/x.cs)\n`,
        );
        assert.match(await readFile(path.join(out, 'adr', 'a.md'), 'utf8'), /\[plan\]\(\/ignixa-openehr\/roadmap\/v0-1-follow-ups\/#m3\)/);
        assert.deepEqual(
          result.find((s) => s.repoRelativePath === ROADMAP),
          { repoRelativePath: ROADMAP, title: 'v0.1 follow-ups', route: '/ignixa-openehr/roadmap/v0-1-follow-ups/' },
        );
        assert.ok(!(await readFile(path.join(out, 'adr', 'index.md'), 'utf8')).includes('follow-ups'));
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('fails naming the roadmap page when git does not track it, rather than publishing a site without it', async () => {
      const repoRoot = await fixture();
      git(repoRoot, 'rm', '-q', '--cached', '--', ROADMAP);
      try {
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
          (error) => error.message.startsWith(`${ROADMAP}: `) && /not tracked by git/.test(error.message),
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  });

  describe('project READMEs', () => {
    const RM = 'src/Core/Ignixa.OpenEhr.Rm/README.md';

    it('publishes each listed README at its route with its title and editUrl, plus the reference index, clearing stale output', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      const out = path.join(siteRoot, 'src', 'content', 'docs', 'reference');
      await write(out, 'stale.md', 'stale');
      try {
        const result = await syncDocs({ repoRoot, siteRoot });
        assert.deepEqual(
          (await readdir(out)).sort(),
          [...REFERENCE_READMES.map(({ route }) => `${path.posix.basename(route)}.md`), 'index.md'].sort(),
        );
        const rm = await readFile(path.join(out, 'rm.md'), 'utf8');
        assert.ok(rm.startsWith(`---\ntitle: "Ignixa.OpenEhr.Rm"\neditUrl: "${REPO}/edit/main/${RM}"\n---\n\nAbout it.\n`), rm);
        assert.deepEqual(
          result.find((s) => s.repoRelativePath === RM),
          { repoRelativePath: RM, title: 'Ignixa.OpenEhr.Rm', route: '/ignixa-openehr/reference/rm/' },
        );

        const index = await readFile(path.join(out, 'index.md'), 'utf8');
        assert.match(index, /^---\ntitle: "Project reference"\n/);
        const links = parsedNodes(index, 'link').map((link) => link.url);
        assert.deepEqual(links, REFERENCE_READMES.map(({ route }) => `/ignixa-openehr/${route}/`));
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('links READMEs to each other and to synced docs by site route, and to other repository paths on GitHub', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      await write(repoRoot, RM, [
        '# Rm',
        '',
        '[paths](../Ignixa.OpenEhr.Paths/README.md#api) [api](../../Application/Ignixa.OpenEhr.Api/README.md)',
        '[adr](../../../docs/adr/a.md) [code](Rm.cs#L2) [dir](.) [logo](logo.png) ![logo](logo.png)',
        '',
      ].join('\n'));
      await write(repoRoot, 'src/Core/Ignixa.OpenEhr.Rm/Rm.cs', '');
      await write(repoRoot, 'src/Core/Ignixa.OpenEhr.Rm/logo.png', '');
      await write(repoRoot, 'docs/guides/to-readme.md', '# To README\n\n[rm](../../src/Core/Ignixa.OpenEhr.Rm/README.md)\n');
      git(repoRoot, 'add', '-A');
      try {
        await syncDocs({ repoRoot, siteRoot });
        const content = path.join(siteRoot, 'src', 'content', 'docs');
        const page = await readFile(path.join(content, 'reference', 'rm.md'), 'utf8');
        const dir = 'src/Core/Ignixa.OpenEhr.Rm';
        assert.ok(page.includes('[paths](/ignixa-openehr/reference/paths/#api) [api](/ignixa-openehr/reference/api/)'), page);
        assert.ok(
          page.includes(`[adr](/ignixa-openehr/adr/a/) [code](${REPO}/blob/main/${dir}/Rm.cs#L2) [dir](${REPO}/tree/main/${dir}) [logo](${REPO}/blob/main/${dir}/logo.png) ![logo](https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/${dir}/logo.png)`),
          page,
        );
        assert.match(await readFile(path.join(content, 'guides', 'to-readme.md'), 'utf8'), /\[rm\]\(\/ignixa-openehr\/reference\/rm\/\)/);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('syncs deploy/README.md to reference/deploy, linking the Api README by route and deploy files on GitHub', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      const DEPLOY = 'deploy/README.md';
      await write(repoRoot, DEPLOY, [
        '# Reference deployment',
        '',
        '[compose](compose.yaml) [api](../src/Application/Ignixa.OpenEhr.Api/README.md#storage) [start](#start)',
        '',
        '## Start',
        '',
      ].join('\n'));
      await write(repoRoot, 'deploy/compose.yaml', '');
      git(repoRoot, 'add', '-A');
      try {
        const result = await syncDocs({ repoRoot, siteRoot, references: [...REFERENCE_READMES.filter(({ source }) => source !== DEPLOY), { source: DEPLOY, route: 'reference/deploy' }] });
        const page = await readFile(path.join(siteRoot, 'src', 'content', 'docs', 'reference', 'deploy.md'), 'utf8');
        assert.ok(page.startsWith(`---\ntitle: "Reference deployment"\neditUrl: "${REPO}/edit/main/${DEPLOY}"\n---\n\n`), page);
        assert.ok(page.includes(`[compose](${REPO}/blob/main/deploy/compose.yaml) [api](/ignixa-openehr/reference/api/#storage) [start](#start)`), page);
        assert.deepEqual(
          result.find((s) => s.repoRelativePath === DEPLOY),
          { repoRelativePath: DEPLOY, title: 'Reference deployment', route: '/ignixa-openehr/reference/deploy/' },
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('fails naming a listed README that is missing, leaving the output intact', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      await write(siteRoot, 'src/content/docs/reference/stale.md', 'stale');
      await rm(path.join(repoRoot, 'src', 'DataLayer'), { recursive: true, force: true });
      try {
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot }),
          (error) => error.message.includes('src/DataLayer/Ignixa.OpenEhr.DataLayer.SqlServer/README.md') && /does not exist/.test(error.message),
        );
        assert.equal(await readFile(path.join(siteRoot, 'src/content/docs/reference/stale.md'), 'utf8'), 'stale');
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('applies the fail-closed rules to READMEs, naming the README', async () => {
      const repoRoot = await fixture();
      try {
        for (const [text, pattern] of [
          ['---\ntitle: x\n---\n# Rm\n', /frontmatter/],
          ['No heading.\n', /no H1/],
          ['# Rm\n\n<img src="logo.png">\n', /raw HTML src attribute has a relative URL/],
          ['# X <img src="readme-rel.png">\n\nAbout it.\n', /raw HTML src attribute has a relative URL/],
          ['# Rm\n\n[gone](Gone.cs)\n', /:3:1: link target does not exist in the repository/],
          ['# Rm\n\n[paths](../Ignixa.OpenEhr.Paths/README.md/)\n', /:3:1: link target ends with a trailing slash, but it is a file, not a directory/],
        ]) {
          await write(repoRoot, RM, text);
          await assert.rejects(
            syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
            (error) => error.message.startsWith(`${RM}:`) && pattern.test(error.message),
          );
        }
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('rejects a listed README whose route collides with the generated reference index, naming both', async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      const references = [...REFERENCE_READMES, { source: 'src/Extra/README.md', route: 'reference/index' }];
      await writeTracked(repoRoot, 'src/Extra/README.md', '# Extra\n');
      await write(siteRoot, 'src/content/docs/reference/stale.md', 'stale');
      try {
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot, references }),
          (error) => error.message.includes('src/Extra/README.md') && error.message.includes('reference/index.md') && /same route \/ignixa-openehr\/reference\//.test(error.message),
        );
        assert.equal(await readFile(path.join(siteRoot, 'src/content/docs/reference/stale.md'), 'utf8'), 'stale');
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  });

  it('does not depend on the working directory', async () => {
    const repoRoot = await fixture();
    const siteRoot = path.join(repoRoot, 'docs', 'site');
    const cwd = process.cwd();
    try {
      process.chdir(tmpdir());
      await syncDocs({ repoRoot, siteRoot });
      assert.ok((await readdir(path.join(siteRoot, 'src', 'content', 'docs', 'adr'))).includes('a.md'));
    } finally {
      process.chdir(cwd);
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('checks link targets against the git-tracked files, leaving the output intact on failure', async () => {
    const repoRoot = await fixture();
    const siteRoot = path.join(repoRoot, 'docs', 'site');
    await write(siteRoot, 'src/content/docs/adr/stale.md', 'stale');
    await writeTracked(repoRoot, 'docs/guides/typo.md', '# Typo\n\n[m](../../src/y.cs)\n');
    try {
      await assert.rejects(syncDocs({ repoRoot, siteRoot }), /docs\/guides\/typo\.md:3:1: link target does not exist in the repository/);
      assert.equal(await readFile(path.join(siteRoot, 'src/content/docs/adr/stale.md'), 'utf8'), 'stale');
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  describe('link targets must be tracked by git, not merely present on disk', () => {
    const syncWithLink = async (repoRoot, destination) => {
      await writeTracked(repoRoot, 'docs/guides/links.md', `# Links\n\n[t](${destination})\n`);
      return syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') });
    };
    const notTracked = (error) => error.message.startsWith('docs/guides/links.md:3:1: link target does not exist in the repository');

    for (const [label, rel, destinations] of [
      ['an untracked file', 'appsettings.Development.local.json', ['../../appsettings.Development.local.json']],
      ['an untracked directory or a file in it', 'bin/Debug/out.dll', ['../../bin/Debug/out.dll', '../../bin/Debug', '../../bin/']],
    ]) {
      it(`rejects a link to ${label} that exists on disk`, async () => {
        const repoRoot = await fixture();
        await write(repoRoot, rel, '{}');
        try {
          for (const destination of destinations) {
            await assert.rejects(syncWithLink(repoRoot, destination), notTracked);
          }
        } finally {
          await rm(repoRoot, { recursive: true, force: true });
        }
      });
    }

    it('rejects a link to a gitignored file, even after git add -A', async () => {
      const repoRoot = await fixture();
      await write(repoRoot, '.gitignore', 'node_modules/\n');
      await write(repoRoot, 'node_modules/pkg/index.js', '');
      git(repoRoot, 'add', '-A');
      try {
        await assert.rejects(syncWithLink(repoRoot, '../../node_modules/pkg/index.js'), notTracked);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('accepts a link to a tracked file, and to a directory holding a tracked file, which becomes a tree URL', async () => {
      const repoRoot = await fixture();
      await write(repoRoot, 'src/deep/er/y.cs', '');
      git(repoRoot, 'add', '-A');
      try {
        await syncWithLink(repoRoot, '../../src/deep/er/y.cs');
        let page = await readFile(path.join(repoRoot, 'docs/site/src/content/docs/guides/links.md'), 'utf8');
        assert.match(page, new RegExp(`\\[t\\]\\(${REPO}/blob/main/src/deep/er/y\\.cs\\)`));
        await syncWithLink(repoRoot, '../../src/deep/');
        await syncWithLink(repoRoot, '../../src/deep');
        page = await readFile(path.join(repoRoot, 'docs/site/src/content/docs/guides/links.md'), 'utf8');
        assert.match(page, new RegExp(`\\[t\\]\\(${REPO}/tree/main/src/deep\\)`));
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    // A Markdown destination is a URL: a raw # starts the fragment, so a # in a file name is written %23, which the sync
    // decodes into the path only after splitting off the fragment, and encodes again exactly once.
    it('links a tracked file whose name holds #, written %23, and reads a raw # as the start of the fragment', async () => {
      const repoRoot = await fixture();
      await writeTracked(repoRoot, 'src/a#b.cs', '');
      try {
        await syncWithLink(repoRoot, '../../src/a%23b.cs#L3');
        const page = await readFile(path.join(repoRoot, 'docs/site/src/content/docs/guides/links.md'), 'utf8');
        assert.ok(page.includes(`[t](${REPO}/blob/main/src/a%23b.cs#L3)`), page);
        await assert.rejects(syncWithLink(repoRoot, '../../src/a#b.cs'), notTracked);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('fails naming the source position for an image of a tracked directory', async () => {
      const repoRoot = await fixture();
      await writeTracked(repoRoot, 'docs/guides/pics.md', '# Pics\n\n![all](../../src)\n');
      try {
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
          (error) => error.message.startsWith('docs/guides/pics.md:3:1: image target is a directory, not an image file'),
        );
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('fails with a clear error when the repository root is not a git work tree', async () => {
      const repoRoot = await fixture();
      await rm(path.join(repoRoot, '.git'), { recursive: true, force: true });
      try {
        await assert.rejects(syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }), /git.*ls-files.*not a git repository/is);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });

    it('fails with a clear error, rather than falling back to the file system, when git is not on PATH', async () => {
      const repoRoot = await fixture();
      const savedPath = process.env.PATH;
      try {
        process.env.PATH = '';
        await assert.rejects(syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }), /git was not found on PATH/);
      } finally {
        process.env.PATH = savedPath;
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  });

  for (const [root, replacement] of [['docs/guides', null], ['docs/adr', null], ['docs/adr', 'a file, not a directory']]) {
    it(`fails naming ${root} when it is ${replacement === null ? 'missing' : 'a file'}, leaving the output intact`, async () => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      await write(siteRoot, 'src/content/docs/adr/stale.md', 'stale');
      await rm(path.join(repoRoot, root), { recursive: true, force: true });
      if (replacement !== null) {
        await write(repoRoot, root, replacement);
      }
      try {
        await assert.rejects(syncDocs({ repoRoot, siteRoot }), new RegExp(`source root ${root} .*(missing|not a directory)`));
        assert.equal(await readFile(path.join(siteRoot, 'src/content/docs/adr/stale.md'), 'utf8'), 'stale');
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  }

  it('fails naming docs/guides when git tracks nothing under it, although it exists on disk', async () => {
    const repoRoot = await fixture();
    git(repoRoot, 'rm', '-r', '-q', '--cached', '--', 'docs/guides');
    try {
      await assert.rejects(syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }), /source root docs\/guides has no git-tracked files/);
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  it('fails and names the offending file when a source has no H1', async () => {
    const repoRoot = await fixture();
    await writeTracked(repoRoot, 'docs/adr/bad.md', 'no heading\n');
    try {
      await assert.rejects(
        syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
        /docs\/adr\/bad\.md/,
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  describe('refuses linked generated paths', () => {
    const victim = async () => {
      const outside = await mkdtemp(path.join(tmpdir(), 'sync-docs-outside-'));
      await write(outside, 'precious.txt', 'keep me');
      await write(outside, 'adr/precious.md', 'keep me too');
      return outside;
    };

    const expectRefused = async (repoRoot, outside, message) => {
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      await assert.rejects(syncDocs({ repoRoot, siteRoot }), message);
      assert.equal(await readFile(path.join(outside, 'precious.txt'), 'utf8'), 'keep me');
      assert.equal(await readFile(path.join(outside, 'adr', 'precious.md'), 'utf8'), 'keep me too');
    };

    it('when the generated adr dir is a junction', async (t) => {
      const repoRoot = await fixture();
      const outside = await victim();
      try {
        const contentRoot = path.join(repoRoot, 'docs', 'site', 'src', 'content', 'docs');
        await mkdir(contentRoot, { recursive: true });
        if (!(await tryLink(path.join(outside, 'adr'), path.join(contentRoot, 'adr'), t))) return;
        await expectRefused(repoRoot, outside, /symbolic link|junction|reparse/i);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
        await rm(outside, { recursive: true, force: true });
      }
    });

    it('when an ancestor of the generated dir is a junction', async (t) => {
      const repoRoot = await fixture();
      const outside = await victim();
      try {
        const content = path.join(repoRoot, 'docs', 'site', 'src', 'content');
        await mkdir(path.join(repoRoot, 'docs', 'site', 'src'), { recursive: true });
        // outside/docs/adr and outside/docs/guides stand in for the generated dirs behind the link.
        await write(outside, 'docs/adr/precious.md', 'keep me too');
        await write(outside, 'docs/guides/precious.md', 'keep me too');
        if (!(await tryLink(outside, content, t))) return;
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
          /symbolic link|junction|reparse/i,
        );
        assert.equal(await readFile(path.join(outside, 'precious.txt'), 'utf8'), 'keep me');
        assert.equal(await readFile(path.join(outside, 'docs', 'adr', 'precious.md'), 'utf8'), 'keep me too');
        assert.equal(await readFile(path.join(outside, 'docs', 'guides', 'precious.md'), 'utf8'), 'keep me too');
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
        await rm(outside, { recursive: true, force: true });
      }
    });

    it('when the generated guides dir is a junction', async (t) => {
      const repoRoot = await fixture();
      const outside = await victim();
      try {
        const contentRoot = path.join(repoRoot, 'docs', 'site', 'src', 'content', 'docs');
        await mkdir(contentRoot, { recursive: true });
        if (!(await tryLink(outside, path.join(contentRoot, 'guides'), t))) return;
        await expectRefused(repoRoot, outside, /symbolic link|junction|reparse/i);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
        await rm(outside, { recursive: true, force: true });
      }
    });

    it('when the generated reference dir is a junction', async (t) => {
      const repoRoot = await fixture();
      const outside = await victim();
      try {
        const contentRoot = path.join(repoRoot, 'docs', 'site', 'src', 'content', 'docs');
        await mkdir(contentRoot, { recursive: true });
        if (!(await tryLink(outside, path.join(contentRoot, 'reference'), t))) return;
        await expectRefused(repoRoot, outside, /symbolic link|junction|reparse/i);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
        await rm(outside, { recursive: true, force: true });
      }
    });
  });

  it('rejects a source docs/adr/index.md that would collide with the generated index', async () => {
    const repoRoot = await fixture();
    await writeTracked(repoRoot, 'docs/adr/index.md', '# Idx\n');
    try {
      await assert.rejects(
        syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }),
        /docs\/adr\/index\.md.*index/s,
      );
    } finally {
      await rm(repoRoot, { recursive: true, force: true });
    }
  });

  describe('canonical source names', () => {
    const expectRejected = async (rels, pattern) => {
      const repoRoot = await fixture();
      for (const rel of rels) await writeTracked(repoRoot, rel, '# X\n');
      try {
        await assert.rejects(syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') }), pattern);
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    };

    for (const rel of [
      'docs/adr/my file.md',
      'docs/adr/My-File.md',
      'docs/guides/Other/g.md',
      'docs/guides/_x.md',
      'docs/guides/a+b.md',
      'docs/guides/v1.2-notes.md',
      'docs/guides/v1.2/file.md',
    ]) {
      it(`rejects "${rel}", naming the file and the canonical name rule`, async () => {
        await expectRejected([rel], new RegExp(`${rel.replace(/[+.]/g, '\\$&')}.*lower-case \\[a-z0-9_-\\].*\\.md extension`, 's'));
      });
    }

    it('accepts lower-case digits, hyphens and underscores', async () => {
      const repoRoot = await fixture();
      await writeTracked(repoRoot, 'docs/guides/v12_notes-x.md', '# X\n');
      try {
        const result = await syncDocs({ repoRoot, siteRoot: path.join(repoRoot, 'docs', 'site') });
        assert.ok(result.some((s) => s.repoRelativePath === 'docs/guides/v12_notes-x.md'));
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    });
  });

  describe('route collisions', () => {
    const expectCollision = async (rels, first, second) => {
      const repoRoot = await fixture();
      const siteRoot = path.join(repoRoot, 'docs', 'site');
      await write(siteRoot, 'src/content/docs/adr/stale.md', 'stale');
      for (const rel of rels) await writeTracked(repoRoot, rel, '# X\n');
      try {
        await assert.rejects(
          syncDocs({ repoRoot, siteRoot }),
          (error) => error.message.includes(first) && error.message.includes(second) && /same route/.test(error.message),
        );
        // Rejected before anything is deleted or written.
        assert.equal(await readFile(path.join(siteRoot, 'src/content/docs/adr/stale.md'), 'utf8'), 'stale');
      } finally {
        await rm(repoRoot, { recursive: true, force: true });
      }
    };

    it('rejects foo.md next to foo/index.md, naming both files', async () => {
      await expectCollision(['docs/guides/foo.md', 'docs/guides/foo/index.md'], 'docs/guides/foo.md', 'docs/guides/foo/index.md');
    });
  });
});
