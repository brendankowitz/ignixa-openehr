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

  it('rejects a blob, raw or edit link to a directory, and a tree link to a file', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/vendor`), ['"vendor" is not a git-tracked file']);
    assert.deepEqual(bad(`${RAW}/vendor`), ['"vendor" is not a git-tracked file']);
    assert.deepEqual(bad(`${REPO}/tree/main/README.md`), ['"README.md" is not a directory with git-tracked files']);
  });

  it('rejects an invalid percent-escape', () => {
    assert.deepEqual(bad(`${REPO}/blob/main/bad%zz.md`), ['its path has an invalid percent-escape']);
  });

  it('returns the bad links with their URLs', () => {
    const links = extractRepoLinks(`<a href="${REPO}/blob/main/README.md">ok</a><a href="${REPO}/blob/main/nope.md">bad</a>`);
    assert.deepEqual(findBadRepoLinks(links, tracked), [{ url: `${REPO}/blob/main/nope.md`, reason: '"nope.md" is not a git-tracked file' }]);
  });
});
