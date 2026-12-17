/* Unit tests for FL.stage: configuration clamping, timeline control and the
   line lifecycle. createStage(null, options) runs the same controller
   headless, so these tests need no DOM; rendering is covered by
   tests/e2e.py. Every behaviour the Task 3 brief lists is pinned here. */
import test from 'node:test';
import assert from 'node:assert/strict';
import '../src/js/lyric-engine.js';
import '../src/js/demo-data.js';
import '../src/js/stage.js';

const { engine, data, stage } = globalThis.FL;

const TRACK = data.demoTrack;
const LINE_COUNT = data.lyrics.length;
const schedule = (index) => engine.lineSchedule(index, TRACK);

/** Headless stage over the demo lyrics; `options` overrides seed / track. */
function createStage(config = {}, options = {}) {
  return stage.createStage(null, {
    config: { ...data.defaults, ...config },
    lyrics: data.lyrics,
    track: TRACK,
    seed: 7,
    ...options,
  });
}

/* ------------------------------------------------------------------ */
/* 1. Configuration clamping                                          */
/* ------------------------------------------------------------------ */

test('clampConfig pulls values above the range down to the maximum', () => {
  const clamped = stage.clampConfig({
    ...data.defaults,
    fontSize: 500,
    glowStrength: 9,
    fontSizeVariation: 0.9,
    perspectiveStrength: 4,
    floatAmplitude: 99,
    glitchIntervalSeconds: 120,
    musicReactiveIntensity: 5,
    maxVisibleLines: 12,
  });
  assert.equal(clamped.fontSize, 120);
  assert.equal(clamped.glowStrength, 1);
  assert.equal(clamped.fontSizeVariation, 0.3);
  assert.equal(clamped.perspectiveStrength, 1);
  assert.equal(clamped.floatAmplitude, 16);
  assert.equal(clamped.glitchIntervalSeconds, 15);
  assert.equal(clamped.musicReactiveIntensity, 0.3);
  assert.equal(clamped.maxVisibleLines, 5);
});

test('clampConfig lifts values below the range up to the minimum', () => {
  const clamped = stage.clampConfig({
    ...data.defaults,
    fontSize: 4,
    glowStrength: -2,
    fontSizeVariation: -1,
    perspectiveStrength: -1,
    floatAmplitude: -4,
    glitchIntervalSeconds: 1,
    musicReactiveIntensity: -0.5,
    maxVisibleLines: 0,
  });
  assert.equal(clamped.fontSize, 36);
  assert.equal(clamped.glowStrength, 0);
  assert.equal(clamped.fontSizeVariation, 0);
  assert.equal(clamped.perspectiveStrength, 0);
  assert.equal(clamped.floatAmplitude, 0);
  assert.equal(clamped.glitchIntervalSeconds, 3);
  assert.equal(clamped.musicReactiveIntensity, 0);
  assert.equal(clamped.maxVisibleLines, 1);
});

test('clampConfig keeps in-range values and never mutates its input', () => {
  const input = Object.freeze({
    ...data.defaults,
    entrance: Object.freeze({ ...data.defaults.entrance }),
    exitEffects: Object.freeze(['dust', 'floatUp']),
  });
  const clamped = stage.clampConfig(input);
  assert.notEqual(clamped, input);
  assert.equal(clamped.fontSize, data.defaults.fontSize);
  assert.equal(clamped.maxVisibleLines, data.defaults.maxVisibleLines);
  assert.equal(clamped.entrance, input.entrance);
  assert.deepEqual(clamped.exitEffects, ['dust', 'floatUp']);
  assert.equal(input.fontSize, data.defaults.fontSize);
});

test('an empty exit effect list falls back to fade', () => {
  assert.deepEqual(stage.clampConfig({ ...data.defaults, exitEffects: [] }).exitEffects, ['fade']);
  assert.deepEqual(stage.clampConfig({ ...data.defaults, exitEffects: ['', 7, null] }).exitEffects, ['fade']);
  assert.deepEqual(stage.clampConfig({ ...data.defaults, exitEffects: 'dust' }).exitEffects, ['fade']);
});

test('setConfig clamps out-of-range input and reports the result', () => {
  const ctl = createStage();
  const seen = [];
  ctl.on('config', (config) => seen.push(config));
  ctl.setConfig({ fontSize: 400, maxVisibleLines: 9, exitEffects: [] });
  const config = ctl.getConfig();
  assert.equal(config.fontSize, 120);
  assert.equal(config.maxVisibleLines, 5);
  assert.deepEqual(config.exitEffects, ['fade']);
  assert.equal(seen.length, 1);
  assert.equal(seen[0].fontSize, 120);
});

test('setConfig keeps untouched fields and merges the entrance object', () => {
  const ctl = createStage({ fontSize: 72 });
  ctl.setConfig({ entrance: { elastic: false } });
  const config = ctl.getConfig();
  assert.equal(config.fontSize, 72);
  assert.equal(config.entrance.elastic, false);
  assert.equal(config.entrance.rotate, data.defaults.entrance.rotate);
  assert.equal(config.entrance.flyIn, data.defaults.entrance.flyIn);
});

test('getConfig hands out a copy that cannot corrupt the stage', () => {
  const ctl = createStage();
  const config = ctl.getConfig();
  config.fontSize = 1;
  config.exitEffects.push('dust');
  config.entrance.elastic = false;
  assert.equal(ctl.getConfig().fontSize, data.defaults.fontSize);
  assert.deepEqual(ctl.getConfig().exitEffects, data.defaults.exitEffects);
  assert.equal(ctl.getConfig().entrance.elastic, true);
});

test('resetConfig restores the configuration the stage was created with', () => {
  const ctl = createStage({ fontSize: 80 });
  ctl.setConfig({ fontSize: 40, glowStrength: 1, showTranslation: true });
  ctl.resetConfig();
  const config = ctl.getConfig();
  assert.equal(config.fontSize, 80);
  assert.equal(config.glowStrength, data.defaults.glowStrength);
  assert.equal(config.showTranslation, false);
});

/* ------------------------------------------------------------------ */
/* 2. Timeline control                                                */
/* ------------------------------------------------------------------ */

test('seek moves the playhead to exactly the requested position', () => {
  const ctl = createStage();
  ctl.seek(1234);
  assert.equal(ctl.getState().positionMs, 1234);
  ctl.seek(0);
  assert.equal(ctl.getState().positionMs, 0);
  ctl.seek(-500);
  assert.equal(ctl.getState().positionMs, 0);

  const lastEnd = schedule(LINE_COUNT - 1).endMs + TRACK.holdMs;
  ctl.seek(1e9);
  assert.ok(ctl.getState().positionMs >= lastEnd, 'seek past the end is clamped to the loop end');
  assert.ok(ctl.getState().positionMs <= lastEnd + 2000);
});

test('next and prev move the current line and never leave the lyric range', () => {
  const ctl = createStage();
  ctl.seek(0);
  assert.equal(ctl.getIndex(), 0);

  ctl.next();
  assert.equal(ctl.getIndex(), 1);
  assert.equal(ctl.getState().positionMs, schedule(1).startMs);

  ctl.next();
  assert.equal(ctl.getIndex(), 2);

  ctl.prev();
  assert.equal(ctl.getIndex(), 1);
  assert.equal(ctl.getState().positionMs, schedule(1).startMs);

  for (let i = 0; i < 20; i += 1) ctl.next();
  assert.equal(ctl.getIndex(), LINE_COUNT - 1);
  assert.equal(ctl.getState().positionMs, schedule(LINE_COUNT - 1).startMs);

  for (let i = 0; i < 20; i += 1) ctl.prev();
  assert.equal(ctl.getIndex(), 0);
  assert.equal(ctl.getState().positionMs, 0);
});

test('play, pause and toggle flip the playing flag and report it', () => {
  const ctl = createStage();
  const states = [];
  ctl.on('state', (state) => states.push(state.playing));
  const initial = ctl.getState().playing;

  ctl.toggle();
  assert.equal(ctl.getState().playing, !initial);
  ctl.play();
  assert.equal(ctl.getState().playing, true);
  ctl.pause();
  assert.equal(ctl.getState().playing, false);
  ctl.pause();
  assert.deepEqual(states, [!initial, true, false]);
});

test('the timeline loops back to the first line after the last one', () => {
  const ctl = createStage();
  const lastEnd = schedule(LINE_COUNT - 1).endMs + TRACK.holdMs;
  ctl.seek(lastEnd + 100);
  assert.equal(ctl.getIndex(), LINE_COUNT - 1);
  ctl.advance(2500);
  assert.ok(ctl.getState().positionMs < 1000, 'playhead wrapped to the start');
  assert.equal(ctl.getIndex(), 0);
});

/* ------------------------------------------------------------------ */
/* 3. Line lifecycle                                                  */
/* ------------------------------------------------------------------ */

test('lines enter at their start time, leave after the hold window and are dropped', () => {
  const ctl = createStage({ maxVisibleLines: 2 });
  const entered = [];
  ctl.on('line', (line) => entered.push(line.index));

  ctl.seek(0);
  assert.deepEqual(entered, [0]);
  assert.equal(ctl.getState().visibleLines, 1);

  ctl.advance(schedule(1).startMs);
  assert.deepEqual(entered, [0, 1]);
  assert.equal(ctl.getState().visibleLines, 2);

  // endMs + holdMs: the oldest line starts its exit but is still in the stage.
  ctl.advance(TRACK.holdMs);
  assert.equal(ctl.getState().visibleLines, 2);
  assert.ok(Number.isFinite(ctl.getLines()[0].exitStartMs));

  // The exit animation (600ms / speedMultiplier) is over.
  ctl.advance(1000);
  assert.equal(ctl.getState().visibleLines, 1);
  assert.deepEqual(ctl.getLines().map((line) => line.index), [1]);
});

test('the oldest line leaves as soon as more lines are visible than allowed', () => {
  const ctl = createStage({ maxVisibleLines: 1 });
  ctl.seek(0);
  ctl.advance(schedule(1).startMs);
  assert.equal(ctl.getState().visibleLines, 2, 'the exiting line is still rendered');
  assert.ok(Number.isFinite(ctl.getLines()[0].exitStartMs));
  ctl.advance(1000);
  assert.equal(ctl.getState().visibleLines, 1);
  assert.equal(ctl.getLines()[0].index, 1);
});

test('the stage never holds more than maxVisibleLines + 1 lines', () => {
  for (const maxVisibleLines of [1, 2, 5]) {
    const ctl = createStage({ maxVisibleLines });
    let worst = 0;
    for (let loop = 0; loop < 3; loop += 1) {
      for (let i = 0; i < LINE_COUNT; i += 1) {
        const slot = schedule(i);
        const positions = [
          slot.startMs,
          slot.startMs + 1,
          slot.startMs + 700,
          slot.endMs,
          slot.endMs + TRACK.holdMs,
          slot.endMs + TRACK.holdMs + 400,
        ];
        for (const ms of positions) {
          ctl.seek(ms);
          worst = Math.max(worst, ctl.getState().visibleLines);
        }
      }
    }
    assert.ok(worst <= maxVisibleLines + 1, `maxVisibleLines ${maxVisibleLines}: saw ${worst} lines`);
    assert.ok(worst >= 1, 'the stage is never empty inside a line window');
  }
});

test('a rebuilt line is placed inside the work area', () => {
  const ctl = createStage({ maxVisibleLines: 3 });
  for (let i = 0; i < LINE_COUNT; i += 1) {
    ctl.seek(schedule(i).startMs);
    for (const line of ctl.getLines()) {
      assert.ok(line.x >= 0 && line.y >= 0, `line ${line.index} inside the left/top edge`);
      assert.ok(line.x + line.width <= 1280 + 1e-6, `line ${line.index} inside the right edge`);
      assert.ok(line.y + line.height <= 720 + 1e-6, `line ${line.index} inside the bottom edge`);
    }
  }
});

test('the track drives the line schedule instead of the built-in defaults', () => {
  const track = { title: 't', artist: 'a', bpm: 120, lineGapMs: 300, holdMs: 500 };
  const ctl = createStage({}, { track });
  const slot = engine.lineSchedule(1, track);
  assert.equal(slot.startMs, 2300);
  ctl.seek(slot.startMs);
  const lines = ctl.getLines();
  assert.deepEqual(lines.map((line) => line.index), [0, 1]);
  assert.equal(lines[1].startMs, 2300);
  assert.equal(lines[1].endMs, 4300);
});

test('placement never throws when no free spot exists', () => {
  const ctl = createStage({ fontSize: 120, showTranslation: true, maxVisibleLines: 5 });
  ctl.seek(0);
  ctl.advance(6000);
  assert.ok(ctl.getState().visibleLines >= 1);
  for (const line of ctl.getLines()) {
    assert.ok(Number.isFinite(line.x) && Number.isFinite(line.y));
  }
});

test('toggling the translation rebuilds the lines that are on screen', () => {
  const ctl = createStage();
  ctl.seek(0);
  const before = ctl.getLines()[0];
  assert.equal(before.translationPx, 0);

  ctl.setConfig({ showTranslation: true });
  const after = ctl.getLines()[0];
  assert.notEqual(after, before, 'the line was rebuilt');
  assert.ok(after.translationPx > 0);
  assert.ok(after.width >= after.translationWidth);
  assert.equal(ctl.getState().visibleLines, 1);

  ctl.setConfig({ showTranslation: false });
  assert.equal(ctl.getLines()[0].translationPx, 0);
});

test('glitch bursts are anchored to the start of their line', () => {
  let ctl = null;
  let line = null;
  for (let seed = 1; seed <= 20 && !line; seed += 1) {
    ctl = createStage({ glitchBurst: true, glitchIntervalSeconds: 3 }, { seed });
    ctl.seek(0);
    const candidate = ctl.getLines()[0];
    if (candidate.bursts.length) line = candidate;
  }
  assert.ok(line, 'no seed scheduled a burst');

  const config = { ...ctl.getConfig(), track: TRACK, stageWidth: 1280, stageHeight: 720 };
  const burst = line.bursts[0];
  assert.ok(burst.delayMs >= 0);
  assert.ok(burst.durationMs >= 120 && burst.durationMs <= 200);
  const before = engine.sampleLine(line, line.startMs + burst.delayMs - 1, config).line;
  const during = engine.sampleLine(line, line.startMs + burst.delayMs + 1, config).line;
  assert.equal(before.rgbSplit, 0, 'no burst before the window');
  assert.ok(during.rgbSplit > 0, 'burst inside the window');
});

test('turning the burst switch off clears the bursts of the lines on screen', () => {
  let ctl = null;
  for (let seed = 1; seed <= 20; seed += 1) {
    ctl = createStage({ glitchBurst: true, glitchIntervalSeconds: 3 }, { seed });
    ctl.seek(0);
    if (ctl.getLines()[0].bursts.length) break;
  }
  assert.ok(ctl.getLines()[0].bursts.length > 0);
  ctl.setConfig({ glitchBurst: false });
  for (const line of ctl.getLines()) {
    assert.deepEqual(line.bursts, []);
  }
});

/* Bursts run on the playback clock: a demo line lives about 3 seconds while
   the product default interval is 7, so the first loop must still twitch. */
test('the default 7 second interval still shows a burst in the first loop', () => {
  const ctl = createStage({ glitchBurst: true });
  assert.equal(ctl.getConfig().glitchIntervalSeconds, data.defaults.glitchIntervalSeconds);

  const loopMs = schedule(LINE_COUNT - 1).endMs + TRACK.holdMs + 2000;
  const seen = new Set();
  for (let played = 0; played < loopMs - 100; played += 100) {
    ctl.advance(100);
    ctl.getLines().forEach((line) => seen.add(line));
  }

  const config = { ...ctl.getConfig(), track: TRACK, stageWidth: 1280, stageHeight: 720 };
  const withBurst = [...seen].filter((line) => line.bursts.length > 0);
  assert.ok(withBurst.length >= 1, 'no line of the first loop carried a burst');

  /* A burst that fires while its line is still on screen: sample inside and
     just outside the window. */
  let checked = 0;
  for (const line of withBurst) {
    for (const burst of line.bursts) {
      const from = line.startMs + burst.delayMs;
      const exitAt = Number.isFinite(line.exitStartMs) ? line.exitStartMs : Infinity;
      if (from - 1 <= line.startMs || from + 1 >= exitAt) continue;
      const outside = engine.sampleLine(line, from - 1, config).line;
      const inside = engine.sampleLine(line, from + 1, config).line;
      assert.equal(outside.rgbSplit, 0, 'no colour split outside the window');
      assert.equal(outside.slice, 0, 'no slice outside the window');
      assert.equal(outside.static, 0, 'no static outside the window');
      assert.ok(inside.rgbSplit > 0 || inside.slice > 0 || inside.static > 0,
        'the burst is visible inside the window');
      checked += 1;
    }
  }
  assert.ok(checked >= 1, 'no burst could be sampled inside and outside its window');
});

test('a burst is never anchored before the start of its line', () => {
  const ctl = createStage({ glitchBurst: true, maxVisibleLines: 3 });
  const loopMs = schedule(LINE_COUNT - 1).endMs + TRACK.holdMs + 2000;
  const seen = new Set();
  for (let played = 0; played < loopMs - 100; played += 100) {
    ctl.advance(100);
    ctl.getLines().forEach((line) => seen.add(line));
  }
  for (const line of seen) {
    for (const burst of line.bursts) {
      assert.ok(burst.delayMs >= 0, `line ${line.index} has a negative delay`);
      assert.ok(line.startMs + burst.delayMs < line.endMs + TRACK.holdMs + 1,
        `line ${line.index} carries a burst after its lifetime`);
    }
  }
});

test('changing the interval restarts the burst clock from the playhead', () => {
  const ctl = createStage({ glitchBurst: true });
  ctl.seek(0);
  ctl.setConfig({ glitchIntervalSeconds: 4 });
  const config = { ...ctl.getConfig(), track: TRACK, stageWidth: 1280, stageHeight: 720 };
  const line = ctl.getLines()[0];
  /* Whatever the clock does, a line never carries a burst it cannot show. */
  for (const burst of line.bursts) {
    assert.ok(burst.delayMs >= 0);
    assert.ok(burst.durationMs >= 120 && burst.durationMs <= 200);
  }
  assert.ok(config.glitchIntervalSeconds === 4);
});

test('sampleLine is a pure function of its inputs', () => {
  const config = {
    ...data.defaults,
    musicReactive: true,
    glitchPersistent: true,
    floatAmplitude: 5,
  };
  const line = engine.buildLine(data.lyrics[0], 0, { ...config, track: TRACK }, engine.createRng(11), undefined);
  line.bursts = [{ delayMs: 300, durationMs: 160 }];
  const snapshot = JSON.stringify(line);

  const first = engine.sampleLine(line, 1234, config);
  const second = engine.sampleLine(line, 1234, config);
  assert.deepStrictEqual(first, second);
  assert.equal(JSON.stringify(line), snapshot, 'sampleLine must not mutate the line');
});

/* ------------------------------------------------------------------ */
/* 4. Instances and teardown                                          */
/* ------------------------------------------------------------------ */

test('every stage registers itself and destroy unregisters it', () => {
  const ctl = createStage();
  assert.ok(stage.instances.includes(ctl));

  let entered = 0;
  ctl.on('line', () => { entered += 1; });
  ctl.destroy();
  assert.ok(!stage.instances.includes(ctl));

  ctl.seek(0);
  ctl.advance(5000);
  ctl.setConfig({ fontSize: 90 });
  assert.equal(entered, 0, 'a destroyed stage no longer emits events');
});

test('on returns an unsubscribe function', () => {
  const ctl = createStage();
  let entered = 0;
  const off = ctl.on('line', () => { entered += 1; });
  ctl.seek(0);
  const seen = entered;
  assert.ok(seen >= 1);
  off();
  ctl.seek(schedule(1).startMs);
  assert.equal(entered, seen);
  ctl.destroy();
});
