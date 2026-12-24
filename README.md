<p align="center">
  <img src="assets/icon.png" alt="LogiLite" width="128">
</p>

<h1 align="center">LogiLite</h1>

<p align="center">
  罗技鼠标的轻量电量 / DPI 工具 —— 直接走 HID++ 2.0，替代 G HUB 的那 2 GB。
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-3fb950" alt="License"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%201809%2B%20%7C%2011-0078d4" alt="Platform">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512bd4" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/size-~95%20KB-38d39f" alt="Size">
  <img src="https://img.shields.io/badge/dependencies-none-38d39f" alt="Dependencies">
</p>

---

## 这是什么

一个 **单文件 exe**（约 95 KB）：不装驱动、不联网、不写注册表、不依赖 G HUB。
常驻 Windows 通知区域，图标里直接画电量数字（**≤19% 时数字变红**）；点开可以改 DPI。
全程**零弹窗** —— 没有任何气泡、通知、声音。

| | G HUB | LogiLite |
|---|---|---|
| 安装体积 | `Program Files` 648 MB + `ProgramData` 1.5 GB | **95 KB** |
| 进程 | `lghub_agent` / `lghub_system_tray` 等多个 | 1 个，空闲 CPU 几乎为 0 |
| 联网 | 是 | **否** |
| 能做的事 | 全部 | 电量 + DPI + 诊断 |

> 数据来自本机的实测对比：47 小时运行累计 CPU 0.23 秒、内存 46 MB 恒定、无崩溃无假死。

## 功能

- 🔋 **电量**：设备上报百分比 + 充电状态；托盘图标内画数字，≤19% 变红，不弹任何通知
- 🎯 **DPI**：读取当前值 / 选档位 / 手输（100–32000）/ 写入并回读校验
- 🖱️ **多型号兼容**：`0x1000`、`0x1004`、`0x1001`（电压估算）三种电量来源；`0x2201`、`0x2202`（扩展 DPI，PRO X 2 / SUPERLIGHT 2）两种 DPI 特性
- 🔌 **自动跟随有线 / 无线**：插上充电线自动切到直连接口，拔掉自动切回接收器，不用重启
- 🧠 **休眠不误判**：鼠标睡着时只探旧通道（1.6 秒 / 次），动一下鼠标最快 76 ms 内刷新
- 🩺 **诊断**：特性列表、固件实体、原始应答、`LogiLite.exe -report` 一键导出诊断报告
- 🪶 **健壮**：单实例互斥、崩溃自动拉起、HID 句柄失效自动重连

## 下载与安装

到 [**Releases**](../../releases/latest) 下载 `LogiLite-Setup-x.y.exe`，双击即可（中文向导，**不需要管理员权限**）：

| 项 | 说明 |
|---|---|
| 安装位置 | `%LOCALAPPDATA%\Programs\LogiLite`（当前用户，不弹 UAC） |
| 开始菜单 | `LogiLite` + `卸载 LogiLite` |
| 桌面快捷方式 | 可选（默认勾选） |
| 开机自动启动 | 可选（默认勾选），启动文件夹放快捷方式，参数 `-tray`，开机**静默进托盘** |
| 卸载 | 设置 → 应用 → LogiLite，或开始菜单里的卸载项 |

装/卸载前，安装程序会用 `LogiLite.exe -quit` 让正在托盘里跑的实例自己退干净，不留残留图标。
卸载会一并清掉日志、快捷方式和自启项。

不想装？`dist\LogiLite.exe` 单文件直接双击也能用。

### 命令行为

| 参数 | 作用 |
|---|---|
| （无） | 打开主窗口 |
| `-tray` | 静默启动，只进托盘（开机自启用它） |
| `-report` | 不弹窗，把诊断报告写到 exe 同目录的 `LogiLite-report-时间.txt` |
| `-quit` | 让正在运行的实例退出（安装/卸载用） |

## 兼容性

**已验证**（本机真机）：

| 设备 | 接收器 | 电量 | DPI | 备注 |
|---|---|---|---|---|
| G PRO X Wireless（一代） | C547 / 索引 1 | `0x1004` ✅ | `0x2201` ✅ | 一代主力测试机 |
| PRO X 2（GPW 2） | C547 / 索引 1 | `0x1004` | `0x2202` ✅ | 协议实现 + 编码自检；实机待确认 |
| 无线 M185（新版） | C534 / 索引 2 | ❌ 固件不报 | — | 明确提示「固件不报告电量」 |

**按特性表适配**（未逐台实测）：

- 电量 `0x1001` 电压：GPW 1 代（WPID 4079）、G703、G903、G502 LIGHTSPEED —— 按 13 点锂聚曲线估算，界面标 `≈xx%`
- 多设备接收器：键盘 + 鼠标都在时**优先绑鼠标**（读配对信息的设备类型字节）

详见 [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md)。

### 不支持的

- ❌ **改固件**（固件有厂商私钥签名）
- ❌ **板载 profile 写入**（`0x8100` 格式无公开规范）
- ❌ **改回报率**（`0x8060`/`0x8061`）—— 只能测，不能改
- ❌ **RGB / 宏 / 改键 / 键盘专属功能**（FN 交换、背光…）
- ❌ **蓝牙（BLE）直连**：罗技 BLE 设备通常不暴露 HID++ 集合，不做承诺

## 使用

1. 双击打开（只能开一个窗口）
2. **建议先退出 G HUB** —— 它可能把改好的 DPI 改回去
3. 改 DPI：下拉选档位或直接输入 → 点「应用」
4. 换线 / 拔线不用管，2 秒内自动跟随，状态行显示 `USB 有线` / `LIGHTSPEED 无线` + 接口 PID
5. 出问题先看 `%LOCALAPPDATA%\Programs\LogiLite\LogiLite.log`，或运行 `LogiLite.exe -report`
   把诊断报告贴到 [issue](../../issues/new/choose)

## 从源码构建

只需要 **Windows 自带的 .NET Framework 4.x 编译器**（`csc.exe`），**不用装 Visual Studio / .NET SDK**。

```bat
:: 1) 只编译主程序 → dist\LogiLite.exe
build.bat

:: 2) 编译 + 跑一遍不依赖硬件的自检
build.bat test

:: 3) 打安装包（需要 Inno Setup 6）→ dist\LogiLite-Setup-x.y.exe
installer\build.bat
```

手动编译：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe ^
  /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /debug- ^
  /win32icon:src\LogiLite.ico /out:dist\LogiLite.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\LogiLite.cs
```

`push` 一个 `v*` tag 会自动触发 GitHub Actions 构建并生成 Release（见 `.github/workflows/build.yml`）：

```bat
git tag v1.31
git push origin v1.31
```

## 项目结构

```
LogiLite/
├── src/LogiLite.cs          主程序（单文件 C#，WinForms + 手写 HID++ 2.0）
├── src/LogiLite.ico         图标（由 tools/MakeIcon.cs 生成）
├── tools/MakeIcon.cs        多尺寸图标生成器
├── installer/LogiLite.iss   Inno Setup 6 安装脚本（中文向导）
├── installer/ChineseSimplified.isl
├── diag/Probe.cs            自检工具（12 个子命令，见下）
├── diag/SimEvents.cs        模拟系统消息：睡眠唤醒 / 资源管理器重启
├── docs/COMPATIBILITY.md    设备兼容性与特性表
├── docs/PROTOCOL.md         用到的 HID++ 2.0 特性与坑
├── build.bat / installer/build.bat
└── .github/workflows/build.yml
```

## 自检工具

`diag\Probe.exe` 是编译出来的控制台程序（`build.bat test` 会编），子命令：

| 命令 | 作用 | 需要鼠标？ |
|---|---|---|
| `state` | 状态判定（电量文案）自检 | 否 |
| `low` | 低电量配色自检（≤19% 变红，充电蓝色） | 否 |
| `settings` | 配置 / DPI 预设自检 | 否 |
| `layout` | 界面布局自检（控件不越界不重叠） | 否 |
| `battvolt` | `0x1001` 电压 → 电量估算曲线自检 | 否 |
| `dpi` | `0x2202` 参数编码自检 + DPI 读写回归 | 是 |
| `warm` | 快速探测 vs 全量扫描耗时对比 | 是 |
| `quiet` | 睡眠期日志降频自检 | 是 |
| `tray` / `tray-leak` | 托盘图标渲染 / 泄漏自检 | 否 |
| `restart` | 崩溃重启登记自检 | 否 |
| `watch 120` | 持续 120 秒观察界面 | 是 |

## 技术要点

- **协议**：HID++ 2.0 over HID（usage page `0xFF00`，`0x11` 长报文 20 字节）；
  1.0 长寄存器 `0xB5` 读接收器配对信息（WPID + 厂商代号 + 设备类型）
- **绑定判据**：不是「谁 ping 通」，而是「**谁真的能读出一包电量**」——
  LIGHTSPEED 接收器不响应 `0xFF`，靠 ping 判断会得出相反结论
- **特性索引缓存**：切换有线/无线后索引整体重排，设备会用 HID++ 错误应答拒绝旧索引 → 必须重建
- **单实例 + 单句柄**：任何时刻只保持一个打开的 HID 句柄（多个待读句柄会互抢应答）
- **崩溃自救**：`AppDomain.UnhandledException` → 自己拉起新实例（`-restart -tray`），
  90 秒内只拉一次防循环

更多细节见 [docs/PROTOCOL.md](docs/PROTOCOL.md)。

## 更新记录

完整历史（30 个版本的每一处修复、根因和实测数据）见 [CHANGELOG.md](CHANGELOG.md)。

## 许可

[MIT](LICENSE)。协议知识交叉核对自 [Solaar](https://github.com/pwr-Solaar/Solaar) 与
[OpenLogi 文档](https://openlogi.org/hidpp/)，代码为本项目原创。
