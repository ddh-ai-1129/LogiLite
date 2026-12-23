# 自检工具（diag）

`Probe.cs` 是和主程序一起编译的控制台程序，直接调 `LogiLite` 里的内部类，
用来验证**行为是否符合预期** —— 不是 mock，而是真的去枚举 HID、发起绑定、读设备。

```bat
:: 编译（在仓库根目录）
build.bat test

:: 或者手动编译
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /codepage:65001 ^
  /target:exe /main:Probe.Entry /out:diag\Probe.exe diag\Probe.cs src\LogiLite.cs ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
```

## 子命令

| 命令 | 作用 | 需要鼠标？ |
|---|---|---|
| `state` | 状态判定（电量文案）自检 | 否 |
| `low` | 低电量配色自检（≤19% 变红、充电蓝色、全程无弹窗） | 否 |
| `settings` | 配置读写 / DPI 预设自检 | 否 |
| `layout` | 界面布局自检（控件不越界不重叠） | 否 |
| `battvolt` | `0x1001` 电压 → 电量估算曲线自检（对照 Solaar 13 点表） | 否 |
| `tray` | 托盘图标渲染自检（32×32，低电量红色） | 否 |
| `tray-leak` | 托盘图标 GDI 泄漏自检 | 否 |
| `restart` | 崩溃重启登记自检 | 否 |
| `dpi` | `0x2202` 参数编码自检 + DPI 读写回归（写 1600 再读回，然后还原） | 是 |
| `warm` | 「只探旧通道」vs「全量扫描」耗时对比 | 是 |
| `quiet` | 睡眠期探测日志降频自检（25 次失败探测应只写 6 行） | 是 |
| `watch 120` | 持续 120 秒观察界面状态 | 是 |

## 出口

- 每个子命令都以控制台打印 `→ 通过` / `→ 失败` 结尾（**不设 exit code**，看输出）
- 不带参数运行会导出接口列表、绑定尝试、特性表等原始信息

## 其它

`SimEvents.cs` 是独立小工具：模拟「睡眠唤醒」(`PBT_APMRESUMESUSPEND`) 和
「资源管理器重启」(`TaskbarCreated`) 两个系统消息，验证托盘图标能否恢复。
它被 `installer/build.bat` 一起编译，也可以：

```bat
csc /nologo /codepage:65001 /target:exe /out:diag\SimEvents.exe diag\SimEvents.cs
```
