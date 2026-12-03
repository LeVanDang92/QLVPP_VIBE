import { mkdir, mkdtemp, realpath, rename, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { generateFromConfig } from 'ng-openapi';

const { values } = parseArgs({ options: { input: { type: 'string' } } });
const input = values.input ?? 'https://localhost:7081/openapi/v1.json';
const workspace = await realpath(fileURLToPath(new URL('../', import.meta.url)));
const cache = new URL('../.angular/', import.meta.url);
const outputParent = new URL('../src/app/core/api/', import.meta.url);

await mkdir(cache, { recursive: true });
await mkdir(outputParent, { recursive: true });
const cachePath = await realpath(cache);
const outputPath = await realpath(outputParent);
if (
  cachePath !== join(workspace, '.angular') ||
  outputPath !== join(workspace, 'src', 'app', 'core', 'api')
) {
  throw new Error('API client output and cache must be inside the Angular workspace.');
}
const working = await mkdtemp(join(cachePath, 'api-client-'));
const generated = join(outputPath, 'generated');
const previous = join(working, 'previous');
const next = join(working, 'next');
let backedUp = false;

try {
  const result = await generateFromConfig({
    input,
    output: next,
    options: { dateType: 'string', enumStyle: 'union' },
  });

  try {
    await rename(generated, previous);
    backedUp = true;
  } catch (error) {
    if (error.code !== 'ENOENT') throw error;
  }
  await rename(next, generated);
  backedUp = false;

  console.log(`Generated ${result.filesWritten.length} files in src/app/core/api/generated.`);
  for (const warning of new Set(result.warnings)) console.warn(warning);
} finally {
  if (backedUp) await rename(previous, generated);
  await rm(working, { recursive: true });
}
