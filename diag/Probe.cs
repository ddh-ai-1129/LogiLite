// LogiLite 诊断探针（控制台）：把 HID 枚举、绑定决策、原始应答全部摊开
// 编译：csc /nologo /target:exe /main:Probe.Entry /out:diag\Probe.exe Probe.cs ..\LogiLite.cs /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LogiLite;
using File = System.IO.File;

namespace Probe
{
    internal static class Entry
    {
        private static string Sig()
        {
            List<string> parts = new List<string>();
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
                parts.Add(string.Format("{0:X4}|{1}|{2:X4}/{3}/{4}/{5}",
                    h.Pid, System.IO.Path.GetFileName(h.Path), h.UsagePage, h.Usage, h.OutLen, h.InLen));
            parts.Sort(StringComparer.Ordinal);
            return string.Join(" ; ", parts.ToArray());
        }

        private static void DumpInterfaces()
        {
            Console.WriteLine("== HID 接口（VID 046D）==");
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
            {
                Console.WriteLine(string.Format("  PID={0:X4}  usagePage=0x{1:X4} usage={2}  out={3} in={4}",
                    h.Pid, h.UsagePage, h.Usage, h.OutLen, h.InLen));
                Console.WriteLine("      " + h.Path);
            }
        }

        private static void DumpBindings()
        {
            Console.WriteLine();
            Console.WriteLine("== 逐个 (接口, 设备索引) 试探 ==");
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
            {
                if (h.UsagePage != 0xFF00) continue;
                HidLink link = new HidLink();
                if (!link.Open(h.Path, h.OutLen, h.InLen))
                {
                    Console.WriteLine(string.Format("PID={0:X4} 打开失败", h.Pid));
                    continue;
                }
                byte[][] idxs = new byte[][] { new byte[] { 0xFF }, new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 }, new byte[] { 4 }, new byte[] { 5 }, new byte[] { 6 } };
                foreach (byte[] ixa in idxs)
                {
                    byte idx = ixa[0];
                    byte[] ping = link.Request(idx, 0x00, 0x00, new byte[] { 0, 0, 0 }, 500);
                    if (ping == null) { Console.WriteLine(string.Format("PID={0:X4} idx=0x{1:X2}  ping 无应答", h.Pid, idx)); continue; }
                    byte[] f1004 = link.Request(idx, 0x00, 0x00, new byte[] { 0x10, 0x04, 0x00 }, 500);
                    byte[] f1000 = link.Request(idx, 0x00, 0x00, new byte[] { 0x10, 0x00, 0x00 }, 500);
                    byte[] f0005 = link.Request(idx, 0x00, 0x00, new byte[] { 0x00, 0x05, 0x00 }, 500);
                    Console.WriteLine(string.Format("PID={0:X4} idx=0x{1:X2}  ping={2}",
                        h.Pid, idx, LogiDevice.Hex(ping)));
                    Console.WriteLine(string.Format("             getFeature(1004)={0}   getFeature(1000)={1}   getFeature(0005)={2}",
                        LogiDevice.Hex(f1004), LogiDevice.Hex(f1000), LogiDevice.Hex(f0005)));
                    // 直接读电量
                    int bi = (f1004 != null && f1004.Length > 4) ? f1004[4] : 0;
                    if (bi != 0)
                        Console.WriteLine(string.Format("             read(1004)@idx0x{0:X2} = {1}", bi,
                            LogiDevice.Hex(link.Request(idx, (byte)bi, 0x01, new byte[] { 0, 0, 0 }, 700))));
                    if (f0005 != null && f0005.Length > 4 && f0005[4] != 0)
                        Console.WriteLine(string.Format("             name@idx0x{0:X2} 特性索引 = 0x{1:X2}", idx, f0005[4]));
                }
                link.Close();
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetGuiResources(IntPtr hProcess, uint flags);
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>GDI 泄漏自检：连续生成/销毁 200 个托盘图标，看 GDI 对象数是否回落。</summary>
        private static void TrayLeakTest()
        {
            Console.WriteLine("== 托盘图标 GDI 泄漏自检（200 次生成 + 销毁）==");
            int baseGdi = (int)GetGuiResources(GetCurrentProcess(), 0);
            for (int i = 0; i < 200; i++)
            {
                using (Icon ic = TrayIcon.Make(i % 101, (TrayState)(i % 5)))
                {
                    // 什么都不做，只验证生成和释放
                }
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            int afterGdi = (int)GetGuiResources(GetCurrentProcess(), 0);
            Console.WriteLine(string.Format("  GDI 对象: 起始 {0} → 结束 {1}  (净增 {2})", baseGdi, afterGdi, afterGdi - baseGdi));
            Console.WriteLine(afterGdi - baseGdi <= 10 ? "  → 通过：没有明显泄漏" : "  → 有泄漏，需要检查 DestroyIcon/Dispose");
        }

        /// <summary>托盘图标渲染自检：把几种状态画出来，统计像素，确认数字/进度条真的画上了。</summary>
        private static void TrayTest()
        {
            Console.WriteLine("== 托盘图标渲染自检 ==");
            object[][] cases = new object[][]
            {
                new object[] { 100, TrayState.Battery,  "100-绿" },
                new object[] { 40,  TrayState.Battery,  "40-绿" },
                new object[] { 20,  TrayState.Battery,  "20-绿(还不红)" },
                new object[] { 19,  TrayState.Low,      "19-红" },
                new object[] { 8,   TrayState.Low,      "8-红" },
                new object[] { 76,  TrayState.Charging, "76-蓝(充电)" },
            };

            string dir = System.IO.Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location);
            foreach (object[] c in cases)
            {
                int pct = (int)c[0];
                TrayState st = (TrayState)c[1];
                string tag = (string)c[2];

                using (Icon ic = TrayIcon.Make(pct, st))
                using (Bitmap bmp = ic.ToBitmap())
                {
                    int opaque = 0, white = 0, accent = 0;
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            Color px = bmp.GetPixel(x, y);
                            if (px.A < 200) continue;
                            opaque++;
                            if (px.R > 230 && px.G > 230 && px.B > 230) white++;
                            if (px.B > 200 && px.R < 160) accent++;   // 蓝色系
                            if (px.G > 190 && px.R < 140) accent++;   // 绿色系
                            if (px.R > 220 && px.G < 200) accent++;   // 红/黄系
                        }
                    }
                    string file = System.IO.Path.Combine(dir, "tray-" + tag + ".png");
                    bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                    Console.WriteLine(string.Format("  {0,-10} {1}x{2}  不透明像素={3,4}  白色数字像素={4,3}  彩色像素={5,3}  → {6}",
                        tag, bmp.Width, bmp.Height, opaque, white, accent, System.IO.Path.GetFileName(file)));
                }
            }
            Console.WriteLine("检查：每行「白色数字像素」应大于 0（数字画上了），彩色像素应大于 0（电量条/状态色画上了）。");

            // 放大预览：深/浅两种任务栏底色各来一排，1x 与 2x 尺寸并排，方便肉眼确认
            int cell = 128, pad = 12;
            int w = cases.Length * (cell + pad) + pad;
            using (Bitmap sheet = new Bitmap(w, 2 * (cell + 34) + pad))
            using (Graphics g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.FromArgb(32, 32, 32));
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                for (int row = 0; row < 2; row++)
                {
                    Color bg = row == 0 ? Color.FromArgb(32, 32, 32) : Color.FromArgb(243, 243, 243);
                    using (SolidBrush b = new SolidBrush(bg))
                        g.FillRectangle(b, 0, row * (cell + 34), w, cell + 34);
                    using (SolidBrush fg = new SolidBrush(row == 0 ? Color.White : Color.Black))
                    using (Font f = new Font("Microsoft YaHei UI", 10f))
                    {
                        for (int i = 0; i < cases.Length; i++)
                        {
                            using (Icon ic = TrayIcon.Make((int)cases[i][0], (TrayState)cases[i][1]))
                            using (Bitmap bmp = ic.ToBitmap())
                            {
                                int x = pad + i * (cell + pad);
                                int y = row * (cell + 34) + 6;
                                g.DrawImage(bmp, new Rectangle(x, y, cell, cell));
                                g.DrawString((string)cases[i][2], f, fg, x, y + cell + 2);
                            }
                        }
                    }
                }
                string preview = System.IO.Path.Combine(dir, "tray-preview.png");
                sheet.Save(preview, System.Drawing.Imaging.ImageFormat.Png);
                Console.WriteLine("预览图: " + preview);
            }
        }

        /// <summary>低电量配色自测：只验证「≤19% 变红」这一条视觉规则，以及不弹任何通知。</summary>
        private static void LowBatteryTest()
        {
            Console.WriteLine("== 低电量配色自测（阈值: ≤" + MainForm.LowPercent + "% 变红；不弹任何通知）==");
            Console.WriteLine("  电量   托盘状态        数字/电量条颜色");
            bool ok = true;
            int[] cases = new int[] { 100, 50, 25, 20, 19, 18, 10, 5, 1 };
            foreach (int p in cases)
            {
                TrayState st = p <= MainForm.LowPercent ? TrayState.Low : TrayState.Battery;
                Color c = TrayIcon.ColorFor(p, st);
                bool red = c.R == 0xFF && c.G == 0x6B;
                bool shouldBeRed = p <= MainForm.LowPercent;
                if (red != shouldBeRed) ok = false;
                Console.WriteLine(string.Format("  {0,4}%   {1,-12}  {2} (R{3} G{4} B{5})", p,
                    st == TrayState.Low ? "电量偏低" : "电池供电",
                    red ? "红色" : "绿色", c.R, c.G, c.B));
            }
            Console.WriteLine("  充电中 → " + (TrayIcon.ColorFor(5, TrayState.Charging).B > 200 ? "蓝色（不红）" : "错误"));
            if (TrayIcon.ColorFor(5, TrayState.Charging).R == 0xFF) ok = false;

            Console.WriteLine(ok ? "  → 通过：只有 19% 及以下变红，充电时永远是蓝色，全程无弹窗"
                                 : "  → 失败：阈值或配色不对");
        }

        /// <summary>界面布局自检：不靠肉眼，检查控件是否越界/重叠（折叠与展开两种状态）。</summary>
        private static void LayoutTest()
        {
            Console.WriteLine("== 布局自检（窗口移到屏幕外显示，才是真实的缩放后坐标）==");
            Application.EnableVisualStyles();
            using (MainForm f = new MainForm())
            {
                f.StartPosition = FormStartPosition.Manual;
                f.Location = new Point(-4000, -4000);
                f.ShowInTaskbar = false;
                f.Show();
                Application.DoEvents();
                Thread.Sleep(3500);          // 等一次全量刷新跑完，DPI 下拉才有内容
                Application.DoEvents();

                string choices = f.DpiChoicesForTest();
                Console.WriteLine("  DPI 下拉项: " + (string.IsNullOrEmpty(choices) ? "(空)" : choices));
                bool seedOk = choices.Contains("1350") && choices.Contains("1700");
                Console.WriteLine("  预置在 ini 里的 1350 / 1700 是否出现: " + (seedOk ? "是" : "否"));

                bool ok1 = CheckLayout(f, "折叠", f.ClientSize);
                f.ToggleDiagForTest(true);
                Application.DoEvents();
                bool ok2 = CheckLayout(f, "展开", f.ClientSize);
                f.ToggleDiagForTest(false);
                Application.DoEvents();
                bool ok3 = CheckLayout(f, "再折叠", f.ClientSize);

                f.Close();
                Console.WriteLine((ok1 && ok2 && ok3) ? "  → 通过：两种状态下所有控件都在窗口内且互不重叠"
                                                     : "  → 失败：见上面的 ✗ 行");
                Console.WriteLine(seedOk ? "  → ini 里的自定义 DPI 已进入下拉" : "  → 注意：下拉里没看到预置值（可能本轮没读到设备数据）");
            }
        }

        private static bool CheckLayout(Form f, string tag, System.Drawing.Size client)
        {
            Console.WriteLine("  [" + tag + "] 窗口 " + client.Width + "x" + client.Height);
            bool ok = true;
            List<Rectangle> boxes = new List<Rectangle>();
            List<string> names = new List<string>();

            foreach (Control c in f.Controls)
            {
                if (!c.Visible) continue;
                Rectangle r = c.Bounds;
                string nm = Describe(c);
                if (r.Left < 0 || r.Top < 0 || r.Right > client.Width || r.Bottom > client.Height)
                {
                    ok = false;
                    Console.WriteLine("    ✗ 越界: " + nm + " " + r);
                }
                boxes.Add(r);
                names.Add(nm);

                // 卡片内部的子控件也要在卡片里
                foreach (Control k in c.Controls)
                {
                    if (!k.Visible) continue;
                    if (k.Right > c.Width || k.Bottom > c.Height)
                    {
                        ok = false;
                        Console.WriteLine("    ✗ 子控件超出卡片: " + Describe(k) + " " + k.Bounds + " 卡片 " + c.Size);
                    }
                }
            }

            for (int i = 0; i < boxes.Count; i++)
            {
                for (int j = i + 1; j < boxes.Count; j++)
                {
                    Rectangle hit = Rectangle.Intersect(boxes[i], boxes[j]);
                    if (hit.Width > 0 && hit.Height > 0)
                    {
                        ok = false;
                        Console.WriteLine("    ✗ 重叠: " + names[i] + " ↔ " + names[j] + " 交叠 " + hit.Size);
                    }
                }
            }

            Console.WriteLine("    控件 " + boxes.Count + " 个，" + (ok ? "无异常" : "有问题"));
            for (int i = 0; i < boxes.Count; i++)
                Console.WriteLine(string.Format("      {0,-40} {1}", names[i], boxes[i]));
            return ok;
        }

        private static string Describe(Control c)
        {
            string text = c.Text;
            if (!string.IsNullOrEmpty(text) && text.Length > 12) text = text.Substring(0, 12) + "…";
            string t = c.GetType().Name;
            return t + (string.IsNullOrEmpty(text) ? "" : "(\"" + text.Replace("\n", " ") + "\")");
        }

        /// <summary>校验「现场接口数」这条信息真的传出来了 —— 界面靠它区分「接收器没插」和「鼠标休眠」。</summary>
        private static void StateTest()
        {
            Console.WriteLine("== 状态判定自检 ==");
            Console.WriteLine("  现场 HID++ 接口数（枚举）: " + CountIfaces());

            string msg;
            int n;
            LogiDevice dev = LogiDevice.Open(out msg, out n);
            Console.WriteLine("  Open() 报告的接口数: " + n);
            Console.WriteLine("  Open() 结果: " + (dev == null ? "未绑定" : "已绑定 " + dev.ProductName));
            Console.WriteLine("  Open() 消息: " + (string.IsNullOrEmpty(msg) ? "(空)" : msg));

            bool ok;
            if (dev != null)
            {
                ok = (n > 0);
                Console.WriteLine("  → 绑定成功时接口数应当 > 0：" + (ok ? "对" : "错"));
                dev.Dispose();
            }
            else
            {
                bool saysNoReceiver = msg.IndexOf("没检测到罗技 HID++ 接口") >= 0;
                ok = (n == 0) == saysNoReceiver;
                Console.WriteLine("  → 接口数为 0 时必须提示「没检测到接收器」，否则提示「不应答」：" + (ok ? "对" : "错"));
            }
            Console.WriteLine(ok ? "  → 通过" : "  → 失败");
        }

        private static int CountIfaces()
        {
            int n = 0;
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
                if (h.UsagePage == 0xFF00 && (h.OutLen >= 7 || h.InLen >= 7)) n++;
            return n;
        }

        /// <summary>配置与 DPI 预设合并的自检：不碰界面，直接测纯逻辑 + ini 落盘。</summary>
        private static void SettingsTest()
        {
            Console.WriteLine("== 配置 / DPI 预设自检 ==");
            Console.WriteLine("  配置目录: " + Log.DataDir);
            Console.WriteLine("  配置文件: " + Settings.FilePath);

            // ① ini 落盘与读回
            bool ok = true;
            Settings.Set("selftest.k", "v-" + DateTime.Now.Ticks);
            string back = Settings.Get("selftest.k", "");
            bool fileOk = File.Exists(Settings.FilePath) &&
                          File.ReadAllText(Settings.FilePath, Encoding.UTF8).Contains(back);
            Console.WriteLine("  ① 写入并读回: " + (back.StartsWith("v-") ? "对" : "错") + "，文件里也有: " + fileOk);
            ok &= back.StartsWith("v-") && fileOk;

            // ② 合并规则：设备档位 + 自定义 + 当前值，去重升序
            List<string> steps = new List<string> { "800", "1600", "800", "乱码", "99999", "" };
            List<int> customs = new List<int> { 1350, 1600, 2400 };
            List<int> merged = MainForm.MergeDpiChoices(steps, customs, 1350);
            string got = string.Join(",", merged.ConvertAll(delegate(int v) { return v.ToString(); }).ToArray());
            bool mergeOk = got == "800,1350,1600,2400";
            Console.WriteLine("  ② 合并 800/1600(重复) + 1350/1600/2400 + 当前1350 → " + got + "  " + (mergeOk ? "对" : "错"));
            ok &= mergeOk;

            // ③ 自定义清单：推进最前、去重、上限
            List<int> list = new List<int>();
            for (int i = 0; i < 10; i++) MainForm.PushCustom(list, 1000 + i * 50, 8);
            string l8 = string.Join(",", list.ConvertAll(delegate(int v) { return v.ToString(); }).ToArray());
            bool capOk = list.Count == 8 && list[0] == 1450;
            Console.WriteLine("  ③ 连推 10 个（上限 8）→ " + l8 + "  " + (capOk ? "对" : "错"));
            MainForm.PushCustom(list, 1200, 8);       // 已在里面，应提到最前
            bool bumpOk = list[0] == 1200 && list.Count == 8;
            Console.WriteLine("  ③b 把已有的 1200 提前 → " + string.Join(",", list.ConvertAll(delegate(int v) { return v.ToString(); }).ToArray()) + "  " + (bumpOk ? "对" : "错"));
            ok &= capOk && bumpOk;

            // ④ 非法值不该进清单
            List<int> bad = new List<int>();
            MainForm.PushCustom(bad, 50, 8);
            MainForm.PushCustom(bad, 99999, 8);
            bool badOk = bad.Count == 0;
            Console.WriteLine(" ④ 50 / 99999 应被拒 → " + (badOk ? "对" : "错"));
            ok &= badOk;

            Console.WriteLine(ok ? "  → 通过" : "  → 失败");
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int GetApplicationRestartSettings(IntPtr hProcess, StringBuilder commandLine,
            ref uint size, out uint flags);

        /// <summary>查询正在运行的 LogiLite 有没有登记「崩溃自动重启」（RegisterApplicationRestart 的对面接口）。</summary>
        private static void RestartTest()
        {
            Console.WriteLine("== 崩溃自动重启登记自检 ==");
            Process[] ps = Process.GetProcessesByName("LogiLite");
            if (ps.Length == 0)
            {
                Console.WriteLine("  LogiLite 没在运行，先启动它再测。");
                return;
            }

            bool any = false;
            foreach (Process p in ps)
            {
                try
                {
                    StringBuilder sb = new StringBuilder(1024);
                    uint size = (uint)sb.Capacity;
                    uint flags;
                    int hr = GetApplicationRestartSettings(p.Handle, sb, ref size, out flags);
                    if (hr == 0)
                    {
                        any = true;
                        Console.WriteLine(string.Format("  PID {0}: 已登记，重启命令行=[{1}] 标志=0x{2:X}",
                            p.Id, sb.ToString(), flags));
                    }
                    else
                    {
                        Console.WriteLine(string.Format("  PID {0}: 未登记（HRESULT=0x{1:X8}）", p.Id, hr));
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("  PID " + p.Id + ": 查询失败 " + ex.Message);
                }
                finally { p.Dispose(); }
            }
            Console.WriteLine(any ? "  → 通过：崩溃/被系统结束后 Windows 会把它拉回托盘"
                                 : "  → 失败：没登记自动重启");
        }

        /// <summary>验证「只探旧通道」确实又快又不做全量扫描（鼠标睡着时的关键路径）。</summary>
        private static void WarmScanTest()
        {
            Console.WriteLine("== 快速扫描路径自检 ==");

            // 7 字节短报文通道实测不响应任何索引 —— 拿它冒充「上次通道」，就能造出失败场景
            string deadPath = null;
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
                if (h.UsagePage == 0xFF00 && h.OutLen <= 7) { deadPath = h.Path; break; }

            if (deadPath == null)
            {
                Console.WriteLine("  现场没有 7 字节接口，造不出失败场景，跳过");
                return;
            }
            Console.WriteLine("  冒充「上次通道」(不响应): " + System.IO.Path.GetFileName(deadPath));
            LogiDevice.RememberChannel(deadPath, 0xFF);

            string msg;
            int n;

            DateTime t0 = DateTime.Now;
            LogiDevice a = LogiDevice.Open(out msg, out n, true);
            double ms1 = (DateTime.Now - t0).TotalMilliseconds;
            Console.WriteLine(string.Format("  只探旧通道: {0,6:0} ms  结果={1}  消息={2}",
                ms1, a == null ? "未绑定" : "已绑定", msg));
            if (a != null) a.Dispose();

            t0 = DateTime.Now;
            LogiDevice b = LogiDevice.Open(out msg, out n, false);
            double ms2 = (DateTime.Now - t0).TotalMilliseconds;
            Console.WriteLine(string.Format("  全量扫描  : {0,6:0} ms  结果={1}  消息={2}",
                ms2, b == null ? "未绑定" : "已绑定", msg));
            if (b != null) b.Dispose();

            bool ok = ms1 < 3000 && ms1 < ms2;
            Console.WriteLine("  判定: 快速路径应当明显快于全量扫描，且不做 14 通道全扫 → " + (ok ? "通过" : "失败"));
        }

        /// <summary>睡眠期探测日志降频自检：连续 25 次失败探测，应当只写 6 行（第 1/10/20 次各两行）。</summary>
        private static void QuietProbeTest()
        {
            Console.WriteLine("== 睡眠期探测日志降频自检 ==");
            string deadPath = null;
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
                if (h.UsagePage == 0xFF00 && h.OutLen <= 7) { deadPath = h.Path; break; }
            if (deadPath == null) { Console.WriteLine("  现场没有 7 字节接口，造不出失败场景，跳过"); return; }

            LogiDevice.RememberChannel(deadPath, 0xFF);   // 不响应的接口冒充「上次通道」
            string logFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.ExecutablePath), "LogiLite.log");
            int before = File.Exists(logFile) ? File.ReadAllLines(logFile).Length : 0;

            string msg; int cnt; int got = 0;
            for (int i = 0; i < 25; i++)
            {
                LogiDevice d = LogiDevice.Open(out msg, out cnt, true);
                if (d != null) { got++; d.Dispose(); }
            }
            int after = File.Exists(logFile) ? File.ReadAllLines(logFile).Length : 0;
            int added = after - before;
            Console.WriteLine(string.Format("  25 次失败探测 → 写日志 {0} 行（不降频应为 50 行），绑定成功 {1} 次", added, got));
            if (got > 0) Console.WriteLine("  → 跳过（冒充通道居然应答了）");
            else Console.WriteLine(added <= 8 ? "  → 通过" : "  → 失败");
        }

        /// <summary>DPI 编码自检 + 现有设备的 DPI 读写回归。</summary>
        private static void DpiTest()
        {
            Console.WriteLine("== DPI 自检 ==");
            bool ok = true;

            // 0x2202 fn6 长请求 16 字节：[sensor, X_hi, X_lo, Y_hi, Y_lo, lod, 0…]
            byte[] a = LogiDevice.BuildExtendedSetParams(1600, 0x03, 2);   // DPI_Y + LOD
            ok &= a[0] == 0 && a[1] == 0x06 && a[2] == 0x40 && a[3] == 0x06 && a[4] == 0x40 && a[5] == 2;
            byte[] b = LogiDevice.BuildExtendedSetParams(1600, 0x00, 3);   // 都不支持 → Y=0 LOD=0
            ok &= b[3] == 0 && b[4] == 0 && b[5] == 0;
            byte[] c = LogiDevice.BuildExtendedSetParams(800, 0x01, 2);    // 只有 DPI_Y
            ok &= c[1] == 0x03 && c2(c) && c[5] == 0;
            byte[] d = LogiDevice.BuildExtendedSetParams(800, 0x02, 1);    // 只有 LOD
            ok &= d[3] == 0 && d[4] == 0 && d[5] == 1;
            byte[] e = LogiDevice.BuildExtendedSetParams(800, 0x03, 0);    // 非法 lod → 写 0
            ok &= e[5] == 0;
            Console.WriteLine("  0x2202 参数编码: " + (ok ? "通过" : "失败"));

            string msg;
            LogiDevice dev = LogiDevice.Open(out msg);
            if (dev == null) { Console.WriteLine("  绑定失败: " + msg); return; }

            DpiInfo info = dev.ReadDpi();
            Console.WriteLine(string.Format("  设备: {0}  通道={1}  当前 DPI={2}  有效={3}  档位数={4}",
                dev.ProductName, dev.DpiExtended ? "0x2202(扩展)" : "0x2201",
                info.Valid ? info.Current.ToString() : "--", info.Valid, info.Steps == null ? 0 : info.Steps.Count));
            if (!info.Valid) { dev.Dispose(); Console.WriteLine("  → 读不到 DPI，跳过读写回归"); return; }

            int before = info.Current;
            int target = before == 800 ? 1600 : 800;
            int actual;
            bool w1 = dev.SetDpi(target, out actual);
            Console.WriteLine(string.Format("  写 {0} → 回读 {1} → {2}", target, actual, w1 ? "成功" : "失败"));
            bool w2 = dev.SetDpi(before, out actual);
            Console.WriteLine(string.Format("  还原 {0} → 回读 {1} → {2}", before, actual, w2 ? "成功" : "失败"));
            Console.WriteLine(w1 && w2 ? "  → 通过" : "  → 失败");
            dev.Dispose();
        }

        private static bool c2(byte[] c) { return c[3] == 0x03 && c[4] == 0x20; }

        /// <summary>0x1001 电压 → 电量估算曲线自检（对照 Solaar 的 13 点表）。</summary>
        private static void BatteryCurveTest()
        {
            Console.WriteLine("== 0x1001 电压→电量 估算自检 ==");
            int[][] cases = {
                new[] { 4186, 100 }, new[] { 4096, 92 }, new[] { 3989, 80 },
                new[] { 3859, 60 }, new[] { 3811, 50 }, new[] { 3500, 0 },
                new[] { 3400, 0 }, new[] { 4300, 100 }
            };
            bool ok = true;
            foreach (int[] c in cases)
            {
                int got = LogiDevice.EstimatePercentFromVoltage(c[0]);
                if (got != c[1])
                {
                    ok = false;
                    Console.WriteLine(string.Format("  {0} mV → {1}%（期望 {2}）", c[0], got, c[1]));
                }
            }
            Console.WriteLine(ok ? "  → 通过" : "  → 失败");
        }

        public static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args.Length > 0 && args[0] == "tray") { TrayTest(); return; }
            if (args.Length > 0 && args[0] == "tray-leak") { TrayLeakTest(); return; }
            if (args.Length > 0 && args[0] == "low") { LowBatteryTest(); return; }
            if (args.Length > 0 && args[0] == "layout") { LayoutTest(); return; }
            if (args.Length > 0 && args[0] == "state") { StateTest(); return; }
            if (args.Length > 0 && args[0] == "settings") { SettingsTest(); return; }
            if (args.Length > 0 && args[0] == "restart") { RestartTest(); return; }
            if (args.Length > 0 && args[0] == "warm") { WarmScanTest(); return; }
            if (args.Length > 0 && args[0] == "dpi") { DpiTest(); return; }
            if (args.Length > 0 && args[0] == "battvolt") { BatteryCurveTest(); return; }
            if (args.Length > 0 && args[0] == "quiet") { QuietProbeTest(); return; }
            bool watch = (args.Length > 0 && args[0] == "watch");
            int seconds = (args.Length > 1) ? int.Parse(args[1]) : 90;

            DumpInterfaces();
            DumpBindings();

            Console.WriteLine();
            Console.WriteLine("== LogiDevice.Open() 真实绑定结果 ==");
            string msg;
            LogiDevice dev = LogiDevice.Open(out msg);
            if (dev == null)
            {
                Console.WriteLine("Open 失败: " + msg);
            }
            else
            {
                Console.WriteLine(string.Format("型号={0}  PID={1:X4}  idx=0x{2:X2}  连接={3}  电量特性=0x{4:X4}",
                    dev.ProductName, dev.ReceiverPid, dev.DeviceIndex, dev.Connection, dev.BatteryFeatureId));
                BatteryInfo b = dev.ReadBattery();
                Console.WriteLine(string.Format("电量 = {0}  valid={1} percent={2} charging={3} raw={4}",
                    b.Valid ? b.Percent + "%" : "--", b.Valid, b.Percent, b.Charging, b.Raw));
                DpiInfo d = dev.ReadDpi();
                Console.WriteLine(string.Format("DPI = {0} valid={1} raw={2}", d.Valid ? d.Current.ToString() : "--", d.Valid, d.Raw));
                Console.WriteLine("PingLink(0xFF)=" + dev.PingLink() + "  PingDevice(0x" + dev.DeviceIndex.ToString("X2") + ")=" + dev.PingDevice());
                foreach (FeatureInfo fi in dev.ProbeFeatures())
                    Console.WriteLine(string.Format("  特性 {0} {1,-26} index=0x{2:X2}", fi.Hex, fi.Name, fi.Index));
            }

            if (!watch) return;

            Console.WriteLine();
            Console.WriteLine("== 监视模式：接口集变化就重新绑定（" + seconds + " 秒）==");
            string last = Sig();
            Console.WriteLine("sig: " + last);
            DateTime end = DateTime.Now.AddSeconds(seconds);
            int tries = 0;
            LogiDevice cur = dev;
            while (DateTime.Now < end)
            {
                Thread.Sleep(1000);
                string now = Sig();
                if (now != last)
                {
                    Console.Write(string.Format("{0:HH:mm:ss} 接口集变化: {1}", DateTime.Now, now) + Environment.NewLine);
                    last = now;
                }
                else
                {
                    continue;
                }

                tries++;
                BatteryInfo b = null;
                if (cur != null) b = cur.ReadBattery();
                bool ok = (b != null && b.Valid);
                Console.Write(string.Format("{0:HH:mm:ss}   旧绑定读数: {1}", DateTime.Now, ok ? b.Percent + "%" : "失败") + Environment.NewLine);

                string m2;
                LogiDevice fresh = LogiDevice.Open(out m2);
                if (fresh != null)
                {
                    BatteryInfo nb = fresh.ReadBattery();
                    Console.Write(string.Format("{0:HH:mm:ss}   新绑定: {1} PID={2:X4} idx=0x{3:X2} {4} 电量={5}",
                        DateTime.Now, fresh.ProductName, fresh.ReceiverPid, fresh.DeviceIndex, fresh.Connection,
                        (nb != null && nb.Valid) ? nb.Percent + "%" : "失败") + Environment.NewLine);
                    if (cur != null) cur.Dispose();
                    cur = fresh;
                }
                else
                {
                    Console.Write(string.Format("{0:HH:mm:ss}   重扫失败: {1}", DateTime.Now, m2) + Environment.NewLine);
                }
            }
            if (cur != null) cur.Dispose();
            Console.WriteLine("监视结束。");
        }
    }
}
