using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

class HiddenConPtyRunner
{
    const uint STARTF_USESTDHANDLES = 0x00000100;
    const uint STARTF_USESHOWWINDOW = 0x00000001;
    const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
    const uint HANDLE_FLAG_INHERIT = 0x00000001;
    const int PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;

    [StructLayout(LayoutKind.Sequential)]
    struct COORD
    {
        public short X;
        public short Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        public bool bInheritHandle;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO
    {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFOEX
    {
        public STARTUPINFO StartupInfo;
        public IntPtr lpAttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern int CreatePseudoConsole(COORD size, IntPtr hInput, IntPtr hOutput, uint dwFlags, out IntPtr phPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern void ClosePseudoConsole(IntPtr hPC);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool UpdateProcThreadAttribute(
        IntPtr lpAttributeList,
        uint dwFlags,
        IntPtr Attribute,
        IntPtr lpValue,
        IntPtr cbSize,
        IntPtr lpPreviousValue,
        IntPtr lpReturnSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, uint nSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetHandleInformation(IntPtr hObject, uint dwMask, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcess(
        string lpApplicationName,
        StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes,
        IntPtr lpThreadAttributes,
        bool bInheritHandles,
        uint dwCreationFlags,
        IntPtr lpEnvironment,
        string lpCurrentDirectory,
        ref STARTUPINFOEX lpStartupInfo,
        out PROCESS_INFORMATION lpProcessInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ReadFile(IntPtr hFile, byte[] lpBuffer, uint nNumberOfBytesToRead, out uint lpNumberOfBytesRead, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);

    static int Main(string[] args)
    {
        if (args.Length < 3) return 2;
        string outFile = args[0];
        string exe = args[1];
        var cmdArgs = new StringBuilder();
        cmdArgs.Append('"').Append(exe).Append('"');
        for (int i = 2; i < args.Length; i++)
        {
            cmdArgs.Append(' ').Append(args[i]);
        }

        // Pipes for ConPTY (blocks Windows Terminal default-terminal handoff completely)
        var saNoInherit = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)), bInheritHandle = false };
        IntPtr ptyInRead, ptyInWrite, ptyOutRead, ptyOutWrite;
        if (!CreatePipe(out ptyInRead, out ptyInWrite, ref saNoInherit, 0)) return 10;
        if (!CreatePipe(out ptyOutRead, out ptyOutWrite, ref saNoInherit, 0)) return 11;

        IntPtr hPC = IntPtr.Zero;
        var size = new COORD { X = 120, Y = 30 };
        int hr = CreatePseudoConsole(size, ptyInRead, ptyOutWrite, 0, out hPC);
        CloseHandle(ptyInRead);
        CloseHandle(ptyOutWrite);
        if (hr != 0 || hPC == IntPtr.Zero)
        {
            CloseHandle(ptyInWrite);
            CloseHandle(ptyOutRead);
            return 12;
        }

        // Dedicated stdout pipe so JSON output stays completely clean (no VT escape sequences)
        var saInherit = new SECURITY_ATTRIBUTES { nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)), bInheritHandle = true };
        IntPtr stdOutRead, stdOutWrite;
        if (!CreatePipe(out stdOutRead, out stdOutWrite, ref saInherit, 0))
        {
            ClosePseudoConsole(hPC);
            CloseHandle(ptyInWrite);
            CloseHandle(ptyOutRead);
            return 13;
        }
        SetHandleInformation(stdOutRead, HANDLE_FLAG_INHERIT, 0);

        IntPtr attrSize = IntPtr.Zero;
        InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
        IntPtr attrList = Marshal.AllocHGlobal(attrSize);
        if (!InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize))
        {
            Marshal.FreeHGlobal(attrList);
            ClosePseudoConsole(hPC);
            return 14;
        }

        if (!UpdateProcThreadAttribute(
            attrList,
            0,
            (IntPtr)PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE,
            hPC,
            (IntPtr)IntPtr.Size,
            IntPtr.Zero,
            IntPtr.Zero))
        {
            DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);
            ClosePseudoConsole(hPC);
            return 15;
        }

        var siEx = new STARTUPINFOEX();
        siEx.StartupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOEX));
        siEx.StartupInfo.dwFlags = (int)(STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW);
        siEx.StartupInfo.wShowWindow = 0;
        siEx.StartupInfo.hStdOutput = stdOutWrite;
        siEx.StartupInfo.hStdError = IntPtr.Zero;
        siEx.StartupInfo.hStdInput = IntPtr.Zero;
        siEx.lpAttributeList = attrList;

        PROCESS_INFORMATION pi;
        bool ok = CreateProcess(
            null,
            cmdArgs,
            IntPtr.Zero,
            IntPtr.Zero,
            true,
            EXTENDED_STARTUPINFO_PRESENT,
            IntPtr.Zero,
            null,
            ref siEx,
            out pi);

        CloseHandle(stdOutWrite);
        DeleteProcThreadAttributeList(attrList);
        Marshal.FreeHGlobal(attrList);

        if (!ok)
        {
            CloseHandle(stdOutRead);
            ClosePseudoConsole(hPC);
            CloseHandle(ptyInWrite);
            CloseHandle(ptyOutRead);
            return 16;
        }

        // Drain ConPTY output on a background thread so the pseudo-console buffer can never block
        var drainThread = new Thread(() =>
        {
            byte[] ptyBuf = new byte[4096];
            uint ptyRead;
            while (ReadFile(ptyOutRead, ptyBuf, (uint)ptyBuf.Length, out ptyRead, IntPtr.Zero) && ptyRead > 0) { }
        });
        drainThread.IsBackground = true;
        drainThread.Start();

        using (var ms = new MemoryStream())
        {
            byte[] buf = new byte[4096];
            uint read;
            while (ReadFile(stdOutRead, buf, (uint)buf.Length, out read, IntPtr.Zero) && read > 0)
            {
                ms.Write(buf, 0, (int)read);
            }
            File.WriteAllBytes(outFile, ms.ToArray());
        }

        uint waitRes = WaitForSingleObject(pi.hProcess, 15000);
        uint exitCode = 0;
        if (waitRes == 0)
        {
            GetExitCodeProcess(pi.hProcess, out exitCode);
        }
        else
        {
            TerminateProcess(pi.hProcess, 1);
            exitCode = 1;
        }

        CloseHandle(stdOutRead);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        ClosePseudoConsole(hPC);
        CloseHandle(ptyInWrite);
        CloseHandle(ptyOutRead);
        return (int)exitCode;
    }
}
