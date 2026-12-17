/* Lyric engine: pure, DOM-free logic behind the lyric stage.
 *
 * Every function here is deterministic: randomness comes only from the seeded
 * rng handed in by the caller, and nothing reads the clock or the document.
 * The stage renderer consumes buildLine / sampleLine / placeLine; the control
 * panel only reads FL.data.
 *
 * Measure contract: `measure(text, sizePx)` returns the advance width of a
 * string in virtual pixels. The size is the unit font size, so wrapRows and
 * buildLine can lay out units of different sizes. When no measurer is given
 * (or it returns a non-number) an estimator is used instead.
 */
(function (global) {
  'use strict';

  var FL = global.FL = global.FL || {};

  var VIRTUAL_WIDTH = 1280;
  var VIRTUAL_HEIGHT = 720;
  var MIN_FONT_PX = 8;
  var MAX_FONT_PX = 200;
  var DEFAULT_BASE_PX = 56;
  var DEFAULT_MEASURE_PX = 56;
  var MAX_ROW_OFFSET_PX = 32;
  var MIN_ROW_OFFSET_GAP_PX = 24;
  var NEAR_PERSPECTIVE_PX = 900;
  var FAR_PERSPECTIVE_PX = 1e6;
  var ENTRANCE_MS = 420;
  var EXIT_MS = 600;
  var GLOW_DECAY_MS = 600;
  var GLOW_REST = 0.35;
  var FLY_DISTANCE_PX = 72;
  var FLIP_DEGREES = 90;
  var LINE_HEIGHT_RATIO = 1.3;
  var TRANSLATION_SIZE_RATIO = 0.45;
  var TRANSLATION_HEIGHT_RATIO = 1.4;
  var DEFAULT_BEAT_MS = 625;
  var DEFAULT_BPM = 96;
  var DEFAULT_LINE_GAP_MS = 400;
  var BEATS_PER_LINE = 4;
  var PLACEMENT_ATTEMPTS = 40;
  var EPSILON = 1e-6;
  var BURST_KINDS = ['rgb', 'slice', 'static'];

  var CJK_RE = /[\u3040-\u30FF\u3400-\u4DBF\u4E00-\u9FFF\uF900-\uFAFF\uAC00-\uD7AF]/;
  var WORD_START_RE = /[A-Za-z0-9]/;
  var WORD_PART_RE = /[A-Za-z0-9'\u2019\u002D\u2010\u2011]/;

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

  function clamp01(value) {
    return clamp(value, 0, 1);
  }

  function clampFont(value) {
    return clamp(value, MIN_FONT_PX, MAX_FONT_PX);
  }

  function rngOr(rng) {
    return typeof rng === 'function' ? rng : createRng(0);
  }

  function easeOutCubic(p) {
    var inverse = 1 - p;
    return 1 - inverse * inverse * inverse;
  }

  /* Overshoots past 1 before settling: the elastic entrance bounce. */
  function easeOutBack(p) {
    var c1 = 1.70158;
    var c3 = c1 + 1;
    return 1 + c3 * Math.pow(p - 1, 3) + c1 * Math.pow(p - 1, 2);
  }

  /* ---------------------------------------------------------------- */
  /* Randomness                                                       */
  /* ---------------------------------------------------------------- */

  /** mulberry32: a small seeded generator returning floats in [0, 1). */
  function createRng(seed) {
    var state = (Number(seed) || 0) >>> 0;
    return function () {
      state = (state + 0x6D2B79F5) >>> 0;
      var t = state;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
  }

  /* ---------------------------------------------------------------- */
  /* Splitting and timing                                             */
  /* ---------------------------------------------------------------- */

  /**
   * Split a lyric line into animated units, mirroring LyricUnitSplitter:
   * CJK one character per unit, latin letters and digits glued into words
   * (apostrophes and hyphens stay inside the word), any other punctuation as
   * its own unit. Whitespace never becomes a unit; it only sets spaceBefore,
   * and a latin word glued directly to a CJK unit counts as spaced too.
   */
  function splitUnits(text) {
    var source = typeof text === 'string' ? text : '';
    var chars = Array.from(source);
    var units = [];
    var pendingSpace = false;
    var previousWasCjk = false;
    var index = 0;

    while (index < chars.length) {
      var ch = chars[index];
      if (/\s/.test(ch)) {
        pendingSpace = true;
        index += 1;
        continue;
      }

      if (WORD_START_RE.test(ch)) {
        var word = ch;
        var next = index + 1;
        while (next < chars.length && WORD_PART_RE.test(chars[next])) {
          word += chars[next];
          next += 1;
        }
        units.push({ text: word, spaceBefore: pendingSpace || previousWasCjk });
        pendingSpace = false;
        previousWasCjk = false;
        index = next;
        continue;
      }

      var isCjk = CJK_RE.test(ch);
      units.push({ text: ch, spaceBefore: pendingSpace });
      pendingSpace = false;
      previousWasCjk = isCjk;
      index += 1;
    }

    return units;
  }

  /**
   * Spread units evenly over the line window, the fallback used when no
   * per-character timing is available. Unit i appears at start + i * step with
   * step = (end - start) / count, so the first unit never starts before the
   * line and the last one always starts inside it.
   */
  function distributeTiming(units, startMs, endMs) {
    var list = Array.isArray(units) ? units : [];
    var start = numberOr(startMs, 0);
    var span = numberOr(endMs, start) - start;
    var step = list.length ? span / list.length : 0;
    return list.map(function (unit, i) {
      return {
        text: unit && typeof unit.text === 'string' ? unit.text : '',
        spaceBefore: Boolean(unit && unit.spaceBefore),
        appearAt: start + step * i,
      };
    });
  }

  /* ---------------------------------------------------------------- */
  /* Layout                                                           */
  /* ---------------------------------------------------------------- */

  function estimateWidth(text, sizePx) {
    var total = 0;
    for (var i = 0; i < text.length; i += 1) {
      total += CJK_RE.test(text.charAt(i)) ? sizePx : sizePx * 0.55;
    }
    return total;
  }

  function measureText(measure, text, sizePx) {
    var width = typeof measure === 'function' ? measure(text, sizePx) : NaN;
    if (!isFiniteNumber(width) || width < 0) {
      return estimateWidth(text, sizePx);
    }
    return width;
  }

  /** Width of one unit, including the gap in front of a spaced unit. */
  function unitWidth(measure, unit) {
    var source = unit || {};
    var text = typeof source.text === 'string' ? source.text : '';
    var sizePx = isFiniteNumber(source.sizePx) ? source.sizePx : DEFAULT_MEASURE_PX;
    var width = measureText(measure, text, sizePx);
    if (source.spaceBefore) {
      width += measureText(measure, ' ', sizePx);
    }
    return width;
  }

  function sumRange(widths, from, to) {
    var total = 0;
    for (var i = from; i < to; i += 1) {
      total += widths[i];
    }
    return total;
  }

  /**
   * Lay units out in one row, or in two balanced rows when the line is wider
   * than maxWidthPx. Rows hold unit indices in their original order; a unit is
   * never split, and the result never exceeds two rows.
   */
  function wrapRows(units, maxWidthPx, measure) {
    var list = Array.isArray(units) ? units : [];
    var count = list.length;
    if (!count) {
      return [];
    }

    var limit = numberOr(maxWidthPx, 0);
    var widths = list.map(function (unit) {
      return unitWidth(measure, unit);
    });
    var total = sumRange(widths, 0, count);
    var indices = list.map(function (unit, i) {
      return i;
    });

    if (count === 1 || total <= limit) {
      return [indices];
    }

    var best = 1;
    var bestDiff = Infinity;
    for (var split = 1; split < count; split += 1) {
      var diff = Math.abs(sumRange(widths, 0, split) - sumRange(widths, split, count));
      if (diff < bestDiff - EPSILON) {
        bestDiff = diff;
        best = split;
      }
    }
    return [indices.slice(0, best), indices.slice(best)];
  }

  /**
   * Random left/right offset per row, capped at 32px. Two rows always differ
   * by at least 24px so a wrapped line never looks like one block.
   */
  function rowOffsets(rowCount, rng) {
    var count = Math.max(0, Math.floor(numberOr(rowCount, 0)));
    var random = rngOr(rng);
    var offsets = [];

    for (var i = 0; i < count; i += 1) {
      var value = (random() * 2 - 1) * MAX_ROW_OFFSET_PX;
      if (i > 0) {
        var previous = offsets[i - 1];
        var guard = 0;
        while (Math.abs(value - previous) < MIN_ROW_OFFSET_GAP_PX && guard < 16) {
          value = (random() * 2 - 1) * MAX_ROW_OFFSET_PX;
          guard += 1;
        }
        if (Math.abs(value - previous) < MIN_ROW_OFFSET_GAP_PX) {
          value = previous >= 0 ? -MAX_ROW_OFFSET_PX : MAX_ROW_OFFSET_PX;
        }
      }
      offsets.push(value);
    }
    return offsets;
  }

  /** Random yaw / pitch / roll around a random perspective centre. */
  function pose3d(rng, opts) {
    var random = rngOr(rng);
    var options = opts || {};
    return {
      yaw: (random() * 2 - 1) * Math.abs(numberOr(options.yawMax, 0)),
      pitch: (random() * 2 - 1) * Math.abs(numberOr(options.pitchMax, 0)),
      roll: (random() * 2 - 1) * Math.abs(numberOr(options.rollMax, 0)),
      pivotX: random(),
      pivotY: random(),
    };
  }

  /** CSS perspective distance for a strength in [0, 1]; 1 gives 900px. */
  function perspectiveDistance(strength) {
    var amount = clamp(numberOr(strength, 0), 0, 1);
    if (amount <= 0) {
      return FAR_PERSPECTIVE_PX;
    }
    return Math.min(FAR_PERSPECTIVE_PX, NEAR_PERSPECTIVE_PX / amount);
  }

  /**
   * Random font sizes: off keeps the base size, wholeLine gives the whole line
   * one varied size, perCharacter varies every unit on its own. Results are
   * clamped to the 8..200px range.
   */
  function fontSizes(basePx, mode, variation, rng, unitCount) {
    var base = numberOr(basePx, DEFAULT_BASE_PX);
    var amount = Math.abs(numberOr(variation, 0));
    var count = Math.max(0, Math.floor(numberOr(unitCount, 0)));
    var random = rngOr(rng);
    var unitPx = [];
    var linePx = clampFont(base);
    var i;

    if (mode === 'wholeLine') {
      linePx = clampFont(base * (1 + (random() * 2 - 1) * amount));
      for (i = 0; i < count; i += 1) {
        unitPx.push(linePx);
      }
    } else if (mode === 'perCharacter') {
      for (i = 0; i < count; i += 1) {
        unitPx.push(clampFont(base * (1 + (random() * 2 - 1) * amount)));
      }
    } else {
      for (i = 0; i < count; i += 1) {
        unitPx.push(linePx);
      }
    }

    return { linePx: linePx, unitPx: unitPx };
  }

  function intersects(a, b) {
    return a.x < b.x + b.width && a.x + a.width > b.x &&
      a.y < b.y + b.height && a.y + a.height > b.y;
  }

  function collides(rect, rects) {
    for (var i = 0; i < rects.length; i += 1) {
      var other = rects[i];
      if (!other) {
        continue;
      }
      var box = {
        x: numberOr(other.x, 0),
        y: numberOr(other.y, 0),
        width: numberOr(other.width, 0),
        height: numberOr(other.height, 0),
      };
      if (intersects(rect, box)) {
        return true;
      }
    }
    return false;
  }

  /**
   * Random spot for a line inside the work area: inside the margins and, once
   * grown by `gap` on every side, clear of every occupied rectangle. Returns
   * null when the line cannot fit or no attempt finds a free spot.
   */
  function placeLine(size, occupied, bounds, opts, rng) {
    var box = bounds || {};
    var options = opts || {};
    var margin = Math.max(0, numberOr(options.margin, 0));
    var gap = Math.max(0, numberOr(options.gap, 0));
    var attempts = Math.max(1, Math.floor(numberOr(options.attempts, PLACEMENT_ATTEMPTS)));
    var random = rngOr(rng);
    var width = numberOr(size && size.width, 0);
    var height = numberOr(size && size.height, 0);
    var rects = Array.isArray(occupied) ? occupied : [];

    var minX = margin;
    var minY = margin;
    var maxX = numberOr(box.width, 0) - margin - width;
    var maxY = numberOr(box.height, 0) - margin - height;
    if (maxX < minX || maxY < minY) {
      return null;
    }

    for (var attempt = 0; attempt < attempts; attempt += 1) {
      var x = clamp(minX + random() * (maxX - minX), minX, maxX);
      var y = clamp(minY + random() * (maxY - minY), minY, maxY);
      if (x + width > numberOr(box.width, 0) - margin || y + height > numberOr(box.height, 0) - margin) {
        continue;
      }
      var grown = { x: x - gap, y: y - gap, width: width + gap * 2, height: height + gap * 2 };
      if (collides(grown, rects)) {
        continue;
      }
      return { x: x, y: y };
    }
    return null;
  }

  /** One of the selected exit effects, or 'fade' when nothing is selected. */
  function pickExitEffect(selected, rng) {
    var list = Array.isArray(selected)
      ? selected.filter(function (id) { return typeof id === 'string' && id.length > 0; })
      : [];
    if (!list.length) {
      return 'fade';
    }
    var random = rngOr(rng);
    return list[Math.min(list.length - 1, Math.floor(random() * list.length))];
  }

  /** Delay and duration of the next glitch twitch for a given interval. */
  function glitchBurst(rng, intervalSeconds) {
    var random = rngOr(rng);
    var seconds = positive(intervalSeconds, 7);
    return {
      delayMs: seconds * 1000 * (0.6 + random() * 0.8),
      durationMs: 120 + random() * 80,
    };
  }

  /* ---------------------------------------------------------------- */
  /* Line model                                                       */
  /* ---------------------------------------------------------------- */

  /**
   * Playback window of a lyric line: four beats per line, then the track gap
   * before the next one starts. Stage and engine share this so both agree on
   * when a line begins.
   *
   * The track is NOT part of FL.data.defaults, so the caller has to hand it in
   * on purpose. A stage that keeps the track in its own options must either
   * merge it into the config it passes to buildLine (`config.track`), or pass
   * explicit `source.startMs / source.endMs`. Without either, the built-in
   * 96 BPM / 400ms gap defaults apply, which only match FL.data.demoTrack by
   * coincidence: a different bpm would silently fall back to them.
   */
  function lineSchedule(index, track) {
    var bpm = positive(track && track.bpm, DEFAULT_BPM);
    var gapMs = Math.max(0, numberOr(track && track.lineGapMs, DEFAULT_LINE_GAP_MS));
    var durationMs = Math.round(60000 / bpm * BEATS_PER_LINE);
    var position = Math.max(0, Math.floor(numberOr(index, 0)));
    var startMs = position * (durationMs + gapMs);
    return { startMs: startMs, endMs: startMs + durationMs, durationMs: durationMs, gapMs: gapMs };
  }

  /** Explicit timing on the source wins; otherwise the schedule of the track. */
  function resolveTiming(source, index, config) {
    if (source && isFiniteNumber(source.startMs) && isFiniteNumber(source.endMs)) {
      return { startMs: source.startMs, endMs: source.endMs };
    }
    return lineSchedule(index, config && config.track);
  }

  /** Beat length: config.beatMs, else the track bpm, else the 625ms default. */
  function resolveBeatMs(config) {
    if (config && isFiniteNumber(config.beatMs) && config.beatMs > 0) {
      return config.beatMs;
    }
    var track = config && config.track;
    if (track && isFiniteNumber(track.bpm) && track.bpm > 0) {
      return 60000 / track.bpm;
    }
    return DEFAULT_BEAT_MS;
  }

  /**
   * Build the model of one lyric line: units with their timing, size, jitter
   * and energy, the row layout, the 3D pose and the exit effect. All geometry
   * is in virtual pixels of the 1280x720 display.
   */
  function buildLine(source, index, config, rng, measure) {
    var cfg = config || {};
    var random = rngOr(rng);
    var text = source && typeof source.text === 'string' ? source.text : '';
    var translation = source && typeof source.translation === 'string' && source.translation.length
      ? source.translation
      : null;
    var timing = resolveTiming(source, index, cfg);
    var basePx = numberOr(cfg.fontSize, DEFAULT_BASE_PX);
    var jitterPx = Math.abs(numberOr(cfg.jitterPixels, 0));
    var jitterDeg = Math.abs(numberOr(cfg.jitterDegrees, 0));

    var split = splitUnits(text);
    var timed = distributeTiming(split, timing.startMs, timing.endMs);
    var sizes = fontSizes(basePx, cfg.fontSizeVariationMode, cfg.fontSizeVariation, random, timed.length);

    var units = timed.map(function (unit, i) {
      var angle = random() * Math.PI * 2;
      return {
        text: unit.text,
        spaceBefore: unit.spaceBefore,
        appearAt: unit.appearAt,
        sizePx: sizes.unitPx[i],
        jitterX: (random() * 2 - 1) * jitterPx,
        jitterY: (random() * 2 - 1) * jitterPx,
        jitterDeg: (random() * 2 - 1) * jitterDeg,
        energy: random(),
        dirX: Math.cos(angle),
        dirY: Math.sin(angle),
        row: 0,
      };
    });

    var stageWidth = numberOr(cfg.stageWidth, VIRTUAL_WIDTH);
    var stageHeight = numberOr(cfg.stageHeight, VIRTUAL_HEIGHT);
    var maxWidthPx = stageWidth * numberOr(cfg.maxWidthRatio, 0.6);
    var rows = wrapRows(units, maxWidthPx, measure);
    var rowWidths = [];
    var rowHeights = [];
    var height = 0;

    rows.forEach(function (row, rowIndex) {
      var width = 0;
      var tallest = 0;
      row.forEach(function (unitIndex) {
        var unit = units[unitIndex];
        unit.row = rowIndex;
        width += unitWidth(measure, unit);
        tallest = Math.max(tallest, unit.sizePx);
      });
      var rowHeight = tallest * LINE_HEIGHT_RATIO;
      rowWidths.push(width);
      rowHeights.push(rowHeight);
      height += rowHeight;
    });

    var width = rowWidths.length ? Math.max.apply(null, rowWidths) : 0;
    var showTranslation = Boolean(cfg.showTranslation) && translation !== null;
    var translationPx = showTranslation ? clampFont(basePx * TRANSLATION_SIZE_RATIO) : 0;
    var translationWidth = showTranslation ? measureText(measure, translation, translationPx) : 0;
    if (showTranslation) {
      height += translationPx * TRANSLATION_HEIGHT_RATIO;
      // The translation is one more row of the same block, so the block is as
      // wide as its widest row. placeLine constrains that width, which keeps
      // the translation inside the margins instead of letting it hang over
      // the right edge of the virtual display.
      width = Math.max(width, translationWidth);
    }

    return {
      index: index,
      startMs: timing.startMs,
      endMs: timing.endMs,
      text: text,
      translation: translation,
      units: units,
      rows: rows,
      rowWidths: rowWidths,
      rowHeights: rowHeights,
      offsets: rowOffsets(rows.length, random),
      pose: pose3d(random, {
        yawMax: numberOr(cfg.perspectiveYawMax, 0),
        pitchMax: numberOr(cfg.perspectivePitchMax, 0),
        rollMax: numberOr(cfg.perspectiveRollMax, 0),
      }),
      exitEffect: pickExitEffect(cfg.exitEffects, random),
      exitStartMs: null,
      bursts: [],
      width: width,
      height: height,
      linePx: sizes.linePx,
      translationPx: translationPx,
      translationWidth: translationWidth,
      beatMs: resolveBeatMs(cfg),
      maxWidthPx: maxWidthPx,
      stageWidth: stageWidth,
      stageHeight: stageHeight,
    };
  }

  /* ---------------------------------------------------------------- */
  /* Frame sampling                                                   */
  /* ---------------------------------------------------------------- */

  /** Fast attack, slow release: the pulse a line gets on every beat. */
  function beatEnvelope(time, beatMs) {
    var phase = ((time % beatMs) + beatMs) % beatMs / beatMs;
    var attack = 0.08;
    if (phase < attack) {
      return phase / attack;
    }
    var release = (phase - attack) / (1 - attack);
    return Math.pow(1 - release, 2);
  }

  /**
   * Burst window that contains `time`, or null. The window of a burst is
   * [line.startMs + delayMs, + durationMs). A burst without an explicit `kind`
   * takes BURST_KINDS[index % 3]: rgb, then slice, then static, then rgb again.
   */
  function activeBurst(line, time) {
    var bursts = line && line.bursts;
    if (!Array.isArray(bursts) || !bursts.length) {
      return null;
    }
    var lineStart = numberOr(line.startMs, 0);
    for (var i = 0; i < bursts.length; i += 1) {
      var burst = bursts[i];
      if (!burst) {
        continue;
      }
      var from = lineStart + numberOr(burst.delayMs, 0);
      var to = from + Math.max(0, numberOr(burst.durationMs, 0));
      if (time >= from && time < to) {
        return {
          kind: typeof burst.kind === 'string' ? burst.kind : BURST_KINDS[i % BURST_KINDS.length],
          progress: clamp01((time - from) / Math.max(1, to - from)),
        };
      }
    }
    return null;
  }

  /** Slice intensity of the glitchSlice exit: jumps in, then grows. */
  function sliceLevel(progress) {
    return Math.min(1, 0.3 + 0.7 * progress);
  }

  /**
   * Sample one frame of a line at playback position tMs. Pure: the same line,
   * time and config always produce the same frame, and nothing is mutated.
   */
  function sampleLine(line, tMs, config) {
    var cfg = config || {};
    var source = line || {};
    var units = Array.isArray(source.units) ? source.units : [];
    var entrance = cfg.entrance || {};
    var time = numberOr(tMs, 0);
    var speed = positive(cfg.speedMultiplier, 1);
    var entranceMs = ENTRANCE_MS / speed;
    var exitMs = EXIT_MS / speed;

    var opacity = numberOr(cfg.opacity, 1);
    var lineScale = 1;
    var lineX = 0;
    var lineY = 0;
    var rgbSplit = 0;
    var slice = 0;
    var staticLevel = 0;

    var amplitude = Math.abs(numberOr(cfg.floatAmplitude, 0));
    var floatOmega = 2 * Math.PI * positive(cfg.floatSpeed, 1) / 1000;
    var perCharacter = cfg.motionMode !== 'wholeLine';
    if (amplitude > 0 && !perCharacter) {
      lineX += Math.sin(floatOmega * time) * amplitude;
      lineY += Math.cos(floatOmega * time) * amplitude;
    }

    var hasExit = isFiniteNumber(source.exitStartMs);
    var exitProgress = hasExit ? clamp01((time - source.exitStartMs) / exitMs) : 0;
    var exiting = hasExit && exitProgress > 0;
    var effect = typeof source.exitEffect === 'string' ? source.exitEffect : 'fade';

    var reactive = Boolean(cfg.musicReactive);
    var intensity = Math.abs(numberOr(cfg.musicReactiveIntensity, 0));
    if (reactive) {
      lineScale += intensity * 0.6 * beatEnvelope(time, positive(source.beatMs, DEFAULT_BEAT_MS));
    }

    var count = units.length;
    var stagger = 0.6;
    var samples = [];

    for (var i = 0; i < count; i += 1) {
      var unit = units[i] || {};
      var appearAt = numberOr(unit.appearAt, 0);
      var progress = clamp01((time - appearAt) / entranceMs);
      var visible = time >= appearAt;

      var unitOpacity = visible ? progress : 0;
      var scale = entrance.elastic ? easeOutBack(progress) : 1;
      var rotateX = entrance.rotate ? (1 - easeOutCubic(progress)) * FLIP_DEGREES : 0;
      var fly = entrance.flyIn ? (1 - easeOutCubic(progress)) * FLY_DISTANCE_PX : 0;
      var dirX = numberOr(unit.dirX, 0);
      var dirY = numberOr(unit.dirY, 0);
      var x = numberOr(unit.jitterX, 0) + dirX * fly;
      var y = numberOr(unit.jitterY, 0) + dirY * fly;
      var rotate = numberOr(unit.jitterDeg, 0);
      var blur = 0;
      var glow = 0;

      if (entrance.colorGlow) {
        var since = time - appearAt;
        if (since >= 0) {
          glow = since >= GLOW_DECAY_MS
            ? GLOW_REST
            : GLOW_REST + (1 - GLOW_REST) * (1 - since / GLOW_DECAY_MS);
        }
      }

      if (amplitude > 0 && perCharacter) {
        x += Math.sin(floatOmega * time + i * 1.7) * amplitude;
        y += Math.cos(floatOmega * time + i * 2.3) * amplitude;
      }

      if (reactive) {
        scale *= 1 + (numberOr(unit.energy, 0.5) - 0.5) * 2 * intensity;
      }

      if (exiting) {
        if (effect === 'scatter') {
          x += dirX * exitProgress * 140;
          y += dirY * exitProgress * 140;
          rotate += exitProgress * 45 * (dirX >= 0 ? 1 : -1);
          unitOpacity *= 1 - exitProgress;
        } else if (effect === 'reversePerCharacter') {
          var share = count > 1 ? i / (count - 1) : 0;
          var back = clamp01(exitProgress * (1 + stagger) - share * stagger);
          scale *= 1 - back;
          rotateX += back * FLIP_DEGREES;
          unitOpacity *= 1 - back;
        } else if (effect === 'dust') {
          var settle = exitProgress * exitProgress;
          x += dirX * settle * 60;
          y += dirY * settle * 60 - settle * 40;
          scale *= 1 - 0.5 * exitProgress;
          blur = exitProgress * 6;
          unitOpacity *= 1 - exitProgress;
        } else if (effect === 'glitchSlice') {
          x += ((i % 3) - 1) * sliceLevel(exitProgress) * 18;
        } else if (effect === 'glitchStatic') {
          blur = exitProgress * 2;
        }
      }

      samples.push({
        scale: scale,
        rotate: rotate,
        rotateX: rotateX,
        x: x,
        y: y,
        opacity: unitOpacity,
        blur: blur,
        glow: glow,
      });
    }

    if (exiting) {
      opacity *= 1 - exitProgress;
      if (effect === 'floatUp') {
        lineY -= exitProgress * 90;
      } else if (effect === 'shrink') {
        lineScale *= 1 - 0.6 * exitProgress;
      } else if (effect === 'glitchRgbSplit') {
        rgbSplit = Math.max(rgbSplit, Math.min(1, 0.4 + 0.6 * exitProgress));
      } else if (effect === 'glitchSlice') {
        slice = Math.max(slice, sliceLevel(exitProgress));
      } else if (effect === 'glitchStatic') {
        staticLevel = Math.max(staticLevel, Math.min(1, 0.35 + 0.65 * exitProgress));
      }
    }

    var glitch = clamp01(numberOr(cfg.glitchIntensity, 0.5));
    if (cfg.glitchPersistent) {
      // Persistent glitch texture: a constant static baseline of half the
      // configured intensity, on every frame. The stage renders it from
      // line.static and must not add a second texture layer of its own.
      staticLevel = Math.max(staticLevel, glitch * 0.5);
    }
    var burst = activeBurst(source, time);
    if (burst) {
      // A burst raises its own channel to the full configured intensity; a
      // static burst additionally dims the line by 40% of that intensity.
      if (burst.kind === 'rgb') {
        rgbSplit = Math.max(rgbSplit, glitch);
      } else if (burst.kind === 'slice') {
        slice = Math.max(slice, glitch);
      } else {
        staticLevel = Math.max(staticLevel, glitch);
        opacity *= 1 - 0.4 * glitch;
      }
    }

    return {
      line: {
        opacity: opacity,
        scale: lineScale,
        x: lineX,
        y: lineY,
        rgbSplit: rgbSplit,
        slice: slice,
        static: staticLevel,
      },
      units: samples,
    };
  }

  FL.engine = {
    createRng: createRng,
    splitUnits: splitUnits,
    distributeTiming: distributeTiming,
    wrapRows: wrapRows,
    rowOffsets: rowOffsets,
    pose3d: pose3d,
    perspectiveDistance: perspectiveDistance,
    fontSizes: fontSizes,
    placeLine: placeLine,
    pickExitEffect: pickExitEffect,
    glitchBurst: glitchBurst,
    buildLine: buildLine,
    sampleLine: sampleLine,
    lineSchedule: lineSchedule,
  };
}(globalThis));
