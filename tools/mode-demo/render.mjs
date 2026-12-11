import {spawnSync} from 'node:child_process';
import {copyFileSync, mkdirSync, mkdtempSync} from 'node:fs';
import {join} from 'node:path';
import {fileURLToPath} from 'node:url';

const project = fileURLToPath(new URL('.', import.meta.url));
const temporaryRoot = join(project, '../../tmp');
const media = join(project, '../../TaskbarLyrics.App/Web/Settings/media');
const cli = join(project, 'node_modules/@remotion/cli/remotion-cli.js');
const demos = [['embedded', 216], ['floating', 296]];

mkdirSync(temporaryRoot, {recursive: true});
const rendered = mkdtempSync(join(temporaryRoot, 'mode-demo-'));

function remotion(command, mode, output, options) {
  const result = spawnSync(process.execPath, [
    cli, command, 'src/index.tsx', mode, join(rendered, output),
    ...options, ...process.argv.slice(2),
  ], {
    cwd: project,
    stdio: 'inherit',
    env: {...process.env, TEMP: rendered, TMP: rendered, TMPDIR: rendered},
  });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`Remotion could not ${command} ${mode}`);
}

for (const [mode, posterFrame] of demos) {
  remotion('render', mode, `${mode}.mp4`, [
    '--codec=h264',
    '--image-format=png',
    '--pixel-format=yuv420p',
    '--crf=14',
    '--muted',
  ]);
  remotion('still', mode, `${mode}-poster.png`, [`--frame=${posterFrame}`]);
}

for (const [mode] of demos) {
  for (const filename of [`${mode}.mp4`, `${mode}-poster.png`]) {
    copyFileSync(join(rendered, filename), join(media, filename));
  }
}
