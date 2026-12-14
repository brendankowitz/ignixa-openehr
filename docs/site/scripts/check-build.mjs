// Post-build assertion: the synced canonical docs, the project README pages and every sidebar page made it into dist/,
// the conformance page shows the committed report's totals and runner checks, and every link to a file of this
// repository on GitHub (blob, tree, edit and raw URLs) names a path git tracks.
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { sidebar } from '../sidebar.mjs';
import { parseConformanceReport } from '../src/lib/conformance.mjs';
import { primaryRunnerCheckIds } from './conformance-page.mjs';
import { extractRepoLinks, findBadRepoLinks } from './github-links.mjs';
import { distPageFor, listSyncedSources, listTrackedPaths } from './sync-docs.mjs';

const siteRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(siteRoot, '..', '..');
const dist = path.join(siteRoot, 'dist');
const syncedDocsRoot = path.join(siteRoot, 'src', 'content', 'docs');

const SYNCED_PAGES = ['adr/adr-2612-ignixa-openehr-architecture', 'guides/fhir-connect-feature-matrix'];

const decodeEntities = (html) =>
  html
    .replace(/&#(\d+);/g, (_, code) => String.fromCodePoint(Number(code)))
    .replace(/&#x([0-9a-f]+);/gi, (_, code) => String.fromCodePoint(parseInt(code, 16)))
    .replace(/&quot;/g, '"')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&amp;/g, '&');

const sidebarRoutes = (items) =>
  items.flatMap((item) => {
    if (item.slug !== undefined) return [item.slug];
    if (item.autogenerate) return [`${item.autogenerate.directory}`];
    return sidebarRoutes(item.items ?? []);
  });

const readIfPresent = async (file) => {
  try {
    return await readFile(file, 'utf8');
  } catch (error) {
    if (error.code === 'ENOENT') return undefined;
    throw error;
  }
};

const problems = [];

for (const route of new Set(sidebarRoutes(sidebar))) {
  if ((await readIfPresent(path.join(dist, route, 'index.html'))) === undefined) {
    problems.push(`missing page for sidebar entry "${route}": dist/${route}/index.html`);
  }
}

for (const { repoRelativePath, route } of await listSyncedSources(repoRoot)) {
  const page = distPageFor(route);
  if ((await readIfPresent(path.join(dist, page))) === undefined) {
    problems.push(`missing page for synced source ${repoRelativePath}: dist/${page}`);
  }
}
for (const index of ['adr/index.html', 'reference/index.html']) {
  if ((await readIfPresent(path.join(dist, index))) === undefined) {
    problems.push(`missing generated index: dist/${index}`);
  }
}

for (const route of SYNCED_PAGES) {
  const html = await readIfPresent(path.join(dist, route, 'index.html'));
  const source = await readIfPresent(path.join(syncedDocsRoot, `${route}.md`));
  if (html === undefined) {
    problems.push(`missing synced page dist/${route}/index.html`);
  } else if (source === undefined) {
    problems.push(`missing synced source src/content/docs/${route}.md; run "npm run sync"`);
  } else {
    const title = JSON.parse(/^title: (.*)$/m.exec(source)[1]);
    if (!decodeEntities(html).includes(title)) {
      problems.push(`dist/${route}/index.html does not contain its title "${title}"`);
    }
  }
}

// The conformance page shows the totals and runner checks of docs/conformance-report.json, the page's single source.
const report = parseConformanceReport(await readFile(path.join(repoRoot, 'docs', 'conformance-report.json'), 'utf8'), 'docs/conformance-report.json');
const conformanceHtml = await readIfPresent(path.join(dist, 'conformance', 'index.html'));
if (conformanceHtml === undefined) {
  problems.push('missing conformance page dist/conformance/index.html');
} else {
  const { total, passed, namedExceptions, skipped, failed } = report.summary;
  const expectedTotals = [total, passed, namedExceptions, skipped, failed].map(String);
  // The totals row is the one row headed "Total" whose cells are all numbers (the header rows hold labels).
  const totalsRow = /<tr><th>Total<\/th>((?:<th>\d+<\/th>)+)<\/tr>/.exec(conformanceHtml);
  const totals = totalsRow === null ? [] : [...totalsRow[1].matchAll(/<th>(\d+)<\/th>/g)].map((cell) => cell[1]);
  if (totals.join(',') !== expectedTotals.join(',')) {
    problems.push(`dist/conformance/index.html totals row is [${totals.join(', ')}], expected [${expectedTotals.join(', ')}] (total, passed, named exceptions, skipped, failed) from docs/conformance-report.json`);
  }
  // Exactly the report's checks, once each and in order, in the primary run's table; the variant tables repeat the ids.
  const expectedChecks = report.runnerChecks.map((check) => check.id);
  const shownChecks = primaryRunnerCheckIds(conformanceHtml);
  if (shownChecks.join(',') !== expectedChecks.join(',')) {
    problems.push(`dist/conformance/index.html runner-check table lists [${shownChecks.join(', ')}], expected [${expectedChecks.join(', ')}] from docs/conformance-report.json`);
  }
}

// Links to repository files on GitHub are not covered by the link validator. The sync checks the ones it writes, but not
// hand-written pages, the edit links or the conformance references; a file deleted or renamed elsewhere would 404.
const tracked = listTrackedPaths(repoRoot);
const pages = (await readdir(dist, { recursive: true })).filter((file) => file.endsWith('.html')).sort();
let repoLinkCount = 0;
for (const page of pages) {
  const links = extractRepoLinks(await readFile(path.join(dist, page), 'utf8'));
  repoLinkCount += links.length;
  for (const { kind, line, column, reason } of findBadRepoLinks(links, tracked)) {
    const where = line === undefined ? '' : `:${line}:${column}`;
    problems.push(`dist/${page.split(path.sep).join('/')}${where}: GitHub ${kind} link is broken: ${reason}`);
  }
}

if (problems.length > 0) {
  console.error(`check-build: ${problems.length} problem(s):\n- ${problems.join('\n- ')}`);
  process.exit(1);
}
console.log(
  `check-build: ok (${SYNCED_PAGES.length} titled synced pages, a page for every synced doc and project README, the ADR and reference indexes, all sidebar entries present in dist/, the conformance page shows ${report.summary.passed} passed, ${report.summary.namedExceptions} named exceptions and runner checks ${report.runnerChecks.map((c) => c.id).join(', ')}, and ${repoLinkCount} GitHub repository links in ${pages.length} pages name tracked paths)`,
);
