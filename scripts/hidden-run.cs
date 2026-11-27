using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

class HiddenDesktopRunner
{
    const uint DESKTOP_ALL = 0x000F01FF;
    const uint STARTF_USESTDHANDLES = 0x00000100;
    const uint STARTF_USESHOWWINDOW = 0x00000001;
    const uint CREATE_NO_WINDOW = 0x08000000;
    const uint HANDLE_FLAG_INHERIT = 0x00000001;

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

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateDesktop(string lpszDesktop, IntPtr lpszDevice, IntPtr pDevmode, int dwFlags, uint dwDesiredAccess, IntPtr lpsa);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool CloseDesktop(IntPtr hDesktop);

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
        ref STARTUPINFO lpStartupInfo,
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

        string deskName = "AgentUsageHudHidden";
        IntPtr hDesk = CreateDesktop(deskName, IntPtr.Zero, IntPtr.Zero, 0, DESKTOP_ALL, IntPtr.Zero);

        var sa = new SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf(typeof(SECURITY_ATTRIBUTES)),
            bInheritHandle = true
        };

        IntPtr hRead, hWrite;
        if (!CreatePipe(out hRead, out hWrite, ref sa, 0))
        {
            if (hDesk != IntPtr.Zero) CloseDesktop(hDesk);
            return 3;
        }
        SetHandleInformation(hRead, HANDLE_FLAG_INHERIT, 0);

        var si = new STARTUPINFO();
        si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        if (hDesk != IntPtr.Zero) si.lpDesktop = deskName;
        si.dwFlags = (int)(STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW);
        si.wShowWindow = 0;
        si.hStdOutput = hWrite;
        si.hStdError = IntPtr.Zero;
        si.hStdInput = IntPtr.Zero;

        PROCESS_INFORMATION pi;
        bool ok = CreateProcess(null, cmdArgs, IntPtr.Zero, IntPtr.Zero, true, CREATE_NO_WINDOW, IntPtr.Zero, null, ref si, out pi);
        CloseHandle(hWrite);

        if (!ok)
        {
            CloseHandle(hRead);
            if (hDesk != IntPtr.Zero) CloseDesktop(hDesk);
            return 4;
        }

        using (var ms = new MemoryStream())
        {
            byte[] buf = new byte[4096];
            uint read;
            while (ReadFile(hRead, buf, (uint)buf.Length, out read, IntPtr.Zero) && read > 0)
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

        CloseHandle(hRead);
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        if (hDesk != IntPtr.Zero) CloseDesktop(hDesk);
        return (int)exitCode;
    }
}
