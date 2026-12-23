// LogiLite - 轻量罗技鼠标配置工具
// 直接通过 HID++ 2.0 协议与 LIGHTSPEED 接收器通信，不依赖 G HUB、不联网、不写注册表。
// 目标框架 .NET Framework 4.8（Win10/11 自带），单文件绿色运行。
// 作者：为 G PRO X Wireless (LIGHTSPEED, PID C547) 定制，其他 HID++ 2.0 罗技设备通用。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// 让 exe 的「属性 → 详细信息」和「应用和功能」里显示真实版本，而不是 0.0.0.0
[assembly: AssemblyTitle("LogiLite")]
[assembly: AssemblyProduct("LogiLite")]
[assembly: AssemblyCompany("代浩")]
[assembly: AssemblyDescription("罗技鼠标轻量电量 / DPI 工具，常驻托盘显示电量")]
[assembly: AssemblyCopyright("© 2026 代浩")]
[assembly: AssemblyVersion("1.30.0.0")]
[assembly: AssemblyFileVersion("1.30.0.0")]

namespace LogiLite
{
    // ======================= Win32 / HID 互操作 =======================
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA
        {
            public int cbSize;
            public Guid InterfaceClassGuid;
            public int Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDD_ATTRIBUTES
        {
            public int Size;
            public ushort VendorID;
            public ushort ProductID;
            public ushort VersionNumber;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HIDP_CAPS
        {
            public ushort Usage;
            public ushort UsagePage;
            public ushort InputReportByteLength;
            public ushort OutputReportByteLength;
            public ushort FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
            public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes;
            public ushort NumberInputButtonCaps;
            public ushort NumberInputValueCaps;
            public ushort NumberInputDataIndices;
            public ushort NumberOutputButtonCaps;
            public ushort NumberOutputValueCaps;
            public ushort NumberOutputDataIndices;
            public ushort NumberFeatureButtonCaps;
            public ushort NumberFeatureValueCaps;
            public ushort NumberFeatureDataIndices;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct OVERLAPPED
        {
            public IntPtr Internal;
            public IntPtr InternalHigh;
            public int Offset;
            public int OffsetHigh;
            public IntPtr hEvent;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr h, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr h, ref SP_DEVICE_INTERFACE_DATA d, IntPtr det, int sz, ref int req, IntPtr info);

        [DllImport("setupapi.dll")]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr h);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetPreparsedData(IntPtr h, ref IntPtr pp);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_FreePreparsedData(IntPtr pp);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr pp, ref HIDP_CAPS c);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr CreateFile(string n, uint a, uint s, IntPtr sec, uint d, uint f, IntPtr t);

        // 同步写（不带 OVERLAPPED）：给 HID++ 1.0 的 7 字节短接口发请求用
        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "WriteFile")]
        public static extern bool WriteFileSync(IntPtr h, byte[] buf, int len, IntPtr written, IntPtr ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(IntPtr h, byte[] buf, int len, IntPtr written, ref OVERLAPPED ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadFile(IntPtr h, byte[] buf, int len, IntPtr read, ref OVERLAPPED ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetOverlappedResult(IntPtr h, ref OVERLAPPED ov, out int transferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr CreateEvent(IntPtr a, bool manual, bool init, IntPtr name);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern int WaitForSingleObject(IntPtr h, int ms);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIo(IntPtr h);

        // 只取消指定 OVERLAPPED 的那一个操作。CancelIo 会把句柄上所有未完成 IO 一起取消，
        // 读超时时顺手把正在等结果的 WriteFile 也取消掉 —— 写操作失败会被判成链路死亡，
        // 表现就是「偶发读不到数据 + 不停重连」。
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(IntPtr h, ref OVERLAPPED ov);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ResetEvent(IntPtr h);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterWindowMessage(string message);

        // 让标题栏跟着深色主题走（Win10 1809+ 用属性 20，更早的用 19）
        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // 崩溃/被系统结束时，让 Windows 把常驻程序重新拉起来
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterApplicationRestart(string commandLine, int flags);

        [StructLayout(LayoutKind.Sequential)]
        public struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        // 原始输入（Raw Input）：用来数鼠标每秒发多少个报文，从而测出实际回报率
        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);

        public const int WM_INPUT = 0x00FF;
        public const uint RIDEV_INPUTSINK = 0x00000100;   // 窗口不在前台也能收到
        public const uint RIDEV_REMOVE = 0x00000001;

        // 距上次用户输入（鼠标或键盘）过了多少毫秒 —— 用来判断「设备大概已经醒了」
        [DllImport("user32.dll")]
        public static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

        public const uint GENERIC_READ_WRITE = 0xC0000000;
        public const uint FILE_SHARE_RW = 3;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const int ERROR_IO_PENDING = 997;
        public const int WAIT_OBJECT_0 = 0;

        // 只有这些错误才说明句柄/设备真的没了；其它（参数错、忙、内存不足）只是这一包失败
        public const int ERROR_INVALID_HANDLE = 6;
        public const int ERROR_GEN_FAILURE = 31;
        public const int ERROR_OPERATION_ABORTED = 995;
        public const int ERROR_DEVICE_NOT_CONNECTED = 1167;
        public const int ERROR_NO_SUCH_DEVICE = 433;

        public static bool IsFatalDeviceError(int err)
        {
            return err == ERROR_INVALID_HANDLE || err == ERROR_GEN_FAILURE ||
                   err == ERROR_DEVICE_NOT_CONNECTED || err == ERROR_NO_SUCH_DEVICE ||
                   err == ERROR_OPERATION_ABORTED;
        }
    }

    // ======================= HID 接口枚举 =======================
    internal class HidInterface
    {
        public string Path;
        public ushort Pid;
        public ushort UsagePage;
        public ushort Usage;
        public int OutLen;
        public int InLen;

        public static List<HidInterface> Enumerate(ushort vid)
        {
            List<HidInterface> list = new List<HidInterface>();
            Guid guid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030"); // GUID_DEVINTERFACE_HID
            IntPtr h = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT|DEVICEINTERFACE
            if (h == (IntPtr)(-1)) return list;
            try
            {
                int i = 0;
                while (true)
                {
                    Native.SP_DEVICE_INTERFACE_DATA did = new Native.SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                    if (!Native.SetupDiEnumDeviceInterfaces(h, IntPtr.Zero, ref guid, i, ref did)) break;
                    i++;
                    int req = 0;
                    Native.SetupDiGetDeviceInterfaceDetail(h, ref did, IntPtr.Zero, 0, ref req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetail(h, ref did, buf, req, ref req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        IntPtr hf = Native.CreateFile(path, 0, Native.FILE_SHARE_RW, IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                        if (hf == (IntPtr)(-1)) continue;
                        try
                        {
                            Native.HIDD_ATTRIBUTES at = new Native.HIDD_ATTRIBUTES();
                            at.Size = Marshal.SizeOf(typeof(Native.HIDD_ATTRIBUTES));
                            if (!Native.HidD_GetAttributes(hf, ref at)) continue;
                            if (at.VendorID != vid) continue;

                            HidInterface item = new HidInterface();
                            item.Path = path;
                            item.Pid = at.ProductID;
                            IntPtr pp = IntPtr.Zero;
                            Native.HIDP_CAPS caps = new Native.HIDP_CAPS();
                            if (Native.HidD_GetPreparsedData(hf, ref pp) && pp != IntPtr.Zero)
                            {
                                if (Native.HidP_GetCaps(pp, ref caps) == 0x00110000)
                                {
                                    item.UsagePage = caps.UsagePage;
                                    item.Usage = caps.Usage;
                                    item.OutLen = caps.OutputReportByteLength;
                                    item.InLen = caps.InputReportByteLength;
                                }
                                Native.HidD_FreePreparsedData(pp);
                            }
                            list.Add(item);
                        }
                        finally { Native.CloseHandle(hf); }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(h); }
            return list;
        }
    }

    // ======================= 接口集指纹（廉价看门狗，不做任何设备 IO） =======================
    // 只枚举设备接口路径、不打开句柄，几毫秒完成。插拔数据线 / 接收器上电 / 模式切换
    // 都会改变这个指纹，用它来触发立即重绑，不再靠 ping 猜链路死活。
    internal static class HidScan
    {
        public static string Signature(ushort vid)
        {
            List<string> paths = new List<string>();
            Guid guid = new Guid("4D1E55B2-F16F-11CF-88CB-001111000030");
            IntPtr h = Native.SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x12);
            if (h == (IntPtr)(-1)) return "";
            try
            {
                string tag = "vid_" + vid.ToString("x4");
                int i = 0;
                while (true)
                {
                    Native.SP_DEVICE_INTERFACE_DATA did = new Native.SP_DEVICE_INTERFACE_DATA();
                    did.cbSize = Marshal.SizeOf(typeof(Native.SP_DEVICE_INTERFACE_DATA));
                    if (!Native.SetupDiEnumDeviceInterfaces(h, IntPtr.Zero, ref guid, i, ref did)) break;
                    i++;
                    int req = 0;
                    Native.SetupDiGetDeviceInterfaceDetail(h, ref did, IntPtr.Zero, 0, ref req, IntPtr.Zero);
                    if (req <= 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!Native.SetupDiGetDeviceInterfaceDetail(h, ref did, buf, req, ref req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                        if (string.IsNullOrEmpty(path)) continue;
                        if (path.IndexOf(tag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        paths.Add(path);
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { Native.SetupDiDestroyDeviceInfoList(h); }
            paths.Sort(StringComparer.Ordinal);
            return string.Join(";", paths.ToArray());
        }
    }

    // ======================= HID++ 链路 =======================
    internal class HidLink : IDisposable
    {
        private IntPtr handle = IntPtr.Zero;
        private int outLen = 20;

        private readonly object sendLock = new object();    // 串行化请求
        private readonly object stateLock = new object();   // 保护 pending 字段
        private byte lastSwid = 0;
        private byte pendSwid;
        private byte pendDev;
        private byte pendFeat;
        private byte[] pendResp;
        private byte pendErrCode;
        private bool pendReg1;                // 正在等一条 HID++ 1.0 寄存器应答
        private byte pendReg1Reg;
        private byte pendReg1Sub;
        private readonly ManualResetEvent pendDone = new ManualResetEvent(false);

        private Thread reader;
        private volatile bool running;
        private volatile bool dead;                 // 句柄已失效（设备被拔掉），需要上层重连

        // OVERLAPPED 必须活到操作真正结束，绝不能放在栈上：超时后要 CancelIo 并等内核收尸
        private IntPtr readEvent = IntPtr.Zero;
        private IntPtr writeEvent = IntPtr.Zero;
        private Native.OVERLAPPED readOv;
        private Native.OVERLAPPED writeOv;
        private byte[] readBuf;

        public bool IsDead { get { return dead; } }

        /// <summary>上一次请求拿到的 HID++ 错误码（非 0 表示设备明确拒绝了请求，而不是没应答）。</summary>
        public byte LastErrorCode = 0;

        public int RequestCount = 0;
        public string Path;

        /// <summary>设备主动上报的通知报文（byte3 低四位为 0）。回调运行在读取线程上，禁止在里面发请求。</summary>
        public event Action<byte[]> Notification;

        /// <summary>句柄失效（设备被拔掉 / 切换连接方式）。在后台线程触发。</summary>
        public event Action LinkLost;

        public bool Open(string path, int outputLength, int inputLength)
        {
            Close();
            Path = path;
            // 只有 7 字节短报文通道的接口（部分有线直连设备）必须发 0x10 短报文，
            // 硬塞 20 字节会被 WriteFile 直接拒掉（ERROR_INVALID_PARAMETER），
            // 老代码把这种情况标成 dead，等于一插线就永久绑不上。
            outLen = outputLength >= 20 ? 20 : 7;
            handle = Native.CreateFile(path, Native.GENERIC_READ_WRITE, Native.FILE_SHARE_RW,
                IntPtr.Zero, Native.OPEN_EXISTING, Native.FILE_FLAG_OVERLAPPED, IntPtr.Zero);
            if (handle == (IntPtr)(-1) || handle == IntPtr.Zero)
            {
                handle = IntPtr.Zero;
                return false;
            }

            dead = false;
            // 读缓冲必须不小于接口真实的输入报文长度，否则 ReadFile 会一直以
            // ERROR_INVALID_PARAMETER 失败（句柄看起来还活着，就是永远读不到数据）。
            readBuf = new byte[Math.Max(inLenSafe, inputLength)];
            readEvent = Native.CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
            writeEvent = Native.CreateEvent(IntPtr.Zero, true, false, IntPtr.Zero);
            readOv = new Native.OVERLAPPED();
            readOv.hEvent = readEvent;
            writeOv = new Native.OVERLAPPED();
            writeOv.hEvent = writeEvent;

            running = true;
            reader = new Thread(ReaderLoop);
            reader.IsBackground = true;
            reader.Name = "LogiLite-HID-reader";
            reader.Start();
            return true;
        }

        public void Close()
        {
            running = false;
            if (handle != IntPtr.Zero && handle != (IntPtr)(-1))
            {
                // 必须用 CancelIoEx 定向取消：CancelIo 只取消「调用它的那个线程」发出的 I/O，
                // 而这里的挂起读是读线程发的 —— 用 CancelIo 等于没取消，
                // Join 一超时就把 readBuf 置空，读线程随后 Array.Copy(null) 直接把进程带走（实测崩过）。
                try { Native.CancelIoEx(handle, ref readOv); } catch { }
                try { Native.CancelIoEx(handle, ref writeOv); } catch { }
            }
            if (reader != null)
            {
                try { reader.Join(2000); } catch { }
                reader = null;
            }
            if (handle != IntPtr.Zero && handle != (IntPtr)(-1))
            {
                try { Native.CloseHandle(handle); } catch { }
            }
            handle = IntPtr.Zero;
            if (readEvent != IntPtr.Zero) { try { Native.CloseHandle(readEvent); } catch { } readEvent = IntPtr.Zero; }
            if (writeEvent != IntPtr.Zero) { try { Native.CloseHandle(writeEvent); } catch { } writeEvent = IntPtr.Zero; }
            readBuf = null;
            dead = false;
            LastErrorCode = 0;
        }

        public void Dispose() { Close(); }

        public bool IsOpen { get { return handle != IntPtr.Zero && handle != (IntPtr)(-1); } }

        /// <summary>唯一的读取者：把应答分发给等待中的请求，把通知抛给订阅者。句柄失效时立即退出，绝不空转。</summary>
        private void ReaderLoop()
        {
            // 轮询间隔：每轮要 ReadFile + CancelIoEx + GetOverlappedResult 三次系统调用，
            // 400ms 时实测空闲 I/O 里有 2~3 次/秒是它带来的。电量通知晚 0.9 秒毫无感知，
            // 所以放宽到 900ms，把空闲唤醒次数压下来一半以上。
            const int idlePollMs = 900;

            while (running)
            {
                try
                {
                    int got;
                    int t0 = Environment.TickCount;
                    bool ok = ReadOnce(idlePollMs, out got);
                    if (!ok)
                    {
                        if (dead)
                        {
                            // 只有「不是我们主动关的」才算链路真断了。
                            // Close() 取消 IO 时也会让读操作以 ABORTED 失败并置 dead，
                            // 如果不加 running 判断，每次正常重绑都会误报一次链路断开。
                            if (running)
                            {
                                Action lh = LinkLost;
                                if (lh != null) ThreadPool.QueueUserWorkItem(delegate { try { lh(); } catch { } });
                            }
                            break;
                        }
                        // 超时会阻塞满 idlePollMs，不会空转；但读写错误是立刻返回的，
                        // 若不加延时，循环就会以几十万次/秒空转把一个核烧满。
                        if (Environment.TickCount - t0 < 100) Thread.Sleep(60);
                        continue;
                    }
                    if (got < 7) continue;

                    // 取本地快照：Close() 可能刚好把 readBuf 置空，
                    // 直接 Array.Copy(readBuf, …) 会在空引用上抛异常 → 后台线程未处理异常 → 进程崩溃。
                    byte[] src = readBuf;
                    if (src == null || got > src.Length) continue;

                    byte[] p = new byte[got];
                    Array.Copy(src, p, got);

                byte sw = (byte)(p[3] & 0x0F);
                if (sw == 0)
                {
                    Action<byte[]> h = Notification;
                    if (h != null)
                    {
                        try { h(p); } catch { }
                    }
                    continue;
                }

                lock (stateLock)
                {
                    bool isError = (p[3] & 0x80) != 0;   // HID++ 错误应答：功能位 0x8，byte4 是错误码

                    if (pendReg1)
                    {
                        // HID++ 1.0 长寄存器应答：[0x11, 0xFF, 0x83, reg, sub, ...]
                        // 错误应答：[0x10, 0xFF, 0x8F, 0x83, reg, code]
                        if (p[1] == 0xFF && p[2] == 0x83 && p[3] == pendReg1Reg && p[4] == pendReg1Sub)
                        {
                            pendResp = p;
                            pendDone.Set();
                        }
                        else if (p[2] == 0x8F)
                        {
                            pendErrCode = (p.Length > 5) ? p[5] : (byte)0xFF;
                            pendDone.Set();
                        }
                        continue;   // 寄存器模式期间不参与 2.0 匹配
                    }
                    if (pendResp == null && pendErrCode == 0 && sw == pendSwid && p[1] == pendDev &&
                        (pendFeat == 0 || p[2] == pendFeat))
                    {
                        if (isError) pendErrCode = (p.Length > 4) ? p[4] : (byte)0xFF;
                        else pendResp = p;
                        pendDone.Set();
                    }
                }
                }
                catch (Exception ex)
                {
                    // 读线程里任何意外都不能让异常逃出去 —— .NET Framework 里
                    // 后台线程的未处理异常会直接把整个进程带走（这个坑实测踩过）。
                    Log.Write("HID 读线程异常（已兜住，继续运行）: " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        }

        /// <summary>读一包。返回 false 表示超时或出错；dead=true 表示句柄已失效。</summary>
        private bool ReadOnce(int timeoutMs, out int got)
        {
            got = 0;
            byte[] buf = readBuf;
            if (buf == null || readEvent == IntPtr.Zero) return false;

            Native.ResetEvent(readEvent);
            readOv.Internal = IntPtr.Zero;
            readOv.InternalHigh = IntPtr.Zero;
            readOv.Offset = 0;
            readOv.OffsetHigh = 0;

            bool ok = Native.ReadFile(handle, buf, buf.Length, IntPtr.Zero, ref readOv);
            if (ok)
            {
                if (!Native.GetOverlappedResult(handle, ref readOv, out got, false)) { failedRead(); return false; }
                return got > 0;
            }

            int err = Marshal.GetLastWin32Error();
            if (err != Native.ERROR_IO_PENDING)
            {
                if (Native.IsFatalDeviceError(err)) dead = true;
                return false;
            }

            if (Native.WaitForSingleObject(readEvent, timeoutMs) != Native.WAIT_OBJECT_0)
            {
                // 超时：只取消这一次读，别碰别的线程正在等的写操作，然后等内核真正收尾，
                // 否则复用 OVERLAPPED 会踩坏句柄状态。
                Native.CancelIoEx(handle, ref readOv);
                int dummy;
                Native.GetOverlappedResult(handle, ref readOv, out dummy, true);
                return false;
            }

            if (!Native.GetOverlappedResult(handle, ref readOv, out got, false)) { failedRead(); return false; }
            return got > 0;
        }

        private void failedRead()
        {
            int e = Marshal.GetLastWin32Error();
            if (Native.IsFatalDeviceError(e) || e == 0) dead = true;
        }

        public byte[] Request(byte deviceIndex, byte featureIndex, byte function, byte[] parms, int timeoutMs)
        {
            lock (sendLock)
            {
                if (!IsOpen || !running || dead) return null;

                byte[] p = new byte[outLen];
                p[0] = outLen >= 20 ? (byte)0x11 : (byte)0x10;   // 长报文 / 短报文
                p[1] = deviceIndex;
                p[2] = featureIndex;
                byte sw;
                lock (stateLock)
                {
                    lastSwid++;
                    if (lastSwid > 0x0F) lastSwid = 1;
                    sw = lastSwid;
                    pendSwid = sw;
                    pendDev = deviceIndex;
                    pendFeat = featureIndex;
                    pendResp = null;
                    pendErrCode = 0;
                    pendReg1 = false;
                    pendDone.Reset();
                }
                p[3] = (byte)((function << 4) | sw);
                if (parms != null)
                {
                    int n = Math.Min(parms.Length, outLen - 4);
                    Array.Copy(parms, 0, p, 4, n);
                }

                if (!WritePacket(p))
                {
                    lock (stateLock) { pendResp = null; }
                    return null;
                }
                RequestCount++;

                if (!pendDone.WaitOne(timeoutMs))
                {
                    // 超时：清掉 pending，迟到的应答会因为 swid 不匹配被丢弃
                    lock (stateLock) { pendResp = null; pendErrCode = 0; }
                    return null;
                }
                lock (stateLock)
                {
                    LastErrorCode = pendErrCode;
                    byte[] r = pendResp;
                    pendResp = null;
                    pendErrCode = 0;
                    return r;
                }
            }
        }

        private bool WritePacket(byte[] data)
        {
            if (writeEvent == IntPtr.Zero) return false;

            Native.ResetEvent(writeEvent);
            writeOv.Internal = IntPtr.Zero;
            writeOv.InternalHigh = IntPtr.Zero;
            writeOv.Offset = 0;
            writeOv.OffsetHigh = 0;

            bool ok = Native.WriteFile(handle, data, data.Length, IntPtr.Zero, ref writeOv);
            if (ok) return true;

            int err = Marshal.GetLastWin32Error();
            if (err != Native.ERROR_IO_PENDING)
            {
                // 参数错（比如报文长度跟接口不匹配）只说明这一包发不出去，不代表设备没了
                if (Native.IsFatalDeviceError(err)) dead = true;
                return false;
            }

            if (Native.WaitForSingleObject(writeEvent, 800) != Native.WAIT_OBJECT_0)
            {
                Native.CancelIoEx(handle, ref writeOv);
                int dummy;
                Native.GetOverlappedResult(handle, ref writeOv, out dummy, true);
                return false;
            }

            int written;
            if (!Native.GetOverlappedResult(handle, ref writeOv, out written, false))
            {
                err = Marshal.GetLastWin32Error();
                if (Native.IsFatalDeviceError(err) || err == 0) dead = true;
                return false;
            }
            return true;
        }

        private int inLenSafe { get { return outLen >= 20 ? 20 : 7; } }

        public byte[] Request(byte deviceIndex, byte featureIndex, byte function, byte[] parms)
        {
            return Request(deviceIndex, featureIndex, function, parms, 900);
        }

        /// <summary>
        /// HID++ 1.0 长寄存器读（读接收器里「已配对设备」的信息用）。
        /// Windows 上短报文集合和长报文集合是两个独立接口：请求必须从 7 字节集合发
        /// （[0x10, 0xFF, 0x83, reg, sub, 0, 0]），应答回到 20 字节集合，由本链路的读线程接收。
        /// </summary>
        public byte[] ReadRegister1(string shortPath, byte reg, byte sub, int timeoutMs)
        {
            lock (sendLock)
            {
                if (!IsOpen || !running || dead) return null;

                IntPtr sh = Native.CreateFile(shortPath, Native.GENERIC_READ_WRITE, Native.FILE_SHARE_RW,
                    IntPtr.Zero, Native.OPEN_EXISTING, 0, IntPtr.Zero);
                if (sh == (IntPtr)(-1) || sh == IntPtr.Zero) return null;

                try
                {
                    lock (stateLock)
                    {
                        pendReg1 = true;
                        pendReg1Reg = reg;
                        pendReg1Sub = sub;
                        pendResp = null;
                        pendErrCode = 0;
                        pendDone.Reset();
                    }

                    byte[] req = new byte[] { 0x10, 0xFF, 0x83, reg, sub, 0x00, 0x00 };
                    if (!Native.WriteFileSync(sh, req, req.Length, IntPtr.Zero, IntPtr.Zero))
                    {
                        lock (stateLock) { pendReg1 = false; }
                        return null;
                    }

                    if (!pendDone.WaitOne(timeoutMs))
                    {
                        lock (stateLock) { pendResp = null; pendReg1 = false; }
                        return null;
                    }
                    lock (stateLock)
                    {
                        byte[] r = pendResp;
                        pendResp = null;
                        pendReg1 = false;
                        return r;
                    }
                }
                finally
                {
                    try { Native.CloseHandle(sh); } catch { }
                }
            }
        }
    }

    // ======================= 轻量日志 =======================
    internal static class Log
    {
        private static readonly object gate = new object();
        private static string path;
        private static string dataDir;

        /// <summary>可写目录：优先程序目录；装在 Program Files 之类没权限的地方就退到 %LOCALAPPDATA%\LogiLite。</summary>
        public static string DataDir
        {
            get
            {
                if (dataDir != null) return dataDir;

                List<string> dirs = new List<string>();
                try { dirs.Add(Path.GetDirectoryName(Application.ExecutablePath)); } catch { }
                try
                {
                    dirs.Add(Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LogiLite"));
                }
                catch { }

                foreach (string dir in dirs)
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    try
                    {
                        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        string probe = Path.Combine(dir, "LogiLite.log");
                        File.AppendAllText(probe, "", Encoding.UTF8);   // 试探可写
                        dataDir = dir;
                        return dataDir;
                    }
                    catch { }
                }
                dataDir = "";
                return dataDir;
            }
        }

        public static string FilePath
        {
            get
            {
                if (path != null) return path;
                string dir = DataDir;
                path = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "LogiLite.log");
                return path;
            }
        }

        public static void Write(string msg)
        {
            try
            {
                string p = FilePath;
                if (string.IsNullOrEmpty(p)) return;
                lock (gate)
                {
                    FileInfo fi = new FileInfo(p);
                    if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
                    File.AppendAllText(p,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch { }
        }

        /// <summary>把文本写到磁盘，程序目录不可写时退到「文档」。</summary>
        public static string WriteOutputFile(string fileName, string content, out string error)
        {
            error = "";
            List<string> dirs = new List<string>();
            try { dirs.Add(Path.GetDirectoryName(Application.ExecutablePath)); } catch { }
            try { dirs.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); } catch { }

            foreach (string dir in dirs)
            {
                if (string.IsNullOrEmpty(dir)) continue;
                try
                {
                    string file = Path.Combine(dir, fileName);
                    File.WriteAllText(file, content, Encoding.UTF8);
                    return file;
                }
                catch (Exception ex) { error = ex.Message; }
            }
            return null;
        }
    }

    // ======================= 配置（纯文本 ini，不碰注册表） =======================
    internal static class Settings
    {
        private static readonly object gate = new object();
        private static Dictionary<string, string> values;
        private static string file;

        public static string FilePath
        {
            get
            {
                if (file != null) return file;
                string dir = Log.DataDir;
                file = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir, "LogiLite.ini");
                return file;
            }
        }

        private static void EnsureLoaded()
        {
            if (values != null) return;
            values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string p = FilePath;
                if (!string.IsNullOrEmpty(p) && File.Exists(p))
                {
                    foreach (string raw in File.ReadAllLines(p, Encoding.UTF8))
                    {
                        // 记事本 / PowerShell 存 UTF-8 可能带 BOM，第一行会多出一个 \uFEFF，
                        // 不剥掉的话「第一行的配置项」永远读不到（这个坑实测踩过）。
                        string line = raw.TrimStart('\uFEFF').Trim();
                        if (line.Length == 0 || line.StartsWith("#")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                    }
                }
            }
            catch { }
        }

        public static string Get(string key, string fallback)
        {
            lock (gate)
            {
                EnsureLoaded();
                string v;
                return values.TryGetValue(key, out v) ? v : fallback;
            }
        }

        /// <summary>读整数配置，越界就用默认值（防止手改 ini 写进离谱的数字）。</summary>
        public static int GetInt(string key, int fallback, int min, int max)
        {
            int v;
            string raw = Get(key, "");
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= min && v <= max)
                return v;
            return fallback;
        }

        public static void Set(string key, string value)
        {
            lock (gate)
            {
                EnsureLoaded();
                string old;
                if (values.TryGetValue(key, out old) && old == value) return;   // 没变就不写盘
                values[key] = value;
                Save();
            }
        }

        private static void Save()
        {
            try
            {
                string p = FilePath;
                if (string.IsNullOrEmpty(p)) return;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# LogiLite 配置（自动生成，可以直接编辑；改完重启程序生效）");
                sb.AppendLine("# battery.low  = 低电量阈值，到这个值及以下托盘数字变红（默认 19，范围 5-50）");
                sb.AppendLine("# dpi.custom   = 你自己填过的 DPI，逗号分隔，最近的在前");
                foreach (KeyValuePair<string, string> kv in values)
                    sb.AppendLine(kv.Key + "=" + kv.Value);
                // 不带 BOM 写盘：任何编辑器打开都不会看到乱码，也不会污染第一行
                File.WriteAllText(p, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    // ======================= 设备模型 =======================
    internal class FeatureInfo
    {
        public int Id;
        public string Name;
        public int Index;
        public FeatureInfo(int id, string name, int index) { Id = id; Name = name; Index = index; }
        public string Hex { get { return "0x" + Id.ToString("X4"); } }
    }

    internal class BatteryInfo
    {
        public bool Valid;
        public int Percent;
        public bool Charging;      // 正在充（含慢充）
        public bool Full;          // 充满后接着线
        public bool Plugged;       // 外部供电（插着线）
        public string Raw;
        public bool Estimated;     // 设备只报电压（0x1001），百分比是按电压曲线估的，不是设备给的数
        public int VoltageMv;      // 0x1001 读到的毫伏值
    }

    internal class DpiInfo
    {
        public bool Valid;
        public int Current;
        public int SensorCount;
        public List<int> Steps = new List<int>();
        public string Raw;
    }

    internal class LogiDevice : IDisposable
    {
        public const byte RECEIVER_INDEX = 0xFF;

        private HidLink link = new HidLink();
        private Dictionary<int, int> featureCache = new Dictionary<int, int>();

        public byte DeviceIndex = 1;
        public string ProductName = "";
        public ushort ReceiverPid;
        public string Connection = "";
        public string LogText = "";
        /// <summary>绑定当时现场有哪些 HID++ 接口（按 PID 去重排序）。用来判断“是真切换了模式”还是“只是鼠标睡了”</summary>
        public string InterfaceSignature = "";
        private int batteryFeature = 0;
        public int BatteryFeatureId = 0;

        /// <summary>绑定是否经过「真的读出一包电量」这一关。没有校验过的绑定只能显示型号，不能当数据源。</summary>
        public bool Confirmed = false;

        // 接收器那边读出来的设备身份：无线 PID、厂商代号、上报间隔
        public string Wpid = "";
        public string Codename = "";
        public int PollingMs = 0;

        /// <summary>接收器配对信息里的设备类型：1=键盘 2=鼠标 3=小键盘，0=未知。</summary>
        public int DeviceKind = 0;
        /// <summary>是不是鼠标（类型未知时也当鼠标对待，别把真正能用的设备挤掉）。</summary>
        public bool IsMouse { get { return DeviceKind == 2 || DeviceKind == 0; } }

        // DPI：true 表示走 0x2202 EXTENDED_ADJUSTABLE_DPI（PRO X 2 这类鼠标）
        public bool DpiExtended = false;
        public int ExtendedCaps = 0;
        public bool ExtendedProfile = false;

        /// <summary>设备主动上报电量变化。回调在 HID 读取线程上触发，订阅方不得直接做界面操作或发请求。</summary>
        public event Action BatteryChanged;

        /// <summary>链路断开（拔线 / 切换连接方式），订阅方应尽快重新扫描。</summary>
        public event Action LinkLost;

        private void OnLinkLost()
        {
            Action h = LinkLost;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        private void OnLinkNotification(byte[] p)
        {
            if (p == null || p.Length < 5) return;
            if (p[3] != 0x00) return;                 // 只要通知报文
            if (p[1] != DeviceIndex) return;          // 只要本设备
            if (batteryFeature == 0 || p[2] != batteryFeature) return;
            Action h = BatteryChanged;
            if (h != null)
            {
                try { h(); } catch { }
            }
        }

        public int LinkRequestCount { get { return link.RequestCount; } }

        /// <summary>当前句柄是否可用（供界面线程做前置判断，不阻塞）。</summary>
        public bool IsOpenNow { get { return link.IsOpen && !link.IsDead; } }

        /// <summary>这台设备到底有没有电量特性。没有的话（比如新版 M185）再怎么重试也读不到，
        /// 应该直接告诉用户"固件不支持"，而不是当成休眠一直重试。</summary>
        public bool HasBattery { get { return batteryFeature != 0; } }

        /// <summary>当前绑定使用的设备接口路径。</summary>
        public string LinkPath { get { return link.Path; } }

        /// <summary>上一次请求得到的 HID++ 错误码。非 0 表示设备明确拒绝（例如特性索引已失效）。</summary>
        public byte LastRequestError { get { return link.LastErrorCode; } }

        /// <summary>清空特性索引缓存。切换有线/无线后设备会重排特性索引，旧索引必须丢掉重建。</summary>
        public void ClearFeatureCache()
        {
            featureCache.Clear();
            Log.Write("特性索引缓存已清空（切换连接方式后索引会变，旧索引必须丢弃）");
        }

        private static readonly KeyValuePair<int, string>[] KnownFeatures = new KeyValuePair<int, string>[]
        {
            new KeyValuePair<int, string>(0x0003, "DEVICE_FW_VERSION"),
            new KeyValuePair<int, string>(0x0005, "DEVICE_NAME"),
            new KeyValuePair<int, string>(0x0007, "DEVICE_FRIENDLY_NAME"),
            new KeyValuePair<int, string>(0x0020, "CONFIG_CHANGE"),
            new KeyValuePair<int, string>(0x0021, "FEATURE_SET"),
            new KeyValuePair<int, string>(0x1000, "BATTERY_STATUS"),
            new KeyValuePair<int, string>(0x1001, "BATTERY_VOLTAGE"),
            new KeyValuePair<int, string>(0x1004, "UNIFIED_BATTERY"),
            new KeyValuePair<int, string>(0x1D4B, "WIRELESS_DEVICE_STATUS"),
            new KeyValuePair<int, string>(0x1E00, "ENABLE_HIDDEN_FEATURES"),
            new KeyValuePair<int, string>(0x2201, "ADJUSTABLE_DPI"),
            new KeyValuePair<int, string>(0x2202, "EXTENDED_ADJUSTABLE_DPI"),
            new KeyValuePair<int, string>(0x8100, "ONBOARD_PROFILES"),
            new KeyValuePair<int, string>(0x1802, "LED_CONTROL"),
            new KeyValuePair<int, string>(0x1814, "REPORT_RATE")
        };

        /// <summary>链路是否还活着。注意：LIGHTSPEED 接收器（C547）不响应 0xFF 寻址，这里只作诊断参考。</summary>
        public bool IsAlive()
        {
            return PingLink();
        }

        /// <summary>“设备本身”是否应答。无线时是接收器上的配对索引，有线时就是 0xFF。</summary>
        public bool PingDevice()
        {
            if (!link.IsOpen || link.IsDead) return false;
            return link.Request(DeviceIndex, 0x00, 0x00, new byte[] { 0, 0, 0 }, 380) != null;
        }

        /// <summary>链路（接收器 / 直连接口）是否还在。接收器在、鼠标不在时这里仍然为 true。</summary>
        public bool PingLink()
        {
            if (!link.IsOpen || link.IsDead) return false;
            return link.Request(RECEIVER_INDEX, 0x00, 0x00, new byte[] { 0, 0, 0 }, 380) != null;
        }

        // ---- 绑定过程留痕：写日志 + 供诊断面板显示 ----
        public static readonly List<string> Trace = new List<string>();

        private static void TraceLine(string s)
        {
            lock (Trace)
            {
                Trace.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
                if (Trace.Count > 60) Trace.RemoveAt(0);
            }
            Log.Write(s);
        }

        /// <summary>只进内存轨迹（诊断面板用），不写日志文件 —— 给睡眠期探测降频用。</summary>
        private static void TraceOnly(string s)
        {
            lock (Trace)
            {
                Trace.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
                if (Trace.Count > 60) Trace.RemoveAt(0);
            }
        }

        // ---- 睡眠期探测日志降频 ----
        // 鼠标睡着时每一分钟都会探一次「旧通道」，一次两行（候选数 + 无应答）。
        // 实测 47 小时刷了 1808 条，日志到 256KB 就被整份删掉，等于每两天丢一次历史。
        // 现在：连续探测时第 1 次和每 10 次才写文件，内存轨迹仍逐条保留；一绑定成功计数归零。
        private static int quietProbeCount;

        private static bool LogQuietProbe()
        {
            quietProbeCount++;
            return quietProbeCount == 1 || (quietProbeCount % 10) == 0;
        }

        /// <summary>
        /// 扫描并绑定。判据从「谁的 ping 通」改成「谁真的能读出一包电量」：
        /// 接收器只响应配对索引、不响应 0xFF，靠 ping 判断链路活着会得出相反结论，
        /// 所以绑定必须用实际数据验证，否则模式切换后会挂在一个死通道上再也不重连。
        /// </summary>
        public static LogiDevice Open(out string message)
        {
            int ignored;
            return Open(out message, out ignored, false);
        }

        public static LogiDevice Open(out string message, out int interfaceCount)
        {
            return Open(out message, out interfaceCount, false);
        }

        /// <summary>多带一个「现场有几个 HID++ 接口」——用来区分「接收器没插」和「鼠标睡了」。
        /// warmOnly=true 时只探上次成功的通道：鼠标睡着时这样一轮只要 1 秒多，
        /// 而全量扫描要 12 秒（14 个通道逐个等超时），后者在休眠期间每分钟重试会很难看。</summary>
        public static LogiDevice Open(out string message, out int interfaceCount, bool warmOnly)
        {
            message = "";
            interfaceCount = 0;

            // 睡眠期探测（warmOnly）逐次记日志会把文件刷爆，这里决定这一轮要不要写文件
            bool logProbe = !warmOnly || LogQuietProbe();
            List<HidInterface> all = HidInterface.Enumerate(0x046D);
            List<HidInterface> candidates = new List<HidInterface>();
            List<string> seenPath = new List<string>();
            foreach (HidInterface d in all)
            {
                if (d.UsagePage != 0xFF00) continue;
                if (d.OutLen < 7 && d.InLen < 7) continue;
                if (seenPath.Contains(d.Path)) continue;
                seenPath.Add(d.Path);
                candidates.Add(d);
            }
            interfaceCount = candidates.Count;
            // 长报文通道优先试，先命中就不用再试短通道
            candidates.Sort(delegate(HidInterface a, HidInterface b) { return b.OutLen.CompareTo(a.OutLen); });

            if (candidates.Count == 0)
            {
                message = "没检测到罗技 HID++ 接口：接收器没插好，或者数据线没连到电脑。";
                TraceLine("扫描: 0 个 HID++ 接口");
                return null;
            }
            string scanLine = string.Format("扫描: {0} 个 HID++ 接口候选{1}", candidates.Count, warmOnly ? "（只探旧通道）" : "");
            if (logProbe) TraceLine(scanLine); else TraceOnly(scanLine);

            // 上次成功的通道先试一遍：休眠/短暂掉线后的恢复只需要一次短扫描，
            // 不用把 14 个通道全 ping 一遍（全量扫描在鼠标睡着时要十几秒）。
            if (lastGoodPath != null)
            {
                foreach (HidInterface c in candidates)
                {
                    if (c.Path != lastGoodPath) continue;
                    LogiDevice again = TryBind(c, lastGoodIdx, 1200);
                    if (again != null && again.Confirmed)
                    {
                        message = "";
                        TraceLine(string.Format("绑定（沿用上次通道）: {0} PID={1:X4} idx=0x{2:X2} {3} 电量特性=0x{4:X4}",
                            again.ProductName, again.ReceiverPid, again.DeviceIndex, again.Connection, again.BatteryFeatureId));
                        return Remember(again);
                    }
                    if (again != null) again.Dispose();
                    break;
                }
            }

            if (warmOnly)
            {
                // 旧通道没应答，且现场拓扑没变：几乎必然是鼠标在睡觉。
                // 别在这里做全量扫描 —— 14 个通道逐个等超时要 12 秒，而这期间界面是卡的。
                message = "设备暂不应答（多半在休眠）。等它醒，或动一下鼠标。";
                string failLine = "扫描: 只探旧通道，无应答 → 本轮结束（不做全量扫描）";
                if (logProbe) TraceLine(failLine); else TraceOnly(failLine);
                return null;
            }

            // 重要：任何时刻只保持一个打开的句柄。同一个 HID 接口上若同时有多个待读请求，
            // 内核会把应答交给其中任意一个，两个句柄互相抢包就会表现为「随机读不到数据」。
            // 所以未选中的一律立刻关闭，最后再按需重新打开。

            // 阶段 A：直连通道 0xFF。有线 / 充电时鼠标以自身 PID 出现，这一路最权威。
            string weakPath = null;
            ushort weakPid = 0;
            byte weakIdx = 0;
            string weakName = "";

            foreach (HidInterface c in candidates)
            {
                LogiDevice dev = TryBind(c, RECEIVER_INDEX, 1200);
                if (dev == null) continue;
                if (dev.Confirmed)
                {
                    message = "";
                    TraceLine(string.Format("绑定: {0} PID={1:X4} idx=0xFF {2} 电量特性=0x{3:X4}",
                        dev.ProductName, dev.ReceiverPid, dev.Connection, dev.BatteryFeatureId));
                    return Remember(dev);
                }
                weakPath = c.Path; weakPid = c.Pid; weakIdx = RECEIVER_INDEX; weakName = dev.ProductName;
                dev.Dispose();
            }

            // 阶段 B：接收器配对索引 1–6。
            // 一个接收器上常挂着键盘+鼠标两件（MK 套装之类）：优先绑鼠标 —— 键盘也有电量特性，
            // 谁先遇到就绑谁的话，会把键盘当成"鼠标"用，DPI 之类全都没有。键盘只作后备。
            string fbPath = null;
            byte fbIdx = 0;
            foreach (HidInterface c in candidates)
            {
                for (byte idx = 1; idx <= 6; idx++)
                {
                    // 只有索引 1 给「唤醒等待」，2–6 用短超时：否则鼠标睡着时一次扫描要 30 秒
                    LogiDevice dev = TryBind(c, idx, idx == 1 ? 1200 : 0);
                    if (dev == null) continue;
                    if (dev.Confirmed && dev.IsMouse)
                    {
                        message = "";
                        TraceLine(string.Format("绑定: {0} PID={1:X4} idx=0x{2:X2} {3} 电量特性=0x{4:X4}",
                            dev.ProductName, dev.ReceiverPid, dev.DeviceIndex, dev.Connection, dev.BatteryFeatureId));
                        return Remember(dev);
                    }
                    if (dev.Confirmed)
                    {
                        if (fbPath == null) { fbPath = c.Path; fbIdx = idx; }
                        TraceLine(string.Format("  跳过非鼠标设备: {0} PID={1:X4} idx=0x{2:X2} 类型={3}",
                            dev.ProductName, dev.ReceiverPid, idx, dev.DeviceKind));
                        dev.Dispose();
                        continue;
                    }
                    if (weakPath == null)
                    {
                        weakPath = c.Path; weakPid = c.Pid; weakIdx = idx; weakName = dev.ProductName;
                    }
                    dev.Dispose();
                }
            }

            // 现场只有键盘这类非鼠标设备：回到后备的那一台重新绑上
            if (fbPath != null)
            {
                HidInterface fbc = null;
                foreach (HidInterface c in candidates) if (c.Path == fbPath) fbc = c;
                if (fbc != null)
                {
                    LogiDevice fdev = TryBind(fbc, fbIdx, 800);
                    if (fdev != null && fdev.Confirmed)
                    {
                        message = "";
                        TraceLine(string.Format("绑定（非鼠标后备）: {0} PID={1:X4} idx=0x{2:X2} {3} 电量特性=0x{4:X4}",
                            fdev.ProductName, fdev.ReceiverPid, fdev.DeviceIndex, fdev.Connection, fdev.BatteryFeatureId));
                        return Remember(fdev);
                    }
                    if (fdev != null) fdev.Dispose();
                }
            }

            // 阶段 C：只应答、读不到电量。挂上去至少能显示型号，读数交给上层重试。
            if (weakPath != null)
            {
                HidInterface w = null;
                foreach (HidInterface c in candidates) if (c.Path == weakPath) w = c;
                if (w != null)
                {
                    LogiDevice dev = TryBind(w, weakIdx, 0);
                    if (dev != null)
                    {
                        message = "";
                        TraceLine(string.Format("绑定（无电量校验）: {0} PID={1:X4} idx=0x{2:X2} 型号={3}",
                            dev.ProductName, dev.ReceiverPid, dev.DeviceIndex, weakName));
                        return dev;
                    }
                }
            }

            message = "接口在，但没有设备应答（鼠标休眠 / 正在切换有线无线 / 已关机）。";
            TraceLine("扫描: 无可用绑定");
            return null;
        }

        /// <summary>现场有哪些 HID++ 接口（按 PID 去重排序）。纯 SetupAPI 枚举，不给设备发任何报文，不会唤醒鼠标。</summary>
        public static string CurrentSignature()
        {
            List<string> pids = new List<string>();
            foreach (HidInterface d in HidInterface.Enumerate(0x046D))
            {
                if (d.UsagePage != 0xFF00) continue;
                string s = d.Pid.ToString("X4");
                if (!pids.Contains(s)) pids.Add(s);
            }
            pids.Sort(StringComparer.Ordinal);
            return string.Join(",", pids.ToArray());
        }

        /// <summary>上一次绑定成功的接口路径 / 设备索引，下次扫描先试它。</summary>
        private static string lastGoodPath = null;
        private static byte lastGoodIdx = RECEIVER_INDEX;

        /// <summary>是否记得上次成功的通道（决定能不能走「只探旧通道」的快速路径）。</summary>
        internal static bool HasGoodChannel { get { return lastGoodPath != null; } }

        /// <summary>自检 / 启动恢复用：指定「上次成功的通道」。</summary>
        internal static void RememberChannel(string path, byte idx)
        {
            if (string.IsNullOrEmpty(path)) return;
            lastGoodPath = path;
            lastGoodIdx = idx;
        }

        private static LogiDevice Remember(LogiDevice dev)
        {
            lastGoodPath = dev.LinkPath;
            lastGoodIdx = dev.DeviceIndex;
            quietProbeCount = 0;      // 绑定成功 → 下次再睡过去时日志从第 1 条重新开始记
            return dev;
        }

        private static LogiDevice TryBind(HidInterface iface, byte devIdx, int wakeMs)
        {
            LogiDevice dev = new LogiDevice();
            if (!dev.link.Open(iface.Path, iface.OutLen, iface.InLen))
            {
                dev.link.Close();
                return null;
            }

            byte[] ping = dev.link.Request(devIdx, 0x00, 0x00, new byte[] { 0, 0, 0 }, 380);
            if (ping == null && wakeMs > 0)
            {
                // 休眠中的设备被这条报文唤醒需要 1–2 秒，380ms 直接放弃就会把「睡着了」
                // 误判成「设备不在」。但只有 0xFF 和索引 1 值得这样等，其余通道用短超时。
                ping = dev.link.Request(devIdx, 0x00, 0x00, new byte[] { 0, 0, 0 }, wakeMs);
            }
            if (ping == null) { dev.link.Close(); return null; }

            dev.DeviceIndex = devIdx;
            dev.ReceiverPid = iface.Pid;
            dev.Connection = (devIdx == RECEIVER_INDEX) ? "USB 有线" : "LIGHTSPEED 无线";
            dev.InterfaceSignature = CurrentSignature();

            int bat = dev.GetFeature(0x1004);
            dev.BatteryFeatureId = 0x1004;
            if (bat == 0) { bat = dev.GetFeature(0x1000); dev.BatteryFeatureId = 0x1000; }
            if (bat == 0) { bat = dev.GetFeature(0x1001); dev.BatteryFeatureId = 0x1001; }   // GPW 1 代 / G703 / G903：只有电压
            dev.batteryFeature = bat;

            dev.ProductName = dev.ReadDeviceName();

            // 无线设备的名字常常是通用名（"Wireless Mouse" 之类），精确型号要去接收器的
            // 配对寄存器里读：0xB5/0x20+N-1 给 WPID + 轮询间隔，0xB5/0x40+N-1 给厂商代号（如 "M185"）
            if (devIdx != RECEIVER_INDEX) dev.ReadReceiverIdentity(iface, devIdx);

            BatteryInfo probe = (bat != 0) ? dev.ReadBattery() : null;
            dev.Confirmed = (probe != null && probe.Valid);

            TraceLine(string.Format("  试绑 PID={0:X4} idx=0x{1:X2} 出/入={2}/{3} 型号={4}{5} 电量特性=0x{6:X4} 电量={7}",
                iface.Pid, devIdx, iface.OutLen, iface.InLen, dev.ProductName,
                dev.Wpid.Length > 0 ? " WPID=" + dev.Wpid : "", bat,
                dev.Confirmed ? probe.Percent + "%" : "读不到"));

            // 订阅设备主动上报：电量变化时由鼠标推给我们，不用轮询
            dev.link.Notification += dev.OnLinkNotification;
            dev.link.LinkLost += dev.OnLinkLost;
            return dev;
        }

        /// <summary>
        /// 从接收器读这台设备的身份：WPID（无线 PID）、厂商代号、上报间隔。
        /// 设备自报的 DEVICE_NAME 对很多型号只是通用名（Wireless Mouse），靠这个才能认出具体型号。
        /// </summary>
        private void ReadReceiverIdentity(HidInterface iface, byte devIdx)
        {
            // HID++ 1.0 寄存器请求必须走同 PID 的 7 字节短报文集合，应答回到 20 字节集合
            string shortPath = null;
            foreach (HidInterface h in HidInterface.Enumerate(0x046D))
            {
                if (h.Pid == iface.Pid && h.UsagePage == 0xFF00 && h.OutLen <= 7)
                {
                    shortPath = h.Path;
                    break;
                }
            }
            if (shortPath == null) return;

            byte[] pair = link.ReadRegister1(shortPath, 0xB5, (byte)(0x20 + devIdx - 1), 700);
            if (pair != null && pair.Length >= 12)
            {
                PollingMs = pair[6];
                Wpid = pair[7].ToString("X2") + pair[8].ToString("X2");
                DeviceKind = pair[11] & 0x0F;      // 1=键盘 2=鼠标 3=小键盘 …（Solaar DEVICE_KIND）
            }

            byte[] cn = link.ReadRegister1(shortPath, 0xB5, (byte)(0x40 + devIdx - 1), 700);
            if (cn != null && cn.Length >= 6)
            {
                int len = cn[5];
                if (len > 0 && len <= 13 && 6 + len <= cn.Length)
                {
                    Codename = Encoding.ASCII.GetString(cn, 6, len).Trim();
                    // 设备名是通用名时，把厂商代号拼上 → "Wireless Mouse" + "M185" = "Wireless Mouse M185"
                    if (Codename.Length > 0 &&
                        ProductName.IndexOf(Codename, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        ProductName = ProductName + " " + Codename;
                    }
                }
            }
        }

        public void Dispose() { link.Close(); }

        public int GetFeature(int featureId)
        {
            int idx;
            if (featureCache.TryGetValue(featureId, out idx)) return idx;
            byte[] r = link.Request(DeviceIndex, 0x00, 0x00,
                new byte[] { (byte)(featureId >> 8), (byte)(featureId & 0xFF), 0x00 });
            if (r == null)
            {
                // 没应答 / 被错误应答拒掉：不能缓存成 0，否则一次丢包会把这个特性永久判死
                return 0;
            }
            idx = (r.Length >= 5) ? r[4] : 0;
            featureCache[featureId] = idx;   // 设备明确回答「没有」才缓存 0
            return idx;
        }

        public string ReadDeviceName()
        {
            int f = GetFeature(0x0005);
            if (f == 0) return "(未知设备)";
            byte[] cnt = link.Request(DeviceIndex, (byte)f, 0x00, new byte[] { 0, 0, 0 });
            if (cnt == null) return "(未知设备)";
            int total = cnt[4];
            if (total <= 0 || total > 128) return "(未知设备)";
            StringBuilder sb = new StringBuilder();
            int chunks = (total + 15) / 16;
            for (int c = 0; c < chunks; c++)
            {
                byte[] part = link.Request(DeviceIndex, (byte)f, 0x01, new byte[] { (byte)c, 0, 0 });
                if (part == null) break;
                int take = Math.Min(16, total - c * 16);
                for (int k = 0; k < take; k++) sb.Append((char)part[4 + k]);
            }
            return sb.ToString().Trim();
        }

        /// <summary>发一条请求，失败自动重试一次（无线设备偶尔丢包）。</summary>
        private byte[] Req(byte featureIndex, byte function, byte[] parms)
        {
            byte[] r = link.Request(DeviceIndex, featureIndex, function, parms, 500);
            if (r == null)
            {
                Thread.Sleep(30);
                r = link.Request(DeviceIndex, featureIndex, function, parms, 800);
            }
            return r;
        }

        public BatteryInfo ReadBattery()
        {
            BatteryInfo info = new BatteryInfo();

            // 0x1000 BATTERY_STATUS: params = [电量%, 电量状态位, 充电状态, 外部供电状态]
            //   充电状态 0=放电 1=充电 2=充满 3=故障
            int f = GetFeature(0x1000);
            if (f != 0)
            {
                byte[] r = Req((byte)f, 0x01, new byte[] { 0, 0, 0 });
                if (r != null && r.Length >= 8)
                {
                    info.Valid = true;
                    info.Percent = r[4];
                    int chg = r[6];
                    int ext = r[7];
                    info.Charging = (chg == 1);
                    info.Full = (chg == 2);
                    info.Plugged = (ext != 0) || info.Charging || info.Full;
                    info.Raw = Hex(r);
                    return info;
                }
            }

            // 0x1004 UNIFIED_BATTERY: params = [电量%, 电量状态位, 充电状态, 外部供电状态]
            //   充电状态 0=放电 1=充电 2=慢充 3=充满 4=故障
            f = GetFeature(0x1004);
            if (f != 0)
            {
                byte[] r = Req((byte)f, 0x01, new byte[] { 0, 0, 0 });
                if (r != null && r.Length >= 8)
                {
                    info.Valid = true;
                    info.Percent = r[4];
                    int chg = r[6];
                    int ext = r[7];
                    info.Charging = (chg == 1 || chg == 2);
                    info.Full = (chg == 3);
                    info.Plugged = (ext != 0) || info.Charging || info.Full;
                    info.Raw = Hex(r);
                }
            }

            // 0x1001 BATTERY_VOLTAGE：GPW 1 代 / G703 / G903 / G502 LIGHTSPEED 这类只报电压，不报百分比
            //   params = [电压高, 电压低, 标志位]（mV，大端）
            //   标志位: bit7=外部供电, bit0–2=充电状态(0 充电 / 1 充满 / 2 不充), bit3=快充, bit4=慢充, bit5=电量告急
            if (!info.Valid)
            {
                f = GetFeature(0x1001);
                if (f != 0)
                {
                    byte[] r = Req((byte)f, 0x00, new byte[] { 0, 0, 0 });
                    if (r != null && r.Length >= 7)
                    {
                        int mv = (r[4] << 8) | r[5];
                        int flags = r[6];
                        if (mv >= 2500 && mv <= 5000)
                        {
                            info.Valid = true;
                            info.Percent = EstimatePercentFromVoltage(mv);
                            info.Estimated = true;          // 不是设备给的百分比，是按电压估的
                            info.VoltageMv = mv;
                            bool ext = (flags & 0x80) != 0;
                            int cs = flags & 0x07;
                            info.Charging = ext && cs == 0;
                            info.Full = ext && cs == 1;
                            info.Plugged = ext;
                            info.Raw = Hex(r);
                        }
                    }
                }
            }

            // 设备偶尔会吐出 255 之类的怪值（固件 bug / 半包），
            // 直接拿去写 `255%` 和托盘图标会很难看，这里统一夹到 0–100。
            if (info.Percent < 0) info.Percent = 0;
            if (info.Percent > 100) info.Percent = 100;
            return info;
        }

        /// <summary>
        /// 单节锂聚合物电池的电压 → 电量估算（13 点曲线，段间线性插值，两端夹死）。
        /// 和 Solaar 的 estimate_battery_level_percentage 用的是同一张表。
        /// 只有 0x1001 的设备（GPW 1 代这类）才用得上 —— 它本身不给百分比。
        /// </summary>
        internal static int EstimatePercentFromVoltage(int mv)
        {
            int[] volts = { 4186, 4067, 3989, 3922, 3859, 3811, 3778, 3751, 3717, 3671, 3646, 3579, 3500 };
            int[] pcts  = { 100,   90,   80,   70,   60,   50,   40,   30,   20,   10,    5,    2,    0 };
            if (mv >= volts[0]) return pcts[0];
            if (mv <= volts[volts.Length - 1]) return pcts[pcts.Length - 1];
            for (int i = 0; i + 1 < volts.Length; i++)
            {
                if (mv <= volts[i] && mv >= volts[i + 1])
                {
                    double t = (double)(mv - volts[i + 1]) / (volts[i] - volts[i + 1]);
                    return (int)Math.Round(pcts[i + 1] + t * (pcts[i] - pcts[i + 1]));
                }
            }
            return 0;
        }

        public DpiInfo ReadDpi()
        {
            DpiInfo info = new DpiInfo();
            int f = GetFeature(0x2201);
            bool extended = false;
            if (f == 0) { f = GetFeature(0x2202); extended = true; }
            if (f == 0) return info;
            DpiExtended = extended;

            if (extended)
            {
                ReadDpiExtended((byte)f, info);
                return info;
            }

            byte[] cnt = Req((byte)f, 0x00, new byte[] { 0, 0, 0 });
            int sensors = (cnt != null) ? cnt[4] : 1;
            if (sensors <= 0 || sensors > 4) sensors = 1;
            info.SensorCount = sensors;

            // 该设备在应答里回显 sensor 索引，DPI 落在 params[1..2]；兼容不带回显的固件
            byte[] cur = Req((byte)f, 0x02, new byte[] { 0, 0, 0 });
            if (cur != null)
            {
                int dpi = (cur[5] << 8) | cur[6];
                if (dpi < 100 || dpi > 60000) dpi = (cur[4] << 8) | cur[5];
                if (dpi >= 100 && dpi <= 60000)
                {
                    info.Current = dpi;
                    info.Valid = true;
                }
                info.Raw = Hex(cur);
            }

            byte[] list = Req((byte)f, 0x01, new byte[] { 0, 0, 0 });
            if (list != null)
            {
                List<int> probe = ParseStepList(list, 5);
                if (probe.Count < 2) probe = ParseStepList(list, 4);
                if (probe.Count >= 2) info.Steps = probe;
                else info.Steps = DefaultSteps();
            }
            else
            {
                info.Steps = DefaultSteps();
            }
            return info;
        }

        /// <summary>
        /// 0x2202 EXTENDED_ADJUSTABLE_DPI（PRO X 2 / SUPERLIGHT 2 这类只有 2202 没有 2201 的鼠标）。
        /// 功能和 0x2201 完全不一样，不能照着 2201 的写法调：
        ///   fn0 getSensorCount
        ///   fn1 getSensorCapabilities → [sensor, levelCount, caps]   caps bit0=DPI_Y, bit1=LOD
        ///   fn3 getSensorDpiList       → [sensor, dir, dpis...]       （需要 PROFILE 能力）
        ///   fn5 getSensorDpiParameters → [sensor, dpiX(2), defX(2), dpiY(2), defY(2), lod]
        ///   fn6 setSensorDpiParameters → 长请求 16 字节 [sensor, dpiX(2), dpiY(2), lod, 0...]
        /// </summary>
        private void ReadDpiExtended(byte f, DpiInfo info)
        {
            byte[] cnt = Req(f, 0x00, new byte[] { 0, 0, 0 });
            int sensors = (cnt != null && cnt.Length > 4) ? cnt[4] : 1;
            if (sensors <= 0 || sensors > 4) sensors = 1;
            info.SensorCount = sensors;

            byte[] cap = Req(f, 0x01, new byte[] { 0, 0, 0 });
            ExtendedCaps = (cap != null && cap.Length >= 7) ? cap[6] : 0;

            byte[] p = Req(f, 0x05, new byte[] { 0, 0, 0 });
            if (p != null && p.Length >= 14)
            {
                int dpi = (p[5] << 8) | p[6];                 // params[1..2] = dpi_x
                if (dpi >= 100 && dpi <= 60000)
                {
                    info.Current = dpi;
                    info.Valid = true;
                }
                info.Raw = Hex(p) + "  [extended]";
            }

            // 档位表（fn3）：有些固件只允许在 PROFILE 能力下读，读不到就用通用档位
            byte[] list = Req(f, 0x03, new byte[] { 0x00, 0x00, 0x00 });
            if (list != null) ExtendedProfile = true;   // 仅仅记录一下有没有这个能力
            List<int> probe = (list != null) ? ParseStepList(list, 2) : null;
            info.Steps = (probe != null && probe.Count >= 2) ? probe : DefaultSteps();
        }

        /// <summary>设备返回的档位表不可靠（部分固件返回乱码），退回一组通用档位。</summary>
        private static List<int> DefaultSteps()
        {
            return new List<int> { 400, 800, 1200, 1600, 2400, 3200, 6400, 12800, 16000, 25600, 32000 };
        }

        private static List<int> ParseStepList(byte[] r, int paramOffset)
        {
            List<int> steps = new List<int>();
            int baseIdx = 4 + paramOffset;
            int last = 0;
            for (int k = baseIdx; k + 1 < r.Length && k + 1 < baseIdx + 12; k += 2)
            {
                int v = (r[k] << 8) | r[k + 1];
                if (v == 0xFFFF) break;
                if (v < 100 || v > 32000) break;
                if (v <= last) break;
                steps.Add(v);
                last = v;
            }
            return steps;
        }

        /// <summary>写 DPI 并回读。actual 返回设备真正的值 —— 设备可能把 1600 归到最近的档位。</summary>
        public bool SetDpi(int dpi, out int actual)
        {
            actual = 0;

            int f = GetFeature(0x2201);
            bool extended = false;
            if (f == 0) { f = GetFeature(0x2202); extended = true; }
            if (f == 0)
            {
                // 多半是设备刚睡着：叫一声，等它醒，再重建一次特性索引
                link.Request(DeviceIndex, 0x00, 0x00, new byte[] { 0, 0, 0 }, 500);
                Thread.Sleep(400);
                featureCache.Remove(0x2201);
                featureCache.Remove(0x2202);
                f = GetFeature(0x2201);
                extended = false;
                if (f == 0) { f = GetFeature(0x2202); extended = true; }
            }
            if (f == 0) return false;
            DpiExtended = extended;

            // 写 + 回读，最多试两次 —— 设备刚睡醒时第一包经常丢
            for (int attempt = 0; attempt < 2; attempt++)
            {
                byte[] r = WriteDpiOnce((byte)f, extended, dpi);
                if (r == null)
                {
                    Log.Write(string.Format("写 DPI({0}): 第 {1} 次无应答", extended ? "0x2202" : "0x2201", attempt + 1));
                    Thread.Sleep(300);
                    continue;
                }

                Thread.Sleep(150);
                DpiInfo after = ReadDpi();
                if (!after.Valid) continue;
                actual = after.Current;
                // 允许设备按自己的档位取整，但误差超过 10% 就认为没写进去
                if (Math.Abs(after.Current - dpi) <= Math.Max(50, dpi / 10))
                {
                    Log.Write(string.Format("写 DPI: 目标 {0}，通道 {1}，回读 {2}，成功",
                        dpi, extended ? "0x2202" : "0x2201", actual));
                    return true;
                }
                Log.Write(string.Format("写 DPI: 目标 {0}，通道 {1}，回读 {2}，未生效（第 {3} 次）",
                    dpi, extended ? "0x2202" : "0x2201", actual, attempt + 1));
            }
            return false;
        }

        /// <summary>按设备支持的 DPI 特性发一条写入。返回应答报文，超时/无应答返回 null。</summary>
        private byte[] WriteDpiOnce(byte f, bool extended, int dpi)
        {
            byte[] r;
            if (extended)
            {
                // 0x2202 fn6 setSensorDpiParameters —— 长请求 16 字节：
                //   [sensor, dpiX_hi, dpiX_lo, dpiY_hi, dpiY_lo, lod, 0...]
                // 两个必须遵守的规矩（Solaar #2785 的教训）：
                //   ① 设备不支持 Y 轴独立 DPI 时，dpiY 必须写 0（协议要求），否则整包被拒
                //   ② LOD 必须保留设备当前的合法值；写一个非法 LOD 会让 Pro X Superlight 2
                //      把所有 DPI 设置都拒掉（而且会一直坏着）
                byte[] cap = Req(f, 0x01, new byte[] { 0, 0, 0 });
                int caps = (cap != null && cap.Length >= 7) ? cap[6] : 0;
                bool hasLod = (caps & 0x02) != 0;

                byte lod = 0;
                if (hasLod)
                {
                    byte[] cur = Req(f, 0x05, new byte[] { 0, 0, 0 });
                    if (cur != null && cur.Length >= 14 && cur[13] >= 1 && cur[13] <= 3) lod = cur[13];
                }
                byte[] lp = BuildExtendedSetParams(dpi, caps, lod);

                r = link.Request(DeviceIndex, f, 0x06, lp, 1500);
                if (r == null)
                {
                    Thread.Sleep(300);
                    r = link.Request(DeviceIndex, f, 0x06, lp, 2500);
                }
            }
            else
            {
                byte[] parms = new byte[] { 0x00, (byte)(dpi >> 8), (byte)(dpi & 0xFF) };
                r = link.Request(DeviceIndex, f, 0x03, parms, 1500);
                if (r == null)
                {
                    // 唤醒后的第一包经常丢：再给一次长超时
                    Thread.Sleep(300);
                    r = link.Request(DeviceIndex, f, 0x03, parms, 2500);
                }
            }
            return r;
        }

        public bool SetDpi(int dpi)
        {
            int actual;
            return SetDpi(dpi, out actual);
        }

        /// <summary>
        /// 拼 0x2202 fn6 setSensorDpiParameters 的 16 字节长请求：
        ///   [sensor=0, dpiX_hi, dpiX_lo, dpiY_hi, dpiY_lo, lod, 0 …]
        /// 规则（协议要求，写错整包会被拒）：
        ///   · caps bit0 = DPI_Y：不支持时 dpiY 必须写 0；支持时和 X 相同
        ///   · caps bit1 = LOD：支持时保留当前合法 LOD（1–3），否则写 0
        /// </summary>
        internal static byte[] BuildExtendedSetParams(int dpi, int caps, int lod)
        {
            byte[] lp = new byte[16];
            lp[0] = 0x00;
            lp[1] = (byte)(dpi >> 8);
            lp[2] = (byte)(dpi & 0xFF);
            if ((caps & 0x01) != 0)
            {
                lp[3] = lp[1];
                lp[4] = lp[2];
            }
            if ((caps & 0x02) != 0 && lod >= 1 && lod <= 3) lp[5] = (byte)lod;
            return lp;
        }

        public List<FeatureInfo> ProbeFeatures()
        {
            List<FeatureInfo> found = new List<FeatureInfo>();
            foreach (KeyValuePair<int, string> kv in KnownFeatures)
            {
                int idx = GetFeature(kv.Key);
                if (idx != 0) found.Add(new FeatureInfo(kv.Key, kv.Value, idx));
            }
            return found;
        }

        public string DumpFirmware()
        {
            StringBuilder sb = new StringBuilder();
            int f = GetFeature(0x0003);
            if (f == 0) { sb.AppendLine("固件信息特性不可用。"); return sb.ToString(); }
            byte[] cnt = Req((byte)f, 0x00, new byte[] { 0, 0, 0 });
            if (cnt == null) { sb.AppendLine("固件读取失败。"); return sb.ToString(); }
            int n = cnt[4];
            sb.AppendLine(string.Format("固件实体数量: {0}", n));
            for (int i = 0; i < n && i < 8; i++)
            {
                byte[] r = Req((byte)f, 0x01, new byte[] { (byte)i, 0, 0 });
                if (r == null) { sb.AppendLine(string.Format("  实体 {0}: 无应答", i)); continue; }
                string name = AsciiRun(r, 4);
                sb.AppendLine(string.Format("  实体 {0}: 名称 {1}", i, name.Length > 0 ? name : "(未识别)"));
                sb.AppendLine("           " + Hex(r));
            }
            return sb.ToString();
        }

        private static string AsciiRun(byte[] b, int from)
        {
            StringBuilder best = new StringBuilder();
            StringBuilder cur = new StringBuilder();
            for (int i = from; i < b.Length; i++)
            {
                char c = (char)b[i];
                bool alnum = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '-' || c == '_';
                if (alnum) cur.Append(c);
                else
                {
                    if (cur.Length > best.Length) best = new StringBuilder(cur.ToString());
                    cur.Length = 0;
                }
            }
            if (cur.Length > best.Length) best = new StringBuilder(cur.ToString());
            return best.ToString();
        }

        public static string Hex(byte[] b)
        {
            if (b == null) return "(null)";
            StringBuilder sb = new StringBuilder();
            foreach (byte x in b) sb.Append(x.ToString("X2")).Append(' ');
            return sb.ToString().Trim();
        }
    }

    // ======================= 深色 UI 基件 =======================
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(0x0E, 0x10, 0x15);
        public static readonly Color Card = Color.FromArgb(0x17, 0x1A, 0x21);
        public static readonly Color Border = Color.FromArgb(0x26, 0x2B, 0x36);
        public static readonly Color Text = Color.FromArgb(0xE6, 0xE9, 0xEF);
        public static readonly Color Dim = Color.FromArgb(0x8A, 0x93, 0xA6);
        public static readonly Color Accent = Color.FromArgb(0x4C, 0xC2, 0xFF);
        public static readonly Color Ok = Color.FromArgb(0x38, 0xD3, 0x9F);
        public static readonly Color Warn = Color.FromArgb(0xFF, 0xB0, 0x20);
        public static readonly Color Err = Color.FromArgb(0xFF, 0x6B, 0x6B);
    }

    internal class CardPanel : Panel
    {
        public CardPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(Theme.Border))
            {
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
        }
    }

    internal class FlatButton : Button
    {
        private bool hover;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.FromArgb(0x1F, 0x24, 0x2E);
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9F);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (SolidBrush b = new SolidBrush(hover ? Color.FromArgb(0x2B, 0x33, 0x42) : BackColor))
                g.FillRectangle(b, r);
            using (Pen p = new Pen(hover ? Theme.Accent : Theme.Border))
                g.DrawRectangle(p, r);
            TextRenderer.DrawText(g, Text, Font, r, Enabled ? ForeColor : Theme.Dim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    internal class BatteryBar : Panel
    {
        private int percent;
        private bool charging;

        public BatteryBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = Theme.Card;
        }

        public void Set(int p, bool chg) { percent = p; charging = chg; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Card);
            int h = 14;
            Rectangle track = new Rectangle(0, (Height - h) / 2, Width, h);
            FillRounded(g, track, 7, Color.FromArgb(0x22, 0x27, 0x31));
            int w = (int)((Width - 4) * Math.Max(0, Math.Min(100, percent)) / 100.0);
            if (w > 0)
            {
                Color c = percent <= 15 ? Theme.Err : (percent <= 30 ? Theme.Warn : Theme.Ok);
                if (charging) c = Theme.Accent;
                FillRounded(g, new Rectangle(2, track.Y + 2, w, h - 4), 5, c);
            }
        }

        private static void FillRounded(Graphics g, Rectangle r, int radius, Color c)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = new GraphicsPath())
            {
                int d = radius * 2;
                if (d > r.Width) d = r.Width;
                if (d > r.Height) d = r.Height;
                if (d <= 0) { using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r); return; }
                p.AddArc(r.X, r.Y, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
            }
        }
    }

    // ======================= 托盘图标（把百分比画进图标里） =======================
    // Windows 11 的通知区域只显示图标本身，不显示文字，所以电量必须画成位图：
    // 深色圆角底 + 白色数字 + 底部一条按电量着色的进度。
    internal enum TrayState { Unknown, Battery, Charging, Full, Low }

    internal static class TrayIcon
    {
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon Make(int percent, TrayState state)
        {
            const int S = 32;                 // 32×32，系统缩到 16/24 都清晰
            Bitmap bmp = new Bitmap(S, S, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                g.Clear(Color.Transparent);

                Color accent = ColorFor(percent, state);
                Rectangle box = new Rectangle(1, 2, S - 2, S - 4);

                using (GraphicsPath path = RoundRect(box, 7))
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(240, 18, 21, 27)))
                        g.FillPath(b, path);
                    using (Pen p = new Pen(Color.FromArgb(200, 60, 68, 82), 1.4f))
                        g.DrawPath(p, path);
                }

                // 底部电量条
                int barW = box.Width - 8;
                int fill = (int)Math.Round(barW * Math.Max(0, Math.Min(100, percent)) / 100.0);
                Rectangle barBg = new Rectangle(box.X + 4, box.Bottom - 6, barW, 3);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
                    g.FillRectangle(b, barBg);
                if (fill > 0)
                {
                    using (SolidBrush b = new SolidBrush(accent))
                        g.FillRectangle(b, new Rectangle(barBg.X, barBg.Y, fill, barBg.Height));
                }

                string text = (state == TrayState.Unknown) ? "--" : percent.ToString(CultureInfo.InvariantCulture);
                Rectangle textBox = new Rectangle(box.X, box.Y + 1, box.Width, box.Height - 8);
                // 低电量时数字本身也变红，不用靠颜色条去猜
                Color textColor = (state == TrayState.Low) ? Color.FromArgb(0xFF, 0x6B, 0x6B) : Color.White;
                DrawFitted(g, text, textBox, textColor);
            }

            // GetHicon 出来的句柄必须自己销毁，否则每次刷新都漏一个 GDI 对象
            IntPtr h = bmp.GetHicon();
            Icon icon = (Icon)Icon.FromHandle(h).Clone();
            DestroyIcon(h);
            bmp.Dispose();
            return icon;
        }

        internal static Color ColorFor(int percent, TrayState state)
        {
            if (state == TrayState.Charging || state == TrayState.Full) return Color.FromArgb(0x4C, 0xC2, 0xFF);
            if (state == TrayState.Unknown) return Color.FromArgb(0x8A, 0x93, 0xA6);
            if (percent <= MainForm.LowPercent) return Color.FromArgb(0xFF, 0x6B, 0x6B);   // ≤19% 红
            return Color.FromArgb(0x38, 0xD3, 0x9F);                                        // 其余 绿
        }

        private static void DrawFitted(Graphics g, string text, Rectangle box, Color color)
        {
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                for (int size = 19; size >= 9; size--)
                {
                    using (Font f = new Font("Segoe UI", size, FontStyle.Bold, GraphicsUnit.Pixel))
                    {
                        SizeF m = g.MeasureString(text, f, box.Width, sf);
                        if (m.Width > box.Width - 2) continue;
                        using (SolidBrush b = new SolidBrush(color))
                            g.DrawString(text, f, b, box, sf);
                        return;
                    }
                }
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    // ======================= 电量历史曲线 =======================
    internal class Sparkline : Panel
    {
        private int[] values = new int[0];

        public Sparkline()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
        }

        public void SetValues(int[] v)
        {
            values = v ?? new int[0];
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Card);

            Rectangle area = new Rectangle(2, 4, Width - 42, Height - 10);
            if (area.Width <= 10 || area.Height <= 10) return;

            if (values.Length < 2)
            {
                using (SolidBrush b = new SolidBrush(Theme.Dim))
                using (Font f = new Font("Microsoft YaHei UI", 8.5f))
                    g.DrawString("攒到两次读数后，这里会画出电量走势", f, b, new PointF(2, area.Height / 2f - 8));
                return;
            }

            int min = 100, max = 0;
            foreach (int v in values) { if (v < min) min = v; if (v > max) max = v; }
            if (max - min < 10) max = Math.Min(100, min + 10);   // 小波动别放大成锯齿山
            if (max <= min) max = min + 1;

            float y0 = area.Bottom;
            PointF[] pts = new PointF[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                float x = area.X + area.Width * i / (float)(values.Length - 1);
                float y = area.Bottom - area.Height * (values[i] - min) / (float)(max - min);
                pts[i] = new PointF(x, y);
            }

            PointF[] poly = new PointF[pts.Length + 2];
            Array.Copy(pts, poly, pts.Length);
            poly[pts.Length] = new PointF(pts[pts.Length - 1].X, y0);
            poly[pts.Length + 1] = new PointF(pts[0].X, y0);
            using (SolidBrush fill = new SolidBrush(Color.FromArgb(34, 0x38, 0xD3, 0x9F)))
                g.FillPolygon(fill, poly);
            using (Pen line = new Pen(Color.FromArgb(0x38, 0xD3, 0x9F), 1.6f))
                g.DrawLines(line, pts);

            // 右端标出最高/最低，给点参照
            using (Font f = new Font("Consolas", 8f))
            using (SolidBrush b = new SolidBrush(Theme.Dim))
            {
                g.DrawString(max + "%", f, b, new PointF(area.Right + 4, area.Y - 2));
                g.DrawString(min + "%", f, b, new PointF(area.Right + 4, area.Bottom - 11));
            }
        }
    }

    // ======================= 回报率测量（Raw Input） =======================
    // 不去啃板载 profile 的二进制字段（那是写坏要开 G HUB 救的东西），
    // 改成数「鼠标每秒发多少个原始输入报文」—— 报文间隔是物理事实：
    // 1000 Hz 约 1 ms 一个，125 Hz 约 8 ms 一个。
    internal static class ReportRate
    {
        private static readonly int[] Standards = new int[] { 125, 250, 500, 1000, 2000, 4000, 8000 };

        private static readonly List<double> gaps = new List<double>();
        private static long lastTs;
        private static bool active;
        private static bool registered;
        private static IntPtr target;

        public static bool IsActive { get { return active; } }

        /// <summary>开始测量。测量期间鼠标每动一下都会来一条 WM_INPUT，1 秒上千条，所以只在测量时注册。</summary>
        public static bool Begin(IntPtr hwnd)
        {
            target = hwnd;
            if (!Register(hwnd, Native.RIDEV_INPUTSINK)) return false;
            registered = true;
            lock (gaps) { gaps.Clear(); }
            lastTs = 0;
            active = true;
            return true;
        }

        /// <summary>WndProc 里收到 WM_INPUT 时调用。</summary>
        public static void OnRawInput()
        {
            if (!active) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            lock (gaps)
            {
                if (lastTs != 0)
                {
                    double ms = (now - lastTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    // 只统计连续移动中的间隔：>60ms 是停顿，<0.3ms 是同一次读被拆成两条
                    if (ms > 0.3 && ms < 60) gaps.Add(ms);
                }
                lastTs = now;
            }
        }

        /// <summary>结束测量并给出结论。</summary>
        public static string End(out int samples, out double rawHz)
        {
            active = false;
            if (registered)
            {
                Register(target, Native.RIDEV_REMOVE);
                registered = false;
            }

            List<double> copy;
            lock (gaps) { copy = new List<double>(gaps); }
            samples = copy.Count;
            rawHz = 0;

            if (samples < 20) return "样本太少（" + samples + " 个）：测量时要持续晃动鼠标";

            copy.Sort();
            double median = copy[copy.Count / 2];
            rawHz = 1000.0 / median;
            int snapped = Snap(rawHz);
            return string.Format("回报率 ≈ {0} Hz（{1} 个样本，中位间隔 {2:0.00} ms）", snapped, samples, median);
        }

        private static int Snap(double hz)
        {
            int best = 0;
            double bestDiff = double.MaxValue;
            foreach (int s in Standards)
            {
                double d = Math.Abs(hz - s) / s;
                if (d < bestDiff) { bestDiff = d; best = s; }
            }
            // 偏离标准档位超过 20% 就不硬套，直接报原始值（宁可难看，不要编）
            return bestDiff <= 0.20 ? best : (int)Math.Round(hz);
        }

        private static bool Register(IntPtr hwnd, uint flags)
        {
            try
            {
                Native.RAWINPUTDEVICE[] devs = new Native.RAWINPUTDEVICE[1];
                devs[0].usUsagePage = 0x01;      // Generic Desktop
                devs[0].usUsage = 0x02;          // Mouse
                devs[0].dwFlags = flags;
                // 注销（RIDEV_REMOVE）时 hwndTarget 必须传 NULL，否则 RegisterRawInputDevices
                // 直接返回 false（参数错）——注销失败的话原始输入会一直挂着，
                // 之后鼠标每动一下就有一条 WM_INPUT 打进窗口。
                devs[0].hwndTarget = (flags == Native.RIDEV_REMOVE) ? IntPtr.Zero : hwnd;

                bool ok = Native.RegisterRawInputDevices(devs, 1,
                    (uint)Marshal.SizeOf(typeof(Native.RAWINPUTDEVICE)));
                if (!ok)
                {
                    Log.Write(string.Format("RegisterRawInputDevices 失败 (flags=0x{0:X}, err={1})",
                        flags, Marshal.GetLastWin32Error()));
                }
                else
                {
                    Log.Write(flags == Native.RIDEV_REMOVE ? "回报率: 已注销原始输入" : "回报率: 已注册原始输入");
                }
                return ok;
            }
            catch (Exception ex)
            {
                Log.Write("RegisterRawInputDevices 异常: " + ex.Message);
                return false;
            }
        }
    }

    // ======================= 主窗体 =======================
    internal class MainForm : Form
    {
        private LogiDevice device;
        private int busy = 0;
        private bool hasData = false;
        private BatteryInfo lastBat = null;
        private int lastDpi = 0;
        private DateTime lastOk = DateTime.MinValue;
        private volatile bool pendingRefresh = false;

        /// <summary>接口集指纹：一变就说明插拔了线/接收器，立刻重绑。</summary>
        private string ifaceSignature = "";
        private int retryStep = 0;
        /// <summary>连续读失败次数：鼠标休眠时先保住绑定别乱重扫，连错两次再换。</summary>
        private int missStreak = 0;
        /// <summary>接口集变化 / 链路断开 → 下一轮必须丢弃旧绑定重新扫描。</summary>
        private volatile bool forceRebind = false;
        /// <summary>失败重连阶梯（毫秒）：不再让界面干等 2 分钟。</summary>
        /// <summary>失败重连阶梯（毫秒）：不再让界面干等 2 分钟。
        /// 后段拉长到 60 秒是为了省鼠标电池 —— 设备睡着时每一轮都会给接收器发几百毫秒的
        /// HID++ 报文，太密有可能把鼠标从省电状态里叫醒（那才是真耗电）。
        /// 需要马上恢复时，用户一动鼠标就会被输入检测抓到，最多 2 秒。</summary>
        private static readonly int[] RetryLadder = new int[] { 800, 1500, 2500, 4000, 6000, 8000, 10000, 15000, 30000, 60000 };
        /// <summary>上一次全量扫描失败的时间与当时的拓扑，用于抑制「设备睡着时反复空扫」。</summary>
        private string lastScanFailSig = "";
        private DateTime lastScanFailAt = DateTime.MinValue;

        /// <summary>鼠标主动上报电量变化（运行在 HID 读取线程，禁止碰界面）。</summary>
        private void OnBatteryChanged()
        {
            RefreshData(false);
        }

        /// <summary>链路断了（拔线/切换有线无线），立刻重新扫描。</summary>
        private void OnLinkLost()
        {
            Log.Write("链路断开（句柄失效），触发立即重扫");
            retryStep = 0;
            missStreak = 0;
            forceRebind = true;
            RefreshData(true);
        }

        private Label lblDevice;
        private Label lblStatus;
        private Label lblBattery;
        private Label lblBatteryState;
        private BatteryBar batteryBar;
        private Label lblDpi;
        private ComboBox cboDpi;
        private FlatButton btnApplyDpi;
        private FlatButton btnRefresh;
        private FlatButton btnExport;
        private FlatButton btnRate;
        private Label lblDpiTip;
        private readonly System.Windows.Forms.Timer rateTimer = new System.Windows.Forms.Timer();
        private string lastRateText = "";
        private TextBox txtDiag;
        private FlatButton btnDiag;
        private Label lblFoot;
        private bool diagExpanded;

        // ---- 电量历史 ----
        private Sparkline spark;
        private Label lblEstimate;
        private readonly List<KeyValuePair<DateTime, int>> history = new List<KeyValuePair<DateTime, int>>();
        private DateTime lastSampleAt = DateTime.MinValue;
        private string lastEstimateText = "";
        private const int HistoryMinutes = 120;      // 曲线覆盖最近 2 小时

        // ---- 会话统计（排查用）----
        private int statRefresh, statOk, statRebind;
        private string lastFailReason = "";
        private string ghubState = "";
        private int lastIfaceCount = -1;
        private int scanAttempts = 0;
        private string lastBindSig = "";

        // ---- 自定义 DPI 预设（存在 LogiLite.ini，重启后还在）----
        private readonly List<int> customDpis = new List<int>();

        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();       // 兜底刷新
        private readonly System.Windows.Forms.Timer watchTimer = new System.Windows.Forms.Timer();  // 接口集看门狗
        private readonly System.Windows.Forms.Timer retryTimer = new System.Windows.Forms.Timer();  // 失败重连

        // ---- 托盘常驻 ----
        private NotifyIcon tray;
        private ToolStripMenuItem miAutoStart;
        private int trayKey = int.MinValue;
        private bool allowExit;
        private string lastName = "";
        private string boundName = "";
        private string lastStatus = "";
        private int trayPercent = -1;
        private int lastSavedPercent = -1;
        private DateTime lastWakeNudge = DateTime.MinValue;
        private DateTime lastShowAt = DateTime.MinValue;
        private bool lastReadOk;
        private readonly bool startHidden;

        public MainForm()
        {
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "LogiLite — 罗技鼠标轻量配置";
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = new Font("Microsoft YaHei UI", 9F);
            ClientSize = new Size(560, 660);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            // 由「开机自动启动」拉起时带 -tray：直接进托盘，别在每次开机时弹一个窗口出来。
            // 注意这里只设 WindowState，绝不去动 ShowInTaskbar —— 改它会强制重建窗口句柄，
            // 句柄一重建，后面 Show() 就可能表现出「唤不出窗口」的怪状态（隐藏的窗口本来也不占任务栏）。
            startHidden = Array.IndexOf(Environment.GetCommandLineArgs(), "-tray") >= 0;
            if (startHidden) WindowState = FormWindowState.Minimized;

            BuildUi();
            BuildTray();
            LoadCustomDpi();
            FillDpiChoices(new List<string>());   // 先把用户自己的预设填进去，不等设备应答
            RestoreLastBattery();                 // 设备睡着时启动，也先显示上次的读数
            RestoreRateText();                    // 上次测过的回报率也显示出来
            timer.Interval = 120000;   // 兜底：2 分钟一次；若这轮读不到就顺带强制重绑，任何漏掉的拓扑变化都能自愈
            // 注意：这里**不能**每 2 分钟就 forceRebind。鼠标睡着时强制重绑会丢掉监听，
            // 然后一轮全量扫描 12 秒还必然失败 —— 之前的日志里就是这么空转了 2 小时 40 分。
            timer.Tick += delegate { RefreshData(false); };

            // 每 3 秒比对一次 HID 接口集（纯枚举路径，不开句柄，几毫秒）。插上充电线、
            // 拔线、接收器上电都会改变指纹 —— 这是切换有线/无线最可靠的信号来源。
            // 原来 2 秒一次，实测空闲 I/O 有 5.3 次/秒，放宽到 3 秒对插拔手感没影响。
            watchTimer.Interval = 3000;
            watchTimer.Tick += delegate { CheckInterfaceChange(); };

            retryTimer.Tick += delegate { retryTimer.Stop(); RefreshData(false); };
        }

        /// <summary>接口集变了：丢弃旧绑定，立刻按新模式重绑。</summary>
        private void CheckInterfaceChange()
        {
            string sig = HidScan.Signature(0x046D);
            if (sig.Length > 0)
            {
                if (ifaceSignature.Length == 0) ifaceSignature = sig;
                else if (sig != ifaceSignature)
                {
                    ifaceSignature = sig;
                    Log.Write("HID 接口集变化 → 立即重新绑定");
                    retryStep = 0;
                    missStreak = 0;
                    forceRebind = true;
                    retryTimer.Stop();
                    RefreshData(true);
                    return;
                }
            }

            // 上一轮是不是真的没读到电量。输入检测只在这种情况下发力 ——
            // 否则「数据超过 8 秒没更新」几乎永远成立，用户一动手就每 10 秒刷一次，纯属浪费。
            if (!lastReadOk && IdleMs() < 1200 && (DateTime.Now - lastWakeNudge).TotalSeconds >= 3)
            {
                lastWakeNudge = DateTime.Now;
                Log.Write("上一轮没读到电量，检测到用户输入 → 立即重试一次");
                retryTimer.Stop();
                RefreshData(false);
            }
        }

        /// <summary>按阶梯安排一次重连，成功即复位。</summary>
        private void ScheduleRetry()
        {
            int ms = RetryLadder[Math.Min(retryStep, RetryLadder.Length - 1)];
            retryStep++;
            // 没有「上次通道」可探时，每轮只能做 12 秒全量扫描，那就把间隔拉长，
            // 别 15 秒就烧 12 秒。反正用户一动手，输入检测会立刻触发刷新。
            if (!LogiDevice.HasGoodChannel) ms = Math.Min(60000, ms * 2);
            retryTimer.Stop();
            retryTimer.Interval = ms;
            retryTimer.Start();
        }

        private void ResetRetry()
        {
            retryStep = 0;
            retryTimer.Stop();
        }

        // ======================= 托盘常驻 =======================

        private void BuildTray()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.BackColor = Color.FromArgb(0x17, 0x1A, 0x21);
            menu.ForeColor = Theme.Text;
            menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());

            ToolStripMenuItem miOpen = new ToolStripMenuItem("打开主窗口");
            miOpen.Font = new Font(menu.Font, FontStyle.Bold);
            miOpen.Click += delegate { ShowFromTray(); };
            menu.Items.Add(miOpen);

            ToolStripMenuItem miRefresh = new ToolStripMenuItem("立即刷新");
            miRefresh.Click += delegate { RefreshData(true); };
            menu.Items.Add(miRefresh);

            ToolStripMenuItem miReport = new ToolStripMenuItem("导出诊断报告");
            miReport.Click += delegate { ExportReport(); };
            menu.Items.Add(miReport);

            menu.Items.Add(new ToolStripSeparator());

            miAutoStart = new ToolStripMenuItem("开机自动启动");
            miAutoStart.Click += delegate { ToggleAutoStart(); };
            menu.Items.Add(miAutoStart);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出 LogiLite");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miExit);

            tray = new NotifyIcon();
            tray.ContextMenuStrip = menu;
            tray.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowFromTray();
            };
            tray.DoubleClick += delegate { ShowFromTray(); };

            UpdateAutoStartChecked();
            SetTray("LogiLite：正在连接设备…", 0, TrayState.Unknown);
            tray.Visible = true;      // 先有图标再显示，避免出现「空图标」一闪
            RepairAutoStart();
        }

        /// <summary>exe 被挪过位置后，启动文件夹里的快捷方式会指向旧的死路径 —— 启动时悄悄修正。</summary>
        private void RepairAutoStart()
        {
            try
            {
                string lnk = StartupShortcut();
                if (!File.Exists(lnk)) return;
                string target = ReadShortcutTarget(lnk);
                if (string.IsNullOrEmpty(target)) return;
                if (string.Equals(target.Trim('"'), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) return;
                CreateShortcut(lnk, Application.ExecutablePath);
                Log.Write("开机自启指向旧路径，已修正: " + target + " → " + Application.ExecutablePath);
            }
            catch (Exception ex) { Log.Write("检查开机自启失败: " + ex.Message); }
        }

        private static string ReadShortcutTarget(string lnkPath)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return null;
            object shell = Activator.CreateInstance(shellType);
            object lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { lnkPath });
            return lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null) as string;
        }

        /// <summary>托盘图标 + 提示。只在数值/状态变化时重画，避免每次刷新都重建 GDI 对象。</summary>
        private void SetTray(string tip, int percent, TrayState state)
        {
            if (tray == null) return;
            if (tip != null && tip.Length > 63) tip = tip.Substring(0, 63);   // NotifyIcon.Text 上限
            int key = percent * 10 + (int)state;
            if (key == trayKey)
            {
                try { tray.Text = tip; } catch { }
                return;
            }
            trayKey = key;

            Icon old = tray.Icon;
            try
            {
                tray.Icon = TrayIcon.Make(percent, state);
                tray.Text = tip;
            }
            catch { }
            if (old != null) old.Dispose();
        }

        /// <summary>资源管理器重启后托盘区会被清空，必须重新 Shell_NotifyIcon，否则图标永久消失。</summary>
        private void RestoreTray()
        {
            if (tray == null) return;
            try
            {
                tray.Visible = false;
                tray.Visible = true;
                trayKey = int.MinValue;                       // 强制重画一次
                UpdateTrayFor(lastBat, lastName, lastStatus);
            }
            catch (Exception ex) { Log.Write("恢复托盘图标失败: " + ex.Message); }
        }

        /// <summary>根据本轮读数更新托盘。读不到时保留上次的百分比，但图标转灰。</summary>
        private void UpdateTrayFor(BatteryInfo bat, string name, string status)
        {
            if (tray == null) return;
            string who = string.IsNullOrEmpty(name) || name == "未连接" ? "LogiLite" : trim(name, 22);
            if (device != null && !device.HasBattery)
            {
                SetTray(who + " · 此设备不报告电量", 0, TrayState.Unknown);
                return;
            }

            if (bat != null && bat.Valid)
            {
                TrayState st;
                string stateText;
                if (bat.Charging) { st = TrayState.Charging; stateText = "充电中"; }
                else if (bat.Full) { st = TrayState.Full; stateText = "已充满"; }
                else if (bat.Percent <= LowPercent) { st = TrayState.Low; stateText = "电量偏低"; }
                else { st = TrayState.Battery; stateText = "电池供电"; }

                lastName = who;
                lastStatus = status ?? "";

                // 托盘的百分比变了就记一行，出问题时能对上是「没更新」还是「设备就报这个值」
                if (bat.Percent != trayPercent)
                {
                    Log.Write(trayPercent < 0
                        ? string.Format("托盘电量: {0}%（{1}）", bat.Percent, stateText)
                        : string.Format("托盘电量: {0}% → {1}%（{2}）", trayPercent, bat.Percent, stateText));
                    trayPercent = bat.Percent;
                }

                string mode = "";
                if (!string.IsNullOrEmpty(status))
                {
                    int cut = status.IndexOf(" · ");
                    mode = " · " + (cut > 0 ? status.Substring(0, cut) : status);
                }
                if (lastDpi > 0) mode += " · " + lastDpi.ToString(CultureInfo.InvariantCulture) + " DPI";
                // 只用视觉提示：≤19% 数字和电量条变红，不弹任何通知
                string pctText = (bat.Estimated ? "≈" : "") + bat.Percent + "%";
                SetTray(who + "  " + pctText + "  " + stateText
                    + (bat.Estimated ? "（按 " + bat.VoltageMv + " mV 估算）" : "") + mode, bat.Percent, st);
            }
            else if (lastIfaceCount == 0)
            {
                // 接收器都不在，说清是「没插」而不是「休眠」，别让人对着灰图标猜
                SetTray("LogiLite：没检测到接收器（插好接收器或用数据线连鼠标）", 0, TrayState.Unknown);
            }
            else if (lastBat != null)
            {
                // 休眠/切换中：数字保留上一次的，图标转灰，鼠标悬停能看到说明
                string who2 = string.IsNullOrEmpty(lastName) ? who : lastName;
                SetTray(who2 + "  最后 " + lastBat.Percent + "%（暂未读到，自动重试中）", lastBat.Percent, TrayState.Unknown);
            }
            else
            {
                SetTray("LogiLite：未找到设备（自动重试中）", 0, TrayState.Unknown);
            }
        }

        private static string trim(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        /// <summary>低电量阈值：到这个值（含）以下，托盘数字变红。只做视觉提示，不弹任何通知。
        /// 默认 19，可用 LogiLite.ini 的 battery.low 改（5–50）。</summary>
        internal static int LowPercent = 19;

        // ---- 电量历史曲线 ----
        /// <summary>记录一次读数。充电时清空历史 —— 充放电混在一条曲线上，估算一定是错的。</summary>
        private void RecordBattery(BatteryInfo bat)
        {
            if (bat == null || !bat.Valid) return;

            if (bat.Charging || bat.Full)
            {
                if (history.Count > 0)
                {
                    history.Clear();
                    spark.SetValues(new int[0]);
                }
                SetEstimateText(bat.Full ? "已充满" : "充电中，不估算续航");
                return;
            }

            DateTime now = DateTime.Now;
            if ((now - lastSampleAt).TotalSeconds >= 30)
            {
                lastSampleAt = now;
                history.Add(new KeyValuePair<DateTime, int>(now, bat.Percent));
                DateTime cutoff = now.AddMinutes(-HistoryMinutes);
                history.RemoveAll(delegate(KeyValuePair<DateTime, int> kv) { return kv.Key < cutoff; });
                if (history.Count > 400) history.RemoveRange(0, history.Count - 400);

                int[] vals = new int[history.Count];
                for (int i = 0; i < history.Count; i++) vals[i] = history[i].Value;
                spark.SetValues(vals);
            }

            SetEstimateText(EstimateText(bat));
        }

        /// <summary>设置续航估算文字。日志只在「信息类别」变化时写 —— 文案里带着「最近 N 分钟」，
        /// 逐字比较的话每分钟都会记一行，纯噪音（实测 30 分钟刷了 30 多条）。</summary>
        private void SetEstimateText(string text)
        {
            lblEstimate.Text = text;
            string cat = EstimateCategory(text);
            if (cat == lastEstimateText) return;
            lastEstimateText = cat;
            Log.Write("续航状态: " + text);
        }

        private static string EstimateCategory(string text)
        {
            if (text.StartsWith("充电中")) return "charging";
            if (text.StartsWith("已充满")) return "full";
            if (text.StartsWith("按最近")) return "estimate";
            if (text.StartsWith("攒到")) return "warmup";
            if (text.StartsWith("已记录")) return "sampling";
            return "steady";
        }

        /// <summary>用最近这段放电斜率估算续航。数据不够就直说，不编数字。</summary>
        private string EstimateText(BatteryInfo bat)
        {
            if (history.Count < 4) return "攒到几次读数后给出续航估算";

            KeyValuePair<DateTime, int> first = history[0];
            KeyValuePair<DateTime, int> last = history[history.Count - 1];
            double minutes = (last.Key - first.Key).TotalMinutes;
            int drop = first.Value - last.Value;

            if (minutes < 8) return "已记录 " + history.Count + " 次读数";
            if (drop < 2) return "最近 " + (int)minutes + " 分钟电量没明显变化";

            double hours = last.Value / (drop / (minutes / 60.0));
            if (hours > 99) hours = 99;
            return string.Format("按最近 {0} 分钟耗电估算：还剩约 {1:0.#} 小时", (int)minutes, hours);
        }

        /// <summary>G HUB 在跑的话会和我们抢 HID++ 应答，也会把改好的 DPI 改回去 —— 只提示，不弹窗。</summary>
        private static string GhubState()
        {
            string[] names = new string[] { "lghub", "lghub_agent", "lghub_system_tray" };
            foreach (string n in names)
            {
                try
                {
                    if (System.Diagnostics.Process.GetProcessesByName(n).Length > 0) return "G HUB 在运行";
                }
                catch { }
            }
            return "";
        }

        internal void ShowFromTray()
        {
            // 托盘图标双击时 WinForms 会依次发 MouseUp、MouseUp、DoubleClick —— 三次全进这里。
            // 加个 300ms 防抖，只处理第一次，省掉两次多余的刷新和一堆日志。
            if ((DateTime.Now - lastShowAt).TotalMilliseconds < 300) return;
            lastShowAt = DateTime.Now;

            try
            {
                Log.Write("显示主窗口: 之前 Visible=" + Visible + " 状态=" + WindowState + " 位置=" + Location);

                // 顺序很重要：先 Show，再强制 Normal。
                // 反过来（先 Normal 再 Show）在某些状态下会被 Show 重新按最小化显示，窗口就「唤不出来」。
                if (!Visible) Show();
                if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;

                // 换过显示器 / 分辨率变过之后，窗口可能停在屏幕外 —— 那就拉回当前屏幕中央
                Screen sc = Screen.FromPoint(Cursor.Position);
                Rectangle wa = sc.WorkingArea;
                if (!wa.IntersectsWith(Bounds) || Bounds.Width < 200 || Bounds.Height < 200)
                {
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
                    Log.Write("主窗口原本不在可见区域内，已重新居中到 " + Location);
                }

                Activate();
                BringToFront();
                RefreshData(false);

                Log.Write("显示主窗口: 之后 Visible=" + Visible + " 状态=" + WindowState + " 位置=" + Location);
            }
            catch (Exception ex)
            {
                Log.Write("显示主窗口失败: " + ex);
            }
        }

        private void HideToTray()
        {
            // 只是隐藏，不弹任何气泡提示：程序靠托盘图标本身表达状态
            Hide();
        }

        private void ExitApp()
        {
            allowExit = true;
            Close();
        }

        /// <summary>收到第二个实例的 -quit 信号（安装/卸载前要求程序退出）。</summary>
        internal void RequestExit()
        {
            Log.Write("收到 -quit 信号，正常退出");
            ExitApp();
        }

        /// <summary>收到 -report 信号：把当前内部状态写成报告文件（排查用，不弹窗）。</summary>
        internal void RequestReport()
        {
            string file = ExportReport(true);
            Log.Write("收到 -report 信号，已导出: " + (file ?? "(失败)"));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState == FormWindowState.Minimized) HideToTray();
        }

        private const int WM_POWERBROADCAST = 0x0218;
        private const int PBT_APMRESUMESUSPEND = 0x0007;
        private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
        private static readonly int WM_TASKBARCREATED = Native.RegisterWindowMessage("TaskbarCreated");

        protected override void WndProc(ref Message m)
        {
            // 测量回报率期间，鼠标每动一下都会来一条 WM_INPUT（1 秒上千条）
            if (m.Msg == Native.WM_INPUT)
            {
                ReportRate.OnRawInput();
            }
            // 资源管理器重启（Win11 更新、explorer 崩溃）会把托盘区清空，
            // 不重新 Shell_NotifyIcon 的话图标就永久消失了 —— 常驻程序的必修项。
            else if (WM_TASKBARCREATED != 0 && m.Msg == WM_TASKBARCREATED)
            {
                Log.Write("任务栏重建（资源管理器重启）→ 重新挂上托盘图标");
                RestoreTray();
            }
            else if (m.Msg == WM_POWERBROADCAST)
            {
                int ev = m.WParam.ToInt32();
                if (ev == PBT_APMRESUMEAUTOMATIC || ev == PBT_APMRESUMESUSPEND)
                {
                    // 睡眠/休眠回来，原来的 HID 句柄多半已经废了，直接重来一遍
                    Log.Write("系统从睡眠恢复 → 丢弃旧句柄重新绑定");
                    retryStep = 0;
                    missStreak = 0;
                    forceRebind = true;
                    RefreshData(true);
                }
            }
            base.WndProc(ref m);
        }

        // ---- 开机自启（只在启动文件夹放一个快捷方式，不写注册表）----
        private static string StartupShortcut()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "LogiLite.lnk");
        }

        private void UpdateAutoStartChecked()
        {
            if (miAutoStart == null) return;
            bool on = false;
            try { on = File.Exists(StartupShortcut()); } catch { }
            miAutoStart.Checked = on;
            // 深色工具栏渲染器画的系统勾有时看不清，文字上再标一个显式的勾
            miAutoStart.Text = on ? "开机自动启动    ✓" : "开机自动启动";
        }

        private void ToggleAutoStart()
        {
            try
            {
                string lnk = StartupShortcut();
                if (File.Exists(lnk))
                {
                    File.Delete(lnk);
                    Log.Write("已取消开机自启");
                }
                else
                {
                    CreateShortcut(lnk, Application.ExecutablePath);
                    Log.Write("已设置开机自启: " + lnk);
                }
                UpdateAutoStartChecked();
            }
            catch (Exception ex)
            {
                MessageBox.Show("设置开机自启失败：" + ex.Message, "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static void CreateShortcut(string lnkPath, string target)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new InvalidOperationException("系统缺少 WScript.Shell，无法创建快捷方式");
            object shell = Activator.CreateInstance(shellType);
            object lnk = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                new object[] { lnkPath });
            Type lt = lnk.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
            lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { "-tray" });   // 开机直接进托盘
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk,
                new object[] { Path.GetDirectoryName(target) });
            lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { "LogiLite 托盘电量" });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }

        /// <summary>右键菜单的深色配色（默认渲染器在深色底上字会发灰）。</summary>
        private class DarkMenuColors : ProfessionalColorTable
        {
            public override Color MenuItemSelected { get { return Color.FromArgb(0x2B, 0x33, 0x42); } }
            public override Color MenuItemBorder { get { return Theme.Accent; } }
            public override Color MenuBorder { get { return Theme.Border; } }
            public override Color ToolStripDropDownBackground { get { return Color.FromArgb(0x17, 0x1A, 0x21); } }
            public override Color ImageMarginGradientBegin { get { return Color.FromArgb(0x17, 0x1A, 0x21); } }
            public override Color ImageMarginGradientMiddle { get { return Color.FromArgb(0x17, 0x1A, 0x21); } }
            public override Color ImageMarginGradientEnd { get { return Color.FromArgb(0x17, 0x1A, 0x21); } }
            public override Color SeparatorDark { get { return Theme.Border; } }
            public override Color SeparatorLight { get { return Theme.Border; } }
            public override Color CheckBackground { get { return Color.FromArgb(0x2B, 0x33, 0x42); } }
            public override Color CheckSelectedBackground { get { return Color.FromArgb(0x2B, 0x33, 0x42); } }
            public override Color CheckPressedBackground { get { return Color.FromArgb(0x2B, 0x33, 0x42); } }
        }

        private void BuildUi()
        {
            lblDevice = new Label();
            lblDevice.Text = "正在连接设备…";
            lblDevice.Font = new Font("Microsoft YaHei UI", 14F, FontStyle.Bold);
            lblDevice.ForeColor = Theme.Text;
            lblDevice.AutoSize = false;
            lblDevice.Location = new Point(20, 16);
            lblDevice.Size = new Size(520, 30);
            Controls.Add(lblDevice);

            lblStatus = new Label();
            lblStatus.Text = "";
            lblStatus.ForeColor = Theme.Dim;
            lblStatus.AutoSize = false;
            lblStatus.Location = new Point(20, 46);
            lblStatus.Size = new Size(520, 20);
            Controls.Add(lblStatus);

            // ---- 电量卡片 ----
            CardPanel cardBat = new CardPanel();
            cardBat.Location = new Point(20, 78);
            cardBat.Size = new Size(520, 96);
            Controls.Add(cardBat);

            Label t1 = new Label();
            t1.Text = "电量";
            t1.ForeColor = Theme.Dim;
            t1.Location = new Point(16, 10);
            t1.AutoSize = true;
            cardBat.Controls.Add(t1);

            lblBattery = new Label();
            lblBattery.Text = "--";
            lblBattery.ForeColor = Theme.Ok;
            lblBattery.Font = new Font("Microsoft YaHei UI", 26F, FontStyle.Bold);
            lblBattery.AutoSize = false;
            lblBattery.Location = new Point(14, 26);
            lblBattery.Size = new Size(160, 46);
            cardBat.Controls.Add(lblBattery);

            lblBatteryState = new Label();
            lblBatteryState.Text = "";
            lblBatteryState.ForeColor = Theme.Dim;
            lblBatteryState.AutoSize = false;
            lblBatteryState.Location = new Point(180, 40);
            lblBatteryState.Size = new Size(320, 20);
            cardBat.Controls.Add(lblBatteryState);

            batteryBar = new BatteryBar();
            batteryBar.Location = new Point(16, 74);
            batteryBar.Size = new Size(488, 14);
            cardBat.Controls.Add(batteryBar);

            // ---- DPI 卡片 ----
            CardPanel cardDpi = new CardPanel();
            cardDpi.Location = new Point(20, 186);
            cardDpi.Size = new Size(520, 96);
            Controls.Add(cardDpi);

            Label t2 = new Label();
            t2.Text = "DPI";
            t2.ForeColor = Theme.Dim;
            t2.Location = new Point(16, 10);
            t2.AutoSize = true;
            cardDpi.Controls.Add(t2);

            lblDpi = new Label();
            lblDpi.Text = "--";
            lblDpi.ForeColor = Theme.Text;
            lblDpi.Font = new Font("Microsoft YaHei UI", 18F, FontStyle.Bold);
            lblDpi.AutoSize = false;
            lblDpi.Location = new Point(14, 26);
            lblDpi.Size = new Size(170, 34);
            cardDpi.Controls.Add(lblDpi);

            cboDpi = new ComboBox();
            cboDpi.DropDownStyle = ComboBoxStyle.DropDown;
            cboDpi.FlatStyle = FlatStyle.Flat;
            cboDpi.BackColor = Color.FromArgb(0x1F, 0x24, 0x2E);
            cboDpi.ForeColor = Theme.Text;
            cboDpi.Font = new Font("Microsoft YaHei UI", 10F);
            cboDpi.Location = new Point(196, 32);
            cboDpi.Size = new Size(150, 26);
            cardDpi.Controls.Add(cboDpi);

            btnApplyDpi = new FlatButton();
            btnApplyDpi.Text = "应用";
            btnApplyDpi.Location = new Point(356, 30);
            btnApplyDpi.Size = new Size(76, 30);
            btnApplyDpi.Click += delegate { ApplyDpi(); };
            cardDpi.Controls.Add(btnApplyDpi);

            lblDpiTip = new Label();
            lblDpiTip.Text = "写入即时生效，无需 G HUB。修改前请先退出 G HUB，避免它把设置改回去。";
            lblDpiTip.ForeColor = Theme.Dim;
            lblDpiTip.AutoSize = false;
            lblDpiTip.Location = new Point(16, 68);
            lblDpiTip.Size = new Size(488, 20);
            cardDpi.Controls.Add(lblDpiTip);

            // ---- 电量历史卡片 ----
            CardPanel cardHist = new CardPanel();
            cardHist.Location = new Point(20, 294);
            cardHist.Size = new Size(520, 96);
            Controls.Add(cardHist);

            Label t3 = new Label();
            t3.Text = "电量历史";
            t3.ForeColor = Theme.Dim;
            t3.Location = new Point(16, 8);
            t3.AutoSize = true;
            cardHist.Controls.Add(t3);

            lblEstimate = new Label();
            lblEstimate.Text = "攒到几次读数后给出续航估算";
            lblEstimate.ForeColor = Theme.Dim;
            lblEstimate.AutoSize = false;
            lblEstimate.TextAlign = ContentAlignment.MiddleRight;
            lblEstimate.Location = new Point(96, 6);
            lblEstimate.Size = new Size(408, 18);
            cardHist.Controls.Add(lblEstimate);

            spark = new Sparkline();
            spark.Location = new Point(16, 28);
            spark.Size = new Size(488, 58);
            cardHist.Controls.Add(spark);

            // ---- 诊断区（默认折叠）----
            txtDiag = new TextBox();
            txtDiag.Multiline = true;
            txtDiag.ReadOnly = true;
            txtDiag.ScrollBars = ScrollBars.Vertical;
            txtDiag.BackColor = Color.FromArgb(0x0A, 0x0C, 0x10);
            txtDiag.ForeColor = Color.FromArgb(0xB8, 0xC2, 0xD4);
            txtDiag.BorderStyle = BorderStyle.FixedSingle;
            txtDiag.Font = new Font("Consolas", 9F);
            txtDiag.Location = new Point(20, 402);
            txtDiag.Size = new Size(520, 262);
            Controls.Add(txtDiag);

            btnRefresh = new FlatButton();
            btnRefresh.Text = "刷新";
            btnRefresh.Location = new Point(20, 676);
            btnRefresh.Size = new Size(96, 34);
            btnRefresh.Click += delegate { RefreshData(true); };
            Controls.Add(btnRefresh);

            btnDiag = new FlatButton();
            btnDiag.Text = "▸ 设备诊断";
            btnDiag.Location = new Point(126, 676);
            btnDiag.Size = new Size(110, 34);
            btnDiag.Click += delegate
            {
                SetDiagExpanded(!diagExpanded);
                if (diagExpanded) RefreshData(true);
            };
            Controls.Add(btnDiag);

            btnExport = new FlatButton();
            btnExport.Text = "导出诊断报告";
            btnExport.Location = new Point(246, 676);
            btnExport.Size = new Size(140, 34);
            btnExport.Click += delegate { ExportReport(); };
            Controls.Add(btnExport);

            btnRate = new FlatButton();
            btnRate.Text = "测回报率";
            btnRate.Location = new Point(396, 676);
            btnRate.Size = new Size(96, 34);
            btnRate.Click += delegate { StartRateMeasure(); };
            Controls.Add(btnRate);

            rateTimer.Interval = 1600;
            rateTimer.Tick += delegate { FinishRateMeasure(); };

            lblFoot = new Label();
            lblFoot.Text = "LogiLite v1.30 · 托盘常驻";
            lblFoot.ForeColor = Color.FromArgb(0x5C, 0x64, 0x75);
            lblFoot.AutoSize = false;
            lblFoot.Location = new Point(20, 714);
            lblFoot.Size = new Size(520, 20);
            lblFoot.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(lblFoot);

            SetDiagExpanded(false);
        }

        /// <summary>折叠/展开诊断区，同时收缩窗口高度。</summary>
        private void SetDiagExpanded(bool expand)
        {
            diagExpanded = expand;
            txtDiag.Visible = expand;
            btnDiag.Text = expand ? "▾ 设备诊断" : "▸ 设备诊断";

            // 电量历史卡片固定在 294..390；折叠时按钮紧随其后，展开时让位给诊断框
            int btnY = expand ? 676 : 402;
            int footY = expand ? 714 : 440;
            int h = expand ? 742 : 468;

            btnRefresh.Location = new Point(20, btnY);
            btnDiag.Location = new Point(126, btnY);
            btnExport.Location = new Point(246, btnY);
            btnRate.Location = new Point(396, btnY);
            lblFoot.Location = new Point(20, footY);

            SuspendLayout();
            ClientSize = new Size(560, h);
            ResumeLayout(true);
        }

        /// <summary>布局自检用（诊断探针调用），不对外暴露成功能。</summary>
        internal void ToggleDiagForTest(bool expand)
        {
            SetDiagExpanded(expand);
        }

        /// <summary>自检用：当前 DPI 下拉里有哪些值。</summary>
        internal string DpiChoicesForTest()
        {
            List<string> items = new List<string>();
            foreach (object o in cboDpi.Items) items.Add(o.ToString());
            return string.Join(",", items.ToArray());
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ifaceSignature = HidScan.Signature(0x046D);
            RefreshData(true);
            timer.Start();
            watchTimer.Start();
            if (startHidden)
            {
                HideToTray();
                // 开机自启时资源管理器可能还没准备好托盘区，再挂一次图标（没有副作用，
                // 但如果第一次真没挂上，这一步就是保证「托盘里一定有它」的关键）
                RestoreTray();
                Log.Write("以 -tray 启动：已进托盘（tray=" + (tray != null) + "）");
            }
        }

        /// <summary>距上一次用户输入（鼠标或键盘）过了多久，毫秒。</summary>
        private static uint IdleMs()
        {
            try
            {
                Native.LASTINPUTINFO li = new Native.LASTINPUTINFO();
                li.cbSize = (uint)Marshal.SizeOf(typeof(Native.LASTINPUTINFO));
                if (!Native.GetLastInputInfo(ref li)) return uint.MaxValue;
                return (uint)(Environment.TickCount - (int)li.dwTime);
            }
            catch { return uint.MaxValue; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // 标题栏跟深色界面统一（Win10 1809+ 用属性 20，更早的用 19，都不支持就算了）
            try
            {
                int on = 1;
                if (Native.DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0)
                    Native.DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // 点右上角 ×：不退出，缩到托盘继续显示电量（这是常驻的前提）
            if (!allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }

            timer.Stop();
            watchTimer.Stop();
            retryTimer.Stop();
            // 还有后台刷新在跑时别拆句柄：那个线程可能正卡在 ReadFile/WriteFile 上，
            // 关句柄会让它拿到一堆无效错误，甚至在退出时弹异常框。
            if (device != null && Interlocked.CompareExchange(ref busy, 1, 0) == 0)
            {
                device.Dispose();
                device = null;
            }
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
            base.OnFormClosing(e);
        }

        private void RefreshData(bool full)
        {
            // 从 HID 读取线程过来的回调必须切回界面线程，否则 Timer/控件跨线程操作会打架
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { RefreshData(full); }); } catch { }
                return;
            }

            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                pendingRefresh = true;
                return;
            }
            retryTimer.Stop();
            btnRefresh.Enabled = false;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                string err = "";
                string bindMsg = "";
                string name = "";
                string status = "";
                BatteryInfo bat = null;
                DpiInfo dpi = null;
                string diag = "";
                List<string> steps = null;
                int dpiNow = 0;
                bool noDevice = false;
                bool noBatteryCap = false;
                int ifaceCount = -1;

                try
                {
                    statRefresh++;

                    // ① 先用现有绑定读一次。只有读不到时才验证「设备本身」还答不答。
                    //    不能拿 0xFF 当「链路活着」的证据 —— C547 接收器根本不响应 0xFF 寻址，
                    //    这正是 v1.3 在切换模式后误判「已连接」、于是永不重扫的原因。
                    if (device != null && !device.HasBattery)
                    {
                        // 设备响应正常，只是固件没有电量特性（新版 M185 这类）。
                        // 不读、不计 missStreak、不重扫 —— 否则会陷入
                        // 「读不到→算失败→6 轮后重绑→再读不到」的死循环。
                        //
                        // 但链路真断了（接收器被拔 / 换设备）还是必须重绑，否则会永远挂着一个死句柄。
                        string sigNow = LogiDevice.CurrentSignature();
                        bool topoChanged = (sigNow != device.InterfaceSignature);
                        if (forceRebind || topoChanged || !device.IsOpenNow)
                        {
                            Log.Write("无电量设备：链路或拓扑变化 → 重新扫描（拓扑["
                                + device.InterfaceSignature + "]→[" + sigNow + "], force=" + forceRebind + "）");
                            device.Dispose();
                            device = null;
                            forceRebind = false;
                        }
                        else
                        {
                            noBatteryCap = true;
                        }
                    }
                    else if (device != null)
                    {
                        bat = device.ReadBattery();
                        if (bat != null && bat.Valid)
                        {
                            missStreak = 0;
                            forceRebind = false;   // 读得到就说明当前绑定可用，别把「强制重绑」留到下次
                        }
                        else
                        {
                            // 设备应答了，但回的是 HID++ 错误码 → 特性索引失效（换过连接模式）。
                            // 就地清缓存重读一次，不用等重连，也不用用户点刷新。
                            if (device.IsOpenNow && device.LastRequestError != 0)
                            {
                                device.ClearFeatureCache();
                                bat = device.ReadBattery();
                            }

                            if (bat != null && bat.Valid)
                            {
                                missStreak = 0;
                            }
                            else
                            {
                                // 读不到有两种完全不同的原因，必须分开：
                                //   a) 鼠标只是休眠了 → 接口拓扑没变 → 死也不能丢绑定。
                                //      休眠的鼠标不回应 ping，丢了就得全量重扫（每轮好几秒 ping），界面会一直「未连接」。
                                //   b) 真换了连接方式（有线 ↔ 接收器）→ 拓扑变了 → 立刻重扫。
                                string sigNow = LogiDevice.CurrentSignature();
                                bool topoChanged = (sigNow != device.InterfaceSignature);
                                if (topoChanged || forceRebind)
                                {
                                    Log.Write(string.Format("丢弃绑定(idx=0x{0:X2}, PID={1:X4}) → 重新扫描（拓扑[{2}]→[{3}], force={4}）",
                                        device.DeviceIndex, device.ReceiverPid, device.InterfaceSignature, sigNow, forceRebind));
                                    statRebind++;
                                    lastFailReason = string.Format("拓扑变化 {0} → {1}", device.InterfaceSignature, sigNow);
                                    device.Dispose();
                                    device = null;
                                    missStreak = 0;
                                }
                                else
                                {
                                    missStreak++;
                                    // 拓扑没变：大概率只是休眠，保留绑定等下一轮，绝不 ping、绝不重扫。
                                    // 但「拓扑不变而绑定失效」确实会发生（设备重连后重排特性索引、
                                    // 换了配对槽位），所以连错 6 次（约 30–60 秒）还是强制换一次绑定。
                                    if (missStreak >= 6)
                                    {
                                        Log.Write("连续 6 轮读不到电量且拓扑未变 → 强制重绑一次（重建特性索引缓存）");
                                        statRebind++;
                                        lastFailReason = "连续 6 轮无应答（拓扑未变）";
                                        device.Dispose();
                                        device = null;
                                        missStreak = 0;
                                    }
                                }
                            }
                        }
                    }

                    // 一次跳变超过 20 个百分点，先当作「刚唤醒时的陈旧上报」再读一次确认，
                    // 免得托盘上出现 54% → 24% 这种看着像坏了的数字。
                    if (bat != null && bat.Valid && lastBat != null &&
                        Math.Abs(bat.Percent - lastBat.Percent) >= 20)
                    {
                        Log.Write(string.Format("电量跳变 {0}% → {1}%，再读一次确认", lastBat.Percent, bat.Percent));
                        Thread.Sleep(250);
                        BatteryInfo again = (device != null) ? device.ReadBattery() : null;
                        if (again != null && again.Valid) bat = again;
                    }

                    // 设备这一轮根本没应答时不要做全量探测：ProbeFeatures / 固件要十几条请求，
                    // 每条都要等到超时，能把界面卡住 20 秒以上。留着上次的诊断内容即可。
                    if (full && (bat == null || !bat.Valid)) full = false;

                    // ② 重新绑定：一律新建对象、重建特性缓存。绝不复用旧对象——旧对象的链路
                    //    可能已经死了，复用它等于把界面钉在一个永远不会再应答的句柄上。
                    if (device == null)
                    {
                        string sigNow = LogiDevice.CurrentSignature();
                        // 同一套拓扑反复失败时，绝大多数轮次只探旧通道（1.6 秒）；
                        // 但每 10 轮补一次全量扫描 —— 万一鼠标换了配对槽位，只有全扫才能捞回来。
                        scanAttempts++;
                        bool periodicFull = (scanAttempts % 10 == 0);
                        // 判定依据有两个来源：① 上一轮扫描失败时的拓扑（重启后还没绑过就用它）；
                        // ② 上次绑定成功时的拓扑（刚睡醒、刚掉线，还没有失败记录时用这个）。
                        // 少了 ② 的话，鼠标每次睡醒后的第一次扫描都要白做 12 秒全量扫描。
                        bool warmOnly = !forceRebind && !periodicFull && LogiDevice.HasGoodChannel &&
                                        (sigNow == lastScanFailSig || sigNow == lastBindSig);
                        forceRebind = false;
                        if (periodicFull) Log.Write("第 " + scanAttempts + " 轮：补一次全量扫描（防配对槽位变化）");

                        LogiDevice fresh = LogiDevice.Open(out bindMsg, out ifaceCount, warmOnly);
                        if (fresh != null)
                        {
                            device = fresh;
                            device.BatteryChanged += OnBatteryChanged;
                            device.LinkLost += OnLinkLost;
                            bat = device.ReadBattery();
                            lastScanFailSig = "";
                            lastBindSig = device.InterfaceSignature;
                        }
                        else
                        {
                            noDevice = true;
                            lastScanFailAt = DateTime.Now;
                            lastScanFailSig = sigNow;
                        }
                    }

                    if (device != null)
                    {
                        name = device.ProductName;
                        status = device.Connection;
                        if (!device.HasBattery) noBatteryCap = true;
                        // 记住这次绑定的通道和名字，重启后能直接走快速探测、并直接显示型号
                        Settings.Set("device.channel", device.LinkPath + "|" + device.DeviceIndex);
                        Settings.Set("device.name", device.ProductName);
                        if (device.DeviceIndex != 0xFF)
                            status += " · 索引 " + device.DeviceIndex;
                        status += " · PID " + device.ReceiverPid.ToString("X4");

                        // DPI 平时不读（省流量），但「还没拿到过当前 DPI」时必须补一次，
                        // 否则界面会永远停在 --（设备睡着时启动就是这个下场）。
                        // 补读也要等设备真的应答了再做 —— 对着睡着的设备读 DPI 只会白等 1.3 秒超时。
                        bool deviceAwake = (bat != null && bat.Valid);
                        if (!noBatteryCap && deviceAwake && (full || lastDpi == 0)) dpi = device.ReadDpi();
                        steps = new List<string>();
                        if (dpi != null && dpi.Steps != null)
                            foreach (int s in dpi.Steps) steps.Add(s.ToString(CultureInfo.InvariantCulture));
                        if (dpi != null && dpi.Valid) dpiNow = dpi.Current;

                        if (full)
                        {
                            ghubState = GhubState();
                            StringBuilder sb = new StringBuilder();
                            sb.AppendLine("设备: " + device.ProductName);
                            if (device.Wpid.Length > 0)
                                sb.AppendLine(string.Format("无线 PID(WPID): {0}   厂商代号: {1}   接收器上报间隔: {2} ms",
                                    device.Wpid, string.IsNullOrEmpty(device.Codename) ? "(无)" : device.Codename, device.PollingMs));
                            sb.AppendLine(string.Format("接口 PID: {0:X4}   设备索引: 0x{1:X2}   连接: {2}",
                                device.ReceiverPid, device.DeviceIndex, device.Connection));
                            sb.AppendLine(string.Format("电量特性: 0x{0:X4}   本次会话 HID++ 请求数: {1}",
                                device.BatteryFeatureId, device.LinkRequestCount));
                            if (device.DpiExtended)
                                sb.AppendLine(string.Format("DPI 通道: 0x2202 EXTENDED_ADJUSTABLE_DPI（caps=0x{0:X2}  DPI_Y={1}  LOD={2}）",
                                    device.ExtendedCaps, (device.ExtendedCaps & 1) != 0 ? "支持" : "不支持",
                                    (device.ExtendedCaps & 2) != 0 ? "支持" : "不支持"));
                            else
                                sb.AppendLine("DPI 通道: 0x2201 ADJUSTABLE_DPI");
                            if (!device.HasBattery)
                                sb.AppendLine("  ⚠ 这台设备不提供电量特性（0x1000 / 0x1004 都没有）—— 固件限制，读不到电量");
                            sb.AppendLine("功耗策略: 事件驱动（等鼠标自己上报）+ 每 120 秒兜底 + 失败重连阶梯");
                            sb.AppendLine("接口: " + Path.GetFileName(deviceLinkPath(device)));
                            sb.AppendLine();
                            sb.AppendLine("── 本次会话统计 ──");
                            sb.AppendLine(string.Format("  刷新 {0} 轮，其中读到电量 {1} 轮", statRefresh, statOk));
                            sb.AppendLine(string.Format("  重新绑定 {0} 次", statRebind));
                            if (!string.IsNullOrEmpty(lastFailReason)) sb.AppendLine("  最近一次重绑原因: " + lastFailReason);
                            sb.AppendLine("  其它软件: " + (string.IsNullOrEmpty(ghubState) ? "未发现 G HUB" : ghubState + "（会抢 HID++ 应答，也会把 DPI 改回去）"));
                            sb.AppendLine();
                            sb.AppendLine("── 支持的特性 ──");
                            List<FeatureInfo> feats = device.ProbeFeatures();
                            foreach (FeatureInfo fi in feats)
                                sb.AppendLine(string.Format("  {0}  {1,-26} index=0x{2:X2}", fi.Hex, fi.Name, fi.Index));
                            if (feats.Count == 0) sb.AppendLine("  (未探测到已知特性)");
                            sb.AppendLine();
                            sb.AppendLine("── 固件原始数据 ──");
                            sb.Append(device.DumpFirmware());
                            if (dpi != null && dpi.Raw != null) { sb.AppendLine(); sb.AppendLine("── DPI 原始应答 ──"); sb.AppendLine("  " + dpi.Raw); }
                            if (bat != null && bat.Raw != null) { sb.AppendLine(); sb.AppendLine("── 电量原始应答 ──"); sb.AppendLine("  " + bat.Raw); }
                            sb.AppendLine();
                            sb.AppendLine("── 最近连接事件 ──");
                            lock (LogiDevice.Trace)
                            {
                                for (int i = Math.Max(0, LogiDevice.Trace.Count - 18); i < LogiDevice.Trace.Count; i++)
                                    sb.AppendLine("  " + LogiDevice.Trace[i]);
                            }
                            diag = sb.ToString();
                        }
                    }

                    if (bat != null && bat.Valid) statOk++;
                    else lastFailReason = string.IsNullOrEmpty(bindMsg) ? "本轮未读到电量" : bindMsg;
                }
                catch (Exception ex) { err = ex.Message; }

                try
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        ApplyResult(err, bindMsg, name, status, bat, dpiNow, steps, diag, full, noDevice, ifaceCount, noBatteryCap);
                    });
                }
                catch { }
            });
        }

        private static string deviceLinkPath(LogiDevice d)
        {
            try { return d == null ? "" : (d.LinkPath ?? ""); }
            catch { return ""; }
        }

        private void ApplyResult(string err, string bindMsg, string name, string status, BatteryInfo bat,
            int dpiNow, List<string> steps, string diag, bool full, bool noDevice, int ifaceCount, bool noBatteryCap)
        {
            Interlocked.Exchange(ref busy, 0);
            btnRefresh.Enabled = true;
            if (ifaceCount >= 0) lastIfaceCount = ifaceCount;

            // 换了设备（比如从 PRO X Wireless 换成「Wireless Mouse」）：上一台的读数、DPI、
            // 历史曲线全部作废，否则界面会拿旧鼠标的 90% 冒充新鼠标的电量。
            if (!string.IsNullOrEmpty(name) && boundName.Length > 0 && boundName != name)
            {
                Log.Write("设备更换: " + boundName + " → " + name + "，清掉上一台的读数与历史");
                lastBat = null; lastDpi = 0; lastOk = DateTime.MinValue; hasData = false;
                history.Clear(); spark.SetValues(new int[0]);
                lastEstimateText = ""; lblEstimate.Text = "电量历史（新设备重新开始记录）";
                lblDpi.Text = "--";
                trayPercent = -1; lastSavedPercent = -1;
                // 回报率也是按设备记的，换设备同样作废
                Settings.Set("rate.last", "");
                lastRateText = "";
                lblDpiTip.Text = "写入即时生效，无需 G HUB。修改前请先退出 G HUB，避免它把设置改回去。";
                lblDpiTip.ForeColor = Theme.Dim;
                if (bat != null && bat.Valid) bat = null;     // 本轮即使读到了也当没有
                dpiNow = 0;
            }
            if (!string.IsNullOrEmpty(name)) boundName = name;

            if (noBatteryCap && device != null && !noDevice)
            {
                // 设备响应正常、只是固件没有电量特性（新版 M185 这类）。
                // 这不是故障，直接说清楚，不再重试、不再闹钟。
                lblDevice.Text = name;
                lblStatus.Text = name + " 的固件不报告电量（没有 0x1000/0x1004 特性）· 其它功能可用";
                lblStatus.ForeColor = Theme.Warn;
                lblBattery.Text = "--";
                lblBatteryState.Text = "固件不支持电量读取";
                lblBatteryState.ForeColor = Theme.Dim;
                batteryBar.Set(0, false);
                lblDpi.Text = lastDpi > 0 ? lastDpi.ToString(CultureInfo.InvariantCulture) : "--";
                lastReadOk = true;          // 不触发输入检测的重试
                ResetRetry();
                SetTray(name + " · 此设备不报告电量", 0, TrayState.Unknown);
                if (full && !string.IsNullOrEmpty(diag)) txtDiag.Text = diag;
                if (pendingRefresh) { pendingRefresh = false; RefreshData(false); }
                return;
            }

            if (!string.IsNullOrEmpty(err))
            {
                if (device != null) { device.Dispose(); device = null; }
                lastReadOk = false;
                ScheduleRetry();
                UpdateTrayFor(null, name, status);
                if (hasData)
                {
                    ShowStale("读取异常，正在自动重连");
                    return;
                }
                lblDevice.Text = "未连接";
                lblStatus.Text = err;
                lblStatus.ForeColor = Theme.Err;
                lblBattery.Text = "--";
                batteryBar.Set(0, false);
                lblBatteryState.Text = "";
                lblDpi.Text = "--";
                if (full || txtDiag.Text.Length == 0) txtDiag.Text = err;
                return;
            }

            if (noDevice || device == null)
            {
                // 两种完全不同的情况，提示要分开说：
                //   ① 现场一个 HID++ 接口都没有 → 接收器没插 / 数据线没连
                //   ② 接口在但没人应答 → 鼠标休眠，或正处在有线/无线切换的中途
                bool nothingPlugged = (lastIfaceCount == 0);
                lastReadOk = false;
                ScheduleRetry();
                UpdateTrayFor(null, name, status);
                if (hasData)
                {
                    ShowStale(nothingPlugged
                        ? "没检测到接收器（插好接收器或用数据线连鼠标），自动重试中"
                        : "设备暂不应答（休眠或正在切换连接方式），自动重试中");
                    return;
                }
                lblDevice.Text = "未连接";
                lblStatus.Text = nothingPlugged
                    ? "没检测到罗技接收器：把接收器插到 USB 口，或用数据线把鼠标连到电脑。"
                    : (string.IsNullOrEmpty(bindMsg) ? "未找到设备，自动重试中" : bindMsg) + "（动一下鼠标就能唤醒）";
                lblStatus.ForeColor = Theme.Warn;
                lblBattery.Text = "--";
                batteryBar.Set(0, false);
                lblBatteryState.Text = "";
                lblDpi.Text = "--";
                txtDiag.Text = bindMsg + Environment.NewLine + Environment.NewLine + TraceText();
                return;
            }

            lblDevice.Text = name;
            bool stale = false;
            RecordBattery(bat);

            if (bat != null && bat.Valid)
            {
                lastBat = bat;
                lastReadOk = true;
                ResetRetry();
                // 记住这一次的读数，程序重启/设备睡着时还能显示上次的值
                if (bat.Percent != lastSavedPercent)
                {
                    lastSavedPercent = bat.Percent;
                    Settings.Set("battery.last", bat.Percent + "|" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                }
                if (bat.Percent <= 0 && bat.Plugged)
                {
                    lblBattery.Text = "接电";
                    lblBattery.ForeColor = Theme.Accent;
                }
                else
                {
                    lblBattery.Text = (bat.Estimated ? "≈" : "") + bat.Percent + "%";
                    lblBattery.ForeColor = (bat.Charging || bat.Full) ? Theme.Accent
                        : (bat.Percent <= 15 ? Theme.Err : (bat.Percent <= 30 ? Theme.Warn : Theme.Ok));
                }
                batteryBar.Set(bat.Percent, bat.Charging || bat.Full);

                string state;
                if (bat.Charging) state = "充电中";
                else if (bat.Full) state = "已充满（接着线）";
                else if (bat.Plugged) state = "已插线 · 未充电";
                else state = "电池供电";
                if (bat.Estimated) state += string.Format(" · 设备只报电压（{0} mV），百分比为估算", bat.VoltageMv);
                lblBatteryState.Text = state + " · 更新 " + DateTime.Now.ToString("HH:mm");
                lblBatteryState.ForeColor = (bat.Charging || bat.Full) ? Theme.Accent : Theme.Dim;
            }
            else if (lastBat != null)
            {
                // 设备在但这一轮没读到电量（休眠中），保留上次读数，别清空
                stale = true;
                lastReadOk = false;
                ScheduleRetry();
            }
            else
            {
                lblBattery.Text = "--";
                lblBatteryState.Text = "电量读取失败（鼠标可能处于休眠）";
                lastReadOk = false;
                ScheduleRetry();
            }

            // DPI 只在全量刷新时读。读不到 DPI 绝不代表「这一轮没数据」——
            // 以前这里会置 stale，结果状态行一直挂着「本轮未读到电量」，
            // 而 lastOk 不更新又会让输入检测每 10 秒狂刷一次刷新（既误导又费电）。
            if (dpiNow > 0)
            {
                lastDpi = dpiNow;
                lblDpi.Text = dpiNow.ToString(CultureInfo.InvariantCulture);
            }
            else if (lastDpi > 0)
            {
                lblDpi.Text = lastDpi.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                lblDpi.Text = "--";
            }

            if (steps != null)
            {
                FillDpiChoices(steps);
            }

            if (stale)
            {
                ShowStale("本轮未读到电量，显示上次读数，自动重试中");
            }
            else
            {
                hasData = true;
                lastOk = DateTime.Now;
                string line = (string.IsNullOrEmpty(status) ? "已连接" : status) + " · 自动跟随有线/无线";
                if (!string.IsNullOrEmpty(ghubState)) line += " · " + ghubState + "（可能抢应答/改回 DPI）";
                lblStatus.Text = line;
                lblStatus.ForeColor = Theme.Dim;
            }

            if (full && !string.IsNullOrEmpty(diag)) txtDiag.Text = diag;

            UpdateTrayFor(bat, name, status);

            if (pendingRefresh)
            {
                pendingRefresh = false;
                RefreshData(false);
            }
        }

        private static string TraceText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("最近连接事件:");
            lock (LogiDevice.Trace)
            {
                for (int i = Math.Max(0, LogiDevice.Trace.Count - 18); i < LogiDevice.Trace.Count; i++)
                    sb.AppendLine("  " + LogiDevice.Trace[i]);
            }
            return sb.ToString();
        }

        /// <summary>读不到数据时保留上一次的画面，只把状态行改成提示，避免看起来像坏了。</summary>
        private void ShowStale(string msg)
        {
            lblStatus.Text = msg + (lastOk == DateTime.MinValue ? "" : " · 最后成功 " + lastOk.ToString("HH:mm:ss"));
            lblStatus.ForeColor = Theme.Warn;
        }

        /// <summary>DPI 下拉 = 设备回报的档位 ∪ 你自己填过的值 ∪ 当前值，按数值升序。设备档位表不可靠，这层合并是兜底。</summary>
        internal static List<int> MergeDpiChoices(List<string> deviceSteps, List<int> customs, int currentDpi)
        {
            List<int> all = new List<int>();
            if (deviceSteps != null)
            {
                foreach (string s in deviceSteps)
                {
                    int v;
                    if (int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) &&
                        v >= 100 && v <= 32000 && !all.Contains(v))
                        all.Add(v);
                }
            }
            if (customs != null) foreach (int v in customs) if (!all.Contains(v)) all.Add(v);
            if (currentDpi >= 100 && currentDpi <= 32000 && !all.Contains(currentDpi)) all.Add(currentDpi);
            all.Sort();
            return all;
        }

        /// <summary>把值推到自定义清单最前面（去重、限量）。</summary>
        internal static List<int> PushCustom(List<int> list, int value, int max)
        {
            if (list == null) list = new List<int>();
            if (value < 100 || value > 32000) return list;
            int at = list.IndexOf(value);
            if (at == 0) return list;
            if (at > 0) list.RemoveAt(at);
            list.Insert(0, value);
            while (list.Count > max) list.RemoveAt(list.Count - 1);
            return list;
        }

        private void FillDpiChoices(List<string> deviceSteps)
        {
            List<int> all = MergeDpiChoices(deviceSteps, customDpis, lastDpi);

            // 列表没变就别动控件 —— 每次刷新都重建的话，会把你正在输入、还没点「应用」的
            // 数字冲掉（120 秒兜底刷新就会干这事），也会让展开的下拉突然收起来。
            if (all.Count == cboDpi.Items.Count)
            {
                bool same = true;
                for (int i = 0; i < all.Count; i++)
                {
                    object cur = cboDpi.Items[i];
                    if (cur == null || cur.ToString() != all[i].ToString(CultureInfo.InvariantCulture))
                    {
                        same = false;
                        break;
                    }
                }
                if (same) return;
            }

            string keep = cboDpi.Text;
            cboDpi.BeginUpdate();
            try
            {
                cboDpi.Items.Clear();
                foreach (int v in all) cboDpi.Items.Add(v.ToString(CultureInfo.InvariantCulture));
            }
            finally { cboDpi.EndUpdate(); }

            if (!string.IsNullOrEmpty(keep) && cboDpi.Items.Contains(keep)) cboDpi.Text = keep;
            else if (lastDpi > 0) cboDpi.Text = lastDpi.ToString(CultureInfo.InvariantCulture);
        }

        private void LoadCustomDpi()
        {
            customDpis.Clear();
            string raw = Settings.Get("dpi.custom", "");
            foreach (string part in raw.Split(','))
            {
                if (customDpis.Count >= 8) break;      // 手改 ini 写了 50 个也只取前 8 个
                int v;
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) &&
                    v >= 100 && v <= 32000 && !customDpis.Contains(v))
                    customDpis.Add(v);
            }
        }

        /// <summary>
        /// 载入上一次读到并保存下来的电量。关键作用：程序在设备睡着时启动（开机/重启/崩溃拉起），
        /// 界面上应该是「上次 99%（最后成功 00:11）」而不是冷冰冰的「未连接」。
        /// </summary>
        private void RestoreLastBattery()
        {
            // 顺便恢复「上次成功的通道」，这样重启后第一轮就能走 1.6 秒的快速探测，
            // 而不是 12 秒的全量扫描。
            string ch = Settings.Get("device.channel", "");
            if (!string.IsNullOrEmpty(ch))
            {
                int bar = ch.LastIndexOf('|');
                if (bar > 0)
                {
                    byte idx;
                    if (byte.TryParse(ch.Substring(bar + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out idx))
                    {
                        LogiDevice.RememberChannel(ch.Substring(0, bar), idx);
                        Log.Write("恢复上次通道: idx=0x" + idx.ToString("X2"));
                    }
                }
            }

            string raw = Settings.Get("battery.last", "");
            if (string.IsNullOrEmpty(raw)) return;

            string savedName = Settings.Get("device.name", "");
            if (!string.IsNullOrEmpty(savedName))
            {
                lastName = savedName;
                boundName = savedName;      // 记住「上次是哪台设备」，换设备时才能触发清空旧读数
                lblDevice.Text = savedName;
            }

            string[] parts = raw.Split('|');
            if (parts.Length != 2) return;

            int pct;
            DateTime when;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out pct)) return;
            if (pct < 0 || pct > 100) return;
            if (!DateTime.TryParseExact(parts[1].Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out when)) return;

            lastBat = new BatteryInfo();
            lastBat.Valid = false;          // 「上次的值」，不是本轮读到的
            lastBat.Percent = pct;
            lastOk = when;
            hasData = true;                 // 让界面走「保留上次读数」分支，而不是显示未连接
            trayPercent = pct;

            // 型号有记录就显示型号，别把它覆盖回「正在连接设备…」
            if (string.IsNullOrEmpty(savedName)) lblDevice.Text = "正在连接设备…";
            lblBattery.Text = pct + "%";
            lblBattery.ForeColor = Theme.Dim;
            lblBatteryState.Text = "上次读数 " + when.ToString("MM-dd HH:mm") + "，等设备应答";
            lblBatteryState.ForeColor = Theme.Dim;
            batteryBar.Set(pct, false);
            lblStatus.Text = "已载入上次读数，正在等待设备应答";

            Log.Write("载入上次读数: " + pct + "%（" + when.ToString("MM-dd HH:mm:ss") + "）");
        }

        private void RememberDpi(int value)
        {
            if (value < 100 || value > 32000) return;
            if (customDpis.Count > 0 && customDpis[0] == value) return;   // 已经在最前面，不用写盘
            PushCustom(customDpis, value, 8);

            StringBuilder sb = new StringBuilder();
            foreach (int v in customDpis)
            {
                if (sb.Length > 0) sb.Append(',');
                sb.Append(v.ToString(CultureInfo.InvariantCulture));
            }
            Settings.Set("dpi.custom", sb.ToString());
            Log.Write("记住自定义 DPI: " + value + "（当前清单 " + sb + "）");
        }

        private void ApplyDpi()
        {
            int val;
            if (!int.TryParse(cboDpi.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
            {
                MessageBox.Show(this, "请输入有效的 DPI 数值。", "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (val < 100 || val > 32000)
            {
                MessageBox.Show(this, "DPI 需在 100 – 32000 之间。", "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (device == null)
            {
                MessageBox.Show(this, "设备未连接。", "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                MessageBox.Show(this, "正在读取设备数据，请稍半秒再点。", "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            btnApplyDpi.Enabled = false;
            int target = val;
            LogiDevice dev = device;      // 快照：期间可能被重连逻辑换掉，别用会变的字段
            ThreadPool.QueueUserWorkItem(delegate(object s)
            {
                bool ok = false;
                int actual = 0;
                string e2 = "";
                try
                {
                    if (dev == null || !dev.IsOpenNow) e2 = "连接已断开，请稍后重试。";
                    else ok = dev.SetDpi(target, out actual);
                }
                catch (Exception ex) { e2 = ex.Message; }
                try
                {
                    this.BeginInvoke((MethodInvoker)delegate
                    {
                        Interlocked.Exchange(ref busy, 0);
                        btnApplyDpi.Enabled = true;
                        if (ok)
                        {
                            // 显示设备回读的真实值，别骗自己说「已写入 1600」
                            int shown = actual > 0 ? actual : target;
                            lblDpi.Text = shown.ToString(CultureInfo.InvariantCulture);
                            lastDpi = shown;
                            RememberDpi(shown);
                            if (actual > 0 && Math.Abs(actual - target) > 1)
                            {
                                lblStatus.Text = "设备把 DPI 归到 " + shown + "（受档位/固件限制）";
                                lblStatus.ForeColor = Theme.Warn;
                            }
                        }
                        else MessageBox.Show(this, "写入失败。" + (e2 == "" ? "设备可能拒绝该档位（不在支持列表内），或 G HUB 正在占用设备。" : e2),
                            "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    });
                }
                catch { }
            });
        }

        /// <summary>开始测回报率：1.5 秒的原始输入采样，期间请晃动鼠标。</summary>
        private void StartRateMeasure()
        {
            if (ReportRate.IsActive) return;
            if (!ReportRate.Begin(Handle))
            {
                lblDpiTip.Text = "回报率测量启动失败（原始输入注册被拒）";
                lblDpiTip.ForeColor = Theme.Warn;
                Log.Write("回报率测量启动失败：RegisterRawInputDevices 返回 false");
                return;
            }
            btnRate.Enabled = false;
            lblDpiTip.Text = "测量中…请在这 1.5 秒内持续晃动鼠标";
            lblDpiTip.ForeColor = Theme.Accent;
            rateTimer.Start();
        }

        /// <summary>把上次测到的回报率显示回提示行（重启后也还在）。</summary>
        private void RestoreRateText()
        {
            string saved = Settings.Get("rate.last", "");
            if (string.IsNullOrEmpty(saved)) return;
            lastRateText = saved;
            lblDpiTip.Text = saved + "（上次测量）";
            lblDpiTip.ForeColor = Theme.Dim;
        }

        private void FinishRateMeasure()
        {
            rateTimer.Stop();
            btnRate.Enabled = true;

            int samples;
            double hz;
            string text = ReportRate.End(out samples, out hz);

            lblDpiTip.Text = text;
            lblDpiTip.ForeColor = samples >= 20 ? Theme.Ok : Theme.Warn;
            lastRateText = text;
            if (samples >= 20) Settings.Set("rate.last", text);
            Log.Write("回报率测量: " + text);
        }

        private void ExportReport()
        {
            ExportReport(false);
        }

        /// <summary>写诊断报告。silent=true 时不弹消息框（由 -report 信号触发），只返回路径。</summary>
        private string ExportReport(bool silent)
        {
            // 从托盘菜单触发时窗口是隐藏的，用隐藏窗口当 owner 会把消息框藏到别的窗口后面
            IWin32Window owner = (Visible && !silent) ? (IWin32Window)this : null;

            string name = "LogiLite-report-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("LogiLite 诊断报告");
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("系统: " + Environment.OSVersion.VersionString);
            sb.AppendLine("版本: " + typeof(MainForm).Assembly.GetName().Version);
            sb.AppendLine("日志: " + Log.FilePath);
            sb.AppendLine();
            sb.Append("── 界面状态 ──").AppendLine();
            sb.AppendLine("  设备: " + lblDevice.Text);
            sb.AppendLine("  状态: " + lblStatus.Text);
            sb.AppendLine("  电量: " + lblBattery.Text + "   " + lblBatteryState.Text);
            sb.AppendLine("  DPI:  " + lblDpi.Text);
            sb.AppendLine("  回报率: " + (string.IsNullOrEmpty(lastRateText) ? "未测量（点「测回报率」）" : lastRateText));
            sb.AppendLine("  续航: " + lblEstimate.Text);
            sb.AppendLine("  现场 HID++ 接口数: " + lastIfaceCount);
            sb.AppendLine();
            sb.Append("── 运行期内部状态 ──").AppendLine();
            sb.AppendLine("  距上次成功读数: " + (lastOk == DateTime.MinValue ? "从未成功" : ((int)(DateTime.Now - lastOk).TotalSeconds) + " 秒前"));
            sb.AppendLine("  当前绑定: " + (device == null ? "无（正在重试）"
                : device.ProductName + " / idx 0x" + device.DeviceIndex.ToString("X2") + " / PID " + device.ReceiverPid.ToString("X4")));
            sb.AppendLine("  忙碌标志 busy: " + busy + (busy != 0 ? "（非 0 表示有一轮刷新还没回来）" : "（空闲）"));
            sb.AppendLine("  missStreak: " + missStreak + "   retryStep: " + retryStep + "   forceRebind: " + forceRebind);
            sb.AppendLine("  看门狗定时器: " + (watchTimer.Enabled ? "运行中" : "已停止") + "   重连定时器: " + (retryTimer.Enabled ? "运行中" : "已停止"));
            sb.AppendLine("  最近一次扫描失败: " + (lastScanFailAt == DateTime.MinValue ? "无"
                : ((int)(DateTime.Now - lastScanFailAt).TotalSeconds) + " 秒前，拓扑[" + lastScanFailSig + "]"));
            sb.AppendLine("  用户空闲: " + (IdleMs() == uint.MaxValue ? "未知" : (IdleMs() / 1000) + " 秒"));
            sb.AppendLine("  G HUB: " + (string.IsNullOrEmpty(ghubState) ? "未运行" : ghubState));
            sb.AppendLine();
            sb.Append(txtDiag.Text);
            sb.AppendLine();
            sb.Append(TraceText());
            sb.AppendLine();

            // 电量历史：制表符分隔，直接可以粘进 Excel
            sb.AppendLine("── 电量历史（时间\t电量\t状态）──");
            if (history.Count == 0) sb.AppendLine("  (暂无：充电中会清空，或还没攒够采样)");
            lock (history)
            {
                foreach (KeyValuePair<DateTime, int> kv in history)
                    sb.AppendLine(string.Format("{0:yyyy-MM-dd HH:mm:ss}\t{1}%", kv.Key, kv.Value));
            }

            string error;
            string file = Log.WriteOutputFile(name, sb.ToString(), out error);
            if (file == null)
            {
                if (!silent) MessageBox.Show(owner, "保存失败：" + error, "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
            }
            if (!silent)
                MessageBox.Show(owner, "已保存：\r\n" + file, "LogiLite", MessageBoxButtons.OK, MessageBoxIcon.Information);
            TrimReports();
            return file;
        }

        /// <summary>诊断报告最多留 5 份，别让它们堆满安装目录。</summary>
        private static void TrimReports()
        {
            try
            {
                string dir = Log.DataDir;
                if (string.IsNullOrEmpty(dir)) return;
                string[] files = Directory.GetFiles(dir, "LogiLite-report-*.txt");
                if (files.Length <= 5) return;
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - 5; i++)
                {
                    try { File.Delete(files[i]); } catch { }
                }
            }
            catch { }
        }
    }

    internal static class Program
    {
        private const string MutexName = "LogiLite-SingleInstance-9F2C";
        private const string ShowEventName = "LogiLite-ShowWindow-9F2C";
        private const string QuitEventName = "LogiLite-Quit-9F2C";
        private const string ReportEventName = "LogiLite-Report-9F2C";

        /// <summary>
        /// 崩溃自救：.NET 的后台线程未处理异常会让进程直接消失（RegisterApplicationRestart 对这种
        /// fail-fast 退出并不可靠 —— 实测两次崩溃都没被系统拉起来）。这里在进程咽气前
        /// 自己拉一个带 -restart 的新实例接管。90 秒内只拉一次，防止崩溃循环。
        /// </summary>
        private static void SelfRestartOnCrash()
        {
            try
            {
                long last;
                long now = DateTime.UtcNow.Ticks;
                if (long.TryParse(Settings.Get("crash.restartAt", "0"), out last) && last > 0 &&
                    now - last < TimeSpan.FromSeconds(90).Ticks)
                {
                    Log.Write("崩溃保护：90 秒内已拉起过一次，这次不再重启（防崩溃循环）");
                    return;
                }
                Settings.Set("crash.restartAt", now.ToString());

                string exe = Application.ExecutablePath;
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, "-restart -tray");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                System.Diagnostics.Process.Start(psi);
                Log.Write("崩溃保护：已自动拉起新实例（-restart -tray）");
            }
            catch (Exception ex)
            {
                Log.Write("崩溃保护：自动拉起失败 - " + ex.Message);
            }
        }

        [STAThread]
        private static void Main()
        {
            // 单实例：同一颗接收器上开两个进程，两边各挂一个待读句柄，内核会把应答
            // 交给其中任意一个 —— 表现就是「两个窗口都时不时读不到数据」。必须挡住。
            bool created;
            Mutex single = new Mutex(true, MutexName, out created);
            string[] argv = Environment.GetCommandLineArgs();
            bool quitMode = Array.IndexOf(argv, "-quit") >= 0;
            bool reportMode = Array.IndexOf(argv, "-report") >= 0;
            bool restartMode = Array.IndexOf(argv, "-restart") >= 0;

            if (!created && restartMode)
            {
                // 崩溃后自己拉起的新实例：前一个进程可能还没完全退出，
                // 等它释放单实例互斥体（最多 5 秒）再接管。
                // 注意：前一个进程是崩溃死的，互斥体被系统标记为「废弃」，
                // WaitOne 会抛 AbandonedMutexException —— 但所有权其实已经归我们了，必须当成功处理。
                try
                {
                    created = single.WaitOne(5000);
                }
                catch (AbandonedMutexException)
                {
                    created = true;
                }
                catch { }
            }

            if (!created)
            {
                // 有实例在跑：-quit 让它退出、-report 让它导出报告，否则把窗口叫回来
                string evName = quitMode ? QuitEventName : (reportMode ? ReportEventName : ShowEventName);
                try
                {
                    EventWaitHandle ev;
                    if (EventWaitHandle.TryOpenExisting(evName, out ev))
                    {
                        ev.Set();
                        ev.Dispose();
                    }
                    else Log.Write("收到 " + evName + "，但没能打开事件（实例可能刚退出）");
                }
                catch { }
                return;
            }
            if (quitMode || reportMode)
            {
                // 本来就没在跑：-quit 无事可做；-report 至少留个记录，别让人以为命令没生效
                if (reportMode) Log.Write("没有正在运行的实例，-report 没有内容可导出");
                return;
            }

            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 低电量阈值可配（ini 的 battery.low），越界自动落到默认值
            int low = Settings.GetInt("battery.low", MainForm.LowPercent, 5, 50);
            if (low != MainForm.LowPercent)
            {
                MainForm.LowPercent = low;
                Log.Write("低电量阈值从配置读入: " + low + "%");
            }

            // 崩溃/被系统结束时让 Windows 重新拉起（带 -tray，回来时安静待在托盘里）
            try
            {
                int hr = Native.RegisterApplicationRestart("-tray", 0);
                if (hr != 0) Log.Write("登记崩溃自动重启失败，HRESULT=0x" + hr.ToString("X8"));
            }
            catch { }

            // 常驻程序最怕「悄悄崩掉」：异常先写日志，界面线程的异常吞掉但留痕，
            // 这样托盘还在、用户还能右键退出，也留下了排查线索。
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                Log.Write("界面线程未处理异常: " + e.Exception);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                Log.Write("未处理异常: " + e.ExceptionObject);
                SelfRestartOnCrash();
            };

            using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
            using (EventWaitHandle quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName))
            using (EventWaitHandle reportEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReportEventName))
            {
                MainForm form = new MainForm();
                WaitHandle[] waits = new WaitHandle[] { showEvent, quitEvent, reportEvent };

                // 监听第二个实例的信号：0=把窗口叫回来 1=正常退出 2=导出诊断报告
                Thread waiter = new Thread(delegate()
                {
                    while (true)
                    {
                        int which;
                        try { which = WaitHandle.WaitAny(waits); } catch { break; }
                        if (which == WaitHandle.WaitTimeout) continue;
                        try
                        {
                            if (form.IsDisposed) break;
                            if (which == 0) form.BeginInvoke((MethodInvoker)delegate { form.ShowFromTray(); });
                            else if (which == 2) form.BeginInvoke((MethodInvoker)delegate { form.RequestReport(); });
                            else
                            {
                                form.BeginInvoke((MethodInvoker)delegate { form.RequestExit(); });
                                break;
                            }
                        }
                        catch { break; }
                    }
                });
                waiter.IsBackground = true;
                waiter.Name = "LogiLite-signal-waiter";
                waiter.Start();

                Application.Run(form);
            }

            GC.KeepAlive(single);
        }
    }
}

