# 工单 #33 验收记录：鼠标视差透视（3D 透视随鼠标改变）

- 验收日期：2027-01-01（UTC+8 晚间）
- 分支：`integration/mouse-parallax`，代码验收基线 `f832c55`（#28–#32 与评审修复全部合入；文档同步提交另计）
- 对应规格：GitHub Issue #27；实现工单：#28 开关/配置/3D 管线启用、#29 单开视差映射/包络/每帧矩阵、#30 平滑与收敛停帧、#31 双开叠加与 1.5× 上限、#32 设置页舞台预览、#33 本验收工单
- 验收人：自动化实现（Windows 实机构建/全量测试 + 文档核对）；最终桌面目视由用户在 Windows 桌面完成（见 §5）
- 设计记录：`docs/superpowers/specs/2027-01-01-mouse-parallax-design.md`

## 1. 验收环境

| 项 | 值 |
|---|---|
| 主机 | Windows 11 实机，登录用户 `11355`；通过 SSH `11355@10.0.2.2`（PowerShell 7）操作，SSH 会话位于 Session 0 |
| .NET SDK | 10.0.405（macOS 本机无 SDK，所有 dotnet 操作经 ssh 到 Windows） |
| 源码同步/构建目录 | `C:\Users\11355\Documents\fl-builds\integration`（在仓库外，按 `git ls-files` 同步集成分支文件） |
| 权威仓库 | `C:\Users\11355\Documents\MyPorjects\FloatingLyrics`（`master` 未被改写，工作分支见集成分支说明） |
| 用户数据目录 | `%APPDATA%\FloatingLyrics`（本轮自动化环节未启动 GUI、未读写用户配置） |
| 既有运行中实例 | `C:\Users\11355\Desktop\FloatingLyrics.exe`（旧版本，仍在 Session 1 运行，未被替换或关闭） |

## 2. 验收结论总表（对应工单 #33 验收标准）

| # | 验收项 | 结论 | 关键证据 |
|---|---|---|---|
| 1 | Windows 仓库外 worktree `dotnet build FloatingLyrics.sln -c Release` 与 `dotnet test FloatingLyrics.sln -c Debug` 全绿 | ✅ 通过 | Debug：Core 430/430、App 612/612，0 失败、0 跳过（共 1042）；Release：0 错误，仅 2 条既有 `WFO0003` 警告（§3） |
| 2 | 用户在真实桌面目测四种开关组合与设置页预览 | ⏳ 待用户确认 | 桌面目视验收步骤见 §5；本轮未自动启动 GUI/未改用户配置 |
| 3 | 验收记录与样张/截图证据归档 | ✅ 自动化证据归档；桌面截图待用户目测后补 | 本记录归档于 `docs/acceptance/2027-01-01-mouse-parallax.md`；样张为单元测试与矩阵包络验证 |
| 4 | `GLOSSARY.md` 两术语与实现一致；设计要点落盘；无新增 ADR | ✅ 通过 | 术语「随机 3D 透视」「鼠标视差透视」在库；设计记录落盘；未新增 ADR（符合可逆/非反直觉/非重大取舍判定） |
| 5 | 平均私有工作集 ≤55MB、峰值 ≤60MB，空闲无多余光标读取与帧合成 | ⏳ 待新构建实机采样 | 机制已由测试覆盖（无可见行/隐藏不轮询、收敛不额外合成、帧时钟运行期间轮询不重复读光标）；内存需在运行新构建时用 `tools/measure-memory.ps1` 实测 |
| 6 | 最新构建可供用户最终目测确认 | ✅ 构建可用 | Release 构建成功于 `fl-builds\integration`；用户可按 §5 运行或 publish |

## 3. 构建与测试结果

- Debug 全量：`dotnet test FloatingLyrics.sln -c Debug --nologo -v q`
  - `FloatingLyrics.Core.Tests`：通过 430，失败 0，跳过 0
  - `FloatingLyrics.App.Tests`：通过 612，失败 0，跳过 0
  - 合计 1042 条测试通过（基线 master 为 399 + 550 = 949；本轮新增 93 条）
- Release 构建：`dotnet build FloatingLyrics.sln -c Release --nologo -v q`
  - 0 错误；2 条既有 `WFO0003`（app.manifest 高 DPI 设置迁移提示）

### 3.1 已由测试锁定的行为（对应规格）

- 配置：`PerspectiveParallax` 默认 `false`、Clone 复制、旧 JSON 缺字段落 `false`、`Normalize()` 显式保留、`SettingsScopes` 重置与白名单同步。
- 设置面板：新开关位于「3D 透视」下方、写入/回显配置；四种开关组合下四滑块启用/禁用与不透明度；提示文案为「需开启『3D 透视』或『鼠标视差透视』」。
- Core 姿态数学：仅视差 / 仅随机 / 双开 / 全关四态；归一化夹紧、50% 增量、面向光标方向（矩阵投影验证右/左/上/下边缘后退）；160 DIP smoothstep 衰减；双开 ±1.5×钳制且四方向有响应；roll 与 strength 不受鼠标影响；140ms 指数平滑无过冲与 0.05° 收敛。
- 布局与投影：任一 3D 开关启用 2x 纹理/3D 留白；双开/单开包络覆盖允许姿态（33×33 网格 + 曲线采样 + 步长保护余量，独立 161 步密测校验不裁切）；基础姿态静止居中位置不偏移；仅视差路径不额外消耗随机数，`FL_DETERMINISTIC_SEED` 可复现；两开关全关时既有扁平布局不变。
- 桌面驱动：`ParallaxMotion` 状态机（目标、平滑、收敛吸附、Reset 回基础姿态、`NeedsFrame`）；`LineRenderSurface.Invalidate` 与合成器覆盖矩阵；轮询仅开关开启且 `_userVisible` 且有可见行时运行，帧时钟运行期间不重复读取光标，收敛后无额外合成。
- 设置舞台：槽位独立 `ParallaxMotion`、与桌面同一映射与平滑、离开回正、双开保留随机基态、160 DIP 外不触发、退出/淡出槽位不参与、舞台区域外光标返回空不触发；关闭视差/无槽位时不读取光标。

## 4. 文档与领域模型一致性

| 文档 | 核对结论 |
|---|---|
| `GLOSSARY.md` | 「随机 3D 透视」「鼠标视差透视」词条与实现一致：鼠标视差是独立姿态来源，光标靠近按位置轻微倾斜、远离回正，同开时在随机透视基础上叠加、单开以平面为基础。 |
| `docs/superpowers/specs/2027-01-01-mouse-parallax-design.md` | 设计记录已落盘，决策与最终实现（140ms、160 DIP、50%、1.5×、60ms 轮询、包络、舞台）一致。 |
| `CLAUDE.md` | 帧调度与配置说明已同步补充鼠标视差的 60ms 轮询唤醒与关帧策略。 |
| `docs/adr/` | 未新增 ADR（改动可逆、不反直觉、不构成艰难取舍）。 |

## 5. 待用户完成的桌面目测步骤

自动化环节按惯例未启动新 GUI、未修改 `%APPDATA%\FloatingLyrics\config.json` 与桌面上运行的旧版 exe（避免干扰正在使用的实例）。请用户在 Windows 桌面完成最终目测：

1. 用最新集成分支构建/启动（仓库外构建目录 `C:\Users\11355\Documents\fl-builds\integration` 下 `dotnet run --project src\FloatingLyrics.App\FloatingLyrics.App.csproj -c Release -- --preview`，或按仓库发布命令产出 exe 后运行）。
2. 打开 设置 → 动画：
   - 仅关随机 3D 透视、开「鼠标视差透视」：光标远离歌词时歌词扁平；靠近歌词（含 160 DIP 内）出现随位置变化的轻微倾斜，离开平滑回正；设置页预览舞台同样响应。
   - 同时开随机 3D 透视与鼠标视差透视：每行随机倾斜保留，光标靠近在其上叠加轻微变化，离开回到该行随机姿态。
   - 关「鼠标视差透视」：恢复原有随机 3D 透视观感；两开关全关恢复扁平歌词。
3. 观察倾斜方向（面向光标/光标侧后退）、平滑无过冲、静止后不持续占用 60fps、无裁切或窗口尺寸跳动。
4. 如需复核内存门禁，在运行新构建时执行 `pwsh -File tools/measure-memory.ps1 -Minutes 10`（均值 ≤55MB、峰值 ≤60MB）。
5. 目测通过后在本工单 #33 勾选并关闭。

## 6. 备注与已知限制

- 代码评审（Standards + Spec 双轴）后修复了：`Normalize()` 未登记新字段、包络采样严谨性、舞台退出槽位仍参与视差、舞台外光标误触发、帧时钟运行期间轮询重复读光标；修复后全量测试 1042 条通过。
- 设置变更导致的整行重建会把该行视差平滑状态重置为基础姿态（与既有重排/重新随机同批次发生），规格接受。
- 包络为保守采样 + 步长保护余量，非解析证明；独立密测网格在极端角度与长行下验证内容不裁切。
