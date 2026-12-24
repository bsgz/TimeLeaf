# 时叶皮肤开发规范与方法

适用版本：时叶 **3.6.0** 及之后  
皮肤格式：`schemaVersion: 1`  
分享文件扩展名：`.leafskin`

时叶的皮肤是**声明式资源包**，不执行脚本或代码。一个皮肤由 `skin.json` 清单和可选的 `logo.png` 资源组成。皮肤可以只修改颜色、字体与圆角，也可以选择三种内置渲染风格之一。

---

## 1. 快速开始

1. 复制内置清单作为起点：
   - `TimeLeaf/Skins/glass.json`（毛玻璃风格）
   - `TimeLeaf/Skins/bluearchive.json`（蔚蓝档案风格）
   - `TimeLeaf/Skins/endfield.json`（终末地风格）
2. 修改 `id`、`name`、`author`、颜色、字体和圆角。
3. 确认 `schemaVersion` 为 `1`，`renderer` 为 `glass`、`bluearchive` 或 `endfield` 之一。
4. 在时叶中打开 **设置 → 界面皮肤 → 导入皮肤文件…**：
   - 可直接导入单个 `skin.json`（或任意以 `.json` 命名的有效清单）。
   - 推荐分享 `.leafskin` 包：它本质上是 ZIP，包含 `skin.json`，以及可选的 `logo.png`。
5. 导入后皮肤会自动出现在皮肤列表中并立即切换。也可以先复制到数据目录的 `Skins` 文件夹，再重启时加载。

手工制作 `.leafskin` 包（把文件放在同一目录）：

```powershell
Compress-Archive -Path skin.json,logo.png -DestinationPath MySkin.zip
Rename-Item MySkin.zip MySkin.leafskin
```

如果皮肤不使用独立 Logo，则只打包 `skin.json`。`.leafskin` 内的文件必须位于根目录，不要把清单再套一层子目录。

---

## 2. 清单结构

最小示例：

```json
{
  "schemaVersion": 1,
  "id": "my-custom-skin",
  "name": "我的自定义皮肤",
  "description": "基于晨雾玻璃的暖灰配色。",
  "author": "你的名字",
  "renderer": "glass",
  "fontFamily": "MiSans, Microsoft YaHei UI",
  "displayFont": "Bahnschrift, Segoe UI",
  "cardRadius": 16,
  "controlRadius": 8,
  "colors": {
    "canvas": "#F3F4F3",
    "text": "#1D2421",
    "textSecondary": "#68736E",
    "primary": "#1B6653",
    "primaryText": "#FFFFFF",
    "accent": "#1B6653",
    "accentText": "#FFFFFF",
    "highlight": "#1B6653",
    "onDark": "#FFFFFF",
    "onDarkMuted": "#D2D8D5",
    "surfaceTint": "#BEFFFFFF",
    "darkTint": "#E81D2421",
    "border": "#241D2421",
    "track": "#E7ECE9",
    "secondaryBar": "#B9C4BE",
    "input": "#F9FAFA",
    "selected": "#E9EEEB",
    "hover": "#141D2421",
    "danger": "#9A3E37",
    "error": "#9A3E37",
    "popup": "#FAFAFBFA",
    "footer": "#D9FAFBFA",
    "subsurface": "#A6F7F8F7",
    "toggleOff": "#B4BDB8",
    "scrollRail": "#111D2421",
    "scrollThumb": "#727D78",
    "scrollThumbHover": "#858F8A",
    "scrollThumbDrag": "#4F5B56",
    "tooltip": "#F21D2421",
    "hint": "#7C8782",
    "filterSurface": "#A6FFFFFF",
    "selection": "#661B6653",
    "focusRing": "#1B6653",
    "separator": "#141D2421",
    "topBarText": "#5D6863",
    "topBarButton": "#0D1D2421"
  }
}
```

### 顶层字段

| 字段 | 必填 | 规则 |
| --- | --- | --- |
| `schemaVersion` | 是 | 必须为整数 `1`。后续不兼容格式会递增版本号。 |
| `id` | 是 | 3–48 个字符，只允许字母、数字、`-`、`_`。建议小写并用连字符，例如 `my-warm-glass`。 |
| `name` | 是 | 1–50 个字符，显示在皮肤列表里。 |
| `description` | 否 | 最多 300 个字符，用于说明配色或风格。 |
| `author` | 否 | 最多 80 个字符。 |
| `renderer` | 是 | `glass`、`bluearchive` 或 `endfield`，决定背景与装饰的绘制方式，见第 4 节。 |
| `fontFamily` | 是 | 界面字体栈，1–200 个字符。使用系统可用字体，并给出中文回退字体。 |
| `displayFont` | 是 | 大数字与指标字体栈，1–200 个字符。 |
| `cardRadius` | 是 | 卡片圆角，0–32。`glass` 常用 16，`bluearchive` 常用 8，`endfield` 为 0。 |
| `controlRadius` | 是 | 按钮、输入框、筛选控件圆角，0–32。 |
| `colors` | 是 | 必须包含第 3 节的全部必填 Token，可附加自定义 Token。 |

### 颜色语法

- 支持 `#RGB`、`#RRGGBB`、`#AARRGGBB`（Windows/WPF 顺序的 Alpha 在前，例如 `#BEFFFFFF`）。
- 带 Alpha 的颜色会用在半透明表面、悬停、边框和选中高亮上。
- 所有颜色必须是合法颜色字符串，否则导入失败；缺少任一必填 Token 也会失败。
- 清单中的值不要写 CSS `rgba()`、`oklch()`、颜色名称或渐变表达式。

---

## 3. 颜色 Token

| Token | 用途 |
| --- | --- |
| `canvas` | 窗口最外层底色。 |
| `text` | 主文字、标题、正文。 |
| `textSecondary` | 次要文字、表头、说明文字。 |
| `primary` | 主操作按钮底色、主要图表数据色。 |
| `primaryText` | 主操作按钮上的文字色。 |
| `accent` | 单一强调色：当前皮肤中的状态点、备份提示等。 |
| `accentText` | 强调色上的文字色。 |
| `highlight` | 可点击链接、焦点数值、菜单图标的高对比色。 |
| `onDark` | 深色面板上的主文字。 |
| `onDarkMuted` | 深色面板上的次要文字。 |
| `surfaceTint` | 浅色卡片、面板的填充色（可带 Alpha）。 |
| `darkTint` | 深色强调卡与深色命令栏的填充色。 |
| `border` | 卡片、输入框、分隔线的低对比度边界。 |
| `track` | 空进度、图表基准轨道。 |
| `secondaryBar` | 图表与进度条的辅助数据色。 |
| `input` | 输入框与编辑器的填充色。 |
| `selected` | 当前选中项（导航、周期选择）的背景色。 |
| `hover` | 悬停叠加层与极弱交互底色。 |
| `danger` | 危险操作与错误相关提示色。 |
| `error` | 表单校验与状态错误文字色。 |
| `popup` | 设置菜单、弹出层的底色。 |
| `footer` | 底部状态栏底色。 |
| `subsurface` | 网站明细等展开区域的次级表面。 |
| `toggleOff` | 关闭状态开关轨道。 |
| `scrollRail` | 滚动条轨道。 |
| `scrollThumb` | 滚动条滑块。 |
| `scrollThumbHover` | 滚动条滑块悬停色。 |
| `scrollThumbDrag` | 滚动条滑块拖动色。 |
| `tooltip` | 工具提示背景。 |
| `hint` | 搜索框占位提示文字。 |
| `filterSurface` | 搜索框与筛选控件表面。 |
| `selection` | 文本选中高亮。 |
| `focusRing` | 键盘焦点描边。 |
| `separator` | 菜单项之间的细分割线。 |
| `topBarText` | 顶栏内的次要文字。 |
| `topBarButton` | 顶栏状态区和「设置」按钮的底色。 |

> 当前界面所有数值都使用 Tabular 等宽数字。皮肤不应通过缩小到不可读字号来塞内容——布局尺寸由程序统一管理。

---

## 4. 渲染器与可选资源

`renderer` 决定背景、顶栏和面板的绘制方式；颜色 Token 决定具体配色。

### `glass`：晨雾玻璃

- 绘制带模糊背景采样和半透明表面，支持用户自定义背景图片、毛玻璃开关与面板透明度。
- 顶栏是半透明浅色玻璃条。
- 圆角由 `cardRadius` / `controlRadius` 控制。
- 推荐保持单一主色，不要使用高饱和多色霓虹。

### `bluearchive`：蔚蓝档案

- 使用内置几何网格背景（斜向亮带、交叉线、十字点）。
- 顶栏为浅色表面，支持独立的品牌标题标志。
- 面板为白色平面卡，按钮和选中态使用 `primary` / `selected` / `accent`。
- 可附带 `logo.png`：透明 PNG，最大 512 KB，建议宽高不超过 1024px。没有 `logo.png` 时回退到程序内置的时叶 BA 风格标志。
- `logo.png` 只在 `renderer: bluearchive` 时生效，其他渲染器忽略它。

### `endfield`：终末地

- 纸白底色配内置等高线纹理；顶栏为深色命令栏，标题文字使用 `topBarText`。
- 面板为直角、细线边界，大卡片顶部有一段粗墨色页签。
- 当前导航项和当前时间周期使用实心强调色块，数字采用宽体等宽显示。
- 不应携带 `logo.png`；品牌位置使用文字标题。

当前版本不允许在皮肤包里加入自定义脚本、着色器、HTML、CSS 或可执行文件。`.leafskin` 只读取根目录的 `skin.json` 与可选 `logo.png`，其他条目会被忽略。需要新的绘制风格时，需要向程序源码添加新的渲染器并用新版本发布。

---

## 5. 导入、导出与存储

### 应用内操作

- **设置 → 界面皮肤 → 导入皮肤文件…**：支持 `.leafskin`（推荐）和 `.json` 清单。
- **设置 → 界面皮肤 → 导出当前皮肤…**：把当前使用的皮肤导出为 `.leafskin`。`glass` / `endfield` 只写清单；`bluearchive` 会附带 `logo.png`。
- 导入成功后自动热切换到新皮肤，并保存到 `preferences.json`。
- 皮肤切换带有短暂淡入/位移动画；系统开启“减少动态效果”时立即切换。

### 文件位置

导入的用户皮肤保存在当前数据目录的 `Skins` 文件夹：

- 安装版：`%LOCALAPPDATA%\TimeLeaf\Skins\`
- 便携版：程序目录 `Data\Skins\`

每个皮肤保存为 `<id>.json`，若有 Logo 则同时保存 `<id>.png`。用户皮肤的 `id` 如果与内置皮肤或已导入皮肤冲突，导入器会自动改成 `<原 id>-imported`、`<原 id>-imported-2`……并在显示名称后追加“（导入）”，避免覆盖内置皮肤。

> 加密自动备份当前主要保存统计、偏好、外观与应用名称缓存，不包含 `Skins` 用户皮肤目录；请把 `.leafskin` 原包留档，或导入后换设备时重新导入皮肤包。

### 校验规则

导入时会检查：

- 文件不超过 4 MB；`skin.json` 不超过 256 KB；`logo.png` 不超过 512 KB 且必须是有效 PNG。
- `schemaVersion` 必须为 `1`，`renderer` 必须是受支持值。
- `id`、`name`、`description`、`author`、字体字段、圆角范围与全部必填 Token。
- 缺字段或无效颜色会显示具体错误，不会安装半成品皮肤。

---

## 6. 设计检查清单

- [ ] 只使用一种主要强调色；不要同时让两个高饱和色抢焦点。
- [ ] 文字与背景对比足够，深色顶栏上的 `topBarText`、`topBarButton` 要可读。
- [ ] 图表主数据色与辅助数据色保持区分。
- [ ] 输入框、按钮、焦点环、禁用态在浅色和深色表面均可辨识。
- [ ] 不要合并或删除必填 Token，不要把透明度误写成 `#RRGGBBAA` 顺序。
- [ ] 字体栈包含可用的中文回退字体，例如 `Microsoft YaHei UI`。
- [ ] 分享前用应用内“导出当前皮肤”生成 `.leafskin`，并在干净配置文件下重新导入验证。
- [ ] 不要在分享包中放入个人信息、密钥或未授权的商标/游戏素材。

---

## 7. 源码位置

- 皮肤清单：`TimeLeaf/Skins/*.json`（嵌入程序集）
- 皮肤定义与资源生成：`TimeLeaf/SkinManager.cs`
- 导入/导出与校验：`TimeLeaf/SkinPackages.cs`
- 热切换与皮肤设置页：`TimeLeaf/SkinUi.cs`
- 玻璃/BA/终末地面板绘制：`TimeLeaf/Glass.cs`
- 自动测试：`TimeLeaf/Smoke.cs`（`build.py --test`）
