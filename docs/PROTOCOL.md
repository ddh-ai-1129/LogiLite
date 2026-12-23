# HID++ 笔记

LogiLite 用到的协议细节，全部来自本机实测 + Solaar / OpenLogi 文档交叉核对。
记在这里是因为**这些坑踩过一遍不想再踩**。

## 报文格式

HID++ 2.0 走 usage page `0xFF00` 的 HID 集合，两个集合：

| usage | 报文 | 大小 | 用途 |
|---|---|---|---|
| 1 | `0x10` | 7 字节 | 短报文（HID++ 1.0 寄存器请求也从这里发） |
| 2 | `0x11` | 20 字节 | 长报文（HID++ 2.0 请求/应答、1.0 长寄存器应答） |

20 字节长报文布局：

```
byte 0      0x11
byte 1      设备索引（1–6 = 接收器配对槽；0xFF = 接收器自身 / 有线直连设备）
byte 2      特性索引（feature index）
byte 3      上半 = 功能号 func，下半 = 软件 ID (swid 1..15)
byte 4..19  16 字节参数
```

- 应答里的 `swid` 原样回显 → 用它把应答和请求配对
- 错误应答：`byte3 & 0x80`，`byte4` = 错误码（1 UNKNOWN / 2 INVALID_ARGUMENT / 3 OUT_OF_RANGE …）
- 请求特性索引要先用 `0x0000 ROOT` 的 `getFeature(featureId)` 换（LogiLite 有缓存）

## 用到的特性

| ID | 名称 | 用途 |
|---|---|---|
| `0x0000` | ROOT | `getFeature(id)` → 特性索引 |
| `0x0001` | FEATURE_SET | 枚举设备支持的全部特性（诊断面板用） |
| `0x0003` | DEVICE_FW_VERSION | 固件实体（`BL1` / `MPM`）+ 原始字节 |
| `0x0005` | DEVICE_NAME | 设备名（很多设备只是通用名如 `Wireless Mouse`） |
| `0x1000` | BATTERY_STATUS | 电量 % |
| `0x1001` | BATTERY_VOLTAGE | 电压 mV + 标志位（无百分比，需估算） |
| `0x1004` | UNIFIED_BATTERY | 电量 % + 充电状态 + 外部供电 |
| `0x2201` | ADJUSTABLE_DPI | 普通 DPI |
| `0x2202` | EXTENDED_ADJUSTABLE_DPI | 扩展 DPI（X/Y、LOD） |

## 电量

`0x1004` / `0x1000` 的 `getStatus`（fn 1）返回 4 字节参数：
`[电量 %, 电量状态位, 充电状态, 外部供电]`
充电状态：`0` 放电、`1` 充电、`2` 慢充、`3` 充满、`4` 故障。

`0x1001` fn 0 返回 3 字节：`[电压高, 电压低, 标志位]`（mV 大端）。见 [COMPATIBILITY.md](COMPATIBILITY.md#0x1001-的百分比是估算)。

## DPI：2201 vs 2202

| fn | `0x2201` ADJUSTABLE_DPI | `0x2202` EXTENDED_ADJUSTABLE_DPI |
|---|---|---|
| 0 | getSensorCount | getSensorCount |
| 1 | getSensorDpiList | **getSensorCapabilities** → `[sensor, levelCount, caps]` |
| 2 | getSensorDpi | **getSensorDpiRanges** |
| 3 | **setSensorDpi** | **getSensorDpiList** |
| 4 | — | getSensorLodList |
| 5 | — | **getSensorDpiParameters**（长应答） |
| 6 | — | **setSensorDpiParameters**（长请求 16 字节） |

`0x2202` 的能力位（fn 1 返回的第 3 个参数）：`bit0 = DPI_Y`、`bit1 = LOD`、`bit2 = 校准`、`bit3 = profile`。

`0x2202` 写入（fn 6）的 16 字节：

```
byte 0      sensor index (0)
byte 1–2    dpi_x (大端)
byte 3–4    dpi_y  —— 不支持 DPI_Y 时必须是 0
byte 5      lod    —— 不支持 LOD 时必须是 0；支持时必须保留设备当前合法值 1–3
byte 6–15   0
```

> **踩过的坑**：给 SUPERLIGHT 2 写一个非法 LOD，会让它**拒绝所有 DPI 设置**（Solaar #2785）。
> 所以必须先从 fn 5 读出当前 Lod 原样写回。

读回：fn 5 的应答 `[sensor, dpi_x(2), default_x(2), dpi_y(2), default_y(2), lod]`。

## HID++ 1.0 长寄存器 0xB5（接收器）

用来查"接收器上这台设备到底是谁"。**请求必须从 7 字节短报文集合发**，
应答回到 20 字节长集合（Windows 上这是两个独立 HID 集合，Linux 是同一个 hidraw 节点）：

```
请求: [0x10, 0xFF, 0x83, 0xB5, sub, 0x00, 0x00]
应答: [0x11, 0xFF, 0x83, 0xB5, sub, ...]
```

| sub | 内容 | 解析 |
|---|---|---|
| `0x20 + N-1` | 槽 N 的配对信息 | byte1 = 设备信息、byte2 = 上报间隔 ms、**byte3–4 = WPID（无线 PID，大端）**、byte7 低 4 位 = 设备类型（1 键盘 / 2 鼠标） |
| `0x40 + N-1` | 槽 N 的厂商代号 | byte1 = 长度，byte2 起 ASCII（如 `M185`、`PRO X`） |

例（C547，槽 1）：

```
11 FF 83 B5 20 0C 08 40 93 11 00 02 B1 ...   → WPID 4093、8 ms、鼠标
11 FF 83 B5 40 05 50 52 4F 20 58 ...         → "PRO X"
```

型号合成：代号不在设备自报的名字里就拼上去 → `Wireless Mouse` + `M185` = `Wireless Mouse M185`。

## 其它实测结论

- **C547 不响应 `0xFF`**：接收器只认配对索引（1–6）；只有有线直连的 `0xC094` 认 `0xFF`
- **特性索引会重排**：切换有线/无线后同一特性索引变化 → 旧缓存被设备用错误应答拒绝 → 清缓存重建
- **`ONBOARD_PROFILES` / `REPORT_RATE` 等未实现**（见兼容性文档）
- **多句柄互抢**：同一接口上若有两个待读句柄，内核会把应答给任意一个 → 任何时刻只开一个句柄
- **读超时要 `CancelIoEx`**：`CancelIo` 只取消"调用线程自己发的 IO"，对读线程的挂起读无效
- **`0x2205 POINTER_SPEED`** 是系统指针速度，不是 DPI（别搞混）
- **Raw Input 测回报率**：直接 `CreateFile` 鼠标 HID 集合会被拒绝（error 5），要用 Raw Input
  （注销时 `hwndTarget` 必须设 `IntPtr.Zero`，否则注册会残留）
