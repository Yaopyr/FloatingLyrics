# FloatingLyrics 桌面悬浮歌词 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 构建一个 Windows 桌面悬浮歌词程序：跟随官方网易云音乐客户端播放，把每句歌词整句随机落在屏幕内，并让字/词按时间动感弹出。

**Architecture:** .NET 10 + WPF。Core 项目承载可单测的纯逻辑（解析、切分、计时、调度、落点、匹配、配置、网易云 HTTP 客户端）；App 项目承载 SMTC 播放监听、透明穿透歌词窗、字形位图渲染与动画、托盘/热键/设置界面。每句歌词一个独立置顶小窗，按句随机落点。

**Tech Stack:** C# / .NET 10 LTS、WPF、WinForms NotifyIcon、Windows SMTC（CsWinRT）、System.Text.Json、QRCoder、DPAPI、xUnit。

**Spec:** `docs/superpowers/specs/2026-11-28-floating-lyrics-design.md`

## Global Constraints

- 目标平台：Windows 10 19041+ / Windows 11，x64；App 的目标框架必须是 `net10.0-windows10.0.19041.0`。
- Core 与 Core.Tests 的目标框架为 `net10.0`，Core 不得引用 WPF、WinForms 或 Windows 专属 API。
- 只允许新增这些第三方依赖：`QRCoder`、`System.Security.Cryptography.ProtectedData`、xUnit 测试套件。不得引入 UI 框架、日志框架、HTTP 封装框架。
- 默认值必须与 Spec §7 一致（字号 48、同屏 3 句、边距 48、间距 24、最大宽度 80%、全屏隐藏开、翻译关、偏移 0、热键 Ctrl+Alt+L/P/S）。
- 所有持久化文件位于 `%APPDATA%\FloatingLyrics\`：`config.json`、`auth.dat`、`lyrics\`、`logs\`。Cookie 只能用 DPAPI（CurrentUser）加密。
- 不得注入/自动化网易云客户端进程，不读客户端内存，不要求管理员权限，不上传遥测。
- UI 文案使用中文；代码标识符、注释、提交信息使用英文（提交信息遵循 Conventional Commits）。
- 每个任务结束时必须构建通过并提交；Core 任务必须先让测试失败再实现。
- 交付物为单个自包含 exe；发布命令见 Task 18。
- 每句歌词窗口必须鼠标穿透、不抢焦点、始终置顶、不进入 Alt+Tab。

## Review Focus

以下是 Spec 隐含、但最容易在真实桌面环境咬人的输入/失败模式；对应测试已分配到各任务：

1. **乱序/重复/极短间隔的歌词时间戳** → 负时长、句序错乱、满屏瞬间爆字。Owner: Task 3、Task 5。
2. **极小工作区/超大字体/边距大于屏幕** → 随机范围变成负数、窗口越界。Owner: Task 6、Task 12。
3. **SMTC 跳转、进度缺失、暂停后恢复** → 歌词重复补播或停在不该停的位置。Owner: Task 4、Task 5、Task 14。
4. **播放中拔掉显示器或改变缩放比例** → 已显示歌词停留在不存在的坐标上。Owner: Task 12。
5. **未登录、登录失效、断网、接口返回畸形 JSON** → 崩溃或旧歌词永久滞留。Owner: Task 8、Task 9、Task 14。

---

### Task 1: 解决方案骨架与构建环境

**Files:**
- Create: `Directory.Build.props`
- Create: `src/FloatingLyrics.Core/FloatingLyrics.Core.csproj`
- Create: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`
- Create: `src/FloatingLyrics.App/app.manifest`
- Create: `tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj`
- Create: `tools/FloatingLyrics.Probe/FloatingLyrics.Probe.csproj`
- Create: `FloatingLyrics.sln`

**Interfaces:**
- Consumes: 无
- Produces: 可 `dotnet build` / `dotnet test` 的解决方案；后续所有任务的落点。

- [ ] **Step 1: 确认并安装 .NET 10 SDK**

Run:
```powershell
dotnet --list-sdks
```
Expected: 出现 `10.x`。若命令不存在或没有 10.x：
```powershell
winget install --id Microsoft.DotNet.SDK.10 -e --accept-source-agreements --accept-package-agreements
```
若 winget 不可用：
```powershell
Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile "$env:TEMP\dotnet-install.ps1"
& "$env:TEMP\dotnet-install.ps1" -Channel 10.0
```
安装后重新打开终端确认 `dotnet --list-sdks`。

- [ ] **Step 2: 生成项目**

Run（在仓库根目录）：
```powershell
dotnet new sln -n FloatingLyrics
dotnet new classlib -n FloatingLyrics.Core -o src/FloatingLyrics.Core -f net10.0
dotnet new wpf -n FloatingLyrics.App -o src/FloatingLyrics.App -f net10.0-windows
dotnet new xunit -n FloatingLyrics.Core.Tests -o tests/FloatingLyrics.Core.Tests -f net10.0
dotnet new console -n FloatingLyrics.Probe -o tools/FloatingLyrics.Probe -f net10.0
dotnet sln add src/FloatingLyrics.Core src/FloatingLyrics.App tests/FloatingLyrics.Core.Tests tools/FloatingLyrics.Probe
```
若 WPF 模板不接受 `-f net10.0-windows`，去掉 `-f` 生成后按 Step 3 修改 csproj。

- [ ] **Step 3: 固定项目配置**

创建 `Directory.Build.props`：
```xml
<Project>
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>
</Project>
```

修改 `src/FloatingLyrics.App/FloatingLyrics.App.csproj`：
```xml
<PropertyGroup>
  <OutputType>WinExe</OutputType>
  <TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>
  <UseWPF>true</UseWPF>
  <UseWindowsForms>true</UseWindowsForms>
  <PlatformTarget>x64</PlatformTarget>
  <ApplicationManifest>app.manifest</ApplicationManifest>
  <AssemblyName>FloatingLyrics</AssemblyName>
  <RootNamespace>FloatingLyrics.App</RootNamespace>
</PropertyGroup>
```

修改 `tools/FloatingLyrics.Probe/FloatingLyrics.Probe.csproj` 的目标框架为 `net10.0-windows10.0.19041.0`，并保留对 Core、App 的引用。

创建 `src/FloatingLyrics.App/app.manifest`：
```xml
<?xml version="1.0" encoding="utf-8"?>
<assembly manifestVersion="1.0" xmlns="urn:schemas-microsoft-com:asm.v1">
  <assemblyIdentity version="1.0.0.0" name="FloatingLyrics.App"/>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
</assembly>
```

删除模板生成的 `src/FloatingLyrics.Core/Class1.cs`、`tests/FloatingLyrics.Core.Tests/UnitTest1.cs`。暂时保留 WPF 模板的 `App.xaml` 与 `MainWindow.xaml`，Task 11 起替换。

在完成上述 TFM 修改后添加项目引用（避免 net10.0 与 net10.0-windows 不兼容导致失败）：
```powershell
dotnet add tests/FloatingLyrics.Core.Tests reference src/FloatingLyrics.Core
dotnet add tools/FloatingLyrics.Probe reference src/FloatingLyrics.Core src/FloatingLyrics.App
```

- [ ] **Step 4: 验证构建**

Run:
```powershell
dotnet build FloatingLyrics.sln -c Debug
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug
```
Expected: build 成功；test 退出码 0（0 个测试也允许）。

- [ ] **Step 5: 提交**

```powershell
git add Directory.Build.props FloatingLyrics.sln src tests tools
git commit -m "chore: scaffold .NET 10 WPF solution"
```

---

### Task 2: LRC 与 YRC 解析

**Files:**
- Create: `src/FloatingLyrics.Core/Lyrics/LyricModels.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/LrcParser.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/YrcParser.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/LrcParserTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/YrcParserTests.cs`

**Interfaces:**
- Consumes: 无
- Produces:
  - `sealed record TimedText(TimeSpan Time, string Text)`
  - `sealed record YrcUnit(string Text, TimeSpan AppearAt)`
  - `sealed record YrcLine(TimeSpan Start, TimeSpan End, string Text, IReadOnlyList<YrcUnit> Units)`
  - `static IReadOnlyList<TimedText> LrcParser.Parse(string? content)`
  - `static IReadOnlyList<YrcLine>? YrcParser.TryParse(string? content)`

- [ ] **Step 1: 写失败测试**

`LrcParserTests.cs` 关键用例：
```csharp
[Fact]
public void Parse_ExpandsMultipleTimestamps_AndSorts()
{
    var lines = LrcParser.Parse("[00:03.00]世界\n[00:01.50][00:05.25]你好\n[ar:某人]\n[]");
    Assert.Equal(3, lines.Count);
    Assert.Equal(TimeSpan.FromMilliseconds(1500), lines[0].Time);
    Assert.Equal("你好", lines[0].Text);
    Assert.Equal(TimeSpan.FromMilliseconds(5250), lines[2].Time);
}

[Fact]
public void Parse_SupportsMillisecondPrecision()
{
    var line = Assert.Single(LrcParser.Parse("[01:02.345]abc"));
    Assert.Equal(TimeSpan.FromMilliseconds(62345), line.Time);
}
```
另加测试名：`Parse_IgnoresMetadataAndEmptyText`、`Parse_DoesNotThrowOnMalformedInput`、`Parse_HandlesEmptyInput`。

`YrcParserTests.cs` 关键用例：
```csharp
[Fact]
public void TryParse_ReadsTextFormat_WithPerUnitTimes()
{
    var lines = YrcParser.TryParse("[1000,2000](1000,300,0)你(1300,400,0)好");
    var line = Assert.Single(lines!);
    Assert.Equal(TimeSpan.FromMilliseconds(1000), line.Start);
    Assert.Equal(TimeSpan.FromMilliseconds(2000), line.End - line.Start);
    Assert.Equal(new[] { "你", "好" }, line.Units.Select(u => u.Text));
    Assert.Equal(1300, line.Units[1].AppearAt.TotalMilliseconds);
}

[Fact]
public void TryParse_ReadsJsonLines_WithoutUnitTimes()
{
    var json = "{\"t\":0,\"c\":[{\"tx\":\"作词: \"},{\"tx\":\"张三\"}]}\n{\"t\":1000,\"c\":[{\"tx\":\"你好\"}]}";
    var lines = YrcParser.TryParse(json);
    Assert.Equal(2, lines!.Count);
    Assert.Equal("作词: 张三", lines[0].Text);
    Assert.Empty(lines[0].Units);
}

[Fact]
public void TryParse_ReturnsNull_OnInvalidJson()
{
    Assert.Null(YrcParser.TryParse("{not json"));
}
```
另加：`TryParse_ReturnsEmptyForBlank`、`TryParse_JsonLines_EndUsesNextStart`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~LrcParserTests|FullyQualifiedName~YrcParserTests" -v minimal
```
Expected: 编译失败，提示类型/方法不存在。

- [ ] **Step 3: 实现模型与解析器**

`LrcParser` 规则：时间戳 `\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]`；小数 1 位=100ms、2 位=10ms、3 位=1ms；一行多时间戳展开；忽略 `[ar:]` 等元数据；文本 trim 后为空则跳过；结果按时间升序稳定排序。

`YrcParser` 规则：
- 先尝试文本格式：行 `[lineStart,lineDur](sylStart,sylDur,0)text...`；单元时间取绝对毫秒 `sylStart`；`End = Start + lineDur`；文本中无时间戳的前缀归入 `Start`。
- 若首字符是 `{`：按换行拆成多个 JSON 对象，读 `t`（毫秒）与 `c[].tx` 拼接为行文本；`Units` 留空，`End` 取下一行 `t`，最后一行 `Start + 4s`。
- 空/空白返回空列表；格式损坏返回 `null`。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Lyrics tests/FloatingLyrics.Core.Tests/Lyrics
git commit -m "feat(core): parse lrc and yrc lyrics"
```

---

### Task 3: 切分、均匀时轴与歌词文档构建

**Files:**
- Create: `src/FloatingLyrics.Core/Lyrics/LyricUnitSplitter.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/UnitTiming.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/LyricDocumentBuilder.cs`
- Modify: `src/FloatingLyrics.Core/Lyrics/LyricModels.cs`（新增 `LyricUnit`、`LyricLine`、`LyricDocument`、`LyricUnitDraft`）
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/LyricUnitSplitterTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/UnitTimingTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/LyricDocumentBuilderTests.cs`

**Interfaces:**
- Consumes: `LrcParser.Parse`、`YrcParser.TryParse`
- Produces:
  - `sealed record LyricUnitDraft(string Text, bool SpaceBefore)`
  - `sealed record LyricUnit(string Text, TimeSpan AppearAt, bool SpaceBefore)`
  - `sealed record LyricLine(TimeSpan Start, TimeSpan End, string Text, string? Translation, IReadOnlyList<LyricUnit> Units)`
  - `sealed record LyricDocument(IReadOnlyList<LyricLine> Lines)`
  - `static IReadOnlyList<LyricUnitDraft> LyricUnitSplitter.Split(string text)`
  - `static IReadOnlyList<LyricUnit> UnitTiming.Distribute(TimeSpan start, TimeSpan end, IReadOnlyList<LyricUnitDraft> units)`
  - `sealed class LyricDocumentBuilder { LyricDocument Build(string? lrc, string? translationLrc, string? yrc); }`

- [ ] **Step 1: 写失败测试**

关键用例：
```csharp
[Fact]
public void Split_CjkPerChar_AttachesPunctuation_AndMarksSpaces()
{
    var units = LyricUnitSplitter.Split("你好，world!");
    Assert.Equal(new[] { "你", "好，", "world!" }, units.Select(u => u.Text));
    Assert.Equal(new[] { false, false, true }, units.Select(u => u.SpaceBefore));
}

[Fact]
public void Distribute_Evenly_AndNeverExceedsLineEnd()
{
    var units = LyricUnitSplitter.Split("一二三四");
    var timed = UnitTiming.Distribute(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), units);
    Assert.Equal(500, (timed[1].AppearAt - timed[0].AppearAt).TotalMilliseconds);
    Assert.True(timed[^1].AppearAt < TimeSpan.FromSeconds(3));
}

[Fact]
public void Distribute_DenseLine_CompressesToStayBeforeEnd()
{
    var units = LyricUnitSplitter.Split(new string('字', 30));
    var timed = UnitTiming.Distribute(TimeSpan.Zero, TimeSpan.FromSeconds(1), units);
    Assert.True(timed[^1].AppearAt < TimeSpan.FromSeconds(1));
}

[Fact]
public void Build_MergesTranslation_AndComputesEnds()
{
    var doc = new LyricDocumentBuilder().Build(
        "[00:01.00]你好世界\n[00:03.00]第二句",
        "[00:01.00]Hello world",
        null);
    Assert.Equal(2, doc.Lines.Count);
    Assert.Equal("Hello world", doc.Lines[0].Translation);
    Assert.Equal(2000, (doc.Lines[0].End - doc.Lines[0].Start).TotalMilliseconds);
    Assert.Equal(4, doc.Lines[0].Units.Count);
    Assert.Equal(4000, (doc.Lines[1].End - doc.Lines[1].Start).TotalMilliseconds);
}

[Fact]
public void Build_SortsOutOfOrderLines_AndKeepsPositiveDuration()
{
    var doc = new LyricDocumentBuilder().Build("[00:05.00]B\n[00:01.00]A", null, null);
    Assert.Equal("A", doc.Lines[0].Text);
    Assert.True(doc.Lines[0].End > doc.Lines[0].Start);
}
```
另加：`Build_PrefersYrcUnitTimes`（YRC 单元时间原样保留）、`Build_YrcJsonWithoutUnits_FallsBackToUniform`、`Build_EmptyInputs_ReturnsEmptyDocument`、`Build_IgnoresTranslationOnlyLines`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~LyricUnitSplitterTests|FullyQualifiedName~UnitTimingTests|FullyQualifiedName~LyricDocumentBuilderTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- Splitter：按字素簇遍历；空白只设置 `SpaceBefore`；中文/日文/韩文逐字；拉丁字母/数字/撇号/连字符累积为单词；标点并入前一个单元（行首标点独立）；emoji/符号独立成单元。
- Timing：`interval = clamp(duration / count, 80ms, 500ms)`；若 `(count-1)*interval` 超过 `end - 50ms`，按 `(end-start-50ms)/(count-1)` 压缩（允许低于 80ms）；单元 0 在 `start`。
- Builder：优先 YRC；YRC 无单元时用 Splitter+Timing；否则 LRC。翻译按最近时间（≤1s）合并。行 `End` 取下一行 `Start`；若下一行不晚于当前行，则 `Start + 1s`；最后一行 `Start + 4s`。过滤空文本；按开始时间稳定排序。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Lyrics tests/FloatingLyrics.Core.Tests/Lyrics
git commit -m "feat(core): split lyric units and build timed documents"
```

---

### Task 4: 播放时钟与歌曲匹配

**Files:**
- Create: `src/FloatingLyrics.Core/Playback/PlaybackSnapshot.cs`
- Create: `src/FloatingLyrics.Core/Playback/PlaybackClock.cs`
- Create: `src/FloatingLyrics.Core/Matching/SongModels.cs`
- Create: `src/FloatingLyrics.Core/Matching/SongMatcher.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Playback/PlaybackClockTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Matching/SongMatcherTests.cs`

**Interfaces:**
- Consumes: 无
- Produces:
  - `sealed record PlaybackSnapshot(TimeSpan Position, TimeSpan Duration, bool IsPlaying, DateTimeOffset SampledAt)`
  - `sealed class PlaybackClock { void TrackSong(TimeSpan duration); bool Update(PlaybackSnapshot snapshot, DateTimeOffset now); TimeSpan GetPosition(DateTimeOffset now); void Reset(); bool IsPlaying { get; } }`
  - `sealed record NowPlayingSong(string Title, string Artist, TimeSpan Duration)`
  - `sealed record SongCandidate(long Id, string Title, string Artist, TimeSpan Duration)`
  - `static SongCandidate? SongMatcher.Match(NowPlayingSong now, IEnumerable<SongCandidate> candidates)`

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void Clock_AdvancesWithWallTime_WhilePlaying()
{
    var clock = new PlaybackClock();
    clock.TrackSong(TimeSpan.FromMinutes(4));
    var t0 = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    clock.Update(new PlaybackSnapshot(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(4), true, t0), t0);
    Assert.Equal(TimeSpan.FromSeconds(12), clock.GetPosition(t0.AddSeconds(2)));
}

[Fact]
public void Clock_PauseFreezes_ResumeContinues()
{
    var clock = new PlaybackClock();
    var t0 = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    clock.TrackSong(TimeSpan.FromMinutes(4));
    clock.Update(new PlaybackSnapshot(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(4), true, t0), t0);
    clock.Update(new PlaybackSnapshot(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(4), false, t0.AddSeconds(2)), t0.AddSeconds(2));
    Assert.Equal(TimeSpan.FromSeconds(10), clock.GetPosition(t0.AddSeconds(20)));
}

[Fact]
public void Clock_DetectsLargeJump_AsSeek()
{
    var clock = new PlaybackClock();
    var t0 = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
    clock.TrackSong(TimeSpan.FromMinutes(4));
    clock.Update(new PlaybackSnapshot(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(4), true, t0), t0);
    Assert.True(clock.Update(new PlaybackSnapshot(TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(4), true, t0.AddSeconds(2)), t0.AddSeconds(2)));
}
```
另加：`Clock_MissingDuration_StillAdvances`、`Clock_ClampsToDuration`、`Clock_Reset_ClearsState`。
Matcher：
```csharp
[Fact]
public void Match_PrefersSameArtistAndDuration_OverWrongLiveVersion()
{
    var now = new NowPlayingSong("起风了 (Live)", "买辣椒也用券", TimeSpan.FromSeconds(325));
    var candidates = new[]
    {
        new SongCandidate(1, "起风了 (Live)", "买辣椒也用券", TimeSpan.FromSeconds(365)),
        new SongCandidate(2, "起风了", "买辣椒也用券", TimeSpan.FromSeconds(325)),
        new SongCandidate(3, "起风了", "其他歌手", TimeSpan.FromSeconds(325)),
    };
    Assert.Equal(2, SongMatcher.Match(now, candidates)!.Id);
}
```
另加：`Match_ReturnsNullWhenNothingClose`、`Match_WithoutDuration_UsesTitleAndArtist`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~PlaybackClockTests|FullyQualifiedName~SongMatcherTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- Clock：保存锚点（position/time）；播放中按墙钟外推；与 SMTC 偏差 >800ms 校正；|快照位置 - 预测| >1.5s 且快照位置 >0 视为 seek 并返回 true；暂停冻结；Duration>0 时夹紧到 [0, Duration]；Duration=0 时只夹紧下界，继续按墙钟走。
- Matcher：标题归一化（小写、去空白、去 `()（）[]【】` 内容）后完全相等 60 分/包含 35 分；歌手互相包含 25 分；时长差 ≤2s 30 分、≤5s 15 分、≤10s 5 分；`now.Duration == 0` 时不参与时长打分；总分 ≥55 取最高，平手优先时长更近。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Playback src/FloatingLyrics.Core/Matching tests/FloatingLyrics.Core.Tests/Playback tests/FloatingLyrics.Core.Tests/Matching
git commit -m "feat(core): add playback clock and song matcher"
```

---

### Task 5: 歌词调度器

**Files:**
- Create: `src/FloatingLyrics.Core/Lyrics/SchedulerEvents.cs`
- Create: `src/FloatingLyrics.Core/Lyrics/LyricScheduler.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Lyrics/LyricSchedulerTests.cs`

**Interfaces:**
- Consumes: `LyricDocument`、`LyricLine`、`LyricUnit`
- Produces:
  - `enum LyricEventKind { Reset, LineShown, UnitShown, LineHidden }`
  - `sealed record LyricEvent(LyricEventKind Kind, int LineIndex, int UnitIndex, bool Animate)`
  - `sealed class LyricScheduler { void Load(LyricDocument document, int maxVisibleLines); IReadOnlyList<LyricEvent> Tick(TimeSpan position); IReadOnlyList<LyricEvent> Seek(TimeSpan position); IReadOnlyList<LyricEvent> Clear(); IReadOnlyList<int> VisibleLineIndices { get; } }`

- [ ] **Step 1: 写失败测试**

构造两行、每行两个字的文档；关键断言：
```csharp
var scheduler = new LyricScheduler();
scheduler.Load(doc, maxVisibleLines: 2);
Assert.Empty(scheduler.Tick(TimeSpan.FromSeconds(0.9)));

var events = scheduler.Tick(TimeSpan.FromSeconds(1.2));
Assert.Contains(events, e => e.Kind == LyricEventKind.LineShown && e.LineIndex == 0);
Assert.Contains(events, e => e.Kind == LyricEventKind.UnitShown && e.LineIndex == 0 && e.UnitIndex == 0);
Assert.DoesNotContain(events, e => e.Kind == LyricEventKind.UnitShown && e.UnitIndex == 1);
Assert.Empty(scheduler.Tick(TimeSpan.FromSeconds(1.2))); // 不重复
```
另加：
- `Tick_ShowsSecondLine_AndEvictsOldest`（三行、max=2，断言 `LineHidden(0)` 出现在 `LineShown(2)` 之前）。
- `Seek_Backward_ResetsAndReplaysCurrentLineWithoutAnimation`（断言 `Reset`、`LineShown(?, false)`、已过单元 `UnitShown(..., false)`）。
- `Seek_BeforeFirstLine_OnlyResets`。
- `Load_FarAhead_ShowsOnlyCurrentLine`（Tick 到第 2 行中段，不应补发第 1 行）。
- `Clear_EmitsResetOnce`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~LyricSchedulerTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- `Tick`：二分找到 `Start <= position` 的最后一行；若它不在可见集合，发 `LineShown(index, true)` 并加入；超过 `maxVisibleLines` 时从最旧开始发 `LineHidden`；对每个可见行按顺序补齐 `AppearAt <= position` 且未发过的单元 `UnitShown(index, unit, true)`。
- `Seek`：清空可见集合，发 `Reset`；找到当前行后发 `LineShown(index, false)`，并对全部已过单元发 `UnitShown(..., false)`；不补历史行。
- `Clear`：清空并发一次 `Reset`。
- 重复 Tick 同一位置不得重复发事件。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Lyrics tests/FloatingLyrics.Core.Tests/Lyrics/LyricSchedulerTests.cs
git commit -m "feat(core): schedule lyric lines and unit events"
```

---

### Task 6: 落点计算与全屏判定

**Files:**
- Create: `src/FloatingLyrics.Core/Placement/PixelRect.cs`
- Create: `src/FloatingLyrics.Core/Placement/PlacementOptions.cs`
- Create: `src/FloatingLyrics.Core/Placement/PlacementEngine.cs`
- Create: `src/FloatingLyrics.Core/Windows/WindowInfo.cs`
- Create: `src/FloatingLyrics.Core/Windows/FullscreenDetector.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Placement/PlacementEngineTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Windows/FullscreenDetectorTests.cs`

**Interfaces:**
- Consumes: 无
- Produces:
  - `readonly record struct PixelRect(double X, double Y, double Width, double Height)`，含 `Right`、`Bottom`、`Inflate(double)`、`IntersectsWith(PixelRect)`、`IntersectionArea(PixelRect)`。
  - `sealed record PlacementOptions(double Margin, double Gap, int Attempts = 60)`。
  - `static PixelRect PlacementEngine.Place(double width, double height, IReadOnlyList<PixelRect> workAreas, IReadOnlyList<PixelRect> occupied, PlacementOptions options, Random random)`。
  - `readonly record struct WindowInfo(PixelRect Bounds, bool IsZoomed, bool IsShellWindow, bool IsCloaked, bool IsOwnWindow)`。
  - `static bool FullscreenDetector.IsFullscreen(WindowInfo foreground, PixelRect monitorBounds)`。

- [ ] **Step 1: 写失败测试**

落点关键用例：
```csharp
[Fact]
public void Place_StaysInsideWorkArea_AndAvoidsOccupied()
{
    var area = new PixelRect(0, 0, 1920, 1040);
    var occupied = new[] { new PixelRect(400, 300, 500, 120) };
    var options = new PlacementOptions(Margin: 48, Gap: 24);
    var random = new Random(1234);
    for (var i = 0; i < 200; i++)
    {
        var rect = PlacementEngine.Place(300, 80, new[] { area }, occupied, options, random);
        Assert.InRange(rect.X, 48, 1920 - 48 - 300);
        Assert.InRange(rect.Y, 48, 1040 - 48 - 80);
        Assert.False(rect.Inflate(24).IntersectsWith(occupied[0]));
    }
}

[Fact]
public void Place_OversizedLine_ClampsToAvailableWidth()
{
    var area = new PixelRect(0, 0, 800, 600);
    var rect = PlacementEngine.Place(5000, 80, new[] { area }, Array.Empty<PixelRect>(), new PlacementOptions(20, 10), new Random(1));
    Assert.True(rect.Width <= 760);
    Assert.True(rect.Right <= 800);
}
```
另加：`Place_ThrowsOnNoWorkAreas`、`Place_MarginLargerThanScreen_StillInBounds`、`Place_MultiMonitor_ReturnsRectInsideOneArea`、`Place_WhenAllCandidatesOverlap_ReturnsInBoundsBestEffort`。
全屏：
```csharp
[Theory]
[InlineData(false, false, false, false, 1920, 1080, true)]  // 无边框全屏
[InlineData(true,  false, false, false, 1920, 1040, false)] // 普通最大化
[InlineData(false, false, false, false, 1900, 1080, false)] // 未盖满
[InlineData(false, true,  false, false, 1920, 1080, false)] // shell
[InlineData(false, false, true,  false, 1920, 1080, false)] // cloaked
[InlineData(false, false, false, true,  1920, 1080, false)] // 自己的窗口
public void IsFullscreen_RequiresBorderlessFullCoverage(...)
```
（参数顺序：IsZoomed、IsShell、IsCloaked、IsOwn、宽、高、期望。）

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~PlacementEngineTests|FullyQualifiedName~FullscreenDetectorTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- 落点：无工作区抛 `ArgumentException`；先把宽高夹到 `area - 2*margin`（margin 过大时 margin 视为 0）；随机选一个工作区与候选点；`occupied` 外扩 `Gap` 做碰撞；最多 `Attempts` 次；全失败时再生成 20 个候选取重叠面积最小者；最终始终夹紧在工作区内。
- 全屏：覆盖率 = 窗口与显示器边界交集面积 / 显示器面积；要求 ≥0.99，且 `IsZoomed == false`、非 shell、非 cloaked、非本程序窗口。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Placement src/FloatingLyrics.Core/Windows tests/FloatingLyrics.Core.Tests/Placement tests/FloatingLyrics.Core.Tests/Windows
git commit -m "feat(core): random placement and fullscreen detection"
```

---

### Task 7: 配置模型、校验与配置存储

**Files:**
- Create: `src/FloatingLyrics.Core/Config/AppConfig.cs`
- Create: `src/FloatingLyrics.Core/Config/ConfigStore.cs`
- Create: `src/FloatingLyrics.App/Configuration/ConfigService.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/AppConfigTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Config/ConfigStoreTests.cs`

**Interfaces:**
- Consumes: 无
- Produces:
  - `AppConfig` 及嵌套 `AppearanceConfig`、`AnimationConfig`、`LayoutConfig`、`LyricConfig`、`SystemConfig`（属性名与 Spec §7 对应，默认值一致）。
  - `AppConfig.CreateDefault()`、`AppConfig.Normalize()`、`AppConfig.Clone()`。
  - `sealed class ConfigStore { ConfigStore(string path); string Path { get; } AppConfig Load(); void Save(AppConfig config); }`
  - `sealed class ConfigService : IDisposable { ConfigService(ConfigStore store); AppConfig Current { get; } event Action<AppConfig>? Changed; void Update(Action<AppConfig> mutate); void ReloadFromDisk(); void SaveNow(); }`
  - 配置 JSON 使用 camelCase、缩进、字符串枚举（颜色值保持 `#RRGGBB` 字符串）。

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void Defaults_MatchSpec()
{
    var c = AppConfig.CreateDefault();
    Assert.Equal(48, c.Appearance.FontSize);
    Assert.Equal(3, c.Layout.MaxVisibleLines);
    Assert.Equal(48, c.Layout.Margin);
    Assert.Equal(24, c.Layout.Gap);
    Assert.Equal(0.8, c.Layout.MaxWidthRatio);
    Assert.True(c.System.HideOnFullscreen);
    Assert.False(c.Lyrics.ShowTranslation);
    Assert.Equal("Ctrl+Alt+L", c.System.ToggleHotkey);
}

[Fact]
public void Normalize_ClampsOutOfRangeValues()
{
    var c = AppConfig.CreateDefault();
    c.Appearance.FontSize = 999;
    c.Appearance.Opacity = 0;
    c.Layout.MaxVisibleLines = 99;
    c.Lyrics.SyncOffsetSeconds = -99;
    c.Animation.SpeedMultiplier = 99;
    c.Normalize();
    Assert.Equal(160, c.Appearance.FontSize);
    Assert.Equal(0.2, c.Appearance.Opacity);
    Assert.Equal(5, c.Layout.MaxVisibleLines);
    Assert.Equal(-5, c.Lyrics.SyncOffsetSeconds);
    Assert.Equal(2.0, c.Animation.SpeedMultiplier);
}

[Fact]
public void Store_RoundTrips_AndBacksUpCorruptFile()
{
    var dir = Directory.CreateTempSubdirectory("fl-config-");
    var path = Path.Combine(dir.FullName, "config.json");
    var store = new ConfigStore(path);
    var c = AppConfig.CreateDefault();
    c.Appearance.FontSize = 72;
    store.Save(c);
    Assert.Equal(72, store.Load().Appearance.FontSize);

    File.WriteAllText(path, "{ broken");
    var loaded = store.Load();
    Assert.Equal(48, loaded.Appearance.FontSize);
    Assert.Single(Directory.GetFiles(dir.FullName, "config.bad-*.json"));
}
```
另加：`Clone_IsDeepCopy`、`Normalize_FixesEmptyFontFamily`、`Store_AtomicSave_DoesNotLeaveTempFile`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~AppConfigTests|FullyQualifiedName~ConfigStoreTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- 默认值严格按 Spec §7；`Normalize()` 夹紧所有区间并回填空字符串/空列表。
- `ConfigStore.Load()`：文件缺失返回默认；JSON 损坏时重命名为 `config.bad-{yyyyMMddHHmmss}.json` 后返回默认；`Save()` 先写 `config.json.tmp` 再原子替换。
- `ConfigService`：构造时 `Load()`；`Update` 修改 `Current`、300ms 防抖保存、触发 `Changed`；`FileSystemWatcher` 监听文件，外部修改 300ms 防抖后重载并触发 `Changed`；忽略自己保存后 1s 内的事件；所有事件回调通过 `Application.Current.Dispatcher` 派发。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Config src/FloatingLyrics.App/Configuration tests/FloatingLyrics.Core.Tests/Config
git commit -m "feat: add app config, validation and config store"
```

---

### Task 8: 网易云 weapi 加密与扫码登录

**Files:**
- Create: `src/FloatingLyrics.Core/Netease/QrModels.cs`
- Create: `src/FloatingLyrics.Core/Netease/ICredentialStore.cs`
- Create: `src/FloatingLyrics.Core/Netease/WeApiCrypto.cs`
- Create: `src/FloatingLyrics.Core/Netease/NeteaseClient.cs`
- Create: `src/FloatingLyrics.App/AppPaths.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/AppLog.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/DpapiCredentialStore.cs`
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（添加 `System.Security.Cryptography.ProtectedData`）
- Test: `tests/FloatingLyrics.Core.Tests/Netease/TestHelpers.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Netease/WeApiCryptoTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Netease/NeteaseLoginTests.cs`

**Interfaces:**
- Consumes: `AppConfig`（无直接依赖）
- Produces:
  - `sealed record QrLoginSession(string Key, string QrContent)`
  - `enum QrLoginState { Waiting, Scanned, Confirmed, Expired, Failed }`
  - `sealed record QrLoginStatus(QrLoginState State, string? Message = null)`
  - `interface ICredentialStore { IReadOnlyDictionary<string,string>? Load(); void Save(IReadOnlyDictionary<string,string> cookies); void Clear(); }`
  - `static (string Params, string EncSecKey) WeApiCrypto.Encrypt(string jsonPayload, string? secretKey = null)`
  - `sealed class NeteaseClient : IDisposable`，本任务实现：`NeteaseClient(ICredentialStore store, HttpMessageHandler? handler = null, TimeSpan? retryDelay = null)`、`bool IsLoggedIn`、`Task<QrLoginSession?> CreateQrLoginAsync(CancellationToken)`、`Task<QrLoginStatus> PollQrLoginAsync(QrLoginSession, CancellationToken)`、`Task LogoutAsync()`。

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public void Encrypt_ReturnsBase64Params_And256HexSecKey()
{
    var (p, k) = WeApiCrypto.Encrypt("{\"type\":1}", secretKey: "0123456789abcdef");
    Assert.True(Convert.TryFromBase64String(p, new byte[p.Length], out _));
    Assert.Equal(256, k.Length);
    Assert.Matches("^[0-9a-f]{256}$", k);
}

[Fact]
public async Task QrLogin_Maps801ToWaiting_And803PersistsCookies()
{
    var store = new MemoryCredentialStore();
    var handler = new StubHandler(
        """{"code":801,"message":"等待扫码"}""",
        """{"code":803,"cookie":"MUSIC_U=abc; __csrf=def; Max-Age=1296000"}""");
    using var client = new NeteaseClient(store, handler, TimeSpan.Zero);
    var session = await client.CreateQrLoginAsync(default); // CreateQrLogin needs its own stub response
    ...
}
```
（`StubHandler` 按顺序返回响应；`CreateQrLoginAsync` 需要 `{"unikey":"KEY","code":200}` 响应。断言 `PollQrLoginAsync` 第一次 `Waiting`、第二次 `Confirmed`，且 `store.Load()["MUSIC_U"] == "abc"`。）
另加：`QrLogin_Maps800ToExpired`、`QrLogin_NetworkError_ReturnsFailed`、`CreateQrLogin_PostsToUnikeyEndpoint`（用 handler 捕获路径）、`Logout_ClearsCookies`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~WeApiCryptoTests|FullyQualifiedName~NeteaseLoginTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- `WeApiCrypto`：AES-128-CBC/PKCS7，预设 key `0CoJUm6Qyw8W8jud`（以 NeteaseCloudMusicApi crypto.js 的 `presetKey` 为准）、iv `0102030405060708`；两次 AES；RSA 使用该项目的固定 modulus/exponent（注明 MIT 来源与链接），结果转 256 位小写 hex。
- `AppPaths`：`Root = %APPDATA%\FloatingLyrics`，并提供 `ConfigFile`、`AuthFile`、`LyricsDirectory`、`LogsDirectory`、`EnsureCreated()`。
- `AppLog`：线程安全追加到 `%APPDATA%\FloatingLyrics\logs\app-{yyyyMMdd}.log`，启动时清理 7 天前日志；供后续任务复用。
- 测试辅助类 `StubHandler`（按队列返回 `HttpResponseMessage`，记录请求）与 `MemoryCredentialStore` 放在 `TestHelpers.cs`。
- `NeteaseClient`：
  - BaseUrl `https://music.163.com`；真实 handler 使用 `HttpClientHandler` + `CookieContainer`；启动时从 `ICredentialStore` 灌入 Cookie。
  - `CreateQrLoginAsync` POST `/weapi/login/qrcode/unikey`，body weapi 加密 `{"type":1}`，解析 `unikey`；`QrContent = $"https://music.163.com/login?codekey={key}"`。
  - `PollQrLoginAsync` POST `/weapi/login/qrcode/client/login`，body `{"key":...,"type":1}`；`800 → Expired`、`801 → Waiting`、`802 → Scanned`、`803 → Confirmed` 并保存 Cookie（解析响应 `cookie` 字符串中的 `name=value`），其他 → `Failed`；网络异常 → `Failed`。
  - 请求失败最多重试 3 次，重试间隔用构造参数（测试传 `TimeSpan.Zero`）。
- `DpapiCredentialStore`：JSON 字典 → UTF8 → `ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` 写 `auth.dat`；读取失败返回 null；路径用 `%APPDATA%\FloatingLyrics\auth.dat`。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Netease src/FloatingLyrics.App/AppPaths.cs src/FloatingLyrics.App/Infrastructure/DpapiCredentialStore.cs src/FloatingLyrics.App/Infrastructure/AppLog.cs src/FloatingLyrics.App/FloatingLyrics.App.csproj tests/FloatingLyrics.Core.Tests/Netease
git commit -m "feat(netease): qr login with weapi encryption and dpapi cookie storage"
```

---

### Task 9: 歌曲搜索、歌词拉取与磁盘缓存

**Files:**
- Create: `src/FloatingLyrics.Core/Netease/LyricPayload.cs`
- Create: `src/FloatingLyrics.Core/Netease/LyricCacheStore.cs`
- Create: `src/FloatingLyrics.Core/Netease/SongMatchCacheStore.cs`
- Modify: `src/FloatingLyrics.Core/Netease/NeteaseClient.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Netease/NeteaseSearchLyricTests.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Netease/CacheStoreTests.cs`

**Interfaces:**
- Consumes: `SongCandidate`、`NowPlayingSong`、`ICredentialStore`、`NeteaseClient`
- Produces:
  - `sealed record LyricPayload(string? Lrc, string? TranslationLrc, string? Yrc)`
  - `NeteaseClient(ICredentialStore store, HttpMessageHandler? handler = null, TimeSpan? retryDelay = null, LyricCacheStore? lyricCache = null)`（在 Task 8 构造函数基础上增加可选缓存）
  - `Task<IReadOnlyList<SongCandidate>> NeteaseClient.SearchAsync(string query, CancellationToken)`
  - `Task<LyricPayload?> NeteaseClient.GetLyricsAsync(long songId, CancellationToken)`
  - `sealed class LyricCacheStore { LyricCacheStore(string directory, Func<DateTimeOffset>? now = null); LyricPayload? TryGet(long songId); void Put(long songId, LyricPayload payload); void Clear(); }`
  - `sealed class SongMatchCacheStore { SongMatchCacheStore(string path); long? TryGet(string title, string artist, TimeSpan duration); void Put(string title, string artist, TimeSpan duration, long songId); void Remove(string title, string artist, TimeSpan duration); }`

- [ ] **Step 1: 写失败测试**

```csharp
[Fact]
public async Task Search_ParsesNewCloudSearchShape()
{
    var handler = new StubHandler("""
        {"result":{"songs":[
          {"id":1,"name":"起风了","ar":[{"name":"买辣椒也用券"}],"dt":325000}
        ]}}
        """);
    using var client = new NeteaseClient(new MemoryCredentialStore(), handler, TimeSpan.Zero);
    var songs = await client.SearchAsync("起风了 买辣椒也用券", default);
    var s = Assert.Single(songs);
    Assert.Equal(1, s.Id);
    Assert.Equal("买辣椒也用券", s.Artist);
    Assert.Equal(325, s.Duration.TotalSeconds);
}

[Fact]
public async Task GetLyrics_ReturnsLrcTranslationAndYrc()
{
    var handler = new StubHandler(
        """{"lrc":{"lyric":"[00:01.00]你好"},"tlyric":{"lyric":"[00:01.00]Hello"},"yrc":{"lyric":"[1000,1000](1000,200,0)你(1200,200,0)好"}}""",
        """{"code":200,"lrc":{"lyric":""},"tlyric":{"lyric":""},"yrc":{"lyric":""}}""");
    using var client = new NeteaseClient(new MemoryCredentialStore(), handler, TimeSpan.Zero);
    var payload = await client.GetLyricsAsync(1, default);
    Assert.Equal("[00:01.00]你好", payload!.Lrc);
    Assert.Equal("[00:01.00]Hello", payload.TranslationLrc);
    Assert.Contains("(1000,200,0)你", payload.Yrc);
}
```
另加：`Search_HandlesOldArtistShape`、`Search_ReturnsEmptyOnMalformedJson`、`GetLyrics_RetriesThreeTimesOn500`、`GetLyrics_ReturnsNullWhenNoLyric`、`LyricCache_HitAvoidsSecondRequest`、`LyricCache_ExpiresAfter30Days`、`SongMatchCache_RoundTripsAndRemoves`。

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~NeteaseSearchLyricTests|FullyQualifiedName~CacheStoreTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- 搜索：POST `/weapi/cloudsearch/get/web`，body `{"s":query,"type":1,"limit":10,"offset":0}`；解析 `result.songs`，兼容 `ar[].name` 与 `artists[].name`，时长取 `dt` 或 `duration`（ms）。
- 歌词：GET `/api/song/lyric?os=pc&id={id}&lv=-1&kv=-1&tv=-1` 取 LRC/TLRC；再 GET 逐字歌词候选接口（集中常量 `YrcEndpoint`，默认 `/api/song/lyric/v1`，query 含 `id`、`yv=-1`；联调后按 Probe 结果修正）；YRC 失败不影响 LRC。两处都为空返回 null。
- 缓存：`LyricCacheStore` 存原始 payload JSON + 抓取时间（30 天 TTL）；`SongMatchCacheStore` 存 `title|artist|round(duration)` → songId，JSON 原子写入；`NeteaseClient.GetLyricsAsync` 在构造时注入可选 `LyricCacheStore`，命中直接返回。
- 所有网络/JSON 异常记录日志并返回空/ null，不抛出到调用方。

- [ ] **Step 4: 运行测试确认通过**

Run 同 Step 2。Expected: 全部 PASS。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.Core/Netease tests/FloatingLyrics.Core.Tests/Netease
git commit -m "feat(netease): search songs, fetch lyrics and cache results"
```

---

### Task 10: SMTC 播放监听与诊断工具

**Files:**
- Create: `src/FloatingLyrics.Core/Netease/NeteaseSessionFilter.cs`
- Create: `src/FloatingLyrics.App/Playback/PlaybackSample.cs`
- Create: `src/FloatingLyrics.App/Playback/IPlaybackWatcher.cs`
- Create: `src/FloatingLyrics.App/Playback/SmtcPlaybackWatcher.cs`
- Modify: `tools/FloatingLyrics.Probe/Program.cs`
- Test: `tests/FloatingLyrics.Core.Tests/Netease/NeteaseSessionFilterTests.cs`

**Interfaces:**
- Consumes: `NeteaseClient`、`ICredentialStore`、`DpapiCredentialStore`
- Produces:
  - `sealed record PlaybackSample(string Title, string Artist, TimeSpan Duration, TimeSpan Position, bool IsPlaying, DateTimeOffset SampledAt, string SourceId)`
  - `interface IPlaybackWatcher : IAsyncDisposable { event Action<PlaybackSample?>? SampleReceived; Task StartAsync(CancellationToken = default); }`
  - `sealed class SmtcPlaybackWatcher(bool followAnyPlayer = false) : IPlaybackWatcher`
  - `static bool NeteaseSessionFilter.IsNetease(string? appUserModelId)`
  - `FloatingLyrics.Probe` 支持命令：`smtc`、`login`、`search --title <t> --artist <a> --duration <seconds>`、`lyric --id <id>`。

- [ ] **Step 1: 写失败测试（过滤器）**

```csharp
[Theory]
[InlineData("CloudMusic.exe", true)]
[InlineData("netease-cloud-music_1.0.0_x64__abc", true)]
[InlineData("网易云音乐", true)]
[InlineData("Spotify.exe", false)]
[InlineData(null, false)]
public void IsNetease_MatchesKnownSourceIds(string? aumid, bool expected)
{
    Assert.Equal(expected, NeteaseSessionFilter.IsNetease(aumid));
}
```

- [ ] **Step 2: 运行测试确认失败**

Run:
```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj --filter "FullyQualifiedName~NeteaseSessionFilterTests" -v minimal
```
Expected: 编译失败。

- [ ] **Step 3: 实现**

- `NeteaseSessionFilter`：大小写不敏感包含 `cloudmusic`、`netease`、`网易云`。
- `SmtcPlaybackWatcher`：
  - `GlobalSystemMediaTransportControlsSessionManager.RequestAsync()`，每 500ms 轮询 `GetSessions()`。
  - 选择会话：`followAnyPlayer` 时取最近活跃的有效会话；否则取 `SourceAppUserModelId` 匹配 `NeteaseSessionFilter` 的会话。无则发 `SampleReceived(null)`。
  - `TryGetMediaPropertiesAsync` 取 Title/Artist；`GetTimelineProperties()` 取 Position/EndTime；`GetPlaybackInfo().PlaybackStatus == Playing` 为播放中；`SampledAt = DateTimeOffset.Now`。
  - 所有 WinRT 调用 `AsTask()`；异常记录日志并发 `null` 样本；`Dispose` 取消轮询。
- Probe：
  - `smtc`：订阅 watcher 10 秒，逐行打印 Title/Artist/Position/Duration/IsPlaying/SourceId。
  - `login`：`new DpapiCredentialStore(AppPaths.AuthFile)` + `NeteaseClient`，创建二维码（QRCoder 暂未引入前先打印二维码 URL），轮询并打印状态，成功后退出。
  - `search` / `lyric`：调用对应方法并打印结果。
  - 使用 Task 8 已创建的 `AppPaths` 定位 `auth.dat`。

- [ ] **Step 4: 构建并实测 SMTC**

Run:
```powershell
dotnet build tools/FloatingLyrics.Probe/FloatingLyrics.Probe.csproj -c Debug
dotnet run --project tools/FloatingLyrics.Probe -- smtc
```
Expected: 在网易云客户端播放歌曲时，10 秒内打印出当前歌名/歌手/进度；若无会话，输出「未检测到网易云会话」并继续（不崩溃）。把实测到的 AUMID 补进 `NeteaseSessionFilter` 测试。

- [ ] **Step 5: 运行全部 Core 测试并提交**

```powershell
dotnet test tests/FloatingLyrics.Core.Tests/FloatingLyrics.Core.Tests.csproj -c Debug
git add src/FloatingLyrics.Core/Netease/NeteaseSessionFilter.cs src/FloatingLyrics.App/Playback tools/FloatingLyrics.Probe tests/FloatingLyrics.Core.Tests/Netease/NeteaseSessionFilterTests.cs
git commit -m "feat: watch netease playback via smtc and add probe tool"
```

---

### Task 11: 字形渲染、歌词行视图与动画

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/GlyphStyle.cs`
- Create: `src/FloatingLyrics.App/Overlay/TextMeasurer.cs`
- Create: `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`
- Create: `src/FloatingLyrics.App/Overlay/LineStyleFactory.cs`
- Create: `src/FloatingLyrics.App/Overlay/AnimationSettings.cs`
- Create: `src/FloatingLyrics.App/Overlay/AnimationCatalog.cs`
- Create: `src/FloatingLyrics.App/Overlay/LyricLineVisual.cs`
- Create: `src/FloatingLyrics.App/Overlay/LyricLineWindow.cs`
- Create: `src/FloatingLyrics.App/Preview/PreviewRunner.cs`
- Modify: `src/FloatingLyrics.App/App.xaml`（移除 `StartupUri`）
- Modify: `src/FloatingLyrics.App/App.xaml.cs`（识别 `--preview`）
- Delete: `src/FloatingLyrics.App/MainWindow.xaml` / `MainWindow.xaml.cs`

**Interfaces:**
- Consumes: `LyricLine`、`LyricUnit`、`AppConfig`
- Produces:
  - `sealed record GlyphStyle(string FontFamily, double FontSize, FontWeight Weight, Color Color, Color OutlineColor, double OutlineThickness, double GlowStrength, double DpiScale)`
  - `readonly record struct TextMetrics(double Width, double Height, double Baseline)`
  - `sealed class TextMeasurer { TextMetrics Measure(string text, GlyphStyle style); }`
  - `sealed class GlyphBitmapCache { BitmapSource Get(string text, GlyphStyle style); void Clear(); }`
  - `sealed record LineStyle(string FontFamily, double FontSize, FontWeight Weight, Color BaseColor, Color OutlineColor, double OutlineThickness, double GlowStrength, double Opacity, bool RandomColorGlow, IReadOnlyList<Color> Palette, double JitterPixels, double JitterDegrees)`
  - `sealed class LineStyleFactory { LineStyle Create(AppConfig config, int lineIndex, double dpiScale, Random random); }`
  - `sealed record AnimationSettings(bool Elastic, bool Rotate, bool FlyIn, double Speed, double JitterPixels, double JitterDegrees)`
  - `sealed record TranslationStyle(double Scale, double Opacity)`
  - `sealed class LyricLineVisual : Canvas { LyricLineVisual(LyricLine line, LineStyle style, GlyphBitmapCache cache, AnimationSettings animation, TranslationStyle? translation); Size ContentSize { get; } void Pop(int unitIndex, bool animate); void ShowTranslation(); }`
  - `sealed class LyricLineWindow : Window { LyricLineWindow(LyricLineVisual visual, double padding); void PlaceAt(PixelRect physicalRect); }`

- [ ] **Step 1: 实现文字测量与字形缓存**

- `TextMeasurer` 用 `FormattedText`（`CultureInfo.CurrentUICulture`、`FlowDirection.LeftToRight`、`Typeface(fontFamily, weight, FontStyles.Normal, FontStretches.Normal)`、`fontSize`、`Brushes.White`、`dpiScale`）。
- `GlyphBitmapCache`：缓存键 = 文本 + 字体 + 字号 + 字重 + 颜色 + 描边 + 光晕 + DPI；用 `FormattedText.BuildGeometry` 在 `DrawingVisual` 中：先按 16 个方向偏移绘制半透明发光几何，再绘制描边，最后填充主色；`RenderTargetBitmap` 按 DPI 渲染并 `Freeze()`；LRU 上限 500，超出清掉最旧。禁止在渲染路径使用 `DropShadowEffect`。

- [ ] **Step 2: 实现歌词行布局与动画**

- `LineStyleFactory.Create`：从 `AppConfig` 生成样式；`FontSizeVariation` 逐句随机缩放；随机彩色时从调色板取色；`Animation.ColorGlow` 关闭时强制使用 `SingleColor` 且光晕为 0。
- `LyricLineVisual`：按 `LyricUnit.SpaceBefore` 加入空格宽度；每个单元一个 `Image`，最终位置带 ±JitterPixels / ±JitterDegrees 随机；翻译存在且配置开启时在下方以小号字淡入。
- `AnimationCatalog`：`Pop` 时根据启用的效果随机选择弹性缩放（0.3→1，`BackEase`）、旋转翻转（±120°→0）、随机方向飞入（40–120px 外）、或仅淡入；时长按 `Speed` 缩放，透明度 0→1；`animate:false` 时直接显示。
- `LyricLineWindow`：无边框透明、`Topmost`、不抢焦点；`SourceInitialized` 时通过 Win32 加上 `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_LAYERED`；`PlaceAt` 用 `SetWindowPos` 以物理像素定位；窗口尺寸 = `ContentSize + 2 * padding`。

- [ ] **Step 3: 实现 `--preview` 并构建**

`PreviewRunner`：在 `--preview` 时创建三句示例歌词，分别放在主屏 `(120,120)`、`(520,360)`、`(260,640)` DIP，每 1.2 秒弹出一句，20 秒后自动退出；字体/颜色/动画使用默认配置。`App.OnStartup` 检测 `--preview` 后不启动后续服务。

Run:
```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
```
Expected: 构建成功。

- [ ] **Step 4: 手动验证动画**

Run:
```powershell
dotnet run --project src/FloatingLyrics.App -- --preview
```
Expected: 三句示例歌词先后出现在桌面上，字逐个弹出，能看到弹性/旋转/飞入效果，鼠标可穿透，20 秒后自动退出。若有 4K 显示器或非 100% 缩放，额外检查清晰度与流畅度。若无法人工观察，启动后用截图工具确认歌词已绘制，并记录未能验证的项。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Preview src/FloatingLyrics.App/App.xaml src/FloatingLyrics.App/App.xaml.cs
git rm src/FloatingLyrics.App/MainWindow.xaml src/FloatingLyrics.App/MainWindow.xaml.cs
git commit -m "feat(overlay): render animated lyric glyphs in transparent windows"
```

---

### Task 12: 显示器服务、歌词窗口管理与全屏隐藏

**Files:**
- Create: `src/FloatingLyrics.App/Overlay/MonitorService.cs`
- Create: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/FullscreenService.cs`
- Modify: `src/FloatingLyrics.App/Preview/PreviewRunner.cs`（改用 `OverlayManager` + 随机落点）
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Consumes: `AppConfig`/`ConfigService`、`GlyphBitmapCache`、`LyricEvent`、`LyricDocument`、`PlacementEngine`、`FullscreenDetector`
- Produces:
  - `sealed record MonitorInfo(string Id, PixelRect Bounds, PixelRect WorkArea, double DpiScale, bool IsPrimary)`
  - `sealed class MonitorService : IDisposable { IReadOnlyList<MonitorInfo> GetMonitors(); event Action? Changed; }`
  - `sealed class OverlayManager : IDisposable { OverlayManager(MonitorService monitors, GlyphBitmapCache cache, ConfigService config); void Handle(LyricEvent evt, LyricDocument document); void ClearAll(bool animate = true); void SetUserVisible(bool visible); void SetFullscreenHidden(bool hidden); void RefreshStyle(); void ShowPreview(string text, string? translation = null); }`
  - `sealed class FullscreenService : IDisposable { event Action<bool>? FullscreenChanged; void Start(); }`

- [ ] **Step 1: 实现 MonitorService 与 FullscreenService**

- `MonitorService`：`EnumDisplayMonitors` + `GetMonitorInfo` 枚举显示器，`GetDpiForMonitor`（`Shcore.dll`）取 DPI；`Id` 使用 `szDevice`；监听 `WM_DISPLAYCHANGE`/`WM_DPICHANGED`（通过隐藏 `HwndSource`）并触发 `Changed`；`Dispose` 释放窗口。
- `FullscreenService`：1 秒 `DispatcherTimer`；`GetForegroundWindow` → 矩形、`IsZoomed`、`GetClassName`（`Progman`/`WorkerW`/`Shell_TrayWnd`）、`DwmGetWindowAttribute(DWMWA_CLOAKED)`、进程 ID 是否本程序；组装 `WindowInfo` 调 `FullscreenDetector.IsFullscreen`；状态变化时发事件。

- [ ] **Step 2: 实现 OverlayManager**

- 维护 `Dictionary<int, VisibleLine>`（窗口、视觉、锚点矩形、已显示单元数）。
- `LineShown`：用 `LineStyleFactory` 生成样式；若句宽超过工作区 `MaxWidthRatio`，按比例缩小字号（最低 50%）重建视觉；用 `GlyphBitmapCache` 渲染；选择配置内的显示器；用 `PlacementEngine` 随机落点（窗口尺寸含动画留白）；创建 `LyricLineWindow` 并 `PlaceAt`；若 `Animate == false`，所有已到单元静态显示（随后收到的 `UnitShown(false)` 也静态）。
- `UnitShown`：调用 `visual.Pop(unitIndex, animate)`。
- `LineHidden`：淡出（`FadeOutMs`）后关闭并移除。
- `Reset`：全部快速关闭。
- `SetFullscreenHidden` / `SetUserVisible`：隐藏/显示所有窗口；隐藏期间仍记录状态。
- `RefreshStyle`：按当前样式重建可见行，保持原锚点；已过单元静态显示。
- 订阅 `MonitorService.Changed`：对每条可见歌词重新检查所在工作区；越界或所在显示器已不存在时，重新落点或移入剩余屏幕，保证不留在屏幕外。
- `ShowPreview`：构造一条合成 `LyricLine`（3–5 个单元，间隔 120ms）并弹出一条预览，不进入调度器。

- [ ] **Step 3: 更新 `--preview`**

`PreviewRunner` 创建 `MonitorService`、`GlyphBitmapCache`、`ConfigService`（默认配置）、`OverlayManager`，每 1.5 秒调用 `ShowPreview` 显示不同示例句，20 秒后退出；验证随机落点、避让、穿透。

- [ ] **Step 4: 构建与手动验证**

Run:
```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
dotnet run --project src/FloatingLyrics.App -- --preview
```
Expected: 示例句出现在随机位置且完整位于工作区内；多显示器时可能落在不同屏幕（若可用）；鼠标穿透；窗口不抢焦点；不出现越界。全屏隐藏需 Task 14 启动完整宿主后验证。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Overlay src/FloatingLyrics.App/Infrastructure/FullscreenService.cs src/FloatingLyrics.App/Preview src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat(overlay): manage per-line windows, random placement and fullscreen hiding"
```

---

### Task 13: 歌词引擎端到端

**Files:**
- Create: `src/FloatingLyrics.App/Engine/LyricEngine.cs`
- Modify: `src/FloatingLyrics.App/App.xaml`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Consumes: `IPlaybackWatcher`、`NeteaseClient`、`LyricCacheStore`、`SongMatchCacheStore`、`LyricDocumentBuilder`、`LyricScheduler`、`PlaybackClock`、`SongMatcher`、`OverlayManager`、`ConfigService`、Task 8 的 `AppPaths`
- Produces:
  - `sealed class LyricEngine : IDisposable { LyricEngine(IPlaybackWatcher watcher, NeteaseClient netease, LyricScheduler scheduler, OverlayManager overlay, ConfigService config, LyricCacheStore cache, SongMatchCacheStore matches); event Action<string>? StatusChanged; string Status { get; } bool IsPaused { get; } PlaybackSample? CurrentSample { get; } void Start(); void TogglePause(); void RematchCurrentSong(); void Dispose(); }`

- [ ] **Step 1: 实现 LyricEngine**

- 订阅 `SampleReceived`（通过 `Application.Current.Dispatcher` 切回 UI 线程）。
- `null` 样本：`overlay.ClearAll()`、状态「等待网易云音乐播放」、重置时钟。
- 歌曲键 = `Title|Artist|round(Duration.TotalSeconds)`；变化时取消上一首歌的加载任务，清空歌词，异步执行：
  1. 状态「匹配歌曲」；`SongMatchCacheStore.TryGet`，命中直接用 songId。
  2. 未命中：`SearchAsync($"{title} {artist}")` → `SongMatcher.Match`；无匹配状态「未匹配到歌词」。
  3. `GetLyricsAsync(songId)`（内部有 30 天缓存）→ `LyricDocumentBuilder.Build`。
  4. `scheduler.Load(doc, config.Current.Layout.MaxVisibleLines)`；按当前播放位置 `scheduler.Seek` 并交给 `overlay.Handle`；状态「歌词已加载」。
- 每次样本：`clock.Update`；位置 = `clock.GetPosition(now) + SyncOffset`；若 seek 用 `scheduler.Seek`，否则 `scheduler.Tick`；逐个 `overlay.Handle`。
- 暂停：`IsPaused` 为 true 时不再调度；歌词留在屏幕上。
- `RematchCurrentSong`：移除当前歌曲的匹配缓存并重新加载。
- 配置变化：若同屏句数变化，重新 `Load` 当前文档并 `Seek` 到当前位置；其他样式由 `OverlayManager` 处理。
- 所有异常写 `AppLog` 并更新状态，不向 UI 抛出。

- [ ] **Step 2: 实现应用宿主（无托盘版本）**

`App.xaml`：`ShutdownMode="OnExplicitShutdown"`，无 `StartupUri`。
`App.xaml.cs`：
- 创建 `ConfigService`、`DpapiCredentialStore`、`NeteaseClient`、`SmtcPlaybackWatcher`、`LyricScheduler`、`MonitorService`、`GlyphBitmapCache`、`OverlayManager`、`LyricEngine`。
- 调用 `engine.Start()`。
- 注册 `DispatcherUnhandledException` 写日志并显示 MessageBox。
- 退出：暂时由外部结束进程（Task 14 接入托盘后提供退出）。

- [ ] **Step 3: 用 Probe 登录并实测**

先运行（需要用户扫码）：
```powershell
dotnet run --project tools/FloatingLyrics.Probe -- login
```
成功后在网易云客户端播放一首有歌词的歌，再运行：
```powershell
dotnet run --project src/FloatingLyrics.App
```
Expected: 3 秒左右出现与当前歌曲匹配的当前句歌词；暂停后不再弹字；拖动进度条后歌词重新对齐；切歌后旧句淡出、新歌继续。若无扫码或无法播放，记录为 BLOCKED 并保留构建通过的结论。

- [ ] **Step 4: 构建并提交**

```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
git add src/FloatingLyrics.App/Engine src/FloatingLyrics.App/App.xaml src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat: follow netease playback and render scheduled lyrics end to end"
```

---

### Task 14: 托盘、全局热键、单实例与开机自启

**Files:**
- Create: `src/FloatingLyrics.App/Infrastructure/TrayIcon.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/HotkeyManager.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/SingleInstance.cs`
- Create: `src/FloatingLyrics.App/Infrastructure/AutoStart.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Consumes: `ConfigService`、`LyricEngine`、`OverlayManager`、`FullscreenService`、Task 8 的 `AppLog`
- Produces:
  - `sealed class TrayIcon : IDisposable { TrayIcon(ConfigService config, LyricEngine engine, OverlayManager overlay, Action openSettings, Action exit); }`
  - `sealed class HotkeyManager : IDisposable { event Action? ToggleRequested; event Action? PauseRequested; event Action? SettingsRequested; bool TryRegister(string toggle, string pause, string settings, out string? error); }`
  - `sealed class SingleInstance : IDisposable { SingleInstance(string name); bool IsFirstInstance { get; } event Action? SecondInstanceStarted; }`
  - `static class AutoStart { bool IsEnabled(); void SetEnabled(bool enabled); }`

- [ ] **Step 1: 实现基础设施**

- `TrayIcon`：WinForms `NotifyIcon`（`SystemIcons.Application` 作为 v1 图标），菜单「显示/隐藏歌词」「暂停/恢复歌词」「打开设置」「歌词偏移 -0.5s」「歌词偏移 +0.5s」「重新登录」「退出」；双击打开设置；`StatusChanged` 更新 tooltip；所有回调切回 UI 线程。「重新登录」暂时等同打开设置（Task 16 后定位到账号页）。
- `HotkeyManager`：隐藏 `HwndSource` + `RegisterHotKey`；解析 `Ctrl+Alt+L` 形式的字符串；注册失败返回 false 与原因；重新应用时先注销旧热键。
- `SingleInstance`：命名 Mutex + 命名 `EventWaitHandle`；第二个实例 Set 事件后退出；第一个实例后台线程等待事件并触发 `SecondInstanceStarted`。
- `AutoStart`：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写/删带引号的 exe 路径。
- 复用 Task 8 的 `AppLog`，不要重复实现。

- [ ] **Step 2: 接入 App 宿主**

- `OnStartup` 先检查单实例；第二个实例触发事件后 `Shutdown()`。
- 启动 `FullscreenService`，把 `FullscreenChanged` 接到 `overlay.SetFullscreenHidden`。
- 创建托盘图标与热键；「打开设置」暂时显示 MessageBox「设置界面将在下一任务提供」。
- 热键：切换歌词可见（`overlay.SetUserVisible` 取反）、暂停/恢复（`engine.TogglePause`）、打开设置。
- 注册 `ConfigService.Changed` 重新应用热键与跟随任意播放器。
- 退出流程：释放托盘、热键、watcher、overlay、日志，`Shutdown()`。

- [ ] **Step 3: 构建与手动验证**

Run:
```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
dotnet run --project src/FloatingLyrics.App
```
Expected: 托盘出现；菜单可显示/隐藏歌词、暂停、调整偏移、退出；三个热键生效；再次启动 exe 不会产生第二个实例；播放中普通最大化窗口不会触发歌词隐藏，全屏视频/游戏会隐藏。开机自启可在后续设置页开关（本任务用注册表手动验证 `AutoStart`）。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Infrastructure src/FloatingLyrics.App/App.xaml.cs
git commit -m "feat: add tray, hotkeys, single instance and autostart"
```

---

### Task 15: 设置窗口外壳与外观/动画/布局页

**Files:**
- Create: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml` / `.cs`
- Create: `src/FloatingLyrics.App/Settings/AppearanceTab.xaml` / `.cs`
- Create: `src/FloatingLyrics.App/Settings/AnimationTab.xaml` / `.cs`
- Create: `src/FloatingLyrics.App/Settings/LayoutTab.xaml` / `.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`
- Modify: `src/FloatingLyrics.App/Infrastructure/TrayIcon.cs`（打开设置）

**Interfaces:**
- Consumes: `ConfigService`、`OverlayManager`、`MonitorService`、`LyricEngine`、`HotkeyManager`
- Produces:
  - `sealed class SettingsWindow : Window { SettingsWindow(ConfigService config, OverlayManager overlay, MonitorService monitors, LyricEngine engine, NeteaseClient netease, HotkeyManager hotkeys); void ShowOrActivate(); }`
  - 三个 UserControl 各自接收 `ConfigService` 与所需服务，修改后调用 `config.Update(...)`。

- [ ] **Step 1: 实现设置窗口外壳**

- `TabControl` 六个页签：账号与播放、外观、动画、布局、系统、关于；本任务只实现外观/动画/布局，其余页签放占位 `TextBlock`（下一任务替换）。
- 顶部「实时预览」按钮：调用 `overlay.ShowPreview(...)` 显示示例句；再次点击或关闭窗口停止预览。
- 底部状态栏显示配置路径与「已保存」提示。
- 窗口普通样式（非透明、非置顶），关闭即隐藏；再次打开调用 `ShowOrActivate()`。

- [ ] **Step 2: 实现三个设置页**

- 外观：字体（`Fonts.SystemFontFamilies` 排序）、字号 20–160、字重、透明度、颜色模式（单色/随机彩色/渐变）、调色板（霓虹/糖果/冷光/暖阳）、单色 hex、描边开关/颜色/粗细、光晕强度、逐句字号随机幅度。
- 动画：四个效果开关、速度倍率、位置抖动 px、旋转抖动度、旧句淡出时长。
- 布局：同屏句数 1–5、边距、间距、最大宽度比例、避让开关、显示器多选（来自 `MonitorService`；全不选表示全部）。
- 统一模式：`_loading` 标志避免初始化触发保存；任一控件变化 → `ApplyFromControls()` 读全部控件 → `Normalize()` → `config.Update(_ => CopyInto(config.Current))`；状态栏显示「已保存」。
- 修改后 `ConfigService.Changed` 触发 `OverlayManager.RefreshStyle()`，可见歌词即时更新。

- [ ] **Step 3: 接入托盘打开设置**

`TrayIcon` 的 `openSettings` 改为 `() => settingsWindow.ShowOrActivate()`；`SingleInstance.SecondInstanceStarted` 同样打开设置。

- [ ] **Step 4: 构建与手动验证**

Run:
```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
dotnet run --project src/FloatingLyrics.App
```
Expected: 托盘/热键打开设置；修改字号、颜色、动画开关后新句立即按新样式出现；同屏句数、边距、显示器修改生效；关闭再打开保留设置；直接编辑 `config.json` 后界面与歌词热重载；预览按钮可看到示例句。

- [ ] **Step 5: 提交**

```powershell
git add src/FloatingLyrics.App/Settings src/FloatingLyrics.App/App.xaml.cs src/FloatingLyrics.App/Infrastructure/TrayIcon.cs
git commit -m "feat(settings): add appearance, animation and layout settings"
```

---

### Task 16: 账号扫码登录页、系统页与关于页

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（添加 `QRCoder`）
- Create: `src/FloatingLyrics.App/Settings/AccountTab.xaml` / `.cs`
- Create: `src/FloatingLyrics.App/Settings/SystemTab.xaml` / `.cs`
- Create: `src/FloatingLyrics.App/Settings/AboutTab.xaml` / `.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml` / `.cs`

**Interfaces:**
- Consumes: `NeteaseClient`、`LyricEngine`、`ConfigService`、`AutoStart`、`HotkeyManager`、`SettingsWindow`
- Produces: 可扫码登录/退出、查看当前歌曲匹配状态与重新匹配、调整同步偏移、开关全屏隐藏/跟随任意播放器/开机自启、编辑三个热键、打开配置目录、重置默认、查看关于与免责声明。

- [ ] **Step 1: 实现账号页**

- 登录状态文本 + 「扫码登录」按钮：点击后 `CreateQrLoginAsync`，用 `QRCoder.PngByteQRCode` 生成 PNG，转成 `BitmapImage` 显示 220×220；启动 `DispatcherTimer` 每 2 秒轮询。
- 状态映射：等待/已扫描待确认/成功/已过期；成功后停止轮询、显示「已登录」、清空二维码。
- 「退出登录」调用 `LogoutAsync()` 并更新状态。
- 当前歌曲：来自 `LyricEngine.CurrentSample`（歌名、歌手、匹配状态、ID）；「重新匹配当前歌曲」调用 `engine.RematchCurrentSong()`。
- 同步偏移 Slider −5..+5 秒（步进 0.1），实时写入配置。
- 跟随任意播放器 CheckBox（实验性）写入配置，并通知 watcher 更新。

- [ ] **Step 2: 实现系统页与关于页**

- 系统：全屏自动隐藏（CheckBox）、开机自启（CheckBox → `AutoStart.SetEnabled`）、三个热键 TextBox（`Ctrl+Alt+L` 格式），保存时 `HotkeyManager.TryRegister`，失败显示错误并回滚文本。提供「打开配置目录」按钮（`Process.Start("explorer.exe", AppPaths.Root)`）与「恢复默认设置」按钮（二次确认）。
- 关于：版本号、技术栈、非官方接口免责声明、隐私说明（仅访问 music.163.com，无遥测）。
- 「恢复默认」同时重置登录态以外的所有配置并刷新界面。

- [ ] **Step 3: 构建与手动验证**

Run:
```powershell
dotnet build src/FloatingLyrics.App/FloatingLyrics.App.csproj -c Debug
dotnet run --project src/FloatingLyrics.App
```
Expected: 设置 → 账号页出现二维码；手机扫码后状态变为已登录；重启程序仍为已登录（`auth.dat` 存在）；退出登录后 lyric 拉取降级为匿名且不崩溃；系统页能开关自启、修改热键并立即生效；关于页文案完整。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/Settings src/FloatingLyrics.App/FloatingLyrics.App.csproj
git commit -m "feat(settings): add qr login, system and about pages"
```

---

### Task 17: 错误处理、日志与性能收尾

**Files:**
- Modify: `src/FloatingLyrics.App/Engine/LyricEngine.cs`
- Modify: `src/FloatingLyrics.App/Overlay/OverlayManager.cs`
- Modify: `src/FloatingLyrics.App/Overlay/GlyphBitmapCache.cs`
- Modify: `src/FloatingLyrics.App/App.xaml.cs`

**Interfaces:**
- Consumes: 前序所有模块
- Produces: 稳定的降级行为与日志覆盖。

- [ ] **Step 1: 补齐错误与降级**

- 未检测到会话：清空歌词，托盘 tooltip「等待网易云音乐播放」。
- 未登录/登录失效：匿名尝试；设置页显示「未登录」；接口返回登录错误时提示并清除无效 Cookie。
- 搜索/歌词网络失败：3 次退避重试后静默降级；状态与日志可见。
- 配置热重载失败：保留旧配置，记录日志，不崩溃。
- 未处理异常：`DispatcherUnhandledException` + `AppDomain.UnhandledException` + `TaskScheduler.UnobservedTaskException` 全部写日志；UI 线程异常显示托盘气泡。
- 歌词拉取取消/切歌竞态：用 `CancellationTokenSource`；旧任务结果不得覆盖新歌。

- [ ] **Step 2: 性能与资源收尾**

- `GlyphBitmapCache` 在 DPI 变化、字体/颜色配置变化时清理缓存；LRU 上限 500。
- `OverlayManager` 关闭窗口时取消 storyboard、解除事件、清空引用。
- 引擎空闲时不重复分配；每 500ms 一次的 SMTC 轮询保持。
- 每句单元数超过 80 时截断并记录一次警告。

- [ ] **Step 3: 构建与运行 10 分钟稳定性检查**

Run:
```powershell
dotnet build FloatingLyrics.sln -c Debug
dotnet run --project src/FloatingLyrics.App
```
Expected: 连续播放/切歌/暂停/拖动 10 分钟，无崩溃、无明显内存持续增长（任务管理器观察），日志无未处理异常。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App
git commit -m "fix: harden error handling and resource cleanup"
```

---

### Task 18: 单文件发布与验收

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`（版本信息）
- Create: `artifacts/publish/FloatingLyrics.exe`（构建产物，不提交）

**Interfaces:**
- Consumes: 完整应用
- Produces: 可交付的单文件 exe。

- [ ] **Step 1: 发布单文件**

```powershell
dotnet publish src/FloatingLyrics.App/FloatingLyrics.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/publish
```
Expected: `artifacts/publish/FloatingLyrics.exe` 存在，无其他必须随附的 dll/运行时目录（以实际输出为准；若出现必须随附文件，记录并说明）。

- [ ] **Step 2: 便携性验证**

把 `FloatingLyrics.exe` 复制到 `%TEMP%\FloatingLyrics-portable\` 并运行；确认托盘出现、配置写入 `%APPDATA%\FloatingLyrics`、登录态可复用、原目录删除后仍可启动。

- [ ] **Step 3: 按 Spec 手动验收清单逐项验证**

逐条执行 Spec §8「手动验收清单」第 1–12 条，记录 PASS/FAIL。重点验证：
- 登录后 3 秒内出现当前句；拉取慢时从当前句加入。
- 逐字同步、暂停冻结、seek 重对齐、切歌。
- 随机落点在屏内、避让、旧句淡出。
- 四种动画开关、翻译开关、设置即时生效。
- 鼠标穿透/置顶/不抢焦点。
- 全屏隐藏与普通最大化不误判。
- 多显示器/DPI（如硬件可用）。
- 热键、托盘、单实例、自启。
- 断网、未登录、无歌词、客户端未启动不崩溃。

- [ ] **Step 4: 最终全分支审查**

用 fresh subagent 按 `superpowers:subagent-driven-development` 的最终审查流程检查整个分支（`git log`/`git diff` 与 Spec），修复阻塞问题后再提交。

- [ ] **Step 5: 提交发布配置**

```powershell
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj
git commit -m "chore: prepare portable single-file release"
```

---

## Execution Notes

- 用户已指定 **Subagent-Driven**：每个 Task 由新的 subagent 实现，完成后由新的审查 subagent 对照本计划与 Spec 检查，再进入下一任务。
- 每个任务开始前更新 `TodoWrite`；每个任务结束提交一次，便于回滚与审查。
- 若 M0 实测发现接口/字段与计划不同（Task 8–10），只调整 `NeteaseClient` 集中封装的常量与解析，不改变产品行为；把实测结果写进提交信息。
- 若真人环境无法扫码或播放，标记 BLOCKED 并继续不依赖该验证的任务；最终验收时补齐。
