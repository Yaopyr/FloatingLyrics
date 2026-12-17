/* Demo data for the lyric stage: original sample lyrics, the product default
 * configuration, the showcase preset, palettes, exit effects and the demo
 * track. Constants only; nothing here touches the DOM. */
(function (global) {
  'use strict';

  var FL = global.FL = global.FL || {};

  FL.data = {
    lyrics: [
      { text: '夜色落在屏幕的边缘', translation: 'The night settles at the edge of the screen' },
      { text: '每一个字都悄悄亮起', translation: 'Every word lights up quietly' },
      { text: '光在空气里慢慢漂浮', translation: 'Light drifts slowly through the air' },
      { text: '你听见了吗 the night is glowing', translation: 'Can you hear it? The night is glowing' },
      { text: '让歌词替我说完这一句很长很长的心事', translation: 'Let the lyrics finish this long, long thought' },
      { text: "Don't stop the music, don't stop", translation: '别停下音乐，别停下' },
      { text: '把此刻唱给桌面听', translation: 'Sing this moment to the desktop' },
      { text: '直到最后一个字散成星光', translation: 'Until the last word scatters into starlight' }
    ],

    defaults: {
      fontSize: 56,
      colorMode: 'single',
      singleColor: '#FFFFFF',
      palette: 'neon',
      outlineEnabled: true,
      outlineColor: '#0000FF',
      outlineThickness: 0.52,
      glowStrength: 0,
      fontSizeVariationMode: 'wholeLine',
      fontSizeVariation: 0.2,
      opacity: 1,
      speedMultiplier: 1.2,
      jitterPixels: 3,
      jitterDegrees: 5,
      perspective3D: true,
      perspectiveYawMax: 30,
      perspectivePitchMax: 20,
      perspectiveRollMax: 15,
      perspectiveStrength: 1,
      floatAmplitude: 5,
      floatSpeed: 1.2,
      motionMode: 'perCharacter',
      entrance: { elastic: true, rotate: true, flyIn: true, colorGlow: true },
      exitEffects: ['scatter', 'reversePerCharacter', 'dust'],
      musicReactive: false,
      musicReactiveIntensity: 0.1,
      glitchBurst: false,
      glitchIntervalSeconds: 7,
      glitchPersistent: false,
      glitchIntensity: 0.5,
      maxVisibleLines: 2,
      margin: 24,
      gap: 16,
      maxWidthRatio: 0.6,
      showTranslation: false
    },

    showcase: {
      colorMode: 'random',
      palette: 'neon',
      glowStrength: 0.6,
      fontSizeVariationMode: 'perCharacter',
      musicReactive: true,
      musicReactiveIntensity: 0.18,
      maxVisibleLines: 3
    },

    palettes: {
      neon: ['#4FE3FF', '#FF5CD6', '#B57CFF', '#66FFB2', '#FFE45C'],
      candy: ['#FF8FC7', '#FFC470', '#9BE564', '#6BD5FF', '#C49BFF'],
      cool: ['#6EC6FF', '#7FE7C4', '#9C9BFF', '#B2F0FF', '#8AB4F8'],
      warm: ['#FFB067', '#FF7A7A', '#FFD166', '#FF9E80', '#FFC2A1']
    },

    exitEffects: [
      { id: 'fade', label: '淡出' },
      { id: 'scatter', label: '逐字散开' },
      { id: 'floatUp', label: '整行上浮' },
      { id: 'shrink', label: '缩小' },
      { id: 'reversePerCharacter', label: '逐字反向' },
      { id: 'dust', label: '化作尘埃' },
      { id: 'glitchRgbSplit', label: '故障色差' },
      { id: 'glitchSlice', label: '故障切片' },
      { id: 'glitchStatic', label: '故障雪花' }
    ],

    demoTrack: { title: '示例曲目', artist: 'FloatingLyrics 演示', bpm: 96, lineGapMs: 400, holdMs: 600 }
  };
}(globalThis));
