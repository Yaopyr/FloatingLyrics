/* Control panel of the playground: the schema that describes every control,
 * the pure applyValue helper, and the binding that renders the controls and
 * keeps them in step with a stage controller.
 *
 * Every control is a native element (button / input), so keyboard access and
 * the focus ring come for free. A change is written to the stage through
 * setConfig; the stage answers with a 'config' event, which is what updates
 * the display again. The controls keep no state of their own, so what they
 * show is always what the stage holds.
 */
(function (global) {
  'use strict';

  var FL = global.FL = global.FL || {};
  var controls = FL.controls = FL.controls || {};

  var ID_PREFIX = 'fl-control-';
  var GROUP_ID_PREFIX = 'fl-control-group-';

  /** The nine exit effects, as [{ value, label }] straight from the data. */
  function exitEffectOptions() {
    var list = FL.data && Array.isArray(FL.data.exitEffects) ? FL.data.exitEffects : [];
    return list.map(function (item) {
      return { value: item.id, label: item.label };
    });
  }

  /* group / id / label / type / key, plus the values a control offers.
   * Task 5 and Task 6 only read this list. */
  var SCHEMA = [
    { group: '外观', id: 'color-mode', label: '颜色模式', type: 'segmented', key: 'colorMode',
      options: [
        { value: 'single', label: '单色' },
        { value: 'random', label: '随机' },
        { value: 'gradient', label: '渐变' }
      ] },
    { group: '外观', id: 'palette', label: '色板', type: 'segmented', key: 'palette',
      options: [
        { value: 'neon', label: '霓虹' },
        { value: 'candy', label: '糖果' },
        { value: 'cool', label: '冷光' },
        { value: 'warm', label: '暖阳' }
      ] },
    { group: '外观', id: 'font-size', label: '字号', type: 'range', key: 'fontSize',
      min: 36, max: 120, step: 2 },
    { group: '外观', id: 'outline', label: '描边', type: 'checkbox', key: 'outlineEnabled' },
    { group: '外观', id: 'outline-color', label: '描边颜色', type: 'color', key: 'outlineColor' },
    { group: '外观', id: 'glow', label: '光晕', type: 'range', key: 'glowStrength',
      min: 0, max: 1, step: 0.05 },
    { group: '外观', id: 'size-mode', label: '随机字号', type: 'segmented',
      key: 'fontSizeVariationMode',
      options: [
        { value: 'off', label: '关' },
        { value: 'wholeLine', label: '整句' },
        { value: 'perCharacter', label: '逐字' }
      ] },
    { group: '外观', id: 'size-variation', label: '随机幅度', type: 'range', key: 'fontSizeVariation',
      min: 0, max: 0.3, step: 0.01 },

    { group: '动效', id: 'perspective', label: '3D 透视', type: 'checkbox', key: 'perspective3D' },
    { group: '动效', id: 'perspective-strength', label: '透视强度', type: 'range',
      key: 'perspectiveStrength', min: 0, max: 1, step: 0.05 },
    { group: '动效', id: 'entrance-elastic', label: '弹性缩放', type: 'checkbox', key: 'entrance.elastic' },
    { group: '动效', id: 'entrance-rotate', label: '旋转翻转', type: 'checkbox', key: 'entrance.rotate' },
    { group: '动效', id: 'entrance-flyin', label: '随机飞入', type: 'checkbox', key: 'entrance.flyIn' },
    { group: '动效', id: 'entrance-glow', label: '彩色光晕', type: 'checkbox', key: 'entrance.colorGlow' },
    { group: '动效', id: 'motion-mode', label: '运动模式', type: 'segmented', key: 'motionMode',
      options: [
        { value: 'wholeLine', label: '整句' },
        { value: 'perCharacter', label: '逐字' }
      ] },
    { group: '动效', id: 'float-amplitude', label: '漂浮幅度', type: 'range', key: 'floatAmplitude',
      min: 0, max: 16, step: 1 },
    { group: '动效', id: 'exit-effects', label: '退场效果', type: 'checkbox-group', key: 'exitEffects',
      options: exitEffectOptions() },
    { group: '动效', id: 'glitch-burst', label: '显示期故障抽动', type: 'checkbox', key: 'glitchBurst' },
    { group: '动效', id: 'glitch-interval', label: '抽动间隔（秒）', type: 'range',
      key: 'glitchIntervalSeconds', min: 3, max: 15, step: 1 },
    { group: '动效', id: 'glitch-persistent', label: '常驻故障质感', type: 'checkbox', key: 'glitchPersistent' },
    { group: '动效', id: 'music-reactive', label: '音乐律动', type: 'checkbox', key: 'musicReactive' },
    { group: '动效', id: 'music-intensity', label: '律动强度', type: 'range', key: 'musicReactiveIntensity',
      min: 0, max: 0.3, step: 0.01 },

    { group: '系统', id: 'max-lines', label: '同屏句数', type: 'range', key: 'maxVisibleLines',
      min: 1, max: 5, step: 1 },
    { group: '系统', id: 'translation', label: '显示翻译', type: 'checkbox', key: 'showTranslation' },
    { group: '系统', id: 'reset', label: '重置为默认', type: 'button' }
  ];

  controls.schema = SCHEMA;

  /* ---------------------------------------------------------------- */
  /* Pure helpers                                                     */
  /* ---------------------------------------------------------------- */

  function isFiniteNumber(value) {
    return typeof value === 'number' && isFinite(value);
  }

  /** Deep copy of plain data, so nothing is shared with the source. */
  function cloneValue(value) {
    if (Array.isArray(value)) {
      return value.map(cloneValue);
    }
    if (value && typeof value === 'object') {
      var copy = {};
      Object.keys(value).forEach(function (key) {
        copy[key] = cloneValue(value[key]);
      });
      return copy;
    }
    return value;
  }

  /** An empty (or unusable) exit effect list falls back to ['fade']. */
  function normalizeExitEffects(value) {
    var list = Array.isArray(value) ? value.filter(function (id) {
      return typeof id === 'string' && id.length > 0;
    }) : [];
    return list.length ? list : ['fade'];
  }

  /**
   * A copy of `config` with `key` set to `value`. Dotted keys reach into a
   * nested object ('entrance.elastic'). The input is never touched.
   */
  controls.applyValue = function (config, key, value) {
    var next = cloneValue(config && typeof config === 'object' ? config : {});
    var name = typeof key === 'string' ? key : '';
    if (!name) {
      return next;
    }
    var nextValue = name === 'exitEffects' ? normalizeExitEffects(value) : cloneValue(value);
    var parts = name.split('.');
    var cursor = next;
    for (var i = 0; i < parts.length - 1; i += 1) {
      var part = parts[i];
      if (!cursor[part] || typeof cursor[part] !== 'object') {
        cursor[part] = {};
      }
      cursor = cursor[part];
    }
    cursor[parts[parts.length - 1]] = nextValue;
    return next;
  };

  /** Read a dotted key out of a configuration. */
  function readValue(config, key) {
    var parts = String(key).split('.');
    var cursor = config;
    for (var i = 0; i < parts.length; i += 1) {
      if (!cursor || typeof cursor !== 'object') {
        return undefined;
      }
      cursor = cursor[parts[i]];
    }
    return cursor;
  }

  /** 0.05 -> 2, 1 -> 0: how many decimals a step needs on screen. */
  function decimalsOf(step) {
    var text = String(step);
    var dot = text.indexOf('.');
    return dot < 0 ? 0 : text.length - dot - 1;
  }

  var HEX_COLOR = /^#[0-9a-fA-F]{6}$/;
  var SHORT_HEX_COLOR = /^#[0-9a-fA-F]{3}$/;

  /** '#abc' -> '#aabbcc'; '' when the value is not a hex colour. */
  function expandHex(value) {
    var text = typeof value === 'string' ? value : '';
    if (SHORT_HEX_COLOR.test(text)) {
      return '#' + text.charAt(1) + text.charAt(1) + text.charAt(2) + text.charAt(2) +
        text.charAt(3) + text.charAt(3);
    }
    return HEX_COLOR.test(text) ? text : '';
  }

  /* ---------------------------------------------------------------- */
  /* DOM binding                                                      */
  /* ---------------------------------------------------------------- */

  function create(doc, tag, className) {
    var node = doc.createElement(tag);
    if (className) {
      node.className = className;
    }
    return node;
  }

  function span(doc, text, className) {
    var node = create(doc, 'span', className);
    node.textContent = text;
    return node;
  }

  /**
   * Render the controls into `container` and bind them to `stageController`.
   *
   * @param {Element} container host element of the panel
   * @param {Object} stageController a controller from FL.stage.createStage
   * @returns {Object|null} { destroy } or null when there is nothing to bind
   */
  controls.createControls = function (container, stageController) {
    if (!container || !stageController || typeof stageController.setConfig !== 'function' ||
      typeof stageController.getConfig !== 'function') {
      return null;
    }
    var doc = container.ownerDocument || global.document;
    var syncers = [];

    /** Write one value to the stage; the answer arrives as a config event. */
    function commit(key, value) {
      stageController.setConfig(controls.applyValue(stageController.getConfig(), key, value));
    }

    /* The visible name of a control. A label with `for` names its input; a
     * plain span names a group, which carries its own aria-label. */
    function buildLabel(item, forId) {
      var label = create(doc, forId ? 'label' : 'span', 'control-label');
      if (forId) {
        label.setAttribute('for', forId);
      }
      label.appendChild(span(doc, item.label));
      return label;
    }

    function buildRange(item) {
      var id = ID_PREFIX + item.id;
      var row = create(doc, 'div', 'control control-range');
      var field = create(doc, 'div', 'control-field');
      var input = create(doc, 'input');
      input.type = 'range';
      input.id = id;
      input.min = String(item.min);
      input.max = String(item.max);
      input.step = String(item.step);
      input.setAttribute('data-control', item.id);
      var readout = span(doc, '', 'control-value');
      readout.setAttribute('aria-hidden', 'true');
      field.appendChild(input);
      field.appendChild(readout);
      row.appendChild(buildLabel(item, id));
      row.appendChild(field);

      input.addEventListener('input', function () {
        commit(item.key, Number(input.value));
      });
      syncers.push(function (config) {
        var current = readValue(config, item.key);
        if (!isFiniteNumber(current)) {
          return;
        }
        input.value = String(current);
        readout.textContent = current.toFixed(decimalsOf(item.step));
      });
      return row;
    }

    function buildCheckbox(item) {
      var id = ID_PREFIX + item.id;
      var row = create(doc, 'div', 'control control-checkbox');
      var field = create(doc, 'div', 'control-field');
      var input = create(doc, 'input');
      input.type = 'checkbox';
      input.id = id;
      input.setAttribute('data-control', item.id);
      field.appendChild(input);
      row.appendChild(buildLabel(item, id));
      row.appendChild(field);

      input.addEventListener('change', function () {
        commit(item.key, input.checked);
      });
      syncers.push(function (config) {
        var current = readValue(config, item.key);
        if (typeof current !== 'boolean') {
          return;
        }
        input.checked = current;
      });
      return row;
    }

    function buildColor(item) {
      var id = ID_PREFIX + item.id;
      var row = create(doc, 'div', 'control control-color');
      var field = create(doc, 'div', 'control-field');
      var input = create(doc, 'input');
      input.type = 'color';
      input.id = id;
      input.setAttribute('data-control', item.id);
      var readout = span(doc, '', 'control-value');
      readout.setAttribute('aria-hidden', 'true');
      field.appendChild(input);
      field.appendChild(readout);
      row.appendChild(buildLabel(item, id));
      row.appendChild(field);

      input.addEventListener('input', function () {
        commit(item.key, input.value);
      });
      syncers.push(function (config) {
        var current = readValue(config, item.key);
        var hex = expandHex(current);
        if (!hex) {
          return;
        }
        /* A colour input only keeps a lowercase #rrggbb value. */
        input.value = hex.toLowerCase();
        readout.textContent = String(current).toUpperCase();
      });
      return row;
    }

    function buildSegmented(item) {
      var row = create(doc, 'div', 'control control-segmented');
      var group = create(doc, 'div', 'segmented');
      group.setAttribute('role', 'group');
      group.setAttribute('aria-label', item.label);
      group.setAttribute('data-control', item.id);
      var options = (item.options || []).map(function (option) {
        var button = create(doc, 'button', 'segmented-option');
        button.type = 'button';
        button.setAttribute('aria-pressed', 'false');
        button.setAttribute('data-value', option.value);
        button.appendChild(span(doc, option.label));
        button.addEventListener('click', function () {
          commit(item.key, option.value);
        });
        group.appendChild(button);
        return { button: button, value: option.value };
      });
      row.appendChild(buildLabel(item, ''));
      row.appendChild(group);

      syncers.push(function (config) {
        var current = readValue(config, item.key);
        options.forEach(function (entry) {
          entry.button.setAttribute('aria-pressed', entry.value === current ? 'true' : 'false');
        });
      });
      return row;
    }

    function buildCheckboxGroup(item) {
      var list = item.options && item.options.length ? item.options : exitEffectOptions();
      var row = create(doc, 'div', 'control control-checkgroup');
      var group = create(doc, 'div', 'control-checks');
      group.setAttribute('role', 'group');
      group.setAttribute('aria-label', item.label);
      group.setAttribute('data-control', item.id);
      var boxes = list.map(function (option) {
        var label = create(doc, 'label', 'control-check');
        var input = create(doc, 'input');
        input.type = 'checkbox';
        input.value = option.value;
        label.appendChild(input);
        label.appendChild(span(doc, option.label));
        group.appendChild(label);
        return { input: input, value: option.value };
      });
      row.appendChild(buildLabel(item, ''));
      row.appendChild(group);

      boxes.forEach(function (entry) {
        entry.input.addEventListener('change', function () {
          var picked = boxes.filter(function (candidate) {
            return candidate.input.checked;
          }).map(function (candidate) {
            return candidate.value;
          });
          commit(item.key, picked);
        });
      });
      syncers.push(function (config) {
        var current = readValue(config, item.key);
        if (!Array.isArray(current)) {
          return;
        }
        boxes.forEach(function (entry) {
          entry.input.checked = current.indexOf(entry.value) >= 0;
        });
      });
      return row;
    }

    function buildButton(item) {
      var row = create(doc, 'div', 'control control-button');
      var button = create(doc, 'button', 'btn control-reset');
      button.type = 'button';
      button.setAttribute('data-control', item.id);
      button.appendChild(span(doc, item.label));
      button.addEventListener('click', function () {
        stageController.resetConfig();
      });
      row.appendChild(button);
      return row;
    }

    var builders = {
      range: buildRange,
      checkbox: buildCheckbox,
      color: buildColor,
      segmented: buildSegmented,
      'checkbox-group': buildCheckboxGroup,
      button: buildButton
    };

    var groups = [];
    SCHEMA.forEach(function (item) {
      var group = null;
      for (var i = 0; i < groups.length; i += 1) {
        if (groups[i].name === item.group) {
          group = groups[i];
        }
      }
      if (!group) {
        var titleId = GROUP_ID_PREFIX + groups.length;
        var node = create(doc, 'div', 'control-group');
        node.setAttribute('role', 'group');
        node.setAttribute('aria-labelledby', titleId);
        var title = create(doc, 'h3', 'control-group-title');
        title.id = titleId;
        title.appendChild(span(doc, item.group));
        node.appendChild(title);
        group = { name: item.group, node: node };
        groups.push(group);
      }
      group.node.appendChild((builders[item.type] || buildButton)(item));
    });
    groups.forEach(function (group) {
      container.appendChild(group.node);
    });

    function sync(config) {
      for (var i = 0; i < syncers.length; i += 1) {
        try {
          syncers[i](config);
        } catch (error) {
          /* The stage swallows listener errors, so a control that cannot
           * follow would stay stale in silence. Keep the others in step and
           * say so. */
          if (global.console && typeof global.console.error === 'function') {
            global.console.error('FL.controls: a control could not follow the stage', error);
          }
        }
      }
    }

    var unsubscribe = typeof stageController.on === 'function'
      ? stageController.on('config', sync)
      : null;
    sync(stageController.getConfig());

    return {
      destroy: function () {
        if (typeof unsubscribe === 'function') {
          unsubscribe();
        }
        container.textContent = '';
      }
    };
  };

  /* ---------------------------------------------------------------- */
  /* Playground bootstrap                                             */
  /* ---------------------------------------------------------------- */

  /* The hero bootstrap in stage.js registers first, so the hero stage is
   * FL.stage.instances[0] and this one becomes instances[1]. */
  if (global.document && FL.ui && typeof FL.ui.ready === 'function') {
    FL.ui.ready(function () {
      var doc = global.document;
      var host = doc ? doc.getElementById('playground-stage') : null;
      var panel = doc ? doc.getElementById('playground-controls') : null;
      if (!host || !panel || !FL.data || !FL.stage || !FL.engine) {
        return;
      }
      var controller = FL.stage.createStage(host, {
        config: Object.assign({}, FL.data.defaults),
        lyrics: FL.data.lyrics,
        track: FL.data.demoTrack,
        seed: 7,
        taskbar: true
      });
      controls.createControls(panel, controller);
    });
  }
}(globalThis));
