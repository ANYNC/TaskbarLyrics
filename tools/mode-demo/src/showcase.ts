import showcaseSvg from '../../../docs/images/promo/taskbarlyrics-dual-mode-showcase.svg?mode-demo-source';

const xlink = 'http://www.w3.org/1999/xlink';
const demoLyrics = ['向着风，奔赴山海', '让每一句，都留在此刻'];

function setDemoLyrics(layer: Element) {
  const [primary, secondary] = layer.querySelectorAll('text');
  primary.textContent = demoLyrics[0];
  primary.setAttribute('fill', '#f6f7f8');
  secondary.textContent = demoLyrics[1];
  secondary.setAttribute('fill', '#a9adb5');
  secondary.removeAttribute('fill-opacity');
}

function readShowcase() {
  const document = new DOMParser().parseFromString(showcaseSvg, 'image/svg+xml');
  const byId = (id: string) => {
    const element = document.getElementById(id);
    if (!element) throw new Error(`Missing SVG resource: ${id}`);
    return element;
  };

  const defs = document.querySelector('defs');
  if (!defs) throw new Error('Missing definitions in the showcase SVG');
  for (const id of [
    'cover-art-96', 'netease-mark', 'taskbar-word-scan', 'floating-word-scan',
    'wallpaper-left', 'wallpaper-right',
    'ambient-warm-left', 'ambient-cool-left', 'shaft-left',
    'ambient-warm-right', 'ambient-cool-right', 'shaft-right',
    'hero-ambient', 'hero-dusk-echo', 'frame-top-glow', 'shaft-feather',
    'micro-dots', 'dot-fade-left', 'dot-fade-right', 'dot-mask-left', 'dot-mask-right',
    'embedded-backdrop-blur', 'floating-backdrop-blur',
    'embedded-outer-shadow', 'floating-outer-shadow',
    'embedded-glass-clip', 'floating-glass-clip',
    'embedded-shadow-cutout', 'floating-shadow-cutout',
  ]) {
    document.getElementById(id)?.remove();
  }

  const taskbarCover = byId('taskbar-lyric-cover');
  taskbarCover.replaceChildren(taskbarCover.firstElementChild!);
  for (const use of Array.from(byId('taskbar-extension-rail').querySelectorAll('use'))) {
    const href = use.getAttributeNS(xlink, 'href') ?? use.getAttribute('href');
    if (href === '#icon-heart-liked') use.remove();
  }
  setDemoLyrics(byId('windows-taskbar'));
  setDemoLyrics(byId('floating-lyrics-band'));

  const embeddedDetails = byId('taskbar-track-details');
  const [embeddedTrack, embeddedArtist, embeddedProvider] = embeddedDetails.querySelectorAll('text');
  embeddedTrack.textContent = '示例歌曲';
  embeddedArtist.textContent = '示例歌手';
  embeddedDetails.querySelector('use')?.remove();
  embeddedProvider.remove();

  const [floatingTrack, floatingDetails] = byId('floating-track-details').querySelectorAll('text');
  floatingTrack.textContent = '示例歌曲';
  floatingDetails.textContent = '示例歌手 · 音乐播放器';

  for (const use of document.querySelectorAll('use')) {
    const href = use.getAttributeNS(xlink, 'href');
    if (href === '#cover-art-96') use.setAttributeNS(xlink, 'xlink:href', '#demo-tl-cover');
    if (href === '#icon-pause') use.setAttributeNS(xlink, 'xlink:href', '#demo-play');
  }

  const parts = [
    'taskbar-extension-rail',
    'taskbar-panel-group',
    'windows-taskbar',
    'floating-lyrics-band',
    'floating-controls-band',
    'floating-extension-rail',
  ].map((id) => {
    const element = byId(id);
    element.removeAttribute('transform');
    const markup = element.outerHTML;
    // Extract nested parts before their parent so each can move independently.
    element.remove();
    return markup;
  });

  const floatingPanel = byId('floating-panel-group');
  return {
    definitions: defs.innerHTML + parts.join(''),
    resizeGrip: floatingPanel.firstElementChild!.outerHTML,
  };
}

let showcase: ReturnType<typeof readShowcase> | undefined;

export function getShowcase() {
  showcase ??= readShowcase();
  return showcase;
}
