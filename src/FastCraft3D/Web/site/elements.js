// The few things every part of the page makes elements with.
import { ICONS } from './icons.js';

export const $ = id => document.getElementById(id);

export const element = (tag, properties = {}, ...children) => {
  const e = Object.assign(document.createElement(tag), properties);
  e.append(...children);
  return e;
};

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
