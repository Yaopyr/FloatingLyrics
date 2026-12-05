# 设置界面体验修复与视觉统一 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 修复设置窗口的 10 项交互/视觉问题，并把所有颜色入口升级为可视化取色器。

**Architecture:** 只改 WPF/XAML 与 `Settings/` 下的代码；新增一个复用的 `ColorPickerPopup` 组件；不改 Core、配置模型、Overlay 渲染。检查器视觉统一为圆角卡片，颜色选择复用 HandyControl 的 `hc:ColorPicker`。

**Tech Stack:** .NET 10 / WPF / x64，HandyControl 3.5.2，xUnit + Xunit.StaFact，PowerShell。

**Spec:** `docs/superpowers/specs/2026-12-05-settings-ui-polish-design.md`

## Global Constraints

- 不改 `AppConfig` 字段集合、`Clone()`、`Normalize()`；不新增 NuGet 依赖。
- 颜色配置只接受 `#RRGGBB`；`ColorHex.TryParse` / `ColorHex.ToHex` 是唯一解析/格式化入口。
- 仅 Windows 10 19041+ / x64；WPF 只能在 STA 线程测；需要窗口的用例用 `Xunit.StaFact`。
- 检查器宽度 380px（窗口 ≤900px 时 340px）；窗口最小 900×600。
- 三个检查器面板的统一布局：左外边距 16、右外边距 8；`ScrollViewer Padding="0,0,10,0"`。
- 卡片背景用 `{DynamicResource ThemeTokens.PanelBackground}`（浅色 `#FFFFFF`、深色 `#242429`），圆角 6，无边框。
- 所有 `hc:NumericUpDown` 不显示上下箭头。
- 面板局部样式自包含（每个面板自己的 `UserControl.Resources`），不新建共享样式字典。
- 界面文案中文；代码注释/日志英文；提交信息英文。
- 每个任务结束提交一次；不要 `git add -A` 把无关文件带进来。
- **低完整性工作区**：若在仓库内 `dotnet test` 报 testhost `OpenProcess ... 拒绝访问`，改用仓库外的 `git worktree`（如 `C:\Users\11355\Documents\fl-settings-ui`）构建和测试。不要误判为代码失败。

## Review Focus

以下 5 类输入/失败模式最容易被实现者漏掉，每个都在对应任务的测试或手动验收里固定：

1. **标题栏拖动 vs 按钮点击**：拖动必须发生在空白/应用名/标题区域；点歌曲胶囊、实时预览、⋯ 时不能触发拖动。测试 `SettingsWindow.IsInteractiveSource`，并逐按钮手动点击。
2. **取色器的预览与落盘一致**：任何确认路径都必须写入不透明 `#RRGGBB`；取消或点外部关闭不能改配置。测试 `ColorPickerPopup.ToOpaque`，手动验证取消。
3. **新建色草稿在取色期间不能消失**：打开 Popup 会抢焦点；草稿必须保留，取消后焦点回到 HEX 框，正常离开编辑器仍取消草稿。测试焦点策略，手动验证 Popup 路径。
4. **900×600 / 340px 不裁切**：卡片、数值行、自定义色板的两行编辑布局都不能出现横向滚动或裁切。测试 `ScrollHost.Padding` / `RootGrid.Margin`，手动用最小窗口截图。
5. **页签与滚动条**：三个页签必须等宽且没有溢出下拉；右对齐单位/提示不能被 8px 滚动条盖住。测试 `InspectorTabs` 属性与 `ScrollHost` padding，手动滚动到底部检查。

---

### Task 1: 全局关闭数字框上下箭头

**Files:**
- Modify: `src/FloatingLyrics.App/App.xaml`

**Interfaces:**
- Consumes: HandyControl 的 `NumericUpDownBaseStyle` 资源键。
- Produces: App 级 `hc:NumericUpDown` 隐式样式，所有设置数字框不再显示上下箭头。

- [ ] **Step 1: 在 `App.xaml` 的 `</ResourceDictionary.MergedDictionaries>` 之后加隐式样式**

```xml
<Style TargetType="{x:Type hc:NumericUpDown}"
       BasedOn="{StaticResource NumericUpDownBaseStyle}">
    <Setter Property="ShowUpDownButton" Value="False" />
</Style>
```

- [ ] **Step 2: 构建**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 成功，无 XAML 资源解析错误。若启动时报找不到 `NumericUpDownBaseStyle`，改用逐控件回退：在 `AppearancePanel.xaml`、`AnimationPanel.xaml`、`LayoutBar.xaml`、`DiagnosticsFlyout.xaml` 的每个 `hc:NumericUpDown` 上写 `ShowUpDownButton="False"`，并删除这里的隐式样式。

- [ ] **Step 3: 手动验证**

运行应用并打开设置：任意数字框（字号、透明度、描边粗细、颜色取色器的 RGB 框）右侧都不再有上下箭头。

- [ ] **Step 4: 提交**

```powershell
git add src/FloatingLyrics.App/App.xaml
git commit -m "fix: hide numeric updown arrows in settings"
```

---

### Task 2: 标题栏拖动与页签三等分

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs`

**Interfaces:**
- Consumes: `NonClientAreaContent` 的 `Border`（新增 `x:Name="TitleBar"`）、`InspectorTabs`。
- Produces: `internal static bool SettingsWindow.IsInteractiveSource(DependencyObject? source)`；标题栏 `PreviewMouseLeftButtonDown` 处理；`InspectorTabs.IsTabFillEnabled=true`、`ShowOverflowButton=false`。

- [ ] **Step 1: 写失败测试**

在 `SettingsWindowTests` 内新增：

```csharp
[StaFact]
public void TitleBarSource_IgnoresInteractiveControls() => WpfTestHost.Run(() =>
{
    Assert.True(SettingsWindow.IsInteractiveSource(new Button()));
    Assert.True(SettingsWindow.IsInteractiveSource(new TextBox()));
    Assert.True(SettingsWindow.IsInteractiveSource(new Slider()));
    Assert.True(SettingsWindow.IsInteractiveSource(new ComboBox()));
    Assert.False(SettingsWindow.IsInteractiveSource(new TextBlock()));
});

[StaFact]
public void InspectorTabs_AreThreeEqualThirdsWithoutOverflow() => WpfTestHost.Run(() =>
{
    using var fixture = new WindowFixture();
    using var window = fixture.CreateWindow();

    Assert.Equal(3, window.InspectorTabs.Items.Count);
    Assert.True(window.InspectorTabs.IsTabFillEnabled);
    Assert.False(window.InspectorTabs.ShowOverflowButton);
});
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "TitleBarSource_IgnoresInteractiveControls|InspectorTabs_AreThreeEqualThirdsWithoutOverflow"`
Expected: FAIL（`IsInteractiveSource` 不存在，或页签属性为默认值）。

- [ ] **Step 3: 实现**

`SettingsWindow.xaml`：

- 给 `hc:Window.NonClientAreaContent` 的最外层 `Border` 加 `x:Name="TitleBar"` 和 `PreviewMouseLeftButtonDown="OnTitleBarMouseLeftButtonDown"`。
- `InspectorTabs` 增加 `ShowOverflowButton="False"` 和 `IsTabFillEnabled="True"`。

`SettingsWindow.xaml.cs`：

```csharp
private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
{
    if (e.ChangedButton != MouseButton.Left || IsInteractiveSource(e.OriginalSource as DependencyObject))
    {
        return;
    }

    try { DragMove(); }
    catch (InvalidOperationException) { /* 鼠标已释放 */ }
}

internal static bool IsInteractiveSource(DependencyObject? source)
{
    for (var current = source; current is not null; current = ParentOf(current))
    {
        if (current is ButtonBase or TextBoxBase or Slider or ComboBox or MenuItem)
        {
            return true;
        }
    }

    return false;
}

private static DependencyObject? ParentOf(DependencyObject current) =>
    VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
```

需要 `using System.Windows.Controls.Primitives;`、`using System.Windows.Media;`。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2
Expected: PASS。

- [ ] **Step 5: 手动验证**

打开设置窗口：拖空白处、应用名、标题文字都能移动窗口；点歌曲胶囊、实时预览、⋯ 不移动，且各自功能正常。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/SettingsWindow.xaml src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs tests/FloatingLyrics.App.Tests/Settings/SettingsWindowTests.cs
git commit -m "fix: restore settings title bar dragging and equal inspector tabs"
```

---

### Task 3: 外观面板卡片分组与滚动条 gutter

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs`

**Interfaces:**
- Consumes: `ThemeTokens.PanelBackground`、`ThemeTokens.Stroke`。
- Produces: `AppearancePanel.RootGrid`、`AppearancePanel.ScrollHost`、局部 `GroupCardStyle`。

- [ ] **Step 1: 写失败测试**

在 `AppearancePanelTests` 新增：

```csharp
[StaFact]
public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
{
    using var fixture = new PanelFixture();

    Assert.Equal(8, fixture.Panel.RootGrid.Margin.Right);
    Assert.Equal(new Thickness(0, 0, 10, 0), fixture.Panel.ScrollHost.Padding);
    Assert.IsType<Style>(fixture.Panel.FindResource("GroupCardStyle"));
});
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter Layout_UsesCardStyleAndScrollGutter`
Expected: FAIL（`RootGrid` / `ScrollHost` 不存在或 padding 为 0）。

- [ ] **Step 3: 实现**

`AppearancePanel.xaml`：

- 根 `Grid` 命名 `RootGrid`，`Margin` 改为 `16,12,8,12`。
- `ScrollViewer` 命名 `ScrollHost`，增加 `Padding="0,0,10,0"`。
- `GroupHeaderStyle` 的 `Margin` 改为 `0,0,0,6`。
- 新增 `GroupCardStyle`（见设计文档 §6.3）。
- 把 `字体与字号`、`颜色`、`描边与光晕`、`歌词文本` 四组分别包进：

```xml
<Border Style="{StaticResource GroupCardStyle}">
    <StackPanel>
        <TextBlock Text="字体与字号" Style="{StaticResource GroupHeaderStyle}" />
        <!-- 原行原样放这里 -->
    </StackPanel>
</Border>
```

- 行的 8px 间距、Hint、错误提示、`CustomPaletteHost` 全部保留。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 5: 手动验证**

浅色/深色主题下四张白色（深色为深灰）圆角卡片可见；把窗口缩到 900×600，外观面板无横向滚动、行不裁切。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs
git commit -m "feat: group appearance settings into cards"
```

---

### Task 4: 动效面板卡片、删除折叠组

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`

**Interfaces:**
- Consumes: Task 3 的 `GroupCardStyle` 结构（本面板自行复制一份）。
- Produces: `AnimationPanel.RootGrid`、`AnimationPanel.ScrollHost`；三个折叠组变成始终可见的卡片；`UpdateSummaries` / 摘要字段被删除。

- [ ] **Step 1: 写失败测试并删除不可编译的旧测试**

在 `AnimationPanelTests` 删除：

- `CollapsedGroups_StartCollapsedWithNonEmptySummaries`
- `CollapsedGroupSummaries_UpdateWithValues`

新增：

```csharp
[StaFact]
public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
{
    using var fixture = new PanelFixture();

    Assert.Equal(8, fixture.Panel.RootGrid.Margin.Right);
    Assert.Equal(new Thickness(0, 0, 10, 0), fixture.Panel.ScrollHost.Padding);
    Assert.IsType<Style>(fixture.Panel.FindResource("GroupCardStyle"));
});
```

保留 `PerspectiveOff_DisablesDependentRowsAndKeepsTheSwitchUsable` 等联动测试。

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter Layout_UsesCardStyleAndScrollGutter`
Expected: FAIL（字段不存在）。

- [ ] **Step 3: 实现**

`AnimationPanel.xaml`：

- 根 `Grid` 命名 `RootGrid`、`Margin="16,12,8,12"`；`ScrollViewer` 命名 `ScrollHost`、`Padding="0,0,10,0"`。
- 增加 `GroupCardStyle`；`GroupHeaderStyle` 上边距改为 `0,0,0,6`。
- 删除 `ExpanderStyle`、`SummaryStyle`。
- 把 7 个组（入场效果、退场效果、节奏、音乐律动、3D 透视、漂浮与抖动、故障特效）分别包进卡片。
- 删除三个 `Expander` 外壳与 `PerspectiveSummary` / `FloatSummary` / `GlitchSummary`；组内所有行、联动 Hint 原样保留。

`AnimationPanel.xaml.cs`：

- 删除 `UpdateSummaries` 方法、对它的调用、`FormatNumber`（若不再使用）。
- 不改其余 `ApplyConfig` / `UpdateEnabledStates` / 写回逻辑。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FullyQualifiedName~AnimationPanelTests"`
Expected: PASS。

- [ ] **Step 5: 手动验证**

动效面板滚动到 3D 透视、漂浮与抖动、故障特效：三组始终可见、可调，父开关关闭时子行仍按 45% 透明度禁用并显示原因。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs
git commit -m "feat: flatten animation groups into cards"
```

---

### Task 5: 系统面板卡片分组与滚动条 gutter

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml`
- Create: `tests/FloatingLyrics.App.Tests/Settings/SystemPanelTests.cs`

**Interfaces:**
- Consumes: `ThemeTokens.PanelBackground`。
- Produces: `SystemPanel.RootGrid`、`SystemPanel.ScrollHost`、局部 `GroupCardStyle`。

- [ ] **Step 1: 写失败测试**

新建 `SystemPanelTests.cs`：

```csharp
using System.Windows;
using FloatingLyrics.App.Settings.Panels;

namespace FloatingLyrics.App.Tests.Settings;

public class SystemPanelTests
{
    [StaFact]
    public void Layout_UsesCardStyleAndScrollGutter() => WpfTestHost.Run(() =>
    {
        var panel = new SystemPanel();

        Assert.Equal("系统", panel.SectionTitle);
        Assert.Equal(8, panel.RootGrid.Margin.Right);
        Assert.Equal(new Thickness(0, 0, 10, 0), panel.ScrollHost.Padding);
        Assert.IsType<Style>(panel.FindResource("GroupCardStyle"));
    });
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter Layout_UsesCardStyleAndScrollGutter`
Expected: FAIL（`RootGrid` / `ScrollHost` 不存在）。

- [ ] **Step 3: 实现**

`SystemPanel.xaml`：

- 根 `Grid` 命名 `RootGrid`、`Margin="16,12,8,12"`；`ScrollViewer` 命名 `ScrollHost`、`Padding="0,0,10,0"`。
- 增加 `GroupCardStyle`；`GroupHeaderStyle` 上边距改为 `0,0,0,6`。
- 把 `启动与窗口`、`全局热键`、`维护`、`关于` 四组分别包进卡片；组内原内容不变。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 5: 手动验证**

系统面板四张卡片在浅色/深色下正确；900×600 下热键输入框与按钮不裁切。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Panels/SystemPanel.xaml tests/FloatingLyrics.App.Tests/Settings/SystemPanelTests.cs
git commit -m "feat: group system settings into cards"
```

---

### Task 6: 入场效果改为 chip 多选

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs`

**Interfaces:**
- Consumes: Task 4 的 `入场效果` 卡片、现有 `ChipToggleStyle`。
- Produces: `internal enum EntranceEffect { Elastic, Rotate, FlyIn }`；`internal ToggleButton AnimationPanel.EntranceEffectChip(EntranceEffect effect)`。

- [ ] **Step 1: 写失败测试**

在 `AnimationPanelTests` 新增：

```csharp
[StaFact]
public void EntranceChips_ReflectConfigAndWriteAllThree() => WpfTestHost.Run(() =>
{
    using var fixture = new PanelFixture();

    Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.Elastic).IsChecked);
    Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.Rotate).IsChecked);
    Assert.True(fixture.Panel.EntranceEffectChip(EntranceEffect.FlyIn).IsChecked);

    var rotate = fixture.Panel.EntranceEffectChip(EntranceEffect.Rotate);
    rotate.IsChecked = false;
    rotate.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, rotate));

    Assert.False(fixture.Config.Current.Animation.Rotate);
    Assert.True(fixture.Config.Current.Animation.Elastic);
    Assert.True(fixture.Config.Current.Animation.FlyIn);
});

[StaFact]
public void EntranceChips_AllowAllOff() => WpfTestHost.Run(() =>
{
    using var fixture = new PanelFixture();

    foreach (var effect in new[] { EntranceEffect.Elastic, EntranceEffect.Rotate, EntranceEffect.FlyIn })
    {
        var chip = fixture.Panel.EntranceEffectChip(effect);
        chip.IsChecked = false;
        chip.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, chip));
    }

    var animation = fixture.Config.Current.Animation;
    Assert.False(animation.Elastic);
    Assert.False(animation.Rotate);
    Assert.False(animation.FlyIn);
});
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "EntranceChips"`
Expected: FAIL（枚举/方法不存在）。

- [ ] **Step 3: 实现**

`AnimationPanel.xaml`：

- 删除「入场效果」下的三个开关 `Grid`，改为 `<WrapPanel x:Name="EntranceEffectChips" Margin="0,0,0,4" />`。

`AnimationPanel.xaml.cs`：

- 新增：

```csharp
internal enum EntranceEffect { Elastic, Rotate, FlyIn }
```

- 在构造函数里用 `ChipToggleStyle` 创建三个 chip（`Content` 分别为弹性缩放/旋转/飞入，`Tag` 为枚举），`Click += OnEntranceChipClick`，加入 `_entranceChips` 字典。
- `ApplyConfig` 中同步三个 chip 的 `IsChecked`。
- `OnEntranceChipClick` 将对应布尔值写回 `Animation.Elastic/Rotate/FlyIn`；不限制全关。
- 删除 `ElasticToggle/RotateToggle/FlyInToggle` 的事件订阅、写回分支、`OnToggleChanged` 中对应 case。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 5: 手动验证**

入场 chip 与退场 chip 外观一致；三个任意组合、全关都能保存并在舞台上生效。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml src/FloatingLyrics.App/Settings/Panels/AnimationPanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/AnimationPanelTests.cs
git commit -m "feat: use chips for entrance effects"
```

---

### Task 7: 可视化取色器组件与单色/描边色入口

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/ColorPickerPopup.cs`
- Modify: `src/FloatingLyrics.App/Settings/Controls/ColorField.cs`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/ColorPickerPopupTests.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs`

**Interfaces:**
- Consumes: `hc:ColorPicker`（HandyControl 3.5.2）、`ColorHex`、`ThemeTokens`。
- Produces:
  - `internal sealed class ColorPickerPopup : IDisposable`
  - `event EventHandler<Color>? Confirmed`
  - `event EventHandler? Canceled`
  - `void Open(Color current, FrameworkElement target)`
  - `void Close()`
  - `internal static Color ToOpaque(Color color)`
  - `ColorField(TextBox hexBox, Panel swatchPanel, TextBlock errorText, Button? previewButton = null)`
  - `internal void ColorField.ApplyPickedColor(Color color)`
  - `AppearancePanel.SingleColorPreview`、`AppearancePanel.OutlineColorPreview`

- [ ] **Step 1: 写失败测试**

`ColorPickerPopupTests.cs`：

```csharp
[Fact]
public void ToOpaque_StripsAlpha()
{
    var source = Color.FromArgb(0x80, 0x12, 0x34, 0x56);

    Assert.Equal(Color.FromRgb(0x12, 0x34, 0x56), ColorPickerPopup.ToOpaque(source));
}
```

`ColorFieldTests` 新增：

```csharp
[StaFact]
public void ApplyPickedColor_RaisesAndUpdatesPreview() => WpfTestHost.Run(() =>
{
    var hex = new TextBox();
    var swatches = new WrapPanel();
    var error = new TextBlock { Visibility = Visibility.Collapsed };
    var preview = new Button();
    var field = new ColorField(hex, swatches, error, preview);
    Color? raised = null;
    field.ColorChanged += (_, color) => raised = color;

    field.ApplyPickedColor(Color.FromRgb(0x11, 0x22, 0x33));

    Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), raised);
    Assert.Equal("#112233", hex.Text);
    var brush = Assert.IsType<SolidColorBrush>(preview.Background);
    Assert.Equal(Color.FromRgb(0x11, 0x22, 0x33), brush.Color);
});
```

`AppearancePanelTests` 新增：

```csharp
[StaFact]
public void ColorRows_ExposePreviewButtons() => WpfTestHost.Run(() =>
{
    using var fixture = new PanelFixture();

    fixture.Config.Update(config => config.Appearance.SingleColor = "#FF0000");

    Assert.NotNull(fixture.Panel.SingleColorPreview);
    Assert.NotNull(fixture.Panel.OutlineColorPreview);
    var brush = Assert.IsType<SolidColorBrush>(fixture.Panel.SingleColorPreview.Background);
    Assert.Equal(Color.FromRgb(0xFF, 0, 0), brush.Color);
});
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "ToOpaque|ApplyPickedColor|ColorRows_ExposePreviewButtons"`
Expected: FAIL（类型/成员不存在）。

- [ ] **Step 3: 实现 `ColorPickerPopup`**

`ColorPickerPopup.cs` 内放 `ColorPickerPopup` 与 `SettingsColorPicker : HandyControl.Controls.ColorPicker`：

- 懒创建 `Popup` + `SettingsColorPicker`；Popup 配置见设计文档 §6.5.1。
- Popup 内容：外层 `Border`（`ThemeTokens.PanelBackground`、圆角 6、1px `Stroke`）内是「颜色按 #RRGGBB 保存」说明 + picker。
- `Open`：设置 `PlacementTarget`、`SelectedBrush = new SolidColorBrush(ToOpaque(current))`，打开 Popup。
- `SettingsColorPicker.OnApplyTemplate`：隐藏 `PART_SliderOpacity`，隐藏 `PART_PanelRgb` 的第 4 个（A）子元素。
- 监听 `SelectedColorChanged`：alpha != 255 时用 `Color.FromRgb` 重设，`_syncing` 防递归。
- `Confirmed` 事件：取 `ToOpaque(picker.SelectedBrush.Color)`，关闭 Popup，触发 `Confirmed`。
- `Canceled` / Popup 外部关闭：触发 `Canceled`，不写配置。
- `ToOpaque(Color)`：`Color.FromRgb(color.R, color.G, color.B)`。

- [ ] **Step 4: 实现 `ColorField` 与外观面板入口**

`ColorField.cs`：

- 构造函数新增可选 `Button? previewButton`；创建 `ColorPickerPopup`（懒创建 picker，但 popup 对象可以构造为 null 直到首次点击），订阅 `Confirmed`。
- 预览按钮点击 → `_picker.Open(_selectedColor, previewButton)`。
- `RefreshUi()` 更新 `previewButton.Background` 与 ToolTip。
- `ApplyPickedColor(Color)` 走 `ApplyUserColor`（与预设/HEX 同一条 `ColorChanged`）。
- 新增 `Dispose()` 关闭 popup；`AppearancePanel.Dispose` 调用两个 ColorField 的 Dispose。

`AppearancePanel.xaml`：

- 增加 `ColorPreviewButtonStyle`（设计文档 §6.5.2）。
- 单色行、描边颜色行改成「预览按钮 + HEX 输入框」两列；按钮命名 `SingleColorPreview` / `OutlineColorPreview`。

`AppearancePanel.xaml.cs`：

- 构造 `ColorField` 时传入两个预览按钮。

- [ ] **Step 5: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 6: 手动验证**

单色、描边颜色两处点击预览按钮弹出取色器；拖动取色区/色相条、HEX、RGB、吸管都能改变颜色；确认后舞台立即更新；取消后颜色不变；透明度滑杆不存在。

- [ ] **Step 7: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Controls/ColorPickerPopup.cs src/FloatingLyrics.App/Settings/Controls/ColorField.cs src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml src/FloatingLyrics.App/Settings/Panels/AppearancePanel.xaml.cs tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs tests/FloatingLyrics.App.Tests/Settings/ColorPickerPopupTests.cs tests/FloatingLyrics.App.Tests/Settings/AppearancePanelTests.cs
git commit -m "feat: add visual color picker for lyric colors"
```

---

### Task 8: 自定义色板两行布局与取色器接入

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Controls/PaletteEditorView.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/PaletteEditorTests.cs`

**Interfaces:**
- Consumes: Task 7 的 `ColorPickerPopup`、`ColorHex`、`SettingsSession`。
- Produces:
  - `internal bool PaletteEditorView.ApplyPickedColor(int? index, Color color, TextBlock? error = null)`
  - `internal static bool PaletteEditorView.ShouldHandleFocusLoss(bool pickerOpen)`

- [ ] **Step 1: 写失败测试**

`PaletteEditorTests` 新增：

```csharp
[Fact]
public void FocusLoss_IsSuppressedWhilePickerIsOpen()
{
    Assert.False(PaletteEditorView.ShouldHandleFocusLoss(pickerOpen: true));
    Assert.True(PaletteEditorView.ShouldHandleFocusLoss(pickerOpen: false));
}

[StaFact]
public void ApplyPickedColor_AddsAndUpdatesTheCustomPalette() => WpfTestHost.Run(() =>
{
    using var fixture = new ViewFixture();

    Assert.True(fixture.View.ApplyPickedColor(null, Color.FromRgb(0x11, 0x22, 0x33)));
    Assert.Equal(new[] { "#112233" }, fixture.Config.Current.Appearance.CustomPalette);

    Assert.True(fixture.View.ApplyPickedColor(0, Color.FromRgb(0xFF, 0x00, 0x00)));
    Assert.Equal(new[] { "#FF0000" }, fixture.Config.Current.Appearance.CustomPalette);
});
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter "FocusLoss_IsSuppressed|ApplyPickedColor_AddsAndUpdates"`
Expected: FAIL（成员不存在）。

- [ ] **Step 3: 实现布局与取色**

`PaletteEditorView.CreateColorEditor`：

- 第一行：预览按钮 + HEX 输入框（`Grid` 或 `DockPanel`）；
- 第二行：12 个预设色块的 `WrapPanel`；
- 第三行：错误提示。
- 预览按钮点击 → 记录 `_pickerIndex` / `_pickerBox` / `_pickerError`，设 `_pickerOpen=true`，调用 `_picker.Open(current, previewButton)`。
- `Confirmed` → `_pickerOpen=false`，`ApplyPickedColor(index, color, error)`。
- `Canceled` → `_pickerOpen=false`，`Keyboard.Focus(box)`。
- `Render()` / `RenderExpanded()` 先关闭 picker；`Dispose` 关闭 picker。
- `box.LostKeyboardFocus`：`if (!ShouldHandleFocusLoss(_pickerOpen)) return;` 放在最前面（`_rendering`/`_disposed` 检查之后）。
- `ApplyPickedColor`：`index is int i` → `TryUpdateColor(i, hex)`；否则 `TryAddColor(hex)`；失败时用 `error` 显示重复色提示（可在现有错误文案中复用 `DuplicateMessage`）。

- [ ] **Step 4: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 5: 手动验证**

- 自定义色板展开行在 380px / 340px 下都不裁切，预设色块自动换行。
- 新建色时点预览打开取色器，草稿不消失；取消后焦点回到 HEX 框；确认后新颜色加入色板。
- 编辑已有色时确认取色，色板更新且编辑行仍在。

- [ ] **Step 6: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Controls/PaletteEditorView.xaml.cs tests/FloatingLyrics.App.Tests/Settings/PaletteEditorTests.cs
git commit -m "feat: add color picker to custom palette editor"
```

---

### Task 9: 拓扑标签与虚线落点框

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Stage/MonitorTopology.cs`
- Modify: `src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/MonitorTopologyTests.cs`

**Interfaces:**
- Consumes: 现有 `MonitorTopology.HintFor`。
- Produces: `internal static Rect MonitorTopology.InsetHint(Rect hint, double boxWidth, double boxHeight, double inset)`。

- [ ] **Step 1: 写失败测试**

在 `MonitorTopologyTests` 新增：

```csharp
[Fact]
public void InsetHint_ShiftsTopLeftInsideTheBox()
{
    var result = MonitorTopology.InsetHint(new Rect(0, 0, 40, 10), 100, 40, 1);

    Assert.Equal(new Rect(1, 1, 40, 10), result);
}

[Fact]
public void InsetHint_ShiftsBottomRightInsideTheBox()
{
    var result = MonitorTopology.InsetHint(new Rect(60, 30, 40, 10), 100, 40, 1);

    Assert.Equal(new Rect(59, 29, 40, 10), result);
}

[Fact]
public void InsetHint_ClampsRectLargerThanTheBox()
{
    var result = MonitorTopology.InsetHint(new Rect(0, 0, 200, 100), 100, 40, 1);

    Assert.Equal(new Rect(1, 1, 98, 38), result);
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test tests/FloatingLyrics.App.Tests --filter InsetHint`
Expected: FAIL（方法不存在）。

- [ ] **Step 3: 实现纯函数**

在 `MonitorTopology` 加：

```csharp
public static Rect InsetHint(Rect hint, double boxWidth, double boxHeight, double inset)
{
    if (hint.Width <= 0 || hint.Height <= 0 || boxWidth <= 0 || boxHeight <= 0)
    {
        return hint;
    }

    var width = Math.Min(hint.Width, Math.Max(0, boxWidth - inset * 2));
    var height = Math.Min(hint.Height, Math.Max(0, boxHeight - inset * 2));
    var maxX = Math.Max(inset, boxWidth - inset - width);
    var maxY = Math.Max(inset, boxHeight - inset - height);

    return new Rect(
        Math.Clamp(hint.X, inset, maxX),
        Math.Clamp(hint.Y, inset, maxY),
        width,
        height);
}
```

- [ ] **Step 4: 视图调整**

`MonitorTopologyView.xaml`：

- Grid 子元素顺序改为「虚线 `Canvas` 在前，标签药丸在后」。
- 标签药丸放左下角（`VerticalAlignment="Bottom"`），背景 `ThemeTokens.PanelBackground`、圆角 3、`Padding="4,2"`、`Margin="4"`。
- `Rectangle` 的 `StrokeThickness="1.5"`、`StrokeDashArray="4 2"`、`Fill="#336E9BFF"`。

`MonitorTopologyView.xaml.cs`：

- `Refresh()` 构造 item 时对启用的 hint 调用 `MonitorTopology.InsetHint(hint, box.Bounds.Width, box.Bounds.Height, 1)`。
- `TooltipFor` 追加「虚线框为歌词落点示意」。

- [ ] **Step 5: 运行测试确认通过**

Run: 同 Step 2 → PASS。

- [ ] **Step 6: 手动验证**

拓扑中虚线框四边完整、不压左下角标签；点击主屏/副屏切换启用状态正常；浅色/深色主题下标签清晰。

- [ ] **Step 7: 提交**

```powershell
git add src/FloatingLyrics.App/Settings/Stage/MonitorTopology.cs src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml src/FloatingLyrics.App/Settings/Stage/MonitorTopologyView.xaml.cs tests/FloatingLyrics.App.Tests/Settings/MonitorTopologyTests.cs
git commit -m "fix: keep topology placement hint inside its monitor"
```

---

### Task 10: 全量验证与视觉验收

**Files:**
- 无新增文件；若发现问题，回到对应任务修复。

- [ ] **Step 1: 在仓库外工作区构建与全量测试**

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```

Expected: 全部通过。若仓库内 testhost 被拒绝访问，使用 `C:\Users\11355\Documents\fl-settings-ui` 等仓库外 `git worktree` 执行。

- [ ] **Step 2: 1000×700 与 900×600 视觉检查**

运行应用 → 打开设置，逐项确认：

- 标题栏可拖；胶囊/实时预览/⋯ 点击正常。
- 三个页签等宽、无下拉箭头。
- 四张外观卡片、七张动效卡片、四张系统卡片（浅色白、深色灰）。
- 所有数字框无上下箭头。
- 单色/描边/自定义色板三处取色器可用；取消不写、确认写 `#RRGGBB`。
- 入场 chip 可全关；退场至少保留一个。
- 3D/漂浮/故障三组始终可见。
- 拓扑虚线框完整、标签不压线。
- 滚动到底部，滚动条不压单位/提示文字。
- 900×600 下无横向滚动、无裁切。

- [ ] **Step 3: 记录未验证项**

如果某项因环境无法验证（例如吸管在无桌面会话下不可用），在任务总结中明确写出，不要声称通过。

- [ ] **Step 4: 提交修复（仅当 Step 2 发现问题）**

```powershell
git add <修复的文件>
git commit -m "fix: address settings UI verification findings"
```

---

## Self-Review

**1. Spec coverage:** 设计 §6.1→Task 2，§6.2→Task 2，§6.3→Tasks 3/4/5，§6.4→Task 1，§6.5→Tasks 7/8，§6.6→Task 6，§6.7→Task 4，§6.8→Task 9，§6.9→Tasks 3/4/5 + 右外边距 8，§7→Tasks 1-10。设计 D11（右外边距 8）在 Tasks 3/4/5 的 `RootGrid` 中落地。

**2. Step scan:** 每个任务有失败测试（或明确的视觉验收）、实现、通过验证、提交；没有 TBD 或“处理边界情况”这类空步骤。

**3. Type consistency:** `EntranceEffect`、`ColorPickerPopup.ToOpaque`、`ColorField.ApplyPickedColor`、`PaletteEditorView.ApplyPickedColor`、`MonitorTopology.InsetHint` 的签名在各任务中一致；`ScrollHost`/`RootGrid` 命名一致。

**4. Review Focus:** 5 条均有对应测试或手动验收：标题栏→Task 2，不透明取色→Task 7，草稿焦点→Task 8，340px→Tasks 3/5/8 + Task 10，页签/滚动条→Tasks 2/3/4/5 + Task 10。

**5. Proportion:** 计划只列接口、测试断言和关键实现决策，未展开完整 XAML/方法体；实现细节以设计文档为准。
