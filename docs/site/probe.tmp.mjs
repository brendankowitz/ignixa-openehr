import { fromMarkdown } from 'mdast-util-from-markdown';
for (const n of [1e4, 3e4, 1e5]) {
  for (const [name, s] of [['quote', '>'.repeat(n) + ' x'], ['emph', '*a '.repeat(n) + 'b' + '*'.repeat(n)], ['link', '['.repeat(n) + 'a' + '](x)'.repeat(n)]]) {
    const t = Date.now();
    try { fromMarkdown(s); console.log(n, name, 'ok', Date.now() - t); } catch (e) { console.log(n, name, 'THROW', e.message.slice(0, 80), Date.now() - t); }
  }
}
