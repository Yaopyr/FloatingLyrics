# 2026-12-04 设置程序迁移到 WPF-UI 设计

## 意图与理由

- 用户目标：降低设置界面的维护成本，并统一为 Windows 原生观感。
- 现状：设置窗口是自绘外壳（标题栏、导航、状态栏、滚动条、下拉、文本框、按钮全部手写模板），
  外加 10 个自定义控件和约 800 行 `Theme.xaml`。这些代码只服务设置窗口，却需要持续跟随
  Fluent 风格、DPI、键盘焦点和无障碍细节。
- 方向：设置程序 100% 使用 lepoco/WPF-UI 4.3.0；删除全部自绘控件与自绘主题；
  歌词悬浮窗、任务栏小组件和托盘菜单不在本次范围内。

### “100% 使用 UI 库”的准确含义

WPF-UI 4.3.0 **没有可用的 `ColorPicker`**（`Wpf.Ui.Controls.ColorPicker` 是 internal 空类），
也**没有热键捕获控件**。因此本次的“100%”定义为：

- 所有可见控件的模板来自 WPF-UI 或原生 WPF（由 WPF-UI 隐式样式接管）；
- 代码中不再出现任何自定义 `ControlTemplate` / 自绘控件；
- 取色与热键两块交互用标准控件（`ui:TextBox`、`ui:Button`）加少量事件代码承载。

## 目标

- 删除 `Settings/Controls` 下全部自定义控件和 `Settings/Theme.xaml`。
- 窗口外壳、导航、设置行、开关、滑块、数字输入、下拉、信息条、折叠区、对话框全部换成
  WPF-UI 控件或 WPF-UI 样式化的原生控件。
- 跟随系统浅/深主题与系统强调色；Windows 11 使用 Mica 背板。
- 保持 5 个设置页、全部设置项、配置结构、自动保存、热键校验和每页重置范围不变。
- 保留并继续测试纯逻辑辅助类：`ColorHex`、`HotkeyEditState`、`HotkeyLoadPolicy`、
  `SettingsResetScopes`。

## 非目标

- 不重构为 MVVM；页面继续使用 code-behind。
- 不改歌词悬浮窗、任务栏小组件、托盘菜单、配置 schema、播放/匹配/渲染逻辑。
- 不新增设置项，不改变页面信息架构（仍为播放/外观/动效/布局/系统五页）。
- 不提供应用内手动浅/深切换；跟随系统。

## 反目标

- 迁移后仍保留任何自定义控件模板或自绘主题。
- 引入第三方 UI 框架、MVVM 框架或依赖注入容器。
- 因迁移导致未保存的热键编辑丢失、页面状态丢失或设置写入时机变化。

## 约束

- 目标框架 `net10.0-windows10.0.19041.0`；WPF-UI 4.3.0 提供 `net10.0-windows7.0` 资产，兼容。
- 支持 Windows 10 19041+；Mica 仅 Windows 11；Win10 回退为纯色主题背景，不再使用
  `SettingsWindow` 上的 `AcrylicBackdrop`。
- 单文件发布：WPF-UI 是托管依赖，随包加载，不需要额外的原生库。
- 中文文案保持不变；键盘 Tab 顺序、快捷键捕获和无障碍名称保持可用。
- WPF-UI 资源在 App 级合并；已核对 `TaskbarWidgetWindow` 使用局部显式样式、
  `AcrylicMenuWindow` 只使用 Border/TextBlock，不会被隐式样式破坏。

## 方案比较

### 方案 A：全面原生重写（已选）

删除自绘外壳、10 个自定义控件和 `Theme.xaml`，窗口与页面全部按 WPF-UI 的原生结构重建。
取色降级为 HEX + 预设色块，热键用只读 `ui:TextBox` 捕获。维护面积最小，观感最统一。

### 方案 B：原生外壳 + 保留颜色/热键自绘（未选）

外壳、导航、设置行、开关、滑块换成 WPF-UI，但保留现有 `ColorSwatchPicker`、
`HsvColorPicker` 和 `HotkeyBox`。观感只能统一一半，仍留下约 600 行自绘代码，
与“降低维护成本”的目标冲突。

### 方案 C：局部替换（排除）

只把能找到一一对应关系的控件换掉，保留自绘窗口、导航和 800 行主题。
维护量几乎不降，观感也不统一，直接排除。

## 详细设计

### 1. 依赖与全局资源

- `FloatingLyrics.App.csproj` 增加 `PackageReference`：`WPF-UI` 4.3.0。
- `App.xaml` 合并：

```xml
<Application xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml">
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

- `App.OnStartup` 在创建任何窗口前调用 `ApplicationThemeManager.ApplySystemTheme()`，
  让主题和强调色跟随系统。
- `SettingsWindow` 构造时调用 `SystemThemeWatcher.Watch(this)`（默认同时更新主题、
  强调色和背板）；在 `Closing` 且 `IsLoaded=true` 时调用
  `SystemThemeWatcher.UnWatch(this)`，避免每次打开设置累积监听。
- 不再定义应用级画刷；页面文字/背景使用 WPF-UI 主题资源（`DynamicResource`），
  例如 `TextFillColorPrimaryBrush`、`TextFillColorSecondaryBrush`、
  `CardBackgroundFillColorDefaultBrush`、`SystemFillColorSuccessBrush`、
  `SystemFillColorCriticalBrush`。

### 2. 窗口外壳

`SettingsWindow` 改为 `ui:FluentWindow`：

```xml
<ui:FluentWindow x:Class="FloatingLyrics.App.Settings.SettingsWindow"
                 xmlns:ui="http://schemas.lepo.co/wpfui/2022/xaml"
                 Title="浮动歌词设置"
                 Width="1000" Height="700"
                 MinWidth="900" MinHeight="600"
                 ExtendsContentIntoTitleBar="True"
                 WindowBackdropType="Mica"
                 WindowCornerPreference="Round"
                 WindowStartupLocation="CenterScreen">
  <Grid>
    <!-- Gallery 的结构：NavigationView 填满，TitleBar 作为同 Grid 的后置兄弟覆盖顶部，
         NavigationView 通过 TitleBar 绑定预留标题栏高度。 -->
    <ui:NavigationView x:Name="RootNavigation"
                       TitleBar="{Binding ElementName=RootTitleBar}"
                       PaneDisplayMode="Left">
      <!-- MenuItems 见下一节；页面 Frame 由控件内部提供 -->
      <ui:NavigationView.ContentOverlay>
        <Grid>
          <ui:SnackbarPresenter x:Name="SnackbarPresenter" />
        </Grid>
      </ui:NavigationView.ContentOverlay>
    </ui:NavigationView>
    <ui:TitleBar x:Name="RootTitleBar"
                 Title="浮动歌词设置"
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

- 删除自绘标题栏拖动、最小化/关闭按钮、`RootSurface`、`OnSourceInitialized` 里的
  `AcrylicBackdrop.Apply`、底部状态栏和侧栏版本/配置路径。
- 保留 `ShowOrActivate`/`BringToFront`（前台激活逻辑不变）、`Dispose`、`OnWindowClosed`、
  预览开关和 `StopPreview`。
- “修改后自动保存”放到 `TitleBar.Header` 或页面描述中，不再用状态栏。
- 版本号和配置文件路径移到“系统 → 关于”卡片。

### 3. 导航与页面托管

- 使用 `ui:NavigationView` 的 `MenuItems`，5 个 `ui:NavigationViewItem`：
  `Content`、`Icon="{ui:SymbolIcon ...}"`、`TargetPageType="{x:Type pages:...}"`、
  `NavigationCacheMode="Required"`（类型是 `Wpf.Ui.Controls.NavigationCacheMode`，
  值为 `Disabled`/`Enabled`/`Required`）。`PaneDisplayMode="Left"`
  （`LeftFluent` 在 4.3.0 不支持 MenuItems）。

```xml
<ui:NavigationViewItem Content="播放" Icon="{ui:SymbolIcon Play24}"
                       TargetPageType="{x:Type pages:PlaybackPage}"
                       NavigationCacheMode="Required" />
```
- 实现 `INavigationViewPageProvider`（命名空间 `Wpf.Ui.Abstractions`，
  方法 `object? GetPage(Type pageType)`）的
  `SettingsPageProvider`，用类型字典缓存页面实例：

```csharp
internal sealed class SettingsPageProvider : INavigationViewPageProvider
{
    private readonly Dictionary<Type, Page> _pages = [];
    public object? GetPage(Type pageType) => pageType switch
    {
        _ when pageType == typeof(PlaybackPage) => Get(() => new PlaybackPage(...)),
        _ when pageType == typeof(AppearancePage) => Get(() => new AppearancePage(...)),
        // 布局/动效/系统同理
        _ => null,
    };
}
```

  在 `SettingsWindow` 构造时调用 `RootNavigation.SetPageProviderService(provider)`。
  页面复用由每个 `ui:NavigationViewItem` 的 `NavigationCacheMode="Required"` 驱动
  （WPF-UI 4.3.0 不读取 Page 上的 `NavigationCacheMode`）；Provider 自身的字典缓存
  作为第二道保证，切换页面不会重建控件、未保存的热键编辑不会丢失。
- `NavigationView` 内部固定使用 `Frame`，不能当作纯菜单再外接自己的内容宿主；
  页面必须通过 `TargetPageType`/provider 进入它内部的 Frame。
- 初始页在窗口 `Loaded` 后调用 `RootNavigation.Navigate(typeof(PlaybackPage))`；
  该调用会设置 `SelectedItem` 并触发 `SelectionChanged`。`SelectedItem` 对外只读，
  不能直接赋值。
- 页面继续用构造函数注入现有服务，不引入 DI 容器。
- 页面继续在 `Loaded` 订阅、`Unloaded` 取消订阅；`PlaybackPage` 的定时器在 `Unloaded`
  停止，行为与现在一致。
- `SettingsPageProvider` 实现 `IDisposable`，窗口 cleanup 时释放缓存页面
  （`PlaybackPage` 的 `Dispose` 仍会被调用）。

### 4. 页面基类与重置

新增 `SettingsPageBase : Page`（纯逻辑基类，不是控件）：

- 构造函数接收 `ConfigService` 和 `Action<string, bool> notify`（消息、是否错误）。
- 抽象成员：`void ResetScope(AppConfig config)`、`void ReloadFromConfig()`；
  虚方法 `BeforeReset()` 供系统页关闭开机自启。
- `OnResetPageClick`：用 `ui:MessageBox` 确认，调用 `BeforeReset()`、
  `Config.Update(ResetScope)`、`ReloadFromConfig()`，再通过 `notify` 提示。
- 页面 XAML 各自保留标题、描述和“恢复默认”按钮；不再由窗口外壳统一提供。

### 5. 页面结构与控件映射

每页统一结构：`ScrollViewer`（纵向自动滚动）→ `StackPanel`（`MaxWidth=900`，
`Margin="32,24"`）→ 页面头（标题/描述/恢复默认）+ 分区标题 + 设置行。

| 现状 | 替换 |
| --- | --- |
| 自绘标题栏/导航/状态栏/主题 | `FluentWindow` + `TitleBar` + `NavigationView` + 主题资源 |
| `SettingCard` | `ui:Card`（分组内容）或分区标题 |
| `SettingRow` | `ui:CardControl`（Header 放标题+说明，Content 放控件） |
| `ToggleSwitch` | `ui:ToggleSwitch`（用 `IsChecked`，同时订阅 `Checked`/`Unchecked`） |
| `SliderRow` | 原生 `Slider` + `ui:NumberBox` + 单位 `TextBlock` |
| `ComboBoxRow` | 原生 `ComboBox`（WPF-UI 隐式样式）+ 标签/值记录，`SelectedValuePath` |
| `ColorSwatchPicker` + `HsvColorPicker` | `ColorField` 辅助类：HEX `ui:TextBox` + 12 个预设 `ui:Button` |
| `HotkeyBox` | `HotkeyField` 辅助类：只读 `ui:TextBox` 捕获按键 |
| `InfoBar` | `ui:InfoBar`（`Severity`/`Title`/`Message`/`IsOpen`） |
| `Expander` | `ui:CardExpander` |
| `System.Windows.MessageBox` | `Wpf.Ui.Controls.MessageBox` |

`SettingCard` 的分组语义用两种方式表达：

- 单条设置（标题+说明+右侧控件）用 `ui:CardControl`；
- 一块多控件内容（当前歌曲、关于、维护、退场效果、显示器列表）用 `ui:Card` +
  普通 `StackPanel`/`WrapPanel`；
- 高级折叠区（3D 透视、漂浮与抖动）用 `ui:CardExpander`。

`CardControl` 本身是 `ButtonBase`，不挂 `Click`；滑块/开关等交互仍在 Content 内。
设置行标题和说明用普通 `TextBlock`：标题 14 SemiBold，说明 12 号、
`TextFillColorSecondaryBrush`，不新建全局样式字典。

### 6. 颜色输入（ColorField）

新增 `ColorField` 辅助类（不是控件，不产生模板）：

- 绑定一个 HEX `ui:TextBox`、一个预设色块 `WrapPanel` 和一条错误 `TextBlock`。
- 12 个预设沿用当前列表：`#FFFFFF`、`#F2F5F9`、`#FFD166`、`#FF8A5C`、`#FF6B9A`、
  `#E85D75`、`#7BD88F`、`#66D9C8`、`#4FC3F7`、`#7C9CFF`、`#B58CFF`、`#9AA4B2`。
- 预设按钮用 `ui:Button`（`Appearance="Transparent"`、固定 26×26、`Padding=0`），
  内容是一个带颜色背景和圆角的 `Border`；不使用自定义按钮模板。
- HEX 解析/格式化继续用 `ColorHex`；回车或失焦提交，非法值只显示错误、不写配置，
  Escape 恢复当前值。预设点击立即提交。
- 页面通过 `ColorField.SelectedColor` 和 `ColorChanged` 读写；`IsEnabled` 由页面
  在容器上统一控制。
- 删除 `ColorSwatchPicker`、`HsvColorPicker`、`ColorHsv` 和 `ColorHsvTests`。

### 7. 热键输入（HotkeyField）

新增 `HotkeyField` 辅助类（不是控件）：

- 绑定一个只读 `ui:TextBox` 和一条错误 `TextBlock`；显示 `Ctrl+Alt+L` 形式文本。
- 捕获规则保持现有语义：修饰键 + 一个按键；裸键报错；`Escape` 清空；
  `Backspace` 删除最后一个 token；`Tab`/`Shift+Tab` 保留键盘导航；
  `Key.System` 取 `SystemKey`。
- 继续使用 `HotkeyEditState` 和 `HotkeyLoadPolicy`：用户捕获标记 dirty，
  外部配置加载清除 dirty；保存按钮和 `HotkeyManager.TryRegister` 的回滚流程不变。
- `BuildCombination`/`KeyToken` 从 `HotkeyBox` 移到 `HotkeyField`（或同文件的
  纯静态 helper），保持可测试。
- 设置 `AutomationProperties.Name`/`HelpText`；错误用红色说明文字，不依赖自绘边框。
- 删除 `HotkeyBox`。

### 8. 数值输入

- 每行：`Slider`（`Minimum`/`Maximum`/`TickFrequency`/`IsSnapToTickEnabled`）+
  `ui:NumberBox`（相同范围、`MaxDecimalPlaces`、`SmallChange`）+ 单位 `TextBlock`。
- Slider 与 NumberBox 双向同步；优先用 XAML `ElementName` 绑定，若 `double` 与
  `double?` 的转换需要额外处理，则用一个小型 `NumericField.Wire(slider, box)`
  静态 helper（带重入保护），不新增控件。
- 滑块拖动靠 `IsSnapToTickEnabled` 对齐步进；数字输入的精度由
  `NumberBox.MaxDecimalPlaces` 控制。删除 `SliderStep` 及其测试。
  （行为变化：在 step=1 的字段里手工输入 27.4 不再“吸附为 27”，
  而是由 NumberBox 按小数位限制处理。）

### 9. 反馈与对话框

- `SettingsWindow` 用 `SnackbarPresenter`（放在 `NavigationView.ContentOverlay`）+
  `SnackbarService.Show(title, message, appearance, icon, timeout)` 显示短暂的成功/错误提示
  （约 2 秒）；连续拖动滑块不弹提示，保持安静。
- 每页重置、全局重置和恢复默认确认用 `ui:MessageBox`（异步、设置 Owner）。
- 热键保存失败、热键注册回滚、开机自启失败等需要阅读的错误仍用页面内
  `TextBlock` 常驻显示；颜色/热键字段用自己的错误说明。
- 播放页的 SMTC 提示改用 `ui:InfoBar`，仍只在“有歌/无歌”状态切换时开合。
- 删除底部“已保存 · 时间”状态栏。

### 10. 删除与保留

删除：

- `Settings/Controls/` 下 `SettingCard`、`SettingRow`、`ToggleSwitch`、`SliderRow`、
  `ComboBoxRow`、`ColorSwatchPicker`、`HsvColorPicker`、`InfoBar`、`Expander`、
  `HotkeyBox` 的 XAML/CS；
- `ColorHsv.cs`、`SliderStep.cs`、`Theme.xaml`；
- `ColorHsvTests.cs` 和 `ControlLogicTests` 中的 `SliderStep` 用例。

保留：

- `ColorHex.cs`、`HotkeyEditState.cs`、`HotkeyLoadPolicy.cs`、`SettingsResetScopes.cs`
  及对应测试；
- `HotkeyManager`、`ConfigService`、`AppPaths`、`AcrylicBackdrop`（托盘菜单仍使用）、
  前台激活逻辑、预览逻辑、所有页面业务代码和事件处理逻辑。

### 11. 迁移顺序（供计划阶段拆任务）

1. 加包、App 资源与主题初始化。
2. 新窗口外壳 + NavigationView + 页面 provider + 页面基类。
3. 按页重写 XAML/代码：播放 → 外观 → 动效 → 布局 → 系统。
4. 新增 `ColorField`、`HotkeyField`、按需的 `NumericField`。
5. 删除旧控件/主题，更新测试。
6. 构建、测试、手工验收。

## 验证

- `dotnet build -c Release`、`dotnet test` 全绿。
- 手工：托盘/热键打开设置；五页逐项与当前版本对照，确认所有设置项仍可读写。
- 手工：系统浅色/深色切换时设置窗口实时跟随；强调色跟随系统；Win11 Mica 生效。
- 手工：热键捕获（修饰键、裸键错误、Backspace、Escape、Tab）、保存成功/冲突回滚、
  切页后未保存编辑仍在。
- 手工：颜色 HEX 非法值不写配置、预设色块生效、颜色模式/描边开关的禁用联动正确。
- 手工：显示器增减时列表重建、每页恢复默认只影响本页字段、全局恢复默认与开机自启清理。
- 手工：实时预览、关闭再打开设置无重复订阅/定时器泄漏（看日志和任务管理器）。
- Win10 环境（如有）：确认 Mica 不生效时窗口回退为纯色背景且可正常使用。

## 留给实现者的决定

- 导航图标的具体 `Symbol` 枚举名，以及 `TitleBar.Header`/`TrailingContent` 的最终排布。
- WPF-UI 4.3.0 当前可用的文字资源键名与 `ui:TextBlock` 是否存在；若不存在，用普通
  `TextBlock` + 主题画刷。
- `Snackbar`/`SnackbarService` 在 4.3.0 的具体 `Show` 重载。
- Slider 与 `NumberBox.Value`（`double?`）能否直接用 XAML 双向绑定；不能则加
  `NumericField.Wire`。
- 窗口默认尺寸/最小尺寸在真实内容下的视觉微调（当前暂定 1000×700，最小 900×600）。
