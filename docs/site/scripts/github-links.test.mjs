import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { extractRepoLinks, findBadRepoLinks } from './github-links.mjs';

const REPO = 'https://github.com/brendankowitz/ignixa-openehr';
const RAW = 'https://raw.githubusercontent.com/brendankowitz/ignixa-openehr/main';

const tracked = {
  files: new Set(['README.md', 'vendor/openehr-bmm/SOURCE.md', 'docs/a b.md', 'docs/site/src/content/docs/conformance.mdx', 'docs/img.png']),
  directories: new Set(['.', 'vendor', 'vendor/openehr-bmm', 'docs', 'docs/site', 'docs/site/src', 'docs/site/src/content', 'docs/site/src/content/docs']),
};

describe('extractRepoLinks', () => {
  it('finds blob, tree, raw and edit links in href and src attributes, with their decoded paths', () => {
    const html = `<a href="${REPO}/blob/main/vendor/openehr-bmm/SOURCE.md">a</a>
      <a href="${REPO}/tree/main/vendor/">b</a>
      <img src="${RAW}/docs/img.png">
      <a href="${REPO}/edit/main/docs/site/src/content/docs/conformance.mdx">edit</a>`;
    assert.deepEqual(extractRepoLinks(html), [
      { url: `${REPO}/blob/main/vendor/openehr-bmm/SOURCE.md`, kind: 'blob', path: 'vendor/openehr-bmm/SOURCE.md' },
      { url: `${REPO}/tree/main/vendor/`, kind: 'tree', path: 'vendor' },
      { url: `${RAW}/docs/img.png`, kind: 'raw', path: 'docs/img.png' },
      { url: `${REPO}/edit/main/docs/site/src/content/docs/conformance.mdx`, kind: 'edit', path: 'docs/site/src/content/docs/conformance.mdx' },
    ]);
  });

  it('strips the #anchor and ?query, decodes percent-escapes and HTML entities', () => {
    const html = `<a href="${REPO}/blob/main/docs/a%20b.md?plain=1&amp;x=2#L10">a</a>`;
    assert.deepEqual(extractRepoLinks(html), [{ url: `${REPO}/blob/main/docs/a%20b.md?plain=1&x=2#L10`, kind: 'blob', path: 'docs/a b.md' }]);
  });

  it('reads the repository root from a tree link with an empty path', () => {
    assert.deepEqual(extractRepoLinks(`<a href="${REPO}/tree/main/">root</a>`), [{ url: `${REPO}/tree/main/`, kind: 'tree', path: '.' }]);
  });

  it('lists each link once per page', () => {
    const link = `<a href="${REPO}/blob/main/README.md">x</a>`;
    assert.equal(extractRepoLinks(link + link).length, 1);
  });

  it('ignores other repositories, branches and hosts, the bare repository URL and URLs in text', () => {
    const html = `<a href="${REPO}">repo</a>
      <a href="${REPO}/blob/dev/README.md">branch</a>
      <a href="https://github.com/openEHR/specifications-CNF/blob/main/README.md">other</a>
      <a href="${REPO}/issues/1">issue</a>
      <a href="${REPO}-fork/blob/main/README.md">fork</a>
      <p>${REPO}/blob/main/missing.md</p><code>${RAW}/missing.png</code>`;
    assert.deepEqual(extractRepoLinks(html), []);
  });

  it('keeps a link whose path has an invalid percent-escape, with no path, so the check reports it', () => {
    assert.deepEqual(extractRepoLinks(`<a href="${REPO}/blob/main/bad%zz.md">x</a>`), [{ url: `${REPO}/blob/main/bad%zz.md`, kind: 'blob', path: undefined }]);
  });

  it('trims ASCII whitespace around the attribute value, including whitespace written as entities', () => {
    assert.deepEqual(extractRepoLinks(`<a href="  ${REPO}/blob/main/README.md\n\t">x</a>`), [{ url: `${REPO}/blob/main/README.md`, kind: 'blob', path: 'README.md' }]);
    assert.deepEqual(extractRepoLinks(`<a href="&#9;&#x20;${REPO}/blob/main/README.md&#10;">x</a>`), [{ url: `${REPO}/blob/main/README.md`, kind: 'blob', path: 'README.md' }]);
  });

  it('resolves protocol-relative links against https', () => {
    const html = `<a href="//github.com/brendankowitz/ignixa-openehr/blob/main/README.md">a</a>
      <img src="//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/img.png">`;
    assert.deepEqual(extractRepoLinks(html), [
      { url: '//github.com/brendankowitz/ignixa-openehr/blob/main/README.md', kind: 'blob', path: 'README.md' },
      { url: '//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/img.png', kind: 'raw', path: 'docs/img.png' },
    ]);
  });

  it("finds GitHub's /raw/main/ form", () => {
    assert.deepEqual(extractRepoLinks(`<img src="${REPO}/raw/main/docs/img.png">`), [{ url: `${REPO}/raw/main/docs/img.png`, kind: 'raw', path: 'docs/img.png' }]);
  });

  it('compares the host, owner and repository case-insensitively, as GitHub resolves them, and accepts http', () => {
    const html = `<a href="https://GitHub.COM/BrendanKowitz/Ignixa-OpenEHR/blob/main/README.md">a</a>
      <img src="HTTPS://Raw.GitHubUserContent.com/brendankowitz/ignixa-openehr/main/docs/img.png">
      <a href="http://github.com/brendankowitz/ignixa-openehr/tree/main/vendor">c</a>`;
    assert.deepEqual(
      extractRepoLinks(html).map(({ kind, path }) => ({ kind, path })),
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
    assert.deepEqual(extractRepoLinks(html), []);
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

  it('rejects a path git does not track', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor/openehr-bmm/GONE.md`), ['"vendor/openehr-bmm/GONE.md" is not a git-tracked file']);
    assert.deepEqual(bad(`${REPO}/edit/main/docs/site/src/content/docs/adr/index.md`), ['"docs/site/src/content/docs/adr/index.md" is not a git-tracked file']);
  });

  it('matches case exactly, as GitHub does', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor/openehr-bmm/source.md`), ['"vendor/openehr-bmm/source.md" is not a git-tracked file']);
  });

  it('checks the new link forms against the tracked paths, path case still exact', () => {
    assert.deepEqual(bad(` //github.com/brendankowitz/ignixa-openehr/raw/main/docs/img.png `), []);
    assert.deepEqual(bad(`https://GitHub.com/BrendanKowitz/Ignixa-OpenEHR/blob/main/readme.md`), ['"readme.md" is not a git-tracked file']);
    assert.deepEqual(bad(`//raw.githubusercontent.com/brendankowitz/ignixa-openehr/main/docs/missing.png`), ['"docs/missing.png" is not a git-tracked file']);
  });

  it('rejects a blob, raw or edit link to a directory, and a tree link to a file', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor`), ['"vendor" is not a git-tracked file']);
    assert.deepEqual(bad(`${RAW}/vendor`), ['"vendor" is not a git-tracked file']);
    assert.deepEqual(bad(`${REPO}/tree/main/README.md`), ['"README.md" is not a directory with git-tracked files']);
  });

  it('rejects an invalid percent-escape', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/bad%zz.md`), ['its path has an invalid percent-escape']);
  });

  // check-build prints these to the public build log, so a bad link is given by its kind and repository path, never its
  // URL, whose query or fragment can hold a token.
  it('returns each bad link by kind and reason, never its URL, query or fragment', () => {
    const links = extractRepoLinks(
      `<a href="${REPO}/blob/main/README.md">ok</a><a href="${REPO}/blob/main/nope.md?token=abc123#k=s3cret">bad</a>` +
        `<img src="${RAW}/bad%zz.png?token=abc123">`,
    );
    const found = findBadRepoLinks(links, tracked);
    assert.deepEqual(found, [
      { kind: 'blob', reason: '"nope.md" is not a git-tracked file' },
      { kind: 'raw', reason: 'its path has an invalid percent-escape' },
    ]);
    assert.ok(!JSON.stringify(found).includes('abc123') && !JSON.stringify(found).includes('s3cret'));
  });
});
