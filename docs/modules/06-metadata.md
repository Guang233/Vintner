# M06 元数据获取与匹配

对应需求：FR-META-*

## 1. 总体流程

```
线索提取（M01 §2.4）
  → 名称规范化
  → 选择数据源（按游戏类别与强线索）
  → 并行查询候选
  → 打分排序
  → 自动采用 / 交给用户确认
  → 拉取详情 → 字段合并（尊重用户锁定字段）→ 下载媒体
```

全程作为后台任务执行，不阻塞添加与启动。

## 2. 数据源（提供者）

所有数据源实现统一的 `IMetadataProvider` 能力声明：是否支持按名称搜索、按 ID 查询、提供哪些字段/媒体、是否需要凭据、限流参数。

| 提供者 | 适用 | 凭据 | 主要字段 | 优先级 |
|---|---|---|---|---|
| VNDB | 视觉小说 | 不需要 | 多语言标题与别名、简介、发售日期、开发商、标签、封面（含 NSFW 分级）、截图 | P0 |
| Bangumi | 视觉小说/游戏（中文用户） | 可选 Access Token（不填时无法检索成人条目） | 中文名、简介、标签、封面、评分 | P1 |
| Steam 商店 | 通用游戏 | 不需要 | 名称、简介、开发/发行商、发售日期、类型、截图、背景图 | P0 |
| IGDB | 通用游戏 | 需要 Twitch Client ID + Client Secret | 名称、别名、简介、发售日期、公司、类型、封面、截图 | P1 |
| SteamGridDB | 仅媒体 | 需要 API Key | 封面（600×900 等）、背景（Hero）、Logo、图标 | P0 |

> 开源项目不内置任何凭据（约束 C-2）。需要凭据的数据源未配置时自动跳过，并在设置页提示如何申请。

### 2.1 VNDB

- 接口：HTTP API v2（Kana），`POST https://api.vndb.org/kana/vn`，JSON 请求体包含 `filters` 与 `fields`；
- 搜索：`filters: ["search", "=", "<名称>"]`；按 ID：`["id", "=", "v17"]`；
- 字段：`title, alttitle, titles{title,lang,latin,official,main}, aliases, description, released, developers{name}, tags{name,rating,spoiler}, image{url,sexual,violence}, screenshots{...}, length_minutes, rating`；
- 简介中包含 VNDB 自有标记（`[url=…]`、`[spoiler]`），转换为 Markdown 子集；剧透标签默认折叠，标签按 `spoiler` 级别过滤；
- `image.sexual`/`violence` 分级用于 NSFW 策略（§7）；截图另取 `screenshots{sexual,violence,dims}`，用于挑选替代背景（§6.1）；
- 遵守官方限流，失败时指数退避。

### 2.2 Bangumi

- 搜索：`POST https://api.bgm.tv/v0/search/subjects`，筛选条目类型为游戏；
- 详情：`GET https://api.bgm.tv/v0/subjects/{id}`（`name`、`name_cn`、`summary`、`tags`、`images`、`infobox`）；
- 必须携带可识别的 User-Agent（架构文档 §6.5）；
- 用户填写 Access Token 后以 Bearer 方式携带，可检索成人条目；
- `infobox` 中的“开发”“发行日期”等字段需解析其键值结构。

### 2.3 Steam 商店

- 搜索：`GET https://store.steampowered.com/api/storesearch/?term=<名称>&l=<语言>&cc=<地区>`；
- 详情：`GET https://store.steampowered.com/api/appdetails?appids=<id>&l=<语言>`；
- 属于非公开文档接口，限流较严（约每 5 分钟 200 次），需本地限流与缓存；
- 有 Steam AppID 线索（`steam_appid.txt`、Steam 游戏）时直接按 ID 查询，置信度 1.0；
- 图片：竖版封面/背景/Logo 使用 Steam CDN 上按 AppID 组织的库图片路径，404 时回退到 SteamGridDB。

### 2.4 IGDB

- 用户填写 Twitch Client ID 与 Secret；Vintner 以 Client Credentials 方式向 `https://id.twitch.tv/oauth2/token` 换取 App Access Token，缓存至过期前；
- 查询：`POST https://api.igdb.com/v4/games`，Apicalypse 语法，如 `search "<名称>"; fields name,alternative_names.name,summary,first_release_date,involved_companies.company.name,involved_companies.developer,genres.name,cover.image_id,screenshots.image_id,external_games.*; limit 20;`；
- `external_games` 可得到 Steam/GOG 等外部 ID，用于交叉验证；
- 限流约 4 次/秒。

### 2.5 SteamGridDB

- `Authorization: Bearer <API Key>`；
- 查找游戏：`GET /api/v2/search/autocomplete/{名称}`，或按平台 ID：`GET /api/v2/games/steam/{appid}`；
- 媒体：`/api/v2/grids/game/{id}?dimensions=600x900`、`/heroes/…`、`/logos/…`、`/icons/…`；可按 `nsfw`、`humor`、`styles` 过滤；
- 封面选择器（FR-META-06）：列出多张候选供用户挑选。

### 2.6 扩展（P2）

DLsite（按 RJ 编号直接查询，非官方接口，可能变动）、ErogameScape（批评空间）、PCGamingWiki（AppID 映射与存档位置）等，以独立提供者接入。

## 3. 数据源选择

| 条件 | 查询顺序 |
|---|---|
| 有 Steam AppID | Steam（按 ID）→ SteamGridDB（按 Steam ID 取媒体） |
| 有 GOG ID | IGDB（`external_games` 反查）→ SteamGridDB |
| 有 VNDB ID / DLsite 编号 | 对应提供者按 ID |
| 线索显示为视觉小说（引擎为 KiriKiri/Ren'Py/Artemis/…，名称含假名，用户选择了 Galgame 模板） | VNDB + Bangumi（并行）→ SteamGridDB |
| 其他 | Steam + IGDB（并行）→ 无结果再试 VNDB → SteamGridDB |

用户可在设置中调整各类别的数据源顺序，或为单个游戏指定数据源。

## 4. 名称规范化

对线索中的名称与候选标题使用同一套规范化：

1. Unicode NFKC（全角转半角、兼容字符归一）；
2. 转小写；
3. 去除括号内容：`[...]`、`(...)`、`【...】`、`（...）` 中的版本/汉化/发行组标记；
4. 去除噪声词（数据文件维护，多语言）：`setup`、`launcher`、`x64`、`win64`、`v1.2.3`/`ver.1.02`、`chs`、`cht`、`汉化版`、`中文版`、`免安装`、`完全版`、`Steam版`、`DL版`……
5. 去除标点，压缩空白；
6. 驼峰与分隔符拆分：`MyGameTitle` / `my_game-title` → `my game title`。

**同时保留原始名称**，日文/中文标题不进行罗马字或拼音转换后再比较（转换易失真），而是与候选的所有语言标题、别名分别比较。

## 5. 候选打分

对每个候选计算 0–1 的置信度：

| 维度 | 权重 | 说明 |
|---|---|---|
| 标题相似度 | 主要 | 规范化后与候选**所有**标题/别名比较，取最大值；相似度为 token-set 比率与 Jaro-Winkler 的组合 |
| 强 ID 命中 | 直接 1.0 | AppID、VNDB ID、RJ 编号等 |
| 开发商匹配 | 加分 | PE `CompanyName` 与候选开发商的相似度 |
| 年份匹配 | 加分 | PE 文件版本日期/文件时间与发售年份接近 |
| 类型一致 | 加分/减分 | 推断为视觉小说而候选来自非 VN 数据源时略降 |
| 多源一致 | 加分 | 两个数据源的最佳候选互相印证（IGDB 外部 ID、VNDB 外链指向同一 Steam ID 等） |

判定规则：

- 最高分 ≥ 0.90 且领先第二名 ≥ 0.10 → **自动采用**（可在设置中关闭自动采用）；
- 0.60 ~ 0.90 → 标记“待确认”，在游戏卡片上显示提示，用户从候选列表中选择；
- < 0.60 或无候选 → 标记“未匹配”，引导手动搜索或输入外部 ID/URL（粘贴 VNDB/Steam/Bangumi 链接即可解析 ID）。

权重与阈值作为配置项，并以真实样本集（见 §9）回归调优。

## 6. 字段合并

- 每个字段维护**数据源优先级**（可配置），默认：
  - 标题：用户元数据语言偏好下的官方标题（VNDB `titles` 按语言选择 / Bangumi `name_cn` / Steam 本地化名称）；
  - 封面、背景、Logo：SteamGridDB（用户已选）> Steam > VNDB > IGDB；
  - 来源都没有的封面、背景或 Logo，如果游戏在 Steam 上（VNDB、Bangumi 的外部链接给出 AppID），再向 Steam 取一次库图片（不需要 Key，也不把 Steam 记为已关联的数据源）；
  - 简介：用户语言 > 原语言；数据源顺序同查询顺序；
  - 标签：合并去重，VNDB 标签按评分阈值过滤，并映射到 Vintner 统一标签（可选）；
- 合并结果写入 `Game` 有效值，**跳过 `LockedFields` 中的字段**（数据模型 §4）；
- 各数据源原始响应保存在 `MetadataLink.RawSnapshot`，切换偏好或优先级时无需重新联网即可重算。

### 6.1 没有背景图时

VNDB 和 Bangumi 都不提供背景图，没有 SteamGridDB Key、也不在 Steam 上的 galgame 因此没有背景。详情页按下面的顺序找替代（`Core/Metadata/HeroArtwork`，只在显示时选择，不写入 `Game.Hero`）：

1. 游戏自己的背景图；用户在图片选择中清除过背景（背景字段锁定且为空）时，到此为止，不再找替代；
2. 一张截图：只看前 4 张（VNDB 按版本列出截图，靠前的通常是游戏开头，靠后的可能剧透），取第一张宽高比不小于 1.25、并且被来源评为安全的截图。VNDB 截图的性和暴力投票平均分都低于 0.5 才算安全，这比 NSFW 判定（性 ≥ 1）更严格；不论 NSFW 设置如何，自动替代都只用安全截图。旧版本保存的截图没有评分和尺寸，退回只看 NSFW 标记；
3. 封面：卡片底色取封面自己的颜色（封面解码成 1 px 宽，拉伸成上下两色的渐变，再压暗），完整、清晰的封面立在卡片左侧，标题和按钮在封面右边。不模糊封面，也不把竖版封面裁成横条；
4. 都没有时，按标题生成的渐变色加首字母。

用户也可以手动指定：图片选择的“背景”候选里包含 Steam 库图片和所有截图；详情页截图的右键菜单有“设为背景”。手动选的背景会下载保存并锁定字段。

## 7. NSFW 策略（FR-META-08）

| 设置 | 行为 |
|---|---|
| 显示 | 正常显示 |
| 模糊（默认） | 封面/截图以模糊显示，悬停或点击后显示 |
| 隐藏 | 优先选择分级安全的图片，无可替代时显示占位图 |

判定依据：VNDB `image.sexual` 等级、SteamGridDB `nsfw` 标志、Bangumi 条目 `nsfw` 字段。用户可对单张图片手动标记。

## 8. 缓存与限流

- HTTP 响应缓存：`<cache>/http/`，按提供者设置 TTL（详情 7 天，搜索 1 天）；
- 媒体文件：选中的图片下载到 `<data>/media/<gameId>/`（持久），候选预览图放缓存；
- 每个提供者独立令牌桶限流 + 429/5xx 退避重试；批量刷新（FR-META-09）通过任务队列限制并发。

## 9. M3 实现状态

已实现：

- 提供者：VNDB、Bangumi（可选 Access Token）、Steam 商店、SteamGridDB（需 API Key，仅图片）；IGDB 未实现；
- 流程：添加游戏后自动排队查询（设置可关），按 §3 选择提供者顺序（引擎文件或假名判定为视觉小说时 VNDB → Bangumi → Steam，否则 Steam → VNDB → Bangumi），有 `steam_appid.txt` 时按 AppID 直接查询；
- 规范化与打分：§4 的规范化（不移除“体验版/demo”，否则试玩版与正式版无法区分）；相似度取 Jaro-Winkler（长度差异大时降权）与字符二元组 Dice 的较大值，前缀包含视为相关但不等同；“主标题 + 副标题”视为同一作品（0.93）；
- 自动采用规则（实测后调整）：按提供者顺序逐个判断，**只在同一提供者内部比较领先幅度**——不同提供者同时精确命中是互相印证而不是冲突；最佳为精确匹配且同提供者内没有第二个精确匹配，或 ≥ 0.90 且领先 ≥ 0.10；其他提供者中满足同样条件的候选作为次要来源一并关联；
- 合并：标题按设置取界面语言的官方标题或原名；界面为中文时优先使用 Bangumi 的中文简介；锁定字段不被覆盖，用户在详情页编辑的字段自动锁定，可一键解锁；
- 媒体：封面/背景/Logo 下载到 `<data>/media/<gameId>/`（文件名带时间戳以避免缓存旧图），截图只保存 URL、显示时缓存到 `<cache>/images/`；
- NSFW：显示 / 模糊（默认，悬停显示）/ 隐藏；
- 凭据：Linux 存入 Secret Service（`secret-tool`），不可用时回退到权限 0600 的 `<config>/credentials.json`；Windows 用 DPAPI 加密；M2 存在设置文件里的 GitHub Token 启动时自动迁移；
- 缓存：HTTP 响应按提供者缓存到 `<cache>/http/<provider>/`（搜索 1 天、详情 7 天），提供者独立节流，429/5xx 退避重试。

与设计的差异：媒体没有单独的 `MediaAsset` 表，而是以 JSON 列 `Cover`/`Hero`/`Logo`/`Screenshots` 存在 `Game` 上；`Tag`/`Company` 也暂为 JSON 字符串列表。批量刷新只提供“为所有缺少信息的游戏获取”。

## 10. 测试要点

- 规范化：中日英混合名称、带版本/汉化标记、全角字符的样本快照测试；
- 打分：建立**匹配样本集**（目录名/exe 信息 → 期望的外部 ID），统计自动采用的准确率与召回率，作为调整阈值的依据；
- 各提供者使用录制的响应做契约测试，避免测试依赖网络；
- 锁定字段在刷新后不变。
