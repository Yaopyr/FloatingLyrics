import test from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');

// The download button is the one place where the copy carries the release
// version and URL; both come from src/brand.json, so the assertion reads them
// from there instead of repeating the literals.
const brand = JSON.parse(readFileSync(join(root, 'src/brand.json'), 'utf8'));

// The content assertions read the build output, never a dist/ file that may
// be stale or missing in a fresh checkout: build into a temporary file.
let cached = null;
function builtHtml() {
  if (cached !== null) {
    return cached;
  }
  const dir = mkdtempSync(join(tmpdir(), 'fl-content-'));
  const out = join(dir, 'index.html');
  const build = spawnSync(
    'python3',
    ['tools/build.py', '--root', root, '--out', out],
    { cwd: root, encoding: 'utf8' },
  );
  assert.equal(build.status, 0, build.stderr || build.stdout);
  cached = readFileSync(out, 'utf8');
  return cached;
}

// The markup of one <section id="..."> block; sections never nest.
function section(id) {
  const html = builtHtml();
  const match = html.match(new RegExp(`<section[^>]*\\bid="${id}"[^>]*>([\\s\\S]*?)<\\/section>`));
  assert.ok(match, `missing section #${id}`);
  return match[1];
}

function count(source, pattern) {
  return (source.match(pattern) || []).length;
}

// The text must sit inside a <span> (possibly with attributes): text in a
// flex or grid container has to be wrapped.
function hasSpanText(markup, text) {
  const escaped = text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  return new RegExp(`<span[^>]*>${escaped}</span>`).test(markup);
}

const FEATURES = [
  ['跟随网易云播放', '通过 Windows SMTC 自动识别当前歌曲，播放进度来自只读内存时钟采样；无需手动搜索，默认按采样时刻自动同步歌词进度。'],
  ['逐字弹出', '中文按字、英文按词切分；有逐字歌词时按逐字时间，没有时按句时长均匀铺开。'],
  ['随机落点', '每句整句随机出现在当前显示器工作区，自动避让已显示歌词，永不越界。'],
  ['3D 透视', '每句随机产生轻微的三维倾斜与近大远小；倾斜围绕一个随机点，而不是固定绕内容中心。'],
  ['随机字号', '关闭、整句随机或逐字随机；逐字模式下每个字在设定范围内拥有独立字号。'],
  ['长句自动换行', '超过最大宽度的歌词换成多行并保持字号，最多两行，分行尽量均衡并随机左右错开。'],
  ['内置取色器', '字体颜色与描边颜色可用色相 / 饱和度 / 明度选择，预设色板与十六进制输入仍然保留。'],
  ['漂浮与抖动', '整句漂浮晃动或单字独立漂浮晃动，可在设置中切换。'],
  ['可组合入场动画', '弹性缩放、旋转翻转、随机方向飞入、随机彩色与光晕。'],
  ['可选退场动画', '淡出、逐字散开、整行上浮、缩小、逐字反向、化作尘埃、故障色差、故障切片、故障雪花。'],
  ['故障特效', '显示期偶尔抽动与常驻故障质感，按组件多选，默认关闭。'],
  ['音乐律动', '歌词随系统正在播放的声音起伏：出字瞬间的能量决定字的大小，整句随重拍脉冲。默认关闭。'],
  ['任务栏小组件', '封面、上一曲、播放 / 暂停、下一曲；不抢焦点、不进 Alt+Tab。'],
  ['舞台式设置', '窗口内常驻舞台画布实时渲染歌词，外观 / 动效 / 系统三段检查器，改什么就看到什么。'],
  ['多显示器与 DPI', '按显示器工作区和 DPI 放置歌词，拓扑变化后自动重建。'],
  ['全屏置顶', '无边框或窗口化全屏的视频、游戏之上歌词保持可见，全屏期间每秒重新压回置顶层。'],
  ['检查更新', '每天最多检查一次 GitHub Releases；发现新版通过系统通知提示。'],
  ['绿色便携', '单个自包含 exe，无需安装 .NET 运行时；配置与日志只写本机。'],
];

const HOW_STEPS = [
  ['读取播放状态', '每 500ms 通过 Windows SMTC 轮询一次，获取曲名、歌手与状态；播放进度由独立内存采样循环只读读取网易云进程内存（233ms / 1.5s / 2s 三档）。'],
  ['匹配歌曲', '用曲名与歌手在多个歌词来源中搜索，按标题、歌手、时长评分匹配，匹配结果缓存到本机。'],
  ['获取歌词', '按本地文件 → 网易云 → 酷狗 → LRCLIB 的顺序获取逐字或逐句歌词；逐字歌词通过一致性校验后才替换行级歌词；逐字条目缓存 30 天、行级 24 小时，本地文件不缓存。'],
  ['切分与定时', '中文按字、英文按词切分；有逐字时间用逐字时间，没有则按句时长均匀铺开。'],
  ['调度', '仲裁播放时钟：网易云会话优先采用内存时钟快照，无进度时冻结在最后已知位置；非网易云会话保留墙钟自由运行；漂移超过 1.5 秒时重新对齐。'],
  ['布局', '测量、换行（最多两行）、随机字号、随机 3D 姿态与落点，避让已显示的歌词。'],
  ['逐帧采样', '动画是时间的纯函数：入场、漂浮、抖动、退场、故障都由当前时间算出。'],
  ['合成上屏', '逐像素 3D 投影合成到 Win32 分层窗口，不经过 WPF 视觉树。'],
];

const PRIVACY = [
  ['不登录', '不要求登录，不保存账号 Cookie；除播放进度外不读取其他账号信息。'],
  ['只读读取进程内存', '播放进度与总时长以只读方式读取网易云客户端（64 位）进程内存：只取 AudioPlayer / Scheduler 数据，不写内存、不起远程线程、不注入 DLL。'],
  ['只访问公开接口', '歌词优先读取本机 local-lyrics 目录中的同名文件；其余通过匿名公开接口 music.163.com、kugou.com、lrclib.net 搜索与获取歌词。'],
  ['更新检查不上传', '检查更新时只访问 GitHub Releases API，不上传任何本机信息。'],
  ['数据留在本机', '不上传遥测、不收集使用数据；配置与日志只保存在本机 %APPDATA%\\FloatingLyrics\\。'],
];

const FAQ = [
  ['需要管理员权限或安装 .NET 吗？', '都不需要。发布产物是单个自包含 exe，.NET 运行时与全部依赖已内置。'],
  ['播放进度从哪里来？', '曲名、歌手与会话状态来自 Windows 系统媒体控制（SMTC）；播放进度与总时长以只读方式读取网易云客户端进程内存，不写内存、不注入、不接管播放控制。'],
  ['支持其他播放器吗？', '默认只跟随网易云音乐会话；可在设置中开启「跟随任意播放器」。任务栏小组件只跟随网易云音乐。'],
  ['为什么 exe 有 190 多 MB？', '单文件内含 .NET 运行时与全部依赖。发布版关闭单文件压缩，是因为实测开启压缩会多占约 55MB 私有内存。'],
  ['歌词不同步怎么办？', '默认按采样时刻自动同步歌词进度；如有偏差，可在设置里微调同步偏移（±5 秒）。'],
  ['全屏看视频或玩游戏时歌词会消失吗？', '无边框或窗口化全屏下歌词保持可见，并每秒重新压回置顶层。独占全屏（DirectX exclusive fullscreen）无法被普通窗口覆盖。'],
  ['我的配置存在哪里？', '配置保存在 %APPDATA%\\FloatingLyrics\\config.json，日志在同目录的 logs\\ 下，全部只留在本机。'],
  ['为什么有些歌没有逐字效果？', '部分歌曲的逐字歌词需要登录才能获取；匿名获取不到时，会按句时长均匀分配每个字的出现时间。'],
  ['首次启动失败，提示错误码 5？', '程序被以低完整性（Low Integrity）方式运行，无法创建 %TEMP%\\.net 解压目录。把 exe 放到普通目录运行，或将其加入安全软件信任区。'],
  ['任务栏小组件不显示？', '小组件只支持主显示器的水平任务栏；开始菜单或快速设置打开时会被系统层级遮挡，面板关闭后立即恢复。'],
];

const CHANGELOG = [
  ['2.3.1', '2026-12-06', '设置修复与体验调整：修复设置窗口最小化后无法从任务栏恢复；保存失败时明确提示原因；新增「检查更新」按钮与结果反馈；故障特效支持按组件多选；删除无效设置项。'],
  ['2.3.0', '2026-12-06', '性能与内存优化：播放时私有工作集平均从约 79MB 降至约 37.5MB（最大约 54MB），30 分钟长跑无增长；发布产物加入 SignPath.io 开源项目签名计划的代码签名。'],
  ['2.1.1', '2026-12-05', '发布产物改为真正的单文件：只有一个 FloatingLyrics.exe，.NET 运行时和全部依赖都已内置。'],
  ['2.1.0', '2026-12-05', '设置窗口重构为「舞台画布 + 检查器」：窗口内实时预览与桌面一致的歌词；顶栏新增歌曲胶囊与诊断浮层；新增自定义色板编辑器；改用 HandyControl，主题跟随系统。'],
  ['2.0.0', '2026-12-04', '新增音乐律动与故障特效：退场新增故障色差、故障切片、故障雪花，另加显示期故障抽动与常驻故障质感。'],
  ['1.4', '渲染层重写', '歌词不再走 WPF 视觉树，直接合成到 Win32 分层窗口；3D 透视歌词播放时内存约 80MB（1.3.x 约 300MB）。'],
];

test('the seven content sections exist with their headings', () => {
  const html = builtHtml();
  const headings = [
    ['features', '功能全景', '从一句歌词的弹出，到它离开屏幕，每一环都可调。'],
    ['how', '工作原理', '从播放状态到屏幕上的一个字，中间有八步。'],
    ['performance', '性能与内存', '歌词层是常驻后台的装饰，内存必须克制。'],
    ['start', '快速开始', '三步，歌词就出现在桌面上。'],
    ['privacy', '隐私', '无账号、无遥测，配置只留在本机。'],
    ['faq', '常见问题', null],
    ['changelog', '更新日志', '最近六个版本。'],
  ];
  for (const [id, title, lede] of headings) {
    const markup = section(id);
    assert.ok(hasSpanText(markup, title), `#${id} has no heading ${title}`);
    if (lede) {
      assert.ok(hasSpanText(markup, lede), `#${id} has no subtitle ${lede}`);
    }
  }
  assert.ok(html.includes('id="features"'), 'the features section id is missing');
});

test('#features lists all 18 features verbatim', () => {
  const markup = section('features');
  assert.equal(count(markup, /<article class="feature-card"/g), 18, 'expected 18 feature cards');
  for (const [title, description] of FEATURES) {
    assert.ok(hasSpanText(markup, title), `missing feature title: ${title}`);
    assert.ok(hasSpanText(markup, description), `missing feature text: ${description}`);
  }
});

test('#how lists the eight steps verbatim and exposes eight tabs', () => {
  const markup = section('how');
  assert.equal(count(markup, /<button[^>]*role="tab"/g), 8, 'expected 8 tab buttons');
  assert.equal(count(markup, /role="tabpanel"/g), 8, 'expected 8 tab panels');
  for (const [title, description] of HOW_STEPS) {
    assert.ok(hasSpanText(markup, title), `missing step title: ${title}`);
    assert.ok(hasSpanText(markup, description), `missing step text: ${description}`);
  }
});

test('#performance carries the memory figures and the trade-off verbatim', () => {
  const markup = section('performance');
  for (const text of [
    '37.5 MB',
    '播放时平均私有工作集（2.3.0 实测，最大约 54MB）',
    '3D 透视歌词播放时',
    '1.3.x 约 300MB',
    '1.4 约 80MB',
    '设置窗口关闭、正常播放时',
    '优化前 约 79MB',
    '2.3.0 平均约 37.5MB',
    '30 分钟长跑无增长',
    '不走 WPF 视觉树',
    '歌词直接合成到 Win32 分层窗口的 32bpp DIB，字形来自烘焙的像素缓存。',
    '帧调度按需运行',
    '共享 16ms 帧时钟（60 FPS 封顶），只在有活动动画时合成新帧；动画是时间的纯函数，输入相同则跳过合成。',
    '后台回收',
    '设置关闭、切歌、空闲时回收内存；检测到掉帧时自动退化为只做 GC。',
    '发布版关闭单文件压缩：exe 约 190MB。实测开启压缩会多占约 55MB 私有内存，这是有意的内存取舍。',
  ]) {
    assert.ok(hasSpanText(markup, text), `missing performance text: ${text}`);
  }
});

test('#start carries the three steps, the download card and the two lists verbatim', () => {
  const markup = section('start');
  for (const text of [
    '启动网易云音乐客户端并播放歌曲。',
    '运行 FloatingLyrics.exe，托盘会出现程序图标。',
    '歌词会自动出现在桌面上；在设置里调整字体、颜色、动效、3D 透视和布局。',
    'FloatingLyrics.exe · 193 MB · Windows 10 19041+ / Windows 11 · x64',
    '单文件，无需安装 .NET 运行时。首次启动会把原生运行时解压到 %TEMP%\\.net，之后复用。',
    '全部版本',
    '查看源码',
    'Windows 10 19041+ 或 Windows 11，x64。',
    '官方网易云音乐客户端（64 位，用于播放和提供 SMTC 会话）。',
    '从源码构建需要 .NET 10 SDK。',
    '全屏置顶仅支持无边框 / 窗口化全屏；独占全屏无法被普通窗口覆盖。',
    '任务栏小组件只支持主显示器的水平任务栏。',
    '部分歌曲的逐字歌词需要登录才能获取；匿名获取不到时按句时长均匀分配每个字的出现时间。',
    '歌词是桌面装饰层，不接管播放、暂停、切歌或进度拖动。',
    '仅支持 Windows。',
    '若程序被安全软件以低完整性运行，首次启动无法创建 %TEMP%\\.net 解压目录并退出；请把 exe 放在普通目录，或加入安全软件信任区。',
  ]) {
    assert.ok(hasSpanText(markup, text), `missing start text: ${text}`);
  }
  assert.ok(
    markup.includes(`<a class="btn btn-primary" href="${brand.download}"><span>下载 FloatingLyrics ${brand.version}</span></a>`),
    'the download button is missing or does not point at the release asset',
  );
});

test('#privacy states the five boundaries verbatim', () => {
  const markup = section('privacy');
  for (const [title, text] of PRIVACY) {
    assert.ok(hasSpanText(markup, title), `missing privacy title: ${title}`);
    assert.ok(hasSpanText(markup, text), `missing privacy text: ${text}`);
  }
});

test('#faq has ten details with the ten questions and answers verbatim', () => {
  const markup = section('faq');
  assert.equal(count(markup, /<details[\s>]/g), 10, 'expected 10 <details>');
  assert.equal(count(markup, /<summary[\s>]/g), 10, 'expected 10 <summary>');
  for (const [question, answer] of FAQ) {
    assert.ok(hasSpanText(markup, question), `missing question: ${question}`);
    assert.ok(hasSpanText(markup, answer), `missing answer: ${answer}`);
  }
});

test('#changelog lists the six releases verbatim', () => {
  const markup = section('changelog');
  assert.equal(count(markup, /<li class="changelog-item"/g), 6, 'expected 6 changelog entries');
  for (const [version, meta, text] of CHANGELOG) {
    assert.ok(hasSpanText(markup, version), `missing version: ${version}`);
    assert.ok(hasSpanText(markup, meta), `missing release meta: ${meta}`);
    assert.ok(hasSpanText(markup, text), `missing release note: ${text}`);
  }
  assert.ok(hasSpanText(markup, '在 GitHub 查看全部版本'), 'the releases link text is missing');
});

test('the four key numbers are on the page', () => {
  const html = builtHtml();
  for (const number of ['37.5 MB', '193 MB', '300MB', '79MB']) {
    assert.ok(html.includes(number), `missing key number: ${number}`);
  }
});

test('ui.js exposes the flow, faq and scroll-spy initialisers', () => {
  const source = readFileSync(join(root, 'src/js/ui.js'), 'utf8');
  for (const name of ['ui.initFlow =', 'ui.initFaq =', 'ui.initScrollSpy =']) {
    assert.ok(source.includes(name), `ui.js does not define ${name}`);
  }
});
