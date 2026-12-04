# WPF-UI 设置程序重构 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 用 lepoco/WPF-UI 4.3.0 重写 FloatingLyrics 设置窗口，删除全部自绘控件与自绘主题，同时保持所有设置项、配置写入、热键校验和每页重置范围不变。

**Architecture:** 先加包和主题资源，再把 5 个设置页逐个换成 WPF-UI 控件（旧窗口外壳暂时保留，保证每步可运行），然后把页头/恢复默认/反馈下沉到页面基类，最后换成 `FluentWindow` + `NavigationView` + 页面 provider，并删除旧控件和 `Theme.xaml`。

**Tech Stack:** .NET 10 WPF、WPF-UI 4.3.0、xUnit + Xunit.StaFact。

**Spec:** `docs/superpowers/specs/2026-12-04-wpfui-settings-refactor-design.md`

## Global Constraints

- 目标框架 `net10.0-windows10.0.19041.0`，x64，单文件发布；WPF-UI 4.3.0 是唯一新增 UI 依赖。
- 不引入 MVVM 框架、DI 容器或其它 UI 库。
- 不再出现自定义 `ControlTemplate`；可见控件全部来自 WPF-UI 或原生 WPF + WPF-UI 隐式样式。
- 跟随系统浅/深主题与系统强调色；Win11 用 Mica，Win10 回退纯色背景。
- 保持 5 个页面、全部配置字段、中文文案、热键校验/回滚和 `SettingsResetScopes` 的现有语义。
- 保留 `ColorHex`、`HotkeyEditState`、`HotkeyLoadPolicy`、`SettingsResetScopes` 及测试；删除 `ColorHsv`、`SliderStep` 及测试。
- 每个提交信息用 conventional commit，并以下列行结尾：

```text
Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
```

## Review Focus

1. **纯键盘操作**：Tab 顺序、热键捕获（修饰键/裸键/Esc/Backspace/Tab）、颜色 HEX 回车/Esc、对话框按钮——Task 3、4 的 STA 测试和 Task 7–11 的手工检查覆盖。
2. **系统主题/强调色在窗口打开时变化**：所有页面文字与控件保持可读，监听正确注销——Task 12 的手工检查覆盖。
3. **关闭再打开设置的生命周期**：不重复订阅 `ConfigService.Changed`、不残留播放页定时器/主题监听——Task 7、12 的日志与重复开关检查覆盖。
4. **最小窗口宽度与高 DPI**：`CardControl` 行、长显示器标签、色块换行不截断——Task 8、10、12 在 900px 和 150%/200% DPI 下检查。
5. **非法/边界输入**：错误 HEX、裸热键、超范围数字不写坏配置——Task 3、4 的测试和 Task 7–11 的手工检查覆盖。

---

### Task 1: 添加 WPF-UI 依赖与全局主题初始化

**Files:**
- Modify: `src/FloatingLyrics.App/FloatingLyrics.App.csproj`
- Modify: `src/FloatingLyrics.App/App.xaml`
- Modify: `src/FloatingLyrics.App/App.xaml.cs:54-75`

**Interfaces:**
- Consumes: 无。
- Produces: App 级 WPF-UI 资源字典与系统主题初始化，后续所有 `ui:` 控件依赖它。

- [ ] **Step 1: 在 csproj 增加包引用**

```xml
<ItemGroup>
  <PackageReference Include="WPF-UI" Version="4.3.0" />
</ItemGroup>
```

- [ ] **Step 2: 在 App.xaml 合并 WPF-UI 资源**

```xml
<Application x:Class="FloatingLyrics.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
             ShutdownMode="OnExplicitShutdown">
    <Application.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <ui:ThemesDictionary Theme="Dark" />
                <ui:ControlsDictionary />
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Application.Resources>
</Application>
```

- [ ] **Step 3: 在 App.OnStartup 应用系统主题**

在 `base.OnStartup(e);` 之后、创建任何窗口之前加入：

```csharp
Wpf.Ui.Appearance.ApplicationThemeManager.ApplySystemTheme();
```

- [ ] **Step 4: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: `Build succeeded`，0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 5: 手工冒烟**

启动应用，通过托盘菜单「设置」或再次启动 exe 打开设置窗口。确认设置窗口仍能打开，托盘菜单和任务栏小组件外观无变化。此时旧自绘主题仍在，WPF-UI 只是作为资源就位。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/FloatingLyrics.App.csproj src/FloatingLyrics.App/App.xaml src/FloatingLyrics.App/App.xaml.cs
git commit -m "$(cat <<'EOF'
feat(settings): add WPF-UI dependency and theme bootstrap

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 2: 提取热键格式化纯逻辑

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/HotkeyFormat.cs`
- Modify: `src/FloatingLyrics.App/Settings/Controls/HotkeyBox.xaml.cs:204-300`
- Test: `tests/FloatingLyrics.App.Tests/Settings/HotkeyFormatTests.cs`

**Interfaces:**
- Consumes: 无。
- Produces:
  - `internal static class HotkeyFormat`
  - `public static string? BuildCombination(ModifierKeys modifiers, Key key)`
  - `public static string? KeyToken(Key key)`

- [ ] **Step 1: 写失败测试**

```csharp
using System.Windows.Input;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class HotkeyFormatTests
{
    [Fact]
    public void BuildCombination_UsesCtrlAltShiftWinOrder()
    {
        var modifiers = ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows;
        Assert.Equal("Ctrl+Alt+Shift+Win+L", HotkeyFormat.BuildCombination(modifiers, Key.L));
    }

    [Fact]
    public void BuildCombination_MapsDigitKeysToPlainDigits()
    {
        Assert.Equal("Ctrl+1", HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.D1));
    }

    [Fact]
    public void BuildCombination_ReturnsNullForUnstorableKeys()
    {
        Assert.Null(HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.ImeProcessed));
        Assert.Null(HotkeyFormat.BuildCombination(ModifierKeys.Control, Key.None));
    }

    [Fact]
    public void BuildCombination_WithoutModifiersStillReturnsTheKeyToken()
    {
        Assert.Equal("L", HotkeyFormat.BuildCombination(ModifierKeys.None, Key.L));
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~HotkeyFormatTests`
Expected: 编译失败或测试失败，`HotkeyFormat` 不存在。

- [ ] **Step 3: 实现 HotkeyFormat 并让 HotkeyBox 委托**

把 `HotkeyBox.xaml.cs` 中的 `BuildCombination` 和 `KeyToken` 原样移到 `HotkeyFormat`，格式化顺序保持 Ctrl、Alt、Shift、Win；`HotkeyBox.BuildCombination` 改为一行 `=> HotkeyFormat.BuildCombination(modifiers, key);`，删除 `HotkeyBox.KeyToken`。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~HotkeyFormatTests`
Expected: 全部通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Controls/HotkeyFormat.cs src/FloatingLyrics.App/Settings/Controls/HotkeyBox.xaml.cs tests/FloatingLyrics.App.Tests/Settings/HotkeyFormatTests.cs
git commit -m "$(cat <<'EOF'
refactor(settings): extract hotkey formatting

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 3: 新增 HotkeyField 辅助类

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/HotkeyField.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/HotkeyFieldTests.cs`

**Interfaces:**
- Consumes: `HotkeyFormat`、`HotkeyEditState`。
- Produces:

```csharp
internal sealed class HotkeyField
{
    public HotkeyField(TextBox box, TextBlock errorText, string accessibleName);
    public string Combination { get; set; }   // 外部赋值清除 dirty，不触发事件
    public bool IsDirty { get; }
    public bool HasError { get; set; }
    public event EventHandler<string>? CombinationChanged;
    public void ClearDirty();
    internal bool HandleKey(Key key, ModifierKeys modifiers); // 返回是否已处理
}
```

- [ ] **Step 1: 写失败测试（STA）**

```csharp
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class HotkeyFieldTests
{
    private static (HotkeyField Field, TextBox Box, TextBlock Error) Create()
    {
        var box = new TextBox();
        var error = new TextBlock { Visibility = Visibility.Collapsed };
        return (new HotkeyField(box, error, "测试热键"), box, error);
    }

    [StaFact]
    public void ExternalCombination_UpdatesTextAndClearsDirty()
    {
        var (field, box, _) = Create();
        field.Combination = "Ctrl+Alt+L";
        Assert.Equal("Ctrl+Alt+L", box.Text);
        Assert.False(field.IsDirty);
    }

    [StaFact]
    public void Capture_WithModifier_SetsCombinationMarksDirtyAndRaises()
    {
        var (field, _, _) = Create();
        string? raised = null;
        field.CombinationChanged += (_, value) => raised = value;

        Assert.True(field.HandleKey(Key.L, ModifierKeys.Control | ModifierKeys.Alt));

        Assert.Equal("Ctrl+Alt+L", field.Combination);
        Assert.True(field.IsDirty);
        Assert.Equal("Ctrl+Alt+L", raised);
    }

    [StaFact]
    public void Capture_BareKey_FlagsErrorAndKeepsValue()
    {
        var (field, _, error) = Create();
        field.Combination = "Ctrl+Alt+L";

        Assert.True(field.HandleKey(Key.K, ModifierKeys.None));

        Assert.Equal("Ctrl+Alt+L", field.Combination);
        Assert.True(field.HasError);
        Assert.Equal(Visibility.Visible, error.Visibility);
    }

    [StaFact]
    public void Escape_ClearsCombination()
    {
        var (field, _, _) = Create();
        field.Combination = "Ctrl+Alt+L";

        Assert.True(field.HandleKey(Key.Escape, ModifierKeys.None));

        Assert.Equal(string.Empty, field.Combination);
        Assert.False(field.HasError);
    }

    [StaFact]
    public void Backspace_RemovesTheLastToken()
    {
        var (field, _, _) = Create();
        field.Combination = "Ctrl+Alt+L";

        Assert.True(field.HandleKey(Key.Back, ModifierKeys.None));

        Assert.Equal("Ctrl+Alt", field.Combination);
    }

    [StaFact]
    public void UnmodifiedTab_IsNotHandled()
    {
        var (field, _, _) = Create();
        Assert.False(field.HandleKey(Key.Tab, ModifierKeys.None));
    }

    [StaFact]
    public void ClearDirty_ResetsTheFlag()
    {
        var (field, _, _) = Create();
        field.HandleKey(Key.L, ModifierKeys.Control);
        Assert.True(field.IsDirty);
        field.ClearDirty();
        Assert.False(field.IsDirty);
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~HotkeyFieldTests`
Expected: 编译失败，`HotkeyField` 不存在。

- [ ] **Step 3: 实现 HotkeyField**

实现要点：

- 构造函数保存 `TextBox`（可接受 `ui:TextBox`，因为它派生自 `System.Windows.Controls.TextBox`；若编译不兼容，参数改为 `Wpf.Ui.Controls.TextBox`）、错误 `TextBlock` 和名称；设置 `box.IsReadOnly = true`、`box.PlaceholderText = "点击后按下组合键"`、`AutomationProperties.Name` 和 HelpText。
- 订阅 `PreviewKeyDown`、`GotKeyboardFocus`、`LostKeyboardFocus`；`PreviewKeyDown` 把 `Key.System` 映射为 `e.SystemKey`，再调用 `HandleKey(key, Keyboard.Modifiers)`，返回 true 时 `e.Handled = true`。
- `HandleKey` 规则：修饰键本身返回 true 但不改值；`Escape` 清空并清错误；`BackSpace` 删除最后一个 `+` token，剩余不足“修饰键+键”时清空；裸 `Tab`/`Shift+Tab` 返回 false；`Key.None` 返回 true 不改值；无修饰键的有效键设 `HasError=true` 并返回 true；有修饰键时用 `HotkeyFormat.BuildCombination`，成功则 `SetFromUser`（标记 dirty、刷新文本、触发事件）并清错误。
- `Combination` 外部 setter：值变化时设置文本、`_editState.SetExternalValue()`，不触发事件；`ClearDirty()` 直接调 `SetExternalValue`。
- `HasError` setter 切换 `errorText.Visibility`。
- 复用 `HotkeyEditState`，不要复制 dirty 逻辑。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~HotkeyFieldTests`
Expected: 全部通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Controls/HotkeyField.cs tests/FloatingLyrics.App.Tests/Settings/HotkeyFieldTests.cs
git commit -m "$(cat <<'EOF'
feat(settings): add HotkeyField helper

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 4: 新增 ColorField 辅助类

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/ColorField.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs`

**Interfaces:**
- Consumes: `ColorHex`。
- Produces:

```csharp
internal sealed class ColorField
{
    public ColorField(TextBox hexBox, Panel swatchPanel, TextBlock errorText);
    public Color SelectedColor { get; set; }  // 外部赋值只刷新 UI，不触发事件
    public event EventHandler<Color>? ColorChanged;
    internal static IReadOnlyList<string> Presets { get; }
    internal bool CommitHexText();            // 回车/失焦时调用，返回是否成功
}
```

- [ ] **Step 1: 写失败测试（STA）**

```csharp
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FloatingLyrics.App.Settings.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class ColorFieldTests
{
    private static (ColorField Field, TextBox Hex, WrapPanel Swatches, TextBlock Error) Create()
    {
        var hex = new TextBox();
        var swatches = new WrapPanel();
        var error = new TextBlock { Visibility = Visibility.Collapsed };
        return (new ColorField(hex, swatches, error), hex, swatches, error);
    }

    [StaFact]
    public void Presets_HasTwelveEntriesIncludingTheBrandPink()
    {
        Assert.Equal(12, ColorField.Presets.Count);
        Assert.Contains("#FF6B9A", ColorField.Presets);
    }

    [StaFact]
    public void ExternalSelectedColor_UpdatesHexWithoutRaising()
    {
        var (field, hex, swatches, _) = Create();
        var raised = false;
        field.ColorChanged += (_, _) => raised = true;

        field.SelectedColor = Colors.Red;

        Assert.Equal("#FF0000", hex.Text);
        Assert.False(raised);
        Assert.Equal(12, swatches.Children.Count);
    }

    [StaFact]
    public void CommitHexText_ParsesAndFormatsAndRaises()
    {
        var (field, hex, _, error) = Create();
        Color? raised = null;
        field.ColorChanged += (_, color) => raised = color;

        hex.Text = "12abEF";
        Assert.True(field.CommitHexText());

        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0xEF), field.SelectedColor);
        Assert.Equal("#12ABEF", hex.Text);
        Assert.Equal(Color.FromRgb(0x12, 0xAB, 0xEF), raised);
        Assert.Equal(Visibility.Collapsed, error.Visibility);
    }

    [StaFact]
    public void CommitHexText_InvalidValueShowsErrorAndKeepsColor()
    {
        var (field, hex, _, error) = Create();
        field.SelectedColor = Colors.White;

        hex.Text = "zzzzzz";
        Assert.False(field.CommitHexText());

        Assert.Equal(Colors.White, field.SelectedColor);
        Assert.Equal(Visibility.Visible, error.Visibility);
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~ColorFieldTests`
Expected: 编译失败，`ColorField` 不存在。

- [ ] **Step 3: 实现 ColorField**

实现要点：

- `Presets` 保持现有 12 个值：`#FFFFFF`、`#F2F5F9`、`#FFD166`、`#FF8A5C`、`#FF6B9A`、`#E85D75`、`#7BD88F`、`#66D9C8`、`#4FC3F7`、`#7C9CFF`、`#B58CFF`、`#9AA4B2`。
- 构造函数清空并重建 `swatchPanel`：每个预设一个 `Wpf.Ui.Controls.Button`，`Width=26`、`Height=26`、`Padding=0`、`Appearance=ControlAppearance.Transparent`、`ToolTip=hex`，内容是一个 `Border { Background = brush, CornerRadius = 4, Width = 22, Height = 22 }`；`AutomationProperties.SetName(button, $"颜色 {hex}")`；点击调用 `ApplyUserColor`。
- `hexBox` 订阅 `KeyDown`（Enter 提交、Escape 恢复当前值）和 `LostKeyboardFocus`（提交）；`CommitHexText` 用 `ColorHex.TryParse`，成功则格式化并 `ApplyUserColor`，失败只显示错误、不改变颜色。
- `SelectedColor` setter 刷新 `hexBox.Text`、清错误、刷新预设选中状态（可选：只更新 ToolTip/无选中环）；不触发事件。
- `ApplyUserColor` 设置 `SelectedColor` 并触发 `ColorChanged`。
- 不创建自定义控件/模板；只用标准 Button、Border、TextBox、TextBlock。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~ColorFieldTests`
Expected: 全部通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Controls/ColorField.cs tests/FloatingLyrics.App.Tests/Settings/ColorFieldTests.cs
git commit -m "$(cat <<'EOF'
feat(settings): add ColorField helper

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 5: 新增 NumericField 辅助类

**Files:**
- Create: `src/FloatingLyrics.App/Settings/Controls/NumericField.cs`
- Test: `tests/FloatingLyrics.App.Tests/Settings/NumericFieldTests.cs`

**Interfaces:**
- Consumes: WPF `Slider`、`Wpf.Ui.Controls.NumberBox`。
- Produces: `internal static class NumericField { public static void Wire(Slider slider, NumberBox box); }`

- [ ] **Step 1: 写失败测试（STA）**

```csharp
using System.Windows.Controls;
using FloatingLyrics.App.Settings.Controls;
using Wpf.Ui.Controls;

namespace FloatingLyrics.App.Tests.Settings;

public class NumericFieldTests
{
    [StaFact]
    public void Wire_SyncsBothDirections()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10 };
        var box = new NumberBox { Minimum = 0, Maximum = 10 };
        NumericField.Wire(slider, box);

        slider.Value = 5;
        Assert.Equal(5, box.Value);

        box.Value = 7;
        Assert.Equal(7, slider.Value);
    }

    [StaFact]
    public void Wire_AllowsNullBoxValueWithoutChangingSlider()
    {
        var slider = new Slider { Minimum = 0, Maximum = 10, Value = 3 };
        var box = new NumberBox { Minimum = 0, Maximum = 10 };
        NumericField.Wire(slider, box);

        box.Value = null;

        Assert.Equal(3, slider.Value);
    }
}
```

- [ ] **Step 2: 运行测试确认失败**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~NumericFieldTests`
Expected: 编译失败，`NumericField` 不存在。

- [ ] **Step 3: 实现 NumericField**

用两个事件处理器做双向同步，`double` 与 `double?` 之间加 `1e-9` 容差和重入守卫；`box.Value == null` 时不改 slider。`Wire` 只连接事件，不设置范围（范围由页面 XAML 同时设置）。

- [ ] **Step 4: 运行测试确认通过**

Run: `dotnet test FloatingLyrics.sln -c Debug --filter FullyQualifiedName~NumericFieldTests`
Expected: 全部通过。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Controls/NumericField.cs tests/FloatingLyrics.App.Tests/Settings/NumericFieldTests.cs
git commit -m "$(cat <<'EOF'
feat(settings): add NumericField sync helper

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 6: 页面基类、页头与恢复默认

**Files:**
- Create: `src/FloatingLyrics.App/Settings/SettingsPageBase.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml/.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml/.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml/.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml/.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml/.cs`

**Interfaces:**
- Consumes: `ui:MessageBox`、`SettingsResetScopes`、`ConfigService`。
- Produces:

```csharp
public abstract class SettingsPageBase : UserControl
{
    protected SettingsPageBase(ConfigService config, Action<string, bool> notify);
    protected ConfigService Config { get; }
    protected void Notify(string message, bool isError = false);
    protected abstract string SectionTitle { get; }
    protected abstract void ResetScope(AppConfig config);
    protected abstract void ReloadFromConfig();
    protected virtual void BeforeReset() { }
    protected async Task ResetPageAsync();
}
```

（`AppConfig` 来自 `FloatingLyrics.Core.Config`。）

页面构造函数统一改为：

- `PlaybackPage(ConfigService config, LyricEngine engine, Action<string, bool> notify) : base(config, notify)`
- `AppearancePage(ConfigService config, Action<string, bool> notify) : base(config, notify)`
- `AnimationPage(ConfigService config, Action<string, bool> notify) : base(config, notify)`
- `LayoutPage(ConfigService config, MonitorService monitors, Action<string, bool> notify) : base(config, notify)`
- `SystemPage(ConfigService config, HotkeyManager hotkeys, Action<string, bool> notify) : base(config, notify)`

- [ ] **Step 1: 实现 SettingsPageBase**

- 构造函数保存 `Config` 与 notify 回调；`Notify` 转发。
- `ResetPageAsync`：用 `Wpf.Ui.Controls.MessageBox` 显示“将只恢复「{SectionTitle}」设置为默认值，确定继续吗？”，`Owner = Window.GetWindow(this)`，主按钮“恢复”、关闭按钮“取消”；结果为 `Wpf.Ui.Controls.MessageBoxResult.Primary` 时依次调用 `BeforeReset()`、`Config.Update(ResetScope)`、`ReloadFromConfig()`、`Notify($"已恢复「{SectionTitle}」默认设置")`。
- 各页删除自己的 `_config` 字段，改用基类 `Config`；删除 `_onSaved` 字段。

- [ ] **Step 2: 给 5 个页面加页头与恢复默认按钮**

在每个页面根 `StackPanel` 的第一个位置加入（替换对应页面的标题/描述）：

```xml
<Grid Margin="0,0,0,16">
    <Grid.ColumnDefinitions>
        <ColumnDefinition Width="*" />
        <ColumnDefinition Width="Auto" />
    </Grid.ColumnDefinitions>
    <StackPanel>
        <TextBlock Text="播放" FontSize="20" FontWeight="SemiBold"
                   Foreground="{DynamicResource TextFillColorPrimaryBrush}" />
        <TextBlock Text="查看正在播放的歌曲、重新匹配歌词并校正同步偏移。"
                   Margin="0,4,0,0" FontSize="12"
                   Foreground="{DynamicResource TextFillColorSecondaryBrush}" />
    </StackPanel>
    <ui:Button Grid.Column="1" Content="恢复默认" Appearance="Secondary"
               VerticalAlignment="Center" Click="OnResetPageClick" />
</Grid>
```

标题/描述文案：
- 播放：`查看正在播放的歌曲、重新匹配歌词并校正同步偏移。`
- 外观：`调整字体、配色、描边与光晕，让歌词更贴合桌面。`
- 动效：`配置歌词的入场、退场与漂浮节奏。`
- 布局：`设定同屏句数、边距、显示器与任务栏小组件。`
- 系统：`管理窗口行为、全局热键与更新维护。`

每个页面 XAML 需要加入 `xmlns:ui`（若还没有），代码后置加：

```csharp
private async void OnResetPageClick(object sender, RoutedEventArgs e) => await ResetPageAsync();
```

- [ ] **Step 3: 各页实现基类抽象成员**

- `SectionTitle` 返回中文页名。
- `ResetScope(config)` 调用对应的 `SettingsResetScopes.ResetPlayback/ResetAppearance/ResetAnimation/ResetLayout/ResetSystem`。
- `ReloadFromConfig()` 调用各自的私有加载方法；`SystemPage` 调 `LoadFromConfig(force: true)`。
- `SystemPage.BeforeReset()`：若 `AutoStart.IsEnabled()`，先 `AutoStart.SetEnabled(false)`（保持现有“先清启动项再写配置”的顺序）。

- [ ] **Step 4: 删除旧窗口的统一页头和重置按钮**

- 从 `SettingsWindow.xaml` 删除 `PageHeader` 区域、`PageTitleText`、`PageDescriptionText`、`RestorePageButton`；内容区只保留 `ScrollViewer` + 5 个内容宿主。
- 从 `SettingsWindow.xaml.cs` 删除 `OnRestorePageClick`，删除 `ShowContent` 里设置标题/描述/按钮的代码。
- `EnsurePage` 的页面构造改为传 `Notify`。
- 新增：

```csharp
private void Notify(string message, bool isError)
{
    StatusText.Text = message;
    StatusText.Foreground = (Brush)FindResource(isError ? "BrushError" : "BrushSuccess");
}
```

- 删除 `ShowSavedStatus`；各页 `_onSaved()` 调用全部移除。系统页离散操作改为 `Notify(...)`：
  - 热键保存成功：`Notify("热键已保存并生效")`
  - 开机自启成功：`Notify(actual ? "已开启开机自启" : "已关闭开机自启")`
  - 失败保留页面内红色状态文字，并额外 `Notify(..., true)`。
- 旧 `NavItem` 记录暂时保留（导航仍用）；本次不重构导航。

- [ ] **Step 5: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 6: 手工验证**

打开设置：五个页面各自显示页头；每页“恢复默认”只恢复本页字段（对照 `SettingsResetScopesTests` 的字段范围）；系统页恢复默认会先关闭开机自启；改了热键但不保存、切到别的页面再回来，编辑仍在。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Settings/SettingsPageBase.cs src/FloatingLyrics.App/Settings/SettingsWindow.xaml src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs src/FloatingLyrics.App/Settings/Pages
git commit -m "$(cat <<'EOF'
refactor(settings): move page chrome and reset into a page base

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 7: 重写播放页

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml.cs`

**Interfaces:**
- Consumes: `NumericField`、`ui:Card`、`ui:CardControl`、`ui:InfoBar`、`ui:ToggleSwitch`、`ui:Slider`（原生 Slider + WPF-UI 隐式样式）、`ui:NumberBox`。
- Produces: 页面控件名 `SyncOffsetSlider`、`SyncOffsetBox`、`FollowAnyPlayerSwitch`、`SmtcInfoBar`、`TitleText`、`ArtistText`、`RematchButton`、`SongStatusText`、`SourceIdText`。

- [ ] **Step 1: 替换 XAML**

保留 Task 6 的页头、构造函数签名和 `SectionTitle/ResetScope/ReloadFromConfig` 重写；保留根 `StackPanel`。把旧 `controls:*` 控件按下面替换：

- “当前歌曲”用 `ui:Card`：内部 `TextBlock` 标题“当前歌曲”、`TitleText`（17 SemiBold）、`ArtistText`（12、`TextFillColorSecondaryBrush`）、`RematchButton`（`Appearance="Primary"`）。
- “匹配状态”用 `ui:CardControl`：Header 为“匹配状态”，Content 为 `SongStatusText`（12、可换行）。
- `SmtcInfoBar` 改为 `ui:InfoBar`：`Severity="Warning"`、`IsClosable="True"`、`IsOpen="False"`、Title/Message 保持原文案；放在匹配状态下方。
- “播放器来源”用 `ui:CardControl`：Header“来源 ID”，Content 为 `SourceIdText`。
- “同步偏移”用 `ui:CardControl`：Header 标题+说明；Content 为水平 `StackPanel`：`Slider x:Name="SyncOffsetSlider"`（Minimum -5、Maximum 5、SmallChange 0.1）、`ui:NumberBox x:Name="SyncOffsetBox"`（同范围、`MaxDecimalPlaces="1"`、`SmallChange="0.1"`）、`TextBlock Text="秒"`。
- “跟随任意播放器”用 `ui:CardControl`：Header 标题+说明；Content 为 `ui:ToggleSwitch x:Name="FollowAnyPlayerSwitch"`。
- 所有文字颜色改用 `TextFillColorPrimaryBrush` / `TextFillColorSecondaryBrush`；删除 `xmlns:controls`。

- [ ] **Step 2: 更新代码后置**

- 构造函数 `base(config, notify)`；订阅 `Loaded/Unloaded/IsVisibleChanged` 保持不变。
- `LoadFromConfig`: `SyncOffsetBox.Value = _config.Current.Lyrics.SyncOffsetSeconds;`、`FollowAnyPlayerSwitch.IsChecked = _config.Current.System.FollowAnyPlayer;`。
- `OnSyncOffsetChanged()` 改为无参：读取 `SyncOffsetBox.Value ?? 0`，四舍五入到 1 位后写配置；不再调用 `_onSaved()`。
- `OnFollowAnyPlayerChanged(object?, RoutedEventArgs)`：读取 `FollowAnyPlayerSwitch.IsChecked == true`；不再调用 `_onSaved()`。
- 构造函数中：

```csharp
NumericField.Wire(SyncOffsetSlider, SyncOffsetBox);
SyncOffsetBox.ValueChanged += (_, _) => OnSyncOffsetChanged();
FollowAnyPlayerSwitch.Checked += OnFollowAnyPlayerChanged;
FollowAnyPlayerSwitch.Unchecked += OnFollowAnyPlayerChanged;
```

- `SmtcInfoBar.IsOpen` 逻辑不变。

- [ ] **Step 3: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 4: 手工验证**

打开播放页：当前歌曲/歌手显示；重新匹配按钮可用；SMTC 提示条在无歌时出现且可关闭；同步偏移滑块和数字框互相同步并写配置；跟随任意播放器开关写配置；悬浮歌词随同步偏移刷新。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml src/FloatingLyrics.App/Settings/Pages/PlaybackPage.xaml.cs
git commit -m "$(cat <<'EOF'
refactor(settings): migrate playback page to WPF-UI controls

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 8: 重写外观页

**Files:**
- Create: `src/FloatingLyrics.App/Settings/SettingOption.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml.cs`

**Interfaces:**
- Consumes: `ColorField`、`NumericField`、`SettingOption`、`ui:CardControl`、`ui:ToggleSwitch`、`ui:TextBox`、`ui:NumberBox`。
- Produces: 页面控件名 `FontBox`、`FontSizeSlider/Box`、`WeightBox`、`OpacitySlider/Box`、`ColorModeBox`、`PaletteBox`、`SingleColorHex/Swatches/Error`、`SingleColorPanel`、`OutlineEnabledSwitch`、`OutlineColorHex/Swatches/Error`、`OutlineColorPanel`、`OutlineThicknessSlider/Box`、`GlowSlider/Box`、`FontSizeVariationModeBox`、`VariationSlider/Box`、`SplitModeBox`、`TranslationSwitch`。

- [ ] **Step 1: 新增 SettingOption 记录**

```csharp
namespace FloatingLyrics.App.Settings;

internal sealed record SettingOption(string Label, object Value);
```

- [ ] **Step 2: 替换 XAML**

保留 Task 6 的页头、构造函数签名和基类重写；保留根 `StackPanel`。用四个分区标题（字体与字号、颜色、描边与光晕、文字内容）+ `ui:CardControl` 行。每个下拉：

```xml
<ComboBox x:Name="FontBox" DisplayMemberPath="Label" SelectedValuePath="Value"
          MinWidth="260" SelectionChanged="OnSelectionChanged" />
```

每个数值行：

```xml
<StackPanel Orientation="Horizontal">
    <Slider x:Name="FontSizeSlider" Width="220" Minimum="20" Maximum="160"
            TickFrequency="1" IsSnapToTickEnabled="True" />
    <ui:NumberBox x:Name="FontSizeBox" Width="90" Minimum="20" Maximum="160"
                  MaxDecimalPlaces="0" Margin="12,0,0,0" />
    <TextBlock Text="px" Margin="6,0,0,0" VerticalAlignment="Center"
               Foreground="{DynamicResource TextFillColorSecondaryBrush}" />
</StackPanel>
```

颜色行：

```xml
<StackPanel x:Name="SingleColorPanel">
    <ui:TextBox x:Name="SingleColorHex" MaxLength="7" PlaceholderText="#RRGGBB" />
    <WrapPanel x:Name="SingleColorSwatches" Margin="0,8,0,0" />
    <TextBlock x:Name="SingleColorError" Text="请输入 #RRGGBB 格式的颜色值。"
               Margin="0,6,0,0" FontSize="12" TextWrapping="Wrap"
               Foreground="{DynamicResource SystemFillColorCriticalBrush}"
               Visibility="Collapsed" />
</StackPanel>
```

描边颜色用同样的 `OutlineColorHex/Swatches/Error/OutlineColorPanel` 结构。开关行用 `ui:ToggleSwitch`。

- [ ] **Step 3: 更新代码后置**

- 选项数组改为 `SettingOption[]`；`LoadOptions` 设 `FontBox.ItemsSource = _fonts` 等，`SelectedValue` 用法不变。
- 构造函数创建两个辅助实例（XAML 容器名 `SingleColorPanel`/`OutlineColorPanel`，辅助字段名 `_singleColorField`/`_outlineColorField`）：

```csharp
_singleColorField = new ColorField(SingleColorHex, SingleColorSwatches, SingleColorError);
_singleColorField.ColorChanged += OnColorChanged;
_outlineColorField = new ColorField(OutlineColorHex, OutlineColorSwatches, OutlineColorError);
_outlineColorField.ColorChanged += OnColorChanged;
```

- 每个 Slider/NumberBox 调 `NumericField.Wire(...)`；数值读取改为 `Box.Value ?? 0`。
- `LoadFromConfig` 用 `_singleColorField.SelectedColor = ParseColor(...)`，`OutlineEnabledSwitch.IsChecked = ...`，`SingleColorPanel.IsEnabled = ...`，`OutlineColorPanel.IsEnabled = ...`。
- `ApplyFromControls` 用 `Box.Value ?? 0`、`Switch.IsChecked == true`、`_singleColorField.SelectedColor`；`ToHex` 保持。
- 开关订阅 `Checked`/`Unchecked` 到 `OnToggleChanged`（参数改为 `RoutedEventArgs`）。
- 删除 `_onSaved` 调用。
- `EnsureFontOption/EnsureWeightOption` 改用 `_fonts`/`_weights` 的 `SettingOption`。

- [ ] **Step 4: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 5: 手工验证**

字体/字重/字号/透明度生效；颜色模式和调色板生效；单色在“随机彩色”时禁用；描边颜色在描边关闭时禁用；HEX 非法值显示错误且不写配置；预设色块生效；字号随机方式为关闭时幅度行禁用；拆分方式和翻译开关生效；在 900px 宽度下颜色行和下拉不截断。

- [ ] **Step 6: 提交**

```bash
git add src/FloatingLyrics.App/Settings/SettingOption.cs src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml src/FloatingLyrics.App/Settings/Pages/AppearancePage.xaml.cs
git commit -m "$(cat <<'EOF'
refactor(settings): migrate appearance page to WPF-UI controls

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 9: 重写动效页

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs`

**Interfaces:**
- Consumes: `NumericField`、`SettingOption`、`ui:Card`、`ui:CardControl`、`ui:CardExpander`、`ui:ToggleSwitch`、`ui:NumberBox`。
- Produces: 页面控件名 `ElasticSwitch`、`RotateSwitch`、`FlyInSwitch`、`ColorGlowSwitch`、`ExitFadeSwitch`、`ExitScatterSwitch`、`ExitFloatUpSwitch`、`ExitShrinkSwitch`、`ExitReverseSwitch`、`ExitDustSwitch`、`SpeedSlider/Box`、`JitterPixelsSlider/Box`、`JitterDegreesSlider/Box`、`FadeOutSlider/Box`、`Perspective3DSwitch`、`PerspectiveYawSlider/Box`、`PerspectivePitchSlider/Box`、`PerspectiveRollSlider/Box`、`PerspectiveStrengthSlider/Box`、`PerspectiveDirectionBox`、`MotionModeBox`、`FloatAmplitudeSlider/Box`、`FloatSpeedSlider/Box`、`ShakeAmplitudeSlider/Box`。

- [ ] **Step 1: 替换 XAML**

保留 Task 6 的页头、构造函数签名和基类重写。

- 三个分区标题（入场效果、退场效果、节奏）+ `ui:CardControl` 行。
- 退场效果用 `ui:Card`，内部 `WrapPanel` 放 6 组 `ui:ToggleSwitch` + `TextBlock` 标签（保持现有标签）。
- “3D 透视”和“漂浮与抖动”用 `ui:CardExpander`。
- 所有 Slider 按 Task 8 的模式配 `ui:NumberBox` 和单位 `TextBlock`；数值/单位/精度沿用现有配置：

| 字段 | Min–Max | 单位 | MaxDecimalPlaces |
| --- | --- | --- | --- |
| 动画速度 | 0.3–2 | × | 2 |
| 位置抖动 | 0–8 | px | 1 |
| 旋转抖动 | 0–10 | ° | 1 |
| 旧句淡出 | 0–1000 | ms | 0 |
| 偏航角 | 0–60 | ° | 0 |
| 俯仰角 | 0–40 | ° | 0 |
| 滚转角 | 0–20 | ° | 1 |
| 透视强度 | 0–100 | % | 0 |
| 漂浮幅度 | 0–16 | px | 1 |
| 漂浮速度 | 0.2–2.5 | × | 2 |
| 抖动幅度 | 0–8 | px | 1 |

- 透视方向/漂浮模式用 `ComboBox`（`SettingOption`）。

- [ ] **Step 2: 更新代码后置**

- 构造函数为每个 Slider/Box 调 `NumericField.Wire`；透视行的 `IsEnabled` 绑定改为 `{Binding IsChecked, ElementName=Perspective3DSwitch}`。
- 开关订阅 `Checked`/`Unchecked`；读取 `IsChecked == true`。
- 数值读取 `Box.Value ?? 0`；`FadeOutMs` 仍四舍五入为 int。
- `ExitOptionSwitches()` 改为返回新的 `ui:ToggleSwitch`，读取 `IsChecked == true`。
- 选项数组改为 `SettingOption[]`；`SelectedValue` 用法不变。
- 删除 `_onSaved` 调用。

- [ ] **Step 3: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 4: 手工验证**

入场/退场开关生效；退场至少保留一个（取消最后一个时恢复）；速度和抖动滑块生效；3D 开关启用/禁用四行；透视方向生效；漂浮/抖动生效；`CardExpander` 可展开折叠。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml src/FloatingLyrics.App/Settings/Pages/AnimationPage.xaml.cs
git commit -m "$(cat <<'EOF'
refactor(settings): migrate animation page to WPF-UI controls

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 10: 重写布局页

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml.cs`

**Interfaces:**
- Consumes: `NumericField`、`ui:Card`、`ui:CardControl`、`ui:ToggleSwitch`、`ui:NumberBox`。
- Produces: `MaxLinesSlider/Box`、`MarginSlider/Box`、`GapSlider/Box`、`WidthRatioSlider/Box`、`AvoidOverlapSwitch`、`MonitorPanel`、`ShowTaskbarWidgetSwitch`。

- [ ] **Step 1: 替换 XAML**

保留 Task 6 的页头、构造函数签名和基类重写。

- 四个数值行（同屏句数 1–5、边距 0–200、间距 0–100、宽度比例 30–100；单位分别 句/px/px/%，MaxDecimalPlaces=0）。
- “避免歌词互相遮挡”开关。
- 显示器区用 `ui:Card`，内部 `StackPanel x:Name="MonitorPanel"`。
- 任务栏小组件开关。

- [ ] **Step 2: 更新代码后置**

- `_monitorSwitches` 类型改为 `List<Wpf.Ui.Controls.ToggleSwitch>`。
- `RebuildMonitors` 创建 `Wpf.Ui.Controls.ToggleSwitch { IsChecked = ..., Tag = ..., VerticalAlignment = Center }`，订阅 `Checked`/`Unchecked`；文本用 `TextFillColorPrimaryBrush`，空状态提示用 `TextFillColorSecondaryBrush`。
- 数值读取 `Box.Value ?? 0`；开关读取 `IsChecked == true`。
- 构造函数为四个 Slider/Box 调 `NumericField.Wire`；订阅两个开关的 `Checked`/`Unchecked`。
- 删除 `_onSaved` 调用。

- [ ] **Step 3: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 4: 手工验证**

四个数值行写配置；显示器列表在显示器增减时重建；勾选/取消显示器写配置；长显示器标签换行不截断；任务栏小组件开关即时生效；空显示器列表显示提示。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml src/FloatingLyrics.App/Settings/Pages/LayoutPage.xaml.cs
git commit -m "$(cat <<'EOF'
refactor(settings): migrate layout page to WPF-UI controls

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 11: 重写系统页

**Files:**
- Modify: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml`
- Modify: `src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml.cs`

**Interfaces:**
- Consumes: `HotkeyField`、`ui:CardControl`、`ui:ToggleSwitch`、`ui:TextBox`、`ui:Button`、`ui:MessageBox`。
- Produces: `AutoStartSwitch`、三个热键 `ui:TextBox`（`ToggleHotkeyBox`、`PauseHotkeyBox`、`SettingsHotkeyBox`）及错误 `TextBlock`、`SaveHotkeysButton`、`HotkeyStatusText`、`OpenConfigButton`、`ResetDefaultsButton`、`AboutVersionText`、`AboutConfigPathText`。

- [ ] **Step 1: 替换 XAML**

保留 Task 6 的页头、构造函数签名和基类重写。

- 窗口与启动：`AutoStartSwitch`（`ui:ToggleSwitch`）+ 现有说明文字。
- 全局热键：三行，每行一个只读 `ui:TextBox` + 错误 `TextBlock`（`Foreground="{DynamicResource SystemFillColorCriticalBrush}"`、`Visibility="Collapsed"`）；下面 `ui:Button Content="保存热键" Appearance="Primary"` 和 `HotkeyStatusText`。
- 维护：两个 `ui:Button Appearance="Secondary"`（打开配置目录、恢复默认设置）。
- 关于：`ui:Card`，包含版本、`AboutConfigPathText`、现有说明文字。
- 文字颜色用主题画刷；删除 `xmlns:controls`。

- [ ] **Step 2: 更新代码后置**

- 构造函数创建三个字段：

```csharp
_toggleHotkey = new HotkeyField(ToggleHotkeyBox, ToggleHotkeyError, "显示/隐藏歌词");
_pauseHotkey = new HotkeyField(PauseHotkeyBox, PauseHotkeyError, "暂停/恢复歌词");
_settingsHotkey = new HotkeyField(SettingsHotkeyBox, SettingsHotkeyError, "打开设置");
```

- `LoadFromConfig` 用 `HotkeyLoadPolicy.ShouldApply(force, field.IsDirty)`，`field.Combination = ...`，`field.HasError = false`；强制加载后 `field.ClearDirty()`。
- `OnSaveHotkeysClick` 读取 `field.Combination.Trim()`；失败回滚时 `MarkHotkeyErrors` 设 `field.HasError = true`；成功 `Notify("热键已保存并生效")`。
- `AutoStartSwitch.IsChecked`、`OnAutoStartChanged(object?, RoutedEventArgs)`；成功/失败用 `Notify` + `HotkeyStatusText`。
- 全局恢复默认确认改用 `ui:MessageBox`；保留现有配置更新与关闭启动项的顺序。
- 关于卡片设置 `AboutVersionText` 和 `AboutConfigPathText.Text = AppPaths.ConfigFile`。
- 删除 `_onSaved` 调用和旧 `HotkeyBox` 引用。

- [ ] **Step 3: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 4: 手工验证**

三个热键可捕获/清空；裸键显示错误；保存成功生效；冲突时回滚并标红对应字段；开机自启切换生效；打开配置目录；全局恢复默认（含关闭启动项）；关于显示版本和配置路径。

- [ ] **Step 5: 提交**

```bash
git add src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml src/FloatingLyrics.App/Settings/Pages/SystemPage.xaml.cs
git commit -m "$(cat <<'EOF'
refactor(settings): migrate system page to WPF-UI controls

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 12: 换成 FluentWindow + NavigationView 外壳

**Files:**
- Create: `src/FloatingLyrics.App/Settings/SettingsPageProvider.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsPageBase.cs`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml`
- Modify: `src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs`
- Modify: `src/FloatingLyrics.App/Settings/Pages/*.xaml`（5 个页面根节点与 ScrollViewer）

**Interfaces:**
- Consumes: `INavigationViewPageProvider`（`Wpf.Ui.Abstractions`，`object? GetPage(Type pageType)`）、`FluentWindow`、`TitleBar`、`NavigationView`、`SnackbarService`、`SystemThemeWatcher`。
- Produces:

```csharp
internal sealed class SettingsPageProvider : INavigationViewPageProvider, IDisposable
{
    public SettingsPageProvider(ConfigService config, MonitorService monitors,
        LyricEngine engine, HotkeyManager hotkeys, Action<string, bool> notify);
    public object? GetPage(Type pageType);
    public void Dispose();
}
```

- [ ] **Step 1: 页面从 UserControl 改为 Page**

- `SettingsPageBase` 改为继承 `System.Windows.Controls.Page`。
- 5 个页面 XAML 根节点 `<UserControl ...>` 改为 `<Page ...>`（保留 `x:Class`、`xmlns`、`Background`）。
- 每个页面根内容外包一层：

```xml
<ScrollViewer VerticalScrollBarVisibility="Auto"
              HorizontalScrollBarVisibility="Disabled"
              Padding="32,24">
    <StackPanel MaxWidth="900">
        <!-- 现有页头和设置行 -->
    </StackPanel>
</ScrollViewer>
```

- 删除页面根 `StackPanel` 上原来的 `Margin`，由 `ScrollViewer.Padding` 统一。

- [ ] **Step 2: 实现 SettingsPageProvider**

按类型创建并缓存页面，构造参数使用 Task 6 的签名；缓存字典 `Dictionary<Type, Page>`；`Dispose` 释放实现了 `IDisposable` 的页面（`PlaybackPage`）。

- [ ] **Step 3: 重写 SettingsWindow.xaml**

```xml
<ui:FluentWindow x:Class="FloatingLyrics.App.Settings.SettingsWindow"
                 xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
                 xmlns:pages="clr-namespace:FloatingLyrics.App.Settings.Pages"
                 Title="浮动歌词设置"
                 Icon="pack://application:,,,/app.ico"
                 Width="1000" Height="700" MinWidth="900" MinHeight="600"
                 ExtendsContentIntoTitleBar="True"
                 WindowBackdropType="Mica"
                 WindowCornerPreference="Round"
                 WindowStartupLocation="CenterScreen"
                 Closed="OnWindowClosed">
    <Grid>
        <ui:NavigationView x:Name="RootNavigation"
                           TitleBar="{Binding ElementName=RootTitleBar}"
                           PaneDisplayMode="Left">
            <ui:NavigationView.MenuItems>
                <ui:NavigationViewItem Content="播放" Icon="{ui:SymbolIcon Play24}"
                                       TargetPageType="{x:Type pages:PlaybackPage}"
                                       NavigationCacheMode="Required" />
                <ui:NavigationViewItem Content="外观" Icon="{ui:SymbolIcon TextFont24}"
                                       TargetPageType="{x:Type pages:AppearancePage}"
                                       NavigationCacheMode="Required" />
                <ui:NavigationViewItem Content="动效" Icon="{ui:SymbolIcon SlideMultiple24}"
                                       TargetPageType="{x:Type pages:AnimationPage}"
                                       NavigationCacheMode="Required" />
                <ui:NavigationViewItem Content="布局" Icon="{ui:SymbolIcon DesktopMac24}"
                                       TargetPageType="{x:Type pages:LayoutPage}"
                                       NavigationCacheMode="Required" />
                <ui:NavigationViewItem Content="系统" Icon="{ui:SymbolIcon Settings24}"
                                       TargetPageType="{x:Type pages:SystemPage}"
                                       NavigationCacheMode="Required" />
            </ui:NavigationView.MenuItems>
            <ui:NavigationView.ContentOverlay>
                <Grid>
                    <ui:SnackbarPresenter x:Name="SnackbarPresenter" />
                </Grid>
            </ui:NavigationView.ContentOverlay>
        </ui:NavigationView>
        <ui:TitleBar x:Name="RootTitleBar" Title="浮动歌词设置"
                     ShowMaximize="False">
            <ui:TitleBar.Icon>
                <ui:ImageIcon Source="pack://application:,,,/app.ico" />
            </ui:TitleBar.Icon>
            <ui:TitleBar.TrailingContent>
                <ui:Button x:Name="PreviewButton" Content="实时预览"
                           Appearance="Transparent" Click="OnPreviewClick" />
            </ui:TitleBar.TrailingContent>
        </ui:TitleBar>
    </Grid>
</ui:FluentWindow>
```

图标枚举名以 WPF-UI 4.3.0 实际 `SymbolRegular` 为准；若某个名字不存在，换成最接近的同类图标。

- [ ] **Step 4: 重写 SettingsWindow 代码后置**

- 类改为 `public sealed partial class SettingsWindow : FluentWindow, IDisposable`。
- 构造函数：保存服务、`InitializeComponent()`、创建 `_pageProvider`、`RootNavigation.SetPageProviderService(_pageProvider)`、创建 `SnackbarService` 并 `SetSnackbarPresenter(SnackbarPresenter)`、`SystemThemeWatcher.Watch(this)`、`Loaded += (_, _) => RootNavigation.Navigate(typeof(PlaybackPage));`。
- `Notify` 改为 Snackbar：

```csharp
private void Notify(string message, bool isError)
{
    _snackbar.Show(
        isError ? "错误" : "提示",
        message,
        isError ? ControlAppearance.Danger : ControlAppearance.Success,
        new SymbolIcon(isError ? SymbolRegular.ErrorCircle24 : SymbolRegular.CheckmarkCircle24),
        TimeSpan.FromSeconds(2));
}
```

- `Closing` 时 `if (IsLoaded) SystemThemeWatcher.UnWatch(this);`。
- 删除旧导航 `NavList`/`ShowContent`/`EnsurePage`/页面字段/内容宿主/页头/状态栏/侧栏/自绘标题栏/`OnSourceInitialized` acrylic/`OnMinimizeClick`/`OnCloseClick`/`OnTitleBarMouseLeftButtonDown`。
- 保留 `ShowOrActivate`、`BringToFront`、`Dispose`、`OnWindowClosed`、`OnPreviewClick`、`StopPreview`、`Cleanup`；`Cleanup` 调 `_pageProvider.Dispose()`、`_overlay.ClearIdleGlyphCache()`、`StopPreview()`。
- `StopPreview`/`OnPreviewClick` 不再写 `StatusText`。
- 预览按钮仍通过 `PreviewButton.Content` 切换“实时预览/停止预览”。

- [ ] **Step 5: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Debug`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 6: 手工验证**

- 设置窗口以 FluentWindow 打开，标题栏可拖动/最小化/关闭，Win11 有 Mica。
- 五个导航项可切换；切换后未保存的热键编辑仍在。
- 系统浅/深色切换时窗口实时跟随；强调色跟随系统。
- 实时预览按钮可用；关闭再打开设置不报错。
- 在 900px 宽度和 150%/200% DPI 下检查设置行与颜色行。

- [ ] **Step 7: 提交**

```bash
git add src/FloatingLyrics.App/Settings/SettingsPageProvider.cs src/FloatingLyrics.App/Settings/SettingsPageBase.cs src/FloatingLyrics.App/Settings/SettingsWindow.xaml src/FloatingLyrics.App/Settings/SettingsWindow.xaml.cs src/FloatingLyrics.App/Settings/Pages
git commit -m "$(cat <<'EOF'
refactor(settings): host pages in a FluentWindow NavigationView

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

### Task 13: 删除旧控件与旧主题，最终验证

**Files:**
- Delete: `src/FloatingLyrics.App/Settings/Controls/SettingCard.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/SettingRow.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/ToggleSwitch.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/SliderRow.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/ComboBoxRow.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/ColorSwatchPicker.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/HsvColorPicker.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/InfoBar.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/Expander.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/HotkeyBox.xaml/.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/ColorHsv.cs`
- Delete: `src/FloatingLyrics.App/Settings/Controls/SliderStep.cs`
- Delete: `src/FloatingLyrics.App/Settings/Theme.xaml`
- Modify: `tests/FloatingLyrics.App.Tests/Settings/ControlLogicTests.cs`
- Delete: `tests/FloatingLyrics.App.Tests/Settings/ColorHsvTests.cs`

**Interfaces:**
- Consumes: 前面所有任务。
- Produces: 无遗留自绘控件/主题的最终状态。

- [ ] **Step 1: 删除旧文件**

删除上面列出的所有 XAML/CS 文件。保留同目录下的 `ColorHex.cs`、`HotkeyEditState.cs`、`HotkeyLoadPolicy.cs`、`HotkeyFormat.cs`、`HotkeyField.cs`、`ColorField.cs`、`NumericField.cs`。

- [ ] **Step 2: 更新测试**

- 从 `ControlLogicTests.cs` 删除 `SliderStep` 的 `Round_...` 和 `Snap_...` 测试方法；保留 `ColorHex`、`HotkeyEditState`、`HotkeyLoadPolicy` 测试。
- 删除 `ColorHsvTests.cs`。

- [ ] **Step 3: 清理引用**

Run: `rg -n "SettingCard|SettingRow|ColorSwatchPicker|HsvColorPicker|HotkeyBox|SliderRow|ComboBoxRow|InfoBarSeverity|controls:InfoBar|controls:Expander|SliderStep|ColorHsv|Theme\.xaml" src tests`
Expected: 无输出（除设计/计划文档外）。逐条删除残留引用。

Run: `rg -n "ControlTemplate" src/FloatingLyrics.App/Settings`
Expected: 无输出。

- [ ] **Step 4: 构建并跑测试**

Run: `dotnet build FloatingLyrics.sln -c Release`
Expected: 0 errors。

Run: `dotnet test FloatingLyrics.sln -c Debug`
Expected: 全部通过。

- [ ] **Step 5: 最终手工验证**

按设计文档的验证清单逐项检查：

- 五个页面全部设置项可读写；配置写入仍自动保存。
- 热键捕获/保存/冲突回滚；切页保留未保存编辑。
- 颜色 HEX 非法值不写配置；预设色块生效；禁用联动正确。
- 每页恢复默认只影响本页字段；系统页重置先关开机自启。
- 显示器增减重建列表；任务栏小组件开关生效。
- 实时预览；关闭再打开设置无重复订阅/定时器泄漏（看日志/任务管理器）。
- 系统浅/深色切换、强调色、Mica（Win11）。
- 900px 最小宽度、150%/200% DPI 下无截断。
- 托盘菜单和任务栏小组件未受 WPF-UI 隐式样式影响。

- [ ] **Step 6: 提交**

```bash
git add -A src/FloatingLyrics.App/Settings tests/FloatingLyrics.App.Tests/Settings
git commit -m "$(cat <<'EOF'
refactor(settings): remove legacy custom controls and theme

Co-Authored-By: Claude Sonnet 5 <noreply@anthropic.com>
EOF
)"
```

---

## 计划自检

- **规格覆盖**：依赖/主题（Task 1）、热键纯逻辑（Task 2）、热键/颜色/数值辅助（Task 3–5）、页头/重置（Task 6）、五页（Task 7–11）、外壳/导航/provider/主题监听/Snackbar（Task 12）、删除与测试（Task 13）。
- **类型一致**：`HotkeyField`、`ColorField`、`NumericField` 的签名在 Task 3–5 定义，Task 7–11 使用；页面构造函数在 Task 6 定义，Task 12 的 provider 使用。
- **UI 测试边界**：项目没有 UI 测试框架；纯逻辑用 xUnit/StaFact，XAML 页面用构建 + 手工清单验证。
- **未决点**：仅剩导航图标的具体 `SymbolRegular` 名称和 Snackbar 图标名，Task 12 已注明按 4.3.0 实际枚举调整。
