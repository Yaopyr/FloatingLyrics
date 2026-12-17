import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { readFileSync, mkdtempSync, mkdirSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const run = (cmd, args, cwd = root) => spawnSync(cmd, args, { cwd, encoding: 'utf8' });

// The release version and the download URL live in src/brand.json only: the
// build substitutes them, and every assertion about them reads them back from
// there, so a version bump touches a single file.
const brand = JSON.parse(readFileSync(join(root, 'src/brand.json'), 'utf8'));

test('build writes dist/index.html and check passes', () => {
  const build = run('python3', ['tools/build.py']);
  assert.equal(build.status, 0, build.stderr);
  const check = run('python3', ['tools/check.py', 'dist/index.html']);
  assert.equal(check.status, 0, check.stdout + check.stderr);
});

test('output has no include markers or placeholders', () => {
  run('python3', ['tools/build.py']);
  const html = readFileSync(join(root, 'dist/index.html'), 'utf8');
  assert.ok(!html.includes('@include-file'));
  assert.ok(!html.includes('{{'));
});

test('nav carries the six anchors and the download link', () => {
  run('python3', ['tools/build.py']);
  const html = readFileSync(join(root, 'dist/index.html'), 'utf8');
  for (const id of ['#playground', '#features', '#how', '#performance', '#start', '#faq']) {
    assert.ok(html.includes(`href="${id}"`), `missing anchor ${id}`);
  }
  assert.ok(html.includes(brand.download));
  assert.ok(html.includes(`v${brand.version}`));
});

test('build fails when an include target is missing', () => {
  const dir = mkdtempSync(join(tmpdir(), 'fl-build-'));
  mkdirSync(join(dir, 'src/sections'), { recursive: true });
  writeFileSync(join(dir, 'src/brand.json'), '{}');
  writeFileSync(join(dir, 'src/index.template.html'), '<!doctype html>\n<!-- @include-file:sections/missing.html -->\n');
  const r = run('python3', [join(root, 'tools/build.py'), '--root', dir, '--out', join(dir, 'out.html')]);
  assert.notEqual(r.status, 0);
});

test('build fails when a JS include contains a closing script tag', () => {
  const dir = mkdtempSync(join(tmpdir(), 'fl-build-'));
  mkdirSync(join(dir, 'src/js'), { recursive: true });
  writeFileSync(join(dir, 'src/brand.json'), '{}');
  writeFileSync(join(dir, 'src/index.template.html'), '<!doctype html>\n<script>\n/* @include-file:js/a.js */\n</script>\n');
  writeFileSync(join(dir, 'src/js/a.js'), 'const x = "</script>";\n');
  const r = run('python3', [join(root, 'tools/build.py'), '--root', dir, '--out', join(dir, 'out.html')]);
  assert.notEqual(r.status, 0);
});

test('check rejects resources hidden behind a closing angle bracket in an attribute', () => {
  const dir = mkdtempSync(join(tmpdir(), 'fl-check-'));
  const file = join(dir, 'sneaky.html');
  writeFileSync(file, [
    '<!doctype html>',
    '<html lang="zh-CN">',
    '<head>',
    '<meta charset="utf-8">',
    '<meta name="viewport" content="width=device-width, initial-scale=1">',
    '<title>sneaky</title>',
    '<meta name="description" content="attribute values containing a closing angle bracket">',
    '</head>',
    '<body>',
    '<img alt="a > b" src="https://evil.example/x.png">',
    '<script src="a>b.js"></script>',
    '</body>',
    '</html>',
    '',
  ].join('\n'));
  const r = run('python3', ['tools/check.py', file]);
  assert.notEqual(r.status, 0, r.stdout + r.stderr);
  assert.match(r.stdout, /<img src> host is not allowed: evil\.example/);
  assert.match(r.stdout, /<script src> is not allowed/);
});
