// 模拟两个系统事件，验证 LogiLite 的托盘恢复与唤醒重绑逻辑
// 编译：csc /nologo /target:exe /out:diag\SimEvents.exe diag\SimEvents.cs
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class SimEvents
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string msg);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string cls, string title);

    private static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        IntPtr hwnd = FindWindow(null, "LogiLite — 罗技鼠标轻量配置");
        if (hwnd == IntPtr.Zero)
        {
            Process[] ps = Process.GetProcessesByName("LogiLite");
            if (ps.Length > 0) hwnd = ps[0].MainWindowHandle;
        }
        if (hwnd == IntPtr.Zero)
        {
            Console.WriteLine("找不到 LogiLite 窗口，先把它运行起来。");
            return;
        }
        Console.WriteLine("找到窗口: 0x" + hwnd.ToInt64().ToString("X"));

        // ① 模拟「系统从睡眠恢复」：WM_POWERBROADCAST / PBT_APMRESUMEAUTOMATIC
        bool ok1 = PostMessage(hwnd, 0x0218, (IntPtr)0x0012, IntPtr.Zero);
        Console.WriteLine("① WM_POWERBROADCAST(PBT_APMRESUMEAUTOMATIC) → " + (ok1 ? "已投递" : "失败"));
        System.Threading.Thread.Sleep(1200);

        // ② 模拟「资源管理器重启」：广播 TaskbarCreated（HWND_BROADCAST）
        int taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        IntPtr result;
        SendMessageTimeout((IntPtr)0xFFFF, taskbarCreated, IntPtr.Zero, IntPtr.Zero, 0x0002, 3000, out result);
        Console.WriteLine("② TaskbarCreated 广播 → msg=0x" + taskbarCreated.ToString("X") + "，已广播");
        System.Threading.Thread.Sleep(1200);

        Console.WriteLine("完成。检查 dist\\LogiLite.log 里这两行：");
        Console.WriteLine("  「系统从睡眠恢复 → 丢弃旧句柄重新绑定」");
        Console.WriteLine("  「任务栏重建（资源管理器重启）→ 重新挂上托盘图标」");
    }
}
