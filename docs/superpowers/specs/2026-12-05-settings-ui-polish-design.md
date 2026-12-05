# 设置界面体验修复与视觉统一设计

日期：2026-12-05
状态：已批准
基础：`docs/superpowers/specs/2026-12-05-handycontrol-settings-redesign-design.md`（窗口骨架、舞台渲染、配置作用域均沿用；本设计只调整检查器外观与交互）

## 1. 意图与背景

设置窗口已经换成 HandyControl 的三段检查器，但实际使用暴露出以下问题：

- 顶部 48px 标题栏无法拖动窗口；只能点右上角按钮或右下角缩放。
- 页签「外观 / 动效 / 系统」宽度不等，最右侧还多出一个溢出下拉按钮。
- 所有设置项平铺在灰底上，没有分组容器，扫读成本高。
- 所有数值框右侧带上下调值箭头，和「滑块 + 数字框」的紧凑布局冲突。
- 所有颜色入口只能手输 HEX；预设色块只能选 12 个固定值，无法直观取任意颜色。
- 入场效果是三个开关，退场效果却是 chip 多选，两段交互不一致。
- 3D 透视、漂浮与抖动、故障特效被折叠，常用参数被藏起来。
- 显示器拓扑的蓝色虚线落点框贴边被裁切，又压在显示器标签上，看起来像一条断线。
- 右侧检查器的滚动条盖住最右列的单位和提示文字。

目标：在不改配置模型与渲染管线的条件下，把设置窗口修到「可拖动、可扫读、可选色、无遮挡」。

## 2. 目标 / 非目标 / 反目标

### 目标

1. 标题栏空白与标题区域可拖动窗口；按钮点击行为不变。
2. 三个页签等宽平分，移除最右侧溢出下拉。
3. 每个设置类别用圆角面板色卡片框起（浅色主题为纯白，深色主题为深灰）。
4. 所有 `hc:NumericUpDown` 隐藏上下箭头。
5. 单色、描边颜色、自定义色板色块都提供可视化取色器；配置仍只落 `#RRGGBB`。
6. 入场效果改成与退场效果相同的 chip 多选控件。
7. 删除 3D 透视、漂浮与抖动、故障特效的折叠，内容始终可见。
8. 显示器拓扑的虚线落点框四边完整、不压标题。
9. 检查器滚动条不再遮挡文字。

### 非目标

- 不新增、不删除、不重命名任何配置字段；不改 `AppConfig.Clone()` / `Normalize()`。
- 不改歌词引擎、SMTC、Overlay、渲染管线、舞台画布。
- 不新增 NuGet 依赖；取色复用 HandyControl 自带 `hc:ColorPicker`。
- 不改窗口骨架、三段范围划分、自动保存/热键/恢复默认语义。
- 不做设置搜索、场景预设、界面主题设置项。
- 不实现窗口大小/位置记忆。

### 反目标（做成这样算失败）

- 取色器写入后歌词颜色与预览不一致（如透明度通道被静默忽略却没有说明）。
- 卡片分组在 900×600、检查器 340px 时挤坏行布局或出现横向滚动。
- 标题栏拖动吞掉「实时预览」「⋯」「歌曲胶囊」的点击。
- 滚动条修复把内容整体裁掉，或出现横向滚动。
- 折叠组删除后参数丢失或无法恢复默认。

## 3. 约束

- WPF / .NET 10 / x64 / Windows 10 19041+；窗口 1000×700，最小 900×600。
- HandyControl 包 `HandyControls 3.5.2`；`hc:` 命名空间不变。
- 颜色配置格式为 `#RRGGBB`；`ColorHex` 是唯一的解析/格式化入口。
- 主题令牌来自 `ThemeTokens` / `ThemeDictionary.*.xaml`；浅色 `PanelBackground=#FFFFFF`，深色 `#242429`。
- 面板 XAML 目前各自复制 `GroupHeaderStyle` / `RowLabelStyle` / `HintStyle` 等局部样式；本次沿用这种「面板内自包含」方式，不引入新的共享样式字典。
- 代码注释与日志用英文；界面文案用中文。
- 工作区可能带 Low 完整性标签：构建与测试在仓库外的普通目录（如 `git worktree`）执行，避免 testhost 被拒绝访问。

## 4. 方案对比与选择

### 4.1 颜色选择

| 方案 | 做法 | 优点 | 代价 |
|---|---|---|---|
| **A 复用 `hc:ColorPicker`（选中）** | 在 Popup 里放 HandyControl 自带的完整取色器：预设色板、HSV 取色区、色相条、吸管、HEX/RGB 输入、确定/取消 | 零取色数学代码；交互完整；与 HC 控件一致 | 面板 230×356，需要 Popup；自带透明度通道要隐藏/忽略 |
| B 自绘紧凑取色器 | HSV 方块 + 色相条 + HEX + 现有 12 预设 | 尺寸和视觉完全可控 | 需要自己写颜色换算、拖拽、键盘与测试，代码量约 300 行 |
| C 系统取色对话框 | 调用 Win32 `ChooseColor` | 代码最少 | 风格陈旧、模态、不能实时预览、无法贴合主题 |

选 A：取色是已解决问题，库里有现成实现；本项目只需要把结果规范化成 `#RRGGBB`。

### 4.2 滚动条遮挡

HandyControl 的 `ScrollViewer` 模板中，`ScrollContentPresenter` 横跨两列（`Grid.ColumnSpan="2"`），滚动条叠在内容之上；滚动条本身已经贴在 `ScrollViewer` 右边缘。因此：

- **只把滚动条往右移不可行**：移进面板外侧外边距需要让 `ScrollViewer` 变宽，右对齐文字会跟着贴到新边缘，仍被覆盖；移出窗口则被裁切。
- **选中 A：给内容留右侧 gutter**——`ScrollViewer Padding="0,0,10,0"`，视觉上等价于「滚动条相对文字右移」，且不改变模板。
- B：重写 `ScrollViewer` 模板，让内容只占第 0 列。更彻底，但引入一份模板维护成本，本次不需要。
- C：把滚动条放进面板外边距并同步加内容 padding。效果与 A 相同，但多改一层布局。

选 A。

### 4.3 分组卡片

| 方案 | 做法 | 优点 | 代价 |
|---|---|---|---|
| **A 局部 Border 样式（选中）** | 每个面板定义 `GroupCardStyle`，把「组标题 + 行」包进 Border | 最轻；沿用面板内自包含样式；不影响测试宿主 | 每个面板复制 6 行样式 |
| B `hc:Card` | 用 HandyControl 的 Card 控件 | 语义化 Header | Card 自带模板与间距，还需要覆盖成当前排版；收益低 |

选 A。

### 4.4 标题栏拖动

- **选中 A：在标题栏 `Border` 上处理 `PreviewMouseLeftButtonDown`，非按钮区域调用 `DragMove()`。** 直接、可预测。
- B：依赖 `WindowChrome.IsHitTestVisibleInChrome` 附加属性。模板里的 `ContentPresenterMain` 已经设置 `True`，子元素继承/命中规则容易反复，跨版本不稳。
- C：自写标题栏模板。改动过大。

选 A。

### 4.5 折叠组

用户已确认「平铺为普通分组」：删除 `Expander` 外壳，内容始终可见；不是删除设置项，也不是改成默认展开的折叠。

### 4.6 入场效果

用户已确认改成与退场效果相同的 chip。三个 chip 分别映射 `Elastic` / `Rotate` / `FlyIn`；允许三个全部关闭（与现在三个开关全关等价），不套用退场「至少保留一个」的限制。

## 5. 已定决策

| 编号 | 决策 |
|---|---|
| D1 | 标题栏非按钮区域拖动窗口；不新增双击最大化（窗口本来无最大化按钮） |
| D2 | 页签 `ShowOverflowButton=False` + `IsTabFillEnabled=True`，三等分 |
| D3 | 每个类别一个圆角卡片；背景用 `ThemeTokens.PanelBackground`，浅色即纯白，深色用深灰；圆角 6，无边框 |
| D4 | 数字框全局隐藏上下箭头，优先用 App 级隐式样式，失败则逐控件设置 |
| D5 | 所有颜色入口复用 `hc:ColorPicker`，放在 Popup 中；取色器为「不透明-only」：隐藏透明度滑杆与 A 输入，预览和确认值都强制为不透明，写入 `#RRGGBB`；弹层顶部注明保存格式 |
| D6 | 入场效果用与退场相同的 `ChipToggleStyle`；允许全关 |
| D7 | 3D 透视、漂浮与抖动、故障特效平铺为普通卡片，删除折叠与摘要 |
| D8 | 拓扑虚线框保留真实落点模拟，只修裁切与标签重叠 |
| D9 | 滚动条用内容右侧 10px gutter 解决，不重写 ScrollViewer 模板 |
| D10 | 不改配置模型、不加依赖、不改渲染管线 |
| D11 | 三个检查器面板的右外边距从 16 收到 8：滚动条因此更贴近窗口右边，配合 10px 内容 gutter，文字与滚动条仍有 10px 间隙 |

## 6. 逐项设计

### 6.1 标题栏拖动

`SettingsWindow.xaml` 给 `NonClientAreaContent` 的最外层 `Border` 命名（如 `TitleBar`），绑定 `PreviewMouseLeftButtonDown="OnTitleBarMouseLeftButtonDown"`。

`SettingsWindow.xaml.cs`：

```csharp
private void OnTitleBarMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
{
    if (e.ChangedButton != MouseButton.Left) return;
    if (IsInteractiveSource(e.OriginalSource as DependencyObject)) return;

    try { DragMove(); }
    catch (InvalidOperationException) { /* 鼠标已释放等 */ }
}
```

`IsInteractiveSource` 沿视觉树向上查找 `ButtonBase`、`TextBoxBase`、`Slider`、`ComboBox`、`MenuItem`；命中任一即不拖动。这样「实时预览」「⋯」「歌曲胶囊」保持原点击行为，其余空白、应用名、标题区域可拖动。

不处理双击；`ShowMaxButton=False`，双击最大化没有意义。

### 6.2 页签三等分

`SettingsWindow.xaml` 的 `hc:TabControl` 增加：

```xml
ShowOverflowButton="False"
IsTabFillEnabled="True"
```

`TabPanel` 在 `IsTabFillEnabled=True` 时按 `TabControl.ActualWidth` 平分三个页签。该宽度在 resize 的测量阶段仍是上一轮的值，因此 `SettingsWindow.ApplyInspectorWidth` 会在布局提交后以 `DispatcherPriority.Loaded` 失效 HandyControl 的 `PART_HeaderPanel`，让 380px 与 340px 两个宽度都落在等分结果上。保留 HandyControl 页签的选中外观与切换动效，不额外改模板。

### 6.3 分组卡片

三个面板（`AppearancePanel` / `AnimationPanel` / `SystemPanel`）各自的 `UserControl.Resources` 增加：

```xml
<Style x:Key="GroupCardStyle" TargetType="Border">
    <Setter Property="Background" Value="{DynamicResource ThemeTokens.PanelBackground}" />
    <Setter Property="CornerRadius" Value="6" />
    <Setter Property="Padding" Value="12,10,12,12" />
    <Setter Property="Margin" Value="0,0,0,8" />
</Style>
```

并把 `GroupHeaderStyle` 的上边距改为 `0,0,0,6`（每个标题现在都是卡片第一行）。

分组映射：

| 面板 | 卡片 |
|---|---|
| 外观 | 字体与字号、颜色、描边与光晕、歌词文本 |
| 动效 | 入场效果、退场效果、节奏、音乐律动、3D 透视、漂浮与抖动、故障特效 |
| 系统 | 启动与窗口、全局热键、维护、关于 |

每个卡片内是「标题 + 原有行」，行与行之间的 8px 间距保留。卡片之间用 8px 外边距分隔；面板标题行（「外观 / 动效 / 系统」+ 恢复本范围默认）留在卡片外。

卡片不带边框；在浅色主题下靠 `#FFFFFF` 与窗口灰底 `#F6F7F9` 区分。深色主题下用 `#242429` 与 `#1B1B1F` 区分。

在 900×600 最小窗口、340px 检查器下，卡片内可用宽度约为 `340 - 24(面板左边距 16 + 右边距 8) - 10(滚动条 gutter) - 24(卡片内边距) = 282px`；现有的「84px 标签 + 滑块 + 58px 数字框 + 22px 单位」仍然放得下，滑块会变窄但不裁切。实现后必须在最小尺寸截图核对。

### 6.4 数值框去掉上下箭头

`App.xaml` 增加隐式样式（放在 `MergedDictionaries` 之后）：

```xml
<Style TargetType="{x:Type hc:NumericUpDown}"
       BasedOn="{StaticResource NumericUpDownBaseStyle}">
    <Setter Property="ShowUpDownButton" Value="False" />
</Style>
```

`NumericUpDownBaseStyle` 是 HandyControl 主题里的键（`Themes/Styles/NumericUpDown.xaml` 用它作为默认样式基类）。这会影响设置窗口内所有数字框，包括 `hc:ColorPicker` 内部的 RGB 输入——它本来也设了 `ShowUpDownButton=False`，无副作用。

如果启动时 `NumericUpDownBaseStyle` 无法解析（主题加载顺序变化），回退方案是在 `AppearancePanel.xaml`、`AnimationPanel.xaml`、`LayoutBar.xaml`、`DiagnosticsFlyout.xaml` 里每个 `hc:NumericUpDown` 上显式写 `ShowUpDownButton="False"`。实现时先用 App 级样式跑一次启动验证。

### 6.5 颜色选择：可视化取色器

#### 6.5.1 统一组件

新增 `Settings/Controls/ColorPickerPopup.cs`：

- 懒创建 `Popup` 与 `hc:ColorPicker`，第一次点击色块时才实例化，避免面板构造/单元测试时加载取色器模板。
- `Popup`：`StaysOpen=False`、`AllowsTransparency=True`、`PopupAnimation=Fade`、`Placement=Custom`，用 `CustomPopupPlacementCallback` 优先放在触发按钮下方，空间不足时翻到上方。
- `Open(Color current, FrameworkElement target)`：设置 `PlacementTarget`、`SelectedBrush = new SolidColorBrush(current)`；用 `_syncing` 防止初始化触发提交。
- 事件：`Confirmed(Color)` / `Canceled`。
- `hc:ColorPicker.Confirmed` → 读取 `SelectedBrush.Color`，用 `Color.FromRgb(r,g,b)` 去掉透明度，触发 `Confirmed`。
- `hc:ColorPicker.Canceled` 或 Popup 被外部关闭 → 触发 `Canceled`，不写配置。
- 透明度策略是「不透明-only」，保证预览与写入一致：
  - `SettingsColorPicker` 子类在 `OnApplyTemplate` 里找到 `PART_SliderOpacity` 并 `Visibility=Collapsed`；再在 `PART_PanelRgb` 中隐藏第 4 个（A）输入。
  - 监听 `SelectedBrush` 变化；只要 alpha 不是 255，就用 `Color.FromRgb` 重设回不透明（用 `_syncing` 防止递归）。这样即使用户在 HEX 里输入 `#AARRGGBB`，取色器也会立即显示不透明颜色。
  - Popup 顶部加一行 11px 说明：「颜色按 #RRGGBB 保存」。
- Popup 布局：外层 `Border` 内是「说明文字 + hc:ColorPicker」，说明文字与取色器同宽。

`SettingsColorPicker : HandyControl.Controls.ColorPicker` 只做模板部件隐藏与 alpha 钳制，不重写模板。

#### 6.5.2 单色 / 描边颜色

`AppearancePanel.xaml` 增加预览按钮样式：

```xml
<Style x:Key="ColorPreviewButtonStyle" TargetType="Button">
    <Setter Property="Width" Value="44" />
    <Setter Property="Height" Value="26" />
    <Setter Property="Cursor" Value="Hand" />
    <Setter Property="BorderBrush" Value="{DynamicResource ThemeTokens.Stroke}" />
    <Setter Property="BorderThickness" Value="1" />
    <Setter Property="Template">
        <Setter.Value>
            <ControlTemplate TargetType="Button">
                <Border Background="{TemplateBinding Background}"
                        BorderBrush="{TemplateBinding BorderBrush}"
                        BorderThickness="{TemplateBinding BorderThickness}"
                        CornerRadius="4" />
            </ControlTemplate>
        </Setter.Value>
    </Setter>
</Style>
```

单色行、描边颜色行改成两列：

```
[颜色预览按钮] [HEX 输入框]
[12 个预设色块]
[错误/Hint]
```

`ColorField` 构造函数增加一个**可选**的 `Button previewButton` 参数（测试可传 null；为 null 时不创建取色入口）：

- 点击预览按钮 → `ColorPickerPopup.Open(_selectedColor, previewButton)`。
- `RefreshUi()` 同时更新按钮背景（冻结的 `SolidColorBrush`）与 `ToolTip`（HEX）。
- Popup `Confirmed` → `ApplyUserColor(color)`，与点击预设、输入 HEX 走同一条 `ColorChanged` 路径。
- 取消不改变当前颜色。

HEX 输入、预设色块、错误提示、失焦回滚全部保留。

#### 6.5.3 自定义色板

`PaletteEditorView` 的展开编辑行做两件事：

1. **改成两行布局，修复 340px 裁切**：现有横排（20 预览 + 96 HEX + 12 个 18×18 预设）约 396px，而 340px 检查器下卡片内容只有约 274px，`HorizontalScrollBarVisibility="Disabled"` 会直接裁掉预设。改为：
   - 第一行：预览按钮 + HEX 输入框；
   - 第二行：12 个预设色块的 `WrapPanel`（264px，可换行）。
   这样在 340px 与 380px 下都不裁切。
2. **接入取色器**：
   - 预览按钮 → 用当前颜色（新建时为白色）打开同一个 `ColorPickerPopup`。
   - `Confirmed` → 把 HEX 写进 `box.Text`，再走现有 `CommitEditor(index, box, error, revertInvalid:false)`；重复色、非法值仍由现有逻辑拦截。
   - 新增色与编辑色共用一条提交路径；写完仍只调用一次 `WriteToSession()`。

焦点处理（取色器会抢走 HEX 框焦点）：

- 打开取色器前设 `_pickerOpen = true`；`box.LostKeyboardFocus` 与按钮失焦路径在 `_pickerOpen` 为真时直接返回，不取消草稿、不重渲染。
- 确认：新建色走现有 `TryAddColor` 路径（加入色板后收起编辑行）；编辑已有色走 `TryUpdateColor`（保留编辑行）。
- 取消或点击外部关闭：关闭 Popup 后把焦点还给 `box`；新建草稿保留，用户可继续手输或再次取色。之后若焦点正常移走，仍按现有规则取消草稿。
- 重渲染前先关闭 Popup，避免 `PlacementTarget` 指向已移除的预览按钮。

「+ 添加颜色」、删除、拖拽排序、16 色上限都不变。

#### 6.5.4 取色器外观

- Popup 外层加 1px 主题描边 + 4px 圆角 + 轻阴影，宽度由 `hc:ColorPicker` 的 230px 决定。
- 取色器自带的预设色板保留；它和行内的 12 个预设色块不冲突（一个是取色器通用色板，一个是项目快捷色）。
- 吸管按钮保留。

### 6.6 入场效果 chips

`AnimationPanel.xaml` 删除「入场效果」下的三个开关行，改为：

```xml
<WrapPanel x:Name="EntranceEffectChips" />
```

`AnimationPanel.xaml.cs`：

- 新增内部枚举 `EntranceEffect { Elastic, Rotate, FlyIn }`（或复用现有配置字段的 `Tag` 字符串；优先枚举，便于测试）。
- 用 `ChipToggleStyle` 创建三个 chip，`Click` 时写回对应布尔值：

```
Elastic → Animation.Elastic
Rotate  → Animation.Rotate
FlyIn   → Animation.FlyIn
```

- `ApplyConfig` 同步三个 chip 的 `IsChecked`。
- 不套用退场「至少保留一个」的限制；三个全关是合法状态。
- 为测试暴露 `internal ToggleButton EntranceEffectChip(EntranceEffect effect)`。

删除原来的 `ElasticToggle` / `RotateToggle` / `FlyInToggle` 字段、事件订阅与 `OnToggleChanged` 分支。

### 6.7 删除折叠组

`AnimationPanel.xaml`：

- 删除 `PerspectiveExpander`、`FloatExpander`、`GlitchExpander` 三个 `Expander`。
- 把三组内容分别包进 `GroupCardStyle` 卡片，标题用普通 `GroupHeaderStyle`（「3D 透视」「漂浮与抖动」「故障特效」）。
- 删除 `ExpanderStyle`、`SummaryStyle` 资源，以及三个摘要 `TextBlock`。
- 组内开关、滑块、单位、联动禁用与 Hint 全部保留。

`AnimationPanel.xaml.cs`：

- 删除 `UpdateSummaries` 与三个 Summary 引用。
- 其余 `ApplyConfig` / `UpdateEnabledStates` / 写回逻辑不变。

测试更新：

- 删除 `CollapsedGroups_StartCollapsedWithNonEmptySummaries`、`CollapsedGroupSummaries_UpdateWithValues`。
- 保留 `PerspectiveOff_DisablesDependentRowsAndKeepsTheSwitchUsable` 等联动测试。
- 新增一条冒烟断言：三个组的标题/关键行仍存在（可选，若没有合适的可视断言则省略）。

### 6.8 拓扑虚线框

`MonitorTopologyView.xaml`：

1. 标签加底色药丸，放到**左下角**，并置于虚线框上层（Grid 子元素顺序：先虚线 `Canvas`，后标签），这样默认落在左上角的虚线框不会被药丸盖住：

```xml
<Border Background="{DynamicResource ThemeTokens.PanelBackground}"
        CornerRadius="3"
        Padding="4,2"
        Margin="4"
        HorizontalAlignment="Left"
        VerticalAlignment="Bottom">
    <TextBlock Text="{Binding Label}" FontSize="10" ... />
</Border>
```

药丸背景保持不透明；虚线框从药丸后面穿过时文字仍然清晰。

2. 虚线框四边完整：在视图里用新增的纯函数 `MonitorTopology.InsetHint(hint, box.Width, box.Height, 1)` 把落点矩形夹进显示器框内（先夹尺寸、再夹位置），保证靠边放置时右/下边也不会被裁；不再额外给 `Canvas` 加 margin，避免双重偏移。`StrokeThickness="1.5"`、`StrokeDashArray="4 2"`、`Fill="#336E9BFF"` 提高可见度。
3. `TooltipFor` 追加一句「虚线框为歌词落点示意」。

`HintFor` / `HintInMonitor` 的落点数学不变；`InsetHint` 只做显示层的内缩夹紧，并补单元测试：左上角贴边、右下角贴边、矩形大于显示器框三种情况。

### 6.9 滚动条遮挡

三个面板的根 `Grid` 右边距从 16 改为 8（`Margin="16,12,8,12"`），滚动条因此贴近窗口右边 8px；同时给 `ScrollViewer` 加：

```xml
Padding="0,0,10,0"
```

HandyControl 模板的 `ScrollContentPresenter` 使用 `Margin="{TemplateBinding Padding}"`，因此内容右边界会内缩 10px，8px 滚动条及其 2px 余量不再压到单位/提示文字，文字与滚动条之间保留约 10px 间隙。

不重写模板，不把滚动条移出面板；理由见 4.2。

## 7. 测试与验收

### 自动化

在仓库外的普通目录（`git worktree`）执行：

```powershell
dotnet build FloatingLyrics.sln -c Release
dotnet test FloatingLyrics.sln -c Debug
```

新增/更新：

- `AnimationPanelTests`：删除折叠/摘要用例；新增入场 chip 的读写与全关用例。
- `ColorPickerPopupTests`（若可脱离真实 Popup 测试）：确认颜色去 alpha、取消不写、确认写 `#RRGGBB`。
- `ColorFieldTests`：构造函数增加**可选**预览按钮参数；现有用例不改，另加预览按钮背景同步与取色确认写回的用例。
- `PaletteEditorTests`：
  - 两行编辑布局下预设色块 `WrapPanel` 可换行（手动验收为主）；
  - `_pickerOpen` 期间 HEX 失焦不取消草稿；
  - 取消取色后焦点回到 HEX 框、草稿保留；
  - 确认取色后新建色加入色板 / 已有色更新。
- `MonitorTopologyTests`：新增 `InsetHint` 的左上贴边、右下贴边、矩形过大三种用例。
- 现有 `NumericRowTests` 不应受影响。

### 手动验收

- 拖动标题栏空白/应用名/标题区域可移动窗口；点击胶囊、实时预览、⋯ 不拖动。
- 三个页签等宽；最右侧无下拉；切换动效正常。
- 浅色/深色主题下卡片颜色正确；900×600 时无横向滚动、行不裁切。
- 所有数字框无上下箭头。
- 单色、描边颜色、自定义色板三处都能打开取色器；确认后歌词/舞台颜色立即变化；取消不写；HEX 仍可手输。
- 入场三个 chip 可任意组合，全关有效；退场 chip 仍至少保留一个。
- 3D 透视、漂浮与抖动、故障特效始终可见，参数可调，联动禁用正常。
- 拓扑虚线框四边完整、不压标签；主屏/副屏切换正常。
- 长面板滚动到底部，滚动条不压单位/提示文字。

## 8. 留给实现者

- 卡片内边距、预览按钮尺寸、Popup 阴影等微调。
- `ColorPickerPopup` 的具体放置回调实现（下优先、上备选）。
- 透明度滑杆隐藏失败时的处理：至少保证确认值去 alpha，不影响 `#RRGGBB` 落盘。
- App 级 NumericUpDown 样式解析失败时改用逐控件属性。
- 测试文件拆分与命名。

## 9. 风险与回退

| 风险 | 影响 | 回退 |
|---|---|---|
| `hc:ColorPicker` 在单元测试/独立面板构造时缺少主题资源 | 面板构造抛异常 | 懒创建（第一次点击才实例化），测试只构造面板不打开 Popup；必要时在测试宿主合并 HC 主题字典 |
| 取色器吸管在 `StaysOpen=False` 下点击屏幕取样会关闭弹层 | 吸管不可用 | 取色器 `PART_ButtonDropper` 选中期间把 Popup 临时设为 `StaysOpen=True`，取消选中或确认后恢复；若仍不稳定，验收时明确不承诺吸管 |
| alpha 钳制与取色器内部绑定互相触发 | 拖动色板时颜色跳变 | 用 `_syncing` 标志保护；确认路径始终 `Color.FromRgb` 去 alpha |
| `TabPanel` 的 `ActualWidth` 在 resize 测量阶段滞后一轮 | 页签宽度落在旧宽度上，溢出或留空 | `ApplyInspectorWidth` 在布局提交后以 Loaded 优先级失效 `PART_HeaderPanel`；固定 `TabItemWidth` 不可行（`TabPanel` 会缓存 `_oldSize`） |
| 标题栏拖动吃掉按钮点击 | 按钮失效 | `IsInteractiveSource` 祖先检查；手动逐按钮验证 |
| 卡片 + gutter 让最小宽度行变挤 | 滑块过窄/裁切 | 减小卡片内边距或在 340px 下减少标签列宽；以手动截图验收为准 |
| 自定义色板编辑行两行布局后仍超宽 | 预设被裁 | 预设 `WrapPanel` 已可换行；若 340px 仍溢出，减少预设间距或每行 8 个，保持可换行 |

## 10. 待确认

无。用户已确认：

1. 取色方案用 `hc:ColorPicker`。
2. 拓扑虚线框保留真实落点，修裁切与重叠。
3. 三个折叠组平铺为普通分组。
4. 滚动条问题按「内容留右侧 gutter」处理，不移动滚动条控件本身。
5. 检查器右外边距从 16 收到 8，纳入实现计划。
