// The few things every part of the page makes elements with.
import { ICONS } from './icons.js';
import { PICTURES } from './pictures.js';

export const $ = id => document.getElementById(id);

export const element = (tag, properties = {}, ...children) => {
  const e = Object.assign(document.createElement(tag), properties);
  e.append(...children);
  return e;
};

const SVG = 'http://www.w3.org/2000/svg';
/** The drawing on a choice: "PlaneX Block" is a solid part and the lines over it, either of them "-" for none. */
export const picture = names => {
  const svg = document.createElementNS(SVG, 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('class', 'picture-of');
  svg.setAttribute('aria-hidden', 'true');
  names.split(' ').forEach((name, i) => {
    if (!PICTURES[name]) return;
    const path = document.createElementNS(SVG, 'path');
    path.setAttribute('d', PICTURES[name]);
    path.setAttribute('class', i ? 'lines' : 'solid');
    svg.append(path);
  });
  return svg;
};

/** A switch: its words, the pill and On or Off after it, which the style draws. */
export const switchOf = (input, words) => element('label', { className: 'check' }, element('span', { textContent: words }), input);

/** One of the app's own icons, by its name in View/Icons.xaml. */
export const icon = name => {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', name.startsWith('Row') ? '0 0 16 16' : '0 0 24 24');
  svg.setAttribute('class', 'icon');
  const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
  path.setAttribute('d', ICONS[name] ?? ICONS.Cube);
  svg.append(path);
  return svg;
};
