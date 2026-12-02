using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Player.Application;
using VLCLR.Native.Interop;

namespace Conic.Engine.Vlc4;

/// <summary>VLC's log, for the Messages window. Every core sends its messages here, from VLC's threads.</summary>
public static unsafe class Vlc4Log
{
    private const int BufferSize = 4096;
    private static readonly LoggerOperations* s_operations = CreateOperations();

    public static EngineMessageLog Messages { get; } = new();

    internal static void Attach(nint instance) => Vlc.LogSet((LibvlcInt*)instance, s_operations, null);

    private static LoggerOperations* CreateOperations()
    {
        LoggerOperations* operations = (LoggerOperations*)NativeMemory.AllocZeroed((nuint)LoggerOperations.SizeOf);
        // The binding leaves out the log callback, which takes a va_list.
        *(delegate* unmanaged[Cdecl]<void*, int, Log*, byte*, nint, void>*)operations = &OnMessage;
        return operations;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void OnMessage(void* data, int type, Log* item, byte* format, nint arguments)
    {
        try
        {
            EngineMessageType kind = (EngineMessageType)Math.Clamp(type, 0, 3);
            if (!Messages.Accepts(kind)) return;
            Messages.Add(kind, Utf8(item->Module), Utf8(item->ObjectType), Format(format, arguments));
        }
        catch
        {
            // Never unwind into VLC.
        }
    }

    private static string Utf8(byte* text) => text == null ? string.Empty : Marshal.PtrToStringUTF8((nint)text) ?? string.Empty;

    private static string Format(byte* format, nint arguments)
    {
        byte* buffer = stackalloc byte[BufferSize];
        int length = Formatter.Format(buffer, BufferSize, format, arguments);
        if (length < 0) return Utf8(format);
        string text = Encoding.UTF8.GetString(buffer, Math.Min(length, BufferSize - 1));
        return length >= BufferSize ? text + "…" : text;
    }

    private static class Formatter
    {
        // The Universal CRT's, which reads the C99 formats (%zu, %lld) VLC's MinGW build uses; msvcrt's does not.
        private static readonly delegate* unmanaged[Cdecl]<ulong, byte*, nuint, byte*, nint, nint, int> s_windows =
            OperatingSystem.IsWindows()
                ? (delegate* unmanaged[Cdecl]<ulong, byte*, nuint, byte*, nint, nint, int>)NativeLibrary.GetExport(NativeLibrary.Load("ucrtbase.dll"), "__stdio_common_vsprintf")
                : null;
        private static readonly delegate* unmanaged[Cdecl]<byte*, nuint, byte*, nint, int> s_unix =
            OperatingSystem.IsWindows()
                ? null
                : (delegate* unmanaged[Cdecl]<byte*, nuint, byte*, nint, int>)NativeLibrary.GetExport(NativeLibrary.GetMainProgramHandle(), "vsnprintf");

        // _CRT_INTERNAL_PRINTF_STANDARD_SNPRINTF_BEHAVIOR: return the full length, as C99 does.
        private const ulong StandardSnprintfBehavior = 2;

        public static int Format(byte* buffer, int size, byte* format, nint arguments) => OperatingSystem.IsWindows()
            ? s_windows(StandardSnprintfBehavior, buffer, (nuint)size, format, 0, arguments)
            : s_unix(buffer, (nuint)size, format, arguments);
    }
}
