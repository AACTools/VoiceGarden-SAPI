using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VoiceGarden.UI;

/// <summary>
/// The command line's link to the console it was started from (see
/// <see cref="Program.UseParentConsole"/>).
/// </summary>
internal partial class Program
{
    private const int StdOutputHandle = -11;
    private const int StdErrorHandle = -12;
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const uint FileTypeDisk = 0x0001, FileTypePipe = 0x0003;
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000;
    private const uint FileShareRead = 0x00000001, FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int handle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(IntPtr handle);

    [DllImport("kernel32.dll")]
    private static extern bool SetStdHandle(int handle, IntPtr value);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    private static SafeFileHandle? _consoleScreen;

    /// <summary>
    /// Makes the command line show its output when it is run from a console.
    /// </summary>
    /// <remarks>
    /// <para>
    /// VoiceGarden.UI.exe is a windowed-subsystem program: it starts with no
    /// console, and the standard handles it inherits from a console program are
    /// console handles, which are unusable until it is attached to that
    /// console. Attaching alone is not enough: .NET binds its writers to the
    /// standard handles the first time they are used, and an unusable handle
    /// binds to nothing. Without this, <c>VoiceGarden.UI.exe status</c> typed
    /// at a PowerShell prompt printed nothing.
    /// </para>
    /// <para>
    /// So: attach, point the standard handles at the console's screen, and let
    /// .NET build its writers from them. That is the path every .NET console
    /// program takes, so output looks exactly like theirs (characters the
    /// console's code page lacks are substituted, not corrupted).
    /// </para>
    /// <para>
    /// Output redirected to a pipe or file, which is what scripts and tests
    /// use, works without a console and is left exactly as it is.
    /// </para>
    /// <para>
    /// What this cannot change: PowerShell returns to the prompt straight away
    /// for a windowed-subsystem program, whether or not its work is done.
    /// <c>voicegarden.cmd</c>, installed beside the app, is the front door that
    /// waits and returns the exit code.
    /// </para>
    /// </remarks>
    private static void UseParentConsole()
    {
        if (IsRedirected(StdOutputHandle) || IsRedirected(StdErrorHandle)) return;
        if (!AttachConsole(AttachParentProcess)) return; // started from Explorer, a service, Task Scheduler: no console to show output in

        // CONOUT$ rather than the inherited handles: they are not inherited at
        // all when the starter did not pass them on. Output and error share it,
        // as they do in any console.
        var screen = CreateFile("CONOUT$", GenericRead | GenericWrite, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (screen.IsInvalid) return;

        // This reference keeps the handle open for the life of the process. The
        // standard handles hold only its number, and .NET's writers do not own
        // them, so once the last reference to the SafeFileHandle went away its
        // finaliser would close it and Windows would hand the number to the
        // next thing opened (a read-only file, say): every later write failed.
        _consoleScreen = screen;

        SetStdHandle(StdOutputHandle, screen.DangerousGetHandle());
        SetStdHandle(StdErrorHandle, screen.DangerousGetHandle());

        // .NET builds Console.Out and Console.Error now, from the handles just
        // set. This relies on nothing having used them before Main gets here.
        _ = Console.Out;
        _ = Console.Error;
    }

    /// <summary>True when the handle is a pipe or a file: output goes somewhere that works already.</summary>
    private static bool IsRedirected(int stdHandle)
    {
        var handle = GetStdHandle(stdHandle);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return false;
        var type = GetFileType(handle);
        return type == FileTypeDisk || type == FileTypePipe;
    }
}
