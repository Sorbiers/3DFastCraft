// A tool's panel, drawn from the server's description alone: nothing here knows what a texture is.
// A tool with a little to set goes in the bar, and one with a lot at the side.
import { element, picture, switchOf } from './elements.js';

let groups = 0;

const tidy = n => Number.isFinite(+n) && n !== '' ? String(Math.round(+n * 1e4) / 1e4) : n;
const NUMBERS = ['length', 'angle', 'number'];
const plain = text => text.trim().replace(',', '.');

export class ToolForm {
  /** `run` is given a command, and `set` a field's id and what it is to be. */
  constructor(bar, side, { run, set }) {
    Object.assign(this, { bar, side, run, set });
    this.shape = '';
    for (const form of [bar, side]) {
      form.onsubmit = e => {
        e.preventDefault();
        document.activeElement?.blur();
        // A panel's own buttons are its own: only a tool without one is applied by Enter.
        if (this.tool?.apply) run('apply');
      };
    }
  }

  show(tool, busy) {
    // What only the handles in the view set has nothing to be drawn.
    if (tool) tool = { ...tool, wide: tool.wide || !!this.allWide, fields: tool.fields.filter(f => f.kind !== 'hidden') };
    this.tool = tool;
    this.bar.hidden = !tool || tool.wide;
    this.side.hidden = !tool?.wide;
    if (!tool) {
      this.shape = '';
      this.bar.replaceChildren();
      this.side.replaceChildren();
      return;
    }

    const wanted = tool.id + tool.title + tool.wide + tool.fields.map(f =>
      [f.id, f.kind, f.row, f.unit ?? '', f.choices?.map(c => c.picture ?? '').join() ?? '', f.kind === 'note' ? '' : f.label].join()).join(';');
    if (wanted !== this.shape) {
      this.shape = wanted;
      this.build(tool);
    }
    this.fill(tool, busy);
  }

  build(tool) {
    const form = tool.wide ? this.side : this.bar;
    (tool.wide ? this.bar : this.side).replaceChildren();
    this.parts = new Map();

    // A panel of the app's has its own buttons on it. The other tools' are these two.
    const buttons = tool.id === 'panel' ? [] : [
      element('button', { type: 'button', textContent: tool.apply ? 'Cancel' : 'Done', onclick: () => this.run('cancel') }),
      ...(tool.apply ? [element('button', { type: 'submit', textContent: tool.apply })] : [])];
    this.summary = element('p', { className: 'summary' });

    const rows = [];
    let last = null, tiles = null;
    const place = (made, row) => {
      if (row && last?.row === row) last.e.append(made);
      else if (row) rows.push((last = { row, e: element('div', { className: 'line' }, made) }).e);
      else { last = null; rows.push(made); }
    };
    for (const field of tool.fields) {
      const made = this.part(field);
      // Pictured choices one after another are one setting, on one grid.
      if (field.picture) {
        if (tiles?.row !== field.row) { tiles = { row: field.row, e: element('div', { className: 'tiles' }) }; place(tiles.e, field.row); }
        tiles.e.append(made);
        this.even(tiles.e);
        continue;
      }
      tiles = null;
      place(made, field.row);
    }

    if (tool.wide) form.replaceChildren(element('h2', { textContent: tool.title }), this.summary, ...rows,
      ...(buttons.length ? [element('div', { className: 'line' }, ...buttons.reverse())] : []));
    else form.replaceChildren(...buttons, ...rows, this.summary);
  }

  /** As many to a line as fit under each other, and lines as even as they come: four long names go two and two. */
  even(tiles) {
    const all = [...tiles.children], longest = Math.max(...all.map(t => t.textContent.length));
    const fit = longest > 12 ? 2 : longest > 8 ? 3 : 4, lines = Math.ceil(all.length / fit);
    tiles.style.setProperty('--across', Math.ceil(all.length / lines));
  }

  tile(kind, name, label, names, chosen) {
    const input = element('input', { type: kind === 'check' ? 'checkbox' : 'radio', name, onchange: () => chosen(input) });
    return { input, e: element('label', { className: 'tile' }, input, picture(names), element('span', { textContent: label })) };
  }

  part(field) {
    const keep = (e, input = e) => { this.parts.set(field.id, { e, input }); return e; };
    const { id, kind } = field;

    if (kind === 'note') return keep(element(field.value === 'heading' ? 'h3' : 'p', {}));
    if (kind === 'button') return keep(element('button', { type: 'button', textContent: field.label, onclick: () => this.press(id) }));

    let input;
    if (field.picture) {
      const made = this.tile(kind, '', field.label, field.picture, input => this.set(id, String(input.checked)));
      return keep(made.e, made.input);
    }
    if (kind === 'choice' && field.choices.some(c => c.picture)) {
      const name = `tiles-${++groups}`, tiles = element('div', { className: 'tiles' }), inputs = new Map();
      for (const c of field.choices) {
        const made = this.tile('radio', name, c.label, c.picture ?? '- -', () => this.set(id, c.id));
        inputs.set(c.id, made.input);
        tiles.append(made.e);
      }
      tiles.setAttribute('role', 'radiogroup');
      tiles.setAttribute('aria-label', field.label);
      this.even(tiles);
      const e = element('div', { className: 'line named' }, element('span', { textContent: field.label }), tiles);
      this.parts.set(id, { e, inputs });
      return e;
    }
    if (kind === 'choice') {
      input = element('select', { onchange: () => this.set(id, input.value) }, ...field.choices.map(c => element('option', { value: c.id, textContent: c.label })));
    } else if (kind === 'check' || kind === 'radio') {
      input = element('input', { type: kind === 'check' ? 'checkbox' : 'radio', onchange: () => this.set(id, String(input.checked)) });
    } else if (kind === 'slider') {
      input = element('input', { type: 'range', min: field.min, max: field.max, step: field.step || 'any', oninput: () => this.soon(id, () => input.value, 120) });
    } else if (kind === 'text') {
      input = element('input', { type: 'text', autocomplete: 'off', className: 'text', oninput: () => this.soon(id, () => input.value, 350) });
    } else {
      input = element('input', { type: 'text', inputMode: 'decimal', autocomplete: 'off', onchange: () => this.set(id, plain(input.value)) });
    }
    // An axis letter before its box takes no more room than it needs, so X, Y and Z stand on one line.
    const label = element('label', { className: field.row && field.label.length < 2 ? `${kind} letter` : kind });
    if (kind === 'check') return keep(switchOf(input, field.label), input);
    if (kind === 'radio') label.append(input, field.label);
    else label.append(element('span', { textContent: field.label }), input, ...(field.unit ? [element('small', { textContent: field.unit })] : []));
    return keep(label, input);
  }

  press(id) {
    // What is still in a box is the panel's before the button is: leaving the box sends it.
    document.activeElement?.blur();
    this.set(id, '');
  }

  /** Not on every step of a drag or every letter: each is a preview made again on the server. */
  soon(id, value, wait) {
    this.waiting ??= new Map();
    if (this.waiting.has(id)) clearTimeout(this.waiting.get(id));
    this.waiting.set(id, setTimeout(() => { this.waiting.delete(id); this.set(id, value()); }, wait));
  }

  fill(tool, busy) {
    this.summary.textContent = tool.summary;
    this.summary.hidden = !tool.summary;
    for (const field of tool.fields) {
      const { e, input, inputs } = this.parts.get(field.id);
      if (field.tip) e.title = field.tip;
      if (field.kind === 'note') { e.textContent = field.label; continue; }
      if (inputs) {
        for (const [value, tile] of inputs) { tile.checked = value === field.value; tile.disabled = busy || !field.enabled; }
        // Which half is which changes with the way the plane is turned.
        field.choices.forEach((c, i) => { e.lastElementChild.children[i].lastElementChild.textContent = c.label; });
        continue;
      }
      input.disabled = busy || !field.enabled;
      if (field.kind === 'button') continue;
      if (field.kind === 'check' || field.kind === 'radio') input.checked = field.value;
      else if (field.kind === 'choice') input.value = field.value;
      else if (field.kind === 'slider' && !this.waiting?.has(field.id)) Object.assign(input, { min: field.min, max: field.max, value: field.value });
      else if (input !== document.activeElement && !this.waiting?.has(field.id)) input.value = NUMBERS.includes(field.kind) ? tidy(field.value) : field.value;
    }
    const apply = (tool.wide ? this.side : this.bar).querySelector('[type=submit]');
    if (apply) apply.disabled = !tool.ready || busy;
  }
}
