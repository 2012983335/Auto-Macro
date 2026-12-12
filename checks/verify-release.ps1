# Run only the non-live release checks. Each process gets its own Windows desktop.
param([string] $BinaryPath)
$ErrorActionPreference = 'Stop'
$folder = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$binary = if ($BinaryPath) { (Resolve-Path -LiteralPath $BinaryPath).Path } else { Join-Path $folder 'run/Auto-宏.exe' }
if (-not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw "Missing $binary" }
$work = Join-Path ([IO.Path]::GetTempPath()) ('AutoMacroCheck-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$copy = Join-Path $work 'Auto-宏.exe'
if (-not ('AutoMacroReleaseCheck' -as [type])) {
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Text;
public static class AutoMacroReleaseCheck {
    [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
    public struct Startup {
        public int cb; public string reserved, desktop, title;
        public int x, y, width, height, charX, charY, fill, flags;
        public short show, size; public IntPtr data, input, output, error;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessInfo {public IntPtr handle, thread; public int pid, tid;}
    [DllImport("user32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr attributes);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcess(string app, StringBuilder cmd, IntPtr p, IntPtr t, bool inheritHandles, uint flags, IntPtr env, string dir, ref Startup startup, out ProcessInfo proc);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, int ms);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr handle, out int exit);
    [DllImport("kernel32.dll")] static extern bool TerminateProcess(IntPtr handle, uint code);
    public static int Run(string exe,string args,string workingDirectory) {
        string name="AutoMacroQA-"+Guid.NewGuid().ToString("N");
        var desktop=CreateDesktop(name,IntPtr.Zero,IntPtr.Zero,0,0x1FF,IntPtr.Zero);
        if (desktop==IntPtr.Zero)throw new Win32Exception();
        try {
            var startup=new Startup{cb=Marshal.SizeOf<Startup>(),desktop=name};
            var cmd=new StringBuilder("\""+exe+"\" "+args);
            ProcessInfo info;
            if(!CreateProcess(exe,cmd,IntPtr.Zero,IntPtr.Zero,false,0x08000000,IntPtr.Zero,workingDirectory,ref startup,out info))
                throw new Win32Exception();
            try{
                if (WaitForSingleObject(info.handle,120000)!=0) {TerminateProcess(info.handle,98);return 98;}
                int exit;
                if (!GetExitCodeProcess(info.handle,out exit))throw new Win32Exception();
                return exit;
            } finally {CloseHandle(info.thread);CloseHandle(info.handle);}
        } finally {CloseDesktop(desktop);}
    }
}
"@
}
$checks = @('--self-test','--ui-self-test','--click-self-test','--guide-self-test',
            '--esc-self-test','--vision-self-test','--large-axis-test','--window-message-test')
$failed = 0
$oldTemp = $env:TEMP
$oldTmp = $env:TMP
try {
    Copy-Item -LiteralPath $binary -Destination $copy
    $env:TEMP = $env:TMP = $work
    foreach ($check in $checks) {
        $time = [Diagnostics.Stopwatch]::StartNew()
        $code = [AutoMacroReleaseCheck]::Run($copy, $check, $work)
        if ($code -ne 0) { $failed++ }
        $line = "$check => exit $code, $($time.Elapsed.TotalSeconds.ToString('0.00'))s"
        $line | Add-Content -LiteralPath (Join-Path $work 'summary.txt') -Encoding UTF8
        Write-Output $line
    }
} finally {
    $env:TEMP = $oldTemp
    $env:TMP = $oldTmp
    if (Test-Path -LiteralPath $copy) { Remove-Item -LiteralPath $copy -Force }
    Write-Output "Test reports and previews: $work"
}
if ($failed) { throw "$failed release checks failed" }
