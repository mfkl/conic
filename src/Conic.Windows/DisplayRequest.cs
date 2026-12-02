using TerraFX.Interop.Windows;
using static TerraFX.Interop.Windows.Windows;

namespace Conic.Windows;

/// <summary>Keeps the display on, and the screensaver off, while it is held. Windows 7 and later.</summary>
internal sealed unsafe class DisplayRequest
{
    private HANDLE _request;
    private bool _held;

    public void Hold(bool held)
    {
        if (held == _held) return;
        if (_request == HANDLE.NULL)
        {
            fixed (char* reason = "Playing video")
            {
                REASON_CONTEXT context = new() { Version = 0 /* POWER_REQUEST_CONTEXT_VERSION */, Flags = 0x1 /* POWER_REQUEST_CONTEXT_SIMPLE_STRING */ };
                context.Reason.SimpleReasonString = reason;
                _request = PowerCreateRequest(&context);
            }
            if (_request == INVALID_HANDLE_VALUE) _request = HANDLE.NULL;
            if (_request == HANDLE.NULL) return;
        }
        if (held ? PowerSetRequest(_request, POWER_REQUEST_TYPE.PowerRequestDisplayRequired) : PowerClearRequest(_request, POWER_REQUEST_TYPE.PowerRequestDisplayRequired))
            _held = held;
    }
}
