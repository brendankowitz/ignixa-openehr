import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import starlightLinksValidator from 'starlight-links-validator';
import { sidebar } from './sidebar.mjs';

const repository = 'https://github.com/brendankowitz/ignixa-openehr';

export default defineConfig({
  site: 'https://brendankowitz.github.io',
  base: '/ignixa-openehr/',
  integrations: [
    starlight({
      title: 'Ignixa openEHR',
      description: 'An openEHR server built on Ignixa, with built-in FHIR integration, for .NET.',
      social: [{ icon: 'github', label: 'GitHub', href: repository }],
      editLink: { baseUrl: `${repository}/edit/main/docs/site/` },
      // Broken internal links fail `astro build`.
      plugins: [starlightLinksValidator()],
      sidebar,
    }),
  ],
});
