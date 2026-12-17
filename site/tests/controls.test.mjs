/* Unit tests for FL.controls: the schema, the pure applyValue helper and the
   binding between the rendered controls and a stage controller. The binding
   tests run against a tiny fake DOM and a headless stage, so they need no
   browser; the real rendering is covered by tests/e2e.py. */
import test from 'node:test';
import assert from 'node:assert/strict';
import '../src/js/lyric-engine.js';
import '../src/js/demo-data.js';
import '../src/js/stage.js';
import '../src/js/controls.js';

const { controls, data, stage } = globalThis.FL;

/* The schema table of the Task 4 brief, verbatim: group, id, label, type, key. */
const EXPECTED = [
  ['外观', 'color-mode', '颜色模式', 'segmented', 'colorMode'],
  ['外观', 'palette', '色板', 'segmented', 'palette'],
  ['外观', 'font-size', '字号', 'range', 'fontSize'],
  ['外观', 'outline', '描边', 'checkbox', 'outlineEnabled'],
  ['外观', 'outline-color', '描边颜色', 'color', 'outlineColor'],
  ['外观', 'glow', '光晕', 'range', 'glowStrength'],
  ['外观', 'size-mode', '随机字号', 'segmented', 'fontSizeVariationMode'],
  ['外观', 'size-variation', '随机幅度', 'range', 'fontSizeVariation'],
  ['动效', 'perspective', '3D 透视', 'checkbox', 'perspective3D'],
  ['动效', 'perspective-strength', '透视强度', 'range', 'perspectiveStrength'],
  ['动效', 'entrance-elastic', '弹性缩放', 'checkbox', 'entrance.elastic'],
  ['动效', 'entrance-rotate', '旋转翻转', 'checkbox', 'entrance.rotate'],
  ['动效', 'entrance-flyin', '随机飞入', 'checkbox', 'entrance.flyIn'],
  ['动效', 'entrance-glow', '彩色光晕', 'checkbox', 'entrance.colorGlow'],
  ['动效', 'motion-mode', '运动模式', 'segmented', 'motionMode'],
  ['动效', 'float-amplitude', '漂浮幅度', 'range', 'floatAmplitude'],
  ['动效', 'exit-effects', '退场效果', 'checkbox-group', 'exitEffects'],
  ['动效', 'glitch-burst', '显示期故障抽动', 'checkbox', 'glitchBurst'],
  ['动效', 'glitch-interval', '抽动间隔（秒）', 'range', 'glitchIntervalSeconds'],
  ['动效', 'glitch-persistent', '常驻故障质感', 'checkbox', 'glitchPersistent'],
  ['动效', 'music-reactive', '音乐律动', 'checkbox', 'musicReactive'],
  ['动效', 'music-intensity', '律动强度', 'range', 'musicReactiveIntensity'],
  ['系统', 'max-lines', '同屏句数', 'range', 'maxVisibleLines'],
  ['系统', 'translation', '显示翻译', 'checkbox', 'showTranslation'],
  ['系统', 'reset', '重置为默认', 'button', null],
];

/* id -> [min, max, step] for every range control. */
const RANGES = {
  'font-size': [36, 120, 2],
  glow: [0, 1, 0.05],
  'size-variation': [0, 0.3, 0.01],
  'perspective-strength': [0, 1, 0.05],
  'float-amplitude': [0, 16, 1],
  'glitch-interval': [3, 15, 1],
  'music-intensity': [0, 0.3, 0.01],
  'max-lines': [1, 5, 1],
};

/* id -> [[value, label], ...] for every segmented control. */
const SEGMENTED = {
  'color-mode': [['single', '单色'], ['random', '随机'], ['gradient', '渐变']],
  palette: [['neon', '霓虹'], ['candy', '糖果'], ['cool', '冷光'], ['warm', '暖阳']],
  'size-mode': [['off', '关'], ['wholeLine', '整句'], ['perCharacter', '逐字']],
  'motion-mode': [['wholeLine', '整句'], ['perCharacter', '逐字']],
};

function readPath(config, key) {
  return key.split('.').reduce((cursor, part) => (
    cursor && typeof cursor === 'object' ? cursor[part] : undefined
  ), config);
}

function deepFreeze(value) {
  if (value && typeof value === 'object' && !Object.isFrozen(value)) {
    Object.freeze(value);
    Object.values(value).forEach(deepFreeze);
  }
  return value;
}

function defaults() {
  return structuredClone(data.defaults);
}

/* ------------------------------------------------------------------ */
/* 1. Schema                                                          */
/* ------------------------------------------------------------------ */

test('the schema holds exactly the 25 controls of the brief, in order', () => {
  assert.ok(Array.isArray(controls.schema));
  assert.equal(controls.schema.length, 25);
  const actual = controls.schema.map((item) => [
    item.group, item.id, item.label, item.type, item.key ?? null,
  ]);
  assert.deepEqual(actual, EXPECTED);
});

test('every schema key names a field of the product defaults', () => {
  const defaultsConfig = data.defaults;
  for (const item of controls.schema) {
    if (item.type === 'button') {
      assert.ok(!('key' in item), `${item.id} is a button and needs no key`);
      continue;
    }
    assert.notEqual(readPath(defaultsConfig, item.key), undefined,
      `${item.id} points at ${item.key}, which is missing from FL.data.defaults`);
  }
});

test('range controls carry the documented minimum, maximum and step', () => {
  const ranges = controls.schema.filter((item) => item.type === 'range');
  assert.deepEqual(ranges.map((item) => item.id).sort(), Object.keys(RANGES).sort());
  for (const item of ranges) {
    const [min, max, step] = RANGES[item.id];
    assert.equal(item.min, min, `${item.id} min`);
    assert.equal(item.max, max, `${item.id} max`);
    assert.equal(item.step, step, `${item.id} step`);
  }
});

test('segmented controls carry the documented values and labels', () => {
  const segmented = controls.schema.filter((item) => item.type === 'segmented');
  assert.deepEqual(segmented.map((item) => item.id).sort(), Object.keys(SEGMENTED).sort());
  for (const item of segmented) {
    assert.deepEqual(item.options.map((option) => [option.value, option.label]),
      SEGMENTED[item.id], item.id);
  }
});

test('the exit effect group offers the nine effects of FL.data.exitEffects', () => {
  const item = controls.schema.find((entry) => entry.id === 'exit-effects');
  assert.equal(item.type, 'checkbox-group');
  assert.deepEqual(item.options.map((option) => option.value),
    data.exitEffects.map((effect) => effect.id));
  assert.deepEqual(item.options.map((option) => option.label),
    data.exitEffects.map((effect) => effect.label));
});

/* ------------------------------------------------------------------ */
/* 2. applyValue                                                      */
/* ------------------------------------------------------------------ */

test('applyValue leaves a frozen configuration alone and returns a new object', () => {
  const config = deepFreeze(defaults());
  const snapshot = JSON.stringify(config);
  const next = controls.applyValue(config, 'fontSize', 72);
  assert.equal(next.fontSize, 72);
  assert.notEqual(next, config);
  assert.equal(JSON.stringify(config), snapshot);
  assert.equal(config.fontSize, data.defaults.fontSize);
});

test('applyValue writes a nested key without touching the original', () => {
  const config = deepFreeze(defaults());
  const next = controls.applyValue(config, 'entrance.elastic', false);
  assert.equal(next.entrance.elastic, false);
  assert.equal(next.entrance.rotate, true);
  assert.equal(next.entrance.flyIn, true);
  assert.equal(next.entrance.colorGlow, true);
  assert.equal(config.entrance.elastic, true);
  assert.notEqual(next.entrance, config.entrance);
});

test('applyValue keeps every other field of the configuration', () => {
  const config = defaults();
  const next = controls.applyValue(config, 'entrance.flyIn', false);
  const expected = defaults();
  expected.entrance.flyIn = false;
  assert.deepEqual(next, expected);
});

test('applyValue falls back to fade when the exit effect list is empty', () => {
  const config = defaults();
  const next = controls.applyValue(config, 'exitEffects', []);
  assert.deepEqual(next.exitEffects, ['fade']);
  assert.deepEqual(config.exitEffects, data.defaults.exitEffects);
  assert.notEqual(next.exitEffects, config.exitEffects);
});

test('applyValue falls back to fade when the exit effect list is unusable', () => {
  const config = defaults();
  for (const value of [null, undefined, 'dust', 0, [null, 7, '']]) {
    assert.deepEqual(controls.applyValue(config, 'exitEffects', value).exitEffects, ['fade'],
      JSON.stringify(value));
  }
  assert.deepEqual(controls.applyValue(config, 'exitEffects', ['dust', 3, 'floatUp']).exitEffects,
    ['dust', 'floatUp']);
});

test('applyValue never shares an array with the configuration it copies', () => {
  const config = defaults();
  const next = controls.applyValue(config, 'fontSize', 40);
  next.exitEffects.push('shrink');
  assert.deepEqual(config.exitEffects, data.defaults.exitEffects);
});

/* ------------------------------------------------------------------ */
/* 3. Binding (fake DOM + headless stage)                             */
/* ------------------------------------------------------------------ */

/** A DOM node with just the surface createControls uses. */
class FakeNode {
  constructor(tagName) {
    this.tagName = String(tagName).toUpperCase();
    this.attributes = {};
    this.children = [];
    this.parentNode = null;
    this.listeners = {};
    this.className = '';
    this.type = '';
    this.value = '';
    this.checked = false;
    this.min = '';
    this.max = '';
    this.step = '';
    this._text = '';
  }

  get textContent() {
    return this.children.length ? this.children.map((child) => child.textContent).join('') : this._text;
  }

  set textContent(value) {
    this.children = [];
    this._text = String(value);
  }

  /* The id property reflects its attribute, as it does in a document. */
  get id() {
    return this.getAttribute('id') || '';
  }

  set id(value) {
    this.setAttribute('id', value);
  }

  setAttribute(name, value) {
    this.attributes[name] = String(value);
  }

  getAttribute(name) {
    return Object.prototype.hasOwnProperty.call(this.attributes, name) ? this.attributes[name] : null;
  }

  hasAttribute(name) {
    return Object.prototype.hasOwnProperty.call(this.attributes, name);
  }

  appendChild(child) {
    child.parentNode = this;
    this.children.push(child);
    return child;
  }

  addEventListener(type, handler) {
    (this.listeners[type] = this.listeners[type] || []).push(handler);
  }

  dispatch(type) {
    const event = { type, target: this };
    for (const handler of (this.listeners[type] || []).slice()) {
      handler(event);
    }
  }

  /** What a browser does when the element is activated. */
  click() {
    if (this.tagName === 'INPUT' && this.type === 'checkbox') {
      this.checked = !this.checked;
    }
    this.dispatch('click');
    if (this.tagName === 'INPUT' && this.type === 'checkbox') {
      this.dispatch('change');
    }
  }

  querySelectorAll(selector) {
    const attribute = /^\[([a-zA-Z-]+)(?:="([^"]*)")?\]$/.exec(selector);
    const matches = attribute
      ? (node) => node.hasAttribute(attribute[1]) &&
        (attribute[2] === undefined || node.getAttribute(attribute[1]) === attribute[2])
      : (node) => node.tagName === selector.toUpperCase();
    const found = [];
    const walk = (node) => {
      for (const child of node.children) {
        if (matches(child)) {
          found.push(child);
        }
        walk(child);
      }
    };
    walk(this);
    return found;
  }

  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  }
}

function fakeDocument() {
  return { createElement: (tagName) => new FakeNode(tagName) };
}

/** A headless stage plus a panel bound to it. */
function createPanel() {
  const controller = stage.createStage(null, {
    config: defaults(),
    lyrics: data.lyrics,
    track: data.demoTrack,
    seed: 7,
  });
  const container = new FakeNode('div');
  container.ownerDocument = fakeDocument();
  const panel = controls.createControls(container, controller);
  const find = (id) => {
    const found = container.querySelectorAll(`[data-control="${id}"]`);
    assert.equal(found.length, 1, `expected one element for data-control="${id}"`);
    return found[0];
  };
  const option = (id, value) => {
    const group = find(id);
    const found = group.querySelectorAll(`[data-value="${value}"]`);
    assert.equal(found.length, 1, `expected one option ${value} in ${id}`);
    return found[0];
  };
  return { controller, container, panel, find, option };
}

test('createControls renders one element per schema entry', () => {
  const { container, panel } = createPanel();
  assert.ok(panel, 'createControls returns a handle');
  const rendered = container.querySelectorAll('[data-control]');
  assert.deepEqual(rendered.map((node) => node.getAttribute('data-control')),
    controls.schema.map((item) => item.id));
  assert.equal(container.querySelectorAll('button').length, 13); // 12 segmented + reset
  assert.equal(container.querySelectorAll('[role="group"]').length, 3 + 4 + 1);
});

test('a checkbox writes through to the stage and follows the config event back', () => {
  const { controller, find } = createPanel();
  const box = find('music-reactive');
  assert.equal(box.type, 'checkbox');
  assert.equal(box.checked, false);

  box.click();
  assert.equal(controller.getConfig().musicReactive, true);
  assert.equal(box.checked, true);

  controller.setConfig({ musicReactive: false });
  assert.equal(box.checked, false);

  controller.setConfig({ musicReactive: true });
  assert.equal(box.checked, true);
});

test('a segmented option writes its value and shows the pressed state', () => {
  const { controller, option } = createPanel();
  const gradient = option('color-mode', 'gradient');
  assert.equal(gradient.getAttribute('aria-pressed'), 'false');

  gradient.click();
  assert.equal(controller.getConfig().colorMode, 'gradient');
  assert.equal(gradient.getAttribute('aria-pressed'), 'true');
  assert.equal(option('color-mode', 'single').getAttribute('aria-pressed'), 'false');

  controller.setConfig({ palette: 'warm' });
  assert.equal(option('palette', 'warm').getAttribute('aria-pressed'), 'true');
  assert.equal(option('palette', 'neon').getAttribute('aria-pressed'), 'false');
});

test('a range writes a number and shows the clamped value that comes back', () => {
  const { controller, find } = createPanel();
  const input = find('font-size');
  assert.equal(input.type, 'range');
  assert.equal(input.min, '36');
  assert.equal(input.max, '120');
  assert.equal(input.step, '2');
  assert.equal(input.value, '56');

  input.value = '72';
  input.dispatch('input');
  assert.equal(controller.getConfig().fontSize, 72);

  /* The stage clamps out-of-range values; the control shows what it got. */
  controller.setConfig({ fontSize: 500 });
  assert.equal(controller.getConfig().fontSize, 120);
  assert.equal(input.value, '120');
});

test('a colour input writes a hex string', () => {
  const { controller, find } = createPanel();
  const input = find('outline-color');
  assert.equal(input.type, 'color');
  assert.equal(input.value, '#0000ff');

  input.value = '#ff5cd6';
  input.dispatch('input');
  assert.equal(controller.getConfig().outlineColor, '#ff5cd6');
});

test('a short hex colour from the stage still reaches the colour input', () => {
  const { controller, find } = createPanel();
  const input = find('outline-color');
  const readout = input.parentNode.children.find((node) => node.className === 'control-value');

  controller.setConfig({ outlineColor: '#0af' });
  assert.equal(input.value, '#00aaff');
  assert.equal(readout.textContent, '#0AF');

  controller.setConfig({ outlineColor: '#123456' });
  assert.equal(input.value, '#123456');
  assert.equal(readout.textContent, '#123456');
});

test('a control that cannot follow the stage is reported and blocks no other', () => {
  const { controller, find, option } = createPanel();
  const broken = option('palette', 'neon');
  broken.setAttribute = () => {
    throw new Error('this control is broken');
  };

  const original = console.error;
  const reported = [];
  console.error = (...args) => reported.push(args);
  try {
    controller.setConfig({ palette: 'candy', musicReactive: true });
  } finally {
    console.error = original;
  }

  assert.equal(reported.length, 1);
  assert.match(String(reported[0][0]), /FL\.controls/);
  /* The syncers after the broken one still ran. */
  assert.equal(find('music-reactive').checked, true);
  assert.equal(controller.getConfig().palette, 'candy');
});

test('the exit effect group falls back to fade when the last box is cleared', () => {
  const { controller, find } = createPanel();
  const group = find('exit-effects');
  const boxes = group.querySelectorAll('input');
  assert.equal(boxes.length, 9);
  assert.deepEqual(boxes.filter((box) => box.checked).map((box) => box.value),
    data.defaults.exitEffects);

  for (const box of boxes.filter((entry) => entry.checked)) {
    box.click();
  }
  assert.deepEqual(controller.getConfig().exitEffects, ['fade']);
  assert.deepEqual(boxes.filter((box) => box.checked).map((box) => box.value), ['fade']);

  boxes.find((box) => box.value === 'shrink').click();
  assert.deepEqual(controller.getConfig().exitEffects, ['fade', 'shrink']);
});

test('the reset button restores the defaults on the stage and in the controls', () => {
  const { controller, find, option } = createPanel();
  find('music-reactive').click();
  option('palette', 'candy').click();
  find('max-lines').value = '5';
  find('max-lines').dispatch('input');
  assert.equal(controller.getConfig().maxVisibleLines, 5);

  find('reset').click();
  assert.deepEqual(controller.getConfig(), data.defaults);
  assert.equal(find('music-reactive').checked, false);
  assert.equal(option('palette', 'neon').getAttribute('aria-pressed'), 'true');
  assert.equal(find('max-lines').value, '2');
});

test('every control is reachable by keyboard through a native element', () => {
  const { container } = createPanel();
  const allowed = new Set(['BUTTON', 'INPUT']);
  for (const node of container.querySelectorAll('[data-control]')) {
    const name = node.getAttribute('data-control');
    if (node.getAttribute('role') === 'group') {
      /* A group of options: every option is a native button or input. */
      assert.ok(node.children.length > 0, `${name} has no options`);
      for (const option of node.children) {
        /* A checkbox is wrapped in its label; the label is what is clicked. */
        const native = option.tagName === 'LABEL' ? option.children[0] : option;
        assert.ok(native && allowed.has(native.tagName), `${name} holds a ${option.tagName}`);
      }
    } else {
      assert.ok(allowed.has(node.tagName), `${name} is a ${node.tagName}`);
    }
  }
  const named = (group) => group.getAttribute('aria-label') ||
    container.querySelectorAll(`[id="${group.getAttribute('aria-labelledby')}"]`).length === 1;
  const groups = container.querySelectorAll('[role="group"]');
  assert.equal(groups.length, 8);
  for (const group of groups) {
    assert.ok(named(group), 'every group has an accessible name');
  }
  const labelled = container.querySelectorAll('label');
  const single = controls.schema.filter(
    (item) => ['range', 'checkbox', 'color'].includes(item.type)).length;
  assert.equal(labelled.length, single + data.exitEffects.length);
  for (const label of labelled) {
    const target = label.getAttribute('for');
    if (target) {
      assert.equal(container.querySelectorAll(`[id="${target}"]`).length, 1, `label for ${target}`);
    } else {
      assert.equal(label.children[0].tagName, 'INPUT');
    }
  }
});

test('destroy stops the binding and empties the container', () => {
  const { controller, container, panel, option } = createPanel();
  const candy = option('palette', 'candy');
  panel.destroy();
  assert.equal(container.children.length, 0);
  assert.equal(container.querySelectorAll('[data-control]').length, 0);
  controller.setConfig({ palette: 'candy' });
  /* Nothing is listening any more, and nothing throws. */
  assert.equal(candy.getAttribute('aria-pressed'), 'false');
});

test('createControls refuses a container or a stage it cannot use', () => {
  assert.equal(controls.createControls(null, {}), null);
  assert.equal(controls.createControls(new FakeNode('div'), null), null);
  assert.equal(controls.createControls(new FakeNode('div'), {}), null);
});
