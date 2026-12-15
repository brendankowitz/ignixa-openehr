import { fileURLToPath } from 'node:url';
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLinksValidator from 'starlight-links-validator';
import { sidebar } from './sidebar.mjs';

const repository = 'https://github.com/brendankowitz/ignixa-openehr';
// This file is docs/site/astro.config.mjs, so the repository root is two levels up, wherever the build is run from.
// sync-docs.mjs and check-build.mjs derive it the same way, from their own file URLs. The Conformance page reads it as
// import.meta.env.REPO_ROOT and checks it with assertRepoRoot before asking git anything.
const repoRoot = fileURLToPath(new URL('../../', import.meta.url));

export default defineConfig({
  site: 'https://brendankowitz.github.io',
  base: '/ignixa-openehr/',
  vite: { define: { 'import.meta.env.REPO_ROOT': JSON.stringify(repoRoot) } },
  integrations: [
    starlight({
      title: 'Ignixa openEHR',
      description: 'An openEHR server built on Ignixa for .NET, designed with FHIR integration built in.',
      social: [{ icon: 'github', label: 'GitHub', href: repository }],
      editLink: { baseUrl: `${repository}/edit/main/docs/site/` },
      // Broken internal links fail `astro build`.
      plugins: [starlightLinksValidator()],
      sidebar,
    }),
  ],
});
