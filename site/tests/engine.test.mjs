/* Unit tests for FL.engine and FL.data (pure logic, no DOM).
   Every behaviour listed in the Task 2 brief is pinned here. */
import test from 'node:test';
import assert from 'node:assert/strict';
import '../src/js/lyric-engine.js';
import '../src/js/demo-data.js';

const engine = globalThis.FL.engine;
const data = globalThis.FL.data;

/** Text measurer used by most tests: every character is 10px wide. */
const measure = (text) => String(text).length * 10;

const near = (actual, expected, message) => {
  assert.ok(Math.abs(actual - expected) < 1e-9, `${message || 'value'}: ${actual} !== ${expected}`);
};

const range = (from, to) => {
  const out = [];
  for (let i = from; i < to; i += 1) out.push(i);
  return out;
};

function deepFreeze(value) {
  if (value && typeof value === 'object' && !Object.isFrozen(value)) {
    Object.freeze(value);
    for (const key of Object.keys(value)) deepFreeze(value[key]);
  }
  return value;
}

/** Quiet config: no float, no glitch, no music, no exit unless a test asks for it. */
function quietConfig(overrides = {}) {
  return {
    ...data.defaults,
    floatAmplitude: 0,
    musicReactive: false,
    glitchBurst: false,
    glitchPersistent: false,
    ...overrides,
    entrance: { ...data.defaults.entrance, ...(overrides.entrance || {}) },
  };
}

function buildSampleLine(overrides = {}, seed = 42, index = 0) {
  const config = quietConfig(overrides);
  const line = engine.buildLine(data.lyrics[index], index, config, engine.createRng(seed), measure);
  return { line, config };
}

/** Playback position at which every unit of the line has finished its entrance. */
const settledAt = (line, config) =>
  line.units[line.units.length - 1].appearAt + 420 / config.speedMultiplier + 10;

/* ------------------------------------------------------------------ */
/* 1. splitUnits                                                      */
/* ------------------------------------------------------------------ */

test('splitUnits splits CJK per character with no leading spaces', () => {
  const units = engine.splitUnits('夜色落在屏幕的边缘');
  assert.equal(units.length, 9);
  assert.deepStrictEqual(units.map((u) => u.text), ['夜', '色', '落', '在', '屏', '幕', '的', '边', '缘']);
  assert.ok(units.every((u) => u.spaceBefore === false));
});

test('splitUnits keeps latin words whole and marks spaces', () => {
  const units = engine.splitUnits('你听见了吗 the night is glowing');
  assert.deepStrictEqual(units.map((u) => u.text), ['你', '听', '见', '了', '吗', 'the', 'night', 'is', 'glowing']);
  assert.deepStrictEqual(units.map((u) => u.spaceBefore), [false, false, false, false, false, true, true, true, true]);
});

test('splitUnits keeps apostrophes and hyphens inside a word', () => {
  const units = engine.splitUnits("Don't stop, well-known");
  assert.deepStrictEqual(units.map((u) => u.text), ["Don't", 'stop', ',', 'well-known']);
  assert.deepStrictEqual(units.map((u) => u.spaceBefore), [false, true, false, true]);
  assert.deepStrictEqual(engine.splitUnits('don’t stop well‐known').map((u) => u.text), ['don’t', 'stop', 'well‐known']);
  assert.deepStrictEqual(engine.splitUnits('a-b ‐ c').map((u) => u.text), ['a-b', '‐', 'c']);
});

test('splitUnits keeps punctuation as its own unit', () => {
  const units = engine.splitUnits('你好，世界！');
  assert.deepStrictEqual(units.map((u) => u.text), ['你', '好', '，', '世', '界', '！']);
});

test('splitUnits marks a latin word glued to CJK as spaceBefore', () => {
  const units = engine.splitUnits('你好world');
  assert.deepStrictEqual(units.map((u) => u.text), ['你', '好', 'world']);
  assert.equal(units[2].spaceBefore, true);
  assert.equal(engine.splitUnits('').length, 0);
  assert.ok(engine.splitUnits('a  b').every((u) => u.text.trim() !== ''), 'whitespace never becomes a unit');
});

/* ------------------------------------------------------------------ */
/* 2. distributeTiming                                                 */
/* ------------------------------------------------------------------ */

test('distributeTiming spreads units evenly inside the line window', () => {
  const units = deepFreeze(engine.splitUnits('夜色落在屏幕的边缘'));
  const timed = engine.distributeTiming(units, 1000, 3000);
  assert.equal(timed.length, 9);
  const step = 2000 / 9;
  timed.forEach((unit, i) => {
    near(unit.appearAt, 1000 + i * step, `appearAt[${i}]`);
    assert.equal(unit.text, units[i].text);
    assert.equal(unit.spaceBefore, units[i].spaceBefore);
    if (i > 0) assert.ok(unit.appearAt > timed[i - 1].appearAt, 'strictly increasing');
  });
  assert.ok(timed[0].appearAt >= 1000);
  assert.ok(timed[timed.length - 1].appearAt < 3000);
  assert.deepStrictEqual(engine.distributeTiming([], 1000, 3000), []);
});

/* ------------------------------------------------------------------ */
/* 3. wrapRows                                                         */
/* ------------------------------------------------------------------ */

test('wrapRows returns one row when everything fits', () => {
  const units = ['a', 'bb', 'ccc'].map((text) => ({ text, spaceBefore: false }));
  assert.deepStrictEqual(engine.wrapRows(units, 60, measure), [[0, 1, 2]]);
  assert.deepStrictEqual(engine.wrapRows(units, 600, measure), [[0, 1, 2]]);
});

test('wrapRows balances two rows on the best split point', () => {
  const units = ['a', 'bb', 'ccc', 'dddd'].map((text) => ({ text, spaceBefore: false }));
  // widths 10/20/30/40, total 100 > 60; splits: 10|90, 30|70, 60|40 -> best is 60|40
  assert.deepStrictEqual(engine.wrapRows(units, 60, measure), [[0, 1, 2], [3]]);
});

test('wrapRows never exceeds two rows and keeps indices contiguous', () => {
  const units = range(0, 20).map((i) => ({ text: 'x'.repeat(1 + (i % 4)), spaceBefore: false }));
  const rows = engine.wrapRows(units, 50, measure);
  assert.ok(rows.length <= 2);
  assert.equal(rows.length, 2);
  assert.deepStrictEqual(rows.flat(), range(0, 20));
  assert.ok(rows[0].length > 0 && rows[1].length > 0);
});

test('wrapRows never splits a single over-wide unit', () => {
  const units = [{ text: 'x'.repeat(40), spaceBefore: false }];
  assert.deepStrictEqual(engine.wrapRows(units, 100, measure), [[0]]);
  assert.deepStrictEqual(engine.wrapRows([], 100, measure), []);
});

test('wrapRows counts the space in front of a spaceBefore unit', () => {
  const units = [{ text: 'a', spaceBefore: false }, { text: 'bb', spaceBefore: true }];
  // 10 + (10 space + 20) = 40 > 35 -> two rows; without the space it would fit in one
  assert.deepStrictEqual(engine.wrapRows(units, 35, measure), [[0], [1]]);
  assert.deepStrictEqual(engine.wrapRows(units, 40, measure), [[0, 1]]);
});

/* ------------------------------------------------------------------ */
/* 4. rowOffsets                                                       */
/* ------------------------------------------------------------------ */

test('rowOffsets keeps one offset inside the 32px range', () => {
  for (let seed = 1; seed <= 40; seed += 1) {
    const offsets = engine.rowOffsets(1, engine.createRng(seed));
    assert.equal(offsets.length, 1);
    assert.ok(Math.abs(offsets[0]) <= 32, `seed ${seed}: ${offsets[0]}`);
  }
  assert.deepStrictEqual(engine.rowOffsets(0, engine.createRng(1)), []);
});

test('rowOffsets separates two rows by at least 24px', () => {
  for (let seed = 1; seed <= 200; seed += 1) {
    const offsets = engine.rowOffsets(2, engine.createRng(seed));
    assert.equal(offsets.length, 2);
    offsets.forEach((offset) => assert.ok(Math.abs(offset) <= 32, `seed ${seed}: ${offset}`));
    assert.ok(Math.abs(offsets[0] - offsets[1]) >= 24, `seed ${seed}: ${offsets}`);
  }
  const a = engine.rowOffsets(2, engine.createRng(9));
  const b = engine.rowOffsets(2, engine.createRng(9));
  assert.deepStrictEqual(a, b);
});

/* ------------------------------------------------------------------ */
/* 5. pose3d                                                           */
/* ------------------------------------------------------------------ */

test('pose3d stays inside the configured ranges and is seed stable', () => {
  for (let seed = 1; seed <= 50; seed += 1) {
    const pose = engine.pose3d(engine.createRng(seed), { yawMax: 30, pitchMax: 20, rollMax: 15 });
    assert.ok(pose.yaw >= -30 && pose.yaw <= 30);
    assert.ok(pose.pitch >= -20 && pose.pitch <= 20);
    assert.ok(pose.roll >= -15 && pose.roll <= 15);
    assert.ok(pose.pivotX >= 0 && pose.pivotX <= 1);
    assert.ok(pose.pivotY >= 0 && pose.pivotY <= 1);
  }
  const opts = { yawMax: 30, pitchMax: 20, rollMax: 15 };
  assert.deepStrictEqual(engine.pose3d(engine.createRng(7), opts), engine.pose3d(engine.createRng(7), opts));
  assert.notDeepStrictEqual(engine.pose3d(engine.createRng(7), opts), engine.pose3d(engine.createRng(8), opts));
});

/* ------------------------------------------------------------------ */
/* 6. perspectiveDistance                                              */
/* ------------------------------------------------------------------ */

test('perspectiveDistance maps strength 1 to 900 and 0 to the far plane', () => {
  assert.equal(engine.perspectiveDistance(1), 900);
  assert.ok(engine.perspectiveDistance(0) >= 1e6);
  let previous = Infinity;
  for (let s = 0; s <= 1.0001; s += 0.05) {
    const distance = engine.perspectiveDistance(s);
    assert.ok(distance <= previous, `not monotone at ${s}: ${distance} > ${previous}`);
    previous = distance;
  }
});

/* ------------------------------------------------------------------ */
/* 7. fontSizes                                                        */
/* ------------------------------------------------------------------ */

test('fontSizes off mode keeps every size at the base', () => {
  const sizes = engine.fontSizes(56, 'off', 0.2, engine.createRng(3), 6);
  assert.equal(sizes.linePx, 56);
  assert.deepStrictEqual(sizes.unitPx, [56, 56, 56, 56, 56, 56]);
});

test('fontSizes wholeLine mode gives every unit the same varied line size', () => {
  for (let seed = 1; seed <= 30; seed += 1) {
    const sizes = engine.fontSizes(56, 'wholeLine', 0.2, engine.createRng(seed), 8);
    assert.ok(sizes.linePx >= 56 * 0.8 && sizes.linePx <= 56 * 1.2, `linePx ${sizes.linePx}`);
    assert.equal(sizes.unitPx.length, 8);
    assert.ok(sizes.unitPx.every((px) => px === sizes.linePx));
  }
});

test('fontSizes perCharacter mode varies each unit independently', () => {
  for (let seed = 1; seed <= 30; seed += 1) {
    const sizes = engine.fontSizes(56, 'perCharacter', 0.2, engine.createRng(seed), 12);
    assert.equal(sizes.linePx, 56);
    assert.equal(sizes.unitPx.length, 12);
    sizes.unitPx.forEach((px) => assert.ok(px >= 56 * 0.8 && px <= 56 * 1.2, `unitPx ${px}`));
    assert.ok(new Set(sizes.unitPx).size > 1, 'units must not all share one size');
  }
});

test('fontSizes clamps to the 8..200 range', () => {
  const small = engine.fontSizes(4, 'wholeLine', 0.3, engine.createRng(1), 3);
  assert.equal(small.linePx, 8);
  assert.ok(small.unitPx.every((px) => px === 8));
  const large = engine.fontSizes(500, 'perCharacter', 0.3, engine.createRng(1), 3);
  assert.equal(large.linePx, 200);
  assert.ok(large.unitPx.every((px) => px === 200));
  assert.deepStrictEqual(engine.fontSizes(56, 'off', 0.2, engine.createRng(1), 0).unitPx, []);
});

/* ------------------------------------------------------------------ */
/* 8. placeLine                                                        */
/* ------------------------------------------------------------------ */

const BOUNDS = { width: 1280, height: 720 };
const overlaps = (a, b) => a.x < b.x + b.width && a.x + a.width > b.x && a.y < b.y + b.height && a.y + a.height > b.y;

test('placeLine keeps the line inside the margins and clear of occupied rects', () => {
  const opts = { margin: 24, gap: 16, attempts: 60 };
  const size = { width: 420, height: 120 };
  const occupied = [
    { x: 24, y: 24, width: 600, height: 200 },
    { x: 700, y: 420, width: 500, height: 250 },
  ];
  let placed = 0;
  for (let seed = 1; seed <= 60; seed += 1) {
    const spot = engine.placeLine(size, occupied, BOUNDS, opts, engine.createRng(seed));
    if (!spot) continue;
    placed += 1;
    assert.ok(spot.x >= opts.margin && spot.y >= opts.margin, `seed ${seed}: ${spot}`);
    assert.ok(spot.x + size.width <= BOUNDS.width - opts.margin, `seed ${seed}: right edge`);
    assert.ok(spot.y + size.height <= BOUNDS.height - opts.margin, `seed ${seed}: bottom edge`);
    const expanded = {
      x: spot.x - opts.gap,
      y: spot.y - opts.gap,
      width: size.width + opts.gap * 2,
      height: size.height + opts.gap * 2,
    };
    occupied.forEach((rect) => assert.ok(!overlaps(expanded, rect), `seed ${seed}: collides with ${JSON.stringify(rect)}`));
  }
  assert.ok(placed > 0, 'at least one seed must find a free spot');
});

test('placeLine returns null when the line cannot fit or no spot is free', () => {
  const opts = { margin: 24, gap: 16, attempts: 50 };
  assert.equal(engine.placeLine({ width: 2000, height: 100 }, [], BOUNDS, opts, engine.createRng(1)), null);
  assert.equal(engine.placeLine({ width: 100, height: 900 }, [], BOUNDS, opts, engine.createRng(1)), null);
  const blocked = [{ x: 0, y: 0, width: BOUNDS.width, height: BOUNDS.height }];
  assert.equal(engine.placeLine({ width: 200, height: 80 }, blocked, BOUNDS, opts, engine.createRng(1)), null);
});

test('placeLine is seed stable and handles an empty occupancy list', () => {
  const opts = { margin: 24, gap: 16, attempts: 40 };
  const size = { width: 300, height: 90 };
  const a = engine.placeLine(size, [], BOUNDS, opts, engine.createRng(11));
  const b = engine.placeLine(size, [], BOUNDS, opts, engine.createRng(11));
  assert.deepStrictEqual(a, b);
  assert.ok(a && a.x >= 24 && a.y >= 24);
});

/* ------------------------------------------------------------------ */
/* 9. pickExitEffect                                                   */
/* ------------------------------------------------------------------ */

test('pickExitEffect picks from the selection and falls back to fade', () => {
  const seen = new Set();
  for (let seed = 1; seed <= 60; seed += 1) {
    const effect = engine.pickExitEffect(['scatter', 'dust'], engine.createRng(seed));
    assert.ok(effect === 'scatter' || effect === 'dust', `seed ${seed}: ${effect}`);
    seen.add(effect);
  }
  assert.equal(seen.size, 2, 'both effects must be reachable');
  assert.equal(engine.pickExitEffect([], engine.createRng(1)), 'fade');
  assert.equal(engine.pickExitEffect(undefined, engine.createRng(1)), 'fade');
});

/* ------------------------------------------------------------------ */
/* 10. glitchBurst                                                     */
/* ------------------------------------------------------------------ */

test('glitchBurst schedules the next twitch inside the documented window', () => {
  for (let seed = 1; seed <= 100; seed += 1) {
    const burst = engine.glitchBurst(engine.createRng(seed), 7);
    assert.ok(burst.delayMs >= 4200 && burst.delayMs <= 9800, `seed ${seed}: ${burst.delayMs}`);
    assert.ok(burst.durationMs >= 120 && burst.durationMs <= 200, `seed ${seed}: ${burst.durationMs}`);
  }
  assert.deepStrictEqual(engine.glitchBurst(engine.createRng(5), 7), engine.glitchBurst(engine.createRng(5), 7));
});

/* ------------------------------------------------------------------ */
/* 11. buildLine                                                       */
/* ------------------------------------------------------------------ */

test('buildLine returns the documented line model', () => {
  const config = quietConfig();
  const source = data.lyrics[3];
  const line = engine.buildLine(source, 3, config, engine.createRng(42), measure);

  assert.equal(line.index, 3);
  assert.equal(line.text, source.text);
  assert.equal(line.translation, source.translation);
  assert.ok(line.startMs < line.endMs);

  const units = engine.splitUnits(source.text);
  assert.equal(line.units.length, units.length);
  const timed = engine.distributeTiming(units, line.startMs, line.endMs);
  assert.deepStrictEqual(line.units.map((u) => u.appearAt), timed.map((u) => u.appearAt));
  assert.deepStrictEqual(line.units.map((u) => u.text), units.map((u) => u.text));
  assert.deepStrictEqual(line.units.map((u) => u.spaceBefore), units.map((u) => u.spaceBefore));

  line.units.forEach((unit, i) => {
    ['text', 'spaceBefore', 'appearAt', 'sizePx', 'jitterX', 'jitterY', 'jitterDeg', 'energy', 'dirX', 'dirY']
      .forEach((key) => assert.ok(key in unit, `unit ${i} is missing ${key}`));
    assert.ok(unit.energy >= 0 && unit.energy <= 1, `energy ${unit.energy}`);
    assert.ok(unit.sizePx >= 8 && unit.sizePx <= 200, `sizePx ${unit.sizePx}`);
    assert.ok(Math.abs(unit.jitterX) <= config.jitterPixels && Math.abs(unit.jitterY) <= config.jitterPixels);
    assert.ok(Math.abs(unit.jitterDeg) <= config.jitterDegrees);
    near(Math.hypot(unit.dirX, unit.dirY), 1, `unit ${i} direction length`);
  });

  // wholeLine variation: every unit shares the line size
  assert.ok(line.units.every((u) => u.sizePx === line.linePx));

  assert.ok(Array.isArray(line.rows) && line.rows.length >= 1 && line.rows.length <= 2);
  assert.deepStrictEqual(line.rows.flat(), range(0, line.units.length));
  assert.equal(line.offsets.length, line.rows.length);
  line.offsets.forEach((offset) => assert.ok(Math.abs(offset) <= 32));
  if (line.rows.length === 2) assert.ok(Math.abs(line.offsets[0] - line.offsets[1]) >= 24);

  assert.deepStrictEqual(Object.keys(line.pose).sort(), ['pitch', 'pivotX', 'pivotY', 'roll', 'yaw']);
  assert.ok(config.exitEffects.includes(line.exitEffect));
  assert.equal(line.exitStartMs, null);
  assert.deepStrictEqual(line.bursts, []);
  assert.ok(line.width > 0 && line.height > 0);
});

test('buildLine reserves room for the translation row only when shown', () => {
  const hidden = buildSampleLine({ showTranslation: false });
  const shown = buildSampleLine({ showTranslation: true });
  assert.ok(shown.line.height > hidden.line.height, 'translation row must add height');
  assert.equal(hidden.line.translationPx, 0);
  assert.equal(hidden.line.translationWidth, 0);
  assert.ok(shown.line.translationPx > 0 && shown.line.translationWidth > 0);
  const noTranslation = engine.buildLine({ text: 'hello world' }, 0, quietConfig(), engine.createRng(1), measure);
  assert.equal(noTranslation.translation, null);
  assert.equal(noTranslation.translationWidth, 0);
});

/** Size-aware measurer: every character is half of the font size wide. */
const pxMeasure = (text, sizePx) => Array.from(String(text)).length * (sizePx || 0) * 0.5;

test('buildLine width covers the translation row when the translation is shown', () => {
  const shown = engine.buildLine(data.lyrics[0], 0, quietConfig({ showTranslation: true }), engine.createRng(5), pxMeasure);
  const widestLyricRow = Math.max(...shown.rowWidths);
  const translationWidth = pxMeasure(shown.translation, shown.translationPx);

  assert.equal(shown.translationWidth, translationWidth);
  assert.ok(translationWidth > widestLyricRow, 'this translation is wider than the lyric rows');
  assert.equal(shown.width, translationWidth);
  assert.ok(shown.width >= translationWidth);
  // the block is what placeLine constrains, so it stays inside the margins
  const bounds = { width: 1280, height: 720 };
  const opts = { margin: 24, gap: 16, attempts: 40 };
  for (let seed = 1; seed <= 30; seed += 1) {
    const spot = engine.placeLine({ width: shown.width, height: shown.height }, [], bounds, opts, engine.createRng(seed));
    assert.ok(spot, `seed ${seed} must find a spot`);
    assert.ok(spot.x >= 24 && spot.x + shown.width <= bounds.width - 24, `seed ${seed}: ${spot.x}`);
    assert.ok(spot.y >= 24 && spot.y + shown.height <= bounds.height - 24, `seed ${seed}: ${spot.y}`);
  }
});

test('buildLine width is the widest lyric row while the translation is hidden', () => {
  const hidden = engine.buildLine(data.lyrics[0], 0, quietConfig({ showTranslation: false }), engine.createRng(5), pxMeasure);
  assert.equal(hidden.width, Math.max(...hidden.rowWidths));
  assert.equal(hidden.translationWidth, 0);
  assert.equal(hidden.translationPx, 0);

  // a lyric row wider than the translation still wins
  const wide = engine.buildLine(
    { text: '一二三四五六七八九十', translation: 'short' },
    0,
    quietConfig({ showTranslation: true }),
    engine.createRng(5),
    pxMeasure,
  );
  assert.equal(wide.width, Math.max(Math.max(...wide.rowWidths), wide.translationWidth));
  assert.ok(wide.width > wide.translationWidth);
});

test('buildLine measures the translation row with the built-in estimator when no measurer is given', () => {
  const line = engine.buildLine(data.lyrics[0], 0, quietConfig({ showTranslation: true }), engine.createRng(5));
  assert.ok(line.translationWidth > 0);
  assert.ok(line.width >= line.translationWidth);
  assert.ok(line.width >= Math.max(...line.rowWidths));
});

test('buildLine is deterministic for one seed and varies across seeds', () => {
  const config = quietConfig();
  const a = engine.buildLine(data.lyrics[1], 1, config, engine.createRng(7), measure);
  const b = engine.buildLine(data.lyrics[1], 1, config, engine.createRng(7), measure);
  const c = engine.buildLine(data.lyrics[1], 1, config, engine.createRng(8), measure);
  assert.deepStrictEqual(a, b);
  assert.notDeepStrictEqual(a, c);
  // the measurer is optional: an estimator keeps the geometry usable
  const estimated = engine.buildLine(data.lyrics[1], 1, config, engine.createRng(7));
  assert.ok(estimated.width > 0 && estimated.height > 0);
});

test('lineSchedule spaces lines four beats apart plus the track gap', () => {
  // 96 BPM -> 625ms per beat, 4 beats = 2500ms per line, 400ms gap
  assert.deepStrictEqual(engine.lineSchedule(0, data.demoTrack), {
    startMs: 0, endMs: 2500, durationMs: 2500, gapMs: 400,
  });
  assert.deepStrictEqual(engine.lineSchedule(1, data.demoTrack), {
    startMs: 2900, endMs: 5400, durationMs: 2500, gapMs: 400,
  });
  assert.deepStrictEqual(engine.lineSchedule(7, data.demoTrack), {
    startMs: 20300, endMs: 22800, durationMs: 2500, gapMs: 400,
  });
});

test('lineSchedule follows the track it is given instead of the built-in defaults', () => {
  const track = { bpm: 120, lineGapMs: 500 };
  assert.deepStrictEqual(engine.lineSchedule(0, track), {
    startMs: 0, endMs: 2000, durationMs: 2000, gapMs: 500,
  });
  assert.deepStrictEqual(engine.lineSchedule(3, track), {
    startMs: 7500, endMs: 9500, durationMs: 2000, gapMs: 500,
  });
  // no track at all: the documented 96 BPM / 400ms fallbacks
  assert.deepStrictEqual(engine.lineSchedule(1, undefined), {
    startMs: 2900, endMs: 5400, durationMs: 2500, gapMs: 400,
  });
  assert.deepStrictEqual(engine.lineSchedule(-2, data.demoTrack).startMs, 0);
});

test('buildLine takes its window and beat from config.track', () => {
  const track = { bpm: 120, lineGapMs: 500 };
  const line = engine.buildLine(data.lyrics[1], 1, quietConfig({ track }), engine.createRng(3), measure);
  assert.equal(line.startMs, 2500);
  assert.equal(line.endMs, 4500);
  assert.equal(line.beatMs, 500);
  assert.equal(line.units[0].appearAt, 2500);
  assert.ok(line.units[line.units.length - 1].appearAt < 4500);

  // without a track the engine falls back to 96 BPM / 400ms, beat 625ms
  const fallback = engine.buildLine(data.lyrics[1], 1, quietConfig(), engine.createRng(3), measure);
  assert.equal(fallback.startMs, 2900);
  assert.equal(fallback.endMs, 5400);
  assert.equal(fallback.beatMs, 625);
});

test('buildLine honours explicit startMs and endMs on the source', () => {
  const source = { text: data.lyrics[0].text, translation: data.lyrics[0].translation, startMs: 1234, endMs: 5678 };
  const line = engine.buildLine(source, 3, quietConfig({ track: { bpm: 120, lineGapMs: 500 } }), engine.createRng(3), measure);

  assert.equal(line.startMs, 1234);
  assert.equal(line.endMs, 5678);
  assert.equal(line.index, 3);
  const timed = engine.distributeTiming(engine.splitUnits(source.text), 1234, 5678);
  assert.deepStrictEqual(line.units.map((u) => u.appearAt), timed.map((u) => u.appearAt));
  assert.equal(line.units[0].appearAt, 1234);
  assert.ok(line.units[line.units.length - 1].appearAt < 5678);
  // the track still sets the beat length
  assert.equal(line.beatMs, 500);

  // a source without explicit timing falls back to the track schedule
  const scheduled = engine.buildLine(
    { text: data.lyrics[0].text },
    3,
    quietConfig({ track: { bpm: 120, lineGapMs: 500 } }),
    engine.createRng(3),
    measure,
  );
  assert.equal(scheduled.startMs, 7500);
  assert.equal(scheduled.endMs, 9500);
});

/* ------------------------------------------------------------------ */
/* 12. sampleLine                                                      */
/* ------------------------------------------------------------------ */

test('sampleLine returns the documented frame shape', () => {
  const { line, config } = buildSampleLine();
  const frame = engine.sampleLine(line, line.startMs + 50, config);
  assert.deepStrictEqual(Object.keys(frame).sort(), ['line', 'units']);
  assert.deepStrictEqual(Object.keys(frame.line).sort(), ['opacity', 'rgbSplit', 'scale', 'slice', 'static', 'x', 'y']);
  assert.equal(frame.units.length, line.units.length);
  frame.units.forEach((unit) => {
    assert.deepStrictEqual(Object.keys(unit).sort(), ['blur', 'glow', 'opacity', 'rotate', 'rotateX', 'scale', 'x', 'y']);
    ['scale', 'rotate', 'rotateX', 'x', 'y', 'opacity', 'blur', 'glow'].forEach((key) => {
      assert.ok(Number.isFinite(unit[key]), `${key} must be a finite number`);
    });
  });
});

test('sampleLine keeps a unit invisible until its appearAt and ramps it in afterwards', () => {
  const { line, config } = buildSampleLine();
  const duration = 420 / config.speedMultiplier;
  const unit = line.units[0];
  assert.equal(engine.sampleLine(line, unit.appearAt - 1, config).units[0].opacity, 0);
  assert.equal(engine.sampleLine(line, unit.appearAt, config).units[0].opacity, 0);
  const mid = engine.sampleLine(line, unit.appearAt + duration / 2, config).units[0];
  assert.ok(mid.opacity > 0 && mid.opacity < 1);
  assert.equal(engine.sampleLine(line, unit.appearAt + duration, config).units[0].opacity, 1);
  assert.ok(engine.sampleLine(line, unit.appearAt + duration - 1, config).units[0].opacity < 1);
});

test('sampleLine scales the entrance with speedMultiplier', () => {
  const fast = buildSampleLine({ speedMultiplier: 2 });
  const slow = buildSampleLine({ speedMultiplier: 1 });
  const at = fast.line.units[0].appearAt;
  assert.equal(engine.sampleLine(fast.line, at + 210, fast.config).units[0].opacity, 1);
  assert.ok(engine.sampleLine(slow.line, at + 210, slow.config).units[0].opacity < 1);
});

test('sampleLine entrance toggles: elastic, rotate, flyIn, colorGlow', () => {
  const withElastic = buildSampleLine({ entrance: { elastic: true } });
  const noElastic = buildSampleLine({ entrance: { elastic: false } });
  const at = withElastic.line.units[0].appearAt;
  const duration = 420 / withElastic.config.speedMultiplier;
  const overshoot = [0.3, 0.5, 0.6, 0.7, 0.8, 0.9]
    .map((p) => engine.sampleLine(withElastic.line, at + duration * p, withElastic.config).units[0].scale);
  assert.ok(Math.max(...overshoot) > 1, 'elastic must overshoot');
  assert.equal(engine.sampleLine(withElastic.line, at + duration, withElastic.config).units[0].scale, 1);
  [0.3, 0.6, 0.9].forEach((p) => {
    assert.equal(engine.sampleLine(noElastic.line, at + duration * p, noElastic.config).units[0].scale, 1);
  });

  const withRotate = buildSampleLine({ entrance: { rotate: true } });
  const noRotate = buildSampleLine({ entrance: { rotate: false } });
  assert.ok(engine.sampleLine(withRotate.line, at + duration * 0.3, withRotate.config).units[0].rotateX > 0);
  assert.equal(engine.sampleLine(withRotate.line, at + duration, withRotate.config).units[0].rotateX, 0);
  [0.1, 0.5, 0.9].forEach((p) => {
    assert.equal(engine.sampleLine(noRotate.line, at + duration * p, noRotate.config).units[0].rotateX, 0);
  });

  const withFly = buildSampleLine({ entrance: { flyIn: true } });
  const noFly = buildSampleLine({ entrance: { flyIn: false } });
  const flyOffset = (sample, unit) => Math.hypot(sample.x - unit.jitterX, sample.y - unit.jitterY);
  const flyUnit = withFly.line.units[0];
  const early = engine.sampleLine(withFly.line, flyUnit.appearAt + 1, withFly.config).units[0];
  assert.ok(flyOffset(early, flyUnit) > 1, 'flyIn must displace the unit at the start');
  const late = engine.sampleLine(withFly.line, flyUnit.appearAt + duration, withFly.config).units[0];
  near(flyOffset(late, flyUnit), 0, 'flyIn settles');
  [0.1, 0.5, 0.9].forEach((p) => {
    const sample = engine.sampleLine(noFly.line, noFly.line.units[0].appearAt + duration * p, noFly.config).units[0];
    near(flyOffset(sample, noFly.line.units[0]), 0, 'flyIn off');
  });

  const withGlow = buildSampleLine({ entrance: { colorGlow: true } });
  const noGlow = buildSampleLine({ entrance: { colorGlow: false } });
  const glowAt = withGlow.line.units[0].appearAt;
  assert.equal(engine.sampleLine(withGlow.line, glowAt - 1, withGlow.config).units[0].glow, 0);
  assert.equal(engine.sampleLine(withGlow.line, glowAt, withGlow.config).units[0].glow, 1);
  near(engine.sampleLine(withGlow.line, glowAt + 300, withGlow.config).units[0].glow, 0.675, 'glow halfway');
  near(engine.sampleLine(withGlow.line, glowAt + 600, withGlow.config).units[0].glow, 0.35, 'glow rest');
  near(engine.sampleLine(withGlow.line, glowAt + 5000, withGlow.config).units[0].glow, 0.35, 'glow holds');
  [0, 300, 5000].forEach((offset) => {
    assert.equal(engine.sampleLine(noGlow.line, noGlow.line.units[0].appearAt + offset, noGlow.config).units[0].glow, 0);
  });
});

test('sampleLine floats per character or as a whole line at the configured amplitude', () => {
  const perCharacter = buildSampleLine({ motionMode: 'perCharacter', floatAmplitude: 8, floatSpeed: 1.2 });
  const wholeLine = buildSampleLine({ motionMode: 'wholeLine', floatAmplitude: 8, floatSpeed: 1.2 });
  const still = buildSampleLine({ motionMode: 'wholeLine', floatAmplitude: 0, floatSpeed: 1.2 });
  const t = settledAt(perCharacter.line, perCharacter.config);

  const perFrame = engine.sampleLine(perCharacter.line, t, perCharacter.config);
  const offsets = perFrame.units.map((unit, i) => [unit.x - perCharacter.line.units[i].jitterX, unit.y - perCharacter.line.units[i].jitterY]);
  assert.ok(new Set(offsets.map((o) => o[0].toFixed(6))).size > 1, 'each unit drifts on its own phase');
  offsets.forEach(([dx, dy]) => {
    assert.ok(Math.abs(dx) <= 8 && Math.abs(dy) <= 8);
  });
  assert.equal(perFrame.line.x, 0);

  const wholeFrame = engine.sampleLine(wholeLine.line, t, wholeLine.config);
  assert.ok(Math.abs(wholeFrame.line.x) <= 8 && Math.abs(wholeFrame.line.y) <= 8);
  assert.ok(Math.abs(wholeFrame.line.x) > 0 || Math.abs(wholeFrame.line.y) > 0);
  wholeFrame.units.forEach((unit, i) => {
    near(unit.x, wholeLine.line.units[i].jitterX, 'unit x stays on its jitter');
    near(unit.y, wholeLine.line.units[i].jitterY, 'unit y stays on its jitter');
  });

  const stillFrame = engine.sampleLine(still.line, t, still.config);
  assert.equal(stillFrame.line.x, 0);
  assert.equal(stillFrame.line.y, 0);

  // frequency: one period is 1000 / floatSpeed milliseconds
  const period = 1000 / wholeLine.config.floatSpeed;
  const a = engine.sampleLine(wholeLine.line, t, wholeLine.config).line;
  const b = engine.sampleLine(wholeLine.line, t + period, wholeLine.config).line;
  near(a.x, b.x, 'float repeats after one period');
  near(a.y, b.y, 'float repeats after one period');
});

test('sampleLine treats jitter as a static layout offset', () => {
  const { line, config } = buildSampleLine({ floatAmplitude: 0 });
  const settled = settledAt(line, config);
  const first = engine.sampleLine(line, settled, config);
  const second = engine.sampleLine(line, settled + 900, config);
  line.units.forEach((unit, i) => {
    assert.equal(first.units[i].rotate, unit.jitterDeg);
    assert.equal(first.units[i].x, unit.jitterX);
    assert.equal(first.units[i].y, unit.jitterY);
    assert.equal(second.units[i].x, unit.jitterX);
    assert.equal(second.units[i].rotate, unit.jitterDeg);
  });
});

test('sampleLine exit: nine effects, distinct shapes, zero opacity at the end', () => {
  const { line, config } = buildSampleLine();
  const exitMs = 600 / config.speedMultiplier;
  const exitStartMs = settledAt(line, config) + 200;
  const base = engine.sampleLine(line, exitStartMs, config);

  const ids = data.exitEffects.map((effect) => effect.id);
  assert.equal(ids.length, 9);
  const shapes = new Set();
  ids.forEach((id) => {
    const exiting = { ...line, exitStartMs, exitEffect: id };
    assert.deepStrictEqual(engine.sampleLine(exiting, exitStartMs, config), base, `${id} must be neutral at progress 0`);
    const half = engine.sampleLine(exiting, exitStartMs + exitMs * 0.5, config);
    shapes.add(JSON.stringify(half));
    const done = engine.sampleLine(exiting, exitStartMs + exitMs, config);
    assert.equal(done.line.opacity, 0, `${id} must be fully transparent at progress 1`);
    assert.ok(half.line.opacity > 0 && half.line.opacity < config.opacity, `${id} must fade`);
  });
  assert.equal(shapes.size, 9, 'every exit effect needs its own output shape');

  // no exit configured: the line keeps its configured opacity
  assert.equal(engine.sampleLine(line, exitStartMs, config).line.opacity, config.opacity);
  assert.equal(engine.sampleLine(line, exitStartMs, config).line.scale, 1);
});

test('sampleLine glitch bursts only change the frame inside their window', () => {
  const { line, config } = buildSampleLine();
  const burst = engine.glitchBurst(engine.createRng(4), 7);
  const start = line.startMs + burst.delayMs;
  const kinds = ['rgb', 'slice', 'static'];
  kinds.forEach((kind) => {
    const glitched = { ...line, bursts: [{ delayMs: burst.delayMs, durationMs: burst.durationMs, kind }] };
    const inside = engine.sampleLine(glitched, start + burst.durationMs / 2, config);
    const outsideBefore = engine.sampleLine(glitched, start - 5, config);
    const outsideAfter = engine.sampleLine(glitched, start + burst.durationMs + 5, config);
    const clean = engine.sampleLine(line, start + burst.durationMs / 2, config);

    assert.notDeepStrictEqual(inside, clean, `${kind} burst must change the frame`);
    assert.deepStrictEqual(outsideBefore, engine.sampleLine(line, start - 5, config));
    assert.deepStrictEqual(outsideAfter, engine.sampleLine(line, start + burst.durationMs + 5, config));
    if (kind === 'rgb') assert.ok(inside.line.rgbSplit > 0);
    if (kind === 'slice') assert.ok(inside.line.slice > 0);
    if (kind === 'static') assert.ok(inside.line.static > 0);
    assert.equal(clean.line.rgbSplit, 0);
    assert.equal(clean.line.slice, 0);
    assert.equal(clean.line.static, 0);
  });
});

test('sampleLine rotates the burst kind when a burst carries none', () => {
  const { line, config } = buildSampleLine();
  // four non-overlapping windows, none of them with an explicit kind
  const bursts = [0, 1, 2, 3].map((i) => ({ delayMs: 1000 * (i + 1), durationMs: 150 }));
  const glitched = { ...line, bursts };
  const at = (i) => engine.sampleLine(glitched, line.startMs + 1000 * (i + 1) + 75, config).line;

  assert.ok(at(0).rgbSplit > 0, 'first burst is rgb');
  assert.equal(at(0).slice, 0);
  assert.equal(at(0).static, 0);

  assert.ok(at(1).slice > 0, 'second burst is slice');
  assert.equal(at(1).rgbSplit, 0);
  assert.equal(at(1).static, 0);

  assert.ok(at(2).static > 0, 'third burst is static');
  assert.equal(at(2).rgbSplit, 0);
  assert.equal(at(2).slice, 0);
  near(at(2).opacity, 1 - 0.4 * config.glitchIntensity, 'a static burst dims the line');

  assert.ok(at(3).rgbSplit > 0, 'the rotation wraps back to rgb');
  assert.equal(at(3).slice, 0);
  assert.equal(at(3).static, 0);

  // outside every window the frame is the clean one
  assert.deepStrictEqual(
    engine.sampleLine(glitched, line.startMs + 500, config),
    engine.sampleLine(line, line.startMs + 500, config),
  );
});

test('sampleLine keeps a constant static baseline while the persistent texture is on', () => {
  const plain = buildSampleLine();
  const persistent = buildSampleLine({ glitchPersistent: true, glitchIntensity: 0.5 });
  const strong = buildSampleLine({ glitchPersistent: true, glitchIntensity: 1 });
  const t = settledAt(plain.line, plain.config);

  assert.equal(engine.sampleLine(plain.line, t, plain.config).line.static, 0, 'no baseline while the texture is off');

  const frame = engine.sampleLine(persistent.line, t, persistent.config).line;
  near(frame.static, 0.25, 'baseline is half of the configured intensity');
  assert.equal(frame.rgbSplit, 0);
  assert.equal(frame.slice, 0);
  assert.equal(frame.opacity, persistent.config.opacity, 'the baseline does not dim the line');

  // constant over time, and it scales with the intensity
  const later = engine.sampleLine(persistent.line, t + 4000, persistent.config).line;
  assert.equal(later.static, frame.static);
  near(engine.sampleLine(strong.line, t, strong.config).line.static, 0.5, 'baseline at full intensity');

  // a static burst on top of the baseline raises it to the full intensity
  const withBurst = { ...persistent.line, bursts: [{ delayMs: 2000, durationMs: 150, kind: 'static' }] };
  near(engine.sampleLine(withBurst, persistent.line.startMs + 2075, persistent.config).line.static, 0.5);
});

test('sampleLine music reactive scaling follows energy and the beat envelope', () => {
  const { line, config } = buildSampleLine({ musicReactive: true, musicReactiveIntensity: 0.2 });
  const quiet = buildSampleLine({ musicReactive: false, musicReactiveIntensity: 0.2 });
  const t = settledAt(line, config);
  const frame = engine.sampleLine(line, t, config);
  line.units.forEach((unit, i) => {
    near(frame.units[i].scale, 1 + (unit.energy - 0.5) * 2 * 0.2, `unit ${i} beat scale`);
  });
  assert.equal(engine.sampleLine(quiet.line, t, quiet.config).line.scale, 1);
  assert.ok(frame.line.scale > 1, 'the whole line pulses on the beat');

  // fast attack, slow release: the peak sits early in the beat and the tail is nearly gone
  const beatMs = line.beatMs;
  const samples = range(0, 10).map((k) => engine.sampleLine(line, k * beatMs / 10, config).line.scale - 1);
  const peak = Math.max(...samples);
  const peakIndex = samples.indexOf(peak);
  assert.ok(peakIndex >= 1 && peakIndex <= 2, `peak at sample ${peakIndex}`);
  assert.ok(samples[9] < peak * 0.05, 'the envelope must have decayed by the end of the beat');
  samples.forEach((value) => assert.ok(value >= 0));
});

test('sampleLine is a pure function of its inputs', () => {
  const { line, config } = buildSampleLine({ floatAmplitude: 5, musicReactive: true });
  const snapshot = JSON.parse(JSON.stringify(line));
  const frozenLine = deepFreeze(JSON.parse(JSON.stringify(line)));
  const frozenConfig = deepFreeze(JSON.parse(JSON.stringify(config)));
  const t = line.startMs + 777;

  const first = engine.sampleLine(frozenLine, t, frozenConfig);
  const second = engine.sampleLine(frozenLine, t, frozenConfig);
  assert.deepStrictEqual(first, second);
  assert.deepStrictEqual(JSON.parse(JSON.stringify(frozenLine)), snapshot);
});

/* ------------------------------------------------------------------ */
/* Demo data fidelity                                                  */
/* ------------------------------------------------------------------ */

test('FL.data.lyrics holds the eight original demo lines verbatim', () => {
  const expected = [
    '夜色落在屏幕的边缘',
    '每一个字都悄悄亮起',
    '光在空气里慢慢漂浮',
    '你听见了吗 the night is glowing',
    '让歌词替我说完这一句很长很长的心事',
    "Don't stop the music, don't stop",
    '把此刻唱给桌面听',
    '直到最后一个字散成星光',
  ];
  assert.equal(data.lyrics.length, 8);
  assert.deepStrictEqual(data.lyrics.map((line) => line.text), expected);
  assert.deepStrictEqual(data.lyrics.map((line) => line.translation), [
    'The night settles at the edge of the screen',
    'Every word lights up quietly',
    'Light drifts slowly through the air',
    'Can you hear it? The night is glowing',
    'Let the lyrics finish this long, long thought',
    '别停下音乐，别停下',
    'Sing this moment to the desktop',
    'Until the last word scatters into starlight',
  ]);
});

test('FL.data.defaults matches the product defaults', () => {
  const d = data.defaults;
  assert.equal(d.colorMode, 'single');
  assert.equal(d.singleColor, '#FFFFFF');
  assert.equal(d.outlineColor, '#0000FF');
  assert.equal(d.outlineThickness, 0.52);
  assert.equal(d.fontSizeVariationMode, 'wholeLine');
  assert.equal(d.fontSizeVariation, 0.2);
  assert.equal(d.perspectiveYawMax, 30);
  assert.equal(d.perspectivePitchMax, 20);
  assert.equal(d.perspectiveRollMax, 15);
  assert.equal(d.motionMode, 'perCharacter');
  assert.deepStrictEqual(d.exitEffects, ['scatter', 'reversePerCharacter', 'dust']);
  assert.equal(d.musicReactive, false);
  assert.equal(d.glitchBurst, false);
  assert.equal(d.glitchPersistent, false);
  assert.equal(d.maxVisibleLines, 2);
  assert.equal(d.showTranslation, false);
});

test('FL.data carries the palettes, exit effects, showcase preset and demo track', () => {
  assert.deepStrictEqual(Object.keys(data.palettes).sort(), ['candy', 'cool', 'neon', 'warm']);
  assert.equal(data.palettes.neon.length, 5);
  assert.deepStrictEqual(data.exitEffects.map((effect) => effect.id), [
    'fade', 'scatter', 'floatUp', 'shrink', 'reversePerCharacter', 'dust', 'glitchRgbSplit', 'glitchSlice', 'glitchStatic',
  ]);
  assert.ok(data.exitEffects.every((effect) => typeof effect.label === 'string' && effect.label.length > 0));
  assert.deepStrictEqual(data.showcase, {
    colorMode: 'random',
    palette: 'neon',
    glowStrength: 0.6,
    fontSizeVariationMode: 'perCharacter',
    musicReactive: true,
    musicReactiveIntensity: 0.18,
    maxVisibleLines: 3,
  });
  assert.deepStrictEqual(data.demoTrack, {
    title: '示例曲目',
    artist: 'FloatingLyrics 演示',
    bpm: 96,
    lineGapMs: 400,
    holdMs: 600,
  });
});
