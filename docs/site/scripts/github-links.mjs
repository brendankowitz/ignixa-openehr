// Finds the links in built pages that point at files in this repository on GitHub, and checks each against the paths
// git tracks. The site's link validator checks only internal links, so without this a renamed or deleted file would
// only surface as a 404 on GitHub.
import { fromHtml } from 'hast-util-from-html';

const REPO_LINK = /^https:\/\/github\.com\/brendankowitz\/ignixa-openehr\/(blob|tree|edit)\/main\/(.*)$/;
const RAW_LINK = /^https:\/\/raw\.githubusercontent\.com\/brendankowitz\/ignixa-openehr\/main\/(.*)$/;
const URL_PROPERTIES = ['href', 'src'];

/** The repository path of a link's URL path: `#anchor` and `?query` stripped, percent-escapes decoded; undefined if an escape is invalid. */
function repoPath(rawPath, kind) {
  const suffixAt = rawPath.search(/[?#]/);
  let encoded = suffixAt === -1 ? rawPath : rawPath.slice(0, suffixAt);
  if (kind === 'tree') {
    encoded = encoded.replace(/\/$/, '');
  }
  if (encoded === '' && kind === 'tree') {
    return '.';
  }
  try {
    return encoded.split('/').map(decodeURIComponent).join('/');
  } catch {
    return undefined;
  }
}

/**
 * Every distinct link to this repository's main branch in an `href` or `src` attribute of `html`: GitHub blob, tree and
 * edit pages, and raw.githubusercontent.com files. URLs in text are not links and are ignored.
 * @param {string} html a built page
 * @returns {{ url: string, kind: 'blob' | 'tree' | 'edit' | 'raw', path: string | undefined }[]} in document order;
 *   `path` is the repository path (`.` for the root), or undefined when the URL has an invalid percent-escape
 */
export function extractRepoLinks(html) {
  const links = new Map();
  const visit = (node) => {
    for (const property of URL_PROPERTIES) {
      const url = node.properties?.[property];
      if (typeof url !== 'string' || links.has(url)) continue;
      const repo = REPO_LINK.exec(url);
      const raw = repo === null ? RAW_LINK.exec(url) : null;
      if (repo !== null) {
        links.set(url, { url, kind: repo[1], path: repoPath(repo[2], repo[1]) });
      } else if (raw !== null) {
        links.set(url, { url, kind: 'raw', path: repoPath(raw[1], 'raw') });
      }
    }
    node.children?.forEach(visit);
  };
  visit(fromHtml(html));
  return [...links.values()];
}

/**
 * The links whose target is not on GitHub: a blob, raw or edit link must name a git-tracked file, and a tree link a
 * directory with tracked files under it. Matching is exact, case included, as on GitHub.
 * @param {ReturnType<typeof extractRepoLinks>} links
 * @param {{ files: Set<string>, directories: Set<string> }} tracked the tracked paths, from listTrackedPaths
 * @returns {{ url: string, reason: string }[]}
 */
export function findBadRepoLinks(links, tracked) {
  return links.flatMap(({ url, kind, path }) => {
    if (path === undefined) {
      return [{ url, reason: 'its path has an invalid percent-escape' }];
    }
    if (kind === 'tree') {
      return tracked.directories.has(path) ? [] : [{ url, reason: `"${path}" is not a directory with git-tracked files` }];
    }
    return tracked.files.has(path) ? [] : [{ url, reason: `"${path}" is not a git-tracked file` }];
  });
}
