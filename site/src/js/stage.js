/* Lyric stage: the controller (configuration, timeline, line lifecycle) and
 * the DOM renderer that draws the floating lines on a virtual 1280x720
 * display.
 *
 * The controller is DOM free on purpose: createStage(null, options) runs the
 * same timeline headless, which is what the unit tests drive. With a real
 * container the view adds the scaled desktop, the lyric layer and, when
 * asked for, the simulated taskbar widget.
 *
 * All geometry is in virtual pixels; the view scales the desktop with
 * --stage-scale so nothing has to be recomputed on resize.
 */
(function (global) {
  'use strict';

  var FL = global.FL = global.FL || {};
  var stage = FL.stage = FL.stage || {};

  var VIRTUAL_WIDTH = 1280;
  var VIRTUAL_HEIGHT = 720;
  var TASKBAR_HEIGHT = 44;
  var MIN_FRAME_MS = 16;        /* 60 FPS cap */
  var MAX_STEP_MS = 250;        /* clamp a frame that came back from a stall */
  var LOOP_GAP_MS = 2000;       /* silence before the lyrics start over */
  var EXIT_MS = 600;            /* must match EXIT_MS in lyric-engine.js */
  var ENTRANCE_MS = 420;        /* must match ENTRANCE_MS in lyric-engine.js */
  var PLACEMENT_ATTEMPTS = 40;
  var PLACEMENT_ATTEMPTS_WIDE = 160;
  var RGB_SPLIT_PX = 6;
  var SLICE_SHIFT_PX = 10;
  var GLOW_RADIUS_PX = 26;
  var GLOW_FLASH_PX = 22;
  var STATIC_FLICKER_HZ = 45;
  var OUTLINE_DIVISOR = 28;

  /* Every numeric field the stage clamps, as [min, max]. */
  var LIMITS = {
    fontSize: [36, 120],
    glowStrength: [0, 1],
    fontSizeVariation: [0, 0.3],
    perspectiveStrength: [0, 1],
    floatAmplitude: [0, 16],
    glitchIntervalSeconds: [3, 15],
    musicReactiveIntensity: [0, 0.3],
    maxVisibleLines: [1, 5]
  };
  var INTEGER_KEYS = ['maxVisibleLines'];

  /* Fields that change the geometry of a line: changing one rebuilds the
   * lines that are on screen so they are laid out and placed again. */
  var LAYOUT_KEYS = [
    'fontSize',
    'fontSizeVariationMode',
    'fontSizeVariation',
    'showTranslation',
    'maxWidthRatio',
    'margin',
    'gap'
  ];

  stage.instances = [];

  /* ---------------------------------------------------------------- */
  /* Small helpers                                                    */
  /* ---------------------------------------------------------------- */

  function isFiniteNumber(value) {
    return typeof value === 'number' && isFinite(value);
  }

  function numberOr(value, fallback) {
    return isFiniteNumber(value) ? value : fallback;
  }

  function positive(value, fallback) {
    return isFiniteNumber(value) && value > 0 ? value : fallback;
  }

  function clamp(value, low, high) {
    return value < low ? low : (value > high ? high : value);
  }

  function num(value) {
    return String(Math.round(numberOr(value, 0) * 100) / 100);
  }

  function isElement(node) {
    return Boolean(node) && typeof node === 'object' && typeof node.appendChild === 'function';
  }

  function normalizeExitEffects(value) {
    var list = Array.isArray(value) ? value.filter(function (id) {
      return typeof id === 'string' && id.length > 0;
    }) : [];
    return list.length ? list.slice() : ['fade'];
  }

  function dataDefaults() {
    return FL.data && FL.data.defaults ? FL.data.defaults : {};
  }

  /** Copy a configuration, including the nested entrance object. */
  function cloneConfig(config) {
    var out = {};
    Object.keys(config).forEach(function (key) {
      out[key] = config[key];
    });
    out.entrance = Object.assign({}, config.entrance || {});
    out.exitEffects = normalizeExitEffects(config.exitEffects);
    return out;
  }

  /**
   * Clamp a configuration object into the documented ranges. Pure: the input
   * is never touched, a new object comes back, and an empty (or unusable)
   * exit effect list falls back to ['fade'].
   */
  stage.clampConfig = function (config) {
    var source = config && typeof config === 'object' ? config : {};
    var out = {};
    Object.keys(source).forEach(function (key) {
      out[key] = source[key];
    });
    Object.keys(LIMITS).forEach(function (key) {
      if (isFiniteNumber(out[key])) {
        out[key] = clamp(out[key], LIMITS[key][0], LIMITS[key][1]);
      }
    });
    INTEGER_KEYS.forEach(function (key) {
      if (isFiniteNumber(out[key])) {
        out[key] = Math.round(out[key]);
      }
    });
    out.exitEffects = normalizeExitEffects(out.exitEffects);
    return out;
  };

  /** Replace a non-numeric limit field with the product default. */
  function sanitizeNumbers(config, fallback) {
    Object.keys(LIMITS).forEach(function (key) {
      if (!isFiniteNumber(config[key])) {
        config[key] = isFiniteNumber(fallback[key]) ? fallback[key] : LIMITS[key][0];
      }
    });
  }

  /** A full, clamped configuration from whatever the caller handed in. */
  function normalizeConfig(input) {
    var defaults = dataDefaults();
    var source = input && typeof input === 'object' ? input : {};
    var merged = Object.assign({}, defaults, source);
    merged.entrance = Object.assign({}, defaults.entrance, source.entrance || {});
    sanitizeNumbers(merged, defaults);
    return stage.clampConfig(merged);
  }

  /** Merge a partial update; dotted keys and the entrance object are merged. */
  function mergeConfig(base, partial) {
    var next = cloneConfig(base);
    Object.keys(partial).forEach(function (key) {
      var value = partial[key];
      if (key.indexOf('.') > 0) {
        var parts = key.split('.');
        var cursor = next;
        for (var i = 0; i < parts.length - 1; i += 1) {
          var part = parts[i];
          if (!cursor[part] || typeof cursor[part] !== 'object') {
            cursor[part] = {};
          }
          cursor = cursor[part];
        }
        cursor[parts[parts.length - 1]] = value;
        return;
      }
      if (key === 'entrance' && value && typeof value === 'object') {
        next.entrance = Object.assign({}, next.entrance, value);
        return;
      }
      if (key === 'exitEffects') {
        next.exitEffects = normalizeExitEffects(value);
        return;
      }
      next[key] = value;
    });
    return next;
  }

  /* ---------------------------------------------------------------- */
  /* Colours                                                          */
  /* ---------------------------------------------------------------- */

  function parseHex(value) {
    var text = typeof value === 'string' ? value.replace('#', '') : '';
    if (text.length === 3) {
      text = text.charAt(0) + text.charAt(0) + text.charAt(1) + text.charAt(1) +
        text.charAt(2) + text.charAt(2);
    }
    if (text.length !== 6) {
      return null;
    }
    var parsed = parseInt(text, 16);
    return isFinite(parsed) ? [(parsed >> 16) & 255, (parsed >> 8) & 255, parsed & 255] : null;
  }

  function toRgb(parts) {
    return 'rgb(' + Math.round(parts[0]) + ',' + Math.round(parts[1]) + ',' + Math.round(parts[2]) + ')';
  }

  function blend(from, to, ratio) {
    var a = parseHex(from);
    var b = parseHex(to);
    if (!a || !b) {
      return from;
    }
    var t = clamp(ratio, 0, 1);
    return toRgb([
      a[0] + (b[0] - a[0]) * t,
      a[1] + (b[1] - a[1]) * t,
      a[2] + (b[2] - a[2]) * t
    ]);
  }

  function paletteOf(config) {
    var palettes = FL.data && FL.data.palettes ? FL.data.palettes : {};
    var list = palettes[config.palette];
    return Array.isArray(list) && list.length ? list : (palettes.neon || ['#FFFFFF']);
  }

  /** One colour per unit for the current colour mode. */
  function unitColors(config, count, colorSeed) {
    var palette = paletteOf(config);
    var colors = [];
    var i;
    if (config.colorMode === 'single') {
      for (i = 0; i < count; i += 1) {
        colors.push(config.singleColor);
      }
      return colors;
    }
    if (config.colorMode === 'gradient') {
      var stops = Math.max(1, palette.length - 1);
      for (i = 0; i < count; i += 1) {
        var t = count > 1 ? i / (count - 1) : 0;
        var scaled = t * stops;
        var index = Math.min(stops - 1, Math.floor(scaled));
        colors.push(blend(palette[index], palette[index + 1], scaled - index));
      }
      return colors;
    }
    /* random: one palette colour per line */
    var pick = palette[Math.min(palette.length - 1, Math.floor(colorSeed * palette.length))];
    for (i = 0; i < count; i += 1) {
      colors.push(pick);
    }
    return colors;
  }

  /* ---------------------------------------------------------------- */
  /* Stage controller                                                 */
  /* ---------------------------------------------------------------- */

  /**
   * Create a stage.
   *
   * @param {Element|null} container host element; null runs headless
   * @param {Object} options { config, lyrics, track, seed, taskbar }
   * @returns {Object} controller
   */
  stage.createStage = function (container, options) {
    var opts = options || {};
    var engine = FL.engine;
    var lyrics = Array.isArray(opts.lyrics) ? opts.lyrics : [];
    var track = opts.track && typeof opts.track === 'object' ? opts.track : {};
    var withTaskbar = Boolean(opts.taskbar);
    var rng = engine.createRng(numberOr(opts.seed, 1));
    var baseConfig = normalizeConfig(opts.config);
    var config = cloneConfig(baseConfig);
    var records = [];
    var handlers = { line: [], state: [], config: [] };
    var positionMs = 0;
    var playing = false;
    var nextIndex = 0;
    var nextBurstAtMs = 0;
    var nextBurstDurationMs = 120;
    var destroyed = false;
    var view = null;
    var measure = null;
    var frameHandle = 0;
    var lastFrameAt = 0;
    var onScreen = true;

    function hasDocument() {
      return isElement(container) && Boolean(container.ownerDocument || global.document);
    }

    /* The reduced-motion media query wins over autoplay: the stage then
     * lays the lines out once and never starts the frame loop. */
    var reducedMotion = false;
    if (hasDocument()) {
      var hostDoc = container.ownerDocument || global.document;
      var hostWin = hostDoc.defaultView || global;
      reducedMotion = Boolean(hostWin.matchMedia &&
        hostWin.matchMedia('(prefers-reduced-motion: reduce)').matches);
    }

    function emit(event, payload) {
      var list = handlers[event] ? handlers[event].slice() : [];
      for (var i = 0; i < list.length; i += 1) {
        try {
          list[i](payload);
        } catch (error) {
          /* a listener must never break the stage */
        }
      }
    }

    function scheduleOf(index) {
      return engine.lineSchedule(index, track);
    }

    function holdMs() {
      return Math.max(0, numberOr(track.holdMs, 0));
    }

    function totalDuration() {
      if (!lyrics.length) {
        return 0;
      }
      return scheduleOf(lyrics.length - 1).endMs + holdMs() + LOOP_GAP_MS;
    }

    function exitDuration() {
      return EXIT_MS / positive(config.speedMultiplier, 1);
    }

    /* The engine only reads the track from config.track, so the stage hands
     * it in together with the virtual display size. */
    function engineConfig() {
      return Object.assign({}, config, {
        track: track,
        stageWidth: VIRTUAL_WIDTH,
        stageHeight: VIRTUAL_HEIGHT
      });
    }

    function workArea() {
      return {
        width: VIRTUAL_WIDTH,
        height: VIRTUAL_HEIGHT - (withTaskbar ? TASKBAR_HEIGHT : 0)
      };
    }

    /* -------------------------------------------------------------- */
    /* Line lifecycle                                                 */
    /* -------------------------------------------------------------- */

    function occupiedRects() {
      return records.map(function (record) {
        return { x: record.x, y: record.y, width: record.width, height: record.height };
      });
    }

    function fallbackSpot(size, box) {
      return {
        x: Math.max(0, (box.width - size.width) / 2),
        y: Math.max(0, (box.height - size.height) / 2)
      };
    }

    /**
     * A free spot for a line. placeLine may return null (a very wide block
     * with the translation on, a crowded stage), so the stage widens the
     * search step by step and finally centres the line instead of throwing.
     */
    function findSpot(size, occupied) {
      var box = workArea();
      var margin = Math.max(0, numberOr(config.margin, 0));
      var gap = Math.max(0, numberOr(config.gap, 0));
      var attempts = [
        { margin: margin, gap: gap, attempts: PLACEMENT_ATTEMPTS },
        { margin: margin, gap: 0, attempts: PLACEMENT_ATTEMPTS_WIDE },
        { margin: 0, gap: 0, attempts: PLACEMENT_ATTEMPTS_WIDE }
      ];
      for (var i = 0; i < attempts.length; i += 1) {
        var spot = engine.placeLine(size, occupied, box, attempts[i], rng);
        if (spot) {
          return spot;
        }
      }
      var free = engine.placeLine(size, [], box, attempts[2], rng);
      return free || fallbackSpot(size, box);
    }

    /* Glitch bursts run on the playback clock, not per line: the demo lines
     * live about 3 seconds while the default interval is 7, so a per-line
     * schedule would never fire. nextBurstAtMs is the next twitch; every line
     * that is on screen at that moment shows it. */
    function resetBurstClock() {
      var burst = engine.glitchBurst(rng, config.glitchIntervalSeconds);
      nextBurstAtMs = positionMs + positive(burst.delayMs, 1000);
      nextBurstDurationMs = positive(burst.durationMs, 120);
    }

    function hasBurstAt(record, atMs) {
      var bursts = record.bursts || (record.bursts = []);
      for (var i = 0; i < bursts.length; i += 1) {
        if (Math.abs(record.startMs + bursts[i].delayMs - atMs) < 1e-6) {
          return true;
        }
      }
      return false;
    }

    /** Hang the burst at atMs on a line; delayMs is relative to line.startMs. */
    function attachBurst(record, atMs) {
      if (atMs < record.startMs) {
        return;
      }
      if (!record.bursts) {
        record.bursts = [];
      }
      if (hasBurstAt(record, atMs)) {
        return;
      }
      record.bursts.push({
        delayMs: atMs - record.startMs,
        durationMs: nextBurstDurationMs
      });
    }

    /** A line that has just been built takes the pending burst if it fits. */
    function attachPendingBurst(record) {
      record.bursts = [];
      if (!config.glitchBurst || reducedMotion) {
        return;
      }
      if (nextBurstAtMs >= record.startMs && nextBurstAtMs < record.endMs + holdMs()) {
        attachBurst(record, nextBurstAtMs);
      }
    }

    /** The playhead reached the next twitch: hand it to every line on screen. */
    function pumpBursts() {
      if (!config.glitchBurst || reducedMotion) {
        return;
      }
      var guard = 0;
      while (positionMs >= nextBurstAtMs && guard < 8) {
        for (var i = 0; i < records.length; i += 1) {
          attachBurst(records[i], nextBurstAtMs);
        }
        var burst = engine.glitchBurst(rng, config.glitchIntervalSeconds);
        nextBurstAtMs += positive(burst.delayMs, 1000);
        nextBurstDurationMs = positive(burst.durationMs, 120);
        guard += 1;
      }
    }

    function clearBursts() {
      records.forEach(function (record) {
        record.bursts = [];
      });
    }

    function spawnLine(index) {
      var model = engine.buildLine(lyrics[index], index, engineConfig(), rng, measure);
      var spot = findSpot({ width: model.width, height: model.height }, occupiedRects());
      model.x = spot.x;
      model.y = spot.y;
      model.colorSeed = rng();
      records.push(model);
      attachPendingBurst(model);
      if (view) {
        view.addLine(model, config);
      }
      emit('line', {
        index: index,
        text: model.text,
        startMs: model.startMs,
        endMs: model.endMs
      });
      return model;
    }

    function removeRecord(index) {
      var record = records[index];
      if (!record) {
        return;
      }
      records.splice(index, 1);
      if (view) {
        view.removeLine(record);
      }
    }

    function clearRecords() {
      while (records.length) {
        removeRecord(records.length - 1);
      }
    }

    function beginExit(record, at) {
      if (isFiniteNumber(record.exitStartMs)) {
        return;
      }
      record.exitStartMs = at;
      /* The effect is picked when the line leaves, so a change of the exit
       * effects setting is honoured by lines that are already on screen. */
      record.exitEffect = engine.pickExitEffect(config.exitEffects, rng);
    }

    function dropFinishedExits() {
      var limit = exitDuration();
      for (var i = records.length - 1; i >= 0; i -= 1) {
        var record = records[i];
        if (isFiniteNumber(record.exitStartMs) && positionMs - record.exitStartMs >= limit) {
          removeRecord(i);
        }
      }
    }

    function visibleRecords() {
      return records.filter(function (record) {
        return !isFiniteNumber(record.exitStartMs);
      });
    }

    function enforceMaxVisible() {
      var live = visibleRecords();
      var extra = live.length - config.maxVisibleLines;
      for (var i = 0; i < extra; i += 1) {
        beginExit(live[i], positionMs);
      }
    }

    /* Hard cap so the stage can never hold more nodes than the visible lines
     * plus the one that is on its way out. */
    function enforceNodeCap() {
      var cap = config.maxVisibleLines + 1;
      while (records.length > cap) {
        var victim = -1;
        for (var i = 0; i < records.length; i += 1) {
          if (isFiniteNumber(records[i].exitStartMs)) {
            victim = i;
            break;
          }
        }
        removeRecord(victim < 0 ? 0 : victim);
      }
    }

    /** Bring the stage in line with the playhead: spawn, expire, cap. */
    function sync() {
      dropFinishedExits();
      while (nextIndex < lyrics.length && scheduleOf(nextIndex).startMs <= positionMs) {
        spawnLine(nextIndex);
        nextIndex += 1;
      }
      pumpBursts();
      for (var i = 0; i < records.length; i += 1) {
        var record = records[i];
        if (!isFiniteNumber(record.exitStartMs) && positionMs >= record.endMs + holdMs()) {
          beginExit(record, record.endMs + holdMs());
        }
      }
      enforceMaxVisible();
      dropFinishedExits();
      enforceNodeCap();
    }

    function startedIndex() {
      var started = -1;
      for (var i = 0; i < lyrics.length; i += 1) {
        if (scheduleOf(i).startMs <= positionMs) {
          started = i;
        } else {
          break;
        }
      }
      return started;
    }

    /** Drop everything and lay out the lines that belong at the playhead. */
    function respawnFromPosition() {
      clearRecords();
      var started = startedIndex();
      nextIndex = started + 1;
      var first = Math.max(0, started - config.maxVisibleLines + 1);
      for (var i = first; i <= started; i += 1) {
        spawnLine(i);
      }
      sync();
    }

    /** Reduced motion: the first lines, laid out once, no animation. */
    function layoutStatic() {
      clearRecords();
      nextIndex = 0;
      positionMs = 0;
      var count = Math.min(config.maxVisibleLines, lyrics.length);
      for (var i = 0; i < count; i += 1) {
        spawnLine(i);
      }
    }

    /**
     * Reduced motion: keep the playhead and lay out the lines that belong to
     * it. Nothing animates, so a line that is already on its way out cannot
     * play its exit and would linger fully visible: it is dropped at once.
     */
    function layoutAtPlayhead() {
      respawnFromPosition();
      for (var i = records.length - 1; i >= 0; i -= 1) {
        if (isFiniteNumber(records[i].exitStartMs)) {
          removeRecord(i);
        }
      }
    }

    function settledTime(record) {
      var units = record.units || [];
      var last = units.length ? units[units.length - 1].appearAt : record.startMs;
      var entrance = ENTRANCE_MS / positive(config.speedMultiplier, 1);
      return Math.min(last + entrance + 10, record.endMs);
    }

    function render() {
      if (!view) {
        return;
      }
      var cfg = engineConfig();
      for (var i = 0; i < records.length; i += 1) {
        var record = records[i];
        var time = reducedMotion ? settledTime(record) : positionMs;
        view.updateLine(record, engine.sampleLine(record, time, cfg), config, time);
      }
      view.setProgress(positionMs, totalDuration());
    }

    /* -------------------------------------------------------------- */
    /* Frame loop                                                     */
    /* -------------------------------------------------------------- */

    function requestFrame() {
      if (!frameHandle && global.requestAnimationFrame) {
        frameHandle = global.requestAnimationFrame(onFrame);
      }
    }

    function stopLoop() {
      if (frameHandle && global.cancelAnimationFrame) {
        global.cancelAnimationFrame(frameHandle);
      }
      frameHandle = 0;
      lastFrameAt = 0;
    }

    function startLoop() {
      lastFrameAt = 0;
      if (playing && onScreen && !reducedMotion && !destroyed) {
        requestFrame();
      }
    }

    function onFrame(now) {
      frameHandle = 0;
      if (destroyed || !playing || !onScreen || reducedMotion) {
        return;
      }
      var since = now - lastFrameAt;
      if (lastFrameAt && since < MIN_FRAME_MS) {
        requestFrame();
        return;
      }
      var step = lastFrameAt ? Math.min(MAX_STEP_MS, since) : 0;
      lastFrameAt = now;
      try {
        advance(step);
      } finally {
        /* Keep the loop alive even if one frame could not be rendered. */
        requestFrame();
      }
    }

    /* -------------------------------------------------------------- */
    /* Controller                                                     */
    /* -------------------------------------------------------------- */

    function setPlaying(value) {
      if (playing === value) {
        return;
      }
      playing = value;
      if (view) {
        view.setPlaying(playing);
      }
      emit('state', { playing: playing });
      if (playing) {
        startLoop();
      } else {
        stopLoop();
      }
    }

    function applyConfig(next) {
      var before = config;
      config = stage.clampConfig(next);
      var rebuild = LAYOUT_KEYS.some(function (key) {
        return before[key] !== config[key];
      });
      if (!config.glitchBurst) {
        clearBursts();
      } else if (before.glitchBurst !== config.glitchBurst ||
        before.glitchIntervalSeconds !== config.glitchIntervalSeconds) {
        /* The clock restarts from the playhead; bursts already handed out stay. */
        resetBurstClock();
      }
      if (reducedMotion) {
        layoutAtPlayhead();
      } else if (rebuild) {
        respawnFromPosition();
      } else if (config.maxVisibleLines !== before.maxVisibleLines) {
        sync();
      }
      if (view) {
        view.applyConfig(config, records);
      }
      render();
      emit('config', cloneConfig(config));
    }

    function setConfig(partial) {
      if (destroyed || !partial || typeof partial !== 'object') {
        return;
      }
      var merged = mergeConfig(config, partial);
      sanitizeNumbers(merged, dataDefaults());
      applyConfig(merged);
    }

    function resetConfig() {
      if (destroyed) {
        return;
      }
      applyConfig(cloneConfig(baseConfig));
    }

    function getConfig() {
      return cloneConfig(config);
    }

    function seek(ms) {
      if (destroyed) {
        return;
      }
      positionMs = clamp(numberOr(ms, 0), 0, totalDuration());
      resetBurstClock();
      if (reducedMotion) {
        layoutAtPlayhead();
      } else {
        respawnFromPosition();
      }
      render();
    }

    function advance(ms) {
      if (destroyed) {
        return;
      }
      positionMs += Math.max(0, numberOr(ms, 0));
      var total = totalDuration();
      if (total > 0 && positionMs >= total) {
        positionMs = positionMs % total;
        resetBurstClock();
        if (reducedMotion) {
          layoutAtPlayhead();
        } else {
          respawnFromPosition();
        }
      } else {
        sync();
      }
      render();
    }

    function step(index) {
      if (destroyed || !lyrics.length) {
        return;
      }
      var target = clamp(index, 0, lyrics.length - 1);
      seek(scheduleOf(target).startMs);
    }

    function currentIndex() {
      var started = startedIndex();
      return started < 0 ? 0 : started;
    }

    function getState() {
      return {
        playing: playing,
        positionMs: positionMs,
        visibleLines: records.length
      };
    }

    function on(event, handler) {
      if (!handlers[event] || typeof handler !== 'function') {
        return function () {};
      }
      handlers[event].push(handler);
      return function () {
        var list = handlers[event];
        var index = list.indexOf(handler);
        if (index >= 0) {
          list.splice(index, 1);
        }
      };
    }

    function destroy() {
      if (destroyed) {
        return;
      }
      destroyed = true;
      stopLoop();
      clearRecords();
      if (view) {
        view.destroy();
        view = null;
      }
      Object.keys(handlers).forEach(function (event) {
        handlers[event] = [];
      });
      var index = stage.instances.indexOf(controller);
      if (index >= 0) {
        stage.instances.splice(index, 1);
      }
    }

    function setOnScreen(value) {
      onScreen = Boolean(value);
      if (onScreen) {
        startLoop();
      } else {
        stopLoop();
      }
    }

    /** Re-lay out everything at the playhead (used after web fonts load). */
    function refresh() {
      if (destroyed) {
        return;
      }
      if (reducedMotion) {
        layoutAtPlayhead();
      } else {
        respawnFromPosition();
      }
      render();
    }

    var controller = {
      container: isElement(container) ? container : null,
      setConfig: setConfig,
      resetConfig: resetConfig,
      getConfig: getConfig,
      play: function () { setPlaying(true); },
      pause: function () { setPlaying(false); },
      toggle: function () { setPlaying(!playing); },
      next: function () { step(currentIndex() + 1); },
      prev: function () { step(currentIndex() - 1); },
      seek: seek,
      advance: advance,
      getState: getState,
      getIndex: currentIndex,
      getLines: function () { return records.slice(); },
      setOnScreen: setOnScreen,
      refresh: refresh,
      on: on,
      destroy: destroy
    };

    if (hasDocument()) {
      view = createView(container, controller, {
        track: track,
        taskbar: withTaskbar
      });
      measure = view.measure;
    }

    stage.instances.push(controller);

    if (lyrics.length) {
      resetBurstClock();
      if (reducedMotion) {
        layoutStatic();
        render();
      } else {
        sync();
        render();
        playing = opts.autoplay !== false;
        if (view) {
          view.setPlaying(playing);
        }
        if (playing) {
          startLoop();
        }
      }
    }

    return controller;
  };

  /* ---------------------------------------------------------------- */
  /* DOM view                                                         */
  /* ---------------------------------------------------------------- */

  function createView(container, controller, options) {
    var doc = container.ownerDocument || global.document;
    var win = doc.defaultView || global;
    var taskbar = Boolean(options.taskbar);
    var track = options.track || {};
    var widthCache = {};
    var fontFamily = '';
    var context = null;
    var probe = null;
    var observers = [];

    var stageEl = doc.createElement('div');
    stageEl.className = 'fl-stage';
    var desktop = doc.createElement('div');
    desktop.className = 'fl-stage-desktop';
    var layer = doc.createElement('div');
    layer.className = 'fl-stage-layer';
    desktop.appendChild(layer);
    stageEl.appendChild(desktop);

    function el(tag, className) {
      var node = doc.createElement(tag);
      node.className = className;
      return node;
    }

    function readFontFamily() {
      if (!probe) {
        return '';
      }
      try {
        return win.getComputedStyle(probe).fontFamily || '';
      } catch (error) {
        return '';
      }
    }

    function measure(text, sizePx) {
      var key = sizePx + '|' + text;
      if (Object.prototype.hasOwnProperty.call(widthCache, key)) {
        return widthCache[key];
      }
      if (!context) {
        var canvas = doc.createElement('canvas');
        context = canvas.getContext ? canvas.getContext('2d') : null;
      }
      var width = NaN;
      if (context) {
        context.font = '600 ' + sizePx + 'px ' + (fontFamily || 'sans-serif');
        width = context.measureText(text).width;
      }
      if (!isFiniteNumber(width)) {
        /* the engine falls back to its own estimator */
        return NaN;
      }
      widthCache[key] = width;
      return width;
    }

    function applyScale(width) {
      if (!(width > 0)) {
        return;
      }
      stageEl.style.setProperty('--stage-scale', String(width / VIRTUAL_WIDTH));
    }

    function setStyle(node, property, value) {
      var cache = node.__flStyle || (node.__flStyle = {});
      if (cache[property] === value) {
        return;
      }
      cache[property] = value;
      node.style[property] = value;
    }

    function strokeFor(unit, config) {
      if (!config.outlineEnabled) {
        return '0px transparent';
      }
      var width = unit.sizePx * numberOr(config.outlineThickness, 0) / OUTLINE_DIVISOR;
      return width > 0 ? num(width) + 'px ' + config.outlineColor : '0px transparent';
    }

    function styleLine(record, config) {
      var colors = unitColors(config, record.units.length, record.colorSeed || 0);
      record.colors = colors;
      for (var i = 0; i < record.unitEls.length; i += 1) {
        var unit = record.units[i];
        var node = record.unitEls[i];
        node.style.color = colors[i];
        node.style.setProperty('-webkit-text-stroke', strokeFor(unit, config));
      }
      if (record.translationEl) {
        record.translationEl.style.color = colors.length ? colors[0] : config.singleColor;
      }
    }

    function addLine(record, config) {
      var lineEl = el('div', 'fl-line');
      lineEl.style.left = num(record.x) + 'px';
      lineEl.style.top = num(record.y) + 'px';
      lineEl.style.width = num(record.width) + 'px';
      lineEl.style.height = num(record.height) + 'px';
      lineEl.style.transformOrigin = num(record.pose.pivotX * 100) + '% ' +
        num(record.pose.pivotY * 100) + '%';

      record.unitEls = [];
      var top = 0;
      record.rows.forEach(function (row, rowIndex) {
        var rowEl = el('div', 'fl-row');
        rowEl.style.top = num(top) + 'px';
        rowEl.style.left = num((record.width - record.rowWidths[rowIndex]) / 2 +
          numberOr(record.offsets[rowIndex], 0)) + 'px';
        rowEl.style.height = num(record.rowHeights[rowIndex]) + 'px';
        rowEl.style.lineHeight = num(record.rowHeights[rowIndex]) + 'px';
        row.forEach(function (unitIndex) {
          var unit = record.units[unitIndex];
          var node = el('span', 'fl-unit');
          node.textContent = unit.text;
          node.style.fontSize = num(unit.sizePx) + 'px';
          if (unit.spaceBefore) {
            var space = measure(' ', unit.sizePx);
            node.style.marginLeft = num(isFiniteNumber(space) ? space : unit.sizePx * 0.3) + 'px';
          }
          rowEl.appendChild(node);
          record.unitEls[unitIndex] = node;
        });
        lineEl.appendChild(rowEl);
        top += record.rowHeights[rowIndex];
      });

      record.translationEl = null;
      if (record.translation && record.translationPx > 0) {
        var translation = el('div', 'fl-translation');
        translation.textContent = record.translation;
        translation.style.top = num(top) + 'px';
        translation.style.width = num(record.width) + 'px';
        translation.style.height = num(record.translationPx * 1.4) + 'px';
        translation.style.lineHeight = num(record.translationPx * 1.4) + 'px';
        translation.style.fontSize = num(record.translationPx) + 'px';
        lineEl.appendChild(translation);
        record.translationEl = translation;
      }

      record.el = lineEl;
      styleLine(record, config);
      layer.appendChild(lineEl);
    }

    function removeLine(record) {
      if (record.el && record.el.parentNode) {
        record.el.parentNode.removeChild(record.el);
      }
      record.el = null;
      record.unitEls = [];
      record.translationEl = null;
    }

    function shadowFor(record, index, sample, lineFrame, config) {
      var parts = [];
      var color = record.colors && record.colors[index] ? record.colors[index] : '#FFFFFF';
      var strength = numberOr(config.glowStrength, 0);
      var flash = config.entrance && config.entrance.colorGlow
        ? Math.max(0, numberOr(sample.glow, 0) - 0.35) / 0.65
        : 0;
      if (strength > 0 || flash > 0) {
        var level = sample.glow > 0 ? sample.glow : 1;
        var radius = strength * GLOW_RADIUS_PX * (0.4 + 0.6 * level) + flash * GLOW_FLASH_PX;
        if (radius > 0.2) {
          parts.push('0 0 ' + num(radius) + 'px ' + color);
        }
      }
      if (lineFrame.rgbSplit > 0) {
        var shift = lineFrame.rgbSplit * RGB_SPLIT_PX;
        parts.push(num(-shift) + 'px 0 0 rgba(255,0,90,0.9)');
        parts.push(num(shift) + 'px 0 0 rgba(0,255,240,0.9)');
      }
      return parts.join(',');
    }

    function updateLine(record, frame, config, time) {
      if (!record.el) {
        return;
      }
      var lineFrame = frame.line;
      var transform = 'translate3d(' + num(lineFrame.x) + 'px,' + num(lineFrame.y) + 'px,0)';
      if (config.perspective3D) {
        transform = 'perspective(' + num(FL.engine.perspectiveDistance(config.perspectiveStrength)) +
          'px) rotateX(' + num(record.pose.pitch) + 'deg) rotateY(' + num(record.pose.yaw) +
          'deg) rotateZ(' + num(record.pose.roll) + 'deg) ' + transform;
      }
      transform += ' scale(' + num(lineFrame.scale) + ')';
      setStyle(record.el, 'transform', transform);
      setStyle(record.el, 'opacity', num(lineFrame.opacity));

      /* The engine owns the static texture level; the stage only renders it,
       * with a flicker so the noise does not look frozen. */
      var flicker = 0.72 + 0.28 * Math.abs(Math.sin(numberOr(time, 0) / 1000 * STATIC_FLICKER_HZ));
      var staticLevel = lineFrame.static > 0 ? lineFrame.static * flicker : 0;
      if (record.staticLevel !== staticLevel) {
        record.staticLevel = staticLevel;
        record.el.style.setProperty('--fl-static', num(staticLevel));
      }

      for (var i = 0; i < record.unitEls.length; i += 1) {
        var sample = frame.units[i] || {};
        var node = record.unitEls[i];
        var x = numberOr(sample.x, 0);
        var y = numberOr(sample.y, 0);
        if (lineFrame.slice > 0) {
          x += ((i % 3) - 1) * lineFrame.slice * SLICE_SHIFT_PX;
        }
        var unitTransform = 'translate3d(' + num(x) + 'px,' + num(y) + 'px,0)';
        if (sample.rotateX) {
          unitTransform += ' rotateX(' + num(sample.rotateX) + 'deg)';
        }
        if (sample.rotate) {
          unitTransform += ' rotate(' + num(sample.rotate) + 'deg)';
        }
        unitTransform += ' scale(' + num(numberOr(sample.scale, 1)) + ')';
        setStyle(node, 'transform', unitTransform);
        setStyle(node, 'opacity', num(numberOr(sample.opacity, 1)));
        setStyle(node, 'filter', sample.blur > 0.05 ? 'blur(' + num(sample.blur) + 'px)' : '');
        setStyle(node, 'textShadow', shadowFor(record, i, sample, lineFrame, config));
      }
    }

    function applyConfig(config, records) {
      for (var i = 0; i < records.length; i += 1) {
        if (records[i].el) {
          styleLine(records[i], config);
        }
      }
    }

    /* ---- taskbar widget ------------------------------------------ */

    var widget = null;

    function icon(path) {
      var svg = doc.createElementNS('http://www.w3.org/2000/svg', 'svg');
      svg.setAttribute('viewBox', '0 0 24 24');
      svg.setAttribute('aria-hidden', 'true');
      svg.setAttribute('focusable', 'false');
      var shape = doc.createElementNS('http://www.w3.org/2000/svg', 'path');
      shape.setAttribute('d', path);
      shape.setAttribute('fill', 'currentColor');
      svg.appendChild(shape);
      return svg;
    }

    function widgetButton(label, action, path, onClick) {
      var button = el('button', action === 'toggle' ? 'fl-widget-btn fl-widget-toggle' : 'fl-widget-btn');
      button.type = 'button';
      button.setAttribute('aria-label', label);
      /* Stable hooks: the label of the play button follows the state, so
       * tests and later code address the buttons by data-action. */
      button.setAttribute('data-action', action);
      button.appendChild(icon(path));
      button.addEventListener('click', onClick);
      return button;
    }

    function buildTaskbar() {
      var bar = el('div', 'fl-stage-taskbar');
      var box = el('div', 'fl-widget');
      box.setAttribute('role', 'group');
      box.setAttribute('aria-label', '任务栏小组件模拟');

      var cover = el('div', 'fl-widget-cover');
      cover.setAttribute('aria-hidden', 'true');

      var meta = el('div', 'fl-widget-meta');
      var title = el('span', 'fl-widget-title');
      title.textContent = typeof track.title === 'string' ? track.title : '';
      var artist = el('span', 'fl-widget-artist');
      artist.textContent = typeof track.artist === 'string' ? track.artist : '';
      meta.appendChild(title);
      meta.appendChild(artist);

      var previous = widgetButton('上一曲', 'prev', 'M6 5h2v14H6zM20 5v14L9 12z', function () {
        controller.prev();
      });
      var playButton = widgetButton('播放', 'toggle', 'M8 5v14l11-7z', function () {
        controller.toggle();
      });
      var nextButton = widgetButton('下一曲', 'next', 'M16 5h2v14h-2zM4 5l11 7-11 7z', function () {
        controller.next();
      });

      var progress = el('div', 'fl-widget-progress');
      progress.setAttribute('role', 'progressbar');
      progress.setAttribute('aria-label', '播放进度');
      progress.setAttribute('aria-valuemin', '0');
      progress.setAttribute('aria-valuemax', '100');
      progress.setAttribute('aria-valuenow', '0');
      var fill = el('div', 'fl-widget-progress-fill');
      progress.appendChild(fill);

      box.appendChild(cover);
      box.appendChild(meta);
      box.appendChild(previous);
      box.appendChild(playButton);
      box.appendChild(nextButton);
      box.appendChild(progress);
      bar.appendChild(box);
      desktop.appendChild(bar);

      widget = {
        button: playButton,
        fill: fill,
        progress: progress,
        percent: -1,
        playing: null
      };
    }

    function setPlaying(playing) {
      if (!widget || widget.playing === playing) {
        return;
      }
      widget.playing = playing;
      widget.button.setAttribute('aria-label', playing ? '暂停' : '播放');
      var glyph = widget.button.querySelector('path');
      if (glyph) {
        glyph.setAttribute('d', playing ? 'M7 5h4v14H7zM13 5h4v14h-4z' : 'M8 5v14l11-7z');
      }
    }

    function setProgress(positionMs, totalMs) {
      if (!widget) {
        return;
      }
      var ratio = totalMs > 0 ? clamp(positionMs / totalMs, 0, 1) : 0;
      var percent = Math.round(ratio * 100);
      if (percent === widget.percent) {
        return;
      }
      widget.percent = percent;
      widget.fill.style.width = percent + '%';
      widget.progress.setAttribute('aria-valuenow', String(percent));
    }

    function destroy() {
      observers.forEach(function (observer) {
        if (observer && typeof observer.disconnect === 'function') {
          observer.disconnect();
        }
      });
      observers = [];
      if (stageEl.parentNode) {
        stageEl.parentNode.removeChild(stageEl);
      }
    }

    /* ---- wiring --------------------------------------------------- */

    probe = el('span', 'fl-measure');
    probe.setAttribute('aria-hidden', 'true');
    probe.textContent = ' ';
    desktop.appendChild(probe);

    if (taskbar) {
      buildTaskbar();
    }

    container.appendChild(stageEl);
    fontFamily = readFontFamily();
    applyScale(stageEl.clientWidth || container.clientWidth);

    if (win.ResizeObserver) {
      observers.push(new win.ResizeObserver(function (entries) {
        for (var i = 0; i < entries.length; i += 1) {
          applyScale(entries[i].contentRect.width);
        }
      }));
      observers[observers.length - 1].observe(stageEl);
    } else if (win.addEventListener) {
      win.addEventListener('resize', function () {
        applyScale(stageEl.clientWidth);
      });
    }

    if (win.IntersectionObserver) {
      observers.push(new win.IntersectionObserver(function (entries) {
        for (var i = 0; i < entries.length; i += 1) {
          controller.setOnScreen(entries[i].isIntersecting);
        }
      }, { threshold: 0 }));
      observers[observers.length - 1].observe(stageEl);
    }

    if (doc.fonts && doc.fonts.ready && typeof doc.fonts.ready.then === 'function') {
      doc.fonts.ready.then(function () {
        widthCache = {};
        fontFamily = readFontFamily();
        controller.refresh();
      });
    }

    return {
      measure: measure,
      addLine: addLine,
      removeLine: removeLine,
      updateLine: updateLine,
      applyConfig: applyConfig,
      setPlaying: setPlaying,
      setProgress: setProgress,
      destroy: destroy
    };
  }

  /* ---------------------------------------------------------------- */
  /* Hero bootstrap                                                   */
  /* ---------------------------------------------------------------- */

  /**
   * Pause / resume control next to the hero stage caption. The hero stage
   * has no taskbar widget, so this is the only way to stop the animation
   * that starts on its own. Hidden by CSS when motion is reduced.
   */
  function attachHeroToggle(doc, host, controller) {
    var wrap = host.parentNode;
    var note = wrap && wrap.querySelector ? wrap.querySelector('.hero-stage-note') : null;
    if (!note) {
      return;
    }
    var button = doc.createElement('button');
    button.type = 'button';
    button.className = 'hero-stage-toggle';
    var label = doc.createElement('span');
    button.appendChild(label);

    function sync(state) {
      label.textContent = state && state.playing ? '暂停演示' : '继续演示';
    }

    button.addEventListener('click', function () {
      controller.toggle();
    });
    controller.on('state', sync);
    sync(controller.getState());
    note.appendChild(button);
  }

  if (FL.ui && typeof FL.ui.ready === 'function') {
    FL.ui.ready(function () {
      var doc = global.document;
      var host = doc ? doc.getElementById('hero-stage') : null;
      if (!host || !FL.data || !FL.engine) {
        /* Silent here would drop the whole hero stage without a trace. */
        console.error('FloatingLyrics: the hero stage needs #hero-stage, FL.data and FL.engine');
        return;
      }
      var controller = stage.createStage(host, {
        config: Object.assign({}, FL.data.defaults, FL.data.showcase),
        lyrics: FL.data.lyrics,
        track: FL.data.demoTrack,
        seed: 20261215,
        taskbar: false
      });
      attachHeroToggle(doc, host, controller);
    });
  }
}(globalThis));
