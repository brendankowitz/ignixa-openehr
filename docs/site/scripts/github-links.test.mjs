import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, it } from 'node:test';
import { extractRepoLinks, findBadRepoLinks } from './github-links.mjs';
import { listTrackedPaths } from './sync-docs.mjs';

const REPO = 'https://github.com/brendankowitz/ignixa-openehr';
const RAW = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';

const tracked = {
  files: new Set(['README.md', 'vendor/openehr-bmm/SOURCE.md', 'docs/a b.md', 'docs/site/src/content/docs/conformance.mdx', 'docs/img.png']),
  directories: new Set(['.', 'vendor', 'vendor/openehr-bmm', 'docs', 'docs/site', 'docs/site/src', 'docs/site/src/content', 'docs/site/src/content/docs']),
};

describe('extractRepoLinks', () => {
  // Most cases are about which links are found; the source position has its own case.
  const withoutPosition = (html) => extractRepoLinks(html).map(({ line, column, ...link }) => link);

  // The parser's message can quote the page, so a caller that logs the error must not see it: the extractor itself
  // throws a fixed reason, with no cause that Node would print along with an uncaught error.
  it('fails on a page the HTML parser cannot read with a fixed message, no cause, and nothing from the page or the parser', () => {
    const html = `<a href="${REPO}/blob/main/MARKER.md?q=MARKER">x</a>${'<div>'.repeat(10000)}MARKER`;
    assert.throws(
      () => extractRepoLinks(html),
      (error) => {
        assert.equal(error.message, 'the HTML parser failed on this page (its message is not shown, as it can quote the page)');
        assert.equal('cause' in error, false);
        assert.doesNotMatch(error.message, /MARKER|call stack/i);
        return true;
      },
    );
  });

  // A long interior run of whitespace in an href reaches here; a trailing-run regex retries at each position of it, which
  // is quadratic in its length. In postbuild this takes whatever raw HTML a page holds.
  it('trims an href in linear time: a long interior whitespace run with nothing to trim is quick', () => {
    const html = `<a href="${REPO}/blob/main/README.md${' '.repeat(100_000)}x">x</a>`;
    const started = performance.now();
    extractRepoLinks(html);
    const took = performance.now() - started;
    assert.ok(took < 1000, `took ${Math.round(took)} ms`);
  });

  it('records the line and column of the element that holds each link', () => {
    const html = `<p>x</p>\n  <a href="${REPO}/blob/main/README.md">a</a>\n<img src="${RAW}/docs/img.png">`;
    assert.deepEqual(
      extractRepoLinks(html).map(({ kind, line, column }) => ({ kind, line, column })),
      [
        { kind: 'blob', line: 2, column: 3 },
        { kind: 'raw', line: 3, column: 1 },
      ],
    );
  });
  // The parser merges a stray <body> tag's attributes into the body element it implied, and an implied element has no
  // source position; such a link must still be checked, and reported without coordinates.
  it('still finds a link on an element the parser supplies without a source position', () => {
    const [link, ...rest] = extractRepoLinks(`<div></div><body href="${REPO}/blob/main/README.md">`);
    assert.deepEqual(rest, []);
    assert.deepEqual(link, { url: `${REPO}/blob/main/README.md`, kind: 'blob', path: 'README.md', line: undefined, column: undefined });
    assert.deepEqual(findBadRepoLinks(extractRepoLinks(`<div></div><body href="${REPO}/blob/main/gone.md">`), tracked), [
      { kind: 'blob', line: undefined, column: undefined, reason: 'not a git-tracked file' },
    ]);
  });

  it('finds blob, tree, raw and edit links in href and src attributes, with their decoded paths', () => {
    const html = `<a href="${REPO}/blob/main/vendor/openehr-bmm/SOURCE.md">a</a>
      <a href="${REPO}/tree/main/vendor/">b</a>
      <img src="${RAW}/docs/img.png">
      <a href="${REPO}/edit/main/docs/site/src/content/docs/conformance.mdx">edit</a>`;
    assert.deepEqual(withoutPosition(html), [
      { url: `${REPO}/blob/main/vendor/openehr-bmm/SOURCE.md`, kind: 'blob', path: 'vendor/openehr-bmm/SOURCE.md' },
      { url: `${REPO}/tree/main/vendor/`, kind: 'tree', path: 'vendor' },
      { url: `${RAW}/docs/img.png`, kind: 'raw', path: 'docs/img.png' },
      { url: `${REPO}/edit/main/docs/site/src/content/docs/conformance.mdx`, kind: 'edit', path: 'docs/site/src/content/docs/conformance.mdx' },
    ]);
  });

  it('strips the #anchor and ?query, decodes percent-escapes and HTML entities', () => {
    const html = `<a href="${REPO}/blob/main/docs/a%20b.md?plain=1&amp;x=2#L10">a</a>`;
    assert.deepEqual(withoutPosition(html), [{ url: `${REPO}/blob/main/docs/a%20b.md?plain=1&x=2#L10`, kind: 'blob', path: 'docs/a b.md' }]);
  });

  it('reads the repository root from a tree link with an empty path', () => {
    assert.deepEqual(withoutPosition(`<a href="${REPO}/tree/main/">root</a>`), [{ url: `${REPO}/tree/main/`, kind: 'tree', path: '.' }]);
  });

  it('lists each link once per page', () => {
    const link = `<a href="${REPO}/blob/main/README.md">x</a>`;
    assert.equal(withoutPosition(link + link).length, 1);
  });

  it('ignores other repositories, branches and hosts, the bare repository URL and URLs in text', () => {
    const html = `<a href="${REPO}">repo</a>
      <a href="${REPO}/blob/dev/README.md">branch</a>
      <a href="https://github.com/openEHR/specifications-CNF/blob/main/README.md">other</a>
      <a href="${REPO}/issues/1">issue</a>
      <a href="${REPO}-fork/blob/main/README.md">fork</a>
      <p>${REPO}/blob/main/missing.md</p><code>${RAW}/missing.png</code>`;
    assert.deepEqual(withoutPosition(html), []);
  });

  it('keeps a link whose path has an invalid percent-escape, with no path, so the check reports it', () => {
    assert.deepEqual(withoutPosition(`<a href="${REPO}/blob/main/bad%zz.md">x</a>`), [{ url: `${REPO}/blob/main/bad%zz.md`, kind: 'blob', path: undefined }]);
  });

  it('trims ASCII whitespace around the attribute value, including whitespace written as entities', () => {
    assert.deepEqual(withoutPosition(`<a href="  ${REPO}/blob/main/README.md\n\t">x</a>`), [{ url: `${REPO}/blob/main/README.md`, kind: 'blob', path: 'README.md' }]);
    assert.deepEqual(withoutPosition(`<a href="&#9;&#x20;${REPO}/blob/main/README.md&#10;">x</a>`), [{ url: `${REPO}/blob/main/README.md`, kind: 'blob', path: 'README.md' }]);
  });

  it('resolves protocol-relative links against https', () => {
    const html = `<a href="//github.com/brendankowitz/ignixa-openehr/blob/main/README.md">a</a>
      <img src="//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/img.png">`;
    assert.deepEqual(withoutPosition(html), [
      { url: '//github.com/brendankowitz/ignixa-openehr/blob/main/README.md', kind: 'blob', path: 'README.md' },
      { url: '//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/img.png', kind: 'raw', path: 'docs/img.png' },
    ]);
  });

  it("finds GitHub's /raw/main/ form", () => {
    assert.deepEqual(withoutPosition(`<img src="${REPO}/raw/main/docs/img.png">`), [{ url: `${REPO}/raw/main/docs/img.png`, kind: 'raw', path: 'docs/img.png' }]);
  });

  // GitHub resolves the full ref name of the branch too, and its own "Raw" button links raw.githubusercontent.com so.
  it('finds links that name the branch as refs/heads/main, in every route and on raw.githubusercontent.com', () => {
    const html = `<a href="${REPO}/blob/refs/heads/main/README.md">a</a>
      <a href="${REPO}/tree/refs/heads/main/vendor/">b</a>
      <a href="${REPO}/edit/refs/heads/main/docs/site/src/content/docs/conformance.mdx">c</a>
      <img src="${REPO}/raw/refs/heads/main/docs/img.png">
      <img src="https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/refs/heads/main/docs/img.png">
      <a href="${REPO}/tree/refs/heads/main">root</a>`;
    assert.deepEqual(
      withoutPosition(html).map(({ kind, path }) => ({ kind, path })),
      [
        { kind: 'blob', path: 'README.md' },
        { kind: 'tree', path: 'vendor' },
        { kind: 'edit', path: 'docs/site/src/content/docs/conformance.mdx' },
        { kind: 'raw', path: 'docs/img.png' },
        { kind: 'raw', path: 'docs/img.png' },
        { kind: 'tree', path: '.' },
      ],
    );
  });

  it('ignores refs of other branches or kinds, and the full ref name in another case', () => {
    const html = `<a href="${REPO}/blob/refs/heads/dev/README.md">a</a>
      <a href="${REPO}/blob/refs/tags/main/README.md">b</a>
      <a href="${REPO}/blob/refs/heads/Main/README.md">c</a>
      <img src="https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/refs/heads/dev/docs/img.png">`;
    assert.deepEqual(withoutPosition(html), []);
  });

  // A <template>'s parsed content is a separate fragment (hast `content`), not its children; it can still be cloned
  // into the page, so its links are checked too, nested templates included.
  it('finds links inside template content, nested templates included, with their positions', () => {
    const html = `<template>\n  <a href="${REPO}/blob/main/README.md">a</a>\n  <template><img src="${RAW}/docs/img.png"></template>\n</template>`;
    assert.deepEqual(
      extractRepoLinks(html).map(({ kind, path, line, column }) => ({ kind, path, line, column })),
      [
        { kind: 'blob', path: 'README.md', line: 2, column: 3 },
        { kind: 'raw', path: 'docs/img.png', line: 3, column: 13 },
      ],
    );
  });

  it('compares the host, owner and repository case-insensitively, as GitHub resolves them, and accepts http', () => {
    const html = `<a href="https://GitHub.COM/BrendanKowitz/Ignixa-OpenEHR/blob/main/README.md">a</a>
      <img src="HTTPS://Raw.GitHubUserContent.com/brendankowitz/ignixa-openehr/main/docs/img.png">
      <a href="http://github.com/brendankowitz/ignixa-openehr/tree/main/vendor">c</a>`;
    assert.deepEqual(
      withoutPosition(html).map(({ kind, path }) => ({ kind, path })),
      [
        { kind: 'blob', path: 'README.md' },
        { kind: 'raw', path: 'docs/img.png' },
        { kind: 'tree', path: 'vendor' },
      ],
    );
  });

  it('reads the path as a browser resolves it: dot segments removed, the root from a tree link without a slash', () => {
    assert.deepEqual(
      extractRepoLinks(`<a href="${REPO}/blob/main/docs/../README.md">a</a><a href="${REPO}/tree/main">b</a>`).map(({ kind, path }) => ({ kind, path })),
      [
        { kind: 'blob', path: 'README.md' },
        { kind: 'tree', path: '.' },
      ],
    );
  });

  it('ignores relative links, other schemes and other ports', () => {
    const html = `<a href="/ignixa-openehr/conformance/">a</a><a href="mailto:x@example.com">b</a>
      <a href="ftp://github.com/brendankowitz/ignixa-openehr/blob/main/README.md">c</a>
      <a href="https://github.com:8443/brendankowitz/ignixa-openehr/blob/main/README.md">d</a>`;
    assert.deepEqual(withoutPosition(html), []);
  });
});

describe('findBadRepoLinks', () => {
  const bad = (url) => findBadRepoLinks(extractRepoLinks(`<a href="${url}">x</a>`), tracked).map((b) => b.reason);

  it('accepts tracked files for blob, raw and edit links, and tracked directories for tree links', () => {
    for (const url of [
      `${REPO}/blob/main/vendor/openehr-bmm/SOURCE.md#anchor`,
      `${RAW}/docs/img.png`,
      `${REPO}/edit/main/docs/site/src/content/docs/conformance.mdx`,
      `${REPO}/tree/main/vendor/openehr-bmm`,
      `${REPO}/tree/main/`,
    ]) {
      assert.deepEqual(bad(url), [], url);
    }
  });

  const NOT_A_FILE = 'not a git-tracked file';
  const NOT_A_DIRECTORY = 'not a directory with git-tracked files';

  it('rejects a path git does not track', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor/openehr-bmm/GONE.md`), [NOT_A_FILE]);
    assert.deepEqual(bad(`${REPO}/edit/main/docs/site/src/content/docs/adr/index.md`), [NOT_A_FILE]);
  });

  it('checks a link that names the branch as refs/heads/main, or sits in template content, like any other', () => {
    assert.deepEqual(bad(`${REPO}/blob/refs/heads/main/GONE.md`), [NOT_A_FILE]);
    assert.deepEqual(bad(`https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/refs/heads/main/docs/gone.png`), [NOT_A_FILE]);
    assert.deepEqual(bad(`${REPO}/tree/refs/heads/main/README.md`), [NOT_A_DIRECTORY]);
    assert.deepEqual(
      findBadRepoLinks(extractRepoLinks(`<template><a href="${REPO}/blob/main/GONE.md">x</a></template>`), tracked),
      [{ kind: 'blob', line: 1, column: 11, reason: NOT_A_FILE }],
    );
  });

  it('matches case exactly, as GitHub does', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor/openehr-bmm/source.md`), [NOT_A_FILE]);
  });

  it('checks the new link forms against the tracked paths, path case still exact', () => {
    assert.deepEqual(bad(` //github.com/brendankowitz/ignixa-openehr/raw/main/docs/img.png `), []);
    assert.deepEqual(bad(`https://GitHub.com/BrendanKowitz/Ignixa-OpenEHR/blob/main/readme.md`), [NOT_A_FILE]);
    assert.deepEqual(bad(`//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/missing.png`), [NOT_A_FILE]);
  });

  it('rejects a blob, raw or edit link to a directory, and a tree link to a file', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor`), [NOT_A_FILE]);
    assert.deepEqual(bad(`${RAW}/vendor`), [NOT_A_FILE]);
    assert.deepEqual(bad(`${REPO}/tree/main/README.md`), [NOT_A_DIRECTORY]);
  });

  it('rejects an invalid percent-escape', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/bad%zz.md`), ['its path has an invalid percent-escape']);
  });

  // In a URL a raw # starts the fragment, and a # in a file name is written %23, which is part of the path.
  it('reads %23 in the path as part of a tracked file name, and a raw # as the fragment, against a git repository', () => {
    const root = mkdtempSync(path.join(tmpdir(), 'github-links-'));
    try {
      mkdirSync(path.join(root, 'docs'));
      writeFileSync(path.join(root, 'docs', 'a#b.md'), '');
      execFileSync('git', ['init', '--quiet', root]);
      execFileSync('git', ['-C', root, 'add', '--', 'docs/a#b.md']);
      const inRepo = (url) => findBadRepoLinks(extractRepoLinks(`<a href="${url}">x</a>`), listTrackedPaths(root)).map((b) => b.reason);
      assert.deepEqual(inRepo(`${REPO}/blob/main/docs/a%23b.md#L1`), []);
      assert.deepEqual(inRepo(`${RAW}/docs/a%23b.md?x=1`), []);
      assert.deepEqual(inRepo(`${REPO}/blob/main/docs/a#b.md`), [NOT_A_FILE]);
    } finally {
      rmSync(root, { recursive: true, force: true });
    }
  });

  // A browser's URL parser drops a tab or line feed inside a URL and percent-encodes a C1 control (U+0085 NEL, which JS
  // `\s` misses), so such a link is not the URL as written, even when what it resolves to is tracked. Raw characters:
  // HTML decodes `&#133;` to U+2026, not to NEL.
  it('rejects a link holding a control character, C1 or C0, even when the path it resolves to is tracked', () => {
    const CONTROL = 'its URL has a control character (such as U+0085 NEL), which a browser drops or percent-encodes';
    for (const url of [`${REPO}/blob/main/README.md#a\x85`, `${REPO}/blob/main/README.md?q=\x80`, `${REPO}/blob/main/READ\tME.md`, `${RAW}/docs/img.png\x9f`, `//github.com/brendankowitz/ignixa-openehr/tree/main/vendor#\x85`]) {
      assert.deepEqual(bad(url), [CONTROL], JSON.stringify(url));
    }
  });

  // The URL parser percent-encodes U+0085 and drops a tab, so a literal-control link normalizes to the same URL as a
  // clean one; deduplication must not let the clean occurrence hide it, in either order.
  it('rejects a link holding a control character after a clean link that normalizes to the same URL', () => {
    const CONTROL = 'its URL has a control character (such as U+0085 NEL), which a browser drops or percent-encodes';
    for (const [clean, literal] of [
      [`${REPO}/blob/main/README.md#a%C2%85`, `${REPO}/blob/main/README.md#a\x85`],
      [`${REPO}/blob/main/README.md`, `${REPO}/blob/main/READ\tME.md`],
    ]) {
      for (const [first, second, line] of [[clean, literal, 2], [literal, clean, 1]]) {
        const links = extractRepoLinks(`<a href="${first}">a</a>\n<a href="${second}">b</a>`);
        assert.deepEqual(findBadRepoLinks(links, tracked), [{ kind: 'blob', line, column: 1, reason: CONTROL }], JSON.stringify([first, second]));
      }
    }
  });

  // check-build prints these to the public build log, so a bad link is given only by its source position, its kind and a
  // fixed reason: nothing derived from the URL, whose path, query or fragment can hold a token.
  it('returns each bad link by position, kind and a fixed reason, never any part of its URL', () => {
    const links = extractRepoLinks(
      `<a href="${REPO}/blob/main/README.md">ok</a>\n` +
        `<a href="${REPO}/blob/main/docs/MARKERPATH.md?q=MARKERQ#MARKERF">bad</a>\n` +
        ` <a href="${REPO}/tree/main/docs/MARKERPATH?q=MARKERQ#MARKERF">bad</a>\n` +
        `<img src="${RAW}/docs/MARKERPATH%zz.png?q=MARKERQ#MARKERF">`,
    );
    const found = findBadRepoLinks(links, tracked);
    assert.deepEqual(found, [
      { kind: 'blob', line: 2, column: 1, reason: NOT_A_FILE },
      { kind: 'tree', line: 3, column: 2, reason: NOT_A_DIRECTORY },
      { kind: 'raw', line: 4, column: 1, reason: 'its path has an invalid percent-escape' },
    ]);
    assert.doesNotMatch(JSON.stringify(found), /MARKERPATH|MARKERQ|MARKERF/);
  });
});