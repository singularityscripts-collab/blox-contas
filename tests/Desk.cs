using System.Runtime.InteropServices;
using System.Text;

namespace BugHunt;

/// <summary>Runs this program again on a desktop of its own, which nobody sees: its windows never come up over what the person is doing.</summary>
static class Desk
{
    /// <summary>Null in the copy that runs there; otherwise how that copy ended.</summary>
    public static int? Again(string[] args)
    {
        if (Environment.GetEnvironmentVariable("CONTAS_DESK") == "1")
            return null;
        Environment.SetEnvironmentVariable("CONTAS_DESK", "1");
        string name = "contas-testes-" + Environment.ProcessId;
        if (CreateDesktop(name, 0, 0, 0, 0x10000000, 0) == IntPtr.Zero)
            throw new Exception("no desktop: " + Marshal.GetLastWin32Error());
        var start = new Start { Size = Marshal.SizeOf<Start>(), Desktop = @"winsta0\" + name, Flags = 0x100, In = GetStdHandle(-10), Out = GetStdHandle(-11), Error = GetStdHandle(-12) };
        foreach (var handle in new[] { start.In, start.Out, start.Error })
            SetHandleInformation(handle, 1, 1);
        var line = new StringBuilder($"\"{Environment.ProcessPath}\"");
        foreach (string arg in args)
            line.Append($" \"{arg}\"");
        if (!CreateProcess(null, line, 0, 0, true, 0, 0, null, ref start, out var made))
            throw new Exception("no process: " + Marshal.GetLastWin32Error());
        if (WaitForSingleObject(made.Process, 600_000) != 0)
        {
            Console.WriteLine("BUG   it hung");
            TerminateProcess(made.Process, 9);
        }
        return GetExitCodeProcess(made.Process, out int code) ? code : 9;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Start
    {
        public int Size;
        public string? Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2;
        public IntPtr Reserved3, In, Out, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Made { public IntPtr Process, Thread; public int Pid, Tid; }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string? file, StringBuilder line, IntPtr process, IntPtr thread, bool inherit, uint flags, IntPtr environment, string? folder, ref Start start, out Made made);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern bool SetHandleInformation(IntPtr handle, int mask, int flags);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] private static extern bool TerminateProcess(IntPtr process, uint code);
}
